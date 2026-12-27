using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>Step 4, the rules on their own clock: each busy cause, the waits of each class, withdrawal, order and the hold-off.</summary>
public class ChannelAccessTests
{
    // After the 5 s the station listens for at the start.
    private const long T = 300000;

    private static float[] Burst() => new float[1000];

    [Fact]
    public void Ordinary_stations_draw_again_at_release_and_keep_each_drawn_slot()
    {
        // The request is ready before the reserved peer's turn. Exercise every draw on the short-slot
        // path, including zero, without relying on particular stations drawing differently.
        for (int slots = 0; slots < ChannelAccess.SlotsWithCarrierIndication; slots++)
        {
            var rig = new AccessRig(1, externalSupplied: true);
            rig.Clock.AdvanceTo(T);
            rig.Access.DrawOverride = 0;
            var request = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);
            long end = T + 10000;
            rig.Access.HeardHeader(1, T, end, reserveFor: 2);
            long release = end + ChannelAccess.AnswerWindow + ChannelAccess.ExternalNotice;

            rig.Clock.AdvanceTo(release - 1);
            rig.GrantLog.Should().BeEmpty();
            rig.Access.Draw.Should().Be(-1, "no slots are spent during the hold");
            rig.Access.DrawOverride = slots;
            long expected = release + slots * ChannelAccess.ExternalNotice;
            rig.Clock.AdvanceTo(expected);
            rig.GrantedAt(request.Id).Should().Be(expected);
        }
    }

    [Fact]
    public void An_owed_report_stays_first_in_the_queue_but_waits_for_the_reserved_peer()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HeardHeader(1, T - 1000, T, reserveFor: 2);
        rig.Access.Enqueue(Burst(), TransmitClass.Expedited);
        var report = rig.Access.Enqueue(Burst(), TransmitClass.Report);
        rig.Clock.AdvanceTo(T + ChannelAccess.AnswerWindow);
        rig.GrantLog.Should().BeEmpty();
        rig.Access.HeardHeader(2, T + 1000, rig.Clock.Now, reserveFor: 0);
        rig.Clock.AdvanceTo(rig.Clock.Now + ChannelAccess.FirstSlotClear);
        rig.GrantLog.Should().Equal([(report.Id, rig.Clock.Now)]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void An_unanswered_turn_expires_after_readiness_and_notice(bool indication, bool hiss)
    {
        var rig = new AccessRig(1, indication);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetAudioNoticeReady(hiss);
        rig.Access.HeardHeader(1, T - 1000, T, reserveFor: 2);
        var request = rig.Access.Enqueue(Burst(), TransmitClass.Expedited);
        long deadline = T + ChannelAccess.AnswerWindow + (indication || hiss ? ChannelAccess.ExternalNotice : ChannelAccess.DetectionLatency + ChannelAccess.MaxHostLead);
        rig.Clock.AdvanceTo(deadline - 1);
        rig.GrantLog.Should().BeEmpty();
        rig.Clock.AdvanceTo(deadline);
        rig.GrantedAt(request.Id).Should().Be(deadline);
    }

    [Fact]
    public void The_turn_is_a_second_up_to_a_burst_of_two_and_a_half_seconds_and_grows_with_a_longer_one()
    {
        int slow = StandardFormats.FirstContact;
        int fast = StandardFormats.Rungs - 1;
        foreach (int format in new[] { slow, fast })
        {
            ChannelAccess.AnswerWindowFor(format, 1).Should().Be(ChannelAccess.AnswerWindow);
            ChannelAccess.AnswerWindowFor(format, ChannelAccess.AnswerWindowBurst).Should().Be(ChannelAccess.AnswerWindow);
            int five = ChannelAccess.AnswerWindowFor(format, 5 * 48000);
            int eight = ChannelAccess.AnswerWindowFor(format, 8 * 48000);
            five.Should().BeGreaterThan(ChannelAccess.AnswerWindow);
            eight.Should().BeGreaterThan(five);
        }

        ChannelAccess.AnswerWindowFor(fast, 8 * 48000).Should().BeGreaterThan(ChannelAccess.AnswerWindowFor(slow, 8 * 48000), "a dense format takes longer to decode");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_longer_window_holds_the_turn_for_longer_and_a_later_short_one_does_not_shorten_it(bool expedited)
    {
        TransmitClass kind = expedited ? TransmitClass.Expedited : TransmitClass.Ordinary;
        var rig = new AccessRig(1, externalSupplied: true);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 0;
        int window = ChannelAccess.AnswerWindow + 40000;
        rig.Access.HeardHeader(1, T - 1000, T, reserveFor: 2, window);
        rig.Access.ReserveReply(2, T + 1000);
        long id = rig.Access.Enqueue(Burst(), kind).Id;
        long deadline = T + window + ChannelAccess.ExternalNotice;
        rig.Clock.AdvanceTo(deadline - 1);
        rig.GrantLog.Should().BeEmpty();
        rig.Clock.AdvanceTo(deadline);
        rig.GrantedAt(id).Should().Be(deadline);
    }

    [Fact]
    public void A_third_station_leaves_the_turn_to_the_named_peer_and_resumes_after_its_reply()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HeardHeader(1, T - 1000, T, reserveFor: 2);
        var request = rig.Access.Enqueue(Burst(), TransmitClass.Expedited);
        rig.Access.HeardHeader(3, T + 1, T + 1000, reserveFor: 0);
        rig.Clock.AdvanceTo(T + 10000);
        rig.GrantLog.Should().BeEmpty("station 3 cannot give away station 2's turn");
        rig.Access.HeardHeader(2, T + 9000, T + 20000, reserveFor: 0);
        rig.Clock.AdvanceTo(T + 20000 + ChannelAccess.FirstSlotClear);
        rig.GrantedAt(request.Id).Should().Be(T + 20000 + ChannelAccess.FirstSlotClear);
    }

    [Fact]
    public void A_burst_makes_the_channel_busy_from_the_moment_it_is_known_to_its_last_sample()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.Busy.Should().BeFalse();
        rig.Access.HoldUntil(T + 10000);
        rig.Clock.AdvanceTo(T + 50000);

        rig.BusyLog.Should().Equal([(T, true), (T + 10000, false)]);
    }

    [Fact]
    public void An_announced_tail_is_busy_to_its_last_sample_as_a_cause_of_its_own_and_holds_a_report_too()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T + 10000);
        rig.Access.HoldForTail(T + 10000 + 48000);
        rig.Access.Enqueue(Burst(), TransmitClass.Report);
        rig.Clock.AdvanceTo(T + 5000);
        rig.Access.CauseNow().Should().Be(AccessCause.Identifying, "the tail is the most telling cause while it lasts");
        rig.Clock.AdvanceTo(T + 10000 + 47999);
        rig.Access.Busy.Should().BeTrue();
        rig.GrantLog.Should().BeEmpty("nothing is granted in the tail, a report included");
        rig.Clock.AdvanceTo(T + 10000 + 48000 + 2400);

        rig.BusyLog.Should().Equal([(T, true), (T + 58000, false), (T + 58000 + 2400, true)], "the last is the report itself, granted");
        rig.GrantLog.Single().At.Should().Be(T + 58000 + 2400, "a report is granted the first slot after the tail");
    }

    [Fact]
    public void A_request_marked_first_goes_ahead_of_every_class_and_the_gate_can_put_one_ahead_of_the_head()
    {
        var rig = new AccessRig(1);
        ChannelAccess.Request? first = null;
        rig.Access.Gate = head =>
        {
            if (first is not null)
            {
                return false;
            }

            first = new ChannelAccess.Request();
            first.Samples = Burst();
            rig.Access.Enqueue(first, TransmitClass.Report, first: true);
            return true;
        };
        rig.Clock.AdvanceTo(T);
        ChannelAccess.Request ordinary = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);
        rig.Clock.AdvanceTo(T + 100000);

        first.Should().NotBeNull();
        rig.GrantLog.Select(g => g.Id).First().Should().Be(first!.Id, "the request the gate put ahead goes first, and the head waits");
        rig.Access.Active.Should().BeSameAs(first);
        rig.PlayActive(1000);
        rig.Clock.AdvanceTo(T + 200000);
        rig.GrantLog.Select(g => g.Id).Should().Equal([first.Id, ordinary.Id]);
    }

    [Fact]
    public void A_burst_that_is_over_when_it_is_known_changes_nothing_but_when_the_channel_was_last_busy()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T - 700);

        rig.BusyLog.Should().BeEmpty();
        rig.Access.ClearSince.Should().Be(T - 700);
    }

    [Fact]
    public void An_external_indication_is_busy_while_set_and_for_100_ms_after()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetExternal(true);
        rig.Access.SetExternal(true);
        rig.Clock.AdvanceTo(T + 10000);
        rig.Access.SetExternal(false);
        rig.Clock.AdvanceTo(T + 10000 + 4799);
        rig.Access.Busy.Should().BeTrue();
        rig.Clock.AdvanceTo(T + 20000);

        rig.BusyLog.Should().Equal([(T, true), (T + 14800, false)]);
    }

    [Fact]
    public void A_candidate_waiting_to_be_judged_is_busy_until_it_is()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetPending(true);
        rig.Clock.AdvanceTo(T + 30000);
        rig.Access.SetPending(false);

        rig.BusyLog.Should().Equal([(T, true), (T + 30000, false)]);
    }

    [Fact]
    public void A_candidate_that_comes_to_nothing_leaves_the_draw_and_the_wait_as_they_were()
    {
        // Several come and go while the station waits, one of them across the moment the wait would have ended.
        long end = T + 10000;
        for (int slots = 0; slots < ChannelAccess.SlotsWithDetectionOnly; slots++)
        {
            long due = end + ChannelAccess.OrdinaryClear + (slots * (long)ChannelAccess.DetectionLatency);
            foreach (bool across in new[] { false, true })
            {
                var rig = new AccessRig(1);
                rig.Clock.AdvanceTo(T);
                rig.Access.DrawOverride = slots;
                rig.Access.HoldUntil(end);
                long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
                rig.Clock.AdvanceTo(end + 1000);
                rig.Access.Draw.Should().Be(slots);
                rig.Access.DrawOverride = 1 - slots;
                for (int i = 0; i < 3; i++)
                {
                    rig.Clock.AdvanceTo(end + 5000 + (i * 6000));
                    rig.Access.SetPending(true);
                    rig.Access.Draw.Should().Be(slots, "nothing is known to be on the air");
                    rig.Clock.AdvanceTo(end + 7000 + (i * 6000));
                    rig.Access.SetPending(false);
                }

                if (across)
                {
                    rig.Clock.AdvanceTo(due - 3000);
                    rig.Access.SetPending(true);
                    rig.Clock.AdvanceTo(due + 4000);
                    rig.GrantLog.Should().BeEmpty("nothing is sent while a candidate is judged");
                    rig.Access.SetPending(false);
                }

                rig.Clock.AdvanceTo(due + 200000);
                rig.GrantLog.Should().Equal([(id, across ? due + 4000 : due)]);
            }
        }
    }

    [Theory]
    [InlineData(20000)]
    [InlineData(-500)]
    public void A_candidate_that_is_a_burst_makes_every_waiting_request_draw_again_even_if_the_burst_is_already_over(int endsAfterItIsRead)
    {
        long end = T + 10000;
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 1;
        rig.Access.HoldUntil(end);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        rig.Clock.AdvanceTo(end + 5000);
        rig.Access.SetPending(true);
        rig.Access.Draw.Should().Be(1);
        rig.Access.DrawOverride = 0;
        rig.Clock.AdvanceTo(end + 7000);
        long over = end + 7000 + endsAfterItIsRead;
        rig.Access.HoldUntil(over);
        rig.Access.Draw.Should().Be(-1);
        rig.Access.SetPending(false);
        rig.Clock.AdvanceTo(over + 200000);

        rig.GrantLog.Should().Equal([(id, over + ChannelAccess.OrdinaryClear)]);
    }

    [Fact]
    public void Another_cause_that_joins_while_a_candidate_is_judged_makes_every_waiting_request_draw_again()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 1;
        rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);
        rig.Clock.AdvanceTo(T + 1000);
        rig.Access.SetPending(true);
        rig.Clock.AdvanceTo(T + 2000);
        rig.Access.SetCarrierSense(true);
        rig.Access.Draw.Should().Be(-1);
        rig.Access.SetPending(false);
        rig.Clock.AdvanceTo(T + 6000);
        rig.Access.DrawOverride = 0;
        rig.Access.SetCarrierSense(false);
        rig.Clock.AdvanceTo(T + 200000);

        rig.GrantLog.Should().ContainSingle().Which.At.Should().Be(T + 6000 + ChannelAccess.OrdinaryClear);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_was_handed_over_and_not_keyed_is_taken_back_while_a_candidate_is_judged_and_handed_over_again_when_nothing_comes_of_it(bool burst)
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 1;
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        long due = T + ChannelAccess.OrdinaryClear + ChannelAccess.DetectionLatency;
        rig.Clock.AdvanceTo(due + 100);
        rig.GrantedAt(id).Should().Be(due);
        rig.Access.SetPending(true);
        rig.WithdrawLog.Should().Equal([(id, due + 100)]);
        rig.Clock.AdvanceTo(due + 5000);
        if (burst)
        {
            rig.Access.HoldUntil(due + 9000);
        }

        rig.Access.SetPending(false);
        rig.Clock.AdvanceTo(due + 300000);
        rig.GrantedAt(id).Should().Be(burst ? due + 9000 + ChannelAccess.OrdinaryClear + ChannelAccess.DetectionLatency : due + 5000);
    }

    [Fact]
    public void A_station_given_the_turn_keeps_it_through_a_candidate_that_comes_to_nothing_and_loses_it_to_a_burst()
    {
        foreach (bool burst in new[] { false, true })
        {
            var rig = new AccessRig(1);
            rig.Clock.AdvanceTo(T);
            rig.Access.DrawOverride = 1;
            rig.Access.HoldUntil(T + 10000);
            rig.Clock.AdvanceTo(T + 10000);
            rig.Access.GoStraightOn();
            rig.Access.SetPending(true);
            long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
            rig.Clock.AdvanceTo(T + 15000);
            if (burst)
            {
                rig.Access.HoldUntil(T + 14000);
            }

            rig.Access.SetPending(false);
            rig.Clock.AdvanceTo(T + 300000);
            rig.GrantedAt(id).Should().Be(burst ? T + 14000 + ChannelAccess.OrdinaryClear + ChannelAccess.DetectionLatency : T + 15000);
        }
    }

    [Fact]
    public void With_a_carrier_indication_supplied_and_clear_a_candidate_waiting_to_be_judged_holds_nothing()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetExternal(false);
        rig.Access.SetPending(true);
        rig.Clock.AdvanceTo(T + 30000);
        rig.Access.SetPending(false);

        rig.BusyLog.Should().BeEmpty("the radio says nothing is on the air");
    }

    [Fact]
    public void When_the_indication_is_taken_away_a_candidate_waiting_holds_the_channel_again()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetExternal(false);
        rig.Access.SetPending(true);
        rig.Clock.AdvanceTo(T + 10000);
        rig.Access.SetExternal(null);
        rig.Clock.AdvanceTo(T + 30000);
        rig.Access.SetPending(false);

        rig.BusyLog.Should().Equal([(T + 10000, true), (T + 30000, false)]);
    }

    [Fact]
    public void With_a_carrier_indication_an_identification_waiting_for_its_result_still_holds_the_channel()
    {
        // Between the identification burst and its Morse the carrier can drop for longer than the indication's hold: the burst's result (whether a tail follows) is what the station waits for.
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.SetExternal(false);
        rig.Access.SetUndecided(true);
        rig.Clock.AdvanceTo(T + 30000);
        rig.Access.SetUndecided(false);

        rig.BusyLog.Should().Equal([(T, true), (T + 30000, false)]);
    }

    [Fact]
    public void The_stations_own_transmission_is_busy_from_the_grant_to_the_end_and_a_tail_after()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;
        rig.GrantedAt(id).Should().Be(T, "the channel has been clear for longer than the first slot");
        rig.Clock.AdvanceTo(T + 700);
        rig.Access.Started(rig.Access.Active!, T + 700, false);
        rig.Clock.AdvanceTo(T + 10000);
        rig.Access.Ended(rig.Access.Active!, T + 10000);
        rig.Clock.AdvanceTo(T + 20000);

        rig.BusyLog.Should().Equal([(T, true), (T + 10000 + ChannelAccess.OwnTail, false)]);
    }

    [Fact]
    public void The_union_changes_only_when_every_cause_has_let_go()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T + 10000);
        rig.Clock.AdvanceTo(T + 5000);
        rig.Access.SetExternal(true);
        rig.Clock.AdvanceTo(T + 9000);
        rig.Access.SetExternal(false);
        rig.Clock.AdvanceTo(T + 12000);
        rig.Access.SetPending(true);
        rig.Clock.AdvanceTo(T + 13000);
        rig.Access.SetPending(false);
        rig.Clock.AdvanceTo(T + 20000);

        rig.BusyLog.Should().Equal([(T, true), (T + 9000 + 4800, false)]);
    }

    [Fact]
    public void Nothing_is_sent_in_the_first_five_seconds()
    {
        var rig = new AccessRig(1);
        long a = rig.Access.Enqueue(Burst(), TransmitClass.Report).Id;
        rig.Clock.AdvanceTo(T);

        rig.GrantedAt(a).Should().Be(ChannelAccess.StartUpListen + ChannelAccess.FirstSlotClear);
    }

    [Fact]
    public void A_report_and_an_expedited_datagram_go_50_ms_after_a_burst_ends_and_ordinary_traffic_at_the_first_slot_time_plus_its_drawn_slots()
    {
        for (int seed = 1; seed <= 40; seed++)
        {
            foreach (bool external in new[] { false, true })
            {
                long end = T + 100000;
                var rig = new AccessRig(seed, external);
                rig.Clock.AdvanceTo(T);
                rig.Access.HoldUntil(end);
                long report = rig.Access.Enqueue(Burst(), TransmitClass.Report).Id;
                rig.Clock.AdvanceTo(end + 5000);
                rig.GrantedAt(report).Should().Be(end + 2400, $"seed {seed}");

                var rig2 = new AccessRig(seed, external);
                rig2.Clock.AdvanceTo(T);
                rig2.Access.HoldUntil(end);
                long expedited = rig2.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;
                rig2.Clock.AdvanceTo(end + 5000);
                rig2.GrantedAt(expedited).Should().Be(end + 2400, $"seed {seed}");

                var rig3 = new AccessRig(seed, external);
                rig3.Clock.AdvanceTo(T);
                rig3.Access.HoldUntil(end);
                long ordinary = rig3.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
                rig3.Clock.AdvanceTo(end + 200000);
                int slots = new Random(seed).Next(external ? 4 : 2);
                int slot = external ? 4800 : ChannelAccess.DetectionLatency;
                rig3.GrantedAt(ordinary).Should().Be(end + 38400 + (slots * slot), $"seed {seed} external {external}");
            }
        }
    }

    [Fact]
    public void The_detection_latency_comes_from_the_detectors_sizes()
    {
        // The 1.5 kHz opening: 4224 of lead, the header read's 21120 (over its reference of 6 symbols and one more, 14784), and the allowance for the next frame, 20097 (the step of the frames up to 0.8.2, longer than today's).
        ChannelAccess.DetectionLatency.Should().Be(4224 + 21120 + 20097);
        ChannelAccess.DetectorStepAllowance.Should().Be(20097);
        StreamingBurstDetector.Hop.Should().BeLessThan(ChannelAccess.DetectorStepAllowance);
        new AccessRig(1).Access.NoticeSamples.Should().Be(45441);
        new AccessRig(1, true).Access.NoticeSamples.Should().Be(4800);
    }

    [Fact]
    public void A_learned_lead_in_never_outgrows_the_slots_detection_allowance()
    {
        (Station.LeadMaxSamples - BurstRenderer.DefaultLeadSamples)
            .Should().BeLessThanOrEqualTo(ChannelAccess.DetectorStepAllowance - StreamingBurstDetector.Hop, "a third station relying on detection alone must hear a burst with the longest learned lead-in before it leaves its slot");
    }

    [Fact]
    public void A_report_made_after_a_long_quiet_goes_at_once_and_ordinary_traffic_waits_its_draw_from_then()
    {
        var rig = new AccessRig(3);
        rig.Clock.AdvanceTo(T);
        long report = rig.Access.Enqueue(Burst(), TransmitClass.Report).Id;

        rig.GrantedAt(report).Should().Be(T, "the channel has been clear far longer than the first slot time");

        // Changed deliberately with packet-net/pdn-soundmodem#899: an ordinary request no longer goes at once on a channel that has not been busy. Its draw is made for this request and
        // counted from when it became ready, so the station waits a random number of slots after deciding to send.
        var rig2 = new AccessRig(3);
        rig2.Clock.AdvanceTo(T);
        long ordinary = rig2.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        rig2.Clock.AdvanceTo(T + 200000);
        int slots = new Random(3).Next(2);
        rig2.GrantedAt(ordinary).Should().Be(T + ChannelAccess.OrdinaryClear + (slots * ChannelAccess.DetectionLatency), "the wait is counted from the request being ready, not from the channel's last busy sample");
    }

    [Fact]
    public void A_request_granted_and_not_started_is_withdrawn_when_a_burst_turns_up_and_granted_again_later()
    {
        var rig = new AccessRig(5, true);
        rig.Clock.AdvanceTo(T);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        long granted = T + ChannelAccess.OrdinaryClear + (new Random(5).Next(4) * 4800);
        rig.Clock.AdvanceTo(granted);
        rig.GrantedAt(id).Should().Be(granted);
        rig.Access.Active!.State.Should().Be(ChannelAccess.RequestState.Granted);

        rig.Access.HoldUntil(granted + 60000);

        rig.WithdrawLog.Should().Equal([(id, granted)]);
        rig.Access.Active.Should().BeNull();
        rig.Access.WaitingCount.Should().Be(1);
        rig.Events.Select(e => e.Stage).Should().Equal(AccessStage.Granted, AccessStage.Withdrawn);

        rig.Clock.AdvanceTo(granted + 400000);
        var draws = new Random(5);
        draws.Next(4);
        int slots = draws.Next(4);
        rig.GrantLog.Should().HaveCount(2);
        rig.GrantLog[1].At.Should().Be(granted + 60000 + 38400 + (slots * 4800), "a fresh draw: the first draw was made at the start, the second after the burst");
        rig.BusyLog.Select(b => b.Busy).Should().Equal(true, false, true);
    }

    [Fact]
    public void A_request_that_started_after_it_was_withdrawn_is_on_air_and_not_queued()
    {
        var rig = new AccessRig(5, true);
        rig.Clock.AdvanceTo(T);
        ChannelAccess.Request request = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);
        rig.Clock.AdvanceTo(T + 1000);
        rig.Access.HoldUntil(T + 60000);
        request.State.Should().Be(ChannelAccess.RequestState.Waiting);

        rig.Access.Started(request, T + 900, late: true);

        rig.Access.WaitingCount.Should().Be(0);
        rig.Access.Active.Should().BeSameAs(request);
        request.State.Should().Be(ChannelAccess.RequestState.Started);
    }

    [Fact]
    public void The_stations_own_grant_does_not_withdraw_itself()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.Enqueue(Burst(), TransmitClass.Expedited);
        rig.Clock.AdvanceTo(T + 100000);

        rig.WithdrawLog.Should().BeEmpty();
        rig.Access.Active!.State.Should().Be(ChannelAccess.RequestState.Granted);
    }

    [Fact]
    public void Requests_go_in_order_of_class_then_arrival()
    {
        var rig = new AccessRig(1, true);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T + 50000);
        long o1 = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        long o2 = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        long e1 = rig.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;
        long r1 = rig.Access.Enqueue(Burst(), TransmitClass.Report).Id;
        long e2 = rig.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;

        var order = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            while (rig.Access.Active is null)
            {
                rig.Clock.AdvanceTo(rig.Clock.Now + 100);
            }

            order.Add(rig.Access.Active.Id);
            rig.PlayActive(3000);
        }

        order.Should().Equal(r1, e1, e2, o1, o2);
    }

    [Fact]
    public void The_next_request_waits_from_the_end_of_the_last_one_and_its_tail()
    {
        var rig = new AccessRig(1, true);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T + 50000);
        long a = rig.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;
        long b = rig.Access.Enqueue(Burst(), TransmitClass.Expedited).Id;
        rig.Clock.AdvanceTo(T + 50000 + 2400);
        rig.GrantedAt(a).Should().Be(T + 52400);
        rig.PlayActive(3000);
        rig.Clock.AdvanceTo(T + 200000);

        rig.GrantedAt(b).Should().Be(T + 52400 + 3000 + 4800 + 2400);
    }

    [Fact]
    public void After_a_lone_report_the_station_it_was_for_has_the_reply_turn()
    {
        // A report ends at R and the station that sent it reserved the turn for the station it was for. With a carrier indication the turn runs the answer window plus the notice time, and ordinary and expedited traffic both wait it out.
        long reportEnd = T + 10000;
        long release = reportEnd + ChannelAccess.AnswerWindow + ChannelAccess.ExternalNotice;
        foreach (TransmitClass kind in new[] { TransmitClass.Ordinary, TransmitClass.Expedited })
        {
            var rig = new AccessRig(1, true);
            rig.Access.DrawOverride = 0;
            rig.Clock.AdvanceTo(T);
            rig.Access.HoldUntil(reportEnd);
            rig.Access.ReserveReply(2, reportEnd);
            long id = rig.Access.Enqueue(Burst(), kind).Id;
            rig.Clock.AdvanceTo(release - 1);
            rig.GrantLog.Should().BeEmpty($"a {kind} request waits for the turn");
            rig.Clock.AdvanceTo(release);
            rig.GrantedAt(id).Should().Be(release);
        }
    }

    [Fact]
    public void A_reply_turn_that_arrives_after_an_ordinary_grant_takes_the_grant_back()
    {
        var rig = new AccessRig(1, true);
        rig.Clock.AdvanceTo(T);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        var draws = new Random(1);
        long granted = T + ChannelAccess.OrdinaryClear + draws.Next(4) * ChannelAccess.ExternalNotice;
        rig.Clock.AdvanceTo(granted);
        rig.GrantedAt(id).Should().Be(granted);
        rig.Access.ReserveReply(2, granted + 5000);
        rig.Access.Update();

        rig.WithdrawLog.Should().Equal([(id, granted)]);
        rig.Clock.AdvanceTo(granted + 100000);
        rig.GrantLog[1].At.Should().Be(
            granted + 5000 + ChannelAccess.AnswerWindow + ChannelAccess.ExternalNotice + (draws.Next(4) * ChannelAccess.ExternalNotice),
            "the turn is waited out first and the fresh draw starts at its end");
    }

    [Fact]
    public void Switching_to_a_carrier_indication_mid_wait_shortens_the_slot_and_keeps_the_draw()
    {
        // Draws 1 of 2 slots without an indication, so the wait is 0.8 s plus one long slot; the indication appears half way through the long slot.
        int seed = Enumerable.Range(1, 100).First(s => new Random(s).Next(2) == 1);
        long end = T + 10000;
        var rig = new AccessRig(seed);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(end);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        rig.Clock.AdvanceTo(end + 38400 + 1000);
        rig.Access.Draw.Should().Be(1);
        rig.GrantLog.Should().BeEmpty();

        // The indication is supplied (and clear): the slot is now 4800, so the wait is 0.8 s plus 4800 and the request goes at once if that has passed, or then.
        rig.Access.SetExternal(false);
        rig.Clock.AdvanceTo(end + 200000);
        rig.GrantedAt(id).Should().Be(end + 38400 + 4800, "the same draw, the new slot: 38400 + 4800 is later than the call at 38400 + 1000, so the timer was moved and fired exactly there");
    }

    [Fact]
    public void Switching_to_a_carrier_indication_after_the_slot_has_passed_grants_at_once()
    {
        int seed = Enumerable.Range(1, 100).First(s => new Random(s).Next(2) == 1);
        long end = T + 10000;
        var rig = new AccessRig(seed);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(end);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        rig.Clock.AdvanceTo(end + 38400 + 20000);
        rig.GrantLog.Should().BeEmpty();

        rig.Access.SetExternal(false);

        rig.GrantedAt(id).Should().Be(end + 38400 + 20000, "38400 + 4800 has already passed: it goes at the call");
    }

    [Fact]
    public void An_indication_that_goes_busy_mid_wait_starts_the_wait_again_with_a_fresh_draw_after_its_100_ms()
    {
        long end = T + 10000;
        var rig = new AccessRig(9, true);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(end);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        var draws = new Random(9);
        int first = draws.Next(4);
        rig.Clock.AdvanceTo(end + 20000);
        rig.Access.Draw.Should().Be(first);
        rig.Access.SetExternal(true);
        rig.Clock.AdvanceTo(end + 30000);
        rig.Access.SetExternal(false);
        rig.Clock.AdvanceTo(end + 500000);

        int second = draws.Next(4);
        rig.GrantedAt(id).Should().Be(end + 30000 + 4800 + 38400 + (second * 4800));
    }

    [Fact]
    public void One_seed_gives_one_run_and_another_seed_another()
    {
        static List<long> Run(int seed)
        {
            var rig = new AccessRig(seed);
            var grants = new List<long>();
            rig.Clock.AdvanceTo(T);
            for (int i = 0; i < 60; i++)
            {
                rig.Access.HoldUntil(rig.Clock.Now + 20000);
                long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
                while (rig.Access.Active is null)
                {
                    rig.Clock.AdvanceTo(rig.Clock.Now + 1000);
                }

                grants.Add(rig.GrantedAt(id));
                rig.PlayActive(5000);
            }

            return grants;
        }

        Run(7).Should().Equal(Run(7));
        Run(7).Should().NotEqual(Run(8));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public void Over_many_draws_the_slot_counts_are_uniform_over_the_window(bool external, int window)
    {
        var rig = new AccessRig(12345, external);
        var counts = new int[window];
        rig.Clock.AdvanceTo(T);
        int slot = rig.Access.NoticeSamples;
        const int draws = 4000;
        for (int i = 0; i < draws; i++)
        {
            long end = rig.Clock.Now + 20000;
            rig.Access.HoldUntil(end);
            long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
            while (rig.Access.Active is null)
            {
                rig.Clock.AdvanceTo(rig.Clock.Now + 1000);
            }

            long at = rig.GrantedAt(id);
            ((at - end - 38400) % slot).Should().Be(0);
            counts[(int)((at - end - 38400) / slot)]++;
            rig.PlayActive(2000);
        }

        counts.Sum().Should().Be(draws);
        foreach (int count in counts)
        {
            // Expected draws / window; five standard deviations of a binomial is under 150 here.
            count.Should().BeInRange((draws / window) - 150, (draws / window) + 150);
        }
    }

    [Fact]
    public void The_single_delay_variant_is_the_designs_original_wait()
    {
        long end = T + 10000;
        var rig = new AccessRig(4) { Access = { Mode = AccessMode.SingleDelay } };
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(end);
        long id = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary).Id;
        rig.Clock.AdvanceTo(end + 200000);

        rig.GrantedAt(id).Should().Be(end + 38400 + new Random(4).Next(19201));
    }

    [Fact]
    public void Steady_state_timers_are_few()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.HoldUntil(T + 100000);
        rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);
        for (int i = 0; i < 100; i++)
        {
            rig.Access.HoldUntil(T + 100000 + i);
            rig.Access.SetPending(i % 2 == 0);
        }

        rig.Clock.Timers.Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public void A_request_is_granted_no_earlier_than_its_not_before_sample_and_the_timer_is_set_there()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 0;
        rig.Access.GoStraightOn();
        long notBefore = T + 5000;
        rig.Access.NotBefore = _ => notBefore;
        var request = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);

        rig.GrantLog.Should().BeEmpty("the rules would have granted it at once");
        rig.Clock.Timers.Should().Be(1);
        rig.Clock.AdvanceTo(notBefore - 1);
        rig.GrantLog.Should().BeEmpty();
        rig.Clock.AdvanceTo(notBefore);
        rig.GrantedAt(request.Id).Should().Be(notBefore);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(T - 1)]
    public void A_not_before_of_zero_or_in_the_past_changes_nothing(long notBefore)
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(T);
        rig.Access.DrawOverride = 0;
        rig.Access.GoStraightOn();
        rig.Access.NotBefore = _ => notBefore;
        var request = rig.Access.Enqueue(Burst(), TransmitClass.Ordinary);

        rig.GrantedAt(request.Id).Should().Be(T);
    }
}
