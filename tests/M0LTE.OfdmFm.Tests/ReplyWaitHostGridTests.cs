using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The reply-wait grid with host-made replies: an I frame to the neighbour, whose host waits its T2 and its decode, measured per format from the Pi 4 benchmark (M0LTE.OfdmFm#71), and sends an RR back.
/// Every reply that came starts inside the upper figure for the T2 the figure covers (1 s, the packet.net host's); the 3 s T2 is reported and is beyond the constant figure, which is story 2.2's measured turn-round.
/// Gated (<c>SM_MASK_GATE=1</c>); every seed is printed.
/// </summary>
public abstract class ReplyWaitHostGridBase
{
    private const double Rate = 48000;
    private const double IntervalSeconds = 5;
    private const double RunSeconds = 240;
    private const int SeedCount = 30;

    protected abstract ReplyWaitCase Case { get; }

    private sealed record Reply(double SinceSeconds, double StartSeconds, double BusySeconds, double UpperSeconds)
    {
        public double WaitSeconds => StartSeconds - SinceSeconds - BusySeconds;
    }

    [Fact]
    public void Expedited_host_replies_with_T2_one_second_start_inside_the_upper_reply_wait() =>
        Grid(1.0, SendPriority.Expedited, SeedCount, assert: true);

    [Fact]
    public void Ordinary_host_replies_with_T2_one_second_start_inside_the_upper_reply_wait() =>
        Grid(1.0, SendPriority.Ordinary, SeedCount, assert: true);

    [Fact]
    public void Host_replies_with_T2_three_seconds_report_their_share()
    {
        // Beyond the 1 s peer T2 the figure covers; story 2.2 measures the turn-round. Reported, not asserted.
        Grid(3.0, SendPriority.Ordinary, 10, assert: false);
    }

    private void Grid(double t2, SendPriority priority, int seeds, bool assert)
    {
        Hostile.Gate();
        int all = 0;
        int inside = 0;
        for (int seed = 1; seed <= seeds; seed++)
        {
            List<Reply> replies = Run(Case, seed, t2, priority);
            int good = replies.Count(r => r.WaitSeconds <= r.UpperSeconds);
            all += replies.Count;
            inside += good;
            double percent = replies.Count == 0 ? 100 : 100.0 * good / replies.Count;
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"REPLYWAITHOST case={Case.Name} t2={t2:F0} priority={priority} seed={seed} inside={good} replies={replies.Count} percent={percent:F2}"));
        }

        double total = all == 0 ? 0 : 100.0 * inside / all;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"REPLYWAITHOST case={Case.Name} t2={t2:F0} priority={priority} total inside={inside} replies={all} percent={total:F2}"));
        all.Should().BeGreaterThan(0);
        if (assert && !(priority == SendPriority.Ordinary && Case.Third))
        {
            total.Should().BeGreaterThanOrEqualTo(99.0, "at least 99 percent of host-made replies that came start inside the upper figure, the agreed target");
        }
        else if (assert)
        {
            Hostile.Say("REPLYWAITHOST third-station ordinary replies are reported, not asserted: a station that holds the channel again is beyond the constant figure, and the timer suspension is story 2.4");
        }
    }

    /// <summary>The measured Pi 4 receive time from the burst's end, per second of airtime, for <paramref name="format"/>. The cases measured on a Pi 4 at 0.8.0 with four bursts being received at once on a warm board and streaming receive on (the slowest receive over airtime, rounded up); the dense format is the default.</summary>
    private static double MeasuredDecode(int format) => format switch
    {
        StandardFormats.FirstContact => 0.15,
        20 => 0.56,
        27 => 0.95,
        31 => 0.90,
        _ => 0.95,
    };

    private static List<Reply> Run(ReplyWaitCase scenario, int seed, double t2, SendPriority priority)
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

        var rrSince = new Dictionary<long, (double Since, double Upper)>();
        var replies = new List<Reply>();
        long nextTag = 10000;

        b.Station.Received += e =>
        {
            if (e.Protocol != LinkProtocol.Ax25Frame)
            {
                return;
            }

            long heard = b.Station.SampleCount;
            TransmittedEvent last = a.Transmitted.Last(t => t.Event.TimeOutSeconds * Rate <= heard).Event;
            double since = last.TimeOutSeconds;
            double decode = MeasuredDecode(last.Format!.Value) * last.AirtimeSeconds;
            long due = heard + (long)((t2 + decode) * Rate);
            long tag = nextTag++;
            rrSince[tag] = (since, ReplyWait.Upper(last.AirtimeSeconds));
            rig.Channel.ScheduleAt(due, () =>
                b.Station.Send(SimRig.Datagram((int)tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false, priority));
        };

        b.Station.Transmitted += e =>
        {
            if (rrSince.Remove(e.Tag.Value, out (double Since, double Upper) origin))
            {
                replies.Add(new Reply(origin.Since, e.TimeOutSeconds - e.AirtimeSeconds, 0, origin.Upper));
            }
        };

        rig.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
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
            int tag = sent + 1;
            if (a.Station.Send(SimRig.Datagram(tag, 275), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false) == SendResult.Accepted)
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

        var busy = rig.Nodes.SelectMany(n => n.Transmissions).Select(t => (Start: t.Start / Rate, End: (t.Start + t.Length) / Rate)).OrderBy(x => x.Start).ToList();
        return replies.Select(r => r with
        {
            BusySeconds = busy.Sum(span => Math.Max(0, Math.Min(r.StartSeconds, span.End) - Math.Max(r.SinceSeconds, span.Start))),
        }).ToList();
    }
}

/// <summary>A good path both ways.</summary>
public sealed class ReplyWaitHostGridGoodTests : ReplyWaitHostGridBase
{
    protected override ReplyWaitCase Case { get; } = new("good", 1.0, 1.0, false);
}

/// <summary>A weak path both ways.</summary>
public sealed class ReplyWaitHostGridWeakTests : ReplyWaitHostGridBase
{
    protected override ReplyWaitCase Case { get; } = new("weak", 0.02, 0.02, false);
}

/// <summary>A weak way out and a good way back.</summary>
public sealed class ReplyWaitHostGridAsymmetricTests : ReplyWaitHostGridBase
{
    protected override ReplyWaitCase Case { get; } = new("asymmetric", 0.02, 1.0, false);
}

/// <summary>A rate step of 12 dB down and up in the middle of the run.</summary>
public sealed class ReplyWaitHostGridStepTests : ReplyWaitHostGridBase
{
    protected override ReplyWaitCase Case { get; } = new("step", 0.1, 0.1, false, StepAt: 90, StepSeconds: 45, StepDb: 12);
}

/// <summary>A third station holding the channel for part of each round.</summary>
public sealed class ReplyWaitHostGridThirdTests : ReplyWaitHostGridBase
{
    protected override ReplyWaitCase Case { get; } = new("third", 0.1, 0.1, true);
}
