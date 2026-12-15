using System.Diagnostics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Replays a burst's capture in 30 ms blocks through a <see cref="Station"/> with workers, on the replayed sample clock with no real-time sleeps, and prints the wall-clock and replayed-clock latencies
/// from the burst's last sample to the job queued, the worker start, the receive done and the result applied to the host (<see cref="Station.Received"/> or, for a burst that failed, <see cref="Station.BurstFinished"/>).
/// Set SM_BENCH=1 and run it in Release:
/// <c>dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.StationLatencyBenchmark</c>
/// (the output goes to the console and, when SM_BENCH_OUT names a file, is appended there). SM_BENCH_REPS sets the replays of each case (default 3), SM_BENCH_CASE keeps the cases whose name contains it,
/// SM_BENCH_WORKERS sets the worker threads (default the host's 2 or 3). It asserts nothing about time.
/// The replay cuts its last feed block at the burst's last sample and pushes one full block of silence once the receive is done, so the replayed-clock
/// queue and apply intervals are one block each by construction, not measured block-phase latencies; the wall-clock intervals are the measurements.
/// </summary>
public class StationLatencyBenchmark
{
    private const int Block = 1440;

    private sealed record Case(string Name, int Format, int Symbols, double Ppm, double Drift, double Snr);

    private static readonly Case[] Cases =
    [
        new("dense (format 27, 8 bits, 52 symbols)", 27, 52, 250, 40, 48),
        new("densest (format 31, 10 bits, 52 symbols, steady clock)", 31, 52, 100, 0, 48),
        new("densest, light drift (format 31, 100 ppm, 10 ppm a second)", 31, 52, 100, 10, 60),
        new("densest, drifting clock, does not decode (format 31)", 31, 52, 250, 40, 48),
        new("mid (format 20, 4 bits, 52 symbols)", 20, 52, 250, 40, 40),
        new("long (format 192, 252 symbols)", StandardFormats.FirstContact, 252, -200, 15, 12),
        new("first contact (format 192, 20 symbols)", StandardFormats.FirstContact, 20, -200, 15, 12),
    ];

    private sealed record Milestones(
        double EndToQueuedWallMs,
        double QueuedToStartWallMs,
        double StartToDoneWallMs,
        double DoneToRaisedWallMs,
        double EndToRaisedWallMs,
        double EndToQueuedClockMs,
        double DoneToRaisedClockMs,
        bool Datagram);

    private sealed class ReplayState : IDisposable
    {
        public readonly object Gate = new();
        public readonly AutoResetEvent HeaderFinished = new(false);
        public readonly ManualResetEventSlim DoneEvent = new(false);
        public readonly ManualResetEventSlim RaisedEvent = new(false);
        public long TQueued;
        public long TStart;
        public long TDone;
        public long TRaised;
        public long QueuedSample;
        public long RaisedSample;
        public long SampleAtDone;
        public long BurstStart = -1;
        public bool Started;
        public volatile bool Done;
        public volatile bool Raised;
        public bool Datagram;
        public volatile bool Stop;

        public void Dispose()
        {
            HeaderFinished.Dispose();
            DoneEvent.Dispose();
            RaisedEvent.Dispose();
        }
    }

