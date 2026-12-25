using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: a link that works, and then something happens to it. The path goes away for a while and comes back, one way or both; or a wall appears at one transmitter and stays.
/// One datagram each way every 6 s (or one way only), 0.004 rms noise (60 dB) unless a level is named. For each seed: how long after the path returns each direction is back to 85 percent of its rate before,
/// for three bursts running, and what was delivered. Set SM_OUTAGE=1; SM_OUTAGE_CASES picks cases, SM_OUTAGE_SEEDS how many of seeds 1 to 8, SM_OUTAGE_THREADS how many side by side. SM_OUTAGE_BAND=1 ends every receiver's
/// audio at 8 kHz with a sound card's floor after it, and SM_OUTAGE_OUT names a file the results are added to and runs already in it are skipped.
/// </summary>
public class OutageBench
{
    private const double Settle = 150;
    private const double Watch = 900;

    // Name, the outages (start, length), whether 1->2 and 2->1 go, whether station 2 offers traffic, and the level of a path on which a wall appears at station 1's transmitter instead: the Reading curve, or a low-pass at CutHz; Busy puts the traffic measured on 144.800 MHz, 13 percent of the time, at both receivers.
    internal sealed record Case(string Name, (double At, double For)[] Outages, bool OneToTwo, bool TwoToOne, bool BothSend, double? WallLevel, double CutHz = 0, bool Busy = false);

    /// <summary>What one direction did after the change: its rate before, seconds until it was back (-1 never), mean and last rate since, delivered and offered since, delivered and offered in all, bursts at a lower rate before it was back, and the formats since.</summary>
    internal sealed record Way(double Before, double Back, double Mean, double Last, int Delivered, int Offered, int DeliveredInAll, int OfferedInAll, int Slower, int[] Formats);

    internal static Case Named(string name) => Cases.Single(c => c.Name == name);

    private static readonly Case[] Cases =
    [
        new("both-90", [(Settle, 90)], true, true, true, null),
        new("both-200", [(Settle, 200)], true, true, true, null),
        new("both-400", [(Settle, 400)], true, true, true, null),
        new("oneway-90", [(Settle, 90)], false, true, true, null),
        new("oneway-200", [(Settle, 200)], false, true, true, null),
        new("oneway-400", [(Settle, 400)], false, true, true, null),
        new("onesided-90", [(Settle, 90)], true, true, false, null),
        new("onesided-200", [(Settle, 200)], true, true, false, null),
        new("onesided-400", [(Settle, 400)], true, true, false, null),
        new("mobile", [.. Enumerable.Range(0, 6).Select(i => (Settle + (i * 210.0), 70.0 + (10 * i)))], true, true, true, null),
        new("flap", [(Settle, 90), (Settle + 110, 90)], true, true, true, null),
        new("gap10", [(Settle, 200), (Settle + 210, 90)], true, true, true, null),
        new("gap20", [(Settle, 200), (Settle + 220, 90)], true, true, true, null),
        new("gap10-onesided", [(Settle, 200), (Settle + 210, 90)], true, true, false, null),
        new("wall-5-onesided", [], false, false, false, 5.0),
        new("cut2k-8-onesided", [], false, false, false, 8.0, 2000),
        new("busy-both-200", [(Settle, 200)], true, true, true, null, Busy: true),
        new("busy-onesided-200", [(Settle, 200)], true, true, false, null, Busy: true),
        new("wall-5", [], false, false, true, 5.0),
        new("wall-16", [], false, false, true, 16.0),
        new("cut2k-8", [], false, false, true, 8.0, 2000),
        new("cut2k-12", [], false, false, true, 12.0, 2000),
        new("cut1k5-8", [], false, false, true, 8.0, 1500),
        new("cut1k5-16", [], false, false, true, 16.0, 1500),
        new("cut1k-16", [], false, false, true, 16.0, 1000),
        new("cut1k-25", [], false, false, true, 25.0, 1000),
    ];

