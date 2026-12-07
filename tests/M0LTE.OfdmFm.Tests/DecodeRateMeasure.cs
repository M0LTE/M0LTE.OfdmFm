using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Decode success of the tracked receiver per run, for comparing two builds of the receiver at each format's own threshold and on a drifting clock: set SM_RATE_PLAN to a file of lines "format symbols ppm drift snr" and
/// run in Release: <c>dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.DecodeRateMeasure</c>.
/// Each line is received at seeds 1 to SM_RATE_SEEDS (default 32), the seed being the noise's; one result line a run goes to the console and to the file SM_RATE_OUT.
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
                float[] capture = Impair(burst, ppm, drift, snr, seed);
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

    // As TrackedReceiverBenchmark.Impair, with the noise's seed given.
    private static float[] Impair(TestBurst burst, double ppm, double driftPpmPerSecond, double snrDb, int seed)
    {
        const int Pad = TrackedReceiverBenchmark.Pad;
        float[] audio = burst.Audio;
        var padded = new float[audio.Length + (2 * Pad)];
        audio.CopyTo(padded, Pad);
        double power = 0;
        foreach (float v in audio)
        {
            power += (double)v * v;
        }

        double sigma = Math.Sqrt(power / audio.Length) / Math.Pow(10, snrDb / 20);
        int count = (int)Math.Ceiling(audio.Length / (double)BurstRenderer.SymbolSamples) + 1;
        var knots = new double[count];
        var delays = new double[count];
        for (int i = 0; i < count; i++)
        {
            double t = i * BurstRenderer.SymbolSamples / BurstRenderer.SampleRate;
            knots[i] = t;
            delays[i] = (ppm * 1e-6 * t) + (driftPpmPerSecond * 1e-6 * t * t / 2);
        }

        var output = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, knots, delays, Pad + burst.Lead, output);
        var rng = new Random(seed);
        for (int i = 0; i < output.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            output[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }

        return output;
    }
}