    [Fact]
    public void Time_From_The_Burst_End_To_The_Datagrams_Through_A_Station()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_BENCH") != "1", "set SM_BENCH=1 to time the receive per format through a station (prints figures, asserts none)");
        int reps = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_REPS"), out int r) && r > 0 ? r : 3;
        int workers = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_WORKERS"), out int w) && w > 0 ? w : Math.Clamp(Environment.ProcessorCount - 1, 2, 3);
        TrackedReceiverBenchmark.Say($"station latency: {reps} replays a case, {workers} workers, {Block}-sample blocks, cores {Environment.ProcessorCount}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, {Environment.Version}, load {File.ReadAllText("/proc/loadavg").Trim()}");
        string? only = Environment.GetEnvironmentVariable("SM_BENCH_CASE");
        foreach (Case c in Cases)
        {
            if (only is { Length: > 0 } && !c.Name.Contains(only, StringComparison.Ordinal))
            {
                continue;
            }

            int room = Math.Min(1200, PayloadCodec.Capacity(c.Format, c.Symbols) - PayloadCodec.AddressBlockSize(1, false) - 4);
            TestBurst burst = TestBurst.Data(1, 0, c.Format, [TestBurst.Datagram(7, room)], symbols: c.Symbols);
            float[] capture = TrackedReceiverBenchmark.Impair(burst, c.Ppm, c.Drift, c.Snr);
            int start = TrackedReceiverBenchmark.Pad + burst.Lead;
            double airtime = burst.Length / 48000.0;

            var runs = new List<Milestones>();
            for (int i = 0; i < reps; i++)
            {
                runs.Add(Replay(burst, capture, start, workers));
            }

            double Med(Func<Milestones, double> pick) => runs.Select(pick).Order().ElementAt(runs.Count / 2);
            bool datagram = runs[0].Datagram;
            TrackedReceiverBenchmark.Say($"[{c.Name}] airtime {airtime:F3} s, {(datagram ? "Received" : "BurstFinished failed, no datagram")}: median over {reps} replays, wall / replayed clock");
            TrackedReceiverBenchmark.Say($"  end to queued {Med(m => m.EndToQueuedWallMs):F1} ms wall, {Med(m => m.EndToQueuedClockMs):F1} ms replayed clock; queued to worker start {Med(m => m.QueuedToStartWallMs):F1} ms wall");
            TrackedReceiverBenchmark.Say($"  worker start to receive done {Med(m => m.StartToDoneWallMs):F1} ms wall; done to applied {Med(m => m.DoneToRaisedWallMs):F1} ms wall, {Med(m => m.DoneToRaisedClockMs):F1} ms replayed clock");
            TrackedReceiverBenchmark.Say($"  end to applied {Med(m => m.EndToRaisedWallMs):F1} ms wall ({Med(m => m.EndToRaisedWallMs) / (airtime * 1000):F3} of airtime)");
        }
    }

    private static Milestones Replay(TestBurst burst, float[] capture, int start, int workers)
    {
        long endSample = start + PayloadReceiver.SamplesNeeded(burst.Header);
        var station = new Station(1, new Random(1), runJobsInline: false).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        using var wake = new SemaphoreSlim(0);
        station.WorkAvailable += () => wake.Release();
        using var state = new ReplayState();
        var threads = new Thread[workers];
        for (int i = 0; i < workers; i++)
        {
            threads[i] = new Thread(() =>
            {
                while (!state.Stop)
                {
                    try
                    {
                        wake.Wait();
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }

                    while (station.RunOne())
                    {
                    }
                }
            })
            {
                IsBackground = true,
                Name = "station latency worker " + i,
            };
            threads[i].Start();
        }

        station.BurstQueued = s =>
        {
            lock (state.Gate)
            {
                if (state.BurstStart < 0)
                {
                    state.BurstStart = s;
                    state.TQueued = Stopwatch.GetTimestamp();
                    state.QueuedSample = station.SampleCount;
                }

                Monitor.PulseAll(state.Gate);
            }
        };
        station.JobStarting = job =>
        {
            if (job.IsHeader)
            {
                return;
            }

            lock (state.Gate)
            {
                if (!state.Started)
                {
                    state.Started = true;
                    state.TStart = Stopwatch.GetTimestamp();
                }

                Monitor.PulseAll(state.Gate);
            }
        };
        station.ReceiveDone = _ =>
        {
            lock (state.Gate)
            {
                if (!state.Done)
                {
                    state.TDone = Stopwatch.GetTimestamp();
                    state.Done = true;
                }

                Monitor.PulseAll(state.Gate);
            }

            state.DoneEvent.Set();
        };
        station.JobFinished = job =>
        {
            if (job.IsHeader)
            {
                state.HeaderFinished.Set();
            }
        };
        station.Received += _ =>
        {
            lock (state.Gate)
            {
                if (!state.Raised)
                {
                    state.TRaised = Stopwatch.GetTimestamp();
                    state.RaisedSample = station.SampleCount;
                    state.Datagram = true;
                    state.Raised = true;
                }

                Monitor.PulseAll(state.Gate);
            }

            state.RaisedEvent.Set();
        };
        station.BurstFinished += _ =>
        {
            lock (state.Gate)
            {
                if (!state.Raised)
                {
                    state.TRaised = Stopwatch.GetTimestamp();
                    state.RaisedSample = station.SampleCount;
                    state.Datagram = false;
                    state.Raised = true;
                }

                Monitor.PulseAll(state.Gate);
            }

            state.RaisedEvent.Set();
        };

        var silence = new float[Block];
        int at = 0;
        long tEnd = 0;
        while (at < endSample)
        {
            int n = (int)Math.Min(Block, endSample - at);
            station.Push(capture.AsSpan(at, n));
            at += n;
            if (at >= endSample)
            {
                tEnd = Stopwatch.GetTimestamp();
            }

            PumpHeaders(station, state);
        }

        // The post pad and the next block boundary queue the job.
        for (int guard = 0; guard < 2000 && state.BurstStart < 0 && !state.Raised; guard++)
        {
            if (at < capture.Length)
            {
                int n = Math.Min(Block, capture.Length - at);
                station.Push(capture.AsSpan(at, n));
                at += n;
            }
            else
            {
                station.Push(silence);
            }

            PumpHeaders(station, state);
        }

        if (state.BurstStart < 0)
        {
            throw new TimeoutException("The station replay did not queue the burst.");
        }

        if (!state.Done && !state.Raised)
        {
            state.DoneEvent.Wait(TimeSpan.FromSeconds(120));
        }

        long sampleAtDone = station.SampleCount;

        // One Push after the receive is done applies the result on the audio thread. Keep pushing silence on the replayed clock until it does.
        for (int guard = 0; guard < 2000 && !state.Raised; guard++)
        {
            station.Push(silence);
            PumpHeaders(station, state);
        }

        if (!state.Raised)
        {
            throw new TimeoutException("The station replay did not apply its result in 2000 silence blocks.");
        }

        lock (state.Gate)
        {
            state.SampleAtDone = sampleAtDone;
        }

        state.Stop = true;
        for (int i = 0; i < workers + 4; i++)
        {
            wake.Release();
        }

        foreach (Thread t in threads)
        {
            t.Join(TimeSpan.FromSeconds(30));
        }

        double ToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        long actualEnd = state.BurstStart >= 0 ? state.BurstStart + (endSample - start) : endSample;
        return new Milestones(
            ToMs(state.TQueued - tEnd),
            ToMs(state.TStart - state.TQueued),
            ToMs(state.TDone - state.TStart),
            ToMs(state.TRaised - state.TDone),
            ToMs(state.TRaised - tEnd),
            (state.QueuedSample - actualEnd) * 1000.0 / 48000.0,
            (state.RaisedSample - state.SampleAtDone) * 1000.0 / 48000.0,
            state.Datagram);
    }

    private static void PumpHeaders(Station station, ReplayState state)
    {
        for (int guard = 0; guard < 100 && station.HeaderJobPending; guard++)
        {
            station.DeliverResults();
            if (!station.HeaderJobPending)
            {
                return;
            }

            state.HeaderFinished.WaitOne(TimeSpan.FromSeconds(30));
        }
    }
}
