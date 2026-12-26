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
    [InlineData(4800)]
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
