using System.Globalization;
using System.Text;
using M0LTE.Fm;
using M0LTE.OfdmFm;
using Packet.SoundModem.Modems;

// Modelled sensitivity figures for docs/sensitivity.md. Nothing here touches a radio or a sound card.
//   table                      the figure the recommender ranks each standard format by (not what a decode needs)
//   floor                      the noise floor used to set the model beside bench figures in dBm
//   reach [--threads n] [--only text]   carrier-to-noise at which bursts decode, OFDM-FM and 1200 baud AFSK, through one FM link model
//   timing FORMAT BYTES LINK FROM:TO:STEP THREADS [PPM]   the payload receiver alone and the whole chain, through the same link model
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

switch (args.Length > 0 ? args[0] : "")
{
    case "table":
        Tables.Print();
        return 0;
    case "floor":
        // The noise floor in the model's 16 kHz IF for a Tait TM8100's noise figure, worked from its published sensitivity (M0LTE.FmChannel).
        double figure = TaitTm8100.NoiseFigureDb(TaitBandwidth.Wide);
        double floor = LinkBudget.NoiseFloorDbm(16000, figure, SiteNoise.None, 145);
        Console.WriteLine($"noise figure {figure:0.0} dB, noise floor in 16 kHz {floor:0.0} dBm");
        return 0;
    case "reach":
        Reach.Run(args[1..]);
        return 0;
    case "timing":
        Timing.Run(args[1..]);
        return 0;
    default:
        Console.Error.WriteLine("usage: table | floor | reach [--threads n] [--only text,text] | timing FORMAT BYTES LINK FROM:TO:STEP THREADS [PPM]");
        return 2;
}

internal static class Tables
{
    /// <summary>
    /// The top edges of the first list's eight bands (8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz), widest first. The recommender still chooses only among those bands'
    /// 256 formats, all of which start at the first tone, so those are the ones listed here.
    /// </summary>
    private static readonly int[] Tops = [0, 1, 3, 5, 7, 11, 13, 15];

    /// <summary>The format number of band <paramref name="band"/> (0 to 7), rung <paramref name="rung"/>.</summary>
    public static int Of(int band, int rung) => StandardFormats.Number(0, Tops[band], rung);

    /// <summary>The least flat quality, dB on the library's scale, at which the format holds with no margin.</summary>
    public static double RequiredQualityDb(int format)
    {
        var quality = new double[StandardFormats.FullBandCarriers];
        double lo = -60;
        double hi = 60;
        while (hi - lo > 0.001)
        {
            double mid = (lo + hi) / 2;
            Array.Fill(quality, Math.Pow(10, mid / 10));
            if (StandardFormats.MarginDb(format, quality) >= 0)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return hi;
    }

    /// <summary>The same as a signal to noise ratio on the format's own carriers at the format's own drive.</summary>
    public static double OwnCarrierDb(int format)
    {
        FormatSpec s = StandardFormats.Describe(format);
        return RequiredQualityDb(format) + 10 * Math.Log10((double)StandardFormats.FullBandCarriers / s.Carriers) + s.DriveDb;
    }

    public static void Print()
    {
        string[] bands = ["8", "6.5", "5", "4", "3", "2", "1.5", "1"];
        int[] all = [.. Enumerable.Range(0, 8).SelectMany(b => Enumerable.Range(0, 32).Select(rung => Of(b, rung)))];
        Dictionary<int, double> need = all.ToDictionary(n => n, RequiredQualityDb);

        // The ladder a flat path can reach: a format no other format beats in both rate and quality needed.
        Console.WriteLine("### Flat-path ladder\n");
        Console.WriteLine("| Format | Band, kHz | Rate, kbit/s | Drive, dB | Ranking quality, dB | SNR on own carriers, dB |");
        Console.WriteLine("|---:|---:|---:|---:|---:|---:|");
        double best = double.PositiveInfinity;
        var ladder = new List<int>();
        foreach (int n in all.OrderByDescending(StandardFormats.Rate).ThenBy(n => need[n]).ThenBy(n => n))
        {
            if (need[n] < best - 0.01)
            {
                best = need[n];
                ladder.Add(n);
            }
        }

        ladder.Reverse();
        foreach (int n in ladder)
        {
            FormatSpec s = StandardFormats.Describe(n);
            Console.WriteLine($"| {n} | {bands[Array.IndexOf(Tops, s.Top)]} | {s.KbitPerSecond:0.00} | {s.DriveDb:0} | {need[n]:0.0} | {OwnCarrierDb(n):0.0} |");
        }

        Console.WriteLine($"\n{ladder.Count} formats.\n");
        Console.WriteLine("### The first list's 256 formats\n");
        Console.WriteLine("| Rung | SNR on own carriers, dB | " + string.Join(" | ", bands.Select((b, i) => $"{b} kHz ({Of(i, 0)}+)")) + " |");
        Console.WriteLine("|---:|---:|" + string.Concat(Enumerable.Repeat("---:|", 8)));
        for (int rung = 0; rung < 32; rung++)
        {
            var cells = Enumerable.Range(0, 8).Select(b => $"{StandardFormats.Rate(Of(b, rung)):0.00} @ {need[Of(b, rung)]:0.0}");
            var own = Enumerable.Range(0, 8).Select(b => OwnCarrierDb(Of(b, rung))).ToArray();
            if (own.Max() - own.Min() > 0.01)
            {
                throw new InvalidOperationException($"rung {rung}: the bands differ on own carriers");
            }

            Console.WriteLine($"| {rung} | {own[0]:0.0} | " + string.Join(" | ", cells) + " |");
        }
    }
}

internal sealed record Link(string Name, FmLinkProfile Profile);

internal sealed record Trial(bool Decoded, int Stage, double SignalDb);

internal abstract class Subject
{
    public required string Name { get; init; }

