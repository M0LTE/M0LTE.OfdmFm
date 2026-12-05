using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>One case of the reply-wait grid: the two ends' path gains and, optionally, a third station or a rate step.</summary>
public sealed record ReplyWaitCase(string Name, double AtoB, double BtoA, bool Third, double StepAt = -1, double StepSeconds = 0, double StepDb = 0);

/// <summary>
/// The reply-wait grid (packet-net/pdn-soundmodem#1013, the design's section 8): every reply that came starts inside the upper figure, over a grid of path quality, asymmetry, a rate step mid-run and a third station.
/// Gated (<c>SM_MASK_GATE=1</c>): several minutes of simulated traffic. The reply is the first burst from the neighbour addressed to the requester after a burst that asked for a report; time the channel was busy, whoever
/// held it, is not counted, as the design defines the wait. Every seed is printed and none is chosen. One class per case, so the cases run beside each other.
/// </summary>
public abstract class ReplyWaitGridBase
{
    private const double Rate = 48000;
    private const double IntervalSeconds = 5;
    private const double RunSeconds = 240;
    private const int SeedCount = 30;

    protected abstract ReplyWaitCase Case { get; }

    private sealed record Reply(double GapSeconds, double BusySeconds, double UpperSeconds)
    {
        public double WaitSeconds => GapSeconds - BusySeconds;
    }

    [Fact]
    public void Replies_that_came_start_inside_the_upper_reply_wait()
    {
        Hostile.Gate();
        int all = 0;
        int inside = 0;
        for (int seed = 1; seed <= SeedCount; seed++)
        {
            List<Reply> replies = Run(Case, seed);
            int good = replies.Count(r => r.WaitSeconds <= r.UpperSeconds);
            all += replies.Count;
            inside += good;
            double percent = replies.Count == 0 ? 100 : 100.0 * good / replies.Count;
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"REPLYWAIT case={Case.Name} seed={seed} inside={good} replies={replies.Count} percent={percent:F2}"));
        }

        double total = all == 0 ? 0 : 100.0 * inside / all;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"REPLYWAIT case={Case.Name} total inside={inside} replies={all} percent={total:F2}"));
        all.Should().BeGreaterThan(0);
        total.Should().BeGreaterThanOrEqualTo(99.0, "at least 99 percent of replies that came start inside the upper figure, the agreed target");
    }

    private static List<Reply> Run(ReplyWaitCase scenario, int seed)
    {
        var rig = new SimRig(scenario.Third ? 3 : 2, seed: seed, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = scenario.AtoB;
        rig.Channel.Link(b, a).Gain = scenario.BtoA;
        if (scenario.Third)
        {
            rig.Channel.Link(rig.Nodes[2], b).Gain = 1.0;
            rig.Channel.Link(b, rig.Nodes[2]).Gain = 1.0;
        }

        var reports = new List<(long Start, long Since)>();
        b.Station.ModemSent += e =>
        {
            if (e.Kind == ModemSentKind.Report)
            {
                reports.Add((b.Station.SampleCount, b.Station.ModemSentSince));
            }
        };

        rig.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
            // Settle the link: these bursts are not measured.
            rig.Send(1, 2, 1000 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(8);
        }

        double start = rig.Channel.Clock / Rate;
        if (scenario.StepAt >= 0)
        {
            rig.Channel.StepPath(a, b, (long)((start + scenario.StepAt) * Rate), -scenario.StepDb);
            rig.Channel.StepPath(b, a, (long)((start + scenario.StepAt) * Rate), -scenario.StepDb);
            rig.Channel.StepPath(a, b, (long)((start + scenario.StepAt + scenario.StepSeconds) * Rate), +scenario.StepDb);
            rig.Channel.StepPath(b, a, (long)((start + scenario.StepAt + scenario.StepSeconds) * Rate), +scenario.StepDb);
        }

        int sent = 0;
        double end = start;
        while (end < start + RunSeconds)
        {
            if (rig.Send(1, 2, sent, reportWanted: true) == SendResult.Accepted)
            {
                sent++;
            }

            if (scenario.Third && sent % 2 == 0)
            {
                rig.Send(3, 2, 5000 + sent, length: 60);
            }

            rig.Run(IntervalSeconds);
            end += IntervalSeconds;
        }

        return Measure(a, rig.Nodes, reports);
    }

    /// <summary>
    /// Each data burst from A that asked for a report whose report came: the gap from the burst's end to the report's start, and the time the channel was busy in it. A report is paired by the burst end it answers, which the station records for a test,
    /// so a report that starts after the next asked burst stays this burst's late reply and is never credited to the next.
    /// </summary>
    private static List<Reply> Measure(SimNode a, IReadOnlyList<SimNode> nodes, List<(long Start, long Since)> reports)
    {
        var asked = a.BurstsSent.Where(x => x.Asked && x.Dest == 2).Select(x => x.End).OrderBy(x => x).ToList();
        var firstByBurst = new Dictionary<long, long>();
        foreach ((long Start, long Since) report in reports.OrderBy(r => r.Start))
        {
            if (!firstByBurst.ContainsKey(report.Since))
            {
                firstByBurst[report.Since] = report.Start;
            }
        }

        var busy = nodes.SelectMany(n => n.Transmissions).Select(t => (Start: t.Start, End: t.Start + t.Length)).OrderBy(x => x.Start).ToList();
        var airtimeByEnd = a.Transmitted
            .GroupBy(t => (long)Math.Round(t.Event.TimeOutSeconds * Rate))
            .ToDictionary(g => g.Key, g => g.First().Event.AirtimeSeconds);
        var list = new List<Reply>();
        foreach (long from in asked)
        {
            if (!firstByBurst.TryGetValue(from, out long replyStart))
            {
                continue;
            }

            double gap = (replyStart - from) / Rate;
            double held = 0;
            foreach ((long Start, long End) span in busy)
            {
                long overlap = Math.Min(replyStart, span.End) - Math.Max(from, span.Start);
                if (overlap > 0)
                {
                    held += overlap / Rate;
                }
            }

            double airtime = airtimeByEnd.TryGetValue(from, out double sent) ? sent : 0;
            list.Add(new Reply(gap, held, ReplyWait.Upper(airtime)));
        }

        return list;
    }
}

/// <summary>A good path both ways.</summary>
public sealed class ReplyWaitGridGoodTests : ReplyWaitGridBase
{
    protected override ReplyWaitCase Case { get; } = new("good", 1.0, 1.0, false);
}

/// <summary>A weak path both ways.</summary>
public sealed class ReplyWaitGridWeakTests : ReplyWaitGridBase
{
    protected override ReplyWaitCase Case { get; } = new("weak", 0.02, 0.02, false);
}

/// <summary>A weak way out and a good way back.</summary>
public sealed class ReplyWaitGridAsymmetricTests : ReplyWaitGridBase
{
    protected override ReplyWaitCase Case { get; } = new("asymmetric", 0.02, 1.0, false);
}

/// <summary>A rate step of 12 dB down and up in the middle of the run.</summary>
public sealed class ReplyWaitGridStepTests : ReplyWaitGridBase
{
    protected override ReplyWaitCase Case { get; } = new("step", 0.1, 0.1, false, StepAt: 90, StepSeconds: 45, StepDb: 12);
}

/// <summary>A third station holding the channel for part of each round.</summary>
public sealed class ReplyWaitGridThirdTests : ReplyWaitGridBase
{
    protected override ReplyWaitCase Case { get; } = new("third", 0.1, 0.1, true);
}
