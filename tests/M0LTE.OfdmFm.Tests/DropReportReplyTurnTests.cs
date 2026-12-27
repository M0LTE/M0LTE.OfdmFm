using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// M0LTE.OfdmFm#214, item 5: a report that the path got worse rides on the host's answer when there is one in the reply turn, and goes alone when there is not. The report used to be granted before the host could hand anything
/// over, and to go ahead of data already waiting, so the answer lost its turn and went a second or two later in a burst of its own. All on the sample clock.
/// </summary>
public class DropReportReplyTurnTests
{
    private const long Second = Station.SampleRate;

    /// <summary>Two stations on a settled path that has just lost 6 dB: A's next burst decodes at B, and B then owes A a report. The run stops on the sample B's host is handed that burst's datagram.</summary>
    private sealed class PathGotWorse
    {
        /// <param name="queued">Ordinary datagrams (tags 800 up) B's host queued while the burst was on air, the channel held by B's carrier indication until the burst ended.</param>
        /// <param name="db">What the path loses: 6 dB and the burst decodes, 10 dB and it does not.</param>
        /// <param name="held">B's verdict comes this many samples after the burst's end, at the next frame's end (null: as soon as it can).</param>
        public PathGotWorse(int queued = 0, double db = 6, long? held = null)
        {
            Rig = new SimRig(2, gain: 0.1);
            A = Rig.Nodes[0];
            B = Rig.Nodes[1];
            Reporter = Rig.Stations[1];
            Reporter.TraceLevel = TraceLevel.Detail;
            Reporter.Trace += e => Trace.Add(e.Text);
            Rig.RunTo(6);
            for (int i = 0; i < 8; i++)
            {
                Rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
                Rig.Run(6);
            }

            // A's word from B ages, so that its burst goes slower and still decodes with 6 dB less.
            Rig.Run(100);
            Rig.Channel.Link(A, B).Gain *= SimChannel.Db(-db);
            int sent = A.Transmissions.Count;
            int received = B.Received.Count;
            Reporter.ReceivesHeld = held is not null;
            Owed = Reporter.ReportsOwedCount;
            Covered = Reporter.ReportsCovered;
            OwnBefore = B.Transmissions.Count;
            RequestsBefore = B.Requests.Count;
            LoneBefore = Lone;
            Rig.Send(1, 2, 700).Should().Be(SendResult.Accepted);
            Rig.Channel.Run(Rig.Channel.Clock + (30 * Second), () => A.Transmissions.Count > sent);
            Ended = A.Transmissions[^1].Start + A.Transmissions[^1].Length;
            if (queued > 0)
            {
                Reporter.SetExternalBusy(true);
                Rig.Channel.ScheduleAt(Ended, () => Reporter.SetExternalBusy(false));
                Answer(queued);
            }

            if (held is long wait)
            {
                Rig.Channel.Run(Ended + wait);
                Reporter.ReceivesHeld = false;
            }

            Trace.Clear();
            Rig.Channel.Run(Rig.Channel.Clock + (5 * Second), () => Trace.Exists(l => l.StartsWith("Owing", StringComparison.Ordinal)));
            Heard = Rig.Channel.Clock;
            B.Received.Count.Should().Be(db > 6 ? received : received + 1);
            (Reporter.ReportsOwedCount.Drop - Owed.Drop).Should().Be(db > 6 ? 0 : 1);
            (Reporter.ReportsOwedCount.Failed - Owed.Failed).Should().Be(db > 6 ? 1 : 0);
        }

        public SimRig Rig { get; }

        public SimNode A { get; }

        public SimNode B { get; }

        public Station Reporter { get; }

        public List<string> Trace { get; } = [];

        private (long Failed, long Drop, long Asked) Owed { get; }

        private long Covered { get; }

        private int OwnBefore { get; }

        private int RequestsBefore { get; }

        private int LoneBefore { get; }

        /// <summary>The first sample after A's burst.</summary>
        public long Ended { get; }

        /// <summary>The sample the verdict was applied at, when the host has just been handed the datagram.</summary>
        public long Heard { get; }

        /// <summary>The last sample an answer goes straight on at.</summary>
        public long TurnEnd => Ended + ChannelAccess.AnswerWindow;

        private int Lone => B.ModemSent.Count(m => m.Kind == ModemSentKind.Report);

        public int LoneReports => Lone - LoneBefore;

        public long ReportsCovered => Reporter.ReportsCovered - Covered;

        public int Bursts => B.Transmissions.Count - OwnBefore;

        /// <summary>The samples B asked to transmit at since A's burst.</summary>
        public long[] Requests => [.. B.Requests.Skip(RequestsBefore).Select(r => r.Clock)];

        /// <summary>The first sample a first-slot transmission may be asked for at.</summary>
        public long FirstSlot => Math.Max(Heard, B.BusyChanges.First(c => !c.Busy && c.At >= Ended).At + ChannelAccess.FirstSlotClear);

        public void Answer(int count = 1, SendPriority priority = SendPriority.Ordinary)
        {
            for (int i = 0; i < count; i++)
            {
                Rig.Send(2, 1, 800 + i, priority: priority).Should().Be(SendResult.Accepted);
            }
        }

