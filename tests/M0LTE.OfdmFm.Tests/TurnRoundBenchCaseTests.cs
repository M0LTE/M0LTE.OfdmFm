using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The bench shapes of #114: a failed report followed by the peer's own poll after its retry timer, and a prompt answer followed by idle time. Neither gap is a turn-round.</summary>
public class TurnRoundBenchCaseTests
{
    private const double Rate = 48000;

    private static (SimRig Rig, SimNode A, SimNode B) Pair()
    {
        var rig = new SimRig(2, seed: 21, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        a.Station.Adaptation.HeardReport(2, FirstList.Old(192), failed: false, now: 6);
        rig.RunTo(6);
        return (rig, a, b);
    }

    private static string Turns(SimNode a) => a.Station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? n) ? $"count {n!.TurnCount} high {n.TurnHighSeconds}" : "none";

    private static void WaitHeard(SimRig rig, SimNode a, int before)
    {
        double deadline = a.Station.Seconds + 90;
        while (a.Received.Count == before && a.Station.Seconds < deadline)
        {
            rig.Run(0.25);
        }

        a.Received.Count.Should().BeGreaterThan(before);
        rig.Run(1);
    }

    /// <summary>Ack side: A's burst fails at B, B says so, and B (not A) sends next, after its own timer. Like DISC/RR at the end of a bench stall.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ack_side_failed_report_then_peer_poll_is_not_a_turn(bool queries)
    {
        var rig = new SimRig(2, gain: 0.1, queries: queries);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        double gain = rig.Channel.Link(a, b).Gain;
        rig.Channel.Link(a, b).Gain = gain * SimChannel.Db(-10);
        int reports = a.PathReports.Count(p => p.Failed);
        rig.Send(1, 2, 500).Should().Be(SendResult.Accepted);
        rig.Run(3);
        a.PathReports.Count(p => p.Failed).Should().BeGreaterThan(reports);
        rig.Channel.Link(a, b).Gain = gain;
        rig.Run(9);
        string before = Turns(a);
        int heard = a.Received.Count;
        b.Station.Send(SimRig.Datagram(9001, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(9001), reportWanted: false, SendPriority.Expedited);
        WaitHeard(rig, a, heard);
        Turns(a).Should().Be(before, "the gap held B's retry timer, not a turn-round: before {0}, now {1}", before, Turns(a));
    }

    /// <summary>Bench idle shape: B answers A's short burst promptly (as AX.25 UA answers DISC), then the channel idles 15 s and B starts a new exchange.</summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.3)]
    public void Prompt_answer_then_idle_is_not_a_turn(double after)
    {
        (SimRig rig, SimNode a, SimNode b) = Pair();
        bool done = false;
        a.Station.Transmitted += e =>
        {
            if (e.Tag.Value != 1 || done)
            {
                return;
            }

            done = true;
            rig.Channel.ScheduleAt((long)((e.TimeOutSeconds + after) * Rate), () => b.Station.Send(SimRig.Datagram(9000, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(9000), reportWanted: false, SendPriority.Expedited));
        };
        a.Station.Send(SimRig.Datagram(1, 15), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(1), reportWanted: false).Should().Be(SendResult.Accepted);
        WaitHeard(rig, a, a.Received.Count);
        string afterAnswer = Turns(a);
        rig.Run(15);
        int heard = a.Received.Count;
        b.Station.Send(SimRig.Datagram(9002, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(9002), reportWanted: false, SendPriority.Expedited);
        WaitHeard(rig, a, heard);
        Turns(a).Should().Be(afterAnswer, "fifteen idle seconds after a prompt answer are not a turn-round: after the answer {0}, now {1}", afterAnswer, Turns(a));
    }
}
