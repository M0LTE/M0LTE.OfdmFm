using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/M0LTE.OfdmFm#106: a data burst that goes straight on in a reply turn waits for the host to hand over what it wants to send, so that one run of the host's stack goes in one burst. All on the sample clock; the host
/// is scripted to Send at chosen samples.
/// </summary>
public class ReplyTurnSettleTests
{
    private const int Length = 10;
    private const int Window = ChannelAccess.AnswerWindow;

    /// <summary>Two stations; station 2 has sent station 1 one ordinary datagram and the run stopped when station 1 raised it. <see cref="Heard"/> is that sample and <see cref="Ended"/> the sample station 2's burst ended at.</summary>
    private sealed class Opened
    {
        public Opened(int seed = 1, int stations = 2)
        {
            Rig = new SimRig(stations, seed: seed);
            Host = Rig.Nodes[0];
            Peer = Rig.Nodes[1];
            Rig.RunTo(6);
            Rig.Send(2, 1, 100, Length).Should().Be(SendResult.Accepted);
            Rig.Channel.Run(30 * Second, () => Host.Received.Count > 0);
            Host.Received.Should().ContainSingle();
            Heard = Host.Received[0].Clock;
            Ended = Peer.Transmissions[0].Start + Peer.Transmissions[0].Length;
            Rig.Channel.Clock.Should().Be(Heard);
        }

        public SimRig Rig { get; }

        public SimNode Host { get; }

        public SimNode Peer { get; }

        public long Heard { get; }

        public long Ended { get; }

        public long Now => Rig.Channel.Clock;

        public void RunTo(long sample) => Rig.Channel.Run(sample);

        /// <summary>Station 1 sends <paramref name="count"/> ordinary datagrams to station 2 at the clock's present sample.</summary>
        public void SendNow(int count, int firstTag = 1, SendPriority priority = SendPriority.Ordinary)
        {
            for (int i = 0; i < count; i++)
            {
                Rig.Send(1, 2, firstTag + i, Length, priority).Should().Be(SendResult.Accepted);
            }
        }

        /// <summary>Data bursts station 1 sent after <paramref name="since"/>: the datagrams each carried, by burst number.</summary>
        public int[] BurstSizes(long since = 0) =>
            [.. Host.Transmitted.Where(t => t.Clock >= since).GroupBy(t => t.Event.Burst).OrderBy(g => g.Key).Select(g => g.Count())];

        /// <summary>The sample the first data burst station 1 sent started at.</summary>
        public long DataStart()
        {
            long end = Host.Transmitted[0].Clock;
            return Host.Transmissions.Last(x => x.Start + x.Length <= end).Start;
        }

        /// <summary>The samples at which station 1's data requests were raised, from <paramref name="since"/>.</summary>
        public long[] RequestsSince(long since) => [.. Host.Requests.Where(r => r.Clock >= since).Select(r => r.Clock)];
    }

    private const long Second = Station.SampleRate;

    [Fact]
    public void Thirty_two_datagrams_sent_on_one_sample_in_the_reply_turn_go_in_one_burst()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(32);
        o.RunTo(t + (10 * Second));

        o.Host.Transmitted.Should().HaveCount(32);
        o.BurstSizes().Should().Equal([32]);
    }

    [Fact]
    public void A_stack_run_that_straddles_a_block_boundary_still_goes_in_one_burst()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(5);
        o.RunTo(t + 4800);
        o.SendNow(27, firstTag: 6);
        o.RunTo(t + (10 * Second));

        o.BurstSizes().Should().Equal([32]);
    }

    [Fact]
    public void A_lone_ordinary_answer_is_requested_150_ms_after_the_send()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(1);
        o.RunTo(t + (10 * Second));

        o.RequestsSince(t).First().Should().Be(t + Station.ReplySettleAfterSend);
        o.BurstSizes().Should().Equal([1]);
    }

    [Fact]
    public void A_lone_expedited_answer_is_requested_inside_the_send()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(1, priority: SendPriority.Expedited);
        o.RequestsSince(t).Should().Equal([t]);
    }

    [Fact]
    public void An_expedited_datagram_ends_the_hold_of_an_ordinary_one_before_it()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(1);
        o.RequestsSince(t).Should().BeEmpty();
        o.Rig.Send(1, 2, 2, Length, SendPriority.Expedited).Should().Be(SendResult.Accepted);
        o.RequestsSince(t).Should().Equal([t]);
        o.RunTo(t + (10 * Second));
        o.BurstSizes().Should().Equal([2]);
    }

    [Fact]
    public void A_first_send_late_in_the_window_is_held_no_later_than_the_end_of_the_window()
    {
        var o = new Opened();
        long late = o.Ended + Window - 2400;
        o.RunTo(late);
        o.Host.Transmissions.Should().BeEmpty("nothing was sent before the host's first datagram");
        o.SendNow(1);
        o.RunTo(late + (10 * Second));

        o.RequestsSince(late).First().Should().Be(o.Ended + Window);
    }

    [Fact]
    public void A_first_send_after_the_window_takes_the_ordinary_wait()
    {
        var o = new Opened();
        long after = o.Ended + Window + 1;
        o.RunTo(after);
        o.SendNow(1);
        o.RunTo(after + (10 * Second));

        o.DataStart().Should().BeGreaterThanOrEqualTo(after + ChannelAccess.OrdinaryClear);
    }

    [Fact]
    public void A_busy_channel_during_the_hold_ends_the_hold_and_the_straight_on_and_the_burst_carries_everything()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(5);
        // The host's carrier indication comes on in the hold and goes off after it would have ended.
        o.Rig.Channel.ScheduleAt(t + 2400, () => o.Host.Station.SetExternalBusy(true));
        o.Rig.Channel.ScheduleAt(t + 9600, () => o.Host.Station.SetExternalBusy(false));
        o.RunTo(t + 4800);
        o.SendNow(27, firstTag: 6);
        o.RunTo(t + (20 * Second));


        long busyEnds = t + 9600;
        o.DataStart().Should().BeGreaterThanOrEqualTo(busyEnds + ChannelAccess.OrdinaryClear, "the ordinary wait applies after the channel was busy");
        o.BurstSizes().Should().Equal([32]);
    }

    [Fact]
    public void A_station_that_was_just_told_something_by_a_report_holds_its_answer_the_same_way()
    {
        var rig = new SimRig(2);
        SimNode host = rig.Nodes[0];
        SimNode peer = rig.Nodes[1];
        rig.RunTo(6);
        // The host's datagram asks for a report; the peer answers with a lone report, and the host sends its next datagrams the moment it has heard it.
        var trace = new List<string>();
        host.Station.TraceLevel = TraceLevel.Detail;
        host.Station.Trace += e => trace.Add(e.Text);
        rig.Send(1, 2, 100, Length, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Channel.Run(30 * Second, () => trace.Exists(l => l.StartsWith("Told by", StringComparison.Ordinal)));
        trace.Should().Contain(l => l.StartsWith("Told by", StringComparison.Ordinal));
        peer.Transmissions.Should().ContainSingle("the report");
        peer.ModemSent.Should().ContainSingle().Which.Kind.Should().Be(ModemSentKind.Report);
        long t = rig.Channel.Clock;
        int before = host.Transmitted.Count;
        for (int i = 0; i < 32; i++)
        {
            rig.Send(1, 2, 200 + i, Length).Should().Be(SendResult.Accepted);
        }

        rig.Channel.Run(t + (10 * Second));

        host.Transmitted.Skip(before).Select(x => x.Event.Burst).Distinct().Should().HaveCount(1);
        host.Transmitted.Count.Should().Be(before + 32);
    }
}