        public void ShouldHaveAnsweredInOneBurst(int datagrams)
        {
            Bursts.Should().Be(1, "the report and the answer are one burst");
            LoneReports.Should().Be(0);
            ReportsCovered.Should().Be(1);
            A.Received.Should().HaveCount(datagrams);
            A.PathReports[^1].Failed.Should().BeFalse();
            Trace.Should().Contain(l => l.StartsWith("Told ", StringComparison.Ordinal), "the answer's prelude carries the report");
            Reporter.OwedReports.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(480)]
    [InlineData(4800)]
    [InlineData(Station.ReplySettleAfterDelivery - 1)]
    public void The_report_rides_on_an_answer_the_host_makes_promptly(int later)
    {
        var o = new PathGotWorse();
        o.Rig.Channel.Run(o.Heard + later);
        o.Requests.Should().BeEmpty("the report waits for the host");
        long sent = o.Rig.Channel.Clock;
        o.Answer(3);
        o.Rig.Run(5);

        o.Requests.Should().Equal([Math.Min(sent + Station.ReplySettleAfterSend, o.TurnEnd)], "the answer goes when it would with no report owed");
        o.ShouldHaveAnsweredInOneBurst(3);
    }

    [Fact]
    public void An_expedited_answer_takes_the_report_with_it_and_ends_the_wait()
    {
        var o = new PathGotWorse();
        o.Rig.Channel.Run(o.Heard + 4800);
        o.Answer(priority: SendPriority.Expedited);
        o.Rig.Run(5);

        o.Requests.Should().Equal([o.Heard + 4800]);
        o.ShouldHaveAnsweredInOneBurst(1);
    }

    [Fact]
    public void The_report_rides_on_data_already_queued_when_the_burst_ended()
    {
        var o = new PathGotWorse(queued: 2);
        o.Rig.Run(5);

        o.Requests.Should().ContainSingle().Which.Should().BeLessThanOrEqualTo(o.TurnEnd);
        o.ShouldHaveAnsweredInOneBurst(2);
    }

    [Fact]
    public void The_report_goes_alone_after_a_quarter_of_a_second_when_the_host_says_nothing()
    {
        var o = new PathGotWorse();
        o.Rig.Run(5);

        o.Requests.Should().Equal([o.Heard + Station.ReplySettleAfterDelivery]);
        o.LoneReports.Should().Be(1);
        o.Trace.Should().ContainSingle(l => l.StartsWith("Holding the answer to ", StringComparison.Ordinal) && l.EndsWith(" 0.25 s for the host's datagrams", StringComparison.Ordinal));
    }

    [Fact]
    public void An_answer_after_the_hold_follows_the_report_and_nothing_is_lost()
    {
        var o = new PathGotWorse();
        o.Rig.Channel.Run(o.Heard + Station.ReplySettleAfterDelivery + 1);
        o.Answer();
        o.Rig.Run(8);

        o.LoneReports.Should().Be(1);
        o.Bursts.Should().Be(2);
        o.A.Received.Should().ContainSingle();
    }

    [Fact]
    public void The_hold_ends_with_the_reply_turn()
    {
        var o = new PathGotWorse(held: ChannelAccess.AnswerWindow - (2 * StreamingBurstDetector.Hop));
        o.Heard.Should().BeInRange(o.TurnEnd - Station.ReplySettleAfterDelivery + 1, o.TurnEnd - 1, "the verdict comes near the end of the turn");
        o.Rig.Run(5);

        o.Requests.Should().Equal([o.TurnEnd]);
        o.LoneReports.Should().Be(1);
    }

    [Fact]
    public void A_verdict_after_the_reply_turn_is_reported_at_once()
    {
        var o = new PathGotWorse(held: ChannelAccess.AnswerWindow);
        o.Rig.Run(5);

        o.Requests.Should().Equal([o.Heard]);
        o.LoneReports.Should().Be(1);
    }

    [Fact]
    public void The_report_goes_at_the_end_of_the_turn_if_the_answer_is_cancelled()
    {
        var o = new PathGotWorse();
        o.Answer();
        o.Rig.Channel.Run(o.Heard + 2400);
        o.Reporter.Cancel(SimRig.Address(1)).Should().Be(1);
        o.Rig.Run(5);

        o.Requests.Should().Equal([o.TurnEnd + 1]);
        o.LoneReports.Should().Be(1);
    }

    [Fact]
    public void The_report_still_goes_when_the_channel_turns_busy_in_the_hold()
    {
        var o = new PathGotWorse();
        o.Rig.Channel.ScheduleAt(o.Heard + 2400, () => o.Reporter.SetExternalBusy(true));
        o.Rig.Channel.ScheduleAt(o.Heard + (2 * Second), () => o.Reporter.SetExternalBusy(false));
        o.Rig.Run(8);

        o.LoneReports.Should().Be(1);
        o.Requests.Should().Equal([o.Heard + (2 * Second) + ChannelAccess.ExternalHold + ChannelAccess.FirstSlotClear]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_failed_report_waits_for_nothing(int queued)
    {
        var o = new PathGotWorse(queued, db: 10);
        o.Rig.Run(8);

        o.LoneReports.Should().Be(1);
        o.Requests[0].Should().Be(o.FirstSlot, "it goes alone in the first slot, whatever the host has queued");
        o.A.NotDecoded.Should().ContainSingle();
        o.A.Received.Should().HaveCount(queued);
    }
}
