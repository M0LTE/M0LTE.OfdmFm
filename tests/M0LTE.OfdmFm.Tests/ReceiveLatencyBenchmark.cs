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
            TrackedReceiverBenchmark.Say($"[{c.Name}] airtime {airtime:F3} s, check {result.CheckPassed}, passes {receiver.Passes}: best {times[0]:F0} ms ({times[0] / (airtime * 1000):F3} of airtime), median {times[reps / 2]:F0} ms ({times[reps / 2] / (airtime * 1000):F3}), worst {times[^1]:F0} ms");
        }
    }
}