    public required Link Link { get; init; }

    public required int InfoBytes { get; init; }

    public double AirSeconds { get; protected set; }

    /// <summary>Where the search starts, dB.</summary>
    public required double StartCnrDb { get; init; }

    public abstract Trial Run(double cnrDb, int seed, int frame);

    /// <summary>An AX.25 UI frame: 16 bytes of header and the information field.</summary>
    protected byte[] Frame(int seed, int frame)
    {
        var bytes = new byte[16 + InfoBytes];
        new byte[] { 0x82, 0xA0, 0xA4, 0xA6, 0x40, 0x40, 0x60, 0x82, 0xA0, 0xA4, 0xA6, 0x40, 0x40, 0x61, 0x03, 0xF0 }.CopyTo(bytes, 0);
        new Random(seed * 100_003 + frame).NextBytes(bytes.AsSpan(16));
        return bytes;
    }

    protected float[] Channel(float[] audio, double cnrDb, int seed, int frame) =>
        new FmChannel(Link.Profile, 48000, seed * 1_000_003 + frame).Apply(audio, cnrDb, 0.5, 0.5);
}

internal sealed class OfdmSubject : Subject
{
    // Measures the opening for the receive window's choice, as a station's header job does.
    private readonly ThreadLocal<PayloadReceiver> _measurer = new(() => new PayloadReceiver());

    private readonly ThreadLocal<(BurstRenderer Renderer, HeaderReader Header, TrackedReceiver Receiver)> _tools =
        new(() => (new BurstRenderer(), new HeaderReader(), new TrackedReceiver()));

    private const int StationOverheadBytes = 4 + 9 + 2;

    public required int Format { get; init; }

    public Subject Ready()
    {
        // The air time of the burst a Station sends for this datagram, which carries more than the bare burst simulated here: up to
        // 4 bytes of prelude, 9 of address items and 2 of length (Station's datagram overhead).
        int symbols = PayloadCodec.SymbolsFor(Format, Frame(1, 0).Length + StationOverheadBytes)
            ?? PayloadCodec.SymbolsFor(Format, Frame(1, 0).Length + 2)!.Value;
        AirSeconds = new BurstRenderer().SamplesFor(Format, symbols) / 48000.0;
        return this;
    }