    [Fact]
    public void Bench()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_OUTAGE") != "1", "set SM_OUTAGE=1");
        string[] only = (Environment.GetEnvironmentVariable("SM_OUTAGE_CASES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_OUTAGE_SEEDS"), out int s) ? s : 8;
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_OUTAGE_THREADS"), out int t) ? t : 4;
        var jobs = Cases.Where(c => only.Length == 0 || only.Contains(c.Name)).SelectMany(c => Enumerable.Range(1, seeds).Select(seed => (c, seed))).ToList();
        string? outPath = Environment.GetEnvironmentVariable("SM_OUTAGE_OUT");
        if (outPath is not null && File.Exists(outPath))
        {
            HashSet<string> done = [.. File.ReadLines(outPath).Select(l => l.Split(" |")[0])];
            jobs.RemoveAll(j => done.Contains($"OUTAGE {j.c.Name} seed {j.seed}"));
        }

        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            string line = Line(job.c, job.seed);
            lines.Add(line);
            Hostile.Say(line);
            if (outPath is not null)
            {
                lock (lines)
                {
                    File.AppendAllText(outPath, line + "\n");
                }
            }
        });
        Assert.Equal(jobs.Count, lines.Count);
    }

    private static string Line(Case c, int seed)
    {
        (Way[] ways, string leftOut) = One(c, seed);
        string text = string.Create(CultureInfo.InvariantCulture, $"OUTAGE {c.Name} seed {seed}");
        for (int i = 0; i < ways.Length; i++)
        {
            Way w = ways[i];
            text += string.Create(CultureInfo.InvariantCulture, $" | {i + 1}->{2 - i} before {w.Before:F1} back {w.Back:F0} mean {w.Mean:F1} last {w.Last:F1} since {w.Delivered}/{w.Offered} all {w.DeliveredInAll}/{w.OfferedInAll} slower {w.Slower}");
        }

        return text + $" | left out [{leftOut}]";
    }

    internal static (Way[] Ways, string LeftOut) One(Case c, int seed)
    {
        double noise = c.WallLevel is double level ? 0.004 * Math.Pow(10, (60.36 - level) / 20) : 0.004;
        bool band = Environment.GetEnvironmentVariable("SM_OUTAGE_BAND") == "1";
        using var rig = new SimRig(2, seed: seed, noise: noise, bandLimitedReceiveAudio: band, soundCardFloorDb: band ? SimRig.SoundCardFloorDb : null);
        SimNode one = rig.Nodes[0];
        SimNode two = rig.Nodes[1];
        if (c.Busy)
        {
            foreach (SimNode node in rig.Nodes)
            {
                node.Foreign = ForeignTrafficModel.Measured144800(0);
            }
        }

        var barred = new List<string>();
        for (int i = 0; i < 2; i++)
        {
            string name = $"S{i + 1}";
            rig.Stations[i].TraceLevel = TraceLevel.Flow;
            rig.Stations[i].Trace += e =>
            {
                string text = e.ToString()!;
                if (text.Contains("with a narrower one", StringComparison.Ordinal))
                {
                    barred.Add(string.Create(CultureInfo.InvariantCulture, $"{name}@{rig.Stations[0].SampleCount / 48000.0:F0}"));
                }
            };
        }

        double change = Settle;
        double back = c.Outages.Length == 0 ? Settle : c.Outages[^1].At + c.Outages[^1].For;
        double end = back + Watch;
        double gain12 = rig.Channel.Link(one, two).Gain;
        double gain21 = rig.Channel.Link(two, one).Gain;
        var offered = new List<(int From, int Tag, double At)>();
        int tag = 0;
        bool walled = false;
        for (double at = 1; at < end; at += 1)
        {
            rig.RunTo(at);
            bool gone = c.Outages.Any(o => at >= o.At && at < o.At + o.For);
            rig.Channel.Link(one, two).Gain = gone && c.OneToTwo ? 0 : gain12;
            rig.Channel.Link(two, one).Gain = gone && c.TwoToOne ? 0 : gain21;
            if (c.WallLevel is not null && at >= change && !walled)
            {
                if (c.CutHz > 0)
                {
                    one.TransmitLowPassHz = c.CutHz;
                }
                else
                {
                    one.TransmitCurve = UnlikeRadioCase.ReadingCurve;
                }

                walled = true;
            }

            if (at >= 6 && at % 3 == 0)
            {
                int from = (int)(at / 3) % 2 == 0 ? 1 : 2;
                if (from == 1 || c.BothSend || at < 60)
                {
                    tag++;
                    if (rig.Send(from, 3 - from, (from * 1000) + tag) == SendResult.Accepted)
                    {
                        offered.Add((from, (from * 1000) + tag, at));
                    }
                }
            }
        }

        rig.RunTo(end + 40);
        var ways = new List<Way>();
        foreach (int from in c.BothSend ? new[] { 1, 2 } : [1])
        {
            SimNode sender = rig.Nodes[from - 1];
            SimNode receiver = rig.Nodes[2 - from];
            var bursts = sender.Transmitted.GroupBy(x => x.Item1).Select(g => (At: g.Key / 48000.0, Rate: StandardFormats.Rate(g.First().Item2.Format!.Value), Format: g.First().Item2.Format!.Value)).OrderBy(b => b.At).ToList();
            double[] was = [.. bursts.Where(b => b.At < change).TakeLast(9).Select(b => b.Rate).Order()];
            double before = was.Length == 0 ? 0 : was[was.Length / 2];
            var after = bursts.Where(b => b.At > back).ToList();
            double when = -1;
            for (int i = 0; i + 2 < after.Count && when < 0; i++)
            {
                if (after.Skip(i).Take(3).All(b => b.Rate >= 0.85 * before))
                {
                    when = after[i].At - back;
                }
            }

            // what went at a lower rate before it was back
            int slower = after.Count(b => (when < 0 || b.At - back < when) && b.Rate < 0.85 * before);
            double mean = after.Count == 0 ? 0 : after.Average(b => b.Rate);
            var got = receiver.Received.Select(r => r.Data).ToList();
            bool Arrived(int d) => got.Any(x => x.AsSpan().SequenceEqual(SimRig.Datagram(d, 30)));
            var since = offered.Where(o => o.From == from && o.At > back).ToList();
            var all = offered.Where(o => o.From == from && o.At > change).ToList();
            ways.Add(new Way(before, when, mean, after.Count == 0 ? 0 : after[^1].Rate, since.Count(o => Arrived(o.Tag)), since.Count, all.Count(o => Arrived(o.Tag)), all.Count, slower, [.. after.Select(b => b.Format)]));
        }

        return ([.. ways], string.Join(" ", barred));
    }
}
