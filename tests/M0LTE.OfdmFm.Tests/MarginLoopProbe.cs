using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158, the safety margin): where the margin loop takes a steady busy link. Two whole stations in the simulator with the adaptation running as shipped;
/// station 1 sends a 200-byte datagram to station 2 every three seconds and station 2 a 30-byte one back, for SM_ML_BURSTS (300) cycles. For station 2's view of station 1: every burst's
/// format and fate, how each failure was classed, the margin as it moves, and what was delivered for the air time spent. Run it twice, the second time with SM_PROBE_NO_START_HIT=1, to see
/// what the "hit at the start" let-off does. Set SM_MARGIN_LOOP=1 and SM_ML_OUT to a file (appended as runs end; a rerun skips what it holds). SM_ML_THREADS (4), SM_ML_LEVELS, SM_ML_PATHS,
/// SM_ML_SEEDS narrow it.
/// </summary>
public class MarginLoopProbe
{
    private const int Settle = 60;

    [Fact]
    public void Probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MARGIN_LOOP") != "1", "set SM_MARGIN_LOOP=1");
        string? outPath = Environment.GetEnvironmentVariable("SM_ML_OUT");
        Assert.False(string.IsNullOrEmpty(outPath), "set SM_ML_OUT to the results file");
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_ML_THREADS"), out int t) ? t : 4;
        int cycles = int.TryParse(Environment.GetEnvironmentVariable("SM_ML_BURSTS"), out int b) ? b : 300;
        string[] paths = MarginCurveProbe.List("SM_ML_PATHS", "flat,slope");
        double[] levels = [.. MarginCurveProbe.List("SM_ML_LEVELS", "-6,8,24").Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        int[] seeds = [.. MarginCurveProbe.List("SM_ML_SEEDS", "1,2,3,4,5,6,7,8").Select(int.Parse)];
        string mode = Environment.GetEnvironmentVariable("SM_PROBE_NO_START_HIT") == "1" ? "held" : "letoff";

        var done = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(outPath))
        {
            foreach (string line in File.ReadLines(outPath))
            {
                int bar = line.IndexOf('|', StringComparison.Ordinal);
                if (line.StartsWith("ML ", StringComparison.Ordinal) && bar > 0)
                {
                    done.Add(line[..bar]);
                }
            }
        }

        var jobs = new List<(string Key, string Path, double Level, int Seed)>();
        foreach (int seed in seeds)
        {
            foreach (double level in levels)
            {
                foreach (string path in paths)
                {
                    string key = string.Create(CultureInfo.InvariantCulture, $"ML {mode} {path} level {level} seed {seed} ");
                    if (!done.Contains(key))
                    {
                        jobs.Add((key, path, level, seed));
                    }
                }
            }
        }

