using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Decode success of the tracked receiver per run, for comparing two builds of the receiver at each format's own threshold and on a drifting clock: set SM_RATE_PLAN to a file of lines "format symbols ppm drift snr" and
/// run in Release: <c>dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.DecodeRateMeasure</c>.
/// Each line is received at seeds 1 to SM_RATE_SEEDS (default 32), the seed being the noise's; one result line a run goes to the console and to the file SM_RATE_OUT.
/// The plan used for the comparison in the pull request is docs/decode-rate-plan.txt (each line's level is a format's threshold on the drifting and steady clocks, or 30, 40 and 50 where there is none).
/// It asserts nothing: it is a measurement.
/// </summary>
public class DecodeRateMeasure
{
    [Fact]
    public void Receive_Every_Planned_Burst_At_Every_Seed()
    {
        string? plan = Environment.GetEnvironmentVariable("SM_RATE_PLAN");
        Assert.SkipWhen(string.IsNullOrEmpty(plan), "set SM_RATE_PLAN=<file> to measure decode success (prints figures, asserts none)");
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_RATE_SEEDS"), out int s) && s > 0 ? s : 32;
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_RATE_THREADS"), out int t) && t > 0 ? t : 6;
        string? outPath = Environment.GetEnvironmentVariable("SM_RATE_OUT");
        object gate = new();
        var receivers = new ThreadLocal<TrackedReceiver>(() => new TrackedReceiver());
        foreach (string line in File.ReadAllLines(plan!))
        {
            string[] w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length != 5)
            {
                continue;
            }

            int format = int.Parse(w[0], CultureInfo.InvariantCulture);
            int symbols = int.Parse(w[1], CultureInfo.InvariantCulture);
            double ppm = double.Parse(w[2], CultureInfo.InvariantCulture);
            double drift = double.Parse(w[3], CultureInfo.InvariantCulture);
            double snr = double.Parse(w[4], CultureInfo.InvariantCulture);
            int room = Math.Min(1200, PayloadCodec.Capacity(format, symbols) - PayloadCodec.AddressBlockSize(1, false) - 4);
            TestBurst burst = TestBurst.Data(1, 0, format, [TestBurst.Datagram(7, room)], symbols: symbols);
            var headerBits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, headerBits);
            var results = new string[seeds];
            Parallel.For(1, seeds + 1, new ParallelOptions { MaxDegreeOfParallelism = threads }, seed =>
            {
                float[] capture = TrackedReceiverBenchmark.Impair(burst, ppm, drift, snr, seed);
                TrackedReceiver receiver = receivers.Value!;
                var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
                PayloadReceiveResult r = receiver.Receive(capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, headerBits, payload);
                results[seed - 1] = string.Create(CultureInfo.InvariantCulture,
                    $"SKIP format={format} symbols={symbols} ppm={ppm} drift={drift} snr={snr} seed={seed} check={(r.CheckPassed ? 1 : 0)} symbolpasses={receiver.SymbolPasses} passes={receiver.Passes}");
            });

            lock (gate)
            {
                foreach (string r in results)
                {
                    Console.WriteLine(r);
                }

                if (!string.IsNullOrEmpty(outPath))
                {
                    File.AppendAllLines(outPath, results, System.Text.Encoding.ASCII);
                }
            }
        }
    }
}
