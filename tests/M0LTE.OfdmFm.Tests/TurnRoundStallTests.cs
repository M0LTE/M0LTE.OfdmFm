using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// M0LTE.OfdmFm#114: a gap that holds a lost cycle or idle time is not a turn-round and must not move the figure the host's retry timer is built from; a real turn still does. Fake clock only: the rig advances simulated time.
/// </summary>
public class TurnRoundStallTests
{
    private const double Rate = 48000;

    private static (SimRig Rig, SimNode A, SimNode B) Pair()
    {
        var rig = new SimRig(2, seed: 21, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        a.Station.Adaptation.HeardReport(2, 192, failed: false, now: 6);
        rig.RunTo(6);
        return (rig, a, b);
    }

    private static int Turns(SimNode a) => a.Station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? n) ? n!.TurnCount : 0;

    /// <summary>Sends one burst from station 1 and has the peer answer <paramref name="delay"/> seconds after the burst ends (plus its decode); returns once the reply has been heard.</summary>
    private static void Exchange(SimRig rig, SimNode a, SimNode b, int tag, double delay)
    {
        bool scheduled = false;
        a.Station.Transmitted += e =>
        {
            if (e.Tag.Value != tag || scheduled)
            {
                return;
            }

            scheduled = true;
            long at = (long)((e.TimeOutSeconds + delay + (1.339 * e.AirtimeSeconds)) * Rate);
            rig.Channel.ScheduleAt(at, () => b.Station.Send(SimRig.Datagram(9000 + tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(9000 + tag), reportWanted: false, SendPriority.Expedited));
        };

        a.Station.Send(SimRig.Datagram(tag, 15), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false).Should().Be(SendResult.Accepted);
        double deadline = a.Station.Seconds + 90;
        int heard = a.Received.Count;
        while (a.Received.Count == heard && a.Station.Seconds < deadline)
        {
            rig.Run(0.25);
        }

        a.Received.Count.Should().BeGreaterThan(heard, "the reply was heard");
        rig.Run(1);
    }

    [Fact]
    public void A_normal_turn_is_measured()
    {
        (SimRig rig, SimNode a, SimNode b) = Pair();
        Exchange(rig, a, b, tag: 1, delay: 0.5);
        Turns(a).Should().Be(1);
    }

    [Fact]
    public void An_idle_gap_is_not_a_turn_round()
    {
        (SimRig rig, SimNode a, SimNode b) = Pair();
        Exchange(rig, a, b, tag: 1, delay: 0.5);
        double high = a.Station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? n) ? n!.TurnHighSeconds!.Value : -1;
        Turns(a).Should().Be(1);

        Exchange(rig, a, b, tag: 2, delay: 30);
        Turns(a).Should().Be(1, "thirty seconds of nothing is not the peer's turn-round");
        n!.TurnHighSeconds.Should().Be(high);

        Exchange(rig, a, b, tag: 3, delay: 0.5);
        Turns(a).Should().Be(2, "the next real turn is measured again");
    }

    [Fact]
    public void A_burst_the_peer_could_not_decode_leaves_no_turn_round()
    {
        var rig = new SimRig(2, gain: 0.1);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        Turns(a).Should().Be(0, "reports alone are not turn-rounds");
        double gain = rig.Channel.Link(a, b).Gain;
        rig.Channel.Link(a, b).Gain = gain * SimChannel.Db(-10);
        int reports = a.PathReports.Count(p => p.Failed);
        rig.Send(1, 2, 500).Should().Be(SendResult.Accepted);
        rig.Run(15);
        a.PathReports.Count(p => p.Failed).Should().BeGreaterThan(reports, "the peer read the header, failed the payload and said so");

        // The burst goes again at full strength and is answered promptly: the turn is timed from the retry, so the lost cycle is not in it.
        rig.Channel.Link(a, b).Gain = gain;
        Exchange(rig, a, b, tag: 2, delay: 0.5);
        Turns(a).Should().Be(1);
        a.Station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? n).Should().BeTrue();
        n!.TurnHighSeconds.Should().BeLessThan(3, "the lost cycle is not in the turn-round");
    }
}