        var gate = new object();
        Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            (string line, string trace) = Run(job.Key, job.Path, job.Level, job.Seed, cycles);
            lock (gate)
            {
                File.AppendAllText(outPath!, trace + "\n" + line + "\n");
            }
        });
    }

    private static (string Line, string Trace) Run(string key, string path, double level, int seed, int cycles)
    {
        using var rig = new SimRig(2, seed: seed, noise: MarginCurveProbe.NoiseFor(level), bandLimitedReceiveAudio: true);
        AudioCurve? curve = path == "slope" ? UnlikeRadioCase.WinchesterCurve : null;
        rig.Nodes[0].TransmitCurve = curve;
        double[] truth = MarginCurveProbe.TrueQuality(level, MarginCurveProbe.Response(curve));
        Station sender = rig.Stations[0];
        Station receiver = rig.Stations[1];

        // every data burst station 2 read the header of, in order: format, decoded, class, the margin after it, and the true margin of its format
        var heard = new List<(int Format, bool Decoded, LossClass Loss, double Margin, double Effective, double Now)>();
        var gate = new object();
        receiver.AdaptationCalled = c =>
        {
            if (c.IsReport || c.Sender != 1)
            {
                return;
            }

            LinkNeighbour nb = receiver.Adaptation.NeighbourAt(1, c.Now);
            lock (gate)
            {
                heard.Add((c.Format, c.Decoded, c.Loss, nb.Margin, nb.EffectiveMargin, c.Now));
            }
        };

        rig.RunTo(6);
        int refused = 0;
        for (int k = 0; k < cycles; k++)
        {
            double at = 6 + (3.0 * k);
            rig.RunTo(at);
            if (sender.Send(SimRig.Datagram(10_000 + k, 200), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(10_000 + k)) != SendResult.Accepted)
            {
                refused++;
            }

            rig.RunTo(at + 1.8);
            receiver.Send(SimRig.Datagram(50_000 + k, 30), SimRig.Address(1), SimRig.Address(2), LinkProtocol.NoLayer3, new HostTag(50_000 + k));
        }

        rig.RunTo(6 + (3.0 * cycles) + 20);

        // what station 1 put on the air, burst by burst, and which of its datagrams arrived
        var delivered = new HashSet<int>();
        foreach (SimReceived r in rig.Nodes[1].Received)
        {
            for (int k = 0; k < cycles; k++)
            {
                if (!delivered.Contains(k) && r.Data.AsSpan().SequenceEqual(SimRig.Datagram(10_000 + k, 200)))
                {
                    delivered.Add(k);
                    break;
                }
            }
        }

        var bursts = new List<(long Clock, int Format, double Air, List<int> Tags)>();
        foreach ((long clock, TransmittedEvent e) in rig.Nodes[0].Transmitted)
        {
            if (e.Format is not int f)
            {
                continue;
            }

            if (bursts.Count == 0 || bursts[^1].Clock != clock)
            {
                bursts.Add((clock, f, e.AirtimeSeconds, []));
            }

            bursts[^1].Tags.Add((int)e.Tag.Value - 10_000);
        }

        // the steady part: after the first Settle bursts
        double air = 0;
        double rateAir = 0;
        int bytes = 0;
        int sent = 0;
        int lostBursts = 0;
        var formats = new SortedDictionary<int, int>();
        for (int i = Settle; i < bursts.Count; i++)
        {
            (_, int f, double a, List<int> tags) = bursts[i];
            sent++;
            air += a;
            rateAir += a * StandardFormats.Rate(f);
            int got = tags.Count(delivered.Contains);
            bytes += 200 * got;
            if (got == 0)
            {
                lostBursts++;
            }

            formats[f] = formats.GetValueOrDefault(f) + 1;
        }

        int payload = 0;
        int read = 0;
        var classes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        double marginSum = 0;
        double effectiveSum = 0;
        double trueSum = 0;
        var samples = new List<string>();
        for (int i = 0; i < heard.Count; i++)
        {
            if (i % 50 == 49 || i == heard.Count - 1)
            {
                samples.Add(string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{heard[i].Margin:F2}"));
            }

            if (i < Settle)
            {
                continue;
            }

            read++;
            marginSum += heard[i].Margin;
            effectiveSum += heard[i].Effective;
            trueSum += MarginCurveProbe.HonestMargin(heard[i].Format, truth);
            if (!heard[i].Decoded)
            {
                payload++;
                string name = heard[i].Loss.ToString();
                classes[name] = classes.GetValueOrDefault(name) + 1;
            }
        }

        string trace = "TRACE " + key + "| " + string.Join(" ", heard.Select(h => string.Create(CultureInfo.InvariantCulture, $"{h.Format}{(h.Decoded ? "+" : "-" + Short(h.Loss))}")));
        string line = key + string.Create(CultureInfo.InvariantCulture,
            $"| bursts {bursts.Count} steady {sent} lost {lostBursts} read {read} payload {payload} | classes {(classes.Count == 0 ? "-" : string.Join(",", classes.Select(kv => $"{kv.Key}:{kv.Value}")))} | margin mean {(read == 0 ? double.NaN : marginSum / read):F2} effective {(read == 0 ? double.NaN : effectiveSum / read):F2} true {(read == 0 ? double.NaN : trueSum / read):F2} at {string.Join(" ", samples)} | air {air:F1} goodput {(air == 0 ? 0 : bytes * 8 / air / 1000):F3} sentrate {(air == 0 ? 0 : rateAir / air):F3} refused {refused} | formats {string.Join(",", formats.OrderByDescending(kv => kv.Value).Take(4).Select(kv => $"{kv.Key}x{kv.Value}"))}");
        return (line, trace);
    }

    private static string Short(LossClass loss) => loss switch
    {
        LossClass.HitAtStart => "h",
        LossClass.TooAmbitious => "a",
        LossClass.WeakerPath => "w",
        LossClass.Flutter => "f",
        LossClass.IsolatedSymbols => "i",
        LossClass.Sudden => "s",
        _ => "?",
    };
}
