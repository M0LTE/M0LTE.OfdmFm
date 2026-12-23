using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements, not tests (M0LTE.OfdmFm#158, part 2): what settles the probe's length, detection limit and smoothing width, and how its figures agree with a payload's and an
/// opening's. Set SM_PROBE_BENCH to "decision", "agreement" or "detect". Every line goes through <see cref="Hostile.Say"/>; SM_HOSTILE_OUT names a file to keep them in.
/// </summary>
public class ProbeBench
{
    private const int Tones = 333;
    private static readonly double[] Levels = [-12, -8, 0, 8, 20];
    private static readonly int[] Lengths = [2, 4, 6];
    private static readonly int[] Halves = [3, 5, 8];
    private static readonly double[] Limits = [3, 4.5, 6];
    private static readonly double[] Offsets = [0, 50, 100, 950];
    private static readonly double[] TakeOff = [0, 0.5, 1.0, 1.5, 2.0];
    private static readonly int[] TopBins = [341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42];
    private static readonly int[] LowBins = [9, 13, 17, 21];

    private static string Part => Environment.GetEnvironmentVariable("SM_PROBE_BENCH") ?? "";

    private static string F(double v, string f = "F2") => v.ToString(f, CultureInfo.InvariantCulture);

    /// <summary>
    /// The decision: the format the margin arithmetic recommends from one probe's figures against the one it recommends from the true response, over noise seeds 1 to 8 and 9 to 32,
    /// with the edges each gives, for every path, receiver, level, clock offset, length, smoothing width and detection limit.
    /// </summary>
    [Fact]
    public void Decision()
    {
        Assert.SkipWhen(Part != "decision", "set SM_PROBE_BENCH=decision");
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? string.Join(",", ProbeChannel.Paths)).Split(',');
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_SEEDS"), out int n) ? n : 32;
        var jobs = new List<(string Path, bool LowPass)>();
        foreach (string p in paths)
        {
            jobs.Add((p, true));
            jobs.Add((p, false));
        }

        Hostile.Say("TAKEOFF path | level | symbols | limit dB | taken off dB | seeds | faster | same | one slower | slower still");
        Hostile.Say("DECISION path | level | ppm | symbols | half | limit dB | seeds | faster | same | one slower | slower still | margin error mean dB | sd | top steps off: mean abs, within one | low steps off: mean abs | true format | true top, low | least true margin of a recommended format dB | most a recommended format was faster %");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var channel = new ProbeChannel(job.Path, job.LowPass);
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_001, 8, 16);
            var measurers = Halves.ToDictionary(h => h, h => new ProbeMeasurer(h, -200));
            var q = new double[Tones];
            var bound = new double[Tones];
            var figures = new double[Tones];
            var upper = new double[Tones];
            var lowered = new double[Tones];
            foreach (double ppm in Offsets)
            {
                foreach (int symbols in Lengths)
                {
                    (float[] clean, int _, int start) = channel.Clean(burst, symbols, Tones, ppm);
                    foreach (double level in Levels)
                    {
                        double[] truth = channel.Truth(level);
                        int trueFormat = StandardFormats.Recommend(truth, LinkAdaptation.MarginStart);
                        double trueMargin = StandardFormats.MarginDb(trueFormat, truth);
                        int trueTop = TopStep(truth, truth);
                        int trueLow = LowStep(truth, truth);
                        var tally = new Dictionary<(int Half, double Limit, int Group), Tally>();
                        var takeOff = new Dictionary<(double Limit, double Down, int Group), Tally>();
                        for (int seed = 1; seed <= seeds; seed++)
                        {
                            float[] heard = channel.Heard(clean, level, 7000 + seed);
                            foreach (int half in Halves)
                            {
                                // The offsets are compared at the opening's width and the middle limit only; the widths and limits at 50 ppm.
                                if (half != 5 && ppm != 50)
                                {
                                    continue;
                                }

                                ProbeMeasurer m = measurers[half];
                                m.Measure(heard, start, symbols, q, bound);
                                foreach (double limit in Limits)
                                {
                                    if (limit != 6 && ppm != 50)
                                    {
                                        continue;
                                    }

                                    double ratio = Math.Pow(10, limit / 10);
                                    for (int c = 0; c < Tones; c++)
                                    {
                                        bool detected = m.DetectionRatio[c] >= ratio;
                                        figures[c] = detected ? q[c] : 0;
                                        upper[c] = detected ? q[c] : (ratio - 1) * m.SmoothingGain[c] / symbols / Math.Pow(10, ProbeRenderer.LevelDb / 10);
                                    }

                                    // What taking the probe's figures down by a fixed amount does to the decision: the opening's width at 50 ppm only.
                                    if (half == 5 && ppm == 50)
                                    {
                                        foreach (double down in TakeOff)
                                        {
                                            double scale = Math.Pow(10, -down / 10);
                                            for (int c = 0; c < Tones; c++)
                                            {
                                                lowered[c] = figures[c] * scale;
                                            }

                                            int lower = StandardFormats.Recommend(lowered, LinkAdaptation.MarginStart);
                                            foreach (int group in new[] { seed <= 8 ? 0 : 1, 2 })
                                            {
                                                if (!takeOff.TryGetValue((limit, down, group), out Tally? t))
                                                {
                                                    takeOff[(limit, down, group)] = t = new Tally();
                                                }

                                                t.Add(lower, trueFormat, 0, 0, 0);
                                            }
                                        }
                                    }

                                    int format = StandardFormats.Recommend(figures, LinkAdaptation.MarginStart);
                                    double marginError = StandardFormats.MarginDb(trueFormat, figures) - trueMargin;
                                    int top = TopStep(figures, upper);
                                    int low = LowStep(figures, upper);
                                    foreach (int group in new[] { seed <= 8 ? 0 : 1, 2 })
                                    {
                                        if (!tally.TryGetValue((half, limit, group), out Tally? t))
                                        {
                                            tally[(half, limit, group)] = t = new Tally();
                                        }

                                        t.Add(format, trueFormat, marginError, top - trueTop, low - trueLow, StandardFormats.MarginDb(format, truth));
                                    }
                                }
                            }
                        }

                        foreach (((double limit, double down, int group), Tally t) in takeOff.OrderBy(k => k.Key.Limit).ThenBy(k => k.Key.Down).ThenBy(k => k.Key.Group))
                        {
                            string which = group == 0 ? "1-8" : group == 1 ? $"9-{seeds}" : "all";
                            Hostile.Say($"TAKEOFF {channel.Name} | {F(level, "F0")} | {symbols} | {F(limit, "F1")} | {F(down, "F1")} | {which} | {t.Faster} | {t.Same} | {t.OneSlower} | {t.SlowerStill}");
                        }

                        foreach (((int half, double limit, int group), Tally t) in tally.OrderBy(k => k.Key.Half).ThenBy(k => k.Key.Limit).ThenBy(k => k.Key.Group))
                        {
                            string which = group == 0 ? "1-8" : group == 1 ? $"9-{seeds}" : "all";
                            Hostile.Say($"DECISION {channel.Name} | {F(level, "F0")} | {F(ppm, "F0")} | {symbols} | {half} | {F(limit, "F1")} | {which} | {t.Faster} | {t.Same} | {t.OneSlower} | {t.SlowerStill} | {F(t.MarginMean)} | {F(t.MarginSd)} | {F(t.TopAbs)}, {t.TopWithinOne}/{t.Count} | {F(t.LowAbs)} | {trueFormat} ({F(StandardFormats.Rate(trueFormat))} kbit/s) | {TopBins[trueTop]}, {LowBins[trueLow]} | {F(t.LeastTrueMargin)} | {F(t.MostFasterPercent, "F1")}");
                        }
                    }
                }
            }
        });
    }

    private sealed class Tally
    {
        private double _marginSum;
        private double _marginSquares;
        private double _topAbs;
        private double _lowAbs;
        private int _margins;

        public int Count { get; private set; }

        public int Faster { get; private set; }

        public int Same { get; private set; }

        public int OneSlower { get; private set; }

        public int SlowerStill { get; private set; }

        public int TopWithinOne { get; private set; }

        public double MarginMean => _margins == 0 ? double.NaN : _marginSum / _margins;

        public double MarginSd => _margins == 0 ? double.NaN : Math.Sqrt(Math.Max(0, (_marginSquares / _margins) - (MarginMean * MarginMean)));

        public double TopAbs => _topAbs / Count;

        public double LowAbs => _lowAbs / Count;

        /// <summary>The least true margin, dB, that a format recommended from a probe had: the true format has 3 dB or more by definition.</summary>
        public double LeastTrueMargin { get; private set; } = double.PositiveInfinity;

        /// <summary>The most a format recommended from a probe was faster than the true one, percent.</summary>
        public double MostFasterPercent { get; private set; }

        public void Add(int format, int trueFormat, double marginError, int topOff, int lowOff, double trueMarginOfFormat = double.NaN)
        {
            Count++;
            if (!double.IsNaN(trueMarginOfFormat))
            {
                LeastTrueMargin = Math.Min(LeastTrueMargin, trueMarginOfFormat);
            }

            MostFasterPercent = Math.Max(MostFasterPercent, 100 * ((StandardFormats.Rate(format) / StandardFormats.Rate(trueFormat)) - 1));
            double rate = StandardFormats.Rate(format);
            double want = StandardFormats.Rate(trueFormat);
            if (rate > want + 1e-9)
            {
                Faster++;
            }
            else if (rate > want - 1e-9)
            {
                Same++;
            }
            else if (rate >= StandardFormats.Rate(StandardFormats.Slower(trueFormat, 1)) - 1e-9)
            {
                OneSlower++;
            }
            else
            {
                SlowerStill++;
            }

            // The margin search stops at -40 dB: an error that large only says the true format did not hold at all by the probe's figures, which the counts above already show.
            if (marginError > -20)
            {
                _margins++;
                _marginSum += marginError;
                _marginSquares += marginError * marginError;
            }

            _topAbs += Math.Abs(topOff);
            _lowAbs += Math.Abs(lowOff);
            if (Math.Abs(topOff) <= 1)
            {
                TopWithinOne++;
            }
        }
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
    /// The agreement: a data burst with a probe after it, and how the probe's figures compare with the payload's and the opening's on the tones they share, each on the common footing,
    /// for formats of every opening and drive, at levels where they decode.
    /// </summary>
    [Fact]
    public void Agreement()
    {
        Assert.SkipWhen(Part != "agreement", "set SM_PROBE_BENCH=agreement");
        int[] formats = (Environment.GetEnvironmentVariable("SM_PROBE_FORMATS") ?? "0,10,20,23,31,128,138,148,151,159,192,202,212,215,223").Split(',').Select(int.Parse).ToArray();
        double[] levels = (Environment.GetEnvironmentVariable("SM_PROBE_LEVELS") ?? "0,8,20,35,50").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string[] paths = (Environment.GetEnvironmentVariable("SM_PROBE_PATHS") ?? "flat,wall,slope,hp400").Split(',');
        int[] lengths = (Environment.GetEnvironmentVariable("SM_PROBE_LENGTHS") ?? "2,4,6").Split(',').Select(int.Parse).ToArray();

        // SM_PROBE_START_ERROR moves the probe's start, in samples: 16 puts its windows where a receiver with no slack takes its own, to tell what the slack does from what the probe's waveform does.
        int startError = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_START_ERROR"), out int e) ? e : 0;
        var jobs = new List<(string Path, bool LowPass, int Format)>();
        foreach (string p in paths)
        {
            foreach (int f in formats)
            {
                jobs.Add((p, true, f));
                if (p == "flat")
                {
                    jobs.Add((p, false, f));
                }
            }
        }

        Hostile.Say("AGREE path | format (top, rung, drive, opening) | level | symbols | decoded of 8 | probe less payload, mean of the tone means dB | least | most | sd | probe less opening, mean | least | most | sd | payload less truth | opening less truth | probe less truth");
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var channel = new ProbeChannel(job.Path, job.LowPass);
            FormatSpec spec = StandardFormats.Describe(job.Format);
            var receiver = new TrackedReceiver();
            var measurer = new ProbeMeasurer();
            var q = new double[Tones];
            var bound = new double[Tones];
            var opening = new double[Tones];
            int openingTones = HeaderReader.OpeningCarriers(spec.Opening);
            foreach (int symbols in lengths)
            {
                foreach (double level in levels)
                {
                    double[] truth = channel.Truth(level);
                    var payloadDiff = new List<double>();
                    var openingDiff = new List<double>();
                    var payloadTruth = new List<double>();
                    var openingTruth = new List<double>();
                    var probeTruth = new List<double>();
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        TestBurst burst = SuddenBench.Burst(job.Format, 2, 900_000 + seed, 8, 16);
                        (float[] clean, int burstStart, int probeStart) = channel.Clean(burst, symbols, Tones, 0);
                        float[] heard = channel.Heard(clean, level, 7000 + seed);
                        measurer.Measure(heard, probeStart + startError, symbols, q, bound);
                        var bits = new byte[BurstHeaderCodec.HeaderBits];
                        BurstHeaderCodec.Write(burst.Header, bits);
                        if (receiver.MeasureOpening(heard, burstStart, burst.Header, bits, opening))
                        {
                            double footing = LinkAdaptation.Footing(job.Format, opening: true);
                            (double d, double a, double b) = Compare(q, opening, footing, truth, openingTones);
                            if (!double.IsNaN(d))
                            {
                                openingDiff.Add(d);
                                openingTruth.Add(a);
                            }
                        }

                        SuddenBench.Heard result = SuddenBench.Receive(receiver, burst, heard, burstStart);
                        if (result.Decoded)
                        {
                            double footing = LinkAdaptation.Footing(job.Format);
                            (double d, double a, double b) = Compare(q, receiver.Quality.ToArray(), footing, truth, spec.Carriers);
                            if (!double.IsNaN(d))
                            {
                                payloadDiff.Add(d);
                                payloadTruth.Add(a);
                                probeTruth.Add(b);
                            }
                        }
                    }

                    Hostile.Say($"AGREE {channel.Name} | {job.Format} ({spec.TopHz / 1000:0.#}k, r{spec.Rung}, {spec.DriveDb:0} dB, {spec.Opening}) | {F(level, "F0")} | {symbols} | {payloadDiff.Count} | {Stats(payloadDiff)} | {Stats(openingDiff)} | {Mean(payloadTruth)} | {Mean(openingTruth)} | {Mean(probeTruth)}");
                }
            }
        });
    }

    // Over the tones both measured: the mean of the probe's dB less the other's (on the common footing), and each one's mean against the truth.
    private static (double Diff, double OtherTruth, double ProbeTruth) Compare(double[] probe, double[] other, double footingDb, double[] truth, int tones)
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

        return n == 0 ? (double.NaN, double.NaN, double.NaN) : (diff / n, a / n, b / n);
    }

    private static string Mean(List<double> v) => v.Count == 0 ? "-" : F(v.Average());

    private static string Stats(List<double> v)
    {
        if (v.Count == 0)
        {
            return "- | - | - | -";
        }

        double mean = v.Average();
        double sd = Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Count);
        return $"{F(mean)} | {F(v.Min())} | {F(v.Max())} | {F(sd)}";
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
                    var m = new ProbeMeasurer(half, -200);
                    var q = new double[Tones];
                    var bound = new double[Tones];
                    foreach (double limit in new[] { 3.0, 4.5, 6.0, 7.5, 9.0 })
                    {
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
                                if (m.DetectionRatio[c] >= ratio)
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
                                    if (m.DetectionRatio[c] >= ratio)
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
