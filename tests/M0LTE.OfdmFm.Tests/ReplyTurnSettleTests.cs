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
        /// <summary><paramref name="queuedAtDelivery"/> ordinary datagrams (tags 1 up) are queued at station 1 while the peer's burst is on air, the channel held busy by the host's carrier indication, so that they are waiting when it is delivered.</summary>
        public Opened(int seed = 1, int stations = 2, int queuedAtDelivery = 0, int? format = null)
        {
            Rig = new SimRig(stations, seed: seed);
            Host = Rig.Nodes[0];
            Peer = Rig.Nodes[1];
            Rig.RunTo(6);
            Rig.Send(2, 1, 100, Length).Should().Be(SendResult.Accepted);
            if (queuedAtDelivery > 0)
            {
                Rig.Channel.Run(30 * Second, () => Peer.Transmissions.Count > 0);
                long peerEnd = Peer.Transmissions[0].Start + Peer.Transmissions[0].Length;
                Host.Station.SetExternalBusy(true);
                Rig.Channel.ScheduleAt(peerEnd, () => Host.Station.SetExternalBusy(false));
                for (int i = 0; i < queuedAtDelivery; i++)
                {
                    Rig.Stations[0].Send(SimRig.Datagram(1 + i, Length), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1 + i), false, SendPriority.Ordinary, format).Should().Be(SendResult.Accepted);
                }
            }

            Rig.Channel.Run(30 * Second, () => Host.Received.Count > 0);
            Host.Received.Should().ContainSingle();
            Heard = Host.Received[0].Clock;
            // 24 December 2026, M0LTE.OfdmFm#153: receive audio ends at 8 kHz by default, whose filter has the station see the burst end 2 samples after it left the air.
            Ended = Peer.Transmissions[0].Start + Peer.Transmissions[0].Length + SimNode.DefaultAudioDelaySamples;
            Rig.Channel.Clock.Should().Be(Heard);
        }

        public SimRig Rig { get; }

        public SimNode Host { get; }

        public SimNode Peer { get; }

        public long Heard { get; }

        public long Ended { get; }

        public long Now => Rig.Channel.Clock;

        /// <summary>The first sample an answer may be granted at: the delivery, or a first slot's clear time after the channel cleared from the peer's burst if that is later (a result is applied within a detector step of the burst's end, which can be inside the burst's own carrier tail).</summary>
        public long FirstSlot()
        {
            long clear = Host.BusyChanges.First(c => !c.Busy && c.At >= Ended).At;
            return Math.Max(Heard, clear + ChannelAccess.FirstSlotClear);
        }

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
        public int[] BurstSizes(long since = 0) => Host.BurstSizesAll(since);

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
    public void A_lone_expedited_answer_is_requested_at_the_first_slot_without_the_hold()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(1, priority: SendPriority.Expedited);
        o.RunTo(t + Station.ReplySettleAfterSend - 1);
        o.RequestsSince(t).Should().Equal([o.FirstSlot()]);
    }

    [Fact]
    public void An_expedited_datagram_ends_the_hold_of_an_ordinary_one_before_it()
    {
        var o = new Opened();
        long t = o.Now;
        o.SendNow(1);
        o.RequestsSince(t).Should().BeEmpty();
        o.Rig.Send(1, 2, 2, Length, SendPriority.Expedited).Should().Be(SendResult.Accepted);
        o.RunTo(t + Station.ReplySettleAfterSend - 1);
        o.RequestsSince(t).Should().Equal([o.FirstSlot()]);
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

    [Theory]
    [InlineData(4800)]
    [InlineData(9600)]
    public void A_datagram_queued_at_delivery_is_joined_by_the_rest_of_the_hosts_run(int later)
    {
        var o = new Opened(queuedAtDelivery: 1);
        long d = o.Heard;
        o.RequestsSince(d).Should().BeEmpty("the queued datagram waits for the host's other datagrams");
        o.RunTo(d + later);
        o.SendNow(31, firstTag: 2);
        o.RunTo(d + (10 * Second));

        o.BurstSizes().Should().Equal([32]);
    }

    [Fact]
    public void A_datagram_queued_at_delivery_with_nothing_added_is_requested_250_ms_after_delivery()
    {
        var o = new Opened(queuedAtDelivery: 1);
        o.RunTo(o.Heard + (10 * Second));

        o.RequestsSince(o.Heard).First().Should().Be(o.Heard + Station.ReplySettleAfterDelivery);
        o.BurstSizes().Should().Equal([1]);
    }

    [Fact]
    public void A_queue_that_already_fills_a_burst_at_delivery_is_not_held()
    {
        // The datagrams name the first-contact format, whose burst carries 44 bytes: eight of 12 bytes fill it.
        var o = new Opened(queuedAtDelivery: 8, format: StandardFormats.FirstContact);
        o.RunTo(o.Heard + (2 * Second));
        o.RequestsSince(o.Heard).First().Should().Be(o.FirstSlot(), "more datagrams would not go in the burst");
    }

    [Fact]
    public void The_peers_own_data_does_not_key_into_the_hold_and_its_reply_wait_figure_keeps_its_floor()
    {
        var o = new Opened();
        // The peer has ordinary data of its own waiting for the host. It holds the turn for the host: nothing of it goes before the host's answer.
        o.Rig.Send(2, 1, 101, Length).Should().Be(SendResult.Accepted);
        long t = o.Now;
        o.SendNow(1);
        o.RunTo(t + (20 * Second));

        long answerStart = o.DataStart();
        answerStart.Should().BeGreaterThanOrEqualTo(t + Station.ReplySettleAfterSend);
        o.Peer.Transmissions.Count(x => x.Start > o.Peer.Transmissions[0].Start && x.Start < answerStart).Should().Be(0, "the peer does not key during the hold");
        o.Peer.Transmissions.Count.Should().BeGreaterThan(1, "its own data went after the answer");
        LinkStateEvent state = o.Rig.Stations[1].Snapshot().Single(x => x.Address == SimRig.Address(1));
        state.ReplyWaitTypicalSeconds!.Value.Should().BeGreaterThanOrEqualTo(Station.ReplyWaitsFor(state.Format ?? StandardFormats.FirstContact).Typical);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_scripted_host_on_each_side_keeps_every_window_of_the_big_sender_in_one_burst(bool strayAtStart)
    {
        // Station 1's host answers each burst it hears with 32 datagrams, station 2's with one (a window update), each at the block boundary after the next one, as a stack running behind the host's lock does.
        // The first windows are limited by the format the first contact allows; after that every data burst from station 1 carries 32, and none carries one.
        var rig = new SimRig(2);
        SimNode big = rig.Nodes[0];
        SimNode small = rig.Nodes[1];
        rig.RunTo(6);
        int tag = 1;
        if (strayAtStart)
        {
            rig.Send(1, 2, tag++, Length).Should().Be(SendResult.Accepted);
        }
        else
        {
            for (int i = 0; i < 32; i++)
            {
                rig.Send(1, 2, tag++, Length).Should().Be(SendResult.Accepted);
            }
        }

        long[] seen = [-1, -1];

        long[] due = [-1, -1];
        int[] counts = [32, 1];
        while (rig.Channel.Clock < 120 * Second)
        {
            long next = ((rig.Channel.Clock / 4800) + 1) * 4800;
            rig.Channel.Run(next);
            for (int side = 0; side < 2; side++)
            {
                SimNode node = rig.Nodes[side];
                // A burst raises all its datagrams on one sample: one run of the stack per burst heard.
                if (node.Received.Count > 0 && node.Received[^1].Clock != seen[side])
                {
                    seen[side] = node.Received[^1].Clock;
                    due[side] = next + 4800;
                }

                if (due[side] >= 0 && rig.Channel.Clock >= due[side])
                {
                    due[side] = -1;
                    for (int i = 0; i < counts[side]; i++)
                    {
                        rig.Send(side + 1, 2 - side, tag++, Length).Should().Be(SendResult.Accepted);
                    }
                }
            }
        }

        int[] sizes = big.BurstSizesAll();
        sizes.Length.Should().BeGreaterThan(6, "several windows");
        sizes.Skip(1).Should().NotContain(1, $"a lone frame is never sent ahead of the stack's window (sizes: {string.Join(',', sizes)})");
        sizes.Skip(3).Should().OnlyContain(n => n == 32, $"once the link has settled each window is one burst of 32 (sizes: {string.Join(',', sizes)})");
        small.BurstSizesAll().Skip(2).Should().OnlyContain(n => n == 1);
    }
}

internal static class ReplyTurnNodeExtensions
{
    /// <summary>The datagrams in each burst the node's station sent from <paramref name="since"/>, in order. Burst numbers wrap, so a run of events with one number is one burst (neighbouring bursts differ).</summary>
    public static int[] BurstSizesAll(this SimNode node, long since = 0)
    {
        var sizes = new List<int>();
        int? last = null;
        foreach ((long clock, TransmittedEvent e) in node.Transmitted)
        {
            if (clock < since)
            {
                continue;
            }

            if (last == e.Burst)
            {
                sizes[^1]++;
            }
            else
            {
                sizes.Add(1);
                last = e.Burst;
            }
        }

        return [.. sizes];
    }
}
