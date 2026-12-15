using System.Diagnostics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Times what a station's decode worker does once a burst's last sample is in: the tracked receive that gives the datagrams. One line per format (dense, densest, mid, long, first contact), best and median over
/// SM_BENCH_REPS receives (default 10; SM_BENCH_CASE keeps the cases whose name contains it), against the burst's airtime. It asserts nothing about time. Set SM_BENCH=1 and run it in Release:
/// <c>dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.ReceiveLatencyBenchmark</c>
/// (the output goes to the console and, when SM_BENCH_OUT names a file, is appended there). The captures are the stages benchmark's, so the figures compare with it.
/// </summary>
public class ReceiveLatencyBenchmark
{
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

    [Fact]
    public void Time_From_The_Last_Sample_To_The_Datagrams()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_BENCH") != "1", "set SM_BENCH=1 to time the receive per format (prints figures, asserts none)");
        int reps = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_REPS"), out int r) && r > 0 ? Math.Max(3, r) : 10;
        TrackedReceiverBenchmark.Say($"receive latency: {reps} receives a case, cores {Environment.ProcessorCount}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, {Environment.Version}, load {File.ReadAllText("/proc/loadavg").Trim()}");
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
            var headerBits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, headerBits);
            var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
            var receiver = new TrackedReceiver();
            PayloadReceiveResult result = default;
            for (int i = 0; i < 2; i++)
            {
                result = receiver.Receive(capture, start, burst.Header, headerBits, payload);
            }

            var times = new double[reps];
            for (int i = 0; i < reps; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                receiver.Receive(capture, start, burst.Header, headerBits, payload);
                times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }

            Array.Sort(times);
            double airtime = burst.Length / 48000.0;
            TrackedReceiverBenchmark.Say($"[{c.Name}] airtime {airtime:F3} s, check {result.CheckPassed}, passes {receiver.Passes}, first check {receiver.FirstCheckStage}: best {times[0]:F0} ms ({times[0] / (airtime * 1000):F3} of airtime), median {times[reps / 2]:F0} ms ({times[reps / 2] / (airtime * 1000):F3}), worst {times[^1]:F0} ms");
            Stages(c, burst, capture, start, headerBits, payload, airtime, reps);
        }
    }

    private static void Stages(Case c, TestBurst burst, float[] capture, int start, byte[] headerBits, byte[] payload, double airtime, int reps)
    {
        var stageTicks = new long[(int)ReceiveStage.Count];
        var phaseTicks = new long[8];
        var staged = new TrackedReceiver
        {
            StageTicks = stageTicks,
            TrackerPhaseTicks = phaseTicks,
            RoundLog = new List<RoundOutcome>(),
        };
        PayloadReceiveResult result = default;
        for (int i = 0; i < 2; i++)
        {
            result = staged.Receive(capture, start, burst.Header, headerBits, payload);
        }

        Array.Clear(stageTicks);
        Array.Clear(phaseTicks);
        long w0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < reps; i++)
        {
            result = staged.Receive(capture, start, burst.Header, headerBits, payload);
        }

        double wall = Stopwatch.GetElapsedTime(w0).TotalMilliseconds / reps;
        double scale = 1000.0 / (Stopwatch.Frequency * reps);
        double ToMs(ReceiveStage s) => stageTicks[(int)s] * scale;
        TrackedReceiverBenchmark.Say($"[{c.Name}] stages, {reps} receives averaged, check {result.CheckPassed}, passes {staged.Passes} ({staged.SymbolPasses} symbol, {staged.Passes - staged.SymbolPasses} fine), first check {staged.FirstCheckStage}, instrumented wall {wall:F1} ms ({wall / (airtime * 1000):F3} of airtime)");
        double accounted = 0;

        TrackedReceiverBenchmark.Say("  could run during arrival:");
        foreach (ReceiveStage s in new[] { ReceiveStage.SymbolResample, ReceiveStage.SymbolTransform, ReceiveStage.SymbolChannelNoise, ReceiveStage.SymbolFollow, ReceiveStage.SymbolDemap, ReceiveStage.SymbolScatter })
        {
            double ms = ToMs(s);
            accounted += ms;
            TrackedReceiverBenchmark.Say($"    {ReceiveStageInfo.Name(s),-52} {ms,8:F2} ms  {ms / (airtime * 1000),7:F3} of airtime  ({ms / wall,6:P1} of receive)");
        }

        TrackedReceiverBenchmark.Say("  after the last sample:");
        foreach (ReceiveStage s in Enum.GetValues<ReceiveStage>())
        {
            if (s == ReceiveStage.Count || ReceiveStageInfo.DuringArrival(s))
            {
                continue;
            }

            double ms = ToMs(s);
            if (ms <= 0)
            {
                continue;
            }

            accounted += ms;
            TrackedReceiverBenchmark.Say($"    {ReceiveStageInfo.Name(s),-52} {ms,8:F2} ms  {ms / (airtime * 1000),7:F3} of airtime  ({ms / wall,6:P1} of receive)");
        }

        string[] phaseNames = ["energies and selection", "windowed transforms", "power and bootstrap channel", "grid search", "channel over all blocks (3 rounds)", "delay fit (3 rounds)", "gain (3 rounds)", "rest"];
        double phases = 0;
        for (int i = 0; i < phaseTicks.Length; i++)
        {
            double ms = phaseTicks[i] * scale;
            phases += ms;
        }

        if (phases > 0)
        {
            TrackedReceiverBenchmark.Say($"    {"fine round: block tracker (all phases)",-52} {phases,8:F2} ms  {phases / (airtime * 1000),7:F3} of airtime  ({phases / wall,6:P1} of receive)");
            TrackedReceiverBenchmark.Say("      phases: " + string.Join(", ", phaseNames.Select((n, i) => $"{n} {phaseTicks[i] * scale:F2}")));
            accounted += phases;
        }

        TrackedReceiverBenchmark.Say($"  total accounted {accounted:F1} ms ({accounted / (airtime * 1000):F3} of airtime), unaccounted {wall - accounted:F1} ms");
    }

    /// <summary>
    /// As the first benchmark with several bursts being received at once, as a station with that many decode workers does (SM_BENCH_WORKERS, default 4, one receiver each, all starting together): the receive time of every burst, so
    /// the figure for a loaded board. Prints the best, median and worst over every receive of every worker.
    /// </summary>
    [Fact]
    public void Time_With_Several_Bursts_Queued()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_BENCH") != "1", "set SM_BENCH=1 to time the receive per format with several bursts at once (prints figures, asserts none)");
        int reps = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_REPS"), out int r) && r > 0 ? Math.Max(3, r) : 10;
        int workers = int.TryParse(Environment.GetEnvironmentVariable("SM_BENCH_WORKERS"), out int w) && w > 0 ? w : 4;
        TrackedReceiverBenchmark.Say($"receive latency under load: {workers} workers, {reps} receives each, cores {Environment.ProcessorCount}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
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
            var headerBits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, headerBits);
            var times = new double[workers][];
            var threads = new Thread[workers];
            using var barrier = new Barrier(workers);
            for (int t = 0; t < workers; t++)
            {
                int n = t;
                times[n] = new double[reps];
                threads[n] = new Thread(() =>
                {
                    var receiver = new TrackedReceiver();
                    var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
                    receiver.Receive(capture, start, burst.Header, headerBits, payload);
                    barrier.SignalAndWait();
                    for (int i = 0; i < reps; i++)
                    {
                        long t0 = Stopwatch.GetTimestamp();
                        BlockDecodePool.NoteWorker(1);
                        try
                        {
                            receiver.Receive(capture, start, burst.Header, headerBits, payload);
                        }
                        finally
                        {
                            BlockDecodePool.NoteWorker(-1);
                        }

                        times[n][i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    }
                });
                threads[n].Start();
            }

            foreach (Thread th in threads)
            {
                th.Join();
            }

            double[] all = times.SelectMany(x => x).Order().ToArray();
            double airtime = burst.Length / 48000.0;
            TrackedReceiverBenchmark.Say($"[{c.Name}] x{workers}: best {all[0]:F0} ms ({all[0] / (airtime * 1000):F3} of airtime), median {all[all.Length / 2]:F0} ms ({all[all.Length / 2] / (airtime * 1000):F3}), worst {all[^1]:F0} ms ({all[^1] / (airtime * 1000):F3})");
        }
    }
}
