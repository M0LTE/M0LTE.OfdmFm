using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: what the modem settles on, and what it measures at the bottom of the band, when the path from station 1 to station 2 is cut at the
/// transmitter or at the receiver, at several signal levels. Seeds 1 to 8. Set SM_EDGE_PROBE=1; SM_EDGE_THREADS sets how many runs go side by side, SM_EDGE_SEEDS picks the seeds (1,2,3),
/// SM_EDGE_BAND=1 ends every receiver's audio at 8 kHz with a sound card's floor after it, SM_EDGE_DRIVE=1 turns the adaptive drive on, and SM_EDGE_OUT names a file the results are added to and runs already in it are skipped.
/// </summary>
public class BandEdgeProbe
{
    // The level is the signal to noise ratio on a carrier at 1 kHz for a full-band burst at full drive: 0.004 rms of the sim's FM-shaped noise is 60.4 dB.
    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static readonly (string Name, Action<SimRig> Configure)[] Cases =
    [
        ("control", _ => { }),
        ("tx-hp400", r => r.Nodes[0].TransmitHighPassHz = 400),
        ("rx-hp400", r => r.Nodes[1].ReceiveHighPassHz = 400),
        ("tx-reading", r => r.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve),
        ("rx-reading", r => r.Nodes[1].ReceiveCurve = UnlikeRadioCase.ReadingCurve),

        // With both receivers band-limited at 8 kHz, as a radio's audio is: the sim's noise otherwise rises to 24 kHz and the weak levels fail to detect.
        ("control-lp8", r => Lp8(r)),
        ("tx-hp400-lp8", r => { Lp8(r); r.Nodes[0].TransmitHighPassHz = 400; }),
        ("rx-hp400-lp8", r => { Lp8(r); r.Nodes[1].ReceiveHighPassHz = 400; }),
        ("tx-hp300-lp8", r => { Lp8(r); r.Nodes[0].TransmitHighPassHz = 300; }),
        ("rx-hp300-lp8", r => { Lp8(r); r.Nodes[1].ReceiveHighPassHz = 300; }),
        ("tx-reading-lp8", r => { Lp8(r); r.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve; }),

        // A path that slopes with no wall: the Winchester curve at the transmitter (13 dB down at 3 kHz, 38 dB at 8 kHz).
        ("tx-slope-lp8", r => { Lp8(r); r.Nodes[0].TransmitCurve = UnlikeRadioCase.WinchesterCurve; }),

        // The key-up cases of the unlike-radio tier (run them at level 60.36, the tier's own noise): station 2 loses the first 150 ms of every transmission.
        ("tx-cut2k", r => r.Nodes[0].TransmitLowPassHz = 2000),
        ("tx-cut3k", r => r.Nodes[0].TransmitLowPassHz = 3000),
        ("rx-cut2k", r => r.Nodes[1].ReceiveLowPassHz = 2000),
        ("rx-cut3k", r => r.Nodes[1].ReceiveLowPassHz = 3000),
        ("tx-hp300", r => r.Nodes[0].TransmitHighPassHz = 300),
        ("rx-hp300", r => r.Nodes[1].ReceiveHighPassHz = 300),
        ("tx-slope", r => r.Nodes[0].TransmitCurve = UnlikeRadioCase.WinchesterCurve),
        ("tx-wall-hp400", r => { r.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve; r.Nodes[0].TransmitHighPassHz = 400; }),
        ("keyup150", r => r.Nodes[1].KeyUpSamples = UnlikeRadioCase.LostFirst150msSamples),
        ("keyup150-rxcut3k", r => { r.Nodes[1].KeyUpSamples = UnlikeRadioCase.LostFirst150msSamples; r.Nodes[1].ReceiveLowPassHz = UnlikeRadioCase.Cut3k; }),
    ];

    private static void Lp8(SimRig r)
    {
        r.Nodes[0].ReceiveLowPassHz = 8000;
        r.Nodes[1].ReceiveLowPassHz = 8000;
    }

    [Fact]
    public void Probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_EDGE_PROBE") != "1", "set SM_EDGE_PROBE=1");
        double[] levels = (Environment.GetEnvironmentVariable("SM_EDGE_LEVELS") ?? "-8,5,20,35").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string[] only = (Environment.GetEnvironmentVariable("SM_EDGE_CASES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_EDGE_THREADS"), out int t) ? t : 4;
        int[] seeds = (Environment.GetEnvironmentVariable("SM_EDGE_SEEDS") ?? "1,2,3,4,5,6,7,8").Split(',').Select(int.Parse).ToArray();
        bool band = Environment.GetEnvironmentVariable("SM_EDGE_BAND") == "1";
        string? outPath = Environment.GetEnvironmentVariable("SM_EDGE_OUT");
        var done = new HashSet<string>(StringComparer.Ordinal);
        if (outPath is not null && File.Exists(outPath))
        {
            done = [.. File.ReadLines(outPath).Where(l => l.StartsWith("EDGE ", StringComparison.Ordinal)).Select(l => l[..l.IndexOf('|', StringComparison.Ordinal)].Trim())];
        }