    private (BurstHeader Header, byte[] Payload, int Length) Burst(int seed, int frame)
    {
        byte[] datagram = Frame(seed, frame);
        var payload = new byte[datagram.Length + 64];
        int length = PayloadCodec.Pack(null, new[] { new ReadOnlyMemory<byte>(datagram) }, payload);
        int symbols = PayloadCodec.SymbolsFor(Format, length) ?? throw new InvalidOperationException($"format {Format} cannot carry {InfoBytes} bytes");
        return (BurstHeader.Data(1, 2, Format, symbols, 0), payload, length);
    }

    public override Trial Run(double cnrDb, int seed, int frame)
    {
        var (renderer, headerReader, receiver) = _tools.Value;
        var (header, payload, length) = Burst(seed, frame);
        var audio = new float[renderer.SamplesFor(Format, header.PayloadSymbols)];
        renderer.RenderData(header, payload.AsSpan(0, length), audio);
        float[] heard = Channel(audio, cnrDb, seed, frame);

        int stage = 0;
        foreach (BurstCandidate found in BurstFinder.Find(heard, StandardFormats.Describe(Format).Opening))
        {
            if (!headerReader.TryRead(heard, ReceiveWindow.ReadFrom(found.Index), StandardFormats.Describe(Format).Opening, out BurstHeader read)
                || read.Format != Format || read.PayloadSymbols != header.PayloadSymbols)
            {
                continue;
            }

            stage = 1;
            var received = new byte[PayloadReceiver.PayloadRoom(read)];
            PayloadReceiveResult result = receiver.Receive(heard, ReceiveWindow.Choose(_measurer.Value!, heard, found.Index, read, headerReader.Bits), read, headerReader.Bits, received);
            if (result.Accepted && result.CheckPassed && result.PayloadBytes >= length && received.AsSpan(0, length).SequenceEqual(payload.AsSpan(0, length)))
            {
                // The figure pdn-ofdm prints as "signal N dB": the mean over the format's carriers of the measured quality in dB.
                double signal = double.NaN;
                if (receiver.Quality.Length > 0)
                {
                    double sum = 0;
                    int carriers = StandardFormats.Describe(Format).Carriers;
                    for (int c = 0; c < carriers; c++)
                    {
                        sum += 10 * Math.Log10(Math.Max(receiver.Quality[c], 1e-12));
                    }

                    signal = sum / carriers;
                }

                return new Trial(true, 2, signal);
            }
        }

        return new Trial(false, stage, double.NaN);
    }
}

internal sealed class AfskSubject : Subject
{
    public required int TxDelayMs { get; init; }

    public required string Mode { get; init; }

    public Subject Ready()
    {
        AirSeconds = Render(Frame(1, 0)).Length / 48000.0;
        return this;
    }

    private float[] Render(byte[] frame)
    {
        float[] audio = ModemCatalog.CreateForChannel(Mode, 48000, static _ => { }).Modulate(frame, TxDelayMs);
        int first = Array.FindIndex(audio, v => v != 0);
        int last = Array.FindLastIndex(audio, v => v != 0);
        audio = audio[first..(last + 1)];

        // The same peak as an OFDM-FM burst's limit, so both reach the same peak deviation.
        float scale = 0.95f / audio.Max(Math.Abs);
        for (int i = 0; i < audio.Length; i++)
        {
            audio[i] *= scale;
        }

        return audio;
    }

    public override Trial Run(double cnrDb, int seed, int frame)
    {
        byte[] sent = Frame(seed, frame);
        float[] heard = Channel(Render(sent), cnrDb, seed, frame);
        bool decoded = false;
        IModem rx = ModemCatalog.CreateForChannel(Mode, 48000, got => decoded |= got.AsSpan().SequenceEqual(sent));
        for (int at = 0; at < heard.Length; at += 4800)
        {
            rx.Process(heard.AsSpan(at, Math.Min(4800, heard.Length - at)));
        }

        return new Trial(decoded, decoded ? 2 : 0, double.NaN);
    }
}

internal static class Reach
{
    private const int Seeds = 8;
    private const int FramesPerSeed = 25;
    private const double Step = 0.5;

    public static void Run(string[] args)
    {
        int threads = 8;
        string[] only = [];
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            if (args[i] == "--threads")
            {
                threads = int.Parse(args[i + 1]);
            }
            else if (args[i] == "--only")
            {
                only = args[i + 1].Split(',');
            }
        }

