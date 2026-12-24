using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158): the payload receiver over every kind of clock and path its timing must hold, one row a case: steady clocks at the weakest levels, offsets, the clock of a
/// radio just keyed up (read off a recording in this repository), bends, lost samples, moving echoes, fades, impulses, dropouts and bursts on top. Each burst is received at its true start with its true header. Rows name formats by the first list's numbers (see <see cref="FirstList"/>), as the tables of M0LTE.OfdmFm#178 do.
/// The rows are seeded, so a build is set beside another by running the same rows in both; the last column is one character a burst (0 not decoded, 1 decoded at the first attempt, 2 and 3 by the last resorts), so bursts only one of them decodes can be counted.
/// <para>Set <c>TRIAL_ROWS</c> to a pattern on the row's name ("." for all) and <c>TRIAL_THREADS</c> to the seeds run side by side. <c>SM_HOSTILE_OUT</c> names a file for the rows.</para>
/// </summary>
public class ClockTrial
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Pad = 2400;

    // The far clock of Recordings/identification-not-decoded.wav as the receiver read it off the recording: microseconds late at each symbol's middle, 320 to 1230 ppm within three symbols of key-up.
    internal static readonly double[] KeyUp = [-149.6, -135.8, -113.5, -63.4, -9.2, 44.6, 95.7, 143.5, 189.2, 232.7, 273.1, 311.3, 346.5, 380.3, 411.7, 443.1, 473.8, 438.0, 410.0, 376.9, 350.2, 324.9, 301.3, 278.4, 257.0, 236.7, 215.7, 194.8, 172.6];

    internal static Func<double, double> Recorded(double scale) => t =>
    {
        double at = (t / (Sym / 48000.0)) - 0.5;
        int n = KeyUp.Length;
        double v = at <= 0 ? KeyUp[0] : at >= n - 1 ? KeyUp[n - 1] + ((at - (n - 1)) * (KeyUp[n - 1] - KeyUp[n - 9]) / 8) : KeyUp[(int)at] + ((at - (int)at) * (KeyUp[(int)at + 1] - KeyUp[(int)at]));
        return scale * v * 1e-6;
    };

    private static string Env(string n, string f) => Environment.GetEnvironmentVariable(n) is { Length: > 0 } v ? v : f;

    private sealed record Row(string Name, Func<int, (float[] Audio, List<(int Start, TestBurst Burst)> Bursts)> Make);

    private static Row Weak(string tag, int format, int bytes, double level, double ppm = 0, double bendPpmPerSecond = 0, Func<double, double>? late = null, int perSeed = 25)
    {
        Func<double, double>? l = ppm == 0 && bendPpmPerSecond == 0 && late is null ? null : t => (ppm * 1e-6 * t) + (0.5e-6 * bendPpmPerSecond * t * t) + (late?.Invoke(t) ?? 0);
        return new Row($"{tag} {format}/{bytes} {level.ToString(CultureInfo.InvariantCulture)}", seed =>
        {
            TimingBench.Laid laid = TimingBench.Build(new TimingBench.Case("flat-lp8"), FirstList.Old(format), bytes, level, seed, perSeed, 0, 0, false, l);
            return (laid.Audio, laid.Bursts);
        });
    }

    private static readonly (int Format, double Threshold)[] Set = [(0, -4), (5, 0), (10, 4), (14, 7), (128, -4.5), (142, 4), (192, -4.5), (206, 4), (224, -4.5)];

    private static int BytesFor(int format, int symbols) => PayloadCodec.Capacity(format, symbols) - PayloadCodec.AddressBlockSize(1, false) - 6;

    private static Row Path(string what, int format, double above, int perSeed = 15, int symbols = 52) => new($"{(symbols == 52 ? "path" : "long")}-{what} {format} +{above}", seed =>
    {
        var all = new List<float>();
        var bursts = new List<(int, TestBurst)>();
        double th = Set.Single(x => x.Format == format).Threshold;
        for (int n = 0; n < perSeed; n++)
        {
            int k = (seed * 1000) + n;
            var datagram = new byte[BytesFor(FirstList.Old(format), symbols)];
            new Random((k * 1000) + format).NextBytes(datagram);
            TestBurst burst = TestBurst.Data(2, 1, FirstList.Old(format), [datagram], symbols: symbols);
            var rng = new Random(k + 17);
            double ppm = 200 * (rng.NextDouble() - 0.5);
            double corner = (24 + (n % 16)) * Sym / 48000.0;
            Func<double, double> late = what switch
            {
                "slip1" => t => (60e-6 * t) + (t > corner ? 1 / 48000.0 : 0),
                "slip-3" => t => (60e-6 * t) - (t > corner ? 3 / 48000.0 : 0),
                "slip3" => t => (60e-6 * t) + (t > corner ? 3 / 48000.0 : 0),
                "slip6" => t => (60e-6 * t) + (t > corner ? 6 / 48000.0 : 0),
                "stop300" => t => 300e-6 * Math.Min(t, corner),
                "key" => Recorded(1),
                _ => t => ppm * 1e-6 * t,
            };
            (float[] c, int start) = Heard(burst, th + above, k, late, (s, st) => Hurt(what, s, st, FirstList.Old(format), rng, k));
            bursts.Add((all.Count + start, burst));
            all.AddRange(c);
        }

        return ([.. all], bursts);
    });

    private static void Hurt(string what, float[] s, int st, int format, Random rng, int k)
    {
        double sig = BurstRenderer.RmsFull;
        int from = st + (StandardFormats.OpeningSymbols(format) * Sym);
        double ph = rng.NextDouble() * 6.28, f = 200 + (rng.NextDouble() * 1000), ph2 = rng.NextDouble() * 6.28;
        void Echo(int samples, double g, double hz)
        {
            float[] o = (float[])s.Clone();
            for (int i = samples; i < s.Length; i++)
            {
                s[i] = (float)(o[i] + (g * Math.Sin((2 * Math.PI * hz * i / 48000) + ph) * o[i - samples]));
            }
        }

        void Fade(double depth, double hz)
        {
            for (int i = 0; i < s.Length; i++)
            {
                s[i] *= (float)Math.Abs(1 + (depth * Math.Sin((2 * Math.PI * hz * i / 48000) + ph)));
            }
        }

        void Burst(int count, int length, double size, int first)
        {
            for (int h = 0; h < count; h++)
            {
                int a = first + rng.Next(Math.Max(1, s.Length - first - length));
                for (int j = 0; j < length && a + j < s.Length; j++)
                {
                    s[a + j] += (float)(size * sig * (rng.NextDouble() - 0.5));
                }
            }
        }

        switch (what)
        {
            case "echo10-5": Echo(10, 0.7, 5); break;
            case "echo10-1": Echo(10, 0.7, 1); break;
            case "echo30-5": Echo(30, 0.4, 5); break;
            case "fade20": Fade(0.9, 20); break;
            case "fade3": Fade(0.95, 3); break;
            case "impulses": Burst(24, 240, 6, from); break;
            case "strong": Burst(6, 480, 20, from); break;
            case "openhit": { int a = st + rng.Next(from - st - 480); for (int j = 0; j < 480; j++) { s[a + j] += (float)(4 * sig * (rng.NextDouble() - 0.5)); } Burst(6, 480, 8, from); break; }
            case "dropout": for (int h = 0; h < 3; h++) { int a = from + rng.Next(Math.Max(1, s.Length - from)); int len = rng.Next(Sym / 2, 3 * Sym); for (int j = 0; j < len && a + j < s.Length; j++) { s[a + j] *= 0.03f; } } break;
            case "tone": for (int i = from + (10 * Sym); i < s.Length; i++) { s[i] += (float)(sig * Math.Sin((2 * Math.PI * f * i / 48000) + ph2)); } break;
            case "gapnoise": { int a = from + (15 * Sym) + rng.Next(Sym); for (int i = a; i < a + (12 * Sym) && i < s.Length; i++) { s[i] = (float)(4 * sig * (rng.NextDouble() - 0.5)); } break; }
            case "over6": case "over0": case "line0": case "over-3":
            {
                TestBurst b = SuddenBench.Burst(format, 3, (format * 100_000) + 50_000 + k, 64, 64);
                double g = what switch { "over6" => 2, "over-3" => 0.7079, _ => 1 };
                int at = from + ((13 * (1 + (k % 3))) * Sym) + (what == "line0" ? 0 : rng.Next(Sym));
                for (int i = 0; at + i < s.Length - Pad && b.Lead + i < b.Audio.Length; i++) { s[at + i] += (float)(g * b.Audio[b.Lead + i]); }
                break;
            }
        }
    }

    private static (float[], int) Heard(TestBurst burst, double snrDb, int seed, Func<double, double> late, Action<float[], int> hurt)
    {
        var padded = new float[burst.Audio.Length + (2 * Pad)];
        burst.Audio.CopyTo(padded, Pad);
        int start = Pad + burst.Lead;
        const int Knots = 1601;
        var times = new double[Knots];
        var delays = new double[Knots];
        double from = -(double)start / 48000;
        double seconds = padded.Length / 48000.0;
        for (int i = 0; i < Knots; i++) { times[i] = from + (seconds * i / (Knots - 1)); delays[i] = -late(times[i]); }
        var capture = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, times, delays, start, capture);
        hurt(capture, start);
        var rng = new Random((seed * 7919) + 5);
        double sigma = SuddenBench.Sigma(burst.Header.Format, snrDb);
        for (int i = 0; i < capture.Length; i++) { capture[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble())); }
        return (capture, start);
    }

    private static IEnumerable<Row> Rows()
    {
        foreach ((int f, int b, double l) in new[] { (192, 20, -22.0), (192, 20, -21), (192, 128, -22), (192, 128, -21), (224, 20, -26), (224, 20, -25), (224, 128, -26), (160, 20, -18), (160, 128, -19), (128, 20, -15), (128, 128, -15), (204, 20, -15), (204, 128, -15), (96, 20, -10), (0, 400, -3), (5, 700, 1), (10, 1300, 4) })
        {
            yield return Weak("steady", f, b, l);
        }

        foreach ((int f, int b, double l) in new[] { (192, 20, -21.0), (192, 128, -21), (224, 20, -24), (224, 128, -25), (160, 20, -18), (128, 20, -14), (204, 20, -14), (10, 1300, 4) })
        foreach (double ppm in new[] { 100.0, 300, -300 })
        {
            yield return Weak($"ppm{ppm}", f, b, l, ppm);
        }

        foreach (double scale in new[] { 1, 0.5, -0.5, 0.25 })
        foreach ((int f, int b, double l) in new[] { (192, 20, -21.0), (192, 20, -19), (204, 20, -14), (204, 20, -12), (224, 20, -23), (224, 20, -21), (160, 20, -17), (160, 20, -15), (128, 20, -14), (128, 20, -12), (96, 20, -9), (0, 128, -2), (10, 400, 6) })
        {
            yield return Weak($"key{scale.ToString(CultureInfo.InvariantCulture)}", f, b, l, late: Recorded(scale));
        }

        foreach (double rate in new[] { 100.0, 300, -300, 1000 })
        foreach ((int f, int b, double l) in new[] { (192, 20, -20.0), (192, 128, -20), (204, 128, -14), (204, 128, -13), (224, 20, -24), (160, 128, -17), (128, 128, -14), (10, 1300, 5) })
        {
            yield return Weak($"bend{rate}", f, b, l, bendPpmPerSecond: rate);
        }

        foreach (string what in new[] { "clean", "echo10-5", "echo10-1", "echo30-5", "fade20", "fade3", "impulses", "strong", "openhit", "dropout", "tone", "gapnoise", "over6", "over0", "line0", "over-3", "slip1", "slip3", "slip-3", "slip6", "stop300", "key" })
        foreach ((int f, double _) in Set)
        foreach (double above in new[] { 5.0, 12 })
        {
            yield return Path(what, f, above);
        }

        // The longest bursts, for what one that cannot be read costs: too weak by a little and by a lot, a moving echo, and a stronger burst on top.
        foreach ((string what, double above) in new[] { ("clean", -1.0), ("clean", -3), ("clean", -10), ("echo10-1", 5), ("over6", 5) })
        foreach (int f in new[] { 0, 10, 14, 142, 206 })
        {
            yield return Path(what, f, above, perSeed: 2, symbols: 252);
        }
    }

    [Fact]
    public void Run()
    {
        string rows = Env("TRIAL_ROWS", "");
        Assert.SkipWhen(rows.Length == 0, "set TRIAL_ROWS");
        var want = new System.Text.RegularExpressions.Regex(rows);
        foreach (Row row in Rows().Where(r => want.IsMatch(r.Name)))
        {
            var marks = new string[9];
            long passes = 0;
            long ticks = 0;
            var worst = new long[9];
            int bursts = 0;
            Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Env("TRIAL_THREADS", "4"), CultureInfo.InvariantCulture) }, seed =>
            {
                (float[] audio, List<(int Start, TestBurst Burst)> made) = row.Make(seed);
                var receiver = new TrackedReceiver();
                var mark = new char[made.Count];
                for (int i = 0; i < made.Count; i++)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    mark[i] = SuddenBench.Receive(receiver, made[i].Burst, audio, made[i].Start).Decoded ? receiver.FirstCheckStage switch { "steady filter" => '2', "old follower" => '3', _ => '1' } : '0';
                    long took = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                    Interlocked.Add(ref ticks, took);
                    worst[seed] = Math.Max(worst[seed], took);
                    Interlocked.Add(ref passes, receiver.SymbolPasses);
                }

                marks[seed] = new string(mark);
                Interlocked.Add(ref bursts, made.Count);
            });
            string all = string.Concat(marks);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"ROW {row.Name} | {bursts} | {all.Count(c => c != '0')} | {(double)passes / bursts:F1} | {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / bursts:F0} | {all} | worst {worst.Max() * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms"));
        }
    }
}
