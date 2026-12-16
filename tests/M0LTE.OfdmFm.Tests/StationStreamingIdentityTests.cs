using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Bit-for-bit identity of the threaded streaming path against the inline baseline, with every event stamped with the
/// station's sample clock. The threaded stations run real worker threads synchronised at the points where an inline station
/// runs its jobs, so events are raised at the same sample clocks; a worker budget puts the streams deliberately behind so
/// several are mid-step when their bursts end, later bursts fall back, and a failed stream is exercised through FailStream.
/// </summary>
[CollectionDefinition("Station streaming", DisableParallelization = true)]
public sealed class StationStreamingCollection
{
}

[Collection("Station streaming")]
public class StationStreamingIdentityTests
{
    private const int Workers = 3;

    private sealed class EventLog
    {
        public List<string> Lines = [];

        public void Attach(Station station, string label)
        {
            void Add(string text) => Lines.Add($"{label}@{station.SampleCount} {text}");
            station.Receiving += e => Add(string.Create(CultureInfo.InvariantCulture, $"receiving {Convert.ToHexString(e.From.Bytes)} end {Bits(e.ExpectedEndSeconds)}"));
            station.Received += e => Add(string.Create(CultureInfo.InvariantCulture,
                $"rx {station.HearingSender} from {(e.From is { } f ? f.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} proto {e.Protocol:X2} {e.Addressing} for {(e.For is { } a ? a.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} q {(e.QualityDb is { } q ? Bits(q) : "-")} data {Convert.ToHexString(e.Datagram.Span)}"));
            station.PathReport += e => Add(string.Create(CultureInfo.InvariantCulture, $"path {Convert.ToHexString(e.Address.Bytes)} fmt {e.RecommendedFormat?.ToString(CultureInfo.InvariantCulture) ?? "-"} failed {e.Failed}"));
            station.LinkState += e => Add(string.Create(CultureInfo.InvariantCulture,
                $"link {Convert.ToHexString(e.Address.Bytes)} located {e.Located} fmt {e.Format?.ToString(CultureInfo.InvariantCulture) ?? "-"} rate {e.RateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} told {e.RecommendedRateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} room {e.DatagramRoom} {e.Knowledge} age {Bits(e.AgeSeconds)} gone {e.Gone}"));
            station.BurstFinished += e => Add($"finished {Convert.ToHexString(e.From.Bytes)} decoded {e.Decoded}");
            station.AdaptationCalled = c => Add(string.Create(CultureInfo.InvariantCulture,
                $"adapt {(c.IsReport ? "report" : "data")} {c.Sender}->{c.Dest} fmt {c.Format} decoded {c.Decoded} now {Bits(c.Now)} footing {(c.FootingDb is { } f ? Bits(f) : "-")} sudden {c.Sudden} theirs {(c.TheirReport is { } t ? $"{t.Format}:{t.Failed}" : "-")} cap {c.Capability?.ToString(CultureInfo.InvariantCulture) ?? "-"} returned {c.Returned} loss {c.Loss} q {Hash(c.Quality)}"));
        }
    }

    private static string Bits(double value) => BitConverter.DoubleToInt64Bits(value).ToString("x16", CultureInfo.InvariantCulture);

    private static string Hash(double[] values)
    {
        long h = 17;
        foreach (double v in values)
        {
            h = unchecked((h * 31) + BitConverter.DoubleToInt64Bits(v));
        }

        return values.Length + ":" + h.ToString("X", CultureInfo.InvariantCulture);
    }

    private static void SendTo(Station station, params int[] numbers)
    {
        foreach (int n in numbers)
        {
            station.Locate(ReceiveRig.Address(n), n);
            station.Send(new byte[] { 1 }, ReceiveRig.Address(n), ReceiveRig.Own, LinkProtocol.NoLayer3, new HostTag(n)).Should().Be(SendResult.Accepted);
        }
    }

    private static Station Inline(List<string> log, bool holdReceives = false)
    {
        var station = new Station(1, new Random(5), runJobsInline: true).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        SendTo(station, 2, 3);
        new EventLog { Lines = log }.Attach(station, "s");
        log.Clear();
        station.ReceivesHeld = holdReceives;
        return station;
    }