        Console.WriteLine("subject,link,info_bytes,air_s,cnr50_db,cnr90_db,cnr90_seed_min,cnr90_seed_max,frames_per_point,signal_db_at_90,goodput_at_90_bps,points");
        foreach (Subject subject in Subjects())
        {
            string key = $"{subject.Name}|{subject.Link.Name}|{subject.InfoBytes}";
            if (only.Length > 0 && !only.Any(key.Contains))
            {
                continue;
            }

            var started = DateTime.UtcNow;
            Console.WriteLine(Measure(subject, threads));
            Console.Error.WriteLine($"{key}: {(DateTime.UtcNow - started).TotalSeconds:0} s");
        }
    }

    private static Trial[] Point(Subject subject, double cnr, int frames, int threads)
    {
        var trials = new Trial[Seeds * frames];
        Parallel.For(0, trials.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, k =>
            trials[k] = subject.Run(cnr, 1 + k % Seeds, k / Seeds));
        return trials;
    }

    private static double Share(IEnumerable<Trial> trials) => trials.Average(t => t.Decoded ? 1.0 : 0.0);

    private static string Measure(Subject subject, int threads)
    {
        // Find the half-way level roughly (16 frames a point), then measure in full around it.
        double cnr = subject.StartCnrDb;
        while (Share(Point(subject, cnr, 2, threads)) < 0.5 && cnr < 50)
        {
            cnr += 1;
        }

        while (Share(Point(subject, cnr - 1, 2, threads)) >= 0.5 && cnr > -10)
        {
            cnr -= 1;
        }

        var points = new SortedDictionary<double, Trial[]> { [cnr - 0.5] = Point(subject, cnr - 0.5, FramesPerSeed, threads) };
        while (Share(points.First().Value) >= 0.5 && points.First().Key > -10)
        {
            double at = points.First().Key - Step;
            points[at] = Point(subject, at, FramesPerSeed, threads);
        }

        while ((Share(points.Last().Value) < 0.97 || Enumerable.Range(0, Seeds).Any(s => !points.Values.Any(t => Share(t.Where((_, k) => k % Seeds == s)) >= 0.9)))
            && points.Last().Key < 50 && points.Count < 40)
        {
            double at = points.Last().Key + Step;
            points[at] = Point(subject, at, FramesPerSeed, threads);
        }

        double half = Crossing(points, 0.5, t => true);
        double ninety = Crossing(points, 0.9, t => true);
        var perSeed = Enumerable.Range(0, Seeds).Select(s => Crossing(points, 0.9, k => k % Seeds == s)).ToArray();
        double signal = double.NaN;
        if (!double.IsNaN(ninety))
        {
            var near = points.OrderBy(p => Math.Abs(p.Key - ninety)).First().Value.Where(t => t.Decoded && !double.IsNaN(t.SignalDb)).ToArray();
            signal = near.Length > 0 ? near.Average(t => t.SignalDb) : double.NaN;
        }

        double goodput = 0.9 * 8 * subject.InfoBytes / subject.AirSeconds;
        string detail = string.Join(' ', points.Select(p =>
            $"{p.Key:0.0}:{p.Value.Count(t => t.Decoded)}/{p.Value.Length}" + (subject is OfdmSubject ? $"(header {p.Value.Count(t => t.Stage >= 1)})" : "")));
        return string.Create(CultureInfo.InvariantCulture,
            $"{subject.Name},{subject.Link.Name},{subject.InfoBytes},{subject.AirSeconds:0.000},{half:0.00},{ninety:0.00},{perSeed.Min():0.00},{perSeed.Max():0.00},{Seeds * FramesPerSeed},{signal:0.0},{goodput:0},{detail}");
    }

