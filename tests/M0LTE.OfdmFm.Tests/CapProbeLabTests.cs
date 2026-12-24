using System.Reflection;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied bandwidth of the real probe (#158): the library's own <c>ProbeRenderer</c> and table, alone, joined to the burst it
/// follows, and against each cap at each calibrated deviation. The probe is found at run time, so this builds without it; run
/// <c>tools/occupied-bandwidth-158/probe-lab.sh</c> to build against a branch that has it. All figures are the FM model's own, without the guard.
/// </summary>
public class CapProbeLabTests
{
    private delegate int RenderProbe(int symbols, int tones, Span<float> samples);

    private const int Sym = BurstRenderer.SymbolSamples;
    private const int FiftyMs = 2400;

    private static readonly double[] Deviations = [2, 3, 4, 5, 5.85, 6.5, 7, 8, 9, 10];
    private static readonly int[] Lengths = [4, 6];

    private static RenderProbe? Renderer()
    {
        MethodInfo? method = typeof(BurstRenderer).Assembly.GetType("M0LTE.OfdmFm.ProbeRenderer")?
            .GetMethod("Render", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, [typeof(int), typeof(int), typeof(Span<float>)]);
        return method?.CreateDelegate<RenderProbe>();
    }

    private static double[] Probe(RenderProbe render, int symbols, int tones)
    {
        var audio = new float[symbols * Sym];
        render(symbols, tones, audio);
        return audio.Select(v => (double)v).ToArray();
    }

    // The widest window of this length, stepping a sixteenth of a symbol, starting from "from" up to "to".
    private static double Widest(double[] body, double deviation, int length, int from, int to)
    {
        double widest = 0;
        // Every start is on one grid from the first sample, so that the same stretch reads the same whoever asks.
        int step = Sym / 16;
        for (int start = (Math.Max(0, from) + step - 1) / step * step; start <= to && start + length <= body.Length; start += step)
        {
            widest = Math.Max(widest, Window(body, deviation * 1000, start, length));
        }

        return widest;
    }

    [ThreadStatic]
    private static Dictionary<int, (double[] Re, double[] Im, ComplexFft Fft)>? t_window;

    // PeakHandlingLab.FmOccupiedKhz over one window, to the same figures, with the buffers and the transform kept for each thread: the join row
    // takes millions of windows, and making them anew each time leaves one core working and the rest waiting on the collector.
    internal static double Window(double[] body, double fullScaleDeviationHz, int start, int length)
    {
        int size = 4096;
        while (size < length)
        {
            size <<= 1;
        }

        t_window ??= [];
        if (!t_window.TryGetValue(size, out var kept))
        {
            t_window[size] = kept = (new double[size], new double[size], new ComplexFft(size));
        }

        (double[] re, double[] im, ComplexFft fft) = kept;
        Array.Clear(re);
        Array.Clear(im);
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            phase += 2 * Math.PI * fullScaleDeviationHz * body[start + i] / BurstRenderer.SampleRate;
            double window = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / length));
            re[i] = Math.Cos(phase) * window;
            im[i] = Math.Sin(phase) * window;
        }

        fft.Forward(re, im);
        double total = 0;
        for (int k = 0; k < size; k++)
        {
            total += (re[k] * re[k]) + (im[k] * im[k]);
        }

        double accumulated = (re[0] * re[0]) + (im[0] * im[0]);
        int half = 1;
        while (accumulated < 0.99 * total && half < size / 2)
        {
            accumulated += (re[half] * re[half]) + (im[half] * im[half]);
            accumulated += (re[size - half] * re[size - half]) + (im[size - half] * im[size - half]);
            half++;
        }

        return 2.0 * (half - 1) * BurstRenderer.SampleRate / size / 1000.0;
    }

    private static double Widest(double[] body, double deviation, int length) => Widest(body, deviation, length, 0, body.Length - length);

    [Fact]
    public void Measure_the_real_probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the probe");
        RenderProbe? render = Renderer();
        Assert.SkipWhen(render is null, "this build has no ProbeRenderer: use tools/occupied-bandwidth-158/probe-lab.sh");
        var rows = new CapTableLabTests.LabRows(new CapLabWave());
        var options = new ParallelOptions { MaxDegreeOfParallelism = 5 };

        // The probe alone: the whole of it, the widest window of each length at any start, and the design's lookup (the row at the probe's drive).
        var alone = new System.Collections.Concurrent.ConcurrentDictionary<(int, int, int), (double Whole, double One, double Two, double Four, double Six, double Fifty, double Row)>();
        Parallel.For(0, 16 * Lengths.Length * Deviations.Length, options, i =>
        {
            int d = i % Deviations.Length;
            int p = i / Deviations.Length % Lengths.Length;
            int top = i / Deviations.Length / Lengths.Length;
            int symbols = Lengths[p];
            int tones = CapLabWave.TopLastBins[top] - CapLabWave.FirstBin + 1;
            double deviation = Deviations[d];
            double[] body = Probe(render, symbols, tones);
            alone[(top, p, d)] = (
                PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000),
                Widest(body, deviation, Sym),
                Widest(body, deviation, 2 * Sym),
                Widest(body, deviation, 4 * Sym),
                symbols >= 6 ? Widest(body, deviation, 6 * Sym) : double.NaN,
                Widest(body, deviation, FiftyMs),
                rows.At(top, 20 * Math.Log10(PeakHandlingLab.Levels(body).Rms / BurstRenderer.RmsFull), deviation));
        });

        using (var file = new CapTableLabTests.ResumableCsv("probe-real.csv", "topHz,symbols,deviationKhz,whole,win1,win2,win4,win6,win50ms,rowKhz", fresh: true))
        {
            file.Add(alone.OrderBy(a => a.Key).Select(a => CapTableLabTests.Csv(
                $"{CapLabWave.TopHz[a.Key.Item1]},{Lengths[a.Key.Item2]},{Deviations[a.Key.Item3]},{a.Value.Whole:F3},{a.Value.One:F3},{a.Value.Two:F3},{a.Value.Four:F3},{a.Value.Six:F3},{a.Value.Fifty:F3},{a.Value.Row:F3}")));
        }

        // The cap table the design asks for: the probe's own width per top and deviation, the widest of every window and the whole, no guard.
        using (var file = new CapTableLabTests.ResumableCsv("probe-table.csv", "topHz," + string.Join(",", Deviations.Select(d => CapTableLabTests.Csv($"khzAt{d}"))), fresh: true))
        {
            int six = Array.IndexOf(Lengths, 6);
            file.Add(Enumerable.Range(0, 16).Select(top => CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},") + string.Join(",", Enumerable.Range(0, Deviations.Length).Select(d =>
            {
                var a = alone[(top, six, d)];
                return CapTableLabTests.Csv($"{new[] { a.Whole, a.One, a.Two, a.Fifty }.Max():F3}");
            }))));
        }

        // What each cap permits, by three readings of "inside the cap", each with the table's guard: the design's lookup, the whole probe, and every window.
        using (var file = new CapTableLabTests.ResumableCsv("probe-caps.csv", "capKhz,deviationKhz,symbols,byRowTopHz,byWholeTopHz,byEveryWindowTopHz", fresh: true))
        {
            var lines = new List<string>();
            foreach (double cap in new[] { 11.0, 16.0 })
            {
                for (int d = 0; d < Deviations.Length; d++)
                {
                    for (int p = 0; p < Lengths.Length; p++)
                    {
                        string Top(Func<(double Whole, double One, double Two, double Four, double Six, double Fifty, double Row), double> figure)
                        {
                            for (int top = 0; top < 16; top++)
                            {
                                if (figure(alone[(top, p, d)]) + OccupiedBandwidth.TotalGuardKhz <= cap)
                                {
                                    return CapLabWave.TopHz[top].ToString(System.Globalization.CultureInfo.InvariantCulture);
                                }
                            }

                            return "none";
                        }

                        lines.Add(CapTableLabTests.Csv(
                            $"{cap},{Deviations[d]},{Lengths[p]},{Top(a => a.Row)},{Top(a => a.Whole)},{Top(a => Math.Max(a.Whole, Math.Max(a.One, Math.Max(a.Two, a.Fifty))))}"));
                    }
                }
            }

            file.Add(lines);
        }

        // The join: a burst and the probe straight after it, as one piece of audio. A data burst of each top, a lone report on each opening, and an
        // identification; each at drive 0 and +6. "Over" is how far a window across the join reads over the widest window of that length on either
        // side of it; "wholeOver" is the whole of burst and probe over the wider of the two alone.
        var bursts = new List<(string Kind, int TopHz, int Drive, double[] Body)>();
        var lab = new CapLabWave();
        foreach (int drive in new[] { 0, 6 })
        {
            for (int top = 0; top < 16; top++)
            {
                int lastBin = CapLabWave.TopLastBins[top];
                bursts.Add(("data", CapLabWave.TopHz[top], drive, lab.Burst(CapLabWave.FirstBin, lastBin, 31, drive, 4, 1, 0, CapTableLabTests.HeaderFormat(lastBin, 31))));
            }

            foreach ((FormatOpening opening, int hz) in new[] { (FormatOpening.Full, 8000), (FormatOpening.UpTo3000Hz, 3000), (FormatOpening.UpTo1500Hz, 1500) })
            {
                var renderer = new BurstRenderer(0);
                var audio = new float[renderer.ReportSamples(opening)];
                renderer.RenderReport(BurstHeader.Report(1, 2, StandardFormats.FirstContact, false), opening, drive, audio);
                bursts.Add(("report", hz, drive, audio.Select(v => (double)v).ToArray()));
            }

            bursts.Add(("identification", 1500, drive, lab.Burst(CapLabWave.FirstBin, CapLabWave.TopLastBins[13], 0, drive, 8, 1, 0, StandardFormats.FirstContact)));
        }

        double[] joinDeviations = [2, 4, 5.85, 8, 10];
        var joins = new System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int), string>();
        Parallel.For(0, bursts.Count * 16 * Lengths.Length * joinDeviations.Length, options, i =>
        {
            int d = i % joinDeviations.Length;
            int p = i / joinDeviations.Length % Lengths.Length;
            int top = i / joinDeviations.Length / Lengths.Length % 16;
            int b = i / joinDeviations.Length / Lengths.Length / 16;
            var burst = bursts[b];
            double deviation = joinDeviations[d];
            double[] probe = Probe(render, Lengths[p], CapLabWave.TopLastBins[top] - CapLabWave.FirstBin + 1);
            double[] both = [.. burst.Body, .. probe];
            int join = burst.Body.Length;
            var over = new List<double>();
            foreach (int length in new[] { Sym, 2 * Sym, FiftyMs })
            {
                double across = Widest(both, deviation, length, join - length + (Sym / 16), join - (Sym / 16));
                double sides = Math.Max(Widest(burst.Body, deviation, length), Widest(probe, deviation, length));
                over.Add(across - sides);
            }

            // A lone report is shorter than one of the averaging windows, so it and its join are measured as one window each.
            double Whole(double[] body) => burst.Kind == "report"
                ? PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000, 0, body.Length)
                : PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000);
            double whole = Whole(both);
            double wholeSides = Math.Max(Whole(burst.Body), Whole(probe));
            joins[(b, top, p, d)] = CapTableLabTests.Csv(
                $"{burst.Kind},{burst.TopHz},{burst.Drive},{CapLabWave.TopHz[top]},{Lengths[p]},{deviation},{over[0]:F3},{over[1]:F3},{over[2]:F3},{whole:F3},{whole - wholeSides:F3}");
        });
        using (var file = new CapTableLabTests.ResumableCsv("probe-join.csv", "burst,burstTopHz,burstDriveDb,probeTopHz,symbols,deviationKhz,over1,over2,over50ms,whole,wholeOver", fresh: true))
        {
            file.Add(joins.OrderBy(j => j.Key).Select(j => j.Value));
        }

        Hostile.Say($"CAPLAB realprobe {alone.Count} {joins.Count}");
    }

    /// <summary>
    /// The join row: a lone report with the probe straight after it. The reports are those the cap lets a station send (each opening, every whole
    /// drive from 0 to 9 where the opening's row fits the cap, 64 headers). A probe top is allowed after a lone report when no window across the join
    /// reads over the cap, unless it reads within 0.1 kHz of what that report reads on its own, which no choice of probe changes. The permitted
    /// top never rises with deviation: each is the narrowest permitted at that deviation or any below it. Writes
    /// <c>probe-join-row.csv</c> and, per top, <c>probe-join-detail.csv</c>.
    /// </summary>
    [Fact]
    public void Measure_the_join_row()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the probe");
        RenderProbe? render = Renderer();
        Assert.SkipWhen(render is null, "this build has no ProbeRenderer: use tools/occupied-bandwidth-158/probe-lab.sh");
        var options = new ParallelOptions { MaxDegreeOfParallelism = 5 };
        double[] sample = Probe(render, 6, 120);
        Assert.Equal(PeakHandlingLab.FmOccupiedKhz(sample, 5850, 132, 2400), Window(sample, 5850, 132, 2400));
        Assert.Equal(PeakHandlingLab.FmOccupiedKhz(sample, 3000, 0, 2 * Sym), Window(sample, 3000, 0, 2 * Sym));
        var rows = new CapTableLabTests.LabRows(new CapLabWave());
        int[] lengths = [Sym, 2 * Sym, FiftyMs];

        var reports = new List<(FormatOpening Opening, int Drive, double[] Body)>();
        foreach (FormatOpening opening in new[] { FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz })
        {
            foreach (int drive in Enumerable.Range(0, 10))
            {
                for (int header = 0; header < 64; header++)
                {
                    var renderer = new BurstRenderer(0);
                    var audio = new float[renderer.ReportSamples(opening)];
                    renderer.RenderReport(BurstHeader.Report(1 + ((header * 7) % 62), 1 + ((header * 13 + 1) % 62), (header * 37) % StandardFormats.Count, header % 2 == 1), opening, drive, audio);
                    reports.Add((opening, drive, audio.Select(v => (double)v).ToArray()));
                }
            }
        }

        var own = new double[reports.Count, Deviations.Length];
        Parallel.For(0, reports.Count * Deviations.Length, options, i =>
        {
            int d = i % Deviations.Length;
            int r = i / Deviations.Length;
            // The report on its own, followed by a resting carrier, so that its last symbol is read at the middle of a window too.
            double[] alone = [.. reports[r].Body, .. new double[2 * Sym]];
            own[r, d] = lengths.Max(length => Widest(alone, Deviations[d], length));
        });

        var probeOwn = new double[16, Deviations.Length];
        var across = new double[16, Deviations.Length, reports.Count];
        Parallel.For(0, 16 * Deviations.Length, options, i =>
        {
            int d = i % Deviations.Length;
            int top = i / Deviations.Length;
            double[] probe = Probe(render, 6, CapLabWave.TopLastBins[top] - CapLabWave.FirstBin + 1);
            probeOwn[top, d] = Math.Max(PeakHandlingLab.FmOccupiedKhz(probe, Deviations[d] * 1000), lengths.Max(length => Widest(probe, Deviations[d], length)));
            for (int r = 0; r < reports.Count; r++)
            {
                // A report no cap here lets a station send at this deviation needs no measuring.
                int opening = reports[r].Opening == FormatOpening.Full ? 0 : reports[r].Opening == FormatOpening.UpTo3000Hz ? 7 : 13;
                if (rows.At(opening, reports[r].Drive, Deviations[d]) > 16 - OccupiedBandwidth.TotalGuardKhz)
                {
                    continue;
                }

                double[] both = [.. reports[r].Body, .. probe];
                int join = reports[r].Body.Length;
                across[top, d, r] = lengths.Max(length => Widest(both, Deviations[d], length, join - length + (Sym / 16), join - (Sym / 16)));
            }
        });

        using var file = new CapTableLabTests.ResumableCsv("probe-join-row.csv", "capKhz,deviationKhz,aloneTopHz,afterReportTopHz,aloneMeasuredTopHz,afterReportMeasuredTopHz", fresh: true);
        var lines = new List<string>();
        var rows2 = new List<string>();
        foreach (double cap in new[] { 11.0, 16.0 })
        {
            // The narrowest permitted so far, going up the deviations (which are listed rising): the top's place among the sixteen, 16 for none.
            int aloneSoFar = 0;
            int afterSoFar = 0;
            for (int d = 0; d < Deviations.Length; d++)
            {
                double limit = cap - OccupiedBandwidth.TotalGuardKhz;
                int[] allowed = Enumerable.Range(0, reports.Count)
                    .Where(r => rows.At(reports[r].Opening == FormatOpening.Full ? 0 : reports[r].Opening == FormatOpening.UpTo3000Hz ? 7 : 13, reports[r].Drive, Deviations[d]) <= limit)
                    .ToArray();
                int aloneHere = 16;
                int afterHere = 16;
                for (int top = 15; top >= 0; top--)
                {
                    // How far over the cap the join takes it, the report's own reading not counted against the probe.
                    double over = allowed.Select(r => across[top, d, r] - Math.Max(limit, own[r, d] + 0.1)).DefaultIfEmpty(0).Max();
                    double joined = allowed.Select(r => across[top, d, r] - own[r, d]).DefaultIfEmpty(0).Max();
                    bool fits = probeOwn[top, d] <= limit;
                    aloneHere = fits ? top : aloneHere;
                    afterHere = fits && over <= 0 ? top : afterHere;
                    rows2.Add(CapTableLabTests.Csv($"{cap},{Deviations[d]},{CapLabWave.TopHz[top]},{probeOwn[top, d]:F3},{joined:F3},{over:F3},{allowed.Length}"));
                }

                aloneSoFar = Math.Max(aloneSoFar, aloneHere);
                afterSoFar = Math.Max(afterSoFar, afterHere);
                lines.Add(CapTableLabTests.Csv($"{cap},{Deviations[d]},{Name(aloneSoFar)},{Name(afterSoFar)},{Name(aloneHere)},{Name(afterHere)}"));
            }
        }

        file.Add(lines);
        using var detail = new CapTableLabTests.ResumableCsv("probe-join-detail.csv", "capKhz,deviationKhz,topHz,probeKhz,joinOverReportKhz,joinOverCapKhz,reportsAllowed", fresh: true);
        detail.Add(rows2);
        Hostile.Say("CAPLAB joinrow");
    }

    private static string Name(int top) => top > 15 ? "none" : CapLabWave.TopHz[top].ToString(System.Globalization.CultureInfo.InvariantCulture);
}
