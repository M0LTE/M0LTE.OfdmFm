using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Carrier sense on receive audio that stops below 10 kHz (M0LTE.OfdmFm#205), on two handhelds' speaker audio. <c>handheld-a.wav</c> and <c>handheld-b.wav</c> are each five seconds of hiss and a few bursts of traffic, with squelch tail
/// elimination on, which mutes the receiver for about 0.2 s after each burst. <c>handheld-voice.wav</c>, with it off, is hiss, a carrier with nothing on it, a voice, the bare carrier again, and hiss.
/// </summary>
public class LowCarrierSenseTests
{
    private const int Second = 48000;

    private static float[] Recording(string name) => BenchRecording.ReadWav(Path.Combine(AppContext.BaseDirectory, "Recordings", name));

    /// <summary>The first five seconds, hiss.</summary>
    private static float[] Hiss(float[] recording) => recording[..(5 * Second)];

    /// <summary>A bare carrier of <paramref name="seconds"/>: a second of the recorded one, there and back again so that no join clicks.</summary>
    private static float[] BareCarrier(double seconds, double db = 0)
    {
        float[] piece = Gain(Recording("handheld-voice.wav")[(int)(6.5 * Second)..(int)(7.5 * Second)], db);
        var made = new float[(int)(seconds * Second)];
        for (int i = 0; i < made.Length; i++)
        {
            int at = i % (2 * piece.Length);
            made[i] = piece[at < piece.Length ? at : (2 * piece.Length) - 1 - at];
        }

        return made;
    }

    private static float[] Gain(float[] audio, double db) => [.. audio.Select(x => (float)(x * Math.Pow(10, db / 20)))];

    private static void HoldsOnce(LowSenseReplay r, double from, double to)
    {
        r.Changes.Should().HaveCount(2, "one carrier, held from its start to its end");
        (r.Changes[0].At / (double)Second).Should().BeInRange(from, from + 0.1);
        (r.Changes[1].At / (double)Second).Should().BeInRange(to, to + 0.15);
    }

    [Theory]
    [InlineData("handheld-a.wav", 4000, 3)]
    [InlineData("handheld-b.wav", 5000, 2)]
    public void Every_carrier_on_a_handheld_is_seen_and_its_burst_timed(string name, double band, int bursts)
    {
        LowSenseReplay r = LowSenseReplay.Play(Recording(name));
        r.TopReady.Should().BeFalse("there is no hiss between 10 and 16 kHz");
        r.Band!.Value.Low.Should().Be(band);
        r.Changes.Count(c => c.Quiet).Should().Be(bursts, "each carrier once, and the hiss never");
        r.Leads.Sum(l => l.Measured).Should().Be(bursts);
        r.Leads.Sum(l => l.Unmeasured).Should().Be(0);
        r.Leads.Min(l => l.MinimumMilliseconds).Should().BeGreaterThan(20, "the lead-in is 88 ms and these radios take about 40 to key");
        r.Leads.Max(l => l.MaximumMilliseconds).Should().BeLessThan(88);
    }

    [Fact]
    public void A_carrier_with_nothing_on_it_holds_the_channel()
    {
        float[] a = Recording("handheld-a.wav");
        HoldsOnce(LowSenseReplay.Play([.. Hiss(a), .. BareCarrier(6), .. Hiss(a)]), 5, 11);
    }

    [Fact]
    public void A_recorded_carrier_and_voice_hold_the_channel_from_start_to_end()
    {
        HoldsOnce(LowSenseReplay.Play(Recording("handheld-voice.wav")), 5.15, 15.2);
    }

    [Fact]
    public void A_radio_deaf_after_transmitting_is_not_a_carrier()
    {
        // The station is told of a second of audio that never came, as after its own transmission, and the radio takes half a second to give its hiss back.
        float[] a = Recording("handheld-a.wav");
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. new float[Second], .. BareCarrier(0.5), .. Hiss(a)]);
        r.Changes.Should().BeEmpty();
        r.Ready.Should().BeTrue();
    }

    [Fact]
    public void A_carrier_already_up_as_the_station_stops_transmitting_holds_after_a_second()
    {
        float[] a = Recording("handheld-a.wav");
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. new float[Second], .. BareCarrier(4), .. Hiss(a)]);
        HoldsOnce(r, 7, 10);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(-15)]
    public void A_receive_level_turned_well_down_reads_as_a_carrier_for_no_more_than_the_longest_burst(double db)
    {
        float[] a = Recording("handheld-a.wav");
        float[] low = Gain(Hiss(a), db);
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. low, .. low, .. low, .. low, .. low, .. BareCarrier(2, db), .. low]);
        r.Changes.Should().HaveCount(4, "the level's fall, and the carrier heard at the new level");
        (r.Changes[1].At / (double)Second).Should().BeInRange(19, 22, "fifteen seconds of the hiss's own shape");
        (r.Changes[2].At / (double)Second).Should().BeInRange(30, 30.1);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(10)]
    public void A_receive_level_that_moves_is_followed(double db)
    {
        float[] a = Recording("handheld-a.wav");
        float[] moved = Gain(Hiss(a), db);
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. moved, .. moved, .. BareCarrier(3, db), .. moved]);
        HoldsOnce(r, 15, 18);
    }

    [Fact]
    public void A_stuck_carrier_stops_holding_at_a_minute()
    {
        float[] a = Recording("handheld-a.wav");
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. BareCarrier(70), .. Hiss(a), .. BareCarrier(2), .. Hiss(a)]);
        r.Changes.Should().HaveCount(4);
        (r.Changes[1].At / (double)Second).Should().BeInRange(64.9, 65.1);
        r.Changes[2].At.Should().BeGreaterThan(80 * Second, "the hiss is read again and the next carrier is heard");
    }

    [Theory]
    [InlineData(480)]
    [InlineData(777)]
    [InlineData(4096)]
    public void The_block_size_changes_nothing(int block)
    {
        float[] audio = Recording("handheld-a.wav");
        LowSenseReplay one = LowSenseReplay.Play(audio, 1440);
        LowSenseReplay.Play(audio, block).Trace.Should().Equal(one.Trace);
    }

    [Fact]
    public void A_data_port_never_uses_it()
    {
        var receiver = new ScriptedReceiver(1);
        receiver.Carriers.Add(new ScriptedCarrier(20 * Second, 25 * Second, 40));
        var audio = new float[60 * Second];
        for (int at = 0; at < audio.Length; at += ScriptedReceiver.Block)
        {
            receiver.Fill(audio.AsSpan(at, ScriptedReceiver.Block), at);
        }

        LowSenseReplay r = LowSenseReplay.Play(audio);
        r.TopReady.Should().BeTrue();
        r.Band.Should().BeNull();
        r.Changes.Should().BeEmpty();
        r.Trace.Should().NotContain(t => t.Contains(" and ", StringComparison.Ordinal) && t.Contains("Hiss floor", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1200, 0.3)]
    [InlineData(9600, 0.3)]
    [InlineData(9600, 0.15)]
    public void A_data_port_started_under_a_strange_signal_is_not_held_by_it(int baud, double amplitude)
    {
        // Ten seconds of another mode, a tenth of a second of its bare carrier, then hiss. Until the hiss is heard there is nothing at the top of the audio, and the signal is all there is to read.
        double phase = 0;
        double level = 0;
        var bits = new Random(baud);
        double Signal(long at)
        {
            if (at % (48000 / baud) == 0)
            {
                level = bits.Next(2) == 0 ? -1 : 1;
            }

            phase += 2 * Math.PI * (1700 + (500 * level)) / Second;
            return at >= 10 * Second ? 0 : amplitude * (baud == 1200 ? Math.Sin(phase) : level);
        }

        var receiver = new ScriptedReceiver(1);
        receiver.Carriers.Add(new ScriptedCarrier(0, (10 * Second) + 4800, 40, Signal));
        var audio = new float[30 * Second];
        for (int at = 0; at < audio.Length; at += ScriptedReceiver.Block)
        {
            receiver.Fill(audio.AsSpan(at, ScriptedReceiver.Block), at);
        }

        LowSenseReplay r = LowSenseReplay.Play(audio, 480);
        r.Changes.Where(c => c.Quiet).Should().OnlyContain(c => c.At < 10.2 * Second);
        r.Changes.LastOrDefault().Quiet.Should().BeFalse();
        r.TopReady.Should().BeTrue("the hiss at the top is read as on any clear channel");
        r.Band.Should().BeNull();
    }

    [Theory]
    [InlineData("handheld-a.wav")]
    [InlineData("handheld-b.wav")]
    public void Started_partway_through_a_burst_it_reads_the_hiss_and_not_the_burst(string name)
    {
        // A burst's own audio, long enough to be read as something steady, then the recording: the level read must be the hiss's.
        float[] a = Recording(name);
        int from = name == "handheld-a.wav" ? (int)(5.8 * Second) : (int)(8.7 * Second);
        float[] burst = a[(from - 2400)..(from + 2400)];
        var steady = new float[8 * Second];
        for (int i = 0; i < steady.Length; i++)
        {
            int at = i % (2 * burst.Length);
            steady[i] = burst[at < burst.Length ? at : (2 * burst.Length) - 1 - at];
        }

        double right = LowSenseReplay.Play(Hiss(a)).FloorDb;
        LowSenseReplay r = LowSenseReplay.Play([.. steady, .. Hiss(a), .. Hiss(a)]);
        r.FloorDb.Should().BeInRange(right - 2, right + 2);
        r.Ready.Should().BeTrue();
        r.Changes.LastOrDefault().Quiet.Should().BeFalse();
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(-5)]
    [InlineData(6)]
    [InlineData(10)]
    public void A_level_that_moves_under_a_carrier_clears_the_channel_soon_after_it_goes(double db)
    {
        float[] a = Recording("handheld-a.wav");
        float[] moved = Gain(Hiss(a), db);
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. BareCarrier(3, db), .. moved, .. moved, .. BareCarrier(2, db), .. moved]);
        r.Changes.Should().HaveCount(4);
        (r.Changes[1].At / (double)Second).Should().BeInRange(8, 12);
        (r.Changes[2].At / (double)Second).Should().BeInRange(18, 18.1);
    }

    [Fact]
    public void A_strong_carrier_after_a_weak_one_taken_for_the_level_does_not_hold_on()
    {
        float[] a = Recording("handheld-a.wav");
        float[] weak = Gain(Hiss(a), -5);
        LowSenseReplay r = LowSenseReplay.Play([.. Hiss(a), .. weak, .. weak, .. BareCarrier(2), .. Hiss(a), .. Hiss(a)]);
        r.Changes.Should().HaveCount(2);
        (r.Changes[1].At / (double)Second).Should().BeInRange(17, 21);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void Joining_a_channel_busy_with_voices_it_learns_the_hiss_from_the_gaps(double gap)
    {
        float[] a = Recording("handheld-a.wav");
        float[] v = Recording("handheld-voice.wav");
        float[] over = v[(int)(9 * Second)..(int)(11.5 * Second)];
        var audio = new List<float>();
        for (int k = 0; k < 30; k++)
        {
            audio.AddRange(over);
            int o = k % 4 * Second;
            audio.AddRange(a[o..(o + (int)(gap * Second))]);
        }

        LowSenseReplay r = LowSenseReplay.Play([.. audio]);
        r.Band.Should().NotBeNull();
        r.Changes.Count(c => c.Quiet).Should().BeGreaterThan(5, "and then hears the overs");
    }

    [Fact]
    public void The_radios_own_indication_takes_over_without_losing_the_carriers_edge()
    {
        float[] a = Recording("handheld-a.wav");
        var station = new Station(new Random(1), runJobsInline: true);
        var busy = new List<(long At, bool Busy)>();
        station.ChannelBusy += e => busy.Add((station.SampleCount, e.Busy));
        void Push(float[] audio)
        {
            for (int at = 0; at < audio.Length; at += 480)
            {
                station.Push(audio.AsSpan(at, Math.Min(480, audio.Length - at)));
            }
        }

        Push(Hiss(a));
        Push(a[(5 * Second)..(int)(5.64 * Second)]);
        station.LowCarrierSenseQuiet.Should().BeTrue();
        station.SetExternalBusy(true);
        Push(a[(int)(5.64 * Second)..(int)(6.45 * Second)]);
        station.LowCarrierSenseQuiet.Should().BeFalse("the radio is the authority");
        station.SetExternalBusy(false);
        Push(Hiss(a));
        station.KeyUpLeads.Should().ContainSingle().Which.Measured.Should().Be(1);

        busy.Clear();
        station.SetExternalBusy(null);
        Push(Hiss(a));
        Push(BareCarrier(1));
        station.LowCarrierSenseQuiet.Should().BeTrue("the indication has gone, and the hiss is listened to again");
        Push(Hiss(a));
        busy[^1].Busy.Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Two_handhelds_deaf_after_each_transmission_pass_traffic_and_time_each_other(int seed)
    {
        var rig = new SimRig(2, 4800, seed, connect: false);
        foreach (SimNode n in rig.Nodes)
        {
            n.OpenReceiver = CarrierSenseComparison.Handheld;
            n.DeafSamples = 21600;
        }

        HostileScenarios.Pair(rig, 1, 2, 1.0);
        rig.RunTo(8);
        for (int k = 0; k < 6; k++)
        {
            rig.Send((k % 2) + 1, 2 - (k % 2), k, length: 40);
            rig.Run(8);
        }

        rig.Nodes.Sum(n => n.Received.Count).Should().Be(6);
        foreach (SimNode n in rig.Nodes)
        {
            n.Station.LowCarrierSenseBand.Should().NotBeNull();
            n.Station.KeyUpLeads.Sum(l => l.Measured).Should().BeGreaterThan(0);
            foreach (SimTransmission x in n.Transmissions)
            {
                // Half a second deaf reads as nothing: the channel is not taken for busy in it, except where the other station really answered. A false opening let go at its own sample held nothing.
                long end = x.Start + x.Length;
                bool answered = rig.Nodes.Any(o => o != n && o.Transmissions.Any(y => y.Start < end + 26400 && y.Start + y.Length > end));
                (answered || !n.BusyChanges.Zip(n.BusyChanges.Skip(1)).Any(c => c.First.Busy && c.Second.At > c.First.At && c.First.At > end + 4800 && c.First.At < end + 21600)).Should().BeTrue();
            }
        }
    }

    [Fact]
    public void With_no_hiss_to_use_it_says_so_once()
    {
        // Audio that stops at 2 kHz with the card's noise above it.
        var noise = new OpenReceiverNoise(1, 700, 4800);
        var filter = new Filter(1000);
        var card = new SoundCardFloor(2, 60);
        var audio = new float[60 * Second];
        for (int at = 0; at < audio.Length; at += 4800)
        {
            Span<float> block = audio.AsSpan(at, 4800);
            noise.AddTo(block, 0.05);
            filter.Process(block);
            card.AddTo(block);
        }

        LowSenseReplay r = LowSenseReplay.Play(audio);
        r.Band.Should().BeNull();
        r.Changes.Should().BeEmpty();
        r.Trace.Where(t => t.EndsWith(TraceText.NoHissFloor(), StringComparison.Ordinal)).Should().ContainSingle();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Five_minutes_of_hiss_hold_nothing(int seed)
    {
        var noise = new OpenReceiverNoise(seed, 3500, 4800);
        var filter = new Filter(3500);
        var card = new SoundCardFloor(seed + 100, 70);
        var audio = new float[300 * Second];
        for (int at = 0; at < audio.Length; at += 4800)
        {
            Span<float> block = audio.AsSpan(at, 4800);
            noise.AddTo(block, 0.075);
            filter.Process(block);
            card.AddTo(block);
        }

        LowSenseReplay r = LowSenseReplay.Play(audio);
        r.Band.Should().NotBeNull();
        r.Changes.Should().BeEmpty();
    }
}