    private static Station Threaded(List<string> log, SyncedWorkers[] workersOut, bool holdInBackground = false, int count = Workers)
    {
        var station = new Station(1, new Random(5), runJobsInline: false).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = count;
        station.ApplyResultsAtFrameEnds = true;
        station.StreamBursts = true;
        SendTo(station, 2, 3);
        new EventLog { Lines = log }.Attach(station, "s");
        log.Clear();
        var workers = new SyncedWorkers(station, count);
        if (holdInBackground)
        {
            station.StreamSliceHold = 1;
        }

        workersOut[0] = workers;
        return station;
    }

    private static void PushFrame(Station station, ReadOnlySpan<float> samples, Action? onInlineFault = null)
    {
        try
        {
            station.Push(samples);
        }
        catch (InvalidOperationException) when (onInlineFault is not null)
        {
            onInlineFault();
        }
    }

    private static void PushBoth(float[] samples, Station inline, Station threaded, Action? inlineFault = null)
    {
        int at = 0;
        while (at < samples.Length)
        {
            int n = Math.Min(samples.Length - at, Math.Min(inline.SamplesToNextFrame, threaded.SamplesToNextFrame));
            ReadOnlySpan<float> piece = samples.AsSpan(at, n);
            PushFrame(inline, piece, inlineFault);
            if (inlineFault is not null)
            {
                try
                {
                    threaded.Push(piece);
                }
                catch (InvalidOperationException)
                {
                }
            }
            else
            {
                threaded.Push(piece);
            }

            at += n;
        }
    }

    private static void PushSilenceFrame(Station inline, Station threaded, Action? inlineFault = null)
    {
        int n = Math.Min(inline.SamplesToNextFrame, threaded.SamplesToNextFrame);
        var silence = new float[n];
        PushFrame(inline, silence, inlineFault);
        try
        {
            threaded.Push(silence);
        }
        catch (InvalidOperationException) when (inlineFault is not null)
        {
        }
    }

    private static float[] WithTail(float[] samples)
    {
        var all = new float[samples.Length + (2 * 48000)];
        samples.CopyTo(all, 0);
        return all;
    }

    private static void Compare(List<string> inlineLog, List<string> threadedLog)
    {
        threadedLog.Should().Equal(inlineLog);
    }

    [Fact]
    public void Threaded_workers_that_keep_up_match_the_inline_events_sample_for_sample()
    {
        (float[] samples, List<Placed> bursts) = MixedStream.Build(3);
        samples = WithTail(samples);
        var inlineLog = new List<string>();
        var threadedLog = new List<string>();
        Station inline = Inline(inlineLog);
        var holder = new SyncedWorkers[1];
        Station threaded = Threaded(threadedLog, holder);
        using SyncedWorkers workers = holder[0];

        PushBoth(samples, inline, threaded);
        PushSilenceFrame(inline, threaded);
        inline.DeliverResults();
        threaded.DeliverResults();

        workers.Errors.Should().BeEmpty();
        threaded.StreamedBursts.Should().BeGreaterThan(0, "the streaming path ran");
        threaded.PeakWorkerContexts.Should().BeLessThanOrEqualTo(Workers);
        Compare(inlineLog, threadedLog);
    }

