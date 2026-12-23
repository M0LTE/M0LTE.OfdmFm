using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: the two-station cases of M0LTE.OfdmFm#153. Two stations in the simulator with steady traffic, seeds 1 to 8, at a level set by the noise, flat or with a high-pass at the
/// transmitter or the receiver, with both receivers band-limited at 8 kHz or wide. Each run prints what was delivered and what the link settled on. Set SM_EDGE_PROBE=1; SM_EDGE_LEVELS and SM_EDGE_CASES
/// choose, SM_EDGE_THREADS sets how many runs go side by side.
/// <para>SM_EDGE_RECORD picks what the link's record is when the second four minutes of traffic begin: <c>forget</c> leaves eleven minutes of silence after the first four (so both ends have forgotten the
/// other, as the ten-minute rule has it), <c>restart</c> makes station 2 forget station 1 at four minutes with traffic going on (one end restarted). Both then run four more minutes; what the second four minutes
/// delivered is the run's total less the plain run's.</para>
/// </summary>
public class ReachTwoStationProbe
{
    // The level is the signal to noise ratio on a carrier at 1 kHz for a full-band burst at full drive: 0.004 rms of the sim's FM-shaped noise is 60.4 dB.
    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static readonly (string Name, Action<SimRig> Configure)[] Cases =
    [
        ("flat-wide", _ => { }),
        ("flat-lp8", r => Lp8(r)),
        ("tx-hp300-lp8", r => { Lp8(r); r.Nodes[0].TransmitHighPassHz = 300; }),
        ("rx-hp300-lp8", r => { Lp8(r); r.Nodes[1].ReceiveHighPassHz = 300; }),
        ("tx-hp400-lp8", r => { Lp8(r); r.Nodes[0].TransmitHighPassHz = 400; }),
        ("rx-hp400-lp8", r => { Lp8(r); r.Nodes[1].ReceiveHighPassHz = 400; }),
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
        double[] levels = (Environment.GetEnvironmentVariable("SM_EDGE_LEVELS") ?? "-20,-18,-16,-14,-12,-10,-8,-4,0").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string[] only = (Environment.GetEnvironmentVariable("SM_EDGE_CASES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_EDGE_THREADS"), out int t) ? t : 4;
        var jobs = new List<(string Name, Action<SimRig> Configure, double Level, int Seed)>();
        foreach (var c in Cases)
        {
            if (only.Length > 0 && !only.Contains(c.Name))
            {
                continue;
            }

            foreach (double level in levels)
            {
                for (int seed = 1; seed <= 8; seed++)
                {
                    jobs.Add((c.Name, c.Configure, level, seed));
                }
            }
        }

        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            Station.AdaptationCall? last = null;
            Station.AdaptationCall? widest = null;
            string record = Environment.GetEnvironmentVariable("SM_EDGE_RECORD") ?? "";
            double traffic = record == "forget" ? 240 + 660 + 240 : record == "restart" ? 480 : 240;
            Func<double, bool>? quiet = record == "forget" ? at => at >= 240 && at < 900 : null;
            bool restarted = false;
            Action<SimRig, double>? tick = record == "restart" ? (rig, at) =>
            {
                if (at >= 240 && !restarted)
                {
                    restarted = true;
                    rig.Stations[1].Adaptation.Forget(1);
                }
            } : null;
            UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.Control, job.Seed, trafficSeconds: traffic, noise: NoiseFor(job.Level), quiet: quiet, tick: tick, configure: rig =>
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
            int[] formats = d.Formats.Length == 0 ? [] : d.Formats.Split(',').Select(int.Parse).ToArray();
            int[] tail = formats.TakeLast(20).ToArray();
            int mode = tail.Length == 0 ? -1 : tail.GroupBy(f => f).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            int share = tail.Count(f => f == mode);
            double meanRate = tail.Length == 0 ? 0 : tail.Average(f => StandardFormats.Rate(f));
            string line = string.Create(CultureInfo.InvariantCulture, $"EDGE {job.Name}{(record.Length > 0 ? "+" + record : "")} level {job.Level} seed {job.Seed} | bursts {d.Bursts} lost {d.LostBursts} delivered {d.Delivered}/{d.Sent} | tail mode fmt {mode} x{share} rate {(mode < 0 ? 0 : StandardFormats.Rate(mode)):F2} mean {meanRate:F2} lo {d.TailLowRate:F2} hi {d.TailHighRate:F2} | band {d.BandTopHz:F0} low {d.LowEdgeHz:F0} | last {Shape(last)} | widest {Shape(widest)}");
            lines.Add(line);
            Hostile.Say(line);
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
