using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Station-level proof that streaming bursts as they arrive gives the same datagrams and reported figures as the one-shot path, on a fake
/// clock with realistic audio block sizes, and that stream slots and pass pools stay bounded across bursts that finish, fall back or drop.
/// </summary>
[Collection("Station streaming")]
public class StationStreamingTests
{
    private sealed record RunLog(List<string> Lines, List<(int Sender, bool Everyone, byte[] Data)> Datagrams, long Streamed, long Applied, long Dropped, long Lost);

    private static string Hash(double[] values)
    {
        long h = 17;
        foreach (double v in values)
        {
            h = unchecked((h * 31) + BitConverter.DoubleToInt64Bits(v));
        }

        return values.Length + ":" + h.ToString("X", CultureInfo.InvariantCulture);
    }

    private static string Bits(double value) => BitConverter.DoubleToInt64Bits(value).ToString("x16", CultureInfo.InvariantCulture);

    private static void SendTo(Station station, params int[] numbers)
    {
        foreach (int n in numbers)
        {
            station.Locate(ReceiveRig.Address(n), n);
            station.Send(new byte[] { 1 }, ReceiveRig.Address(n), ReceiveRig.Own, LinkProtocol.NoLayer3, new HostTag(n)).Should().Be(SendResult.Accepted);
        }
    }

