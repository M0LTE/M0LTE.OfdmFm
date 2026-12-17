using System.Diagnostics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Replays a burst's capture in 30 ms blocks through a <see cref="Station"/> with workers, paced to the replayed sample clock in real time, and prints the wall-clock
/// time from the burst's last sample to the receive done and to the result applied to the host (<see cref="Station.Received"/> or, for a burst that failed,
/// <see cref="Station.BurstFinished"/>). Pacing lets a streaming receive run behind the arriving audio as it does in a live station.
/// Set SM_BENCH=1 and run it in Release:
/// <c>dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.StationLatencyBenchmark</c>
/// (the output goes to the console and, when SM_BENCH_OUT names a file, is appended there, with one REPLAY line for the untimed warm-up and for every timed replay). SM_BENCH_REPS sets the replays of each case (default 3),
/// SM_BENCH_CASE keeps the cases whose name contains it, SM_BENCH_WORKERS sets the worker threads (default the host's 2 or 3), SM_BENCH_AT_ONCE runs that many paced replays together on the same burst for a loaded board
/// (default 1, one replay at a time), and SM_BENCH_NOPACE=1 pushes the blocks as fast as possible instead of paced to the sample clock. One replay a case runs untimed first to warm the path and the JIT.
/// It asserts nothing about time.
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
        new("short (format 28, 4 symbols, the bench's acknowledgement)", 28, 4, 250, 40, 48),
    ];

    private sealed record Milestones(
        double EndToDoneWallMs,
        double DoneToRaisedWallMs,
        double EndToRaisedWallMs,
        bool Datagram,
        bool Streamed,
        double CpuReceptionMs,
        double CpuReceptionCores);

    private sealed class ReplayState : IDisposable
    {
        public readonly object Gate = new();
        public readonly AutoResetEvent HeaderFinished = new(false);
        public readonly ManualResetEventSlim DoneEvent = new(false);
        public readonly ManualResetEventSlim RaisedEvent = new(false);
        public long TDone;
        public long TRaised;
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
        bool pace = Environment.GetEnvironmentVariable("SM_BENCH_NOPACE") != "1";
        int atOnce = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_AT_ONCE"), out int a) && a > 0 ? a : 1;
        bool raw = Environment.GetEnvironmentVariable("SM_BENCH_OUT") is { Length: > 0 };
        TrackedReceiverBenchmark.Say($"station latency: {reps} replays a case, {workers} workers, {Block}-sample blocks, {(pace ? "real-time paced" : "unpaced")}, {atOnce} at once, cores {Environment.ProcessorCount}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, {Environment.Version}, load {File.ReadAllText("/proc/loadavg").Trim()}");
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

            void Raw(string phase, int index, Milestones m)
            {
                if (raw)
                {
                    TrackedReceiverBenchmark.Say($"REPLAY case={c.Name} mode={(atOnce == 1 ? "idle" : "loaded")} phase={phase} index={index} at_once={atOnce} last_sample_to_applied_ms={m.EndToRaisedWallMs:F3} ratio={m.EndToRaisedWallMs / (airtime * 1000):F6} last_sample_to_done_ms={m.EndToDoneWallMs:F3} done_to_applied_ms={m.DoneToRaisedWallMs:F3} datagram={m.Datagram} streamed={m.Streamed}");
                }
            }

            // Warm the path and the JIT before the timed bursts, as #83's loaded method warmed each receiver.
            Raw("warmup", 0, Replay(burst, capture, start, workers, pace));
            var runs = new List<Milestones>();
            if (atOnce == 1)
            {
                for (int i = 0; i < reps; i++)
                {
                    Milestones m = Replay(burst, capture, start, workers, pace);
                    runs.Add(m);
                    Raw("timed", i, m);
                }
            }
            else
            {
                for (int i = 0; i < reps; i++)
                {
                    var round = new Milestones[atOnce];
                    using var barrier = new Barrier(atOnce);
                    var threads = new Thread[atOnce];
                    for (int t = 0; t < atOnce; t++)
                    {
                        int n = t;
                        threads[n] = new Thread(() => round[n] = Replay(burst, capture, start, workers, pace, barrier)) { IsBackground = true, Name = "station latency replay " + n };
                        threads[n].Start();
                    }

                    foreach (Thread t in threads)
                    {
                        t.Join();
                    }

                    for (int t = 0; t < atOnce; t++)
                    {
                        runs.Add(round[t]);
                        Raw("timed", (i * atOnce) + t, round[t]);
                    }
                }
            }

            double Med(Func<Milestones, double> pick) => runs.Select(pick).Order().ElementAt(runs.Count / 2);
            bool datagram = runs[0].Datagram;
            bool streamed = runs[0].Streamed;
            if (atOnce == 1)
            {
                TrackedReceiverBenchmark.Say($"[{c.Name}] airtime {airtime:F3} s, {(datagram ? "Received" : "BurstFinished failed, no datagram")}, {(streamed ? "streamed" : "one-shot")}: median over {reps} replays");
                TrackedReceiverBenchmark.Say($"  last sample to receive done {Med(m => m.EndToDoneWallMs):F1} ms wall; done to applied {Med(m => m.DoneToRaisedWallMs):F1} ms wall");
                TrackedReceiverBenchmark.Say($"  last sample to applied {Med(m => m.EndToRaisedWallMs):F1} ms wall ({Med(m => m.EndToRaisedWallMs) / (airtime * 1000):F3} of airtime)");
                double[] applied = runs.Select(m => m.EndToRaisedWallMs).Order().ToArray();
                TrackedReceiverBenchmark.Say($"  last sample to applied over {runs.Count} replays: best {applied[0]:F1} ms ({applied[0] / (airtime * 1000):F3} of airtime), median {applied[applied.Length / 2]:F1} ms, worst {applied[^1]:F1} ms ({applied[^1] / (airtime * 1000):F3})");
                double cores = Med(m => m.CpuReceptionCores);
                TrackedReceiverBenchmark.Say($"  CPU during reception {Med(m => m.CpuReceptionMs):F0} ms CPU over the arriving capture, {cores:F2} cores ({cores * 100.0:F0}% of one core, {cores / Environment.ProcessorCount * 100.0:F0}% of {Environment.ProcessorCount} cores)");
            }
            else
            {
                double[] applied = runs.Select(m => m.EndToRaisedWallMs).Order().ToArray();
                double worst = applied[^1];
                TrackedReceiverBenchmark.Say($"[{c.Name}] airtime {airtime:F3} s, {(datagram ? "Received" : "BurstFinished failed, no datagram")}, {(streamed ? "streamed" : "one-shot")}: {atOnce} bursts at once, {runs.Count} replays");
                TrackedReceiverBenchmark.Say($"  last sample to applied: best {applied[0]:F1} ms ({applied[0] / (airtime * 1000):F3} of airtime), median {applied[applied.Length / 2]:F1} ms ({applied[applied.Length / 2] / (airtime * 1000):F3}), worst {worst:F1} ms ({worst / (airtime * 1000):F3})");
            }
        }
    }

    private static Milestones Replay(TestBurst burst, float[] capture, int start, int workers, bool pace, Barrier? startBarrier = null)
    {
        long endSample = start + PayloadReceiver.SamplesNeeded(burst.Header);
        var station = new Station(1, new Random(1), runJobsInline: false).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        SetWorkerCount(station, workers);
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
                    state.Datagram = false;
                    state.Raised = true;
                }

                Monitor.PulseAll(state.Gate);
            }

            state.RaisedEvent.Set();
        };

        var silence = new float[Block];
        int at = 0;
        bool endStamped = false;
        startBarrier?.SignalAndWait();
        long origin = Stopwatch.GetTimestamp();
        double endAtTicks = origin + (endSample * (double)Stopwatch.Frequency / 48000.0);
        var process = Process.GetCurrentProcess();
        double cpuStart = process.TotalProcessorTime.TotalSeconds;
        double cpuEnd = 0;
        while (!state.Raised)
        {
            if (Stopwatch.GetElapsedTime(origin).TotalSeconds > 300)
            {
                throw new TimeoutException("The station replay did not apply its result.");
            }

            ReadOnlySpan<float> piece;
            if (at < capture.Length)
            {
                int n = Math.Min(Block, capture.Length - at);
                piece = capture.AsSpan(at, n);
                at += n;
            }
            else
            {
                piece = silence;
                at += Block;
            }

            if (pace)
            {
                Pace(origin, at);
            }

            station.Push(piece);
            if (!endStamped && at >= endSample)
            {
                endStamped = true;
                cpuEnd = process.TotalProcessorTime.TotalSeconds;
            }

            PumpHeaders(station, state);

            if (!pace && at >= capture.Length && !state.Raised)
            {
                station.DeliverResults();
                if (!state.Done && !state.Raised)
                {
                    state.DoneEvent.Wait(TimeSpan.FromSeconds(120));
                }

                if (!state.Raised)
                {
                    station.Push(silence);
                    PumpHeaders(station, state);
                }
            }
        }

        if (!endStamped)
        {
            throw new TimeoutException("The station replay did not reach the burst's last sample.");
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

        double ToMs(double ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        bool streamed = WasStreamed(station);
        double receptionWallMs = (endAtTicks - origin) * 1000.0 / Stopwatch.Frequency;
        double cpuMs = (cpuEnd - cpuStart) * 1000.0;
        double cores = receptionWallMs > 0 ? cpuMs / receptionWallMs : 0;
        return new Milestones(
            ToMs(state.TDone - endAtTicks),
            ToMs(state.TRaised - state.TDone),
            ToMs(state.TRaised - endAtTicks),
            state.Datagram,
            streamed,
            cpuMs,
            cores);
    }

    private static void SetWorkerCount(Station station, int workers)
    {
        typeof(Station).GetProperty("WorkerCount")?.SetValue(station, workers);
    }

    private static bool WasStreamed(Station station)
    {
        var property = typeof(Station).GetProperty("StreamedBursts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return property?.GetValue(station) is long count && count > 0;
    }

    private static void Pace(long origin, long sample)
    {
        double target = origin + (sample * (double)Stopwatch.Frequency / 48000.0);
        while (true)
        {
            double remainMs = (target - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency;
            if (remainMs <= 0)
            {
                return;
            }

            if (remainMs > 1.0)
            {
                Thread.Sleep(1);
            }
            else
            {
                Thread.Yield();
            }
        }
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
