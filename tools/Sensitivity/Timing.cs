using System.Globalization;
using M0LTE.Fm;
using M0LTE.OfdmFm;

/// <summary>
/// The payload receiver on the FM link model, scored apart from the burst finder and the header (M0LTE.OfdmFm#158):
///   timing FORMAT BYTES LINK FROM:TO:STEP THREADS [PPM]
/// For each carrier-to-noise ratio, 200 bursts (seeds 1 to 8, 25 frames each): how many payloads decode when received at the true start
/// with the true header, and how many decode through the whole chain (found, header read, payload decoded).
/// </summary>
internal static class Timing
{
    public static void Run(string[] a)
    {
        int format = int.Parse(a[0], CultureInfo.InvariantCulture);
        int bytes = int.Parse(a[1], CultureInfo.InvariantCulture);
        int threads = int.Parse(a[4], CultureInfo.InvariantCulture);
        double ppm = a.Length > 5 ? double.Parse(a[5], CultureInfo.InvariantCulture) : 0;
        FmLinkProfile basic = FmLinkProfile.DataPort(5000, ifBandwidthHz: 16000) with { LimitAtDeviationHz = 5000 };
        FmLinkProfile link = a[2] switch
        {
            "lp8" => basic,
            "wide" => basic with { RxAudioHighHz = 23000 },
            "low14" => basic with { DeviationErrorDb = -14 },
            "cut300" => basic with { TxAudioLowHz = 300 },
            "cut400" => basic with { TxAudioLowHz = 400 },
            _ => throw new ArgumentException(a[2]),
        };
        double[] lv = [.. a[3].Split(':').Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        FormatOpening opening = StandardFormats.Describe(format).Opening;

        (float[] Audio, BurstHeader Header, byte[] Payload, int Length) Burst(int seed, int frame)
        {
            var datagram = new byte[bytes];
            new Random((seed * 100003) + frame).NextBytes(datagram);
            var payload = new byte[bytes + 64];
            int length = PayloadCodec.Pack(null, new[] { new ReadOnlyMemory<byte>(datagram) }, payload);
            int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
            BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
            var renderer = new BurstRenderer();
            var audio = new float[renderer.SamplesFor(format, symbols)];
            renderer.RenderData(header, payload.AsSpan(0, length), audio);
            return (Clocked(audio, ppm), header, payload, length);
        }

        // Where the link puts the burst's first training sample: found on a clean rendering.
        var (cleanAudio, _, _, _) = Burst(1, 0);
        float[] cleanHeard = new FmChannel(link with { DeviationErrorDb = 0 }, 48000, 1).Apply(cleanAudio, 60, 0.5, 0.5);
        int start = BurstFinder.Find(cleanHeard, opening).OrderByDescending(d => d.Peak).First().Index;
        Console.WriteLine($"TIMING format {format} bytes {bytes} link {a[2]} ppm {ppm} start {start} | cnr | bursts | payload at the true start | whole chain | payload by seed | whole chain by seed");
        for (double cnr = lv[0]; cnr <= lv[1] + 1e-9; cnr += lv[2])
        {
            var atStart = new int[9];
            var chain = new int[9];
            object gate = new();
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = threads }, k =>
            {
                int seed = 1 + (k % 8);
                int frame = k / 8;
                var (audio, header, payload, length) = Burst(seed, frame);
                float[] heard = new FmChannel(link, 48000, (seed * 1000003) + frame).Apply(audio, cnr, 0.5, 0.5);
                var reader = new HeaderReader();
                var receiver = new TrackedReceiver();
                bool Payload(int at, in BurstHeader h, ReadOnlySpan<byte> bits)
                {
                    if (PayloadReceiver.SamplesNeeded(h) < 0 || at < 0 || heard.Length - at < PayloadReceiver.SamplesNeeded(h))
                    {
                        return false;
                    }

                    var got = new byte[PayloadReceiver.PayloadRoom(h)];
                    PayloadReceiveResult result = receiver.Receive(heard, at, h, bits, got);
                    return result.CheckPassed && result.PayloadBytes >= length && got.AsSpan(0, length).SequenceEqual(payload.AsSpan(0, length));
                }

                var trueBits = new byte[BurstHeaderCodec.HeaderBits];
                BurstHeaderCodec.Write(header, trueBits);
                bool one = Payload(start, header, trueBits);
                bool whole = false;
                foreach (BurstCandidate found in BurstFinder.Find(heard, opening))
                {
                    if (reader.TryRead(heard, found.Index, opening, out BurstHeader read) && read == header && Payload(found.Index, read, reader.Bits))
                    {
                        whole = true;
                        break;
                    }
                }

                lock (gate)
                {
                    atStart[0] += one ? 1 : 0;
                    atStart[seed] += one ? 1 : 0;
                    chain[0] += whole ? 1 : 0;
                    chain[seed] += whole ? 1 : 0;
                }
            });
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"T {format}/{bytes}/{a[2]}/{ppm} | {cnr:F1} | 200 | {atStart[0]} | {chain[0]} | {string.Join(",", atStart.Skip(1))} | {string.Join(",", chain.Skip(1))}"));
        }
    }

    /// <summary>The audio as a sender whose clock is off by <paramref name="ppm"/> parts in a million gives it (linear interpolation between a windowed-sinc's neighbours is not needed at these offsets: a cubic through four samples).</summary>
    private static float[] Clocked(float[] audio, double ppm)
    {
        if (ppm == 0)
        {
            return audio;
        }

        var output = new float[audio.Length];
        for (int i = 0; i < output.Length; i++)
        {
            double at = i * (1 + (ppm * 1e-6));
            int n = (int)Math.Floor(at);
            double f = at - n;
            double Sample(int j) => j < 0 || j >= audio.Length ? 0 : audio[j];
            double p0 = Sample(n - 1), p1 = Sample(n), p2 = Sample(n + 1), p3 = Sample(n + 2);
            output[i] = (float)(p1 + (0.5 * f * (p2 - p0 + (f * ((2 * p0) - (5 * p1) + (4 * p2) - p3 + (f * ((3 * (p1 - p2)) + p3 - p0)))))));
        }

        return output;
    }
}
