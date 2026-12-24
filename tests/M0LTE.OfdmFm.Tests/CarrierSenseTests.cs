using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Carrier sense from the receiver's own audio (packet-net/pdn-soundmodem#966): the station hears a carrier by the hiss at the top of the audio band going quiet, when the radio gives no carrier
/// indication. The open receiver is <see cref="OpenReceiverModel"/> at the bench's levels. The figures are in <c>docs/station-design.md</c>, "Carrier sense from the receiver's audio".
/// </summary>
public class CarrierSenseTests
{
    private const long Second = 48000;

    /// <summary>The bench's open receivers: about -21 dBFS rms hiss, quieting to a low residual while a carrier is present.</summary>
    private static readonly OpenReceiverModel Open = new(0.092, 0.003, 9000);

    private static (SimChannel Channel, SimNode A, SimNode B) Pair(int seed, bool carrierSense = true, bool open = true, double noise = 0.0)
    {
        var channel = new SimChannel(4800, seed);
        var a = new Station(1, new Random((seed * 10) + 1), runJobsInline: true).WithIdentity("M0AAA");
        var b = new Station(2, new Random((seed * 10) + 2), runJobsInline: true).WithIdentity("M0BBB");
        a.IdentificationSuspended = true;
        b.IdentificationSuspended = true;
        a.CarrierSenseEnabled = carrierSense;
        b.CarrierSenseEnabled = carrierSense;
        SimNode na = channel.Add(a, "A");
        SimNode nb = channel.Add(b, "B");
        if (open)
        {
            na.OpenReceiver = Open;
            nb.OpenReceiver = Open;
        }

        channel.Connect(na, nb, 1.0, noise);
        a.Locate(LinkAddress.FromAscii("S2"), 2);
        b.Locate(LinkAddress.FromAscii("S1"), 1);
        return (channel, na, nb);
    }

    private static List<(long Start, long End)> Spells(SimNode n, long until)
    {
        var spells = new List<(long, long)>();
        long? start = null;
        foreach ((long at, bool busy) in n.BusyChanges)
        {
            if (busy && start is null)
            {
                start = at;
            }
            else if (!busy && start is { } s)
            {
                spells.Add((s, at));
                start = null;
            }
        }

        if (start is { } open)
        {
            spells.Add((open, until));
        }

        return spells;
    }

    private static string S(long samples) => (samples / (double)Second).ToString("0.000", CultureInfo.InvariantCulture);

    private static void SendFirst(SimNode a) =>
        a.Station.Send(TestBurst.Datagram(1, 20), LinkAddress.FromAscii("S2"), LinkAddress.FromAscii("S1"), LinkProtocol.NoLayer3, new HostTag(1), reportWanted: true, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);

    [Fact]
    public void A_recorded_carrier_edge_holds_the_channel_from_the_edge()
    {
        // The bench recording of an open receiver in the third session: hiss, a carrier from 8.6 s with an identification and its Morse to 15.8 s, then a datagram from 16.35 s.
        float[] audio = BenchRecording.ReadWav(Path.Combine(AppContext.BaseDirectory, "Recordings", "identification-not-decoded.wav"));
        var station = new Station(new Random(1), runJobsInline: true) { ReceiveLayout = PrototypeOpening.Layout }; // the recording predates header version 1
        var changes = new List<(long At, bool Busy)>();
        station.ChannelBusy += e => changes.Add((station.SampleCount, e.Busy));
        for (int at = 0; at < audio.Length; at += BenchRecording.Block)
        {
            station.Push(audio.AsSpan(at, Math.Min(BenchRecording.Block, audio.Length - at)));
        }

        List<(long Start, long End)> spells = Spells(changes, station.SampleCount);
        (long At, bool Busy) first = changes.First(c => c.Busy && c.At >= (long)(8.55 * Second));
        first.At.Should().BeInRange((long)(8.55 * Second), (long)(8.70 * Second), "busy from the carrier's edge, not from the detector finding the identification");
        // The second carrier's edge is at 16.02 s. The identification's hold ends with its Morse at 15.81 s, now that its result is applied within a detector step of its end, so the channel is clear between the two.
        spells.Should().Contain(s => s.Start >= 15.95 * Second && s.Start <= 16.05 * Second && s.End >= 16.35 * Second, "busy from the second carrier's edge");
        Hostile.Say($"recording: busy from {S(first.At)} s, spells {string.Join(", ", spells.Select(s => $"{S(s.Start)}-{S(s.End)}"))}");
    }

