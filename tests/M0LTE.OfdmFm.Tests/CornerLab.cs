using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The timing of BPSK and QPSK payloads (<c>PayloadPass.Clock.cs</c>; M0LTE.OfdmFm#158): weak bursts keep their timing, a far clock that is off, bends or stops is followed, a gap is carried
/// across, and x says where each symbol stood. The bursts are seeded, seeds 1 to 8, in white noise.
/// </summary>
public class CornerLab
{
    private const int Pad = 2400;
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>A burst as a far clock gives it (<paramref name="late"/>: how late the capture runs, in seconds, at a time from the burst's first training sample), in white noise of <paramref name="snrDb"/> on each of the payload's carriers.</summary>
    private static (float[] Capture, int Start) Heard(TestBurst burst, double snrDb, int seed, Func<double, double> late)
    {
        var padded = new float[burst.Audio.Length + (2 * Pad)];
        burst.Audio.CopyTo(padded, Pad);
        int start = Pad + burst.Lead;
        const int Knots = 401;
        var times = new double[Knots];
        var delays = new double[Knots];
        double from = -(double)start / BurstRenderer.SampleRate;
        double seconds = padded.Length / (double)BurstRenderer.SampleRate;
        for (int i = 0; i < Knots; i++)
        {
            times[i] = from + (seconds * i / (Knots - 1));
            delays[i] = -late(times[i]);
        }

        var capture = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, times, delays, start, capture);
        var rng = new Random((seed * 7919) + 5);
        double sigma = SuddenBench.Sigma(burst.Header.Format, snrDb);
        for (int i = 0; i < capture.Length; i++)
        {
            double u = 1.0 - rng.NextDouble();
            capture[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * rng.NextDouble()));
        }

        return (capture, start);
    }

    private static TestBurst Burst(int format, int bytes, int seed, int symbols = 0)
    {
        var datagram = new byte[bytes];
        new Random((seed * 1000) + format).NextBytes(datagram);
        return TestBurst.Data(2, 1, format, [datagram], symbols: symbols);
    }

    private static double Middle(int symbol) => (symbol + 0.5) * Sym / BurstRenderer.SampleRate;

    /// <summary>How far each payload symbol's delay is from the far clock's, seconds, once the constant the channel estimate takes up (the mean over the opening) is off both.</summary>
    private static double[] Errors(TrackedReceiver receiver, Func<double, double> late)
    {
        double[] found = receiver.Curve.ToArray();
        int known = receiver.KnownSymbols;
        double[] error = [.. found.Select((d, k) => d - late(Middle(k)))];
        double shared = error.Take(known).Average();
        return [.. error.Skip(known).Select(e => e - shared)];
    }

    [Fact]
    public void Run()
    {
        string[] modes = (Environment.GetEnvironmentVariable("CORNER_MODES") ?? "").Split(';');
        Assert.SkipWhen(modes[0].Length == 0, "CORNER_MODES");
        string ev = Environment.GetEnvironmentVariable("CORNER_EVENTS") ?? "corner,step1,step3,stepm1,bend";
        foreach (string e in ev.Split(','))
        foreach ((int format, int bytes, double[] snrs) in new[] { (0, 300, new[] { 0.0, 3, 8 }), (5, 500, new[] { 2.0, 5, 10 }), (10, 600, new[] { 6.0, 9, 12 }), (14, 600, new[] { 8.0, 11, 15 }), (128, 100, new[] { -2.0, 2, 8 }), (142, 300, new[] { 6.0, 10 }), (192, 50, new[] { -2.0, 2, 8 }), (206, 100, new[] { 6.0, 10 }) })
        foreach (double snr in snrs)
        {
            var ok = new int[modes.Length];
            var rec = new int[modes.Length];
            var off = new int[modes.Length];
            object gate = new();
            Parallel.For(0, 80, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
            {
                int seed = 1 + (k % 8) + (100 * (k / 8));
                TestBurst burst = Burst(format, bytes, seed, symbols: 52);
                double corner = Middle(24 + (k % 16));
                double Late(double t) => e switch
                {
                    "corner" => 300e-6 * Math.Min(t, corner),
                    "corner150" => 150e-6 * Math.Min(t, corner),
                    "step1" => (60e-6 * t) + (t > corner ? 1 / 48000.0 : 0),
                    "stepm1" => (60e-6 * t) - (t > corner ? 1 / 48000.0 : 0),
                    "step3" => (60e-6 * t) + (t > corner ? 3 / 48000.0 : 0),
                    "bend" => 200e-6 * t * t / 2,
                    _ => 0,
                };
                (float[] capture, int start) = Heard(burst, snr, seed, Late);
                var receiver = new TrackedReceiver { RoundLog = [] };
                for (int m = 0; m < modes.Length; m++)
                {
                    TimingLab.Current = TimingLab.Parse(modes[m]);
                    bool d = SuddenBench.Receive(receiver, burst, capture, start).Decoded;
                    double worst = Errors(receiver, Late).Order().ToArray() is { } x ? x.Skip(3).SkipLast(3).Max(Math.Abs) : 0;
                    TimingLab.Current = null;
                    lock (gate) { ok[m] += d ? 1 : 0; rec[m] += receiver.RoundLog!.Any(r => r.Attempt >= 2) ? 1 : 0; off[m] += worst > 20e-6 ? 1 : 0; }
                }
            });
            Hostile.Say($"CORNER {e} | {format} | {snr} | decoded of 80 {string.Join(" ; ", ok)} | recovery {string.Join(" ; ", rec)} | off {string.Join(" ; ", off)}");
        }
    }

    [Fact]
    public void Collide()
    {
        string[] modes = (Environment.GetEnvironmentVariable("COLLIDE_MODES") ?? "").Split(';');
        Assert.SkipWhen(modes[0].Length == 0, "COLLIDE_MODES");
        foreach (int format in new[] { 192, 128, 140 })
        foreach (bool aligned in new[] { true, false })
        foreach (double rel in new[] { 6.0, 0.0, -3.0 })
        foreach (double level in new[] { 10.0, 25.0 })
        {
            var ok = new int[modes.Length];
            var sudden = new int[modes.Length];
            object gate = new();
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                double fraction = 0.25 * (1 + (k % 3));
                TestBurst a = SuddenBench.Burst(format, 2, (format * 100_000) + k);
                TestBurst b = SuddenBench.Burst(format, 3, (format * 100_000) + 50_000 + k, 64, 64);
                int off = aligned ? 0 : new Random(k).Next(0, Sym);
                float[] capture = (float[])a.Audio.Clone();
                Array.Resize(ref capture, a.Audio.Length + 2400);
                int known = StandardFormats.OpeningSymbols(format);
                int at = a.Lead + (known * Sym) + (int)(fraction * a.Header.PayloadSymbols * Sym) + off;
                double g = Math.Pow(10, rel / 20);
                for (int i = 0; at + i < a.Audio.Length && b.Lead + i < b.Audio.Length; i++)
                {
                    capture[at + i] += (float)(b.Audio[b.Lead + i] * g);
                }

                double sigma = SuddenBench.Sigma(format, (format == 140 ? 1.5 : -4.5) + level);
                var rng = new Random((k * 31) + 7);
                for (int i = 0; i < capture.Length; i++)
                {
                    capture[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()));
                }

                var receiver = new TrackedReceiver();
                for (int m = 0; m < modes.Length; m++)
                {
                    TimingLab.Current = TimingLab.Parse(modes[m]);
                    SuddenBench.Heard h = SuddenBench.Receive(receiver, a, capture, a.Lead);
                    TimingLab.Current = null;
                    bool su = PayloadReceiver.IsSudden(h.Miss, h.Known);
                    lock (gate) { ok[m] += h.Decoded ? 1 : 0; sudden[m] += su ? 1 : 0; }
                }
            });
            Hostile.Say($"COLLIDE {format} | {(aligned ? "aligned" : "random")} | {rel} dB | +{level} | decoded of 200 {string.Join(" ; ", ok)} | sudden {string.Join(" ; ", sudden)}");
        }
    }
}