    private static RunLog Run(float[] samples, bool streaming, Func<int> nextBlock)
    {
        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 1;
        station.StreamBursts = streaming;
        var lines = new List<string>();
        var datagrams = new List<(int Sender, bool Everyone, byte[] Data)>();
        station.Receiving += e => lines.Add(string.Create(CultureInfo.InvariantCulture, $"receiving {Convert.ToHexString(e.From.Bytes)} end {Bits(e.ExpectedEndSeconds)}"));
        station.Received += e =>
        {
            byte[] data = e.Datagram.ToArray();
            datagrams.Add((station.HearingSender, e.Addressing != Addressing.ToThisStation, data));
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"rx {station.HearingSender} from {(e.From is { } f ? f.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} proto {e.Protocol:X2} {e.Addressing} for {(e.For is { } a ? a.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} q {(e.QualityDb is { } q ? Bits(q) : "-")} data {Convert.ToHexString(data)}"));
        };
        station.PathReport += e => lines.Add(string.Create(CultureInfo.InvariantCulture, $"path {Convert.ToHexString(e.Address.Bytes)} fmt {e.RecommendedFormat?.ToString(CultureInfo.InvariantCulture) ?? "-"} failed {e.Failed}"));
        station.LinkState += e => lines.Add(string.Create(CultureInfo.InvariantCulture, $"link {Convert.ToHexString(e.Address.Bytes)} located {e.Located} fmt {e.Format?.ToString(CultureInfo.InvariantCulture) ?? "-"} rate {e.RateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} told {e.RecommendedRateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} room {e.DatagramRoom} {e.Knowledge} age {Bits(e.AgeSeconds)} gone {e.Gone}"));
        station.BurstFinished += e => lines.Add($"finished {Convert.ToHexString(e.From.Bytes)} decoded {e.Decoded}");
        station.AdaptationCalled = c => lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"adapt {(c.IsReport ? "report" : "data")} {c.Sender}->{c.Dest} fmt {c.Format} decoded {c.Decoded} now {Bits(c.Now)} footing {(c.FootingDb is { } f ? Bits(f) : "-")} sudden {c.Sudden} theirs {(c.TheirReport is { } t ? $"{t.Format}:{t.Failed}" : "-")} cap {c.Capability?.ToString(CultureInfo.InvariantCulture) ?? "-"} returned {c.Returned} loss {c.Loss} q {Hash(c.Quality)}"));
        SendTo(station, 2, 3);
        lines.Clear();
        datagrams.Clear();

        int at = 0;
        while (at < samples.Length)
        {
            int n = Math.Min(nextBlock(), samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            Drain(station);
        }

        var tail = new float[4800];
        for (int guard = 0; guard < 400 && station.BurstsInFlight > 0; guard++)
        {
            station.Push(tail);
            Drain(station);
        }

        station.DeliverResults();
        return new RunLog(lines, datagrams, station.StreamedBursts, station.BurstsApplied, station.BurstsDropped, station.BurstsLost);
    }

    private static void Drain(Station station)
    {
        for (int guard = 0; guard < 200000; guard++)
        {
            station.DeliverResults();
            if (!station.HasWork)
            {
                return;
            }

            bool ran = station.RunOne();
            station.DeliverResults();
            if (!ran && !station.HasWork)
            {
                return;
            }
        }

        throw new TimeoutException("The station did not drain its work.");
    }

    private static void ShouldMatch(RunLog streamed, RunLog oneShot)
    {
        streamed.Lines.Should().Equal(oneShot.Lines);
        streamed.Datagrams.Select(d => (d.Sender, d.Everyone, Convert.ToHexString(d.Data))).Should().Equal(oneShot.Datagrams.Select(d => (d.Sender, d.Everyone, Convert.ToHexString(d.Data))));
        streamed.Applied.Should().Be(oneShot.Applied);
        streamed.Dropped.Should().Be(oneShot.Dropped);
        streamed.Lost.Should().Be(oneShot.Lost);
        streamed.Streamed.Should().BeGreaterThan(0, "the streaming path ran");
        oneShot.Streamed.Should().Be(0, "the comparison path was one-shot");
    }

    private static float[] MixedWithTail()
    {
        (float[] samples, List<Placed> _) = MixedStream.Build(3);
        var all = new float[samples.Length + (2 * 48000)];
        samples.CopyTo(all, 0);
        return all;
    }

    [Theory]
    [InlineData(480)]
    [InlineData(960)]
    [InlineData(1440)]
    [InlineData(2880)]
    public void Streamed_and_one_shot_replays_match_at_realistic_block_sizes(int block)
    {
        float[] samples = MixedWithTail();
        RunLog streamed = Run(samples, streaming: true, () => block);
        RunLog oneShot = Run(samples, streaming: false, () => block);
        ShouldMatch(streamed, oneShot);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Streamed_and_one_shot_replays_match_on_fixed_random_block_sizes(int seed)
    {
        float[] samples = MixedWithTail();
        RunLog streamed = Run(samples, streaming: true, BlockSizes(seed));
        RunLog oneShot = Run(samples, streaming: false, BlockSizes(seed));
        ShouldMatch(streamed, oneShot);
    }

    [Fact]
    public void A_dense_drifting_burst_streams_to_the_same_datagrams_and_figures()
    {
        int room = Math.Min(1200, PayloadCodec.Capacity(27, 52) - PayloadCodec.AddressBlockSize(1, false) - 4);
        TestBurst burst = TestBurst.Data(2, 1, 27, [TestBurst.Datagram(7, room)], symbols: 52);
        float[] capture = TrackedReceiverBenchmark.Impair(burst, 250, 40, 48);
        var samples = new float[capture.Length + 48000];
        capture.CopyTo(samples, 0);
        RunLog streamed = Run(samples, streaming: true, () => 1440);
        RunLog oneShot = Run(samples, streaming: false, () => 1440);
        ShouldMatch(streamed, oneShot);
        streamed.Datagrams.Should().HaveCount(1);
    }

    private static Func<int> BlockSizes(int seed)
    {
        var rng = new Random(seed);
        return () => rng.Next(240, 2881);
    }

    [Fact]
    public void Header_reads_go_ahead_of_stream_slices_and_busy_streams_send_later_bursts_to_the_one_shot_queue()
    {
        TestBurst longBurst = TestBurst.Data(2, 1, 12, [TestBurst.Datagram(1, 40)], symbols: 80);
        TestBurst second = TestBurst.Data(3, 1, 12, [TestBurst.Datagram(2, 30)], symbols: 12);
        var builder = new StreamBuilder().Silence(1.5);
        Placed first = builder.Add(longBurst);
        builder.Silence(0.2);
        Placed next = builder.Add(second);
        builder.Silence(2.5);
        float[] samples = builder.ToArray();

        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 1;
        var starts = new List<Station.JobStart>();
        station.JobStarting = job => starts.Add(job);
        int at = 0;
        while (at < samples.Length && station.StreamsInProgress == 0)
        {
            int n = Math.Min(1440, samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            station.DeliverResults();
            while (station.HeaderJobPending)
            {
                station.RunOne().Should().BeTrue();
                station.DeliverResults();
            }
        }

        station.StreamsInProgress.Should().Be(1, "the first burst has a streaming slot");
        station.StreamedBursts.Should().Be(0, "the stream is selected and waiting for a worker");
        station.RunOne().Should().BeTrue();
        station.StreamedBursts.Should().Be(1);
        station.StreamsInProgress.Should().Be(1);
        int headersBefore = starts.Count(j => j.IsHeader);

        while (at < samples.Length && !station.HeaderJobPending)
        {
            int n = Math.Min(1440, samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            station.DeliverResults();
        }

        station.HeaderJobPending.Should().BeTrue("the second burst's header read waits for a worker");
        station.RunOne().Should().BeTrue();
        starts[^1].IsHeader.Should().BeTrue("a header read runs before the next stream slice");
        starts.Count(j => j.IsHeader).Should().Be(headersBefore + 1);
        station.DeliverResults();
        station.HeaderJobPending.Should().BeFalse();
        station.StreamsInProgress.Should().Be(1, "the first stream is still in progress");

        long needTo = next.End + Station.PostPadSamples + 500;
        while (at < samples.Length && at < needTo)
        {
            int n = (int)Math.Min(1440, Math.Min(samples.Length - at, needTo - at));
            station.Push(samples.AsSpan(at, n));
            at += n;
            station.DeliverResults();
        }

        station.StreamsInProgress.Should().Be(1, "the busy streaming slot was not given to the second burst");
        station.BurstsQueued.Should().Be(1, "the second burst fell back to the one-shot queue when its end arrived");
        Drain(station);
        station.StreamsInProgress.Should().Be(0);
        station.StreamedBursts.Should().Be(1);
    }

    [Fact]
    public void Queue_dropped_bursts_leave_no_stream_slots_or_receiver_passes()
    {
        var b = new StreamBuilder().Silence(1.0);
        const int count = 8;
        for (int i = 0; i < count; i++)
        {
            b.Add(TestBurst.Data(5, 1, 12, [TestBurst.Datagram(20 + i, 30)], symbols: 8));
            b.Silence(0.6);
        }

        b.Silence(1.5);
        float[] samples = b.ToArray();
        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 1;
        int at = 0;
        while (at < samples.Length)
        {
            int n = Math.Min(4800, samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            station.DeliverResults();
            while (station.HeaderJobPending)
            {
                station.RunOne();
                station.DeliverResults();
            }
        }

        station.BurstsDropped.Should().Be(count - 4);
        station.BurstsQueued.Should().Be(Station.MaxQueuedBursts);
        station.StreamsInProgress.Should().Be(0, "every pending stream fell back when its burst ended");
        station.IdleReceiverPassesCreated.Should().Be(0, "no receiver context was made for a burst that never streamed");
        station.IdleReceiverPooledPasses.Should().Be(0);
        Drain(station);
        station.StreamsInProgress.Should().Be(0);
        station.BurstsInFlight.Should().Be(0);
    }

    [Fact]
    public void Streaming_many_bursts_returns_every_pass_and_keeps_the_pool_bounded()
    {
        var b = new StreamBuilder().Silence(1.5);
        const int count = 8;
        for (int i = 0; i < count; i++)
        {
            b.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(30 + i, 30)], symbols: 12));
            b.Silence(0.7);
        }

        b.Silence(1.5);
        float[] samples = b.ToArray();
        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 1;
        station.StreamBursts = true;
        int at = 0;
        int warmCreated = -1;
        int warmPooled = -1;
        while (at < samples.Length)
        {
            int n = Math.Min(1440, samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            Drain(station);
            if (station.BurstsApplied == 3 && warmCreated < 0)
            {
                warmCreated = station.IdleReceiverPassesCreated;
                warmPooled = station.IdleReceiverPooledPasses;
            }
        }

        var tail = new float[4800];
        for (int guard = 0; guard < 400 && station.BurstsInFlight > 0; guard++)
        {
            station.Push(tail);
            Drain(station);
        }

        station.BurstsApplied.Should().Be(count);
        station.StreamedBursts.Should().Be(count);
        station.StreamsInProgress.Should().Be(0);
        warmCreated.Should().BeGreaterThan(0);
        station.IdleReceiverPassesCreated.Should().Be(warmCreated, "later bursts reuse the pooled passes");
        station.IdleReceiverPooledPasses.Should().Be(warmPooled);
        station.IdleReceiverPooledPasses.Should().BeLessThanOrEqualTo(12, "no passes leaked across bursts");
    }
}
