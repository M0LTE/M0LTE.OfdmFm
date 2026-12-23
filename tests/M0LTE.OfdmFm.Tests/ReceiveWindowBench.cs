using System.Globalization;
using System.Numerics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements for the receive window's slack (M0LTE.OfdmFm#152), not tests: one burst at a time through a filter at the transmitter or the receiver, read from the
/// start the finder gives ("before") and from the start a station chooses, <see cref="ReceiveWindow.Choose(TrackedReceiver, ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte})"/> ("after"); the same read from a swept offset about the found start; and the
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
            new("tx-hp300-rx-lp8k", T(hp300), a => new Filter(8000).Process(a), 0),
            new("tx-hp400-rx-lp8k", T(hp400), a => new Filter(8000).Process(a), 0),
            new("tx-wall-rx-lp8k", T(wall), a => new Filter(8000).Process(a), 64),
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

    /// <summary>Seeds 1 to 8, each case, level and format: the quality by region read from the found start and from the start a station chooses, with how many samples early that was on each seed.</summary>
    [Fact]
    public void Single_bursts()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] formats = Ints("SM_WINDOW_FORMATS", "20,26,152,185,192");
        double[] levels = Doubles("SM_WINDOW_LEVELS", "20,35,50");
        Hostile.Say("WINDOW case | level | format | found | start error | read | samples early | decoded | lowest 600-1800 | " + string.Join(" | ", Regions.Select(r => r.Name)));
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
                    var backs = new List<int>();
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
                        var bits = new byte[BurstHeaderCodec.HeaderBits];
                        BurstHeaderCodec.Write(burst.Header, bits);
                        int from = ReceiveWindow.Choose(receiver, s, hit.Index, burst.Header, bits);
                        backs.Add(hit.Index - from);
                        after.Add(SuddenBench.Receive(receiver, burst, s, from), receiver, spec.Carriers);
                    }

                    string err = errors.Count == 0 ? "-" : $"{errors.Min()}..{errors.Max()}";
                    string head = $"WINDOW {v.Name} | {Hostile.F(level, "0.#")} | {Label(format)} | {found}/8 | {err}";
                    string window = backs.Count == 0 ? "-" : string.Join(",", backs.Distinct().Order().Select(b => $"{b}x{backs.Count(x => x == b)}"));
                    Hostile.Say($"{head} | before | 0 | {before.Decoded}/8 | {before.PassbandLow()} | {before.Cells()}");
                    Hostile.Say($"{head} | after | {window} | {after.Decoded}/8 | {after.PassbandLow()} | {after.Cells()}");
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
    /// slack, the candidate whose opening reads best, and the fixed slack unless another candidate's opening reads better by a margin. Formats 0, 20, 128, 144 and 192 are sent 6 dB
    /// over full drive, where the opening's reading stops near 24 to 29 dB and the best-opening rule goes wrong; 152 and 216 are at 3 dB over and 26 at full drive, where it works. A station
    /// uses the best opening for the second group and the fixed slack for the first (<see cref="ReceiveWindow.Chosen"/>).
    /// </summary>
    [Fact]
    public void Choice()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        int[] candidates = Ints("SM_WINDOW_CANDIDATES", "0,10,20,30");
        double margin = Doubles("SM_WINDOW_MARGIN", "1.0")[0];
        (double Level, int[] Formats)[] plan =
        [
            (5, [0, 128, 192]), (12, [0, 128, 192]), (20, [20, 144, 152, 192, 216]), (35, [20, 26, 144, 152, 192, 216]), (50, [20, 26, 144, 152, 192, 216]),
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
    /// The choice at formats on the edge of decoding, where a fraction of a decibel shows as bursts: many seeded bursts of one format on one path at one level, each read at every
    /// candidate, counted as decoded under each rule. The rules: the found start; the fixed slack; the station's rule (the candidate whose opening's mean quality in decibels is best);
    /// and other figures from the same opening, to see whether any picks better: the mean in decibels of each tone's own miss before it is smoothed across tones; the total miss over
    /// all tones (which the worst tones dominate); the mean quality with a small penalty for each sample earlier; the total miss with each tone weighted by its signal (what is left
    /// over as a share of the power received, so dead tones count for little); the capacity the measured quality gives (bits a tone, capped at 10); and, where the opening has more than
    /// one training symbol, the quality from the training symbols after the first alone (each follows another symbol, where the first follows silence), else the station's figure. SM_WINDOW_PLAN is rows of path:level:format
    /// separated by semicolons; SM_WINDOW_SEEDS how many bursts (192); SM_WINDOW_SEED0 the first seed (1, and 1000 for a second set that no rule was chosen on).
    /// </summary>
    [Fact]
    public void Boundary()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        string plan = Environment.GetEnvironmentVariable("SM_WINDOW_PLAN")
            ?? "tx-hp300-rx-lp8k:35:28;rx-hp300-lp4k:36:28;tx-hp400-rx-lp8k:35:28;tx-wall-rx-lp8k:20:188;tx-wall-rx-lp8k:27:157;rx-wall:35:26;rx-lp4k:34:28";
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_WINDOW_SEEDS"), out int n) ? n : 192;
        int seed0 = int.TryParse(Environment.GetEnvironmentVariable("SM_WINDOW_SEED0"), out int z) ? z : 1;
        int[] candidates = [.. ReceiveWindow.Candidates];
        string[] rules = ["found start", "fixed slack", "best opening (the station)", "best unsmoothed", "least total miss", "best opening less 0.05 dB per 10 early", "least miss weighted by signal", "most capacity", "later training symbols"];
        Hostile.Say($"BOUNDARY first seed {seed0} | path | level | format | bursts found | " + string.Join(" | ", rules) + " | picks by the station (0/10/20/30) | picks, unsmoothed | picks, total miss | picks, weighted miss | picks that a search at every start would change");
        Variant[] all = Variants();
        foreach (string row in plan.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = row.Split(':');
            Variant v = all.Single(x => x.Name == parts[0]);
            double level = double.Parse(parts[1], CultureInfo.InvariantCulture);
            int format = int.Parse(parts[2], CultureInfo.InvariantCulture);
            FormatSpec spec = StandardFormats.Describe(format);
            int tones = HeaderReader.OpeningCarriers(spec.Opening);
            var decoded = new int[rules.Length];
            var picks = new int[4][];
            for (int i = 0; i < 4; i++)
            {
                picks[i] = new int[candidates.Length];
            }

            int found = 0;
            int searched = 0;
            object gate = new();
            Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = Threads }, () => (new TrackedReceiver(), new PayloadReceiver(), new double[BurstRenderer.Carriers]), (k, _, tools) =>
            {
                int seed = seed0 + k;
                (TestBurst burst, float[] s, int expected) = Make(v, level, format, seed);
                if (Nearest(s, spec.Opening, expected) is not { } hit)
                {
                    return tools;
                }

                var bits = new byte[BurstHeaderCodec.HeaderBits];
                BurstHeaderCodec.Write(burst.Header, bits);
                OpeningMeasurer measurer = tools.Item2.Opening;
                var mean = new double[candidates.Length];
                var raw = new double[candidates.Length];
                var total = new double[candidates.Length];
                var weighted = new double[candidates.Length];
                var capacity = new double[candidates.Length];
                var later = new double[candidates.Length];
                var ok = new bool[candidates.Length];
                int training = HeaderReader.TrainingSymbolCount(spec.Opening);
                for (int i = 0; i < candidates.Length; i++)
                {
                    int from = hit.Index - candidates[i];
                    mean[i] = raw[i] = total[i] = weighted[i] = capacity[i] = later[i] = double.NegativeInfinity;

                    // Prepared afresh for each start, so each is measured with its own search for the header symbols' delay (the station searches once and reuses it).
                    measurer.Prepare(spec.Opening, spec.DriveDb, bits);
                    if (from >= 0 && measurer.MeasurePrepared(s, from, tools.Item3))
                    {
                        mean[i] = MeanDb(tools.Item3, tones);
                        ReadOnlySpan<double> miss = measurer.LastError;
                        double sumDb = 0;
                        double sum = 0;
                        for (int c = 0; c < miss.Length; c++)
                        {
                            sumDb += -10 * Math.Log10(Math.Max(miss[c], 1e-12));
                            sum += miss[c];
                        }

                        raw[i] = sumDb / miss.Length;
                        total[i] = -10 * Math.Log10(Math.Max(sum / miss.Length, 1e-12));
                        ReadOnlySpan<double> power = measurer.LastChannelPower;
                        double missPower = 0;
                        double signal = 0;
                        double bitsSum = 0;
                        for (int c = 0; c < miss.Length; c++)
                        {
                            missPower += miss[c] * power[c];
                            signal += power[c];
                            bitsSum += double.IsNaN(tools.Item3[c]) ? 0 : Math.Min(10, Math.Log2(1 + Math.Max(tools.Item3[c], 0)));
                        }

                        weighted[i] = -10 * Math.Log10(Math.Max(missPower / Math.Max(signal, 1e-30), 1e-12));
                        capacity[i] = bitsSum;
                        later[i] = mean[i];
                        if (training > 2)
                        {
                            // The channel on each tone from each training symbol after the first; their mean is the channel, their scatter about it the noise and whatever rings in from the symbol before.
                            ReadOnlySpan<double> yRe = measurer.LastCarriersReal;
                            ReadOnlySpan<double> yIm = measurer.LastCarriersImaginary;
                            ReadOnlySpan<double> xRe = measurer.KnownReal;
                            ReadOnlySpan<double> xIm = measurer.KnownImaginary;
                            double laterDb = 0;
                            var hr = new double[training];
                            var hi = new double[training];
                            for (int c = 0; c < tones; c++)
                            {
                                double mr = 0;
                                double mi = 0;
                                for (int r = 1; r < training; r++)
                                {
                                    int at = (r * BurstRenderer.Carriers) + c;
                                    double x2 = Math.Max((xRe[at] * xRe[at]) + (xIm[at] * xIm[at]), 1e-30);
                                    hr[r] = ((yRe[at] * xRe[at]) + (yIm[at] * xIm[at])) / x2;
                                    hi[r] = ((yIm[at] * xRe[at]) - (yRe[at] * xIm[at])) / x2;
                                    mr += hr[r];
                                    mi += hi[r];
                                }

                                mr /= training - 1;
                                mi /= training - 1;
                                double scatter = 0;
                                for (int r = 1; r < training; r++)
                                {
                                    scatter += ((hr[r] - mr) * (hr[r] - mr)) + ((hi[r] - mi) * (hi[r] - mi));
                                }

                                scatter /= training - 2;
                                laterDb += 10 * Math.Log10(Math.Max(((mr * mr) + (mi * mi)) / Math.Max(scatter, 1e-30), 1e-12));
                            }

                            later[i] = laterDb / tones;
                        }
                    }

                    ok[i] = from >= 0 && SuddenBench.Receive(tools.Item1, burst, s, from).Decoded;
                }

                static int Best(double[] x, int start, Func<int, double>? less = null)
                {
                    int best = start;
                    for (int i = 0; i < x.Length; i++)
                    {
                        if (x[i] - (less?.Invoke(i) ?? 0) > x[best] - (less?.Invoke(best) ?? 0))
                        {
                            best = i;
                        }
                    }

                    return best;
                }

                int slack = Array.IndexOf(candidates, ReceiveWindow.Slack);
                int station = Array.IndexOf(candidates, hit.Index - ReceiveWindow.Choose(tools.Item2, s, hit.Index, burst.Header, bits));
                int byRaw = Best(raw, slack);
                int byTotal = Best(total, slack);
                int penalised = Best(mean, slack, i => 0.05 * candidates[i] / 10);
                int[] chosen = [0, slack, station, byRaw, byTotal, penalised, Best(weighted, slack), Best(capacity, slack), Best(later, slack)];
                lock (gate)
                {
                    found++;
                    if (station != Best(mean, slack))
                    {
                        searched++;
                    }

                    for (int r = 0; r < chosen.Length; r++)
                    {
                        if (ok[chosen[r]])
                        {
                            decoded[r]++;
                        }
                    }

                    picks[0][station]++;
                    picks[1][byRaw]++;
                    picks[2][byTotal]++;
                    picks[3][chosen[6]]++;
                }

                return tools;
            }, _ => { });
            Hostile.Say($"BOUNDARY {seed0} | {v.Name} | {Hostile.F(level, "0.#")} | {Label(format)} | {found}/{seeds} | " + string.Join(" | ", decoded) + " | " + string.Join(" | ", picks.Select(p => string.Join("/", p))) + $" | {searched}");
        }
    }

    /// <summary>
    /// What the choice costs in processor time on the machine it is run on: one header read, one choice (the opening measured at each candidate) and one whole receive of a
    /// 16-symbol burst, for a format on each opening whose window is chosen. A figure to read, nothing is asserted.
    /// </summary>
    [Fact]
    public void Choice_cost()
    {
        Assert.SkipWhen(!Enabled, "set SM_WINDOW_BENCH=1");
        Hostile.Say("COST format | header read ms | window choice ms | receive of 16 symbols ms | choice as a share of the receive");
        var reader = new HeaderReader();
        var receiver = new TrackedReceiver();
        foreach (int format in new[] { 26, 152, 216 })
        {
            FormatSpec spec = StandardFormats.Describe(format);
            TestBurst burst = SuddenBench.Burst(format, 2, 900_001, 16, 16);
            var s = new float[burst.Audio.Length + 4800];
            burst.Audio.CopyTo(s, 0);
            new FmNoise(7001, NoiseFor(35)).AddTo(s);
            var bits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, bits);
            var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
            const int rounds = 200;
            for (int warm = 0; warm < 20; warm++)
            {
                reader.TryRead(s, burst.Lead, spec.Opening, out _);
                ReceiveWindow.Choose(receiver, s, burst.Lead, burst.Header, bits);
                receiver.Receive(s, burst.Lead, burst.Header, bits, payload);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < rounds; i++)
            {
                reader.TryRead(s, burst.Lead, spec.Opening, out _);
            }

            double read = watch.Elapsed.TotalMilliseconds / rounds;
            watch.Restart();
            for (int i = 0; i < rounds; i++)
            {
                ReceiveWindow.Choose(receiver, s, burst.Lead, burst.Header, bits);
            }

            double choose = watch.Elapsed.TotalMilliseconds / rounds;
            watch.Restart();
            for (int i = 0; i < 20; i++)
            {
                receiver.Receive(s, burst.Lead, burst.Header, bits, payload);
            }

            double receive = watch.Elapsed.TotalMilliseconds / 20;
            Hostile.Say($"COST {Label(format)} | {Hostile.F(read, "F2")} | {Hostile.F(choose, "F2")} | {Hostile.F(receive, "F1")} | {Hostile.F(100 * choose / receive)}%");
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
        int[] formats = Ints("SM_WINDOW_FORMATS", "0,128,192,24,152");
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
                    // The header is read from the slack; the payload from the start a station chooses once the header is in.
                    int window = ReceiveWindow.ReadFrom(hit.Index);
                    if (payload)
                    {
                        var bits = new byte[BurstHeaderCodec.HeaderBits];
                        BurstHeaderCodec.Write(a.Header, bits);
                        window = ReceiveWindow.Choose(tools.Item2, c, hit.Index, a.Header, bits);
                    }

                    bool w = Good(window);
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