    /// <summary>
    /// The level at which the share decoded reaches <paramref name="share"/>: a rising curve is fitted to the measured points
    /// (isotonic regression, neighbours that go the wrong way pooled), then a straight line between the two points either side.
    /// </summary>
    private static double Crossing(SortedDictionary<double, Trial[]> points, double share, Func<int, bool> pick)
    {
        var blocks = new List<(double Sum, int Count)>();
        foreach (var (_, trials) in points)
        {
            (double Sum, int Count) block = (Share(trials.Where((_, k) => pick(k))), 1);
            while (blocks.Count > 0 && blocks[^1].Sum / blocks[^1].Count >= block.Sum / block.Count)
            {
                block = (block.Sum + blocks[^1].Sum, block.Count + blocks[^1].Count);
                blocks.RemoveAt(blocks.Count - 1);
            }

            blocks.Add(block);
        }

        double[] levels = [.. points.Keys];
        double[] fitted = [.. blocks.SelectMany(b => Enumerable.Repeat(b.Sum / b.Count, b.Count))];
        int at = Array.FindIndex(fitted, v => v >= share - 1e-9);
        return at < 0 ? double.NaN
            : at == 0 ? levels[0]
            : levels[at - 1] + (levels[at] - levels[at - 1]) * (share - fitted[at - 1]) / (fitted[at] - fitted[at - 1]);
    }

    private static IEnumerable<Subject> Subjects()
    {
        // One link for both: a 25 kHz channel, data port (flat audio, no emphasis), full scale audio = 5 kHz peak deviation,
        // hard limit there, 16 kHz IF, audio 20 Hz to 8 kHz. The others are variations on it.
        Link Flat(double deviation) => new($"data-{deviation / 1000:0}k", FmLinkProfile.DataPort(deviation, ifBandwidthHz: 16000) with { LimitAtDeviationHz = deviation });
        Link data5 = Flat(5000);
        Link data3 = Flat(3000);

        // Microphone path: no fixed gain into the limiter. Each burst's peak after pre-emphasis is set to the stated deviation.
        Link MicPeak(double deviation) => new($"mic-{deviation / 1000:0.#}k", FmLinkProfile.MicAndSpeaker(deviation, 16000));

        // AFSK with 300 ms of TXDELAY on every path; then on the main link with 88 ms, the same key-up allowance as an OFDM-FM burst's lead-in.
        foreach (int bytes in new[] { 128, 256 })
        {
            foreach (string mode in new[] { "afsk1200", "afsk1200-multi", "afsk1200-il2p", "afsk1200-fx25" })
            {
                // An FX.25 block cannot hold the 256 byte frame.
                if (mode == "afsk1200-fx25" && bytes == 256)
                {
                    continue;
                }

                foreach (Link link in new[] { data5, data3, MicPeak(5000), MicPeak(3500) })
                {
                    yield return new AfskSubject { Name = mode, Mode = mode, TxDelayMs = 300, Link = link, InfoBytes = bytes, StartCnrDb = 8 }.Ready();
                }

                yield return new AfskSubject { Name = $"{mode}@88", Mode = mode, TxDelayMs = 88, Link = data5, InfoBytes = bytes, StartCnrDb = 8 }.Ready();
            }
        }

        // First contact; the slowest format of each band; the flat-path ladder near each bench rate; some fast ones.
        int[] formats = [.. new[] { (6, 0), (7, 0), (5, 0), (4, 0), (3, 0), (2, 0), (1, 0), (0, 0), (6, 12), (5, 12), (4, 13), (3, 14), (2, 18), (1, 19), (0, 22), (0, 30) }.Select(f => Tables.Of(f.Item1, f.Item2))];
        foreach (int bytes in new[] { 128, 256 })
        {
            foreach (int format in formats)
            {
                // The 1 kHz band's slowest format carries at most 214 bytes in one burst.
                if (PayloadCodec.SymbolsFor(format, 16 + bytes + 4) is not null)
                {
                    yield return Ofdm(format, data5, bytes);
                }
            }

            foreach (int format in new[] { Tables.Of(6, 0), Tables.Of(6, 12) })
            {
                yield return Ofdm(format, data3, bytes);
            }
        }

        static Subject Ofdm(int format, Link link, int bytes)
        {
            double start = Tables.OwnCarrierDb(format) / 2 + 6;
            return new OfdmSubject { Name = $"ofdm-{format}", Format = format, Link = link, InfoBytes = bytes, StartCnrDb = Math.Round(start) }.Ready();
        }
    }
}
