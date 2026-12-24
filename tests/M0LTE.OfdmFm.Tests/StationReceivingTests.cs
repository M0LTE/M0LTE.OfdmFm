using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The Receiving and BurstFinished bracket of the link-tuneables design (packet-net/pdn-soundmodem#1026): a Receiving is raised when a header is read, with the sender where one is known and the exact end
/// of the burst's audio, and exactly one BurstFinished closes it after the last datagram, after a failure, or when the burst was dropped from the decode queue. Noise gives neither.
/// </summary>
public class StationReceivingTests
{
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>A listening station (the carrier indication is held, so it never transmits) with both bracket events recorded in order.</summary>
    private static Station Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out List<string> order, bool inline = true)
    {
        var station = new Station(1, new Random(1), runJobsInline: inline).WithIdentity("M0LTE");
        var open = new List<ReceivingEvent>();
        var close = new List<BurstFinishedEvent>();
        var events = new List<string>();
        station.SetExternalBusy(true);
        station.Receiving += e =>
        {
            open.Add(e);
            events.Add("receiving");
        };
        station.BurstFinished += e =>
        {
            close.Add(e);
            events.Add("finished");
        };
        opened = open;
        closed = close;
        order = events;
        return station;
    }

    /// <summary>Tells the station where the host's address for a station lives and queues one datagram to it, as a conversation would, so that events about it carry the host's address rather than a key.</summary>
    private static void SendTo(Station station, int number)
    {
        station.Locate(ReceiveRig.Address(number), number);
        station.Send(new byte[] { 1 }, ReceiveRig.Address(number), ReceiveRig.Own, LinkProtocol.NoLayer3, new HostTag(number)).Should().Be(SendResult.Accepted);
    }

    [Fact]
    public void The_stated_end_is_within_one_symbol_of_the_real_end_at_every_standard_format()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        station.Locate(ReceiveRig.Address(2), 2);
        int checkedFormats = 0;
        for (int format = 0; format < StandardFormats.Count; format++)
        {
            opened.Clear();
            closed.Clear();
            var builder = new StreamBuilder().Silence(1.5);
            Placed placed = builder.Add(TestBurst.Data(2, 1, format, [TestBurst.Datagram(1, 8)]));
            builder.Silence(2.5);
            float[] stream = builder.ToArray();
            long at = station.SampleCount;
            station.Push(stream);
            station.DeliverResults();

            opened.Should().ContainSingle($"format {format} gives one burst");
            closed.Should().ContainSingle($"format {format} closes it once");
            opened[0].ExpectedEndSeconds.Should().BeApproximately((at + placed.End) / 48000.0, Sym / 48000.0, $"format {format}: the stated end is the real end");
            closed[0].From.Should().Be(opened[0].From, $"format {format}: the same sender closes the bracket");
            checkedFormats++;
        }

        checkedFormats.Should().Be(StandardFormats.Count);
    }

    [Fact]
    public void A_decoded_burst_is_closed_once_after_its_last_datagram()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out List<string> order);
        SendTo(station, 7);
        var builder = new StreamBuilder().Silence(1.5);
        builder.Add(TestBurst.Data(7, 1, 12, [TestBurst.Datagram(3, 40)]));
        builder.Silence(2.5);
        var datagrams = new List<byte[]>();
        station.Received += e =>
        {
            datagrams.Add(e.Datagram.ToArray());
            order.Add("received");
        };

        station.Push(builder.ToArray());
        station.DeliverResults();

        opened.Should().ContainSingle().Which.From.Should().Be(ReceiveRig.Address(7));
        closed.Should().ContainSingle().Which.Should().Be(new BurstFinishedEvent(ReceiveRig.Address(7), true));
        datagrams.Should().ContainSingle();
        order.Should().Equal("receiving", "received", "finished");
    }

    [Fact]
    public void A_burst_that_fails_to_decode_is_closed_once_and_says_it_did_not_decode()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        SendTo(station, 4);
        TestBurst burst = TestBurst.Data(4, 1, 12, [TestBurst.Datagram(1, 40)], symbols: 12);
        var builder = new StreamBuilder().Silence(1.5);
        Placed placed = builder.Add(burst);
        builder.Silence(2.5).Noise(1.5, 99, placed.Start + (2 * Sym), placed.End);

        station.Push(builder.ToArray());
        station.DeliverResults();

        opened.Should().ContainSingle();
        closed.Should().ContainSingle().Which.Should().Be(new BurstFinishedEvent(ReceiveRig.Address(4), false));
        station.BurstsApplied.Should().Be(1);
    }

    [Fact]
    public void A_burst_dropped_from_the_decode_queue_is_closed_once_and_says_it_did_not_decode()
    {
        // Every worker is kept busy: only header reads run until the stream is over, so each burst's receive waits and the queue overflows.
        var builder = new StreamBuilder().Silence(1.0);
        const int count = 8;
        for (int i = 0; i < count; i++)
        {
            builder.Add(TestBurst.Data(5, 1, 12, [TestBurst.Datagram(20 + i, 30)], symbols: 8));
            builder.Silence(0.6);
        }

        builder.Silence(1.5).Noise(0.01, 31);

        var station = new Station(1, new Random(1)).WithIdentity("M0LTE");
        var opened = new List<ReceivingEvent>();
        var closed = new List<BurstFinishedEvent>();
        station.SetExternalBusy(true);
        SendTo(station, 5);
        station.Receiving += opened.Add;
        station.BurstFinished += closed.Add;
        float[] samples = builder.ToArray();
        for (int at = 0; at < samples.Length; at += 4800)
        {
            station.Push(samples.AsSpan(at, Math.Min(4800, samples.Length - at)));
            station.DeliverResults();
            while (station.HeaderJobPending)
            {
                station.RunOne();
                station.DeliverResults();
            }
        }

        station.BurstsDropped.Should().Be(count - 4, "the oldest four waited behind a full queue");
        station.BurstsQueued.Should().Be(4);
        opened.Should().HaveCount(count);
        closed.Should().HaveCount(count - 4, "the four dropped were closed when they left the queue");
        closed.Should().OnlyContain(c => !c.Decoded, "the four dropped bursts did not decode");
        opened.Should().OnlyContain(o => o.From == ReceiveRig.Address(5));
        closed.Should().OnlyContain(c => c.From == ReceiveRig.Address(5));

        // Let the four that waited finish; each is closed once only, so the count does not grow past one for each open.
        station.RunPending();
        station.DeliverResults();
        closed.Should().HaveCount(count);
        closed.Count(c => !c.Decoded).Should().Be(4, "the four dropped bursts stay not decoded");
        closed.Count(c => c.Decoded).Should().Be(4, "the four that waited decoded");
    }

    [Fact]
    public void Noise_gives_neither_a_receiving_nor_a_burst_finished()
    {
        // Real receiver hiss from the bench corpus, looped to 35 s so that the detector's 30 s estimate is warm for most of it.
        float[] one = BenchRecording.ReadWav(Path.Combine(AppContext.BaseDirectory, "Recordings", "noise-1.wav"));
        var audio = new float[one.Length * 5];
        for (int i = 0; i < 5; i++)
        {
            one.CopyTo(audio, i * one.Length);
        }

        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        var builder = new StreamBuilder().Silence(5).Noise(0.02, 17);
        station.Push(builder.ToArray());
        for (int at = 0; at < audio.Length; at += 1440)
        {
            station.Push(audio.AsSpan(at, Math.Min(1440, audio.Length - at)));
        }

        station.DeliverResults();
        opened.Should().BeEmpty("nothing was transmitting");
        closed.Should().BeEmpty("there was no bracket to close");
    }

    [Fact]
    public void A_sender_the_station_knows_no_address_for_is_given_as_empty_on_both_events()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        var builder = new StreamBuilder().Silence(1.5);
        builder.Add(TestBurst.Data(9, 1, 12, [TestBurst.Datagram(4, 30)]));
        builder.Silence(2.5);

        station.Push(builder.ToArray());
        station.DeliverResults();

        opened.Should().ContainSingle();
        opened[0].From.IsEmpty.Should().BeTrue("the host has used no address that lives at that station");
        closed.Should().ContainSingle();
        closed[0].From.IsEmpty.Should().BeTrue("the closing value is the one the bracket opened with");
    }

    [Fact]
    public void A_report_and_an_identification_are_each_bracketed_once()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        station.Locate(ReceiveRig.Address(6), 6);
        var builder = new StreamBuilder().Silence(1.5);
        builder.Add(TestBurst.Report(6, 1, FirstList.Old(120), failed: false, FormatOpening.Full));
        builder.Silence(0.8);
        builder.Add(TestBurst.Identification(6, "M0ABC", 0));
        builder.Silence(2.5);

        station.Push(builder.ToArray());
        station.DeliverResults();

        opened.Should().HaveCount(2);
        closed.Should().HaveCount(2);
        opened.Select(o => o.From).Should().Equal(closed.Select(c => c.From));
        closed[0].Decoded.Should().BeTrue("a report has no coded payload");
        closed[1].From.Should().Be(opened[1].From, "an identification carries a coded payload; its bracket closes whatever it decodes to");
    }

    [Theory]
    [InlineData("received")]
    [InlineData("path")]
    [InlineData("link")]
    public void A_throwing_handler_does_not_leave_the_bracket_open(string raised)
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        SendTo(station, 7);
        int finishes = 0;
        station.BurstFinished += _ => finishes++;
        switch (raised)
        {
            case "received":
                station.Received += _ => throw new InvalidOperationException("the host's handler failed");
                break;
            case "path":
                station.PathReport += _ => throw new InvalidOperationException("the host's handler failed");
                break;
            default:
                station.LinkState += _ => throw new InvalidOperationException("the host's handler failed");
                break;
        }

        var builder = new StreamBuilder().Silence(1.5);
        PayloadPrelude prelude = new(false, FirstList.Old(120), false, null);
        builder.Add(TestBurst.Data(7, 1, 12, [TestBurst.Datagram(5, 30)], prelude));
        builder.Silence(2.5);

        Action push = () => station.Push(builder.ToArray());
        push.Should().Throw<InvalidOperationException>();
        finishes.Should().Be(1, "the bracket closes in a finally even when a host handler throws");
        closed.Should().ContainSingle().Which.Decoded.Should().BeTrue();
        opened.Should().ContainSingle();
        station.BurstsInFlight.Should().Be(0, "the burst left the list and its record went back to the pool");
        station.DeliverResults();
        finishes.Should().Be(1, "and it is not raised a second time");
    }

    [Fact]
    public void A_dropped_burst_is_closed_after_the_earlier_burst_that_was_received()
    {
        // A long burst's receive is parked on the one worker while six short ones arrive behind it. Four wait and two are dropped; the earlier burst has not been handed up yet.
        var builder = new StreamBuilder().Silence(1.0);
        Placed first = builder.Add(TestBurst.Data(5, 1, 12, [TestBurst.Datagram(30, 200)], symbols: 60));
        builder.Silence(0.5);
        for (int i = 0; i < 6; i++)
        {
            builder.Add(TestBurst.Data(5, 1, 12, [TestBurst.Datagram(40 + i, 30)], symbols: 8));
            builder.Silence(0.6);
        }

        builder.Silence(1.5);
        float[] samples = builder.ToArray();

        using var rig = new ReceiveRig(workers: 1, park: true);
        rig.AutoRelease = false;
        var order = new List<string>();
        rig.Station.Receiving += _ => order.Add("receiving");
        rig.Station.Received += _ => order.Add("received");
        rig.Station.BurstFinished += e => order.Add(e.Decoded ? "finished decoded" : "finished failed");

        // Up to just past the long burst's end: the worker reads its header, takes its receive and parks there.
        rig.Push(samples.AsSpan(0, (int)first.End + 4800).ToArray(), () => 4800);
        rig.Settle();
        order.Should().ContainSingle().Which.Should().Be("receiving");

        // The rest of the audio. The worker is still parked, so this thread takes the later headers in and lets the queue overflow.
        rig.Push(samples.AsSpan((int)first.End + 4800).ToArray(), () => 4800);
        for (int i = 0; i < 1000 && (rig.Station.HeaderJobPending || rig.Station.CandidatesWaiting > 0); i++)
        {
            rig.Station.DeliverResults();
            if (rig.Station.HeaderJobPending)
            {
                rig.Station.RunOne();
            }
        }

        rig.Station.DeliverResults();
        rig.Station.BurstsDropped.Should().BeGreaterThan(0, "the later bursts waited behind the parked one");
        order.Should().NotContain("finished failed", "a dropped burst waits for the earlier burst's result");

        // Let the long burst finish. It is handed up first, then the dropped one closes.
        rig.ReleaseParked(ReleaseOrder.Natural);
        rig.Station.DeliverResults();

        int received = order.IndexOf("received");
        int firstDecoded = order.IndexOf("finished decoded");
        int firstFailed = order.IndexOf("finished failed");
        received.Should().BeGreaterThanOrEqualTo(0, "the long burst decoded");
        firstDecoded.Should().BeGreaterThan(received);
        firstFailed.Should().BeGreaterThan(received, "the dropped burst's close comes after the earlier burst's Received");
        firstFailed.Should().BeGreaterThan(firstDecoded, "and after its BurstFinished");

        // Drain what is still parked so that the rig's workers are idle when it is disposed.
        rig.Finish();
    }

    [Fact]
    public void A_burst_whose_audio_the_ring_lost_is_closed_once_and_says_it_did_not_decode()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _, inline: false);
        SendTo(station, 5);
        station.Push(new float[48000]);
        station.DeliverResults();

        // A header whose start is already older than the ring: the burst is known, but its audio is gone before its job can be made.
        long start = station.SampleCount - Station.RingSamples - 48000;
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        station.TakeInHeader(start, FormatOpening.Full, BurstHeader.Data(5, 1, 12, 4, 0), bits);
        opened.Should().ContainSingle();
        station.DeliverResults();

        station.BurstsLost.Should().Be(1);
        closed.Should().ContainSingle().Which.Should().Be(new BurstFinishedEvent(ReceiveRig.Address(5), false));
    }

    [Fact]
    public void A_sounding_is_bracketed_once()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        station.Locate(ReceiveRig.Address(6), 6);
        var renderer = new BurstRenderer();
        BurstHeader header = BurstHeader.SoundingBurst(6, 1, 3);
        var audio = new float[renderer.SoundingSamples(3)];
        renderer.RenderSounding(header, audio);
        int lead = (int)(1.5 * 48000);
        var stream = new float[lead + audio.Length + (2 * 48000)];
        audio.CopyTo(stream, lead);

        station.Push(stream);
        station.DeliverResults();

        opened.Should().ContainSingle();
        closed.Should().ContainSingle();
        closed[0].From.Should().Be(opened[0].From);
        closed[0].Decoded.Should().BeTrue("a sounding has no coded payload; its header read and measurement are all there is");
        opened[0].ExpectedEndSeconds.Should().BeApproximately((lead + renderer.LeadSamples + Sounding.TotalSamples(3)) / 48000.0, Sym / 48000.0);
    }

    [Fact]
    public void Two_overlapping_bursts_give_one_bracket_for_the_burst_that_is_read()
    {
        Station station = Listening(out List<ReceivingEvent> opened, out List<BurstFinishedEvent> closed, out _);
        SendTo(station, 7);
        TestBurst longBurst = TestBurst.Data(7, 1, 12, [TestBurst.Datagram(9, 120)], symbols: 60);
        TestBurst shortBurst = TestBurst.Data(7, 1, 12, [TestBurst.Datagram(10, 30)], symbols: 8);
        int longStart = 2 * 48000 + longBurst.Lead;
        int shortStart = longStart + (2 * Sym);
        int end = Math.Max(longStart + longBurst.Length, shortStart + shortBurst.Length);
        var stream = new float[end + (2 * 48000)];
        for (int i = 0; i < longBurst.Audio.Length; i++)
        {
            stream[longStart - longBurst.Lead + i] += (float)(longBurst.Audio[i] * 0.2);
        }

        for (int i = 0; i < shortBurst.Audio.Length; i++)
        {
            stream[shortStart - shortBurst.Lead + i] += shortBurst.Audio[i];
        }

        station.Push(stream);
        station.DeliverResults();

        opened.Should().ContainSingle("a candidate inside a burst already read is ignored unread, so the overlap gives the one burst that was read");
        closed.Should().ContainSingle();
        closed[0].From.Should().Be(opened[0].From);
        opened[0].ExpectedEndSeconds.Should().BeApproximately((longStart + longBurst.Length) / 48000.0, Sym / 48000.0);
        station.CandidatesIgnored.Should().BeGreaterThan(0, "the second burst was found inside the first and not read");
    }
}