        var jobs = new List<(string Name, Action<SimRig> Configure, double Level, int Seed)>();
        foreach (var c in Cases)
        {
            if (only.Length > 0 && !only.Contains(c.Name))
            {
                continue;
            }

            foreach (double level in levels)
            {
                foreach (int seed in seeds)
                {
                    if (!done.Contains(string.Create(CultureInfo.InvariantCulture, $"EDGE {c.Name} level {level} seed {seed}")))
                    {
                        jobs.Add((c.Name, c.Configure, level, seed));
                    }
                }
            }
        }

        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            Station.AdaptationCall? last = null;
            Station.AdaptationCall? widest = null;
            UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.Control, job.Seed, drive: Environment.GetEnvironmentVariable("SM_EDGE_DRIVE") == "1", noise: NoiseFor(job.Level), bandLimitedReceiveAudio: band, soundCardFloorDb: band ? SimRig.SoundCardFloorDb : null, configure: rig =>
            {
                job.Configure(rig);
                rig.Stations[1].AdaptationCalled = c =>
                {
                    if (!c.IsReport && c.Sender == 1 && c.Decoded && c.Quality.Length == 333)
                    {
                        last = c;
                        if (widest is not { } w || StandardFormats.Describe(c.Format).Carriers >= StandardFormats.Describe(w.Format).Carriers)
                        {
                            widest = c;
                        }
                    }
                };
            });
            UnlikeDirection d = run.OneToTwo;
            UnlikeDirection back = run.TwoToOne;
            int[] formats = d.Formats.Length == 0 ? [] : d.Formats.Split(',').Select(int.Parse).ToArray();
            int[] tail = formats.TakeLast(20).ToArray();
            int mode = tail.Length == 0 ? -1 : tail.GroupBy(f => f).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            int share = tail.Count(f => f == mode);
            double meanRate = tail.Length == 0 ? 0 : tail.Average(f => StandardFormats.Rate(f));
            string line = string.Create(CultureInfo.InvariantCulture, $"EDGE {job.Name} level {job.Level} seed {job.Seed} | bursts {d.Bursts} lost {d.LostBursts} delivered {d.Delivered}/{d.Sent} offered {d.Offered} | back bursts {back.Bursts} lost {back.LostBursts} delivered {back.Delivered}/{back.Sent} offered {back.Offered} | tail mode fmt {mode} x{share} rate {(mode < 0 ? 0 : StandardFormats.Rate(mode)):F2} mean {meanRate:F2} lo {d.TailLowRate:F2} hi {d.TailHighRate:F2} | band {d.BandTopHz:F0} low {d.LowEdgeHz:F0} | back tail lo {back.TailLowRate:F2} hi {back.TailHighRate:F2} leads {run.LeadOneMs:F0} {run.LeadTwoMs:F0} | last {Shape(last)} | widest {Shape(widest)}");
            lines.Add(line);
            Hostile.Say(line);
            if (outPath is not null)
            {
                lock (lines)
                {
                    File.AppendAllText(outPath, line + "\n");
                }
            }

            if (Environment.GetEnvironmentVariable("SM_EDGE_TRACE") == "1")
            {
                Hostile.Say($"TRACE {job.Name} level {job.Level} seed {job.Seed} formats {d.Formats} lost [{d.LostIndices}]");
                foreach (string l in run.Trace.Take(20000))
                {
                    Hostile.Say($"TRACE {job.Name} level {job.Level} seed {job.Seed} {l}");
                }
            }
        });
        Assert.Equal(jobs.Count, lines.Count);
    }

    // The measured quality less the footing: the passband median (0.5 to 2.5 kHz), then each of the bottom ten carriers against it, then the medians near 2.3, 2.6 and 2.9 kHz against it.
    private static string Shape(Station.AdaptationCall? call)
    {
        if (call is not { } c)
        {
            return "none";
        }

        double footing = c.FootingDb ?? LinkAdaptation.Footing(c.Format);
        double Db(int i) => (10 * Math.Log10(Math.Max(c.Quality[i], 1e-30))) - footing;
        double Median(double fromHz, double toHz)
        {
            var v = new List<double>();
            for (int i = 0; i < 333; i++)
            {
                double hz = (9 + i) * 48000.0 / 2048;
                if (hz >= fromHz && hz <= toHz && !double.IsNaN(c.Quality[i]))
                {
                    v.Add(Db(i));
                }
            }

            v.Sort();
            return v.Count == 0 ? double.NaN : v[v.Count / 2];
        }

        double pass = Median(500, 2500);
        string bottom = string.Join(" ", Enumerable.Range(0, 10).Select(i => double.IsNaN(c.Quality[i]) ? "nan" : (Db(i) - pass).ToString("F0", CultureInfo.InvariantCulture)));
        return string.Create(CultureInfo.InvariantCulture, $"fmt {c.Format} pass {pass:F1} bottom [{bottom}] 1k {Median(900, 1100) - pass:F0} 2.3k {Median(2200, 2400) - pass:F0} 2.6k {Median(2500, 2700) - pass:F0} 2.9k {Median(2800, 3000) - pass:F0} 5k {Median(4800, 5200) - pass:F0}");
    }
}
