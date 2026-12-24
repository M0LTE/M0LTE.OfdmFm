using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements, not tests (M0LTE.OfdmFm#158, part 2): what settles the probe's length, detection limit and smoothing width, and how its figures agree with a payload's and an
/// opening's. Set SM_PROBE_BENCH to "target", "agreement", "clock", "edge", "noise", "kinds", "detect" or "shape". Every line goes through <see cref="Hostile.Say"/>; SM_HOSTILE_OUT names a file to keep them in.
/// </summary>
public class ProbeBench
{
    private const int Tones = 333;
    private static readonly double[] Levels = [-12, -8, 0, 8, 20];
    private static readonly double[] TargetLevels = [-12, -8, 0, 4, 8, 20, 28, 35];
    private static readonly int[] Lengths = [2, 4, 6];
    private static readonly int[] Halves = [3, 5, 8];
    private static readonly double[] Offsets = [0, 50, 100, 200];
    private static readonly int[] TopBins = ProbeFormats.TopBins;
    private static readonly int[] LowBins = ProbeFormats.LowBins;

    private static string Part => Environment.GetEnvironmentVariable("SM_PROBE_BENCH") ?? "";

    private static string F(double v, string f = "F2") => v.ToString(f, CultureInfo.InvariantCulture);

    /// <summary>
    /// The target of the design: with 3 dB of margin asked, how much true margin the format picked from one probe really has, and how much slower it is than the format
    /// the true response picks. Judged on the design's 2048 formats with its dead-tone arithmetic (<see cref="ProbeFormats"/>). Each probe follows a first-contact burst;
    /// the burst is found by the finder, read from 20 samples before that, and the probe is measured from where the payload's tracking ended. Noise seeds are independent
    /// from case to case. A line a probe, and for the present 256 formats (which the library can render) how often each format picked really decodes on that path and level.
    /// </summary>
    [Fact]
    public void Target()
    {
        Assert.SkipWhen(Part != "target", "set SM_PROBE_BENCH=target");
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? string.Join(",", ProbeChannel.Paths)).Split(',');
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_SEEDS"), out int n) ? n : 32;
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_THREADS"), out int th) ? th : 4;
        string[] kinds = (Environment.GetEnvironmentVariable("SM_PROBE_KINDS") ?? "built").Split(',');
        int[] widths = (Environment.GetEnvironmentVariable("SM_PROBE_WIDTHS") ?? "333,56,34").Split(',').Select(int.Parse).ToArray();
        double[] levels = (Environment.GetEnvironmentVariable("SM_PROBE_LEVELS") ?? string.Join(",", TargetLevels.Select(l => l.ToString(CultureInfo.InvariantCulture)))).Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var jobs = new List<(string Path, bool LowPass)>();
        foreach (string p in paths)
        {
            jobs.Add((p, true));
            jobs.Add((p, false));
        }

        Hostile.Say("PICK kind | case | tones sent | ppm | level | seed | burst found | burst decoded, and m if the probe was measured or n if nothing was found | probe start error, samples | 2048 formats: rate over the true pick's, true margin dB | 256 formats: number, rate over the true pick's, true margin dB | top steps off, low steps off | the pick uses tones the sender did not send | the pick when the sender's limit is known (no format uses a tone it does not send): rate over the true pick's under the same rule, true margin dB, uses unsent tones");
        Hostile.Say("DECODE case | level | format | share of 16 bursts decoded | is the true response's pick");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            var channel = new ProbeChannel(job.Path, job.LowPass);
            var receiver = new TrackedReceiver();
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_001, 8, 16);
            FormatSpec spec = StandardFormats.Describe(StandardFormats.FirstContact);
            int burstSymbols = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening) + burst.Header.PayloadSymbols;
            var picked = new Dictionary<double, HashSet<int>>();
            var truePicks = new Dictionary<double, HashSet<int>>();
            var q = new double[Tones];
            var bound = new double[Tones];
            var upper = new double[Tones];
            foreach (ProbeKit.Kind kind in ProbeKit.Kinds.Value.Where(k => kinds.Contains(k.Name)))
            {
                ProbeMeasurer measurer = kind.Measurer();
                bool built = kind.Name == "built";
                foreach (int width in built ? widths : [333])
                {
                    foreach (double ppm in built ? Offsets : [50.0])
                    {
                        (float[] clean, int burstStart, int probeStart) = channel.Clean(burst, kind.Body(6, width), ppm);
                        foreach (double level in levels)
                        {
                            // What the true response supports from this sender: the tones it does not send are nothing.
                            double[] truth = channel.Truth(level);
                            for (int c = width; c < Tones; c++)
                            {
                                truth[c] = 0;
                            }

                            ProbeFormats.Format trueNew = ProbeFormats.Pick(truth, LinkAdaptation.MarginStart, old: false);
                            ProbeFormats.Format trueOld = ProbeFormats.Pick(truth, LinkAdaptation.MarginStart, old: true);
                            ProbeFormats.Format trueWithin = ProbeFormats.Pick(truth, LinkAdaptation.MarginStart, old: false, width - 1);
                            int trueTop = TopStep(truth, truth);
                            int trueLow = LowStep(truth, truth);
                            lock (picked)
                            {
                                if (!picked.ContainsKey(level))
                                {
                                    picked[level] = [];
                                    truePicks[level] = [];
                                }

                                picked[level].Add(trueOld.LibraryNumber);
                                truePicks[level].Add(trueOld.LibraryNumber);
                            }

                            for (int seed = 1; seed <= seeds; seed++)
                            {
                                float[] heard = channel.Heard(clean, level, Seed(channel.Name + kind.Name, width, ppm, level, seed));
                                int? found = ProbeChannel.Found(heard, spec.Opening, burstStart);
                                int at = found ?? burstStart;
                                bool decoded = SuddenBench.Receive(receiver, burst, heard, at - ProbeMeasurer.WindowSlack).Decoded;
                                int start = ProbeChannel.TrackedStart(receiver, at, burstSymbols);
                                bool measured = measurer.Measure(heard, start, 6, q, bound);
                                for (int c = 0; c < Tones; c++)
                                {
                                    upper[c] = q[c] > 0 ? q[c] : bound[c];
                                }

                                ProbeFormats.Format pickNew = ProbeFormats.Pick(q, LinkAdaptation.MarginStart, old: false);
                                ProbeFormats.Format pickOld = ProbeFormats.Pick(q, LinkAdaptation.MarginStart, old: true);
                                picked[level].Add(pickOld.LibraryNumber);

                                // The same pick by a receiver that knows the sender's limit (it has heard the sender announce it): no format may use a tone the sender does not send.
                                ProbeFormats.Format pickWithin = ProbeFormats.Pick(q, LinkAdaptation.MarginStart, old: false, width - 1);
                                Hostile.Say($"PICK {kind.Name} | {channel.Name} | {width} | {F(ppm, "F0")} | {F(level, "F0")} | {seed} | {(found is null ? 0 : 1)} | {(decoded ? 1 : 0)}{(measured ? "m" : "n")} | {start - probeStart} | {F(pickNew.Rate / trueNew.Rate, "F4")}, {F(ProbeFormats.Margin(pickNew, truth))} | {pickOld.LibraryNumber}, {F(pickOld.Rate / trueOld.Rate, "F4")}, {F(ProbeFormats.Margin(pickOld, truth))} | {TopStep(q, upper) - trueTop}, {LowStep(q, upper) - trueLow} | {(pickNew.To > width ? 1 : 0)} | {F(pickWithin.Rate / trueWithin.Rate, "F4")}, {F(ProbeFormats.Margin(pickWithin, truth))}, {(pickWithin.To > width ? 1 : 0)}");
                            }
                        }
                    }
                }
            }

            // Do the picks really decode? Sixteen bursts of each of the 256 formats that was picked on this path at this level, read as the station is to read them.
            foreach ((double level, HashSet<int> formats) in picked.OrderBy(k => k.Key))
            {
                foreach (int format in formats.Order())
                {
                    int ok = 0;
                    for (int i = 1; i <= 16; i++)
                    {
                        TestBurst b = SuddenBench.Burst(format, 2, 910_000 + i, 8, 16);
                        var s = new float[b.Audio.Length + 4800];
                        b.Audio.CopyTo(s, 0);
                        channel.Transmit(s);
                        float[] heard = channel.Heard(s, level, Seed(channel.Name + "decode", FirstList.ToOld(format), level, i));
                        int at = ProbeChannel.Found(heard, StandardFormats.Describe(format).Opening, b.Lead + channel.Delay) ?? (b.Lead + channel.Delay);
                        if (SuddenBench.Receive(receiver, b, heard, at - ProbeMeasurer.WindowSlack).Decoded)
                        {
                            ok++;
                        }
                    }

                    Hostile.Say($"DECODE {channel.Name} | {F(level, "F0")} | {format} | {F(ok / 16.0)} | {(truePicks[level].Contains(format) ? 1 : 0)}");
                }
            }
        });
    }


    private static double Median(List<double> v)
    {
        v.Sort();
        return v.Count == 0 ? double.NaN : (v.Count & 1) == 1 ? v[v.Count / 2] : (v[(v.Count / 2) - 1] + v[v.Count / 2]) / 2;
    }

    // The passband level of the design's edge rules: the median over 0.5 to 2.5 kHz, in dB. An undetected tone has the value of its bound.
    private static double Passband(double[] upper)
    {
        var v = new List<double>();
        for (int c = 0; c < Tones; c++)
        {
            double hz = ProbeChannel.Hz(c);
            if (hz >= 500 && hz <= 2500)
            {
                v.Add(ProbeChannel.Db(upper[c]));
            }
        }

        return Median(v);
    }

    // The design's top: the widest of the sixteen whose last eight tones have a median within 14 dB of the passband. The index into the tops; the narrowest if none.
    private static int TopStep(double[] figures, double[] upper)
    {
        double pass = Passband(upper);
        for (int i = 0; i < TopBins.Length; i++)
        {
            var v = new List<double>();
            for (int b = TopBins[i] - 7; b <= TopBins[i]; b++)
            {
                v.Add(ProbeChannel.Db(upper[b - BurstRenderer.FirstBin]));
            }

            if (Median(v) >= pass - 14)
            {
                return i;
            }
        }

        return TopBins.Length - 1;
    }

    // The design's low edge: raised, when the lowest four tones are 15 dB under the passband, to the lowest step whose four tones' median is within 12 dB of it, or to the last step.
    private static int LowStep(double[] figures, double[] upper)
    {
        double pass = Passband(upper);
        double Four(int step)
        {
            var v = new List<double>();
            for (int b = LowBins[step]; b < LowBins[step] + 4; b++)
            {
                v.Add(ProbeChannel.Db(upper[b - BurstRenderer.FirstBin]));
            }

            return Median(v);
        }

        if (Four(0) >= pass - 15)
        {
            return 0;
        }

        for (int i = 1; i < LowBins.Length; i++)
        {
            if (Four(i) >= pass - 12)
            {
                return i;
            }
        }

        return LowBins.Length - 1;
    }

    /// <summary>
    /// The agreement: a data burst with a probe after it, and how the probe's figures compare with the payload's on the tones they share, each on the common footing, for
    /// formats of every opening and drive. The burst is found by the finder and read from 20 samples before that; the probe is measured from where the payload's tracking
    /// ended. A line a burst.
    /// </summary>
    [Fact]
    public void Agreement()
    {
        Assert.SkipWhen(Part != "agreement", "set SM_PROBE_BENCH=agreement");
        int[] formats = (Environment.GetEnvironmentVariable("SM_PROBE_FORMATS") ?? "0,10,20,23,31,224,234,244,247,255,352,362,375,383,416,426,436,439,447").Split(',').Select(int.Parse).ToArray();
        double[] levels = (Environment.GetEnvironmentVariable("SM_PROBE_LEVELS") ?? "0,8,20,28,35").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? "flat,slope,wall,hp300,hp400").Split(',');
        double[] offsets = (Environment.GetEnvironmentVariable("SM_PROBE_OFFSETS") ?? "0,100").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var jobs = (from p in paths from f in formats select (Path: p, Format: f)).ToArray();
        Hostile.Say("AGREE path | format | top kHz | rate step | drive dB | opening | ppm | level | seed | decoded | probe start error, samples | tones shared | probe less payload dB | payload less truth dB | probe less truth dB");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var channel = new ProbeChannel(job.Path, true);
            FormatSpec spec = StandardFormats.Describe(job.Format);
            var receiver = new TrackedReceiver();
            var measurer = new ProbeMeasurer();
            var q = new double[Tones];
            var bound = new double[Tones];
            int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
            foreach (double ppm in offsets)
            {
                foreach (double level in levels)
                {
                    double[] truth = channel.Truth(level);
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        TestBurst burst = SuddenBench.Burst(job.Format, 2, 900_000 + seed, 8, 16);
                        (float[] clean, int burstStart, int probeStart) = channel.Clean(burst, 6, Tones, ppm);
                        float[] heard = channel.Heard(clean, level, Seed(channel.Name + "agree", FirstList.ToOld(job.Format), ppm, level, seed));
                        int at = ProbeChannel.Found(heard, spec.Opening, burstStart) ?? burstStart;
                        bool decoded = SuddenBench.Receive(receiver, burst, heard, at - ProbeMeasurer.WindowSlack).Decoded;
                        int start = ProbeChannel.TrackedStart(receiver, at, known + burst.Header.PayloadSymbols);
                        measurer.Measure(heard, start, 6, q, bound);
                        string cells = "0 | - | - | -";
                        if (decoded)
                        {
                            (double diff, double payload, double probe, int shared) = Compare(q, receiver.Quality.ToArray(), LinkAdaptation.Footing(job.Format), truth, spec.Carriers);
                            cells = shared == 0 ? cells : $"{shared} | {F(diff)} | {F(payload)} | {F(probe)}";
                        }

                        Hostile.Say($"AGREE {channel.Name} | {job.Format} | {spec.TopHz / 1000:0.#} | {spec.Rung} | {spec.DriveDb:0} | {spec.Opening} | {F(ppm, "F0")} | {F(level, "F0")} | {seed} | {(decoded ? 1 : 0)} | {start - probeStart} | {cells}");
                    }
                }
            }
        });
    }

    // Over the tones both measured: the mean of the probe's dB less the other's (on the common footing), and each one's mean against the truth.
    internal static (double Diff, double OtherTruth, double ProbeTruth, int Shared) Compare(double[] probe, double[] other, double footingDb, double[] truth, int tones)
    {
        double diff = 0;
        double a = 0;
        double b = 0;
        int n = 0;
        for (int c = 0; c < tones; c++)
        {
            if (probe[c] > 0 && !double.IsNaN(other[c]))
            {
                double o = ProbeChannel.Db(other[c]) - footingDb;
                double p = ProbeChannel.Db(probe[c]);
                diff += p - o;
                a += o - ProbeChannel.Db(truth[c]);
                b += p - ProbeChannel.Db(truth[c]);
                n++;
            }
        }

        return n == 0 ? (double.NaN, double.NaN, double.NaN, 0) : (diff / n, a / n, b / n, n);
    }


    /// <summary>
    /// Where a probe's figures sit against the truth, by stretch of the band: the mean error over the detected tones of each stretch and how many were detected, with the spread of the
    /// delay found a symbol, for each path, level and length at 50 ppm. Seeds 1 to 32.
    /// </summary>
    [Fact]
    public void Shape()
    {
        Assert.SkipWhen(Part != "shape", "set SM_PROBE_BENCH=shape");
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? string.Join(",", ProbeChannel.Paths)).Split(',');
        (double From, double To)[] stretches = [(200, 500), (500, 1000), (1000, 2000), (2000, 3000), (3000, 5000), (5000, 8000)];
        Hostile.Say("SHAPE path | level | symbols | delay a symbol: mean, sd (millionths of a second; -2.17 is right) | then for 0.2-0.5, 0.5-1, 1-2, 2-3, 3-5, 5-8 kHz: true quality dB, error dB, detected %");
        Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
        {
            var channel = new ProbeChannel(path, true);
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_001, 8, 16);
            var m = new ProbeMeasurer();
            var q = new double[Tones];
            var bound = new double[Tones];
            foreach (int symbols in Lengths)
            {
                (float[] clean, int _, int start) = channel.Clean(burst, symbols, Tones, 50);
                foreach (double level in Levels)
                {
                    double[] truth = channel.Truth(level);
                    var error = new double[stretches.Length];
                    var seen = new int[stretches.Length];
                    var of = new int[stretches.Length];
                    var real = new double[stretches.Length];
                    var slopes = new List<double>();
                    for (int seed = 1; seed <= 32; seed++)
                    {
                        float[] heard = channel.Heard(clean, level, 7000 + seed);
                        m.Measure(heard, start, symbols, q, bound);
                        slopes.Add((m.Delays[symbols - 1] - m.Delays[0]) / (symbols - 1) * 1e6);
                        for (int c = 0; c < Tones; c++)
                        {
                            double hz = ProbeChannel.Hz(c);
                            int i = Array.FindIndex(stretches, x => hz >= x.From && hz < x.To);
                            if (i < 0)
                            {
                                continue;
                            }

                            of[i]++;
                            real[i] += ProbeChannel.Db(truth[c]);
                            if (q[c] > 0)
                            {
                                seen[i]++;
                                error[i] += ProbeChannel.Db(q[c]) - ProbeChannel.Db(truth[c]);
                            }
                        }
                    }

                    double mean = slopes.Average();
                    double sd = Math.Sqrt(slopes.Sum(x => (x - mean) * (x - mean)) / slopes.Count);
                    string cells = string.Join(" | ", stretches.Select((_, i) => $"{F(real[i] / of[i], "F0")}, {(seen[i] == 0 ? "-" : F(error[i] / seen[i], "F1"))}, {F(100.0 * seen[i] / of[i], "F0")}"));
                    Hostile.Say($"SHAPE {channel.Name} | {F(level, "F0")} | {symbols} | {F(mean)}, {F(sd)} | {cells}");
                }
            }
        });
    }

    /// <summary>
    /// The delay search: how the weighting of the tones, the two priors and the number of resamplings do against clock offsets, on narrow probes and full ones, weak and strong,
    /// over four paths. For each: the mean error of the detected tones against the truth, how many were detected, and the error in the delay found a symbol. Noise seeds are
    /// independent from case to case.
    /// </summary>
    [Fact]
    public void Clock()
    {
        Assert.SkipWhen(Part != "clock", "set SM_PROBE_BENCH=clock");
        (string Name, ProbeTuning Tuning)[] variants =
        [
            ("same-say", new ProbeTuning(CoherenceFloor: 1.0, Passes: 1)),
            ("same-say-x2", new ProbeTuning(CoherenceFloor: 1.0, Passes: 2)),
            ("snr40", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 1)),
            ("snr40-x2", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 2)),
            ("snr30-x2", new ProbeTuning(CoherenceFloor: 1e-3, Passes: 2)),
            ("snr20-x2", new ProbeTuning(CoherenceFloor: 1e-2, Passes: 2)),
            ("snr40-x2-offset10", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 2, OffsetPrior: 10e-6)),
            ("snr40-x2-offset40", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 2, OffsetPrior: 40e-6)),
            ("snr40-x2-line0.5", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 2, LinePrior: 0.5e-6)),
            ("snr40-x2-line2", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 2, LinePrior: 2e-6)),
            ("snr40-x3", new ProbeTuning(CoherenceFloor: 1e-4, Passes: 3)),
        ];
        string[] only = (Environment.GetEnvironmentVariable("SM_PROBE_VARIANTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? "flat,slope,wall,hp400").Split(',');
        int[] widths = [34, 56, 120, 333];
        double[] levels = [-8, 0, 8, 20, 28, 35];
        double[] offsets = [0, 50, 100, 200, 950];
        var jobs = (from p in paths from w in widths select (Path: p, Width: w)).ToArray();
        Hostile.Say("CLOCK variant | path | tones | level | ppm | error of the detected tones against the truth dB | detected % | delay a symbol, error: mean, worst (millionths of a second)");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var channel = new ProbeChannel(job.Path, true);
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_001, 8, 16);
            var measurers = variants.Where(v => only.Length == 0 || only.Contains(v.Name)).Select(v => (v.Name, M: new ProbeMeasurer(ProbeMeasurer.SmoothHalf, ProbeMeasurer.DetectionLimitDb, v.Tuning))).ToArray();
            var q = new double[Tones];
            var bound = new double[Tones];
            foreach (double ppm in offsets)
            {
                (float[] clean, int _, int start) = channel.Clean(burst, 6, job.Width, ppm);
                foreach (double level in levels)
                {
                    double[] truth = channel.Truth(level);
                    var sum = new double[measurers.Length];
                    var seen = new int[measurers.Length];
                    var delay = new double[measurers.Length];
                    var worst = new double[measurers.Length];
                    const int Seeds = 16;
                    for (int seed = 1; seed <= Seeds; seed++)
                    {
                        float[] heard = channel.Heard(clean, level, Seed(job.Path, job.Width, level, ppm, seed));
                        for (int v = 0; v < measurers.Length; v++)
                        {
                            ProbeMeasurer m = measurers[v].M;
                            m.Measure(heard, start, 6, q, bound);
                            double off = ((m.Delays[5] - m.Delays[0]) / 5 * 1e6) + (ppm * BurstRenderer.SymbolSamples / 48000.0);
                            delay[v] += off / Seeds;
                            worst[v] = Math.Max(worst[v], Math.Abs(off));
                            for (int c = 0; c < job.Width - 5; c++)
                            {
                                if (q[c] > 0)
                                {
                                    sum[v] += ProbeChannel.Db(q[c]) - ProbeChannel.Db(truth[c]);
                                    seen[v]++;
                                }
                            }
                        }
                    }

                    for (int v = 0; v < measurers.Length; v++)
                    {
                        Hostile.Say($"CLOCK {measurers[v].Name} | {job.Path} | {job.Width} | {F(level, "F0")} | {F(ppm, "F0")} | {(seen[v] == 0 ? "-" : F(sum[v] / seen[v]))} | {F(100.0 * seen[v] / (Seeds * (job.Width - 5)), "F0")} | {F(delay[v])}, {F(worst[v])}");
                    }
                }
            }
        });
    }

    // A noise seed of its own for every case, so that no two cases share a draw.
    private static int Seed(string path, params double[] parts)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char ch in path)
            {
                h = (h ^ ch) * 16777619;
            }

            foreach (double d in parts)
            {
                h = (h ^ (uint)BitConverter.DoubleToInt64Bits(d).GetHashCode()) * 16777619;
            }

            return (int)(h & 0x7fffffff);
        }
    }

    /// <summary>
    /// The probes compared in <see cref="Target"/>, on the air: largest sample, the finder's largest correlation, and occupied bandwidth (the whole probe, and the widest
    /// window of one symbol's length at any alignment) at 5.85 and 3 kHz of deviation, with a first-contact burst's own figure beside them. The sweep that was built first is there for comparison.
    /// </summary>
    [Fact]
    public void Kinds()
    {
        Assert.SkipWhen(Part != "kinds", "set SM_PROBE_BENCH=kinds");
        Hostile.Say("KIND name | tones | largest sample | crest dB | finder correlation, worst opening | occupied kHz at 5.85 kHz: whole probe, widest one-symbol window | at 3 kHz: whole probe, widest one-symbol window");
        foreach (ProbeKit.Kind kind in ProbeKit.Kinds.Value)
        {
            foreach (int width in new[] { 333, 120, 56 })
            {
                double[] body = kind.Body(6, width);
                (double peak, double crest) = ProbeKit.Crest(kind.Table, 6, width);
                peak *= Math.Pow(10, (kind.LevelDb - ProbeRenderer.LevelDb) / 20);
                double correlation = ProbeKit.Openings.Max(o => ProbeKit.FinderPeak(kind.Table, 6, width, o));
                double whole = PeakHandlingLab.FmOccupiedKhz(body, 5850, 0, body.Length);
                double wholeLow = PeakHandlingLab.FmOccupiedKhz(body, 3000, 0, body.Length);
                double one = ProbeKit.WorstOccupiedKhz(kind.Table, 6, width, 1, 5850, 64, kind.LevelDb);
                double oneLow = ProbeKit.WorstOccupiedKhz(kind.Table, 6, width, 1, 3000, 64, kind.LevelDb);
                Hostile.Say($"KIND {kind.Name} | {width} | {F(peak, "F3")} | {F(crest)} | {F(correlation, "F3")} | {F(whole)}, {F(one)} | {F(wholeLow)}, {F(oneLow)}");
            }
        }

        // A first contact and an identification are bursts of the first-contact format: their own width by the same measure, for comparison.
        for (int seed = 1; seed <= 4; seed++)
        {
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_000 + seed, 8, 16);
            double[] body = burst.Audio.Skip(burst.Lead).Select(v => (double)v).ToArray();
            double one = 0;
            double oneLow = 0;
            for (int at = 0; at + BurstRenderer.SymbolSamples <= body.Length; at += 64)
            {
                one = Math.Max(one, PeakHandlingLab.FmOccupiedKhz(body, 5850, at, BurstRenderer.SymbolSamples));
                oneLow = Math.Max(oneLow, PeakHandlingLab.FmOccupiedKhz(body, 3000, at, BurstRenderer.SymbolSamples));
            }

            Hostile.Say($"KIND first-contact burst {seed} | {StandardFormats.Describe(StandardFormats.FirstContact).Carriers} | - | - | - | {F(PeakHandlingLab.FmOccupiedKhz(body, 5850, 0, body.Length))}, {F(one)} | {F(PeakHandlingLab.FmOccupiedKhz(body, 3000, 0, body.Length))}, {F(oneLow)}");
        }
    }

    /// <summary>
    /// Past a sender's edge: what the five tones after the last one sent read, and how often they are detected, with the measurer's guard on a tone's own support and
    /// without it; and what the guard costs the last five tones that were sent. Narrow senders, middling to strong levels, 50 ppm, 64 independent seeds a case.
    /// </summary>
    [Fact]
    public void Edge()
    {
        Assert.SkipWhen(Part != "edge", "set SM_PROBE_BENCH=edge");
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? "flat,slope").Split(',');
        int[] widths = [34, 45, 56, 88, 120];
        double[] levels = [0, 8, 20, 28, 35, 45];
        var jobs = (from p in paths from w in widths select (Path: p, Width: w)).ToArray();
        Hostile.Say("EDGE guard | path | tones sent | level | truth at the last sent tone dB | the five unsent tones after it: mean reading dB where detected (- if never) | the same five: detected % | any tone further out: detected %, highest reading dB | the last five sent tones: detected %, mean error dB");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var channel = new ProbeChannel(job.Path, true);
            var q = new double[Tones];
            var bound = new double[Tones];
            (float[] clean, int _, int start) = channel.Clean(null, 6, job.Width, 50);
            foreach (bool guard in new[] { false, true })
            {
                var m = new ProbeMeasurer(ProbeMeasurer.SmoothHalf, ProbeMeasurer.DetectionLimitDb, new ProbeTuning(EdgeGuard: guard));
                foreach (double level in levels)
                {
                    double[] truth = channel.Truth(level);
                    const int Seeds = 64;
                    var sum = new double[5];
                    var seen = new int[5];
                    int far = 0;
                    int farOf = 0;
                    double highest = double.NegativeInfinity;
                    int sent = 0;
                    double sentError = 0;
                    for (int seed = 1; seed <= Seeds; seed++)
                    {
                        m.Measure(channel.Heard(clean, level, Seed(channel.Name + "edge", job.Width, level, seed)), start, 6, q, bound);
                        for (int i = 0; i < 5; i++)
                        {
                            int c = job.Width + i;
                            if (q[c] > 0)
                            {
                                seen[i]++;
                                sum[i] += ProbeChannel.Db(q[c]);
                            }

                            int s = job.Width - 1 - i;
                            if (q[s] > 0)
                            {
                                sent++;
                                sentError += ProbeChannel.Db(q[s]) - ProbeChannel.Db(truth[s]);
                            }
                        }

                        for (int c = job.Width + 5; c < Tones; c++)
                        {
                            farOf++;
                            if (q[c] > 0)
                            {
                                far++;
                                highest = Math.Max(highest, ProbeChannel.Db(q[c]));
                            }
                        }
                    }

                    string reads = string.Join(", ", sum.Select((v, i) => seen[i] == 0 ? "-" : F(v / seen[i], "F1")));
                    string shares = string.Join(", ", seen.Select(v => F(100.0 * v / Seeds, "F0")));
                    Hostile.Say($"EDGE {(guard ? "on" : "off")} | {job.Path} | {job.Width} | {F(level, "F0")} | {F(ProbeChannel.Db(truth[job.Width - 1]), "F1")} | {reads} | {shares} | {F(100.0 * far / farOf, "F1")}, {(far == 0 ? "-" : F(highest, "F1"))} | {F(100.0 * sent / (5 * Seeds), "F1")}, {(sent == 0 ? "-" : F(sentError / sent))}");
                }
            }
        });
    }

    /// <summary>
    /// Noise alone: how often it is taken for a measurement (20 tones or more detected), how many tones it then shows and the highest reading. SM_PROBE_SEEDS probes (6000),
    /// on the receiver band-limited at 8 kHz and the wide one.
    /// </summary>
    [Fact]
    public void Noise()
    {
        Assert.SkipWhen(Part != "noise", "set SM_PROBE_BENCH=noise");
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_SEEDS"), out int n) ? n : 6000;
        Hostile.Say("NOISE receiver | probes | taken for a measurement | most tones detected in one | highest reading dB | tones detected over all probes %");
        Parallel.ForEach(new[] { true, false }, lowPass =>
        {
            var channel = new ProbeChannel("flat", lowPass);
            var m = new ProbeMeasurer();
            var q = new double[Tones];
            var bound = new double[Tones];
            int taken = 0;
            int most = 0;
            long tones = 0;
            double highest = double.NegativeInfinity;
            var silence = new float[(6 * BurstRenderer.SymbolSamples) + 9600];
            for (int seed = 1; seed <= seeds; seed++)
            {
                bool measured = m.Measure(channel.Heard(silence, 0.0, Seed(channel.Name + "noise", seed)), 4800, 6, q, bound);
                tones += m.Detected;
                most = Math.Max(most, m.Detected);
                if (measured)
                {
                    taken++;
                    highest = Math.Max(highest, ProbeChannel.Db(q.Max()));
                }
            }

            Hostile.Say($"NOISE {channel.Name} | {seeds} | {taken} ({F(100.0 * taken / seeds)}%) | {most} | {(taken == 0 ? "-" : F(highest, "F1"))} | {F(100.0 * tones / ((double)seeds * Tones))}");
        });
    }

    /// <summary>
    /// The detection limit: for each length, smoothing width and limit, how many tones a sender did not send are detected all the same, how many it sent weakly are missed, and what
    /// quality the limit amounts to on the common footing.
    /// </summary>
    [Fact]
    public void Detect()
    {
        Assert.SkipWhen(Part != "detect", "set SM_PROBE_BENCH=detect");
        var channel = new ProbeChannel("flat", true);
        var wide = new ProbeChannel("flat", false);
        Hostile.Say("DETECT receiver | symbols | half | limit dB | limit as quality mid-band dB | unsent tones detected % | largest quality a false tone read dB | tones detected % where the truth is: under -15 | -15 to -10 | -10 to -5 | -5 to 0 | over 0");
        foreach (ProbeChannel ch in new[] { channel, wide })
        {
            foreach (int symbols in Lengths)
            {
                (float[] clean, int _, int start) = ch.Clean(null, symbols, 120, 50);
                (float[] full, int _, int fullStart) = ch.Clean(null, symbols, Tones, 50);
                foreach (int half in Halves)
                {
                    var q = new double[Tones];
                    var bound = new double[Tones];
                    foreach (double limit in new[] { 3.0, 4.5, 6.0, 7.5, 9.0 })
                    {
                        var m = new ProbeMeasurer(half, limit);
                        double ratio = Math.Pow(10, limit / 10);
                        int unsent = 0;
                        int falsely = 0;
                        double largest = double.NegativeInfinity;
                        for (int seed = 1; seed <= 32; seed++)
                        {
                            float[] heard = ch.Heard(clean, 8.0, 7000 + seed);
                            m.Measure(heard, start, symbols, q, bound);
                            for (int c = 120 + half + 1; c < Tones; c++)
                            {
                                unsent++;
                                if (q[c] > 0)
                                {
                                    falsely++;
                                    largest = Math.Max(largest, ProbeChannel.Db(q[c]));
                                }
                            }
                        }

                        // Weak tones: the whole band at levels where the upper tones sink under the noise, sorted by their true quality.
                        var seen = new int[5];
                        var of = new int[5];
                        foreach (double level in new[] { -12.0, -8.0, 0.0 })
                        {
                            double[] truth = ch.Truth(level);
                            for (int seed = 1; seed <= 32; seed++)
                            {
                                float[] heard = ch.Heard(full, level, 7000 + seed);
                                m.Measure(heard, fullStart, symbols, q, bound);
                                for (int c = 0; c < Tones; c++)
                                {
                                    double t = ProbeChannel.Db(truth[c]);
                                    int bin = t < -15 ? 0 : t < -10 ? 1 : t < -5 ? 2 : t < 0 ? 3 : 4;
                                    of[bin]++;
                                    if (q[c] > 0)
                                    {
                                        seen[bin]++;
                                    }
                                }
                            }
                        }

                        double asQuality = ProbeChannel.Db((ratio - 1) * m.SmoothingGain[166] / symbols / Math.Pow(10, ProbeRenderer.LevelDb / 10));
                        string cells = string.Join(" | ", seen.Select((s, i) => of[i] == 0 ? "-" : F(100.0 * s / of[i], "F1")));
                        Hostile.Say($"DETECT {ch.Name} | {symbols} | {half} | {F(limit, "F1")} | {F(asQuality, "F1")} | {F(100.0 * falsely / unsent)} | {(falsely == 0 ? "-" : F(largest, "F1"))} | {cells}");
                    }
                }
            }
        }
    }
}