    [Fact]
    public void Behind_workers_with_several_streams_and_fallbacks_match_the_inline_baseline_sample_for_sample()
    {
        var builder = new StreamBuilder().Silence(1.0).Noise(0.004, 9);
        var starts = new List<long>();
        for (int i = 0; i < 4; i++)
        {
            Placed placed = builder.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(20 + i, 24)], burstNumber: i % 8, symbols: 40), ppm: 30);
            starts.Add(placed.Start);
            builder.Silence(0.25);
        }

        builder.Silence(0.2).Noise(0.004, 10);
        float[] samples = builder.ToArray();
        var inlineLog = new List<string>();
        var threadedLog = new List<string>();
        Station inline = Inline(inlineLog, holdReceives: true);
        var holder = new SyncedWorkers[1];
        Station threaded = Threaded(threadedLog, holder, holdInBackground: true);
        using SyncedWorkers workers = holder[0];

        // Make the workers deliberately behind: each stream takes one slice and is then left mid-step while audio carries on.
        PushBoth(samples, inline, threaded);

        threaded.StreamsInProgress.Should().Be(3, "three bursts are streaming at once");
        threaded.StreamedBursts.Should().Be(3, "three bursts started streaming");
        threaded.BurstsQueued.Should().Be(1, "the fourth burst fell back to the one-shot queue");
        threaded.PeakWorkerContexts.Should().Be(3, "one receiver per worker and no more");
        threaded.WorkerContextsCreated.Should().Be(3);
        Console.WriteLine($"peak worker receiver contexts with 3 workers: {threaded.PeakWorkerContexts}");
        workers.Errors.Should().BeEmpty();

        // Release both paths at the same frame boundary; results apply at the same sample clock.
        inline.ReceivesHeld = false;
        threaded.StreamSliceHold = 0;
        PushSilenceFrame(inline, threaded);
        inline.DeliverResults();
        threaded.DeliverResults();

        threaded.StreamsInProgress.Should().Be(0);
        inline.BurstsApplied.Should().Be(4);
        threaded.BurstsApplied.Should().Be(4);
        Compare(inlineLog, threadedLog);
    }

    [Fact]
    public void A_started_stream_that_fails_in_FailStream_matches_the_inline_fault_and_returns_its_passes()
    {
        var builder = new StreamBuilder().Silence(1.0);
        Placed placed = builder.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(31, 24)], symbols: 32));
        builder.Silence(1.5);
        float[] samples = WithTail(builder.ToArray());
        var inlineLog = new List<string>();
        var threadedLog = new List<string>();
        Station inline = Inline(inlineLog);
        var holder = new SyncedWorkers[1];
        Station threaded = Threaded(threadedLog, holder, count: 1);
        using SyncedWorkers workers = holder[0];

        inline.ReceiveFault = start => start == placed.Start;
        threaded.ReceiveFault = start => start == placed.Start;
        int inlineFaults = 0;
        PushBoth(samples, inline, threaded, () =>
        {
            inlineFaults++;
            try
            {
                inline.DeliverResults();
            }
            catch (InvalidOperationException)
            {
            }
        });
        PushSilenceFrame(inline, threaded);
        inline.DeliverResults();
        threaded.DeliverResults();

        inlineFaults.Should().Be(1, "the inline one-shot fault was raised once");
        workers.Errors.Should().HaveCount(1);
        workers.Errors[0].Should().BeOfType<InvalidOperationException>();
        threaded.StreamedBursts.Should().Be(1);
        threaded.PeakWorkerContexts.Should().Be(1);
        threaded.IdleReceiverPooledPasses.Should().Be(threaded.IdleReceiverPassesCreated - 1, "the failed stream returned every rented pass to the pool");
        Compare(inlineLog, threadedLog);
    }

    [Fact]
    public void Three_worker_receiver_contexts_stay_bounded()
    {
        // A short burst stream with three worker threads; peak contexts must never exceed the configured workers.
        var builder = new StreamBuilder().Silence(1.0);
        for (int i = 0; i < 6; i++)
        {
            builder.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(40 + i, 24)], symbols: 20));
            builder.Silence(0.4);
        }

        builder.Silence(1.5);
        float[] samples = WithTail(builder.ToArray());
        var log = new List<string>();
        var holder = new SyncedWorkers[1];
        Station station = Threaded(log, holder);
        using SyncedWorkers workers = holder[0];
        station.WorkerCount.Should().Be(3);
        int at = 0;
        while (at < samples.Length)
        {
            int n = Math.Min(samples.Length - at, station.SamplesToNextFrame);
            station.Push(samples.AsSpan(at, n));
            at += n;
        }

        int extra = station.SamplesToNextFrame;
        station.Push(new float[extra]);
        station.DeliverResults();
        workers.Errors.Should().BeEmpty();
        station.PeakWorkerContexts.Should().BeLessThanOrEqualTo(3);
        station.WorkerContextsCreated.Should().BeLessThanOrEqualTo(3);
    }
}