    private static List<(long Start, long End)> Spells(List<(long At, bool Busy)> changes, long until)
    {
        var spells = new List<(long, long)>();
        long? start = null;
        foreach ((long at, bool busy) in changes)
        {
            if (busy && start is null)
            {
                start = at;
            }
            else if (!busy && start is { } s)
            {
                spells.Add((s, at));
                start = null;
            }
        }

        if (start is { } open)
        {
            spells.Add((open, until));
        }

        return spells;
    }

    [Fact]
    public void The_answer_in_the_first_slot_still_goes_first_with_the_audio_carrier_sense()
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            HostileScenarios.Answer r = HostileScenarios.Answering(HostileScenarios.Default, seed, indication: false, open: CarrierSenseComparison.Open);
            r.ReplyStart.Should().BeGreaterThan(0, $"seed {seed}: B answered");
            r.ThirdStart.Should().BeGreaterThan(0, $"seed {seed}: C sent");
            r.Channel.Nodes[1].BusyChanges.Should().Contain(c => c.Busy, $"seed {seed}: B read the channel busy at all");

            long aStart = r.Channel.Nodes[0].Transmissions[0].Start;
            (long At, bool Busy) heard = r.Channel.Nodes[1].BusyChanges.First(c => c.Busy && c.At >= aStart);
            (heard.At - aStart).Should().BeLessThanOrEqualTo(2400, $"seed {seed}: B was busy from the carrier's edge, not from the detector");
            r.ReplyStart.Should().BeLessThanOrEqualTo(r.Ready + 0.2 + 1e-6, $"seed {seed}: the answer goes in the first slot after the carrier clears, not after the ordinary wait");
            r.ThirdStart.Should().BeGreaterThanOrEqualTo(r.Ready + 0.8 - 1e-6, $"seed {seed}: a station not just spoken to waits its ordinary draw");
            r.ReplyStart.Should().BeLessThan(r.ThirdStart, $"seed {seed}: the answer still goes ahead");
            Hostile.Say($"answer with the carrier sense, seed {seed}: busy {S(heard.At)} (burst {S(aStart)}), reply {S((long)(r.ReplyStart * Second))}, third {S((long)(r.ThirdStart * Second))}, ready {S((long)(r.Ready * Second))}");
        }
    }

    [Fact]
    public void The_top_of_the_band_is_hiss_and_the_floor_is_established_from_it()
    {
        var channel = new SimChannel(4800, 1);
        var s = new Station(new Random(1), runJobsInline: true);
        SimNode n = channel.Add(s, "L");
        n.OpenReceiver = Open;
        channel.Run(10 * Second);

        s.CarrierSenseReady.Should().BeTrue("5 s of hiss is a floor");
        s.CarrierSenseFloorDb.Should().BeInRange(-40, -25, "the bench's hiss is about -33 dBFS at the top of the band");
        n.BusyChanges.Should().BeEmpty("plain hiss never reads as a carrier");
        Hostile.Say($"carrier sense floor {s.CarrierSenseFloorDb:0.0} dBFS, band {s.CarrierSenseBandDb:0.0} dBFS at 10 s");
    }

    [Fact]
    public void The_band_leaves_out_the_modem_and_the_rest_of_the_audio()
    {
        double Level(double hz)
        {
            var s = new Station(new Random(1), runJobsInline: true);
            var tone = new float[Second];
            for (int i = 0; i < tone.Length; i++)
            {
                tone[i] = (float)(0.1 * Math.Sin(2 * Math.PI * hz * i / Station.SampleRate));
            }

            s.Push(tone);
            return s.CarrierSenseBandDb;
        }

        Level(1000).Should().BeLessThan(-80, "the modem's own carriers are far below the band");
        Level(8000).Should().BeLessThan(-10, "the highest carrier the modem uses is below the band");
        Level(12000).Should().BeGreaterThan(-30, "the top of the audio band is measured");
        Hostile.Say($"band levels: 1 kHz {Level(1000):0.0}, 8 kHz {Level(8000):0.0}, 12 kHz {Level(12000):0.0} dBFS");
    }

    [Fact]
    public void A_full_band_burst_is_held_though_its_own_splatter_fills_the_top_of_the_band()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(11);
        channel.Run(10 * Second);
        TestBurst burst = TestBurst.Data(9, 0, 31, [TestBurst.Datagram(9, 400)]);
        var audio = new float[burst.Lead + burst.Length];
        burst.Audio.CopyTo(audio, 0);
        channel.Interfere(a, audio, 10 * Second);
        long endAt = (10 * Second) + audio.Length;
        bool stayedQuiet = true;
        double worst = double.NegativeInfinity;

        // From 20 ms after the edge. It was 10 ms, which the band's fall to 20 dB under the floor and the 5 ms confirmation only just met while the floor sat above the hiss's mean; the floor is now the mean
        // (M0LTE.OfdmFm#169, 23 December 2026), the fall to 20 dB under it takes a little longer, and at 10 ms the band is down but not yet confirmed.
        channel.Run((10 * Second) + 960);
        while (channel.Clock < endAt - 2400)
        {
            channel.Run(channel.Clock + 480);
            worst = Math.Max(worst, b.Station.CarrierSenseBandDb);
            if (!b.Station.CarrierSenseQuiet)
            {
                stayedQuiet = false;
            }
        }

        Hostile.Say($"full-band burst: floor {b.Station.CarrierSenseFloorDb:0.0} dBFS, worst band {worst:0.0} dBFS, stayed quiet {stayedQuiet}");
        stayedQuiet.Should().BeTrue("the burst's own splatter fills the top of the band, but a carrier carrying a signal is still a carrier");
        List<(long Start, long End)> spells = Spells(b, channel.Clock);
        spells.Should().ContainSingle();
        spells[0].Start.Should().BeLessThanOrEqualTo((10 * Second) + 2400);
        spells[0].End.Should().BeGreaterThanOrEqualTo(endAt - 2400);
    }

    [Fact]
    public void A_bare_carrier_holds_the_channel_from_its_edge_and_releases_it_when_it_goes()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(1);
        var trace = new List<string>();
        b.Station.TraceLevel = TraceLevel.Detail;
        b.Station.Trace += e => trace.Add(e.Text);
        channel.Run(10 * Second);
        a.BusyChanges.Clear();
        b.BusyChanges.Clear();

        channel.Interfere(a, new float[2 * Second], 10 * Second);
        channel.Run(14 * Second);

        List<(long Start, long End)> spells = Spells(b, channel.Clock);
        spells.Should().ContainSingle("one carrier, one busy spell");
        spells[0].Start.Should().BeInRange(10 * Second, (10 * Second) + 2400, "busy within 50 ms of the carrier's edge, not when a burst would have been found");
        spells[0].End.Should().BeInRange(12 * Second, (12 * Second) + 2400, "clear within 50 ms of the carrier going");
        trace.Should().Contain("Channel busy: a carrier is present, nothing decoded yet");
        Hostile.Say($"bare carrier: busy {S(spells[0].Start)} to {S(spells[0].End)} s");
    }

    [Fact]
    public void A_tone_and_a_Morse_carrier_hold_the_channel_for_as_long_as_the_carrier()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(2);
        channel.Run(10 * Second);
        b.BusyChanges.Clear();

        var tone = new float[2 * Second];
        for (int i = 0; i < tone.Length; i++)
        {
            tone[i] = (float)(0.2 * Math.Sin(2 * Math.PI * 800 * i / Station.SampleRate));
        }

        channel.Interfere(a, tone, 10 * Second);
        channel.Run(14 * Second);
        List<(long Start, long End)> spells = CarrierSpells(b, channel.Clock);
        spells.Should().ContainSingle();
        spells[0].Start.Should().BeLessThanOrEqualTo((10 * Second) + 2400);
        spells[0].End.Should().BeGreaterThanOrEqualTo((12 * Second) - 2400);

        // Morse: a tone keyed on and off, with the transmitter keyed throughout. The receiver's carrier is continuous even where the audio is not.
        var morse = new float[4 * Second];
        for (int i = 0; i < morse.Length; i++)
        {
            bool on = (i / 4800) % 2 == 0;
            morse[i] = on ? (float)(0.2 * Math.Sin(2 * Math.PI * 800 * i / Station.SampleRate)) : 0f;
        }

        channel.Run(16 * Second);
        b.BusyChanges.Clear();
        channel.Interfere(a, morse, 16 * Second);
        channel.Run(22 * Second);
        spells = CarrierSpells(b, channel.Clock);
        spells.Should().ContainSingle();
        spells[0].Start.Should().BeLessThanOrEqualTo((16 * Second) + 2400);
        spells[0].End.Should().BeGreaterThanOrEqualTo((20 * Second) - 2400);
        Hostile.Say($"tone and Morse: busy {S(spells[0].Start)} to {S(spells[0].End)} s");
    }

    [Theory]
    [InlineData(0.350)]
    [InlineData(0.020)]
    public void A_burst_holds_from_the_carriers_edge_whatever_the_lead_in(double leadSeconds)
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(3);
        channel.Run(10 * Second);
        b.BusyChanges.Clear();
        long edge = 10 * Second;

        // A real full-band data burst, with the lead-in set by padding or trimming the renderer's own silence.
        TestBurst burst = TestBurst.Data(9, 0, 31, [TestBurst.Datagram(9, 30)]);
        int lead = (int)(leadSeconds * Station.SampleRate);
        var audio = new float[lead + burst.Length];
        burst.Audio.AsSpan(burst.Lead, burst.Length).CopyTo(audio.AsSpan(lead));

        channel.Interfere(a, audio, edge);
        channel.Run(14 * Second);

        List<(long Start, long End)> spells = Spells(b, channel.Clock);
        spells.Should().NotBeEmpty();
        spells[0].Start.Should().BeInRange(edge, edge + 2400, "the carrier's edge, not the 0.9 s the detector takes to find the burst");
        spells[0].End.Should().BeInRange(edge + lead + (burst.Length / 2), edge + lead + burst.Length + 2400, "held through the burst as well as the lead-in");
        b.Station.CandidatesSeen.Should().BeGreaterThan(0, "the detector still found the burst");
        Hostile.Say($"carrier then a {leadSeconds:0.###} s lead-in and a burst: busy {S(spells[0].Start)} to {S(spells[0].End)} s, edge {S(edge)} s");
    }

    [Fact]
    public void Plain_hiss_at_rest_never_reads_as_a_carrier()
    {
        (SimChannel channel, _, SimNode b) = Pair(4);
        channel.Run(60 * Second);
        List<(long Start, long End)> spells = Spells(b, channel.Clock).Where(s => s.End > s.Start).ToList();
        long total = spells.Sum(s => s.End - s.Start);
        (total / (double)channel.Clock).Should().BeLessThan(0.01, "no carrier was on the air");
        spells.Should().NotContain(s => s.End - s.Start > Second / 2, "a false busy spell from hiss must not last");
        Hostile.Say($"plain hiss: {spells.Count} busy spells, {S(total)} s in all");
    }

    [Fact]
    public void A_squelched_receiver_has_no_floor_and_behaves_as_before()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(5, open: false);
        channel.Run(10 * Second);
        b.Station.CarrierSenseReady.Should().BeFalse("silence has no hiss floor");
        b.BusyChanges.Should().BeEmpty();

        SendFirst(a);
        channel.Run(40 * Second);
        b.Received.Should().NotBeEmpty("burst detection alone still finds and decodes the burst");
        b.Station.CarrierSenseReady.Should().BeFalse("silence is still no hiss floor, however long the station listens");
        b.Station.CarrierSenseFloorDb.Should().Be(double.NegativeInfinity, "no floor was invented from a burst or from silence");
        Hostile.Say($"squelched receiver: ready {b.Station.CarrierSenseReady}, floor {b.Station.CarrierSenseFloorDb:0.0} dBFS, received {b.Received.Count}");
    }

    [Fact]
    public void A_quiet_receiver_with_only_a_little_noise_has_no_usable_floor()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(8, open: false, noise: 0.0002);
        channel.Run(10 * Second);
        b.Station.CarrierSenseReady.Should().BeFalse("about -52 dBFS at the top of the band is below the useful minimum, so the station keeps to burst detection");
        b.BusyChanges.Should().BeEmpty();

        SendFirst(a);
        channel.Run(40 * Second);
        b.Received.Should().NotBeEmpty("burst detection alone still finds and decodes the burst");
        Hostile.Say($"quiet receiver: ready {b.Station.CarrierSenseReady}, floor {b.Station.CarrierSenseFloorDb:0.0} dBFS, received {b.Received.Count}");
    }

    [Fact]
    public void A_station_started_under_a_carrier_gets_a_floor_once_the_carrier_drops()
    {
        var channel = new SimChannel(4800, 12);
        var s = new Station(new Random(12), runJobsInline: true);
        SimNode n = channel.Add(s, "L");
        n.OpenReceiver = Open;
        n.OpenCarriers = 1;
        channel.ScheduleAt(10 * Second, () => n.OpenCarriers--);
        channel.Run(9 * Second);
        s.CarrierSenseReady.Should().BeFalse("a carrier is on the air from the start: there is no hiss to read a floor from");
        s.CarrierSenseFloorDb.Should().Be(double.NegativeInfinity, "nothing was read");

        channel.Run(22 * Second);
        s.CarrierSenseReady.Should().BeTrue("the hiss came back and a steady stretch of it was found");
        s.CarrierSenseFloorDb.Should().BeInRange(-40, -25, "the floor is the receiver's hiss, not the carrier's quiet level");
        Hostile.Say($"started under a carrier: floor {s.CarrierSenseFloorDb:0.0} dBFS, ready {s.CarrierSenseReady}");
    }

    [Fact]
    public void A_station_started_during_a_burst_gets_a_floor_once_the_burst_ends()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(13);
        TestBurst burst = TestBurst.Data(9, 0, 31, [TestBurst.Datagram(9, 200)]);
        var audio = new float[burst.Lead + burst.Length];
        burst.Audio.CopyTo(audio, 0);
        channel.Interfere(a, audio, 0);

        channel.Run(3 * Second);
        b.Station.CarrierSenseReady.Should().BeFalse("the burst is on the air from the start, so its band is not hiss");
        channel.Run(18 * Second);
        b.Station.CarrierSenseReady.Should().BeTrue("the hiss after the burst is a steady stretch to read a floor from");
        b.Station.CarrierSenseFloorDb.Should().BeInRange(-40, -25, "the burst did not become the floor");
        Hostile.Say($"started during a burst: floor {b.Station.CarrierSenseFloorDb:0.0} dBFS, ready {b.Station.CarrierSenseReady}");
    }

    [Fact]
    public void An_impulse_after_start_up_never_becomes_the_floor()
    {
        var channel = new SimChannel(4800, 14);
        var s = new Station(new Random(14), runJobsInline: true);
        SimNode n = channel.Add(s, "L");
        n.OpenReceiver = Open;
        n.OpenCarriers = 1;
        n.Impulses = new ImpulseModel(20, 20);
        channel.ScheduleAt(10 * Second, () => n.OpenCarriers--);
        channel.Run(10 * Second);
        s.CarrierSenseReady.Should().BeFalse("the carrier at the start gave no floor");

        // A train of loud impulses while the receiver is otherwise hiss: no steady stretch of hiss exists yet, and an impulse must not be taken for it.
        channel.Run(13 * Second);
        n.Impulses = null;
        n.ImpulseStream = null;
        channel.Run(22 * Second);
        s.CarrierSenseReady.Should().BeTrue("the hiss after the impulses is steady and unmuted");
        s.CarrierSenseFloorDb.Should().BeInRange(-40, -25, "the floor is the hiss, not the impulses");
        Hostile.Say($"impulses after start-up: floor {s.CarrierSenseFloorDb:0.0} dBFS, ready {s.CarrierSenseReady}");
    }

    [Fact]
    public void A_burst_after_start_up_never_becomes_the_floor()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(15);
        b.OpenCarriers = 1;
        channel.ScheduleAt(10 * Second, () => b.OpenCarriers--);

        TestBurst burst = TestBurst.Data(9, 0, 31, [TestBurst.Datagram(9, 300)]);
        var audio = new float[burst.Lead + burst.Length];
        burst.Audio.CopyTo(audio, 0);
        channel.Interfere(a, audio, 10 * Second);

        channel.Run(10 * Second);
        b.Station.CarrierSenseReady.Should().BeFalse("the carrier at the start gave no floor");
        channel.Run(24 * Second);
        b.Station.CarrierSenseReady.Should().BeTrue("the hiss after the burst is a steady stretch to read a floor from");
        b.Station.CarrierSenseFloorDb.Should().BeInRange(-40, -25, "the burst did not become the floor");
        Hostile.Say($"burst after start-up: floor {b.Station.CarrierSenseFloorDb:0.0} dBFS, ready {b.Station.CarrierSenseReady}");
    }

    [Fact]
    public void A_stuck_carrier_stops_holding_at_the_bound_and_does_not_start_again_until_the_band_comes_back()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(6);
        var trace = new List<string>();
        b.Station.TraceLevel = TraceLevel.Detail;
        b.Station.Trace += e => trace.Add(e.Text);
        channel.Run(10 * Second);
        b.BusyChanges.Clear();

        channel.Interfere(a, new float[70 * Second], 10 * Second);
        channel.Run(85 * Second);

        List<(long Start, long End)> spells = CarrierSpells(b, channel.Clock);
        spells.Should().ContainSingle("one stuck carrier");
        spells[0].Start.Should().BeLessThanOrEqualTo((10 * Second) + 2400);
        (spells[0].End - spells[0].Start).Should().BeInRange(Station.CarrierSenseBound - 2400, Station.CarrierSenseBound + 2400, "the quieting lasted to its 60 s bound");
        trace.Should().Contain("Stopped holding for a carrier: quiet for 60 s");

        // The band is back: a new carrier asserts again.
        channel.Run(90 * Second);
        for (int i = 0; i < 100 && b.Station.IsChannelBusy; i++)
        {
            channel.Run(channel.Clock + 2400);
        }

        b.BusyChanges.Clear();
        long at = channel.Clock;
        Hostile.Say($"stuck carrier after the bound: at {S(at)} busy {b.Station.IsChannelBusy} quiet {b.Station.CarrierSenseQuiet} ready {b.Station.CarrierSenseReady}");
        channel.Interfere(a, new float[2 * Second], at);
        channel.Run(at + (4 * Second));
        Spells(b, channel.Clock).Should().ContainSingle("a new carrier after the band came back is heard again");
        Hostile.Say($"stuck carrier: busy {S(spells[0].Start)} to {S(spells[0].End)} s");
    }

    [Fact]
    public void A_station_that_would_have_keyed_into_the_detection_gap_does_not()
    {
        static (bool Both, bool Overlap) Run(int seed, bool carrierSense)
        {
            (SimChannel channel, SimNode a, SimNode b) = Pair(seed, carrierSense);
            channel.Run(6 * Second);
            SendFirst(a);
            channel.Run((long)(6.2 * Second));
            b.Station.Send(TestBurst.Datagram(2, 20), LinkAddress.FromAscii("S1"), LinkAddress.FromAscii("S2"), LinkProtocol.NoLayer3, new HostTag(2), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
            channel.Run(45 * Second);

            bool overlap = a.Transmissions.Any(x => b.Transmissions.Any(y => x.Start < y.Start + y.Length && y.Start < x.Start + x.Length));
            bool both = a.Received.Count > 0 && b.Received.Count > 0;
            Hostile.Say($"second ready 0.2 s after the first keyed, seed {seed}, carrier sense {(carrierSense ? "on" : "off")}: both received {both}, overlap {overlap}, A {S(a.Transmissions[0].Start)} B {(b.Transmissions.Count > 0 ? S(b.Transmissions[0].Start) : "-")} s");
            return (both, overlap);
        }

        for (int seed = 1; seed <= 8; seed++)
        {
            (bool _, bool before) = Run(seed, carrierSense: false);
            before.Should().BeTrue($"seed {seed}: without the sense the second station keys into the first's detection gap");

            (bool both, bool after) = Run(seed, carrierSense: true);
            after.Should().BeFalse($"seed {seed}: with the sense the second station hears the carrier and waits");
            both.Should().BeTrue($"seed {seed}: both datagrams arrive");
        }
    }

    [Fact]
    public void The_hosts_carrier_indication_stays_the_authority()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(7);
        channel.Run(10 * Second);

        // The radio says there is no carrier, and it is believed: a quieting in the audio holds nothing.
        b.Station.SetExternalBusy(false);
        b.BusyChanges.Clear();
        channel.Interfere(a, new float[10 * Second], 10 * Second);
        channel.Run(12 * Second);
        b.BusyChanges.Should().BeEmpty("the radio, not the audio, is the authority while it supplies an indication");

        // The indication goes away: the audio is the authority again, and the carrier still on the air is heard.
        b.Station.SetExternalBusy(null);
        channel.Run(14 * Second);
        Hostile.Say($"host authority gone: quiet {b.Station.CarrierSenseQuiet}, ready {b.Station.CarrierSenseReady}, band {b.Station.CarrierSenseBandDb:0.0}, floor {b.Station.CarrierSenseFloorDb:0.0}, changes {string.Join(",", b.BusyChanges.Select(x => x.Busy))}");
        b.BusyChanges.Should().Contain(x => x.Busy, "the carrier is still there and the audio now decides");
    }

    [Fact]
    public void A_sample_that_is_not_a_number_does_not_stop_the_sense_seeing_a_carrier()
    {
        // packet-net/pdn-soundmodem#998: one NaN went into the band filter's state and both averages, and the band never read quiet again.
        var s = new Station(new Random(1), runJobsInline: true);
        var noise = new Random(5);
        float[] Audio(double seconds, double rms)
        {
            var x = new float[(int)(seconds * Station.SampleRate)];
            for (int i = 0; i < x.Length; i++)
            {
                x[i] = (float)((noise.NextDouble() * 2 - 1) * rms * Math.Sqrt(3));
            }

            return x;
        }

        s.Push(Audio(10, Open.HissRms));
        s.CarrierSenseReady.Should().BeTrue("10 s of hiss is a floor");
        float[] hit = Audio(0.1, Open.HissRms);
        hit[100] = float.NaN;
        hit[200] = float.PositiveInfinity;
        s.Push(hit);
        s.Push(Audio(1, Open.HissRms));
        s.CarrierSenseQuiet.Should().BeFalse();
        s.Push(Audio(0.5, Open.ResidualRms));
        double.IsFinite(s.CarrierSenseBandDb).Should().BeTrue();
        s.CarrierSenseQuiet.Should().BeTrue("the receiver's hiss went quiet: a carrier");
    }

    // 2026-12-23 (#165): the spells a carrier holds. A candidate the finder raises on noise holds the channel for one frame or less (under 0.1 s,
    // most often 77 ms) and is let go; over 48 seeds of each of the two tests here, both before and after the training table changed, every spell
    // besides the carrier's own was one of those, and which seed has one is chance.
    private static List<(long Start, long End)> CarrierSpells(SimNode node, long clock) => [.. Spells(node, clock).Where(s => s.End - s.Start >= Second / 10)];
}
