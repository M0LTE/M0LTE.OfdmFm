using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements for the wire format of M0LTE.OfdmFm#158, behind <c>SM_WIRE_LAB=1</c> (minutes of processor time): what the four extra header bits cost
/// in header reach on each opening, the decode threshold of formats on the new tone sets beside the nearest format of the first list, and how the
/// narrowest tone set holds timing against a clock offset. Nothing here is asserted beyond sanity: the figures go in the pull request. Each line is
/// printed and, when SM_HOSTILE_OUT names a file, collected there.
/// </summary>
public class WireFormatLab
{
    private static void Gate() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_WIRE_LAB") != "1", "set SM_WIRE_LAB=1: the wire format's header reach and threshold measurements, minutes of processor time");

    private static string F(double v, string format = "F2") => v.ToString(format, CultureInfo.InvariantCulture);

    private static int Trials => int.TryParse(Environment.GetEnvironmentVariable("SM_WIRE_TRIALS"), out int n) ? n : 4000;

    // ---- header reach: 51 bits against 55 ----

    /// <summary>
    /// The header read rate of version 1's 55 bits and version 0's 51 on each opening, over a ladder of noise levels a quarter of a decibel apart around
    /// the level where half are read. Each trial is a lone report with random fields, rendered both ways, under the same noise, and read by the header
    /// reader from the true start. "Read" is the reader's own gate: the header's check passes; a read that passes with the wrong fields is counted apart.
    /// The level is the signal to noise ratio on each of the opening's tones.
    /// </summary>
    [Theory]
    [InlineData(FormatOpening.Full)]
    [InlineData(FormatOpening.UpTo3000Hz)]
    [InlineData(FormatOpening.UpTo1500Hz)]
    public void Header_Read_Rate_For_51_And_55_Bits(FormatOpening opening)
    {
        Gate();
        int trials = Trials;
        int tones = HeaderReader.OpeningCarriers(opening);
        int samples = HeaderReader.OpeningSamples(opening);

        // A coarse pass finds where half are read; the fine ladder is laid about it.
        double centre = Centre(opening, tones, samples);
        double[] levels = [.. Enumerable.Range(-10, 21).Select(i => centre + (0.25 * i))];
        var read = new int[2, levels.Length];
        var wrong = new int[2, levels.Length];
        Parallel.For(0, trials, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 6) }, () => new Bench(samples), (k, _, bench) =>
        {
            bench.Render(opening, k);
            for (int l = 0; l < levels.Length; l++)
            {
                for (int v = 0; v < 2; v++)
                {
                    int outcome = bench.Read(opening, v, tones, levels[l], (k * 1000) + l);
                    if (outcome >= 1)
                    {
                        Interlocked.Increment(ref read[v, l]);
                    }

                    if (outcome == 2)
                    {
                        Interlocked.Increment(ref wrong[v, l]);
                    }
                }
            }

            return bench;
        }, _ => { });

        for (int l = 0; l < levels.Length; l++)
        {
            Hostile.Say($"HDRREACH opening={opening} tones={tones} snr={F(levels[l])} trials={trials} read51={read[0, l]} read55={read[1, l]} wrong51={wrong[0, l]} wrong55={wrong[1, l]}");
        }

        foreach (double share in new[] { 0.5, 0.9, 0.99 })
        {
            double at51 = Crossing(levels, l => read[0, l] / (double)trials, share);
            double at55 = Crossing(levels, l => read[1, l] / (double)trials, share);
            Hostile.Say($"HDRCOST opening={opening} share={F(share)} snr51={F(at51)} snr55={F(at55)} cost_db={F(at55 - at51)}");
        }

        read[1, levels.Length - 1].Should().BeGreaterThan(read[1, 0], "the ladder spans the waterfall");
    }

    private static double Centre(FormatOpening opening, int tones, int samples)
    {
        var bench = new Bench(samples);
        double lo = -20;
        double hi = 20;
        while (hi - lo > 0.5)
        {
            double mid = (lo + hi) / 2;
            int ok = 0;
            for (int k = 0; k < 60; k++)
            {
                bench.Render(opening, 5_000_000 + k);
                if (bench.Read(opening, 1, tones, mid, 7_000_000 + k) == 1)
                {
                    ok++;
                }
            }

            if (ok >= 30)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return Math.Round(hi * 4) / 4;
    }

    // The level at which the read share first reaches the given share, straight between the two ladder points either side.
    private static double Crossing(double[] levels, Func<int, double> share, double want)
    {
        for (int l = 1; l < levels.Length; l++)
        {
            double a = share(l - 1);
            double b = share(l);
            if (a < want && b >= want)
            {
                return levels[l - 1] + ((want - a) / (b - a) * (levels[l] - levels[l - 1]));
            }
        }

        return double.NaN;
    }

    private sealed class Bench(int samples)
    {
        private readonly BurstRenderer _renderer = new(0) { AllowVersion0 = true };
        private readonly HeaderReader[] _readers = [new HeaderReader { Version0 = true }, new HeaderReader()];
        private readonly float[][] _clean = [new float[samples], new float[samples]];
        private readonly double[] _power = new double[2];
        private readonly float[] _noisy = new float[samples];
        private readonly BurstHeader[] _sent = new BurstHeader[2];

        public void Render(FormatOpening opening, int seed)
        {
            var rng = new Random(seed);
            BurstHeader header = BurstHeader.Report(1 + rng.Next(63), 1 + rng.Next(63), FirstList.Old(rng.Next(256)), rng.Next(2) == 0);
            _sent[0] = header.Version0();
            _sent[1] = header;
            for (int v = 0; v < 2; v++)
            {
                _renderer.RenderReport(_sent[v], opening, 0.0, _clean[v]);
                double sum = 0;
                foreach (float x in _clean[v])
                {
                    sum += (double)x * x;
                }

                _power[v] = sum / _clean[v].Length;
            }
        }

        /// <summary>0: not read. 1: read as sent. 2: the check passed on the wrong fields.</summary>
        public int Read(FormatOpening opening, int version, int tones, double snrDb, int noiseSeed)
        {
            // White noise over the whole 24 kHz whose share of one of the transform's 1024 bins is snrDb under a tone's power.
            double sigma = Math.Sqrt(_power[version] * 1024 / tones / Math.Pow(10, snrDb / 10));
            var rng = new Random(noiseSeed);
            float[] clean = _clean[version];
            for (int i = 0; i < clean.Length; i++)
            {
                double u = 1.0 - rng.NextDouble();
                double w = rng.NextDouble();
                _noisy[i] = clean[i] + (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * w));
            }

            if (!_readers[version].TryRead(_noisy, 0, opening, out BurstHeader got))
            {
                return 0;
            }

            return got == _sent[version] ? 1 : 2;
        }
    }

    // ---- what a clean burst measures with either header ----

    /// <summary>
    /// The mean measured quality of a clean burst (the simulator's own link: FM-shaped noise of 0.004 rms) with version 0's header and with version 1's,
    /// the same payload, over several headers. At 70 dB and more the figure is what is left over after the receiver rebuilds the burst, so it moves
    /// with the header's own bits; this shows by how much, and whether version 1 reads differently from version 0 beyond that.
    /// </summary>
    [Theory]
    [InlineData(416, 20)]
    [InlineData(416, 44)]
    [InlineData(12, 8)]
    [InlineData(236, 12)]
    public void Clean_Burst_Quality_With_Either_Header(int format, int symbols)
    {
        Gate();
        FormatSpec spec = StandardFormats.Describe(format);
        var renderer = new BurstRenderer { AllowVersion0 = true };
        var receiver = new TrackedReceiver();
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        var sums = new double[2];
        var squares = new double[2];
        const int Headers = 24;
        for (int k = 0; k < Headers; k++)
        {
            var rng = new Random(600 + k);
            var payload = new byte[PayloadCodec.Capacity(format, symbols)];
            rng.NextBytes(payload);
            BurstHeader header = BurstHeader.Data(1 + rng.Next(63), 1 + rng.Next(63), format, symbols, rng.Next(16));
            var line = new System.Text.StringBuilder();
            for (int v = 0; v < 2; v++)
            {
                BurstHeader h = v == 0 ? header.Version0() : header;
                var audio = new float[renderer.SamplesFor(format, symbols) + 2400];
                renderer.RenderData(h, payload, audio);
                new FmNoise(900 + k, 0.004).AddTo(audio);
                int count = BurstHeaderCodec.WriteAny(h, bits);
                PayloadReceiveResult r = receiver.Receive(audio, renderer.LeadSamples, h, bits.AsSpan(0, count), new byte[PayloadReceiver.PayloadRoom(h)]);
                r.CheckPassed.Should().BeTrue();
                double mean = 0;
                for (int c = spec.FirstCarrier; c < spec.FirstCarrier + spec.Carriers; c++)
                {
                    mean += 10 * Math.Log10(receiver.Quality[c]);
                }

                mean /= spec.Carriers;
                sums[v] += mean;
                squares[v] += mean * mean;
                line.Append(v == 0 ? $" v0={F(mean)}" : $" v1={F(mean)}");
            }

            Hostile.Say($"CLEANQ format={format} symbols={symbols} header={k}{line}");
        }

        double Mean(int v) => sums[v] / Headers;
        double Spread(int v) => Math.Sqrt(Math.Max(0, (squares[v] / Headers) - (Mean(v) * Mean(v))));
        Hostile.Say($"CLEANQSUM format={format} symbols={symbols} headers={Headers} v0_mean={F(Mean(0))} v0_sd={F(Spread(0))} v1_mean={F(Mean(1))} v1_sd={F(Spread(1))} difference={F(Mean(1) - Mean(0))}");
    }

    // ---- decode thresholds on the new tone sets ----

    /// <summary>
    /// The decode threshold (the signal to noise ratio on each payload tone at which half of 32 seeded bursts decode, as <see cref="SuddenBench.Threshold"/>
    /// measures it) of formats on tone sets the first list did not have, each beside the format of the first list at the same rung whose top is the
    /// nearest at or above it. A raised low edge or a new top that cost anything would show as a higher threshold.
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(16)]
    [InlineData(22)]
    [InlineData(27)]
    public void Thresholds_On_New_Tone_Sets_Beside_The_Nearest_Old_Format(int rung)
    {
        Gate();
        int[] nextWiderOld = [0, 1, 1, 3, 3, 5, 5, 7, 7, 7, 7, 11, 11, 13, 13, 15];
        var olds = new Dictionary<int, double>();
        double Old(int top)
        {
            int format = StandardFormats.Number(0, nextWiderOld[top], rung);
            if (!olds.TryGetValue(format, out double t))
            {
                t = SuddenBench.Threshold(format);
                olds[format] = t;
                FormatSpec s = StandardFormats.Describe(format);
                Hostile.Say($"THRESHOLD kind=old format={format} low=0 top={s.Top} rung={rung} bins={s.FirstBin}-{s.LastBin} tones={s.Carriers} kbit={F(s.KbitPerSecond)} threshold={F(t, "F1")}");
            }

            return t;
        }

        foreach ((int low, int top) in new[]
        {
            (0, 2), (0, 4), (0, 6), (0, 8), (0, 9), (0, 10), (0, 12), (0, 14),
            (1, 0), (2, 0), (3, 0), (1, 5), (3, 5), (1, 7), (2, 7), (3, 7), (3, 9), (1, 11), (3, 11), (1, 13), (2, 13), (3, 13), (3, 14), (1, 15), (2, 15), (3, 15),
        })
        {
            int format = StandardFormats.Number(low, top, rung);
            FormatSpec s = StandardFormats.Describe(format);
            double old = Old(top);
            double t = SuddenBench.Threshold(format);
            Hostile.Say($"THRESHOLD kind=new format={format} low={low} top={top} rung={rung} bins={s.FirstBin}-{s.LastBin} tones={s.Carriers} kbit={F(s.KbitPerSecond)} threshold={F(t, "F1")} old_format={StandardFormats.Number(0, nextWiderOld[top], rung)} old_threshold={F(old, "F1")} penalty_db={F(t - old, "F1")}");
            t.Should().BeLessThan(50, "format {0} decodes at some level", format);
        }
    }

    // ---- timing on the narrowest tone set ----

    /// <summary>
    /// The longest burst on the narrowest tone set (22 tones, 492 to 1000 Hz) and on the first list's narrowest (34 tones, 211 to 1000 Hz), under a clock
    /// offset: how many of 16 seeded bursts decode at each offset and each level over the format's threshold.
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(16)]
    [InlineData(22)]
    public void Long_Bursts_On_The_Narrowest_Tone_Sets_Against_A_Clock_Offset(int rung)
    {
        Gate();
        foreach (int low in new[] { 3, 0 })
        {
            int format = StandardFormats.Number(low, 15, rung);
            FormatSpec spec = StandardFormats.Describe(format);
            double threshold = SuddenBench.Threshold(format);
            foreach (double over in new[] { 2.0, 4.0, 8.0 })
            {
                foreach (double ppm in new[] { 0.0, 50.0, -100.0, 250.0, 950.0 })
                {
                    int ok = 0;
                    Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 6) }, () => new TrackedReceiver(), (k, _, receiver) =>
                    {
                        int overhead = 4 + PayloadCodec.AddressBlockSize(1, false) + 2;
                        var datagram = new byte[Math.Min(900, PayloadCodec.Capacity(format, StandardFormats.MaxSymbols) - overhead)];
                        new Random(3000 + k).NextBytes(datagram);
                        TestBurst burst = TestBurst.Data(2, 1, format, [datagram], symbols: StandardFormats.MaxSymbols);
                        double whole = threshold + over - (10 * Math.Log10(1024.0 / spec.Carriers));
                        float[] capture = Impaired(burst, ppm, whole, 4000 + k);
                        var bits = new byte[BurstHeaderCodec.HeaderBits];
                        BurstHeaderCodec.Write(burst.Header, bits);
                        if (receiver.Receive(capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, bits, new byte[PayloadReceiver.PayloadRoom(burst.Header)]).CheckPassed)
                        {
                            Interlocked.Increment(ref ok);
                        }

                        return receiver;
                    }, _ => { });
                    Hostile.Say($"LONGTIMING format={format} bins={spec.FirstBin}-{spec.LastBin} tones={spec.Carriers} rung={rung} threshold={F(threshold, "F1")} over_db={F(over, "F0")} ppm={F(ppm, "F0")} decoded={ok}/16");
                }
            }
        }
    }

    // As TrackedReceiverBenchmark.Impair with a noise seed of the caller's.
    private static float[] Impaired(TestBurst burst, double ppm, double snrDb, int seed)
    {
        float[] audio = burst.Audio;
        const int Pad = TrackedReceiverBenchmark.Pad;
        var padded = new float[audio.Length + (2 * Pad)];
        audio.CopyTo(padded, Pad);
        double power = 0;
        foreach (float v in audio.AsSpan(burst.Lead))
        {
            power += (double)v * v;
        }

        double sigma = Math.Sqrt(power / (audio.Length - burst.Lead)) / Math.Pow(10, snrDb / 20);
        double seconds = padded.Length / 48000.0;
        var output = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, [0.0, seconds], [0.0, ppm * 1e-6 * seconds], Pad + burst.Lead, output);
        var rng = new Random(seed);
        for (int i = 0; i < output.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            output[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }

        return output;
    }
}
