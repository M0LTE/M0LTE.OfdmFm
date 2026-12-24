using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The query burst's faults found in review (packet-net/pdn-soundmodem#998): it must stop, a report it waits behind must not be lost, it must not carry a guess as a measurement, and only a report answers it.
/// Every test steps the simulated channel on the sample clock; none waits, and none depends on a seed's luck: each builds its case by cutting links and holding the channel.
/// </summary>
public class StationQueryTests
{
    private static long Reports(SimNode n) => n.ModemSent.Count(m => m.Kind == ModemSentKind.Report);

    private static void RunUntil(SimRig rig, Func<bool> done, double limit = 30)
    {
        for (double t = 0; t < limit && !done(); t += 0.25)
        {
            rig.Run(0.25);
        }

        done().Should().BeTrue("the condition was met within the time allowed");
    }

    [Fact]
    public void The_query_waits_double_up_to_the_ceiling_and_the_query_that_reaches_it_is_the_last()
    {
        Station.QueryWaitSamples(Station.QueryAttemptsMax).Should().Be(Station.QueryWaitCeilingSamples);
        Station.QueryWaitSamples(Station.QueryAttemptsMax - 1).Should().BeLessThan(Station.QueryWaitCeilingSamples);
    }

    [Fact]
    public void A_neighbour_gone_silent_is_queried_six_times_and_then_left_alone()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        rig.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
            rig.Send(1, 2, 10 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).Gain = 0;
        rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).Gain = 0;
        long before = rig.Stations[0].QueriesSent;
        rig.Send(1, 2, 20, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(400);

        long queries = rig.Stations[0].QueriesSent - before;
        long last = a.Transmissions[^1].Start;
        Hostile.Say($"silent neighbour: {queries} queries in 400 s, the last on air at {last / 48000.0:F1} s");
        queries.Should().Be(Station.QueryAttemptsMax, "the station stops asking after the query whose wait reached the minute");
        rig.Stations[0].QueryOutstanding(2).Should().BeFalse("nothing is held for the station any more");
        rig.Channel.Clock.Should().BeGreaterThan(last + (200 * 48000L), "nothing has gone on air from A for over three minutes");
    }

    [Fact]
    public void Traffic_for_an_older_station_that_ignores_the_query_bit_goes_again_once_the_queries_stop()
    {
        // An older receiver reads a query as an ordinary report and never answers it. One report of its is lost; A queries it and holds every datagram for it. They go again once A stops asking, not when the address is forgotten ten minutes later.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        b.Station.IgnoresQueries = true;
        rig.RunTo(6);
        rig.Send(2, 1, 10, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);
        rig.Send(1, 2, 11, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);

        double gain = rig.Channel.Link(b, a).Gain;
        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 12, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueriesSent > 0, 20);
        rig.Channel.Link(b, a).Gain = gain;

        int got = b.Received.Count;
        for (int i = 0; i < 12; i++)
        {
            rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
            rig.Run(20);
        }

        int delivered = b.Received.Count - got;
        Hostile.Say($"older peer: A asked {rig.Stations[0].QueriesSent} times; {delivered} of 12 datagrams sent over the next 240 s were delivered");
        rig.Stations[0].QueriesSent.Should().Be(Station.QueryAttemptsMax);
        b.Received.Select(r => r.Data).Should().ContainEquivalentOf(SimRig.Datagram(111, 30), "the last datagram went, to the station, once the queries stopped");
        delivered.Should().BeGreaterThanOrEqualTo(4, "everything sent after the queries stopped was delivered; what was held while they ran expired in the queue");
    }

    [Fact]
    public void A_drop_report_owed_while_a_query_holds_the_traffic_goes_alone_and_the_query_follows_it()
    {
        // Both ways settled, then B's reports from A have aged. A's receive is parked while a weaker burst from B arrives, and A sends B a burst that asks for a report, which B's answer, cut, never reaches.
        // A's verdict then owes B a drop report while A's channel is held, the answer wait runs out behind it (the query waits for the report), and the host queues an expedited datagram for B, which the query holds.
        var rig = new SimRig(2, gain: 0.1);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 6; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
            rig.Send(2, 1, 150 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        rig.Run(100);
        rig.Channel.Link(b, a).Gain *= SimChannel.Db(-6);
        rig.Stations[0].ReceivesHeld = true;
        int fromB = b.Transmitted.Count;
        rig.Send(2, 1, 700).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Transmitted.Count > fromB);
        rig.Run(0.5);
        rig.Channel.Link(b, a).Gain = 0;

        int fromA = a.Transmitted.Count;
        rig.Send(1, 2, 701, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Transmitted.Count > fromA);
        rig.Stations[0].SetExternalBusy(true);
        long dropsBefore = rig.Stations[0].ReportsOwedCount.Drop;
        rig.Stations[0].ReceivesHeld = false;
        rig.Run(1);
        rig.Stations[0].ReportsOwedCount.Drop.Should().Be(dropsBefore + 1, "A's recommendation for B fell on B's weaker burst, below what A last told B");
        rig.Send(1, 2, 702, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(10);
        rig.Stations[0].QueryOutstanding(2).Should().BeTrue("the answer wait ran out");
        rig.Stations[0].Snapshot().Single(l => l.Address == SimRig.Address(2)).PathState.Should().Be(LinkPathState.BeingQueried, "a query owed behind the drop report still says the path is being queried");

        long covered = rig.Stations[0].ReportsCovered;
        long queries = rig.Stations[0].QueriesSent;
        long reports = Reports(a);
        rig.Stations[0].SetExternalBusy(false);
        rig.Run(6);
        Hostile.Say($"drop behind a query: lone reports {Reports(a) - reports} (queries among them {rig.Stations[0].QueriesSent - queries}), covered {rig.Stations[0].ReportsCovered - covered}");
        rig.Stations[0].ReportsCovered.Should().Be(covered, "the expedited datagram is held by the query, so it cannot carry the recommendation");
        rig.Stations[0].QueriesSent.Should().BeGreaterThan(queries, "the query followed the report");
        (Reports(a) - reports).Should().BeGreaterThanOrEqualTo(2, "the drop report and the query both went");
    }

    [Fact]
    public void A_query_from_a_station_with_nothing_to_recommend_carries_the_first_contact_format()
    {
        // Only A sends data; B answers with lone reports, which are not measured when no probe follows them (B's cap may permit none), so A has nothing to recommend for B. A's query must not pass off the format it sends at as a
        // measurement of B's direction.
        var rig = new SimRig(2);
        rig.Stations[1].ProbesSuspended = true;
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
            rig.Send(1, 2, 10 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        rig.Stations[0].Adaptation.TryGetNeighbour(2, out LinkNeighbour? atA).Should().BeTrue();
        atA!.Recommended.Should().BeNull("A has never decoded a data burst from B");
        a.Transmitted[^1].Event.Format.Should().NotBe(StandardFormats.FirstContact, "A sends at a measured format, which would be the guess");
        rig.Stations[1].Adaptation.TryGetNeighbour(1, out LinkNeighbour? atB).Should().BeTrue();
        atB!.ReportFormat.Should().BeNull("nothing has told B a format for its direction yet");

        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 20, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueriesSent > 0, 20);
        rig.Run(1);
        atB.ReportFormat.Should().Be(StandardFormats.FirstContact, "B took the query's format as a measurement, so it must be the most robust");
    }

    [Fact]
    public void A_data_burst_whose_prelude_gives_no_recommendation_does_not_answer_a_query()
    {
        // B never hears A, so B has nothing to recommend for A, and B's own unanswered bursts owe no query (they would be reports to A, which do answer).
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Stations[1].QueriesSuspended = true;
        rig.Channel.Link(a, b).Gain = 0;
        rig.RunTo(6);
        rig.Send(2, 1, 10, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Received.Count == 1);
        rig.Run(3);
        rig.Send(1, 2, 20, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueriesSent > 0, 20);
        rig.Stations[0].QueryOutstanding(2).Should().BeTrue();
        rig.Send(1, 2, 21).Should().Be(SendResult.Accepted);
        int sent = a.Transmitted.Count;

        rig.Send(2, 1, 11).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Received.Count == 2);
        rig.Stations[1].Adaptation.TryGetNeighbour(1, out LinkNeighbour? atB);
        (atB?.Recommended).Should().BeNull("B's prelude gave no recommendation");
        rig.Stations[0].QueryOutstanding(2).Should().BeTrue("word from B that is not a report does not answer the query");
        rig.Stations[0].QueriesAnswered.Should().Be(0);
        a.Transmitted.Count.Should().Be(sent, "the datagram held for B still waits for the answer");
    }
}
