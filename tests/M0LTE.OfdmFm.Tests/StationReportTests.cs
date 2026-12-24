using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Step 6 of docs/station-design.md, "Reports": the stations tell each other what the path supports, by the protocol's rules, and the host is told when a burst it sent was heard and not decoded.
/// Every test steps the simulated channel (SimChannel, from step 5); none waits. Datagrams are 30 bytes so that a burst is a few symbols at any format. The numbers each test prints are the ones quoted in the pull request.
/// </summary>
public class StationReportTests
{
    private static long Count(SimNode n, ModemSentKind kind = ModemSentKind.Report) => n.ModemSent.Count(m => m.Kind == kind);

    private static double Kbit(double bitsPerSecond) => bitsPerSecond / 1000.0;

    private static string Seconds(long samples) => (samples / 48000.0).ToString("F2", CultureInfo.InvariantCulture);

    /// <summary>Runs until <paramref name="done"/> holds, in steps of a quarter second, at most <paramref name="limit"/> seconds.</summary>
    private static void RunUntil(SimRig rig, Func<bool> done, double limit = 30)
    {
        for (double t = 0; t < limit && !done(); t += 0.25)
        {
            rig.Run(0.25);
        }

        done().Should().BeTrue("the condition was met within the time allowed");
    }

    /// <summary>The first sample after the last burst station <paramref name="n"/> put on air, from the audio layer's own reports.</summary>
    private static long EndOfLast(SimNode n) => n.Transmissions[^1].Start + n.Transmissions[^1].Length;

    [Fact]
    public void The_Mute_After_Own_Transmission_Is_Shorter_Than_The_First_Slot_Plus_The_Lead_In_And_Is_The_Own_Tail()
    {
        // The first slot: a reply starts 50 ms after the channel clears and its first training sample is a lead-in later. The mute must end before that, with a margin, or a station is deaf to the replies the slot exists for.
        int firstTrainingSample = ChannelAccess.FirstSlotClear + BurstRenderer.DefaultLeadSamples;
        firstTrainingSample.Should().Be(6624, "50 ms and 88 ms");
        Station.MuteAfterOwnTransmission.Should().Be(ChannelAccess.OwnTail, "one figure for the tail the channel stays busy and the audio is ignored");
        Station.MuteAfterOwnTransmission.Should().Be(4800);
        (firstTrainingSample - Station.MuteAfterOwnTransmission).Should().BeGreaterThan(1500, "a margin of 38 ms");
    }

    [Fact]
    public void One_Way_Traffic_Climbs_Because_The_Receiver_Reports_When_Asked()
    {
        // A sends one datagram every 10 s to B and B sends nothing: the climb is all lone reports. A asks on every burst that has no fresh report (the protocol's own rule), so B reports about every 30 s.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 12; i++)
        {
            rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
            rig.Run(10);
        }

        // Every datagram, once, in order.
        b.Received.Select(r => r.Data).Should().BeEquivalentTo(Enumerable.Range(100, 12).Select(i => SimRig.Datagram(i, 30)), o => o.WithStrictOrdering());

        // The first burst is at first contact; the sender is at a format within a rung or so of the receiver's own recommendation, at over 200 times the rate, by the 11th burst.
        a.Transmitted[0].Event.RateBitsPerSecond.Should().Be(SimRig.FirstContactRate);
        rig.Stations[1].Adaptation.TryGetNeighbour(1, out LinkNeighbour? atB).Should().BeTrue();
        double supported = StandardFormats.Rate(atB!.Recommended!.Value) * 1000.0;
        double reached = a.Transmitted[^1].Event.RateBitsPerSecond;
        int firstNear = a.Transmitted.Select(t => t.Event.RateBitsPerSecond).ToList().FindIndex(r => r >= 0.9 * supported) + 1;
        Console.WriteLine($"one way: first contact {Kbit(SimRig.FirstContactRate):F2} kbit/s, receiver supports {Kbit(supported):F1} kbit/s (format {atB.Recommended}), sender at {Kbit(reached):F1} kbit/s after 12 bursts, within 90 percent from burst {firstNear}, with {Count(b)} lone reports");
        reached.Should().BeGreaterThan(0.9 * supported);
        firstNear.Should().BeLessThanOrEqualTo(11);
        reached.Should().BeGreaterThan(200 * SimRig.FirstContactRate);

        // Four lone reports did it, all from B, none failed, none from A; each was heard and made a path report and a link state at A.
        Count(b).Should().Be(4);
        Count(a).Should().Be(0);
        a.PathReports.Should().HaveCount(4).And.OnlyContain(p => !p.Failed && p.Address == SimRig.Address(2));
        a.PathReports.Select(p => p.RecommendedFormat!.Value).Should().BeInAscendingOrder(Comparer<int>.Create((x, y) => StandardFormats.Rate(x).CompareTo(StandardFormats.Rate(y))));
        int? lastReported = a.PathReports[^1].RecommendedFormat;
        a.LinkStates.Should().Contain(l => l.Knowledge == LinkKnowledge.Report && l.Format == lastReported, "the link state shows where the format came from, and follows the reports");
        a.LinkStates[^1].Knowledge.Should().Be(LinkKnowledge.Report);
        a.LinkStates[^1].Format.Should().Be(a.Transmitted[^1].Event.Format);

        // The first one goes alone 1.5 s after the end of the burst it answers, to the sample: nothing went back to ride on.
        SimTransmission first = b.Transmissions[0];
        // 24 December 2026, M0LTE.OfdmFm#153: the station sees a burst end 2 samples after it left the air, through the receive audio filter.
        first.Start.Should().Be(a.Transmissions[0].Start + a.Transmissions[0].Length + SimNode.DefaultAudioDelaySamples + Station.AskedReportWaitSamples);
        b.ModemSentTo[0].Should().Be(1);
    }

