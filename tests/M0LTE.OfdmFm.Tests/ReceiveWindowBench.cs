using System.Globalization;
using System.Numerics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements for the receive window's slack (M0LTE.OfdmFm#152), not tests: one burst at a time through a filter at the transmitter or the receiver, read from the
/// start the finder gives ("before") and from <see cref="ReceiveWindow.ReadFrom(int)"/> of it ("after"); the same read from a swept offset about the found start; and the
/// header and payload reach near threshold. Set SM_WINDOW_BENCH=1. SM_WINDOW_THREADS sets how many trials run side by side (6).
/// </summary>
/// <remarks>
/// The level is the signal to noise ratio on a carrier at 1 kHz for a full-band burst at full drive, in the sims' FM-shaped noise. A filter is applied as a real filter in
/// time or, for the "circular" cases, by multiplying each symbol's carriers by the filter's response, so that nothing rings from one symbol into the next: the difference
/// between the two is what the ringing costs. The wall is the Reading curve's 129-tap filter held to its target at 1 kHz.
/// </remarks>
public class ReceiveWindowBench
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;

    private static readonly (string Name, double From, double To)[] Regions =
        [("211-290", 200, 290), ("300-500", 300, 500), ("600-1800", 600, 1800), ("2.0-2.4k", 2000, 2400), ("2.4-2.6k", 2400, 2600), ("2.6-3.0k", 2600, 3000)];

    private static bool Enabled => Environment.GetEnvironmentVariable("SM_WINDOW_BENCH") == "1";

    private static int Threads => int.TryParse(Environment.GetEnvironmentVariable("SM_WINDOW_THREADS"), out int t) ? t : 6;

    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static int[] Ints(string name, string fallback) =>
        [.. (Environment.GetEnvironmentVariable(name) ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.Parse(x, CultureInfo.InvariantCulture))];

    private static double[] Doubles(string name, string fallback) =>
        [.. (Environment.GetEnvironmentVariable(name) ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture))];

    private sealed record Variant(string Name, Action<float[], int, int>? Tx, Action<float[]>? Rx, int Delay);

    /// <summary>The wall: the Reading curve's filter, scaled so that it meets its target (0 dB) at 1 kHz whatever the window left at zero.</summary>
    private static void Wall(float[] a)
    {
        UnlikeRadioCase.ReadingCurve.Build().Process(a);
        float scale = (float)(1.0 / WallGainAt1k.Value);
        for (int i = 0; i < a.Length; i++)
        {
            a[i] *= scale;
        }
    }

    private static readonly Lazy<double> WallGainAt1k = new(() =>
    {
        var h = new float[1024];
        h[0] = 1;
        UnlikeRadioCase.ReadingCurve.Build().Process(h);
        Complex sum = Complex.Zero;
        for (int n = 0; n < h.Length; n++)
        {
            sum += h[n] * Complex.FromPolarCoordinates(1, -2 * Math.PI * 1000.0 * n / 48000);
        }

        return sum.Magnitude;
    });

    private static Complex[] Response(Action<float[]> filter, int delay)
    {
        var h = new float[16384];
        h[0] = 1;
        filter(h);
        var r = new Complex[Fft];
        for (int k = 0; k <= Fft / 2; k++)
        {
            Complex sum = Complex.Zero;
            for (int n = 0; n < h.Length; n++)
            {
                sum += h[n] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * (n - delay) / Fft);
            }

            r[k] = sum;
            if (k > 0 && k < Fft / 2)
            {
                r[Fft - k] = Complex.Conjugate(sum);
            }
        }

        return r;
    }

    private static void Circular(float[] s, int start, int symbols, Complex[] response)
    {
        var re = new double[Fft];
        var im = new double[Fft];
        for (int k = 0; k < symbols; k++)
        {
            int at = start + (k * Sym) + Cp;
            for (int i = 0; i < Fft; i++)
            {
                re[i] = s[at + i];
                im[i] = 0;
            }

            RealFft.Forward(re, im);
            for (int i = 0; i < Fft; i++)
            {
                Complex v = new Complex(re[i], im[i]) * response[i];
                re[i] = v.Real;
                im[i] = v.Imaginary;
            }

            RealFft.Inverse(re, im);
            for (int i = 0; i < Fft; i++)
            {
                s[at + i] = (float)re[i];
            }

            for (int i = 0; i < Cp; i++)
            {
                s[at - Cp + i] = s[at + Fft - Cp + i];
            }
        }
    }

    private static Variant[] Variants()
    {
        Action<float[]> hp400 = a => new HighPass(400).Process(a);
        Action<float[]> hp300 = a => new HighPass(300).Process(a);
        Action<float[]> wall = Wall;
        Action<float[]> lp4k = a => new Filter(4000).Process(a);
        Action<float[]> hp300lp4k = a =>
        {
            new HighPass(300).Process(a);
            new Filter(4000).Process(a);
        };
        Action<float[], int, int> T(Action<float[]> f) => (a, _, _) => f(a);
        Action<float[], int, int> C(Complex[] r) => (a, start, symbols) => Circular(a, start, symbols, r);
        return
        [
            new("flat", null, null, 0),
            new("tx-hp300", T(hp300), null, 0),
            new("rx-hp300", null, hp300, 0),
            new("tx-hp400", T(hp400), null, 0),
            new("rx-hp400", null, hp400, 0),
            new("tx-wall", T(wall), null, 64),
            new("rx-wall", null, wall, 64),
            new("rx-hp250", null, a => new HighPass(250).Process(a), 0),
            new("rx-hp500", null, a => new HighPass(500).Process(a), 0),
            new("rx-lp4k", null, lp4k, 0),
            new("rx-hp300-lp4k", null, hp300lp4k, 0),
            new("tx-hp300-rx-lp4k", T(hp300), lp4k, 0),
            new("tx-hp300-circular", C(Response(hp300, 0)), null, 0),
            new("tx-hp400-circular", C(Response(hp400, 0)), null, 0),
            new("tx-wall-circular", C(Response(wall, 64)), null, 0),
        ];
    }

    private static IEnumerable<Variant> Chosen(string fallback)
    {
        string[] only = (Environment.GetEnvironmentVariable("SM_WINDOW_CASES") ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries);
        return Variants().Where(v => only.Contains(v.Name));
    }

    /// <summary>One seeded burst through a variant at a level: the capture and where its first training sample truly is.</summary>
    private static (TestBurst Burst, float[] Capture, int Expected) Make(Variant v, double level, int format, int seed)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        TestBurst burst = SuddenBench.Burst(format, 2, 900_000 + seed, 8, 16);
        var s = new float[burst.Audio.Length + 4800];
        burst.Audio.CopyTo(s, 0);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        v.Tx?.Invoke(s, burst.Lead, known + burst.Header.PayloadSymbols);
        new FmNoise(7000 + seed, NoiseFor(level)).AddTo(s);
        v.Rx?.Invoke(s);
        return (burst, s, burst.Lead + v.Delay);
    }

    private static BurstCandidate? Nearest(float[] capture, FormatOpening opening, int expected)
    {
        BurstCandidate? best = null;
        foreach (BurstCandidate c in BurstFinder.Find(capture, opening))
        {
            if (Math.Abs(c.Index - expected) < Sym && (best is not { } b || Math.Abs(c.Index - expected) < Math.Abs(b.Index - expected)))
            {
                best = c;
            }
        }

        return best;
    }

    /// <summary>The median quality, in dB, of the format's carriers in each region; NaN where the format has none there.</summary>
    private static double[] RegionMedians(ReadOnlySpan<double> q, int carriers)
    {
        var result = new double[Regions.Length];
        for (int r = 0; r < Regions.Length; r++)
        {
            var vals = new List<double>();
            for (int c = 0; c < carriers; c++)
            {
                double hz = (BurstRenderer.FirstBin + c) * 48000.0 / Fft;
                if (hz >= Regions[r].From && hz <= Regions[r].To && !double.IsNaN(q[c]))
                {
                    vals.Add(10 * Math.Log10(Math.Max(q[c], 1e-12)));
                }
            }

            vals.Sort();
            result[r] = vals.Count == 0 ? double.NaN : vals[vals.Count / 2];
        }

        return result;
    }

    private sealed class Tally
    {
        public int Decoded;
        public readonly List<double>[] Sums = [.. Regions.Select(_ => new List<double>())];

        public void Add(SuddenBench.Heard heard, TrackedReceiver receiver, int carriers)
        {
            if (!heard.Decoded)
            {
                return;
            }

            Decoded++;
            double[] m = RegionMedians(receiver.Quality, carriers);
            for (int r = 0; r < m.Length; r++)
            {
                if (!double.IsNaN(m[r]))
                {
                    Sums[r].Add(m[r]);
                }
            }
        }

        public string Cells() => string.Join(" | ", Sums.Select(x => x.Count == 0 ? "-" : Hostile.F(x.Average())));

        public string PassbandLow() => Sums[2].Count == 0 ? "-" : Hostile.F(Sums[2].Min());
    }

    private static string Label(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        return string.Create(CultureInfo.InvariantCulture, $"{format} ({spec.TopHz / 1000:0.#}k r{spec.Rung})");
    }

    /// <summary>Seeds 1 to 8, each case, level and format: the quality by region read from the found start and from the window's start.</summary>
    [Fact]
    public void Single_bursts()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] formats = Ints("SM_WINDOW_FORMATS", "20,152,185,192");
        double[] levels = Doubles("SM_WINDOW_LEVELS", "20,35,50");
        Hostile.Say("WINDOW case | level | format | found | start error | read | decoded | lowest 600-1800 | " + string.Join(" | ", Regions.Select(r => r.Name)));
        var receiver = new TrackedReceiver();
        foreach (Variant v in Chosen("flat,tx-hp300,rx-hp300,tx-hp400,rx-hp400,tx-wall,rx-wall,rx-lp4k,rx-hp300-lp4k,tx-hp300-rx-lp4k"))
        {
            foreach (double level in levels)
            {
                foreach (int format in formats)
                {
                    FormatSpec spec = StandardFormats.Describe(format);
                    int found = 0;
                    var errors = new List<int>();
                    var before = new Tally();
                    var after = new Tally();
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        (TestBurst burst, float[] s, int expected) = Make(v, level, format, seed);
                        if (Nearest(s, spec.Opening, expected) is not { } hit)
                        {
                            continue;
                        }

                        found++;
                        errors.Add(hit.Index - expected);
                        before.Add(SuddenBench.Receive(receiver, burst, s, hit.Index), receiver, spec.Carriers);
                        after.Add(SuddenBench.Receive(receiver, burst, s, ReceiveWindow.ReadFrom(hit.Index)), receiver, spec.Carriers);
                    }

                    string err = errors.Count == 0 ? "-" : $"{errors.Min()}..{errors.Max()}";
                    string head = $"WINDOW {v.Name} | {Hostile.F(level, "0.#")} | {Label(format)} | {found}/8 | {err}";
                    Hostile.Say($"{head} | before | {before.Decoded}/8 | {before.PassbandLow()} | {before.Cells()}");
                    Hostile.Say($"{head} | after | {after.Decoded}/8 | {after.PassbandLow()} | {after.Cells()}");
                }
            }
        }
    }

    /// <summary>
    /// Seeds 1 to 8: the burst read from the found start plus an offset, for each offset. Offset 0 is the read without the slack and minus <see cref="ReceiveWindow.Slack"/>
    /// the read with it, so a row shows what a late start costs, what the slack buys and how early a start may be before the path's own ringing costs.
    /// </summary>
    [Fact]
    public void Offset_sweep()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] formats = Ints("SM_WINDOW_FORMATS", "20,152,192");
        double[] levels = Doubles("SM_WINDOW_LEVELS", "35,50");
        int[] offsets = Ints("SM_WINDOW_OFFSETS", "-48,-40,-32,-28,-24,-20,-16,-12,-8,-4,0,4,8,16");
        Hostile.Say("SWEEP case | level | format | start error | region | " + string.Join(" | ", offsets.Select(o => o.ToString(CultureInfo.InvariantCulture))));
        var receiver = new TrackedReceiver();
        foreach (Variant v in Chosen("flat,tx-hp300,rx-hp300,tx-hp400,rx-hp400,tx-wall,rx-wall,rx-lp4k,rx-hp300-lp4k,tx-hp300-rx-lp4k,tx-hp300-circular,tx-hp400-circular,tx-wall-circular"))
        {
            foreach (double level in levels)
            {
                foreach (int format in formats)
                {
                    FormatSpec spec = StandardFormats.Describe(format);
                    var tallies = offsets.Select(_ => new Tally()).ToArray();
                    var errors = new List<int>();
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        (TestBurst burst, float[] s, int expected) = Make(v, level, format, seed);
                        if (Nearest(s, spec.Opening, expected) is not { } hit)
                        {
                            continue;
                        }

                        errors.Add(hit.Index - expected);
                        for (int i = 0; i < offsets.Length; i++)
                        {
                            tallies[i].Add(SuddenBench.Receive(receiver, burst, s, hit.Index + offsets[i]), receiver, spec.Carriers);
                        }
                    }

                    string err = errors.Count == 0 ? "-" : $"{errors.Min()}..{errors.Max()}";
                    string head = $"SWEEP {v.Name} | {Hostile.F(level, "0.#")} | {Label(format)} | {err}";
                    Hostile.Say($"{head} | decoded | " + string.Join(" | ", tallies.Select(t => $"{t.Decoded}/8")));
                    for (int r = 0; r < Regions.Length; r++)
                    {
                        if (tallies.All(t => t.Sums[r].Count == 0))
                        {
                            continue;
                        }

                        Hostile.Say($"{head} | {Regions[r].Name} | " + string.Join(" | ", tallies.Select(t => t.Sums[r].Count == 0 ? "-" : Hostile.F(t.Sums[r].Average()))));
                    }
                }
            }
        }
    }

    private static double MeanDb(ReadOnlySpan<double> q, int carriers)
    {
        double sum = 0;
        int n = 0;
        for (int c = 0; c < carriers && c < q.Length; c++)
        {
            if (!double.IsNaN(q[c]))
            {
                sum += 10 * Math.Log10(Math.Max(q[c], 1e-12));
                n++;
            }
        }

        return n == 0 ? double.NaN : sum / n;
    }

    /// <summary>
    /// Seeds 1 to 8: for a window chosen burst by burst instead of a fixed slack. At each candidate (samples before the found start) the opening's mean quality, which a
    /// receiver could measure before the payload, and the payload's mean quality, which is what the choice is for. Then what each rule would have picked and got: the fixed
    /// slack, the candidate whose opening reads best, and the fixed slack unless another candidate's opening reads better by a margin.
    /// </summary>
    [Fact]
    public void Choice()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] candidates = Ints("SM_WINDOW_CANDIDATES", "0,10,20,30");
        double margin = Doubles("SM_WINDOW_MARGIN", "1.0")[0];
        (double Level, int[] Formats)[] plan =
        [
            (5, [0, 128, 192]), (12, [0, 128, 192]), (20, [20, 152, 192]), (35, [20, 152, 192]), (50, [20, 152, 192]),
        ];
        Hostile.Say("CHOICE case | level | format | start error | what | " + string.Join(" | ", candidates.Select(c => $"{c} early")) + " | fixed | best opening | fixed unless better by margin | picks (best opening) | picks (margin)");
        var receiver = new TrackedReceiver();
        var q = new double[BurstRenderer.Carriers];
        int fixedAt = Array.IndexOf(candidates, ReceiveWindow.Slack);
        foreach (Variant v in Chosen("flat,tx-hp300,rx-hp300,tx-hp400,rx-hp400,tx-wall,rx-wall,rx-lp4k,rx-hp300-lp4k"))
        {
            foreach ((double level, int[] formats) in plan)
            {
                foreach (int format in formats)
                {
                    FormatSpec spec = StandardFormats.Describe(format);
                    int openingCarriers = HeaderReader.OpeningCarriers(spec.Opening);
                    var opening = candidates.Select(_ => new List<double>()).ToArray();
                    var payload = candidates.Select(_ => new List<double>()).ToArray();
                    var decoded = new int[candidates.Length];
                    var errors = new List<int>();
                    var got = new List<double>[3];
                    var ok = new int[3];
                    var picks = new int[2][];
                    picks[0] = new int[candidates.Length];
                    picks[1] = new int[candidates.Length];
                    for (int i = 0; i < 3; i++)
                    {
                        got[i] = [];
                    }

                    for (int seed = 1; seed <= 8; seed++)
                    {
                        (TestBurst burst, float[] s, int expected) = Make(v, level, format, seed);
                        if (Nearest(s, spec.Opening, expected) is not { } hit)
                        {
                            continue;
                        }

                        errors.Add(hit.Index - expected);
                        var bits = new byte[BurstHeaderCodec.HeaderBits];
                        BurstHeaderCodec.Write(burst.Header, bits);
                        var o = new double[candidates.Length];
                        var p = new double[candidates.Length];
                        for (int i = 0; i < candidates.Length; i++)
                        {
                            int from = hit.Index - candidates[i];
                            o[i] = receiver.MeasureOpening(s, from, burst.Header, bits, q) ? MeanDb(q, openingCarriers) : double.NaN;
                            SuddenBench.Heard heard = SuddenBench.Receive(receiver, burst, s, from);
                            p[i] = heard.Decoded ? MeanDb(receiver.Quality, spec.Carriers) : double.NaN;
                            if (!double.IsNaN(o[i]))
                            {
                                opening[i].Add(o[i]);
                            }

                            if (heard.Decoded)
                            {
                                decoded[i]++;
                                payload[i].Add(p[i]);
                            }
                        }

                        int best = 0;
                        for (int i = 1; i < candidates.Length; i++)
                        {
                            if (o[i] > o[best] || double.IsNaN(o[best]))
                            {
                                best = i;
                            }
                        }

                        int held = fixedAt;
                        if (!double.IsNaN(o[best]) && (double.IsNaN(o[fixedAt]) || o[best] >= o[fixedAt] + margin))
                        {
                            held = best;
                        }

                        picks[0][best]++;
                        picks[1][held]++;
                        int[] chosen = [fixedAt, best, held];
                        for (int r = 0; r < 3; r++)
                        {
                            if (!double.IsNaN(p[chosen[r]]))
                            {
                                ok[r]++;
                                got[r].Add(p[chosen[r]]);
                            }
                        }
                    }

                    string Avg(List<double> x) => x.Count == 0 ? "-" : Hostile.F(x.Average());
                    string err = errors.Count == 0 ? "-" : $"{errors.Min()}..{errors.Max()}";
                    string head = $"CHOICE {v.Name} | {Hostile.F(level, "0.#")} | {Label(format)} | {err}";
                    Hostile.Say($"{head} | opening dB | " + string.Join(" | ", opening.Select(Avg)) + " | | | | |");
                    Hostile.Say($"{head} | payload dB | " + string.Join(" | ", payload.Select(Avg)) + $" | {Avg(got[0])} | {Avg(got[1])} | {Avg(got[2])} | {string.Join("/", picks[0])} | {string.Join("/", picks[1])}");
                    Hostile.Say($"{head} | decoded | " + string.Join(" | ", decoded.Select(d => $"{d}/8")) + $" | {ok[0]}/8 | {ok[1]}/8 | {ok[2]}/8 | |");
                }
            }
        }
    }

    /// <summary>
    /// Weak signal: many seeded bursts in white noise at each signal to noise ratio (per payload carrier), about the level where half fail. For each, whether the header reads
    /// and whether the payload decodes, from the start the finder gives and from the window's start, on the same capture, so a difference of a few bursts in a thousand shows.
    /// SM_WINDOW_TRIALS sets the header trials at each level (2000); the payload takes a fifth as many.
    /// </summary>
    [Fact]
    public void Reach()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] formats = Ints("SM_WINDOW_FORMATS", "0,128,192");
        int trials = int.TryParse(Environment.GetEnvironmentVariable("SM_WINDOW_TRIALS"), out int n) ? n : 2000;
        Hostile.Say("REACH format | what | S/N dB | trials | found | before | after | only before | only after");
        foreach (int format in formats)
        {
            FormatSpec spec = StandardFormats.Describe(format);

            (int Found, int Before, int After, int OnlyBefore, int OnlyAfter) Run(double snr, int count, bool payload)
            {
                int found = 0;
                int before = 0;
                int after = 0;
                int onlyBefore = 0;
                int onlyAfter = 0;
                Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Threads }, () => (new HeaderReader(), new TrackedReceiver()), (k, _, tools) =>
                {
                    TestBurst a = SuddenBench.Burst(format, 2, 900_000 + (k % 64), 8, 16);
                    (float[] c, int start) = SuddenBench.Capture(a, snr, 800_000 + k);
                    if (Nearest(c, spec.Opening, start) is not { } hit)
                    {
                        return tools;
                    }

                    Interlocked.Increment(ref found);
                    bool Good(int from) => payload
                        ? SuddenBench.Receive(tools.Item2, a, c, from).Decoded
                        : tools.Item1.TryRead(c, from, spec.Opening, out BurstHeader read) && read == a.Header;
                    bool b = Good(hit.Index);
                    bool w = Good(ReceiveWindow.ReadFrom(hit.Index));
                    if (b)
                    {
                        Interlocked.Increment(ref before);
                    }

                    if (w)
                    {
                        Interlocked.Increment(ref after);
                    }

                    if (b && !w)
                    {
                        Interlocked.Increment(ref onlyBefore);
                    }

                    if (w && !b)
                    {
                        Interlocked.Increment(ref onlyAfter);
                    }

                    return tools;
                }, _ => { });
                return (found, before, after, onlyBefore, onlyAfter);
            }

            foreach (bool payload in new[] { false, true })
            {
                // The level where about half succeed, to the nearest decibel, from a coarse pass; then half-decibel steps 3 dB either side of it.
                int coarse = payload ? 48 : 96;
                double mid = 40;
                for (double snr = -24; snr <= 40; snr += 1)
                {
                    (_, int ok, _, _, _) = Run(snr, coarse, payload);
                    if (ok * 2 >= coarse)
                    {
                        mid = snr;
                        break;
                    }
                }

                int count = payload ? Math.Max(1, trials / 5) : trials;
                for (double snr = mid - 3; snr <= mid + 3.001; snr += 0.5)
                {
                    (int found, int before, int after, int onlyBefore, int onlyAfter) = Run(snr, count, payload);
                    Hostile.Say($"REACH {Label(format)} | {(payload ? "payload" : "header")} | {Hostile.F(snr)} | {count} | {found} | {before} | {after} | {onlyBefore} | {onlyAfter}");
                }
            }
        }
    }
}
