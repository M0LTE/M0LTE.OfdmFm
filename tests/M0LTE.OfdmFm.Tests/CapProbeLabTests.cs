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
        for (int start = Math.Max(0, from); start <= to && start + length <= body.Length; start += Sym / 16)
        {
            widest = Math.Max(widest, PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000, start, length));
        }

        return widest;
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
}