    [Fact]
    public void Two_Way_Traffic_Settles_Each_Direction_With_The_Recommendations_Riding_In_Preludes()
    {
        // Each datagram is answered at once by an expedited one, as an acknowledgement would be. The recommendation rides in the preludes: the first burst each way is at first contact and from the fourth the rate is at the top.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => b.Received.Count == i + 1);
            rig.Send(2, 1, 200 + i, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => a.Received.Count == i + 1);
            rig.Run(0.5);
        }

        b.Received.Should().HaveCount(8);
        a.Received.Should().HaveCount(8);
        string Rates(SimNode n) => string.Join(" ", n.Transmitted.Select(t => Kbit(t.Event.RateBitsPerSecond).ToString("F1", CultureInfo.InvariantCulture)));
        Console.WriteLine($"two way: A kbit/s {Rates(a)}; B kbit/s {Rates(b)}; lone reports A {Count(a)} B {Count(b)}; covered by data A {rig.Stations[0].ReportsCovered} B {rig.Stations[1].ReportsCovered}");
        a.Transmitted[0].Event.RateBitsPerSecond.Should().Be(SimRig.FirstContactRate);
        b.Transmitted[0].Event.RateBitsPerSecond.Should().BeGreaterThan(1000, "B's first reply already carries and is sent at B's own estimate");
        a.Transmitted.Skip(3).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r > 60000);
        b.Transmitted.Skip(3).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r > 60000);
        (Count(a) + Count(b)).Should().BeLessThanOrEqualTo(1, "the reports rode on data going back; A's host answered with ordinary data, which waits longer than the 1.5 s that a requested report does, so one went alone");
        a.PathReports.Should().NotBeEmpty();
        b.PathReports.Should().NotBeEmpty();
        rig.Stations[1].ReportsCovered.Should().BeGreaterThan(0, "B's expedited reply took the slot with the recommendation in its prelude");
    }

    /// <summary>A path that carries about 30 kbit/s: settled quickly by asking on every burst, ready for a change.</summary>
    private static SimRig Settled(double gain = 0.1, int bursts = 8)
    {
        var rig = new SimRig(2, gain: gain);
        rig.RunTo(6);
        for (int i = 0; i < bursts; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        return rig;
    }

    [Fact]
    public void A_10_dB_Drop_Costs_One_Burst_The_Failure_Is_Reported_Alone_And_The_Hint_Names_Exactly_That_Burst()
    {
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        int before = a.Transmitted.Count;
        int received = b.Received.Count;
        int atSettled = a.Transmitted[^1].Event.Format!.Value;
        long reportsBefore = Count(b);
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-10);
        var lost = new List<long>();
        for (int i = 0; i < 4; i++)
        {
            long tag = 300 + i;
            int got = b.Received.Count;
            rig.Send(1, 2, (int)tag).Should().Be(SendResult.Accepted);
            rig.Run(8);
            if (b.Received.Count == got)
            {
                lost.Add(tag);
            }
        }

        string formats = string.Join(" ", a.Transmitted.Skip(before).Select(t => $"{t.Event.Tag.Value}:f{t.Event.Format}"));
        Console.WriteLine($"10 dB drop: was at format {atSettled} ({Kbit(StandardFormats.Rate(atSettled) * 1000):F1} kbit/s), then {formats}; lost {string.Join(",", lost)}; hints {string.Join(";", a.NotDecoded.Select(h => $"{Seconds(h.Clock)} s tags {string.Join(",", h.Tags)}"))}");
        lost.Should().Equal(300L);
        b.Received.Count.Should().Be(received + 3);

        // B reported "failed" alone, once, and A heard it: a path report marked failed, and the hint names exactly the lost burst's datagram. (A second lone report followed, a requested one: two bursts had gone since A had
        // heard anything, so the sender's rules set "report wanted" again. The kinds are counted apart.)
        Console.WriteLine($"10 dB drop: lone reports after the drop {Count(b) - reportsBefore}, owed {rig.Stations[1].ReportsOwedCount}");
        rig.Stations[1].ReportsOwedCount.Failed.Should().Be(1);
        a.PathReports.Count(p => p.Failed).Should().Be(1);
        a.PathReports[^1].Failed.Should().BeFalse("the next report, if any, says nothing failed");
        (long Clock, LinkAddress Address, long[] Tags) hint = a.NotDecoded.Should().ContainSingle().Subject;
        hint.Tags.Should().Equal(300L);
        hint.Address.Should().Be(SimRig.Address(2));
        hint.Clock.Should().BeGreaterThan(EndOfLast(a) - 8 * 48000 * 3, "raised soon after the burst");

        // The report was a response to that burst and no other: the hint came after the report was heard.
        List<string> log = rig.Channel.Log;
        int pathAt = log.FindIndex(l => l.Contains(" S1 path ", StringComparison.Ordinal) && l.EndsWith("failed True", StringComparison.Ordinal));
        int hintAt = log.FindIndex(l => l.Contains(" S1 notdecoded ", StringComparison.Ordinal));
        pathAt.Should().BeGreaterThan(0);
        hintAt.Should().Be(pathAt + 1);
    }

    [Fact]
    public void A_Failure_Whose_Verdict_Lands_After_The_First_Slot_Is_Still_Reported_At_The_First_Clear_Moment_And_The_Hint_Names_The_Burst()
    {
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-10);

        // B's receive jobs are parked: its verdict on the burst arrives when the test says, no real time involved.
        rig.Stations[1].ReceivesHeld = true;
        int requestsBefore = b.Requests.Count;
        long reportsBefore = Count(b);
        rig.Send(1, 2, 500).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Transmitted.Count == 9);
        long burstEnd = EndOfLast(a);
        long firstSlot = burstEnd + ChannelAccess.FirstSlotClear;
        rig.Channel.Run(burstEnd + (6 * 48000));
        b.Requests.Count.Should().Be(requestsBefore, "no verdict yet, so nothing owed: the first slot has gone by with nothing sent");
        a.NotDecoded.Should().BeEmpty();
        rig.Stations[1].ReportsOwedCount.Failed.Should().Be(0);

        // The verdict lands 6 s after the burst: the failed report goes at the first clear moment, at the next frame's end, which is when results are applied.
        long release = rig.Channel.Clock;
        rig.Stations[1].ReceivesHeld = false;
        rig.Run(1.0);
        b.Requests.Count.Should().Be(requestsBefore + 1);
        SimRequest request = b.Requests[^1];
        Console.WriteLine($"late verdict: burst ended {Seconds(burstEnd)} s, first slot {Seconds(firstSlot)} s, verdict let go {Seconds(release)} s, report requested {Seconds(request.Clock)} s ({(request.Clock - release) / 48000.0:F2} s after), hint at {Seconds(a.NotDecoded[0].Clock)} s");
        request.Clock.Should().BeGreaterThanOrEqualTo(release);
        request.Clock.Should().BeLessThan(release + StreamingBurstDetector.Hop + 1, "within a frame of the verdict being let go");
        request.Clock.Should().BeGreaterThan(firstSlot + (5 * 48000), "long after the first slot");
        Count(b).Should().Be(reportsBefore + 1);
        rig.Stations[1].ReportsOwedCount.Failed.Should().Be(1);
        rig.Run(2.0);
        a.PathReports.Count(p => p.Failed).Should().Be(1);
        a.NotDecoded.Should().ContainSingle().Which.Tags.Should().Equal(500L);
    }

    [Fact]
    public void A_Newer_Verdict_For_The_Same_Station_Replaces_A_Failed_Report_That_Has_Not_Gone()
    {
        // Two bursts fail while the channel is not free for B (its carrier indication is held): B owes one failed report, the newer, and sends one.
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-10);
        rig.Stations[1].SetExternalBusy(true);
        long reportsBefore = Count(b);
        rig.Send(1, 2, 600).Should().Be(SendResult.Accepted);
        rig.Run(5);
        rig.Send(1, 2, 601).Should().Be(SendResult.Accepted);
        rig.Run(5);
        rig.Stations[1].ReportsOwedCount.Failed.Should().BeGreaterThanOrEqualTo(2);
        rig.Stations[1].OwedReports.Should().ContainSingle("one owed for A, the newest verdict's");
        Count(b).Should().Be(reportsBefore);
        rig.Stations[1].SetExternalBusy(false);
        rig.Run(3);
        Count(b).Should().Be(reportsBefore + 1, "one report, not two");
        rig.Stations[1].OwedReports.Should().BeEmpty();
    }

    [Fact]
    public void A_Drop_Report_Goes_Alone_In_The_First_Slot_When_Nothing_Is_Going_Back()
    {
        // A's report from B has aged (100 s, three rungs slower), so a burst at 6 dB less decodes, and B's recommendation falls below what B last told A: B reports at once, alone, with nothing marked failed.
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Run(100);
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-6);
        long reportsBefore = Count(b);
        var owedBefore = rig.Stations[1].ReportsOwedCount;
        int got = b.Received.Count;
        rig.Send(1, 2, 700).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Transmitted.Count == 9);
        long burstEnd = EndOfLast(a);
        rig.Run(4);
        b.Received.Count.Should().Be(got + 1, "it decoded");
        var owed = rig.Stations[1].ReportsOwedCount;
        (owed.Drop - owedBefore.Drop).Should().Be(1);
        (owed.Failed - owedBefore.Failed).Should().Be(0);
        Count(b).Should().Be(reportsBefore + 1);
        SimTransmission report = b.Transmissions[^1];
        Console.WriteLine($"drop alone: burst ended {Seconds(burstEnd)} s, report on air from {Seconds(report.Start)} s ({(report.Start - burstEnd) / 48000.0:F2} s after, the verdict taking its frame)");
        report.Start.Should().BeLessThan(burstEnd + (2 * 48000), "well inside the 1.5 s a requested report would wait for data");
        a.PathReports[^1].Failed.Should().BeFalse();
        a.NotDecoded.Should().BeEmpty();
    }

    [Fact]
    public void A_Drop_Report_Is_Not_Sent_When_Data_Going_Back_To_That_Station_Goes_First_And_Carries_The_Recommendation()
    {
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Run(100);
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-6);

        // B's carrier indication holds the channel while A's burst arrives, and B's host has an acknowledgement queued for A (expedited).
        rig.Stations[1].SetExternalBusy(true);
        rig.Send(2, 1, 800, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        long reportsBefore = Count(b);
        var owedBefore = rig.Stations[1].ReportsOwedCount;
        long coveredBefore = rig.Stations[1].ReportsCovered;
        int transmissionsBefore = b.Transmissions.Count;
        rig.Send(1, 2, 700).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Transmitted.Count == 9);
        rig.Run(4);
        (rig.Stations[1].ReportsOwedCount.Drop - owedBefore.Drop).Should().Be(1, "the verdict came in while the channel was not free");
        b.Transmissions.Count.Should().Be(transmissionsBefore, "nothing has gone yet");
        a.Received.Should().BeEmpty();
        int pathReports = a.PathReports.Count;

        rig.Stations[1].SetExternalBusy(false);
        rig.Run(4);
        rig.Stations[1].ReportsCovered.Should().Be(coveredBefore + 1);
        Count(b).Should().Be(reportsBefore, "no lone report: the data went first");
        a.Received.Should().ContainSingle().Which.Data.Should().Equal(SimRig.Datagram(800, 30));
        a.PathReports.Count.Should().Be(pathReports + 1, "the recommendation rode in the prelude");
        a.PathReports[^1].Failed.Should().BeFalse();
        rig.Stations[1].OwedReports.Should().BeEmpty();
    }

    [Fact]
    public void A_Requested_Report_Rides_On_Data_Going_Back_In_The_First_Slot_And_No_Lone_Report_Follows()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 101, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Received.Count == 1);
        rig.Stations[1].ReportsOwedCount.Should().Be((0L, 0L, 1L));
        rig.Send(2, 1, 102, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(6);
        a.Received.Should().ContainSingle();
        a.PathReports.Should().ContainSingle("the recommendation came in the reply's prelude");
        Count(b).Should().Be(0);
        rig.Stations[1].ReportsCovered.Should().Be(1);
        rig.Stations[1].AskedReportsOwed.Should().Be(0);

        // And the 1.5 s timer found nothing to send.
        rig.Run(4);
        Count(b).Should().Be(0);
    }

    [Fact]
    public void The_Sender_Does_Not_Start_A_New_Burst_That_The_Requested_Report_Would_Key_Over()
    {
        // packet-net/pdn-soundmodem#902: a one-way flood of 300-byte datagrams over a clean path, reports asked for. B's requested report is due 1.5 s after the burst it answers; A has its next datagram ready at once.
        // Before the reserved reply turn of #986 A could start that burst just before the report and the report keyed over it. The turn now holds A until B is heard or the turn ends.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 201, length: 300, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Received.Count == 1);
        long end = EndOfLast(a);
        long due = end + SimNode.DefaultAudioDelaySamples + Station.AskedReportWaitSamples; // M0LTE.OfdmFm#153: the receive audio filter
        rig.Send(1, 2, 202, length: 300, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(20);

        b.Transmissions.Should().NotBeEmpty("B sent the requested report");
        SimTransmission report = b.Transmissions[0];
        report.Start.Should().Be(due, "the requested report goes alone when its wait runs out");
        a.Transmissions.Should().HaveCountGreaterThanOrEqualTo(2, "A sent its next burst as well");
        SimTransmission next = a.Transmissions[1];
        next.Start.Should().BeGreaterThanOrEqualTo(report.Start + report.Length, "A did not key over the report it asked for");
        bool overlap = next.Start < report.Start + report.Length && report.Start < next.Start + next.Length;
        overlap.Should().BeFalse("the two bursts do not overlap");
        Hostile.Say($"requested report due {Seconds(due)} s, report {Seconds(report.Start)} to {Seconds(report.Start + report.Length)} s, next burst from A at {Seconds(next.Start)} s");
    }

    [Fact]
    public void A_Requested_Report_Goes_Alone_Once_The_Wait_Has_Passed_And_The_Station_It_Was_For_Goes_First_After_It()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 101, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Received.Count == 1);
        long end = EndOfLast(a);
        long due = end + SimNode.DefaultAudioDelaySamples + Station.AskedReportWaitSamples; // M0LTE.OfdmFm#153: the receive audio filter
        rig.Stations[1].AskedReportsOwed.Should().Be(1);
        rig.Channel.Run(due - 1);
        Count(b).Should().Be(0, "still waiting for data to ride on");
        b.Requests.Should().BeEmpty();
        rig.Channel.Run(due + 1000);
        Count(b).Should().Be(1);
        b.Transmissions[0].Start.Should().Be(due, "alone, the moment the wait ran out");
        SimTransmission report = b.Transmissions[0];
        long reportEnd = report.Start + report.Length;
        rig.Stations[1].AskedReportsOwed.Should().Be(0);

        // While it is on the air B queues an ordinary datagram, and half a second after it is over, A (which has applied it by then) does. The report gave A the turn, as a data burst to it would: A goes first,
        // and B's own data waits until A's burst has been heard.
        rig.Send(2, 1, 102).Should().Be(SendResult.Accepted);
        rig.Channel.Run(reportEnd + 24000);
        rig.Send(1, 2, 103).Should().Be(SendResult.Accepted);
        rig.Run(8);
        a.PathReports.Should().HaveCountGreaterThanOrEqualTo(1);
        SimTransmission backFromB = b.Transmissions[1];
        SimTransmission fromA = a.Transmissions[1];
        Console.WriteLine($"after a lone report: report ended {Seconds(reportEnd)} s, A's answer {(fromA.Start - reportEnd) / 48000.0:F3} s later, B's own data {(backFromB.Start - reportEnd) / 48000.0:F3} s later");
        fromA.Start.Should().BeLessThan(backFromB.Start, "the station the report was for has the turn");
        fromA.Start.Should().BeLessThan(reportEnd + 48000, "and answers in it");
        backFromB.Start.Should().BeGreaterThanOrEqualTo(fromA.Start + fromA.Length, "nothing of the reporter's follows until the answer has gone");
        a.Received.Should().ContainSingle();
        b.Received.Should().HaveCount(2);
    }

    [Fact]
    public void A_Reporter_Still_Waiting_For_An_Answer_To_A_Burst_Of_Its_Own_Does_Not_Go_Straight_On()
    {
        // A's burst fails at B, whose receive is parked. After A's burst has been read (its header) B sends A a burst that asks for a report, then the verdict lands and B sends its failed report while A has not answered: B is still
        // waiting for an answer, so the datagram it has queued behind the report waits the ordinary 0.8 s and a draw, and does not go straight on.
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-10);
        rig.Stations[1].ReceivesHeld = true;
        rig.Send(1, 2, 900).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.Transmitted.Count == 9);
        rig.Run(0.6);
        // The peer owns a reply turn. Hold its payload verdict too, so it cannot
        // answer B's request before B gets to send its delayed failure report.
        rig.Stations[0].ReceivesHeld = true;
        rig.Send(2, 1, 901, priority: SendPriority.Expedited, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Send(2, 1, 902).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Transmitted.Count == 1);
        rig.Stations[1].AwaitingAnswerFrom(1).Should().BeTrue("B asked and has heard nothing from A since");
        long reports = Count(b);
        SimTransmission? report = null;
        rig.Channel.TransmissionStarted += (node, tx) =>
        {
            if (node == b && Count(b) == reports + 1)
            {
                report ??= tx;
            }
        };
        rig.Stations[1].ReceivesHeld = false;
        RunUntil(rig, () => report != null);
        long reportEnd = report!.Start + report.Length;
        rig.Channel.Run(reportEnd);
        rig.Stations[1].AwaitingAnswerFrom(1).Should().BeTrue("B still has no answer when its report ends");
        RunUntil(rig, () => b.Transmissions.Any(t => t.Start >= reportEnd), 40);
        SimTransmission query = b.Transmissions.First(t => t.Start >= reportEnd);
        Console.WriteLine($"waiting for an answer: report ended {Seconds(reportEnd)} s, the query {(query.Start - reportEnd) / 48000.0:F2} s later; the queued datagram waits");
        query.Start.Should().BeGreaterThanOrEqualTo(reportEnd + ChannelAccess.OwnTail);
        b.Transmitted.Count.Should().Be(1, "the queued datagram went after the report");
    }

    [Fact]
    public void Nothing_Is_Reported_For_A_Burst_To_Everyone_Or_To_A_Third_Station()
    {
        // Three stations. A sends to C and to everyone; B hears all of it (A is weak at B, so B fails some of what A sends to C at the faster formats) and reports nothing: it is neither the destination nor, for a broadcast, owed anything.
        var rig = new SimRig(3, connect: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        SimNode c = rig.Nodes[2];
        rig.Channel.Connect(a, c, 1.0, 0.004);
        rig.Channel.Connect(b, c, 1.0, 0.004);
        rig.Channel.Connect(a, b, 0.02, 0.004);
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 3, 100 + i).Should().Be(SendResult.Accepted);
            rig.Run(8);
            rig.Send(1, LinkAddress.Everyone, 200 + i).Should().Be(SendResult.Accepted);
            rig.Run(8);
        }

        rig.Stations[1].Adaptation.TryGetNeighbour(1, out LinkNeighbour? atB).Should().BeTrue();
        atB!.Measures.Should().BeGreaterThan(0, "B heard A and measured it");
        Console.WriteLine($"third station: B measured A {atB.Measures} times, owed {rig.Stations[1].ReportsOwedCount}, sent {Count(b)} reports; C sent {Count(c)}; A sent {a.Transmitted.Count} bursts at formats {string.Join(",", a.Transmitted.Where(t => t.Event.Address != LinkAddress.Everyone).Select(t => t.Event.Format))}");
        rig.Stations[1].ReportsOwedCount.Should().Be((0L, 0L, 0L));
        Count(b).Should().Be(0);
        b.Transmissions.Should().BeEmpty();
        b.PathReports.Should().BeEmpty();
        b.Received.Should().OnlyContain(r => r.Everyone, "only the broadcasts were for B");

        // C, the destination, reported, and A climbed.
        Count(c).Should().BeGreaterThan(0);
        a.Transmitted.Where(t => t.Event.Address == SimRig.Address(3)).Last().Event.RateBitsPerSecond.Should().BeGreaterThan(20 * SimRig.FirstContactRate);
    }

    [Fact]
    public void A_Path_Cut_And_Restored_Keeps_The_Format_And_Queries_Until_The_Path_Comes_Back()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        int settled = a.Transmitted[^1].Event.Format!.Value;
        rig.Stations[0].Adaptation.TryGetNeighbour(2, out _).Should().BeTrue();
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        int cutStart = a.Transmitted.Count;
        long queriesBefore = rig.Stations[0].QueriesSent;
        for (int i = 0; i < 6; i++)
        {
            rig.Send(1, 2, 300 + i).Should().Be(SendResult.Accepted);
            rig.Run(10);
        }

        int[] duringCut = [.. a.Transmitted.Skip(cutStart).Select(t => t.Event.Format!.Value)];
        int locatedAtEndOfCut = rig.Stations[0].LocatedNow(SimRig.Address(2));
        long queriesDuringCut = rig.Stations[0].QueriesSent - queriesBefore;
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        int restoreAt = a.Transmitted.Count;
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 400 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(3);

            // The far host answers, as a link layer's does: its datagram carries its own From, so the station learns again where S2 lives and the bursts to it are addressed once more.
            rig.Send(2, 1, 500 + i).Should().Be(SendResult.Accepted);
            rig.Run(3);
        }

        int[] afterRestore = [.. a.Transmitted.Skip(restoreAt).Select(t => t.Event.Format!.Value)];
        Console.WriteLine($"cut and restored: settled at format {settled} ({Kbit(StandardFormats.Rate(settled) * 1000):F1} kbit/s); queries into the cut {queriesDuringCut}; formats during the cut {string.Join(",", duringCut)}; after restoring {string.Join(",", afterRestore)} ({string.Join(" ", a.Transmitted.Skip(restoreAt).Select(t => Kbit(t.Event.RateBitsPerSecond).ToString("F1", CultureInfo.InvariantCulture)))} kbit/s)");

        // A burst that goes unanswered sends a query and leaves the format alone: the format does not fall into the cut. The address stays located, so the datagrams wait for the path rather than going to everyone. The first bursts into the cut go before the station knows it is cut and are lost; the rest wait and are delivered.
        duringCut.Should().OnlyContain(f => f == settled, "the format does not fall into the cut");
        locatedAtEndOfCut.Should().Be(2, "the address stays located while queries are owed");
        queriesDuringCut.Should().BeGreaterThan(0, "the station asks with queries");

        // Restored: the queries are answered, the datagrams still queued go at the rate the station kept, and the format does not fall.
        afterRestore.Should().NotBeEmpty();
        afterRestore.Should().OnlyContain(f => f >= settled, "the format does not fall after the restore");
        StandardFormats.Rate(afterRestore[^1]).Should().BeGreaterThan(StandardFormats.Rate(settled) * 0.9);
        b.Received.Count.Should().Be(8 + 3 + 8, "the three datagrams still queued when the path came back were delivered; the three already sent into the cut were lost");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_single_burst_lost_to_an_impulse_is_queried_once_and_traffic_carries_on(bool loseHeader)
    {
        // Two stations settle at a fast rate. One burst from A is lost to a burst of noise on its opening: the receiver never hears its header, so A hears nothing.
        // A asks once with a query; B answers; the next datagram goes at the same rate and the address is still located. The brief's "a single burst lost to an impulse on a good path".
        // Pass 1: no impulse. Learn when the burst goes on air and at what format, so the impulse can be placed on its opening.
        long start;
        int format;
        {
            var rig = new SimRig(2);
            rig.RunTo(6);
            for (int i = 0; i < 4; i++)
            {
                rig.Send(2, 1, 10 + i, reportWanted: true).Should().Be(SendResult.Accepted);
                rig.Run(6);
            }

            int before = rig.Nodes[0].Transmissions.Count;
            rig.Send(1, 2, 20, reportWanted: true).Should().Be(SendResult.Accepted);
            for (int i = 0; i < 120 && rig.Nodes[0].Transmissions.Count == before; i++)
            {
                rig.Run(0.1);
            }

            rig.Nodes[0].Transmissions.Count.Should().BeGreaterThan(before, "the burst went on air");
            SimTransmission burst = rig.Nodes[0].Transmissions[before];
            start = burst.Start;
            for (int i = 0; i < 120 && !rig.Nodes[0].Transmitted.Any(t => t.Clock == start + burst.Length); i++)
            {
                rig.Run(0.1);
            }

            format = rig.Nodes[0].Transmitted.Single(t => t.Clock == start + burst.Length).Event.Format!.Value;
        }

        // Pass 2: the same run, with a burst of noise at 26 dB over the wanted signal. With loseHeader the noise covers the opening and the header, so the header is never read and a query follows. Without it the noise covers the header only, the header is read and the payload fails: the failed report answers, no query is owed, and the traffic carries on.
        var rig2 = new SimRig(2);
        var tap2 = new TraceTap(rig2.Stations[0], TraceLevel.Detail);
        rig2.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
            rig2.Send(2, 1, 10 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig2.Run(6);
        }

        int opening = HeaderReader.OpeningSamples(StandardFormats.Describe(format).Opening);
        int header = HeaderReader.HeaderSymbolCount(StandardFormats.Describe(format).Opening) * BurstRenderer.SymbolSamples;
        var noise = new float[loseHeader ? opening + header : header];
        var random = new Random(7);
        for (int i = 0; i < noise.Length; i++)
        {
            noise[i] = (float)((random.NextDouble() * 2 - 1) * SimChannel.ReferenceRms * 20.0);
        }

        long noiseStart = loseHeader ? start + BurstRenderer.DefaultLeadSamples : start + BurstRenderer.DefaultLeadSamples + opening;
        rig2.Channel.Interfere(rig2.Nodes[0], noise, noiseStart);
        rig2.Send(1, 2, 20, reportWanted: true).Should().Be(SendResult.Accepted);
        rig2.Run(40);
        rig2.Send(1, 2, 21).Should().Be(SendResult.Accepted);
        foreach (string line in tap2.Lines)
        {
            Console.WriteLine("TAP2 " + line);
        }

        if (loseHeader)
        {
            rig2.Stations[0].QueriesSent.Should().Be(1, "one query, answered");
            rig2.Stations[0].QueriesAnswered.Should().Be(1, "the answer carries a fresh measurement");
        }
        else
        {
            rig2.Stations[0].QueriesSent.Should().Be(0, "the header was read, so the failed report answers and no query is owed");
            rig2.Stations[0].QueriesAnswered.Should().Be(0);
            rig2.Nodes[0].PathReports.Any(p => p.Failed).Should().BeTrue("the header was read and the payload failed");
        }

        rig2.Stations[0].LocatedNow(SimRig.Address(2)).Should().Be(2, "nothing was forgotten");
        rig2.Stations[0].Adaptation.TryGetNeighbour(2, out LinkNeighbour? neighbour).Should().BeTrue();
        if (loseHeader)
        {
            neighbour!.ReportFormat.Should().BeGreaterThanOrEqualTo(format, "the query's answer carries a fresh measurement and may be faster");
        }
        else
        {
            neighbour!.ReportFormat.Should().BeLessThanOrEqualTo(format, "the failed report carries the measured format and may be slower");
        }

        // Traffic carries on at the same rate: the next datagram goes at the format the first burst used and is delivered.
        rig2.Run(360);

        if (loseHeader)
        {
            rig2.Nodes[0].Transmitted.Where(t => t.Event.Address == SimRig.Address(2)).Last().Event.Format!.Value.Should().BeGreaterThanOrEqualTo(format, "the query answer may be faster");
        }
        else
        {
            rig2.Nodes[0].Transmitted.Where(t => t.Event.Address == SimRig.Address(2)).Last().Event.Format!.Value.Should().BeLessThanOrEqualTo(format, "the failed report may be slower");
        }
    }

    [Fact]
    public void Two_stations_that_ask_at_once_do_not_stay_in_step()
    {
        // Both stations send an expedited datagram at the same sample with carrier sense off, so the two bursts collide. Their answer waits end together, so their first queries collide too.
        // Without a spread the two stations would keep asking at the same sample for ever and neither queue would move; the spread sends the retries at different moments and one gets through.
        // The second station's own first wait is drawn, so not every seed collides twice; whichever happens, both queues must move again.
        int inStep = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(2, seed: seed);
            SimNode a = rig.Nodes[0];
            SimNode b = rig.Nodes[1];

            // Settle both ways first, so the bursts and the queries are short and a spread of a few tenths of a second is enough to separate them.
            rig.RunTo(6);
            for (int i = 0; i < 4; i++)
            {
                rig.Send(1, 2, 10 + i, reportWanted: true).Should().Be(SendResult.Accepted);
                rig.Run(5);
                rig.Send(2, 1, 20 + i, reportWanted: true).Should().Be(SendResult.Accepted);
                rig.Run(5);
            }

            foreach (SimNode n in rig.Nodes)
            {
                n.Station.CarrierSenseEnabled = false;
            }

            rig.Send(1, 2, 1, reportWanted: true, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
            rig.Send(2, 1, 2, reportWanted: true, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
            rig.Run(12);
            foreach (SimNode n in rig.Nodes)
            {
                n.Station.CarrierSenseEnabled = true;
            }

            long asked = rig.Stations[0].QueriesSent + rig.Stations[1].QueriesSent;
            if (asked > 2)
            {
                // The first two queries collided, so at least one station asked again, and was answered.
                inStep++;
                (rig.Stations[0].QueriesAnswered + rig.Stations[1].QueriesAnswered).Should().BeGreaterThan(0, $"seed {seed}");
            }

            // Both queues move again. One datagram at a time: two ordinary ones queued at the same sample draw the same slot half the time and collide, which is another matter. (Until 2026-12-23 the test
            // queued them so, at one seed, and passed on the draw.)
            rig.Send(1, 2, 3, reportWanted: true).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => b.Received.Any(r => r.Data.SequenceEqual(SimRig.Datagram(3, 30))));
            rig.Run(5);
            rig.Send(2, 1, 4, reportWanted: true).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => a.Received.Any(r => r.Data.SequenceEqual(SimRig.Datagram(4, 30))));
            Console.WriteLine($"asked at once, seed {seed}: {asked} queries in twelve seconds");
        }

        inStep.Should().BeGreaterThanOrEqualTo(2, "the case the test is about must come up: both stations asked in step and one asked again");
    }

    [Fact]
    public void An_older_station_that_ignores_the_query_bit_reads_it_as_a_report_and_does_not_answer()
    {
        // An older receiver does not know the bit. It reads the query as an ordinary report: it records the recommendation and sends nothing, so the sender asks again.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        b.Station.IgnoresQueries = true;

        // Settle both ways, so that A has a report from B and B has A's address.
        rig.RunTo(6);
        rig.Send(2, 1, 10, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);
        rig.Send(1, 2, 11, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);

        // B still hears A; A cannot hear B. A's burst is received and answered, but the answer does not arrive.
        rig.Channel.Link(b, a).Gain = 0;
        int reportsBefore = b.ModemSent.Count(m => m.Kind == ModemSentKind.Report);
        rig.Send(1, 2, 12, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.ModemSent.Count(m => m.Kind == ModemSentKind.Report) > reportsBefore, 15);
        int reportsAfterData = b.ModemSent.Count(m => m.Kind == ModemSentKind.Report);
        int pathsAfterData = b.PathReports.Count;
        long queriesBefore = rig.Stations[0].QueriesSent;

        // A's query follows the unanswered answer wait. B reads it as a report: a path report, and no answer.
        RunUntil(rig, () => b.PathReports.Count > pathsAfterData, 20);
        rig.Stations[0].QueriesSent.Should().BeGreaterThan(queriesBefore, "A asked after the answer wait");
        b.ModemSent.Count(m => m.Kind == ModemSentKind.Report).Should().Be(reportsAfterData, "an older station does not answer a query");

        // A tolerates it by asking again.
        RunUntil(rig, () => rig.Stations[0].QueriesSent > queriesBefore + 1, 20);
        Console.WriteLine($"older peer: report from B ended at {Seconds(EndOfLast(b))} s; A asked {rig.Stations[0].QueriesSent} times and B sent {b.ModemSent.Count(m => m.Kind == ModemSentKind.Report)} reports");
    }

    private static List<string> Scenario(int block, int seed)
    {
        var rig = new SimRig(2, block, seed, gain: 0.1);
        rig.RunTo(6);
        for (int i = 0; i < 5; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true);
            rig.Run(6);
        }

        rig.Send(2, 1, 150, priority: SendPriority.Expedited);
        rig.Run(4);
        rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).Gain *= SimChannel.Db(-10);
        for (int i = 0; i < 3; i++)
        {
            rig.Send(1, 2, 300 + i);
            rig.Run(8);
        }

        return rig.Channel.Log;
    }

    [Fact]
    public void The_Same_Seeds_Give_The_Same_Log_Of_Every_Event_At_Both_Stations_Run_Twice_And_At_Other_Lockstep_Block_Sizes()
    {
        List<string> reference = Scenario(4800, 1);
        reference.Should().Contain(l => l.Contains(" modem sent Report ", StringComparison.Ordinal));
        reference.Should().Contain(l => l.Contains(" notdecoded ", StringComparison.Ordinal));
        reference.Count(l => l.Contains(" path ", StringComparison.Ordinal)).Should().BeGreaterThan(4);

        // Run twice: line for line, clocks included.
        Scenario(4800, 1).Should().Equal(reference);

        // Another block size cuts the steps differently. A station applies the results at a frame's end, whatever the block, so every clock is the same as well: the logs are identical.
        foreach (int block in new[] { 1000, 100000 })
        {
            Scenario(block, 1).Should().Equal(reference, $"block {block}");
        }

        // And the seed matters.
        Scenario(4800, 2).Should().NotEqual(reference);
    }

    // ---- the hint, driven by hand: the station's own transmissions and a stream of reports ----

    private static Station Make(StreamDriver? _ = null)
    {
        var station = (new Station(1, new Random(1), runJobsInline: true) { IdentificationSuspended = true }).WithIdentity("M0LTE");
        station.Locate(LinkAddress.FromAscii("S4"), 4);
        return station;
    }

    /// <summary>Silence up to the sample where the report's first training sample goes, then the report.</summary>
    private static void PlaceAt(StreamBuilder builder, TestBurst burst, long firstSample)
    {
        long silence = firstSample - burst.Lead - builder.Count;
        silence.Should().BeGreaterThanOrEqualTo(0);
        builder.Silence((silence + 0.5) / 48000.0);
        builder.Add(burst).Start.Should().Be(firstSample);
    }

    [Fact]
    public void A_Failed_Report_Raises_The_Hint_For_The_Latest_Burst_That_Ended_Before_It_Began_Once()
    {
        long txStart = 6 * 48000L;
        const int playLength = 3000;
        long txEnd = txStart + playLength;
        TestBurst report = TestBurst.Report(4, 1, FirstList.Old(80), true, FormatOpening.Full);
        var builder = new StreamBuilder();
        long first = txEnd + ChannelAccess.OwnTail + 6000;
        PlaceAt(builder, report, first);
        PlaceAt(builder, report, first + (3 * 48000));
        builder.Silence(4.0);
        Station station = Make();
        var driver = new StreamDriver(station, builder.ToArray(), autoPlay: true, playLength: playLength);
        var events = new List<string>();
        station.PathReport += e => events.Add("path " + e.Failed);
        station.BurstNotDecoded += e => events.Add("hint " + string.Join(",", e.Tags.Select(t => t.Value)) + " " + (e.Address == LinkAddress.FromAscii("S4")));
        driver.At(txStart, () => station.Send(SimRig.Datagram(9, 30), LinkAddress.FromAscii("S4"), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(9), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted));
        driver.PushTo(builder.Count, () => 4800);
        driver.Requests.Should().ContainSingle();
        driver.Requests[0].Request.EarliestSample.Should().Be(txStart);

        // Two failed reports, one hint: the burst has been attributed.
        events.Should().Equal("path True", "hint 9 True", "path True");
    }

    [Fact]
    public void A_Report_That_Began_Before_The_Latest_Burst_Ended_Cannot_Be_About_It_And_Raises_Nothing()
    {
        // The station sends tag 9, then, a moment into a failed report from S4 (read from its first training sample, which comes before the station keys), sends tag 10 over it. "Cannot": the burst's last sample is later than the report's first training sample.
        long txStart = 6 * 48000L;
        const int playLength = 3000;
        long txEnd = txStart + playLength;
        TestBurst report = TestBurst.Report(4, 1, FirstList.Old(80), true, FormatOpening.Full);
        var builder = new StreamBuilder();
        long r1 = txEnd + ChannelAccess.OwnTail + 6000;
        long second = r1 + (6 * 48000);
        PlaceAt(builder, report, r1);
        PlaceAt(builder, report, second);
        builder.Silence(4.0);
        Station station = Make();
        var driver = new StreamDriver(station, builder.ToArray(), autoPlay: true, playLength: playLength);
        var hints = new List<(long Clock, string Tags)>();
        station.BurstNotDecoded += e => hints.Add((station.SampleCount, string.Join(",", e.Tags.Select(t => t.Value))));
        driver.At(txStart, () => station.Send(SimRig.Datagram(9, 30), LinkAddress.FromAscii("S4"), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(9), priority: SendPriority.Expedited));
        driver.At(r1 + 3000, () => station.Send(SimRig.Datagram(10, 30), LinkAddress.FromAscii("S4"), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(10), priority: SendPriority.Expedited));
        driver.PushTo(builder.Count, () => 4800);

        // Tag 10's burst ended at r1 + 6000, after the first report began: that report is not about it, and the station does not say it was. The second report began after it: it is.
        driver.Requests.Should().HaveCount(2);
        hints.Select(h => h.Tags).Should().Equal("10");
        hints[0].Clock.Should().BeGreaterThan(second);
    }
}
