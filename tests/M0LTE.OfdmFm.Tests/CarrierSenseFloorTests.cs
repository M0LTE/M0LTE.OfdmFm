using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The carrier sense's hiss floor (M0LTE.OfdmFm#169): it is taken whatever the station did first, it follows the receiver's level both ways, and it does not follow a carrier. One station on a
/// <see cref="ScriptedReceiver"/>; every time is a sample count. The eight-seed figures are <see cref="CarrierSenseFloorBench"/>'s, in <c>docs/carrier-sense-floor.md</c>.
/// </summary>
public class CarrierSenseFloorTests
{
    private const long Second = ScriptedReceiver.Second;

    private static FloorRun Rig(int seed) => new(seed, new ScriptedReceiver(seed));

    private static double Error(FloorRun run) => run.Station.CarrierSenseFloorDb - run.Receiver.TrueFloorDb(run.Clock - 1);

    [Fact]
    public void The_floor_sits_at_the_hiss_and_does_not_creep()
    {
        FloorRun run = Rig(1);
        run.Run(12 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue("5 s of hiss is a floor");
        Error(run).Should().BeInRange(-0.3, 0.3, "the floor is the hiss's mean");
        run.Run(180 * Second);
        Error(run).Should().BeInRange(-0.3, 0.3, "three minutes on, it has not crept up");
        run.QuietBlocks.Should().Be(0, "plain hiss never reads as a carrier");
    }

    [Theory]
    [InlineData(-3.0)]
    [InlineData(-6.0)]
    [InlineData(-12.0)]
    public void A_receive_level_turned_down_is_followed(double db)
    {
        FloorRun run = Rig(2);
        run.Priority = SendPriority.Expedited;
        run.Receiver.GainSteps.Add((20 * Second, Math.Pow(10, db / 20)));
        run.Sends.Add(30 * Second);
        run.Run(20 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue();

        run.Run(28 * Second);
        Error(run).Should().BeInRange(-1, 1, "five steady seconds at the lower level, and the 1.4 s left for a burst found late, bring the floor down");
        run.Station.CarrierSenseReady.Should().BeTrue();
        run.QuietBlocks.Should().Be(0, "the level falling by less than 20 dB is not a carrier");

        // The station transmits at the new level and trusts the sense again half a second after: the fault was that it never did.
        run.Run(31 * Second);
        run.Transmissions.Should().NotBeEmpty("an expedited datagram on a clear channel goes at once");
        long ended = run.Transmissions[0].End;
        run.Run(ended + Second);
        run.Station.CarrierSenseReady.Should().BeTrue("the band is back at the floor after the station's own transmission");

        // And a carrier is still heard.
        run.Receiver.Carriers.Add(new ScriptedCarrier(ended + Second, ended + (3 * Second), 40));
        run.Run(ended + (2 * Second));
        run.Station.CarrierSenseQuiet.Should().BeTrue("a carrier quiets the hiss at the new level as it did at the old");
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(6.0)]
    [InlineData(12.0)]
    public void A_receive_level_turned_up_is_followed(double db)
    {
        FloorRun run = Rig(3);
        run.Receiver.GainSteps.Add((20 * Second, Math.Pow(10, db / 20)));
        run.Run(25 * Second);
        Error(run).Should().BeInRange(-1, 1, "two steady seconds at the higher level, and the 1.4 s left for a burst found late, bring the floor up");
        run.Station.CarrierSenseReady.Should().BeTrue();
        run.QuietBlocks.Should().Be(0);

        // A carrier that quiets by 25 dB is 13 dB below the old floor at +12 dB: it is heard only because the floor came up.
        run.Receiver.Carriers.Add(new ScriptedCarrier(26 * Second, 28 * Second, 25));
        run.Run(27 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue("the floor is the hiss at the new level");
    }

    [Fact]
    public void A_level_turned_down_as_the_station_transmits_is_followed()
    {
        // The level falls 6 dB while the station is keyed. Before, the half second of the band back at the floor less 10 dB never completed, and the sense stayed off until a restart.
        FloorRun run = Rig(4);
        run.Priority = SendPriority.Expedited;
        run.Sends.Add(20 * Second);
        run.Run(20 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue();
        run.Run(21 * Second);
        run.Transmissions.Should().NotBeEmpty("an expedited datagram on a clear channel goes at once");
        long ended = run.Transmissions[0].End;
        ended.Should().BeGreaterThan(run.Clock, "the station is still keyed");
        run.Receiver.GainSteps.Add((run.Clock, 0.5));

        // The station keeps sending (nobody answers it), so the five seconds of listening come from the gaps between its transmissions.
        run.Run(ended + (20 * Second));
        run.Transmissions.Count.Should().BeGreaterThan(1);
        Error(run).Should().BeInRange(-1, 1, "five steady seconds of listening at the lower level bring the floor down");
        long last = run.Transmissions[^1].End;
        run.Run(Math.Max(run.Clock, last + Second));
        run.Station.CarrierSenseReady.Should().BeTrue("and the wait after each transmission ends again");
    }

    [Fact]
    public void Audio_dropped_in_the_first_second_does_not_stop_a_floor_being_taken()
    {
        FloorRun run = Rig(5);
        run.Drops.Add((1 * Second, 4800));
        run.Run(12 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue("the wait after dropped audio ends with the first steady stretch of hiss; before, it never ended because nothing could be compared with a floor that did not exist");
        Error(run).Should().BeInRange(-0.5, 0.5);
    }

    [Fact]
    public void A_transmission_before_any_clean_hiss_does_not_stop_a_floor_being_taken()
    {
        // A carrier is on the air until 4 s and a datagram is queued at the start: the station's first transmission comes before it has heard two seconds of hiss.
        FloorRun run = Rig(6);
        run.Receiver.Carriers.Add(new ScriptedCarrier(0, 4 * Second, 40));
        run.Sends.Add(0);
        run.Run(14 * Second);
        run.Transmissions.Should().NotBeEmpty();
        run.Transmissions[0].Start.Should().BeLessThan(8 * Second, "the transmission came before a floor could be trusted");
        run.Station.CarrierSenseFloorDb.Should().NotBe(double.NegativeInfinity, "the hiss after the transmission is a floor");
        Error(run).Should().BeInRange(-0.5, 0.5);
        run.Run(60 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue("and it is trusted");
    }

    [Fact]
    public void A_squelch_opened_after_the_first_transmission_gives_a_floor()
    {
        FloorRun run = Rig(7);
        run.Receiver.SquelchSteps.Add((0, true));
        run.Receiver.SquelchSteps.Add((20 * Second, false));
        run.Sends.Add(0);
        run.Run(20 * Second);
        run.Transmissions.Should().NotBeEmpty();
        run.Station.CarrierSenseReady.Should().BeFalse("silence is no floor");
        run.Run(60 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue("the hiss since the squelch opened is a floor, whatever the station sent before");
        Error(run).Should().BeInRange(-0.5, 0.5);
    }

    [Fact]
    public void A_weak_carrier_shorter_than_five_seconds_does_not_move_the_floor()
    {
        FloorRun run = Rig(8);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, (24 * Second) + 24000, 10, null, FmShaped: false));
        run.Run(20 * Second);
        double before = run.Station.CarrierSenseFloorDb;
        for (long at = 20 * Second; at <= 34 * Second; at += Second / 2)
        {
            run.Run(at);
            run.Station.CarrierSenseFloorDb.Should().BeInRange(before - 0.3, before + 0.3, $"at {at / (double)Second:0.0} s: a carrier that quiets by 10 dB for 4.5 s is not the receive level turned down");
        }
    }

    [Fact]
    public void A_carrier_that_quiets_fully_is_never_followed()
    {
        FloorRun run = Rig(9);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 50 * Second, 40));
        run.Run(20 * Second);
        double before = run.Station.CarrierSenseFloorDb;
        for (long at = 21 * Second; at <= 50 * Second; at += Second)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / Second} s: the carrier is on");
            run.Station.CarrierSenseFloorDb.Should().BeInRange(before - 0.3, before + 0.3, "a carrier is not the floor");
        }

        run.Run(52 * Second);
        run.Station.CarrierSenseQuiet.Should().BeFalse("the carrier has gone");
    }

    [Fact]
    public void A_steady_weak_carrier_longer_than_five_seconds_is_taken_for_the_level_turned_down_until_the_hiss_returns()
    {
        // The trade the estimator makes, stated as a test: a carrier with nothing on it, quieting by 12 dB and steady for 20 s, cannot be told from the receive level turned down 12 dB.
        FloorRun run = Rig(10);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 40 * Second, 12, null, FmShaped: false));
        run.Run(20 * Second);
        double hiss = run.Station.CarrierSenseFloorDb;
        run.Run(25 * Second);
        run.Station.CarrierSenseFloorDb.Should().BeInRange(hiss - 0.3, hiss + 0.3, "not within five seconds");
        run.Run(39 * Second);
        run.Station.CarrierSenseFloorDb.Should().BeInRange(hiss - 13, hiss - 11, "it is followed");
        run.Run(44 * Second);
        run.Station.CarrierSenseFloorDb.Should().BeInRange(hiss - 0.3, hiss + 0.3, "and the floor is back 3.4 s after the hiss is");
        run.QuietBlocks.Should().Be(0, "a carrier that quiets by less than 20 dB never held the channel");
    }

    [Fact]
    public void A_carrier_that_grows_out_of_a_weak_one_is_heard_and_ends_with_the_hiss()
    {
        // The weak carrier has been taken for the level turned down when it deepens to 28 dB, 16 dB under the floor: the level the floor came down from is what it is heard against.
        FloorRun run = Rig(19);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 40 * Second, 12, null, FmShaped: false));
        run.Receiver.Carriers.Add(new ScriptedCarrier(40 * Second, 45 * Second, 28, null, FmShaped: false));
        run.Run(40 * Second);
        run.QuietBlocks.Should().Be(0);
        for (long at = (40 * Second) + 4800; at <= 45 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: a carrier 28 dB deep");
        }

        run.Run((45 * Second) + 9600);
        run.Station.CarrierSenseQuiet.Should().BeFalse("the hiss is back, 12 dB over the floor: that is not a carrier's signal");
    }

    [Fact]
    public void A_carrier_whose_signal_fills_the_audio_band_as_the_hiss_does_holds_the_channel()
    {
        // Loud wide data has the hiss's own share at the top of the band. With no lower floor for the hiss to have come back above, it is a carrier's signal.
        FloorRun run = Rig(20);
        var wide = new float[4 * (int)Second];
        new OpenReceiverNoise(20, 9000, wide.Length).AddTo(wide, 0.25);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 24 * Second, 40, i => i < (20 * Second) + 9600 ? 0 : wide[(int)(i - (20 * Second))]));
        for (long at = (20 * Second) + 4800; at <= 24 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: the carrier is on");
        }

        run.Run((24 * Second) + 9600);
        run.Station.CarrierSenseQuiet.Should().BeFalse("the carrier has gone");
    }

    [Fact]
    public void A_level_that_falls_by_20_dB_or_more_is_read_afresh_at_the_bound()
    {
        FloorRun run = Rig(11);
        var trace = new List<string>();
        run.Station.TraceLevel = TraceLevel.Detail;
        run.Station.Trace += e => trace.Add(e.Text);
        // A hot receiver (hiss 12 dB over the bench's) turned down 22 dB: its hiss is still a usable floor afterwards.
        run.Receiver.GainSteps.Add((0, 4.0));
        run.Receiver.GainSteps.Add((20 * Second, 4.0 * Math.Pow(10, -22 / 20.0)));
        run.Run(79 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue("a fall of 22 dB reads as a carrier, and holds for the 60 s a quieting may");
        run.Run(90 * Second);
        run.Station.CarrierSenseQuiet.Should().BeFalse();
        run.Station.CarrierSenseReady.Should().BeTrue("at the bound the floor is given up and read afresh from the hiss that is there");
        Error(run).Should().BeInRange(-0.5, 0.5);
        trace.Should().ContainInOrder("Stopped holding for a carrier: quiet for 60 s", "No hiss floor: the top of the band is too quiet");
        trace.Last(t => t.StartsWith("Hiss floor", StringComparison.Ordinal)).Should().StartWith("Hiss floor -4", "the new floor is said");
    }

    [Fact]
    public void A_level_that_falls_by_20_dB_or_more_as_the_station_transmits_is_read_afresh_at_the_bound()
    {
        // Before, the sense was waiting after the station's own transmission, the band never came back to the old floor, and the wait never ended. Now the fall reads as a carrier as soon as the mute ends.
        FloorRun run = Rig(15);
        run.Priority = SendPriority.Expedited;
        run.Receiver.GainSteps.Add((0, 4.0));
        run.Sends.Add(20 * Second);
        run.Run(21 * Second);
        run.Transmissions.Should().NotBeEmpty();
        long ended = run.Transmissions[0].End;
        ended.Should().BeGreaterThan(run.Clock, "the station is still keyed");
        run.Receiver.GainSteps.Add((run.Clock, 4.0 * Math.Pow(10, -22 / 20.0)));

        run.Run(ended + (30 * Second));
        run.Station.CarrierSenseQuiet.Should().BeTrue("22 dB down could be a carrier, and holds for the 60 s a quieting may");
        run.Run(ended + (70 * Second));
        run.Station.CarrierSenseQuiet.Should().BeFalse();
        Error(run).Should().BeInRange(-1, 1, "at the bound the floor is read afresh from the hiss that is there");
        long last = run.Transmissions[^1].End;
        run.Run(Math.Max(run.Clock, last + Second));
        run.Station.CarrierSenseReady.Should().BeTrue();
    }

    [Fact]
    public void Hiss_the_floor_will_not_come_down_to_is_the_floor_after_a_minute()
    {
        // The level falls 6 dB and then wobbles by 2 dB every second: two seconds of it are steady to 3 dB, five seconds are not steady to 1.5 dB, so the floor does not come down to it by the ordinary rule.
        FloorRun run = Rig(18);
        for (int k = 0; k < 200; k++)
        {
            run.Receiver.GainSteps.Add(((20 + k) * Second, 0.5 * Math.Pow(10, (k % 2 == 0 ? 1.0 : -1.0) / 20)));
        }

        run.Run(60 * Second);
        (run.Station.CarrierSenseFloorDb - run.Receiver.TrueFloorDb(0)).Should().BeInRange(-0.5, 0.5, "40 s on, the floor is still where it was");
        run.Run(90 * Second);
        (run.Station.CarrierSenseFloorDb - run.Receiver.TrueFloorDb(0)).Should().BeInRange(-7.5, -4.5, "a minute of hiss at the lower level, with none at the old one, makes it the floor");
        run.Station.CarrierSenseReady.Should().BeTrue();
        run.QuietBlocks.Should().Be(0);
    }

    [Fact]
    public void A_closed_squelch_is_a_clear_channel_and_what_opens_it_is_heard()
    {
        FloorRun run = Rig(12);
        run.Receiver.SquelchSteps.Add((20 * Second, true));
        run.Receiver.SquelchSteps.Add((50 * Second, false));
        Func<long, double> afsk = ScriptedSignals.From(ScriptedSignals.Afsk(12, 5 * 48000, 0.4));
        run.Receiver.Carriers.Add(new ScriptedCarrier(30 * Second, 32 * Second, 40, afsk));
        run.Run(20 * Second);
        double before = run.Station.CarrierSenseFloorDb;

        run.Run(30 * Second);
        run.QuietBlocks.Should().Be(0, "silence is a closed squelch, not a carrier");
        run.Station.CarrierSenseFloorDb.Should().BeInRange(before - 0.3, before + 0.3, "the floor is kept while the squelch is closed");

        run.Run(31 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue("a signal that opens the squelch is a carrier");
        run.Run((32 * Second) + 4800);
        long heard = run.QuietBlocks;
        run.Run(50 * Second);
        (run.QuietBlocks - heard).Should().BeLessThan(20, "the squelch's tail of hiss ends the carrier, and the silence after it holds nothing");

        run.Run(60 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue("the squelch is open again");
        run.Station.CarrierSenseQuiet.Should().BeFalse();
        Error(run).Should().BeInRange(-0.5, 0.5);
    }

    [Fact]
    public void A_carrier_already_on_when_the_station_unkeys_holds_the_channel()
    {
        FloorRun run = Rig(16);
        run.Priority = SendPriority.Expedited;
        run.Sends.Add(20 * Second);
        run.Run(21 * Second);
        run.Transmissions.Should().NotBeEmpty();
        long ended = run.Transmissions[0].End;
        ended.Should().BeGreaterThan(run.Clock, "the station is still keyed");

        // Another station keys up while this one is transmitting and stays on for 4 s after.
        run.Receiver.Carriers.Add(new ScriptedCarrier(run.Clock, ended + (4 * Second), 40));
        run.Run(ended + 9600);
        run.Station.CarrierSenseQuiet.Should().BeTrue("the band is 40 dB under the floor 100 ms after the mute ends: a carrier, though no hiss came back first");
        run.Run(ended + (3 * Second));
        run.Station.CarrierSenseQuiet.Should().BeTrue();
        run.Transmissions.Should().ContainSingle("nothing more was sent over it");
        run.Run(ended + (4 * Second) + 4800);
        run.Station.CarrierSenseQuiet.Should().BeFalse("the carrier has gone");
    }

    [Fact]
    public void A_signal_that_opens_the_squelch_after_more_than_a_minute_of_silence_is_heard()
    {
        FloorRun run = Rig(21);
        run.Receiver.SquelchSteps.Add((20 * Second, true));
        run.Receiver.Carriers.Add(new ScriptedCarrier(100 * Second, 104 * Second, 40, ScriptedSignals.From(ScriptedSignals.Afsk(21, 5 * 48000, 0.4))));
        run.Run((100 * Second) + 9600);
        run.Station.CarrierSenseQuiet.Should().BeTrue("a signal opened the squelch");
        run.Run(104 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue("and it is still on: the silence before it is no part of its minute");
        run.Station.CarrierSenseReady.Should().BeTrue("the floor is kept through the silence");
    }

    [Fact]
    public void The_hiss_back_for_a_second_after_a_carrier_longer_than_the_bound_is_the_floor_again()
    {
        FloorRun run = Rig(22);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 110 * Second, 40));
        run.Receiver.Carriers.Add(new ScriptedCarrier(113 * Second, 130 * Second, 40));
        run.Run(100 * Second);
        run.Station.CarrierSenseReady.Should().BeFalse("the bound gave the floor up");
        run.Run((111 * Second) + 9600);
        run.Station.CarrierSenseReady.Should().BeTrue();
        Error(run).Should().BeInRange(-0.7, 0.7);
        run.Run(114 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue("the next over is heard");
    }

    [Fact]
    public void A_band_between_the_quiet_level_and_the_end_of_a_quieting_does_not_flap()
    {
        FloorRun run = Rig(23);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 40 * Second, 12, null, FmShaped: false));
        run.Receiver.Carriers.Add(new ScriptedCarrier(40 * Second, 60 * Second, 21, null, FmShaped: false));
        run.Run(40 * Second);
        int before = run.BusyChanges.Count;
        run.Run(60 * Second);
        (run.BusyChanges.Count - before).Should().BeLessThan(20, "a carrier 9 dB under a floor that has come down is on or it is not");
    }

    [Fact]
    public void Zeros_in_the_middle_of_a_carrier_do_not_clear_the_channel()
    {
        FloorRun run = Rig(24);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 30 * Second, 40));
        run.Receiver.Zeros.Add((22 * Second, (22 * Second) + 14400));
        run.Receiver.SquelchSteps.Add((30 * Second, true));
        run.Receiver.SquelchTail = 0;
        for (long at = (20 * Second) + 4800; at <= 30 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: the carrier is on, though the host gave 0.3 s of zeros");
        }

        run.Run((32 * Second) + 4800);
        run.Station.CarrierSenseQuiet.Should().BeFalse("two seconds of silence is a squelch that closed");
        run.Station.CarrierSenseReady.Should().BeTrue();
    }

    [Fact]
    public void A_level_turned_up_during_a_carrier_does_not_hold_the_channel_after_it()
    {
        FloorRun run = Rig(25);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 30 * Second, 40));
        run.Receiver.GainSteps.Add((25 * Second, 2.0));
        run.Run(30 * Second);
        run.Station.CarrierSenseQuiet.Should().BeTrue();
        run.Run((45 * Second) + 14400);
        run.Station.CarrierSenseQuiet.Should().BeFalse("fifteen seconds of the hiss, 6 dB louder than it was: longer than any burst");
    }

    [Fact]
    public void Bursts_that_fill_the_audio_band_as_the_hiss_does_are_heard_and_are_not_the_floor()
    {
        FloorRun run = Rig(27);
        var wide = new float[8 * (int)Second];
        new OpenReceiverNoise(27, 9000, wide.Length).AddTo(wide, 0.25);
        for (int k = 0; k < 4; k++)
        {
            long from = (20 + (16 * k)) * Second;
            run.Receiver.Carriers.Add(new ScriptedCarrier(from, from + (8 * Second), 40, i => i < from + 9600 ? 0 : wide[(int)(i - from)]));
        }

        for (int k = 0; k < 4; k++)
        {
            long from = (20 + (16 * k)) * Second;
            for (long at = from + 4800; at <= from + (8 * Second); at += 4800)
            {
                run.Run(at);
                run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: burst {k + 1} is on");
            }

            run.Run(from + (8 * Second) + 9600);
            run.Station.CarrierSenseQuiet.Should().BeFalse("the burst has gone");
            Error(run).Should().BeInRange(-0.5, 0.5);
        }
    }

    [Fact]
    public void A_carrier_that_quiets_to_the_level_the_receiver_was_at_before_is_heard()
    {
        // The receive level goes up 20 dB, and carriers then quiet the band by 22 dB: to within 2 dB of the old hiss.
        FloorRun run = Rig(28);
        run.Receiver.GainSteps.Add((20 * Second, 10.0));
        for (int k = 0; k < 3; k++)
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier((40 + (20 * k)) * Second, (50 + (20 * k)) * Second, 22, null, FmShaped: false));
        }

        for (int k = 0; k < 3; k++)
        {
            for (long at = ((40 + (20 * k)) * Second) + 4800; at <= (50 + (20 * k)) * Second; at += 4800)
            {
                run.Run(at);
                run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: carrier {k + 1} is on");
            }
        }
    }

    [Fact]
    public void A_level_raised_while_the_floor_was_given_up_does_not_hide_a_carrier_at_the_old_level()
    {
        FloorRun run = Rig(29);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 90 * Second, 40));
        run.Receiver.GainSteps.Add((85 * Second, 10.0));
        run.Receiver.Carriers.Add(new ScriptedCarrier(110 * Second, 120 * Second, 22, null, FmShaped: false));
        run.Run(109 * Second);
        run.Station.CarrierSenseReady.Should().BeTrue();
        for (long at = (110 * Second) + 4800; at <= 120 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: the carrier is on");
        }
    }

    [Fact]
    public void A_hot_receiver_started_under_a_station_hears_that_station_later()
    {
        // 15 dB hot, so the carrier's quieted noise is loud enough to be taken for a floor before there is any hiss to compare it with.
        FloorRun run = Rig(30);
        run.Receiver.GainSteps.Add((0, 5.62));
        run.Receiver.Carriers.Add(new ScriptedCarrier(0, 20 * Second, 22, null, FmShaped: false));
        run.Receiver.Carriers.Add(new ScriptedCarrier(40 * Second, 50 * Second, 22, null, FmShaped: false));
        run.Run(39 * Second);
        Error(run).Should().BeInRange(-0.5, 0.5);
        for (long at = (40 * Second) + 4800; at <= 50 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: the station is back");
        }
    }

    [Fact]
    public void A_carrier_that_grows_out_of_a_weak_one_after_two_minutes_is_heard()
    {
        FloorRun run = Rig(31);
        run.Receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 140 * Second, 12, null, FmShaped: false));
        run.Receiver.Carriers.Add(new ScriptedCarrier(140 * Second, 150 * Second, 28, null, FmShaped: false));
        for (long at = (140 * Second) + 4800; at <= 150 * Second; at += 4800)
        {
            run.Run(at);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {at / (double)Second:0.0} s: 28 dB deep");
        }

        run.Run((150 * Second) + 9600);
        run.Station.CarrierSenseQuiet.Should().BeFalse();
    }

    [Fact]
    public void A_tone_at_the_top_of_the_band_is_not_the_floor()
    {
        FloorRun run = Rig(26);
        double amp = Math.Pow(10, (run.Receiver.TrueFloorDb(0) + 22) / 20) * Math.Sqrt(2);
        run.Receiver.Added = i => i >= 20 * Second && i < 40 * Second ? amp * Math.Sin(2 * Math.PI * 12000 * i / 48000.0) : 0;
        run.Run(40 * Second);
        Error(run).Should().BeInRange(-0.5, 0.5);
        run.Run(42 * Second);
        run.Station.CarrierSenseQuiet.Should().BeFalse("the tone has gone, and the hiss it left is the floor");
    }

    [Fact]
    public void A_recorded_carrier_is_heard_as_soon_with_the_receive_level_12_dB_lower()
    {
        // The bench radio's audio is almost still for 30 ms as a carrier arrives. A quarter of the level on a 16-bit card, that is within a step or two of silence, and must still be heard as a carrier.
        static List<long> Starts(int divide)
        {
            string at = Path.Combine(AppContext.BaseDirectory, "Recordings");
            float[] audio = [.. BenchRecording.ReadWav(Path.Combine(at, "noise-1.wav")), .. BenchRecording.ReadWav(Path.Combine(at, "bursts-and-noise.wav"))];
            var station = new Station(new Random(1), runJobsInline: true);
            var starts = new List<long>();
            bool quiet = false;
            var block = new float[96];
            for (int i = 0; i + block.Length <= audio.Length; i += block.Length)
            {
                for (int k = 0; k < block.Length; k++)
                {
                    block[k] = (float)(Math.Round(audio[i + k] * 32768.0 / divide) / 32768.0);
                }

                station.Push(block);
                if (station.CarrierSenseQuiet && !quiet)
                {
                    starts.Add(station.SampleCount);
                }

                quiet = station.CarrierSenseQuiet;
            }

            return starts;
        }

        List<long> full = Starts(1);
        List<long> low = Starts(4);
        full.Should().NotBeEmpty();
        low.Should().HaveCount(full.Count);
        for (int k = 0; k < full.Count; k++)
        {
            (low[k] - full[k]).Should().BeInRange(-480, 720, $"carrier {k + 1}, at {full[k] / (double)Second:0.00} s: heard within 15 ms of when it is at the bench's level");
        }
    }

    [Fact]
    public void A_radio_deaf_after_transmitting_does_not_read_as_a_carrier()
    {
        FloorRun run = Rig(17);
        run.Priority = SendPriority.Expedited;
        run.DeafSamples = 14400;
        run.Sends.Add(20 * Second);
        run.Run(40 * Second);
        run.Transmissions.Should().NotBeEmpty();
        run.QuietBlocks.Should().Be(0, "300 ms of silence after each transmission is the radio, not a carrier");
        run.Run(Math.Max(run.Clock, run.Transmissions[^1].End + Second));
        run.Station.CarrierSenseReady.Should().BeTrue();
    }

    [Fact]
    public void A_floor_that_moves_3_dB_is_said_again()
    {
        FloorRun run = Rig(13);
        var trace = new List<string>();
        run.Station.TraceLevel = TraceLevel.Detail;
        run.Station.Trace += e => trace.Add(e.Text);
        run.Receiver.GainSteps.Add((20 * Second, 0.5));
        run.Run(30 * Second);
        trace.Where(t => t.StartsWith("Hiss floor", StringComparison.Ordinal)).Should().HaveCount(2, "the floor at the start, and the floor 6 dB down");
    }

    [Fact]
    public void A_carrier_that_comes_up_just_after_the_stations_own_transmission_is_heard_and_is_not_the_floor()
    {
        // The other station answers 0.3 s after this one unkeys, with a bare carrier of 8 s, before the sense has had its half second of hiss: it is heard all the same, and it does not become the floor.
        FloorRun run = Rig(14);
        run.Priority = SendPriority.Expedited;
        run.Sends.Add(20 * Second);
        run.Run(20 * Second);
        double before = run.Station.CarrierSenseFloorDb;
        run.Run(21 * Second);
        run.Transmissions.Should().NotBeEmpty();
        long ended = run.Transmissions[0].End;
        run.Receiver.Carriers.Add(new ScriptedCarrier(ended + 14400, ended + 14400 + (8 * Second), 30));
        run.Run(ended + (4 * Second));
        run.Station.CarrierSenseQuiet.Should().BeTrue("a carrier, heard without the wait");
        run.Run(ended + (9 * Second));
        run.Station.CarrierSenseFloorDb.Should().BeInRange(before - 0.3, before + 0.3, "30 dB down is a carrier, not the level turned down");
        run.Run(ended + (14 * Second));
        run.Station.CarrierSenseReady.Should().BeTrue("the hiss came back");
        run.Station.CarrierSenseFloorDb.Should().BeInRange(before - 0.3, before + 0.3);
    }

    [Theory]
    [InlineData(0.45, 0.40, true, 60)]
    [InlineData(0.45, 0.40, false, 60)]
    [InlineData(1.55, 0.50, true, 90)]
    [InlineData(4.05, 0.60, true, 150)]
    public void A_station_that_joins_a_busy_channel_takes_a_floor_from_the_gaps(double over, double gap, bool data, int within)
    {
        // The bench of 25 December 2026: the station has half a second of hiss, then overs with gaps far shorter than the five seconds a floor is trusted over, for as long as it listens.
        FloorRun run = Rig(32);
        Func<long, double>? carried = data ? ScriptedSignals.From(ScriptedSignals.Afsk(32, 10 * (int)Second, 0.25)) : null;
        List<ScriptedCarrier> overs = Overs(run, over, gap, carried, within + 20);
        run.Run(within * Second);
        run.Station.CarrierSenseReady.Should().BeTrue($"{within} s of traffic has more than five seconds of hiss in its gaps");
        Error(run).Should().BeInRange(-0.5, 0.5);
        foreach (ScriptedCarrier next in overs.Where(c => c.Start > (within + 1) * Second && c.End < (within + 20) * Second))
        {
            run.Run(next.Start + 4800);
            run.Station.CarrierSenseQuiet.Should().BeTrue($"at {run.Clock / (double)Second:0.0} s: an over is on");
            run.Run(next.End + 9600);
            run.Station.CarrierSenseQuiet.Should().BeFalse($"at {run.Clock / (double)Second:0.0} s: it has gone");
        }
    }

    private static List<ScriptedCarrier> Overs(FloorRun run, double over, double gap, Func<long, double>? carried, int seconds)
    {
        static long Whole(double s) => (long)Math.Round(s * Second / ScriptedReceiver.Block) * ScriptedReceiver.Block;
        for (long at = Whole(0.5); at < seconds * Second; at += Whole(over) + Whole(gap))
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(at, at + Whole(over), 35, carried));
        }

        return run.Receiver.Carriers;
    }
}
