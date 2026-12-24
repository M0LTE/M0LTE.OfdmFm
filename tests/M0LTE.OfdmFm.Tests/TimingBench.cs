using System.Diagnostics;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158): what the payload's timing follower costs and gains. Bursts of one format are laid in a long stream of noise, through the simulator's filters, and each is
/// received at its true start with its true header, so the payload receiver is scored alone. The stream is built as the reach investigation built it (M0LTE.OfdmFm#153), so the figures sit beside its tables.
/// <para>Set <c>TIMING_BENCH</c> to <c>payload</c> (the tables) or <c>cases</c> (the prototype's tracked-receive cases and drifting bursts of BPSK and QPSK formats, one line each). For the tables,
/// <c>TIMING_FORMATS</c>, <c>TIMING_BYTES</c>, <c>TIMING_CASES</c>, <c>TIMING_PPM</c> (the far clock's offset), <c>TIMING_BEND</c> (how far its rate moves over the burst, ppm) and <c>TIMING_OFFSETS</c>
/// (start errors in samples) are comma lists, <c>TIMING_LEVELS</c> is from:to:step, <c>TIMING_NOISE=white</c> swaps the FM-shaped noise for white noise of the same density at 1 kHz,
/// <c>TIMING_BURSTS</c> is the bursts per seed (default 25: 200 a point over seeds 1 to 8) and <c>TIMING_THREADS</c> the seeds run side by side.</para>
/// </summary>
public class TimingBench
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int WarmSamples = 6 * 48000;
    private static readonly double WhiteShare = Math.Sqrt(12.53 / 1348.4);

    internal sealed record Case(string Name, double? TxHighPass = null, double? RxHighPass = null, double? RxLowPass = 8000);

    private static readonly Case[] Cases =
    [
        new("flat-lp8"),
        new("flat-wide", RxLowPass: null),
        new("txhp300-lp8", TxHighPass: 300),
        new("rxhp300-lp8", RxHighPass: 300),
        new("txhp400-lp8", TxHighPass: 400),
        new("rxhp400-lp8", RxHighPass: 400),
    ];

    private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    private static double[] Numbers(string name, string fallback) => [.. Env(name, fallback).Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture))];

    private static double[] Levels()
    {
        string[] p = Env("TIMING_LEVELS", "-21:-13:1").Split(':');
        double from = double.Parse(p[0], CultureInfo.InvariantCulture);
        double to = double.Parse(p[1], CultureInfo.InvariantCulture);
        double step = p.Length > 2 ? double.Parse(p[2], CultureInfo.InvariantCulture) : 1;
        var list = new List<double>();
        for (double v = from; v <= to + 1e-9; v += step)
        {
            list.Add(v);
        }

        return [.. list];
    }

    /// <summary>The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive: 0.004 rms of the sim's FM-shaped noise is 60.36 dB.</summary>
    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static void AddNoise(float[] s, int seed, double rms, bool white)
    {
        if (!white)
        {
            new FmNoise(seed, rms).AddTo(s);
            return;
        }

        var rng = new Random(seed);
        double sigma = rms * WhiteShare;
        for (int i = 0; i < s.Length; i++)
        {
            double u = 1.0 - rng.NextDouble();
            double v = rng.NextDouble();
            s[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * v));
        }
    }

    /// <summary>The audio as a far station whose clock runs <paramref name="ppm"/> fast or slow, and whose rate moves by <paramref name="bendPpm"/> more from the first sample to the last, gives it.</summary>
    private static float[] Clocked(float[] audio, double ppm, double bendPpm, int lead = 0, Func<double, double>? late = null)
    {
        if (ppm == 0 && bendPpm == 0 && late is null)
        {
            return audio;
        }

        var padded = new float[audio.Length + 600];
        audio.CopyTo(padded, 0);
        double seconds = padded.Length / 48000.0;
        int knots = late is null ? 65 : 401;
        var times = new double[knots];
        var delays = new double[knots];
        for (int i = 0; i < knots; i++)
        {
            double t = seconds * i / (knots - 1);
            times[i] = t;
            delays[i] = (ppm * 1e-6 * t) + (0.5 * bendPpm * 1e-6 * t * t / seconds) - (late?.Invoke(t - (lead / 48000.0)) ?? 0);
        }

        var output = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, times, delays, BurstRenderer.DefaultLeadSamples, output);
        return output.AsSpan(0, audio.Length).ToArray();
    }

    internal sealed class Laid
    {
        public float[] Audio = [];
        public List<(int Start, TestBurst Burst)> Bursts = [];
    }

    internal static Laid Build(Case c, int format, int bytes, double levelDb, int seed, int bursts, double ppm, double bendPpm, bool white, Func<double, double>? late = null)
    {
        var rng = new Random((seed * 7919) + 13);
        var made = new List<(int At, TestBurst Burst, float[] Tx)>();
        int at = WarmSamples;
        for (int b = 0; b < bursts; b++)
        {
            var datagram = new byte[bytes];
            new Random((seed * 1000) + b).NextBytes(datagram);
            TestBurst burst = TestBurst.Data(2, 1, format, [datagram]);
            var tx = new float[burst.Audio.Length + 2400];
            burst.Audio.CopyTo(tx, 0);
            if (c.TxHighPass is { } hp)
            {
                new HighPass(hp).Process(tx);
            }

            at += rng.Next(0, 4096);
            made.Add((at, burst, Clocked(tx, ppm, bendPpm, burst.Lead, late)));
            at += burst.Audio.Length + 96000;
        }

        var s = new float[at + 48000];
        var stream = new Laid { Audio = s };
        foreach ((int start, TestBurst burst, float[] tx) in made)
        {
            for (int i = 0; i < tx.Length && start + i < s.Length; i++)
            {
                s[start + i] += tx[i];
            }

            stream.Bursts.Add((start + burst.Lead, burst));
        }

        AddNoise(s, (seed * 104729) + 7, NoiseFor(levelDb), white);
        if (c.RxHighPass is { } rxHp)
        {
            new HighPass(rxHp).Process(s);
        }

        if (c.RxLowPass is { } rxLp)
        {
            new Filter(rxLp).Process(s);
        }

        return stream;
    }

    [Fact]
    public void Run()
    {
        string part = Env("TIMING_BENCH", "");
        Assert.SkipWhen(part.Length == 0, "set TIMING_BENCH");
        if (part == "payload")
        {
            Payloads();
        }
        else if (part == "cases")
        {
            VectorCases();
        }
    }

    private void Payloads()
    {
        int threads = int.Parse(Env("TIMING_THREADS", "6"), CultureInfo.InvariantCulture);
        int perSeed = int.Parse(Env("TIMING_BURSTS", "25"), CultureInfo.InvariantCulture);
        bool white = Env("TIMING_NOISE", "fm") == "white";
        double[] bends = Numbers("TIMING_BEND", "0");
        Hostile.Say("TIMING case | noise | format | bytes | symbols | ppm | bend ppm | start error | level | bursts | decoded | rms error of the delay followed in the payload, us | mean symbol passes | receive ms a burst | decoded by seed | came to drift recovery | decoded by it");
        foreach (string cn in Env("TIMING_CASES", "flat-lp8").Split(','))
        foreach (double format in Numbers("TIMING_FORMATS", "416"))
        foreach (double bytes in Numbers("TIMING_BYTES", "20"))
        foreach (double ppm in Numbers("TIMING_PPM", "0"))
        foreach (double bend in bends)
        foreach (double offset in Numbers("TIMING_OFFSETS", "0"))
        foreach (double level in Levels())
        {
            Case c = Cases.Single(x => x.Name == cn);
            int ok = 0;
            var bySeed = new int[9];
            double err = 0;
            long passes = 0;
            long ticks = 0;
            int recovered = 0;
            int recovery = 0;
            int n = 0;
            int symbols = 0;
            object gate = new();
            Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = threads }, seed =>
            {
                Laid laid = Build(c, (int)format, (int)bytes, level, seed, perSeed, ppm, bend, white);
                var receiver = new TrackedReceiver { RoundLog = [] };
                foreach ((int start, TestBurst b) in laid.Bursts)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    bool decoded = SuddenBench.Receive(receiver, b, laid.Audio, start + (int)offset).Decoded;
                    long t = Stopwatch.GetTimestamp() - t0;
                    double seconds = (b.Audio.Length + 3000) / 48000.0;
                    double e = RmsError(receiver.Curve, receiver.KnownSymbols, k =>
                    {
                        double at = (b.Lead - BurstRenderer.DefaultLeadSamples + ((k + 0.5) * Sym)) / 48000.0;
                        return -((ppm * 1e-6 * at) + (0.5 * bend * 1e-6 * at * at / seconds));
                    });
                    lock (gate)
                    {
                        n++;
                        symbols = b.Header.PayloadSymbols;
                        ok += decoded ? 1 : 0;
                        bySeed[seed] += decoded ? 1 : 0;
                        err += e * e;
                        passes += receiver.SymbolPasses;
                        ticks += t;
                        recovery += receiver.RoundLog!.Any(x => x.Attempt >= 2) ? 1 : 0;
                        recovered += receiver.FirstCheckStage is "symbol loop recovery" or "symbol loop rerun" ? 1 : 0;
                    }
                }
            });
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TIMING {cn} | {(white ? "white" : "fm")} | {format} | {bytes} | {symbols} | {ppm} | {bend} | {offset} | {level} | {n} | {ok} | {Math.Sqrt(err / n) * 1e6:F1} | {(double)passes / n:F1} | {ticks * 1000.0 / Stopwatch.Frequency / n:F1} | {string.Join(",", bySeed.Skip(1))} | {recovery} | {recovered}"));
        }
    }

    /// <summary>The rms distance of the payload's part of a delay curve from the far clock's own (to a constant, which the channel estimate takes up).</summary>
    private static double RmsError(ReadOnlySpan<double> curve, int known, Func<int, double> expected)
    {
        int count = curve.Length - known;
        if (count <= 0)
        {
            return 0;
        }

        double mean = 0;
        for (int k = known; k < curve.Length; k++)
        {
            mean += curve[k] - expected(k);
        }

        mean /= count;
        double sum = 0;
        for (int k = known; k < curve.Length; k++)
        {
            double d = curve[k] - expected(k) - mean;
            sum += d * d;
        }

        return Math.Sqrt(sum / count);
    }

    // The prototype's tracked-receive cases (clock offsets, drifts and steps at every constellation) and drifting bursts of the formats the clock filter follows, one line each.
    private void VectorCases()
    {
        var receiver = new TrackedReceiver { RoundLog = [] };
        var payload = new byte[20000];
        Hostile.Say("CASE name | ppm, drift ppm/s, step | prototype: check, symbol passes, passes | check, symbol passes, passes, first stage, largest last-pass delay us, largest residual by pass us");
        var list = new List<(string Name, string Clock, float[] Capture, int Start, BurstHeader Header, byte[] Bits, string Proto)>();
        foreach (TrackedCase c in TrackedVectors.Cases.Value)
        {
            list.Add((c.Name, string.Create(CultureInfo.InvariantCulture, $"{c.Ppm}, {c.Drift}, {c.HasStep}"), c.Capture, c.Start, c.Header, c.HeaderBits, $"{c.Check}, {c.SymbolPasses}, {c.Passes}"));
        }

        foreach ((int format, int symbols, double ppm, double drift, double snr) in new[] { (27, 52, 250.0, 40.0, 48.0), (0, 52, 250.0, 40.0, 12.0), (0, 52, -300.0, 0.0, 6.0), (0, 52, 950.0, 0.0, 12.0), (0, 252, 150.0, 200.0, 6.0), (5, 52, 250.0, 40.0, 12.0), (5, 52, -300.0, -100.0, 6.0), (10, 52, 300.0, 40.0, 8.0), (14, 52, 250.0, 40.0, 14.0), (14, 52, -300.0, 0.0, 12.0), (14, 252, -300.0, 100.0, 12.0), (416, 52, 950.0, 0.0, 10.0), (416, 252, 300.0, -100.0, 3.0), (224, 52, -300.0, 300.0, 6.0) })
        {
            int room = Math.Min(1200, PayloadCodec.Capacity(format, symbols) - PayloadCodec.AddressBlockSize(1, false) - 4);
            TestBurst burst = TestBurst.Data(1, 0, format, [TestBurst.Datagram(7, room)], symbols: symbols);
            float[] capture = TrackedReceiverBenchmark.Impair(burst, ppm, drift, snr);
            var bits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, bits);
            list.Add((string.Create(CultureInfo.InvariantCulture, $"impaired format {format}, {symbols} symbols, {snr} dB"), string.Create(CultureInfo.InvariantCulture, $"{ppm}, {drift}, False"), capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, bits, "-"));
        }

        foreach (var c in list)
        {
            PayloadReceiveResult r = receiver.Receive(c.Capture, c.Start, c.Header, c.Bits, payload);
            double last = 0;
            foreach (double d in receiver.Delays)
            {
                last = Math.Max(last, Math.Abs(d));
            }

            string residuals = string.Join(" ", receiver.RoundLog!.Where(x => x.Kind == RoundKind.SymbolPass).Select(x => (x.LargestResidual * 1e6).ToString("F1", CultureInfo.InvariantCulture)));
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"CASE {c.Name} | {c.Clock} | {c.Proto} | {r.CheckPassed}, {receiver.SymbolPasses}, {receiver.Passes}, {receiver.FirstCheckStage}, {last * 1e6:F2}, [{residuals}]"));
        }
    }
}
