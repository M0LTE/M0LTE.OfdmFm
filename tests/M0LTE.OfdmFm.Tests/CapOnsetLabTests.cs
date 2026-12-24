using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Why the first 50 ms of a burst reads wider than the cap's table, and what would hold it (#165). Lab only: the remedies are applied
/// here to rendered audio or to the lab renderer's grid; the library is unchanged. A window is the cap meter's, one Hann window over
/// 50 ms. Figures are the FM model's own, without the guard; "over" is over the figure the cap uses, the larger of the top's row and
/// its opening's row.
/// </summary>
public class CapOnsetLabTests
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Window = 2400;
    private const int Step = 132;
    private const int Lead = 2 * Sym;
    private const int PayloadSymbols = 16;
    private const int Trials = 8;

    private static readonly (string Name, int Before, int Inside)[] Ramps =
    [
        ("none", 0, 0), ("before2ms", 96, 0), ("before5ms", 240, 0), ("before10ms", 480, 0), ("inside2ms", 0, 96), ("inside5ms", 0, 240), ("inside10ms", 0, 480),
    ];

    private static bool Off => Environment.GetEnvironmentVariable("SM_ONSET_LAB") != "1";

    // Silence, then the body. "Before" fades in the first symbol's cyclic continuation ahead of the burst, so nothing inside the burst
    // changes; "inside" fades in the burst's own first samples.
    private static double[] Start(double[] body, int before, int inside)
    {
        var all = new double[Lead + body.Length];
        body.CopyTo(all, Lead);
        for (int i = 0; i < before; i++)
        {
            // The symbol is its last 64 samples, then its 2048: the sample that many places ahead of it is the one 2048 places on.
            all[Lead - before + i] = body[2048 - before + i] * Rise(i, before);
        }

        for (int i = 0; i < inside; i++)
        {
            all[Lead + i] *= Rise(i, inside);
        }

        return all;
    }

    private static double Rise(int i, int n) => 0.5 - (0.5 * Math.Cos(Math.PI * (i + 0.5) / n));

    private static double Fm(double[] x, int start, double deviation, int length = Window) =>
        PeakHandlingLab.FmOccupiedKhz(x, deviation * 1000, start, length);

    // The first 50 ms of the burst; the widest window from half in the lead to the end of the opening; and the widest after it.
    private static (double First, double Opening, double Later) Widest(double[] all, int openingSymbols, double deviation)
    {
        double first = Fm(all, Lead, deviation);
        double opening = first;
        double later = 0;
        int openingEnd = Lead + (openingSymbols * Sym);
        for (int s = Lead - (Window / 2); s + Window <= all.Length; s += Step)
        {
            double k = Fm(all, s, deviation);
            if (s < openingEnd)
            {
                opening = Math.Max(opening, k);
            }
            else
            {
                later = Math.Max(later, k);
            }
        }

        return (first, opening, later);
    }

    private static int OpeningTop(int top) => top <= 6 ? 0 : top <= 12 ? 7 : 13;

    private static int OpeningSymbols(int top) => CapLabWave.OpeningSymbols(CapLabWave.OpeningOf(CapLabWave.TopLastBins[top]));

    private static double[] Body(CapLabWave lab, int top, double drive, int trial, int symbols = PayloadSymbols, Action<double[], double[]>? grid = null)
    {
        int lastBin = CapLabWave.TopLastBins[top];
        return lab.Burst(CapLabWave.FirstBin, lastBin, 31, drive, symbols, 1 + trial, trial, CapTableLabTests.HeaderFormat(lastBin, 31), grid: grid);
    }

    [Fact]
    public void Remedies_by_top_and_drive()
    {
        Assert.SkipWhen(Off, "set SM_ONSET_LAB=1 to run the onset investigation");
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new CapTableLabTests.LabRows(lab.Value!);
        double[] deviations = [4, 5.85, 8];
        var got = new System.Collections.Concurrent.ConcurrentDictionary<(int Top, int Drive, int Deviation, int Ramp), (double Figure, double First, double Opening, double Later)>();
        Parallel.For(0, 16 * 10 * deviations.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            int d = i % deviations.Length;
            int drive = i / deviations.Length % 10;
            int top = i / deviations.Length / 10;
            double deviation = deviations[d];
            double figure = Math.Max(rows.At(top, drive, deviation), rows.At(OpeningTop(top), drive, deviation));
            var bodies = Enumerable.Range(0, Trials).Select(t => Body(lab.Value!, top, drive, t)).ToArray();
            for (int r = 0; r < Ramps.Length; r++)
            {
                // The opening is the same whatever the payload; the payload's windows take every trial.
                (double first, double open, double later) = Widest(Start(bodies[0], Ramps[r].Before, Ramps[r].Inside), OpeningSymbols(top), deviation);
                if (r == 0)
                {
                    for (int t = 1; t < Trials; t++)
                    {
                        later = Math.Max(later, Widest(Start(bodies[t], 0, 0), OpeningSymbols(top), deviation).Later);
                    }
                }
                else
                {
                    later = got[(top, drive, d, 0)].Later;
                }

                got[(top, drive, d, r)] = (figure, first, open, later);
            }
        });
        Write("remedies.csv", "topHz,driveDb,deviationKhz,ramp,capFigureKhz,first50,widestAtOpening,widestLater,firstOver,openingOver,laterOver", got.OrderBy(g => g.Key).Select(g => CapTableLabTests.Csv(
            $"{CapLabWave.TopHz[g.Key.Top]},{g.Key.Drive},{deviations[g.Key.Deviation]},{Ramps[g.Key.Ramp].Name},{g.Value.Figure:F3},{g.Value.First:F3},{g.Value.Opening:F3},{g.Value.Later:F3},{g.Value.First - g.Value.Figure:F3},{g.Value.Opening - g.Value.Figure:F3},{g.Value.Later - g.Value.Figure:F3}")));

        // What each cap permits if every 50 ms window must be inside it, guard included, against what the row rule permits.
        var allow = new List<string>();
        foreach (double cap in new[] { 11.0, 16.0 })
        {
            for (int d = 0; d < deviations.Length; d++)
            {
                for (int top = 0; top < 16; top++)
                {
                    int byRow = -1;
                    int opening = -1;
                    int every = -1;
                    for (int drive = 9; drive >= 0; drive--)
                    {
                        var g = got[(top, drive, d, 0)];
                        if (byRow < 0 && g.Figure + OccupiedBandwidth.TotalGuardKhz <= cap)
                        {
                            byRow = drive;
                        }

                        if (opening < 0 && g.Opening + OccupiedBandwidth.TotalGuardKhz <= cap)
                        {
                            opening = drive;
                        }

                        if (every < 0 && Math.Max(g.Opening, g.Later) + OccupiedBandwidth.TotalGuardKhz <= cap)
                        {
                            every = drive;
                        }
                    }

                    allow.Add(CapTableLabTests.Csv($"{cap},{deviations[d]},{CapLabWave.TopHz[top]},{byRow},{opening},{every}"));
                }
            }
        }

        Write("allowance.csv", "capKhz,deviationKhz,topHz,limitByRow,limitOpeningWindows,limitEveryWindow", allow);
    }

    [Fact]
    public void Causes()
    {
        Assert.SkipWhen(Off, "set SM_ONSET_LAB=1 to run the onset investigation");
        var lab = new CapLabWave();
        var rows = new CapTableLabTests.LabRows(lab);
        var lines = new List<string>();
        var draws = new List<string>();
        foreach (int top in new[] { 0, 3, 5, 7, 11, 13, 15 })
        {
            foreach (int drive in new[] { 0, 3, 6 })
            {
                FormatOpening kind = CapLabWave.OpeningOf(CapLabWave.TopLastBins[top]);
                int training = HeaderReader.TrainingSymbolCount(kind);
                double[] body = Body(lab, top, drive, 0, 64);

                // The estimator on a steady signal: 50 ms windows of the payload against the long average of the same samples.
                double[] payload = body[(OpeningSymbols(top) * Sym)..];
                var windows = new List<double>();
                for (int s = 0; s + Window <= payload.Length; s += 528)
                {
                    windows.Add(Fm(payload, s, 5.85));
                }

                windows.Sort();
                double steady = PeakHandlingLab.FmOccupiedKhz(payload, 5850);

                // The first 50 ms against the same place with other training symbols of the same kind: random quadrants at the same size.
                double first = Fm(body, 0, 5.85);
                var others = new List<double>();
                var later = new List<double>();
                for (int seed = 0; seed < 200; seed++)
                {
                    var random = new Random(seed);
                    double[] other = Body(lab, top, drive, 0, 4, (re, im) =>
                    {
                        for (int at = 0; at < training * CapLabWave.Carriers; at++)
                        {
                            double size = Math.Sqrt(((re[at] * re[at]) + (im[at] * im[at])) / 2);
                            re[at] = size * (random.Next(2) == 0 ? 1 : -1);
                            im[at] = size * (random.Next(2) == 0 ? 1 : -1);
                        }
                    });
                    others.Add(Fm(other, 0, 5.85));
                }

                others.Sort();
                (double rmsFirst, double peakFirst, _) = PeakHandlingLab.Levels(body.AsSpan(0, Sym));
                (double rmsBody, _, _) = PeakHandlingLab.Levels(body);
                double figure = Math.Max(rows.At(top, drive), rows.At(OpeningTop(top), drive));

                // A step from silence: windows that straddle the start, the silence before it a resting carrier.
                double[] stepped = Start(body, 0, 0);
                double straddle = Enumerable.Range(1, 9).Max(k => Fm(stepped, Lead - (k * 240), 5.85));
                lines.Add(CapTableLabTests.Csv(
                    $"{CapLabWave.TopHz[top]},{drive},{figure:F3},{steady:F3},{windows.Average():F3},{windows[windows.Count / 2]:F3},{windows[^1]:F3},{first:F3},{straddle:F3},{others[0]:F3},{others[100]:F3},{others[^1]:F3},{others.Count(o => o < first)},{20 * Math.Log10(rmsFirst / rmsBody):F3},{20 * Math.Log10(peakFirst / rmsFirst):F3}"));
            }
        }

        Write("causes.csv", "topHz,driveDb,capFigureKhz,payloadSteady,payload50msMean,payload50msMedian,payload50msMax,first50,straddleStartMax,otherTrainingMin,otherTrainingMedian,otherTrainingMax,otherTrainingBelowOurs,firstSymbolRmsOverBodyDb,firstSymbolCrestDb", lines);

        // The radio's figures beside the model's for the same bands and drives.
        var radio = new List<string>();
        foreach ((int top, int drive, double whole, double opening, double first) in new[]
        {
            (11, 6, 13.51, 13.84, 14.25), (11, 3, 10.93, 11.34, 12.42), (11, 0, 8.37, 8.73, 9.87),
            (5, 3, 12.10, 14.83, 15.25), (5, 0, 9.57, 12.69, 12.94), (3, 6, 15.19, 17.11, 17.20), (3, 3, 12.77, 14.84, 15.29), (3, 0, 10.20, 12.97, 12.96), (13, 6, 12.82, 12.93, 13.32),
        })
        {
            double[] body = Body(lab, top, drive, 0, 64);
            double modelOpening = Fm(body, 0, 5.85, OpeningSymbols(top) * Sym);
            radio.Add(CapTableLabTests.Csv(
                $"{CapLabWave.TopHz[top]},{drive},{whole},{PeakHandlingLab.FmOccupiedKhz(body):F2},{opening},{modelOpening:F2},{first},{Fm(body, 0, 5.85):F2}"));
        }

        Write("radio.csv", "topHz,driveDb,radioWhole,modelWhole,radioOpening,modelOpening,radioFirst50,modelFirst50", radio);
    }

    // Whether the burst is found and its header read, near the threshold, with each start. The same noise for every start.
    [Fact]
    public void Detection_and_header()
    {
        Assert.SkipWhen(Off, "set SM_ONSET_LAB=1 to run the onset investigation");
        const int Seeds = 400;
        var lab = new CapLabWave();
        var lines = new List<string>();
        foreach (int top in new[] { 0, 7, 13 })
        {
            FormatOpening opening = CapLabWave.OpeningOf(CapLabWave.TopLastBins[top]);
            double[] body = Body(lab, top, 0, 0, 4);
            double[][] starts = Ramps.Select(r => Start(body, r.Before, r.Inside)).ToArray();
            foreach (double noise in new[] { 0.8, 1.6, 2.2, 2.6, 3.2, 4.5, 6.4 })
            {
                var found = new int[Ramps.Length];
                var read = new int[Ramps.Length];
                Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
                {
                    for (int r = 0; r < Ramps.Length; r++)
                    {
                        var audio = new float[starts[r].Length + (2 * Sym)];
                        for (int i = 0; i < starts[r].Length; i++)
                        {
                            audio[i] = (float)starts[r][i];
                        }

                        new FmNoise(1000 + seed, noise).AddTo(audio);
                        if (BurstFinder.Find(audio, opening).Any(c => Math.Abs(c.Index - Lead) <= 32))
                        {
                            Interlocked.Increment(ref found[r]);
                        }

                        if (new HeaderReader().TryRead(audio, Lead, opening, out _))
                        {
                            Interlocked.Increment(ref read[r]);
                        }
                    }
                });
                for (int r = 0; r < Ramps.Length; r++)
                {
                    lines.Add(CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},{noise},{Ramps[r].Name},{Seeds},{found[r]},{read[r]}"));
                }
            }
        }

        Write("detection.csv", "topHz,noiseRms,ramp,seeds,found,headerRead", lines);
    }

    // How much of the time a window of each length reads over what the cap allows, at the drive the cap permits today.
    [Fact]
    public void Time_over_the_cap_by_window_length()
    {
        Assert.SkipWhen(Off, "set SM_ONSET_LAB=1 to run the onset investigation");
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new CapTableLabTests.LabRows(lab.Value!);
        int[] lengths = [2400, 4800, 9600, 24000, 48000];
        var lines = new System.Collections.Concurrent.ConcurrentDictionary<(double, int, int), string>();
        Parallel.For(0, 2 * 16, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            double cap = i < 16 ? 11 : 16;
            int top = i % 16;
            int drive = LimitByRow(rows, top, cap);
            if (drive < 0)
            {
                return;
            }

            double allowed = cap - OccupiedBandwidth.TotalGuardKhz;
            var bodies = Enumerable.Range(0, 4).Select(t => Body(lab.Value!, top, drive, t, 128)).ToArray();
            for (int l = 0; l < lengths.Length; l++)
            {
                var widths = new List<double>();
                foreach (double[] body in bodies)
                {
                    for (int s = OpeningSymbols(top) * Sym; s + lengths[l] <= body.Length; s += lengths[l] / 4)
                    {
                        widths.Add(Fm(body, s, 5.85, lengths[l]));
                    }
                }

                widths.Sort();
                lines[(cap, top, l)] = CapTableLabTests.Csv(
                    $"{cap},{CapLabWave.TopHz[top]},{drive},{lengths[l] / 48},{widths.Count},{widths.Count(w => w > allowed) / (double)widths.Count:F4},{widths.Average() - allowed:F3},{widths[(int)(widths.Count * 0.99)] - allowed:F3},{widths[^1] - allowed:F3}");
            }
        });
        Write("windows.csv", "capKhz,topHz,driveDb,windowMs,windows,shareOver,meanOver,p99Over,maxOver", lines.OrderBy(l => l.Key).Select(l => l.Value));
    }

    private static int LimitByRow(CapTableLabTests.LabRows rows, int top, double cap)
    {
        for (int d = 9; d >= 0; d--)
        {
            if (Math.Max(rows.At(top, d), rows.At(OpeningTop(top), d)) + OccupiedBandwidth.TotalGuardKhz <= cap)
            {
                return d;
            }
        }

        return -1;
    }

    // The one cause found that is a choice: the first training symbol. A search over other first symbols (random quadrants) for one whose first
    // 50 ms is narrow on all three openings, and whether the finder finds it as well as today's.
    [Fact]
    public void Another_first_training_symbol()
    {
        Assert.SkipWhen(Off, "set SM_ONSET_LAB=1 to run the onset investigation");
        const int Draws = 1500;
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new CapTableLabTests.LabRows(lab.Value!);
        int[] tops = [0, 7, 13];
        int[] drives = [0, 3, 6];

        static Action<double[], double[]> First(int seed) => (re, im) =>
        {
            var random = new Random(seed);
            for (int c = 0; c < CapLabWave.Carriers; c++)
            {
                double size = Math.Sqrt(((re[c] * re[c]) + (im[c] * im[c])) / 2);
                re[c] = size * (random.Next(2) == 0 ? 1 : -1);
                im[c] = size * (random.Next(2) == 0 ? 1 : -1);
            }
        };

        double Over(int top, int drive, Action<double[], double[]>? grid) =>
            Fm(Body(lab.Value!, top, drive, 0, 4, grid), 0, 5.85) - Math.Max(rows.At(top, drive), rows.At(OpeningTop(top), drive));

        var score = new double[Draws];
        Parallel.For(0, Draws, new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
            score[seed] = tops.Max(top => drives.Max(drive => Over(top, drive, First(seed)))));
        int best = Array.IndexOf(score, score.Min());
        Hostile.Say(CapTableLabTests.Csv($"ONSET best first symbol seed {best}, worst over {score[best]:F3}; median of draws {score.Order().ElementAt(Draws / 2):F3}; today {tops.Max(top => drives.Max(drive => Over(top, drive, null))):F3}"));

        var lines = new List<string>();
        for (int top = 0; top < 16; top++)
        {
            foreach (int drive in new[] { 0, 2, 3, 6, 9 })
            {
                lines.Add(CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},{drive},{Over(top, drive, null):F3},{Over(top, drive, First(best)):F3}"));
            }
        }

        Write("training.csv", "topHz,driveDb,todayOver,candidateOver", lines);

        // Detection by the finder's own statistic and threshold rule, each waveform against its own training, on the same noise.
        const int Seeds = 400;
        var detect = new List<string>();
        foreach (int top in tops)
        {
            FormatOpening opening = CapLabWave.OpeningOf(CapLabWave.TopLastBins[top]);
            int training = HeaderReader.TrainingSymbolCount(opening) * Sym;
            (string Name, Action<double[], double[]>? Grid)[] kinds = [("today", null), ("candidate", First(best))];
            foreach ((string name, Action<double[], double[]>? grid) in kinds)
            {
                double[] body = Body(lab.Value!, top, 0, 0, 4, grid);
                double[] reference = body[..training];
                double referenceEnergy = reference.Sum(v => v * v);
                double[] all = Start(body, 0, 0);
                foreach (double noise in new[] { 1.6, 1.9, 2.2, 2.6, 3.2, 3.8 })
                {
                    int found = 0;
                    Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
                    {
                        var audio = new float[all.Length + (2 * Sym)];
                        for (int i = 0; i < all.Length; i++)
                        {
                            audio[i] = (float)all[i];
                        }

                        new FmNoise(1000 + seed, noise).AddTo(audio);
                        double[] x = Array.ConvertAll(audio, v => (double)v);
                        double[] correlation = BurstFinder.Correlate(x, reference);
                        double[] energy = BurstFinder.Energy(x, reference.Length, correlation.Length);
                        double[] rho = correlation.Select((c, j) => Math.Abs(c) / Math.Sqrt(Math.Max(energy[j], 1e-12) * referenceEnergy)).ToArray();
                        double threshold = Math.Max(BurstFinder.DefaultLeast, BurstFinder.DefaultFactor * rho.Order().ElementAt(rho.Length / 2));
                        if (Enumerable.Range(Lead - 32, 65).Any(j => rho[j] >= threshold))
                        {
                            Interlocked.Increment(ref found);
                        }
                    });
                    detect.Add(CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},{noise},{name},{Seeds},{found}"));
                }
            }
        }

        Write("training-detection.csv", "topHz,noiseRms,training,seeds,found", detect);
    }

    private static void Write(string name, string header, IEnumerable<string> lines)
    {
        string dir = Environment.GetEnvironmentVariable("SM_ONSET_LAB_DIR") ?? ".";
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, name), lines.Prepend(header));
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"ONSET wrote {name}"));
    }
}
