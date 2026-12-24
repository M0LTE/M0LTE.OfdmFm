using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The burst search against audio that is not a burst it could read (<see cref="NoiseShapes"/>): for each shape, seeds 1 to 8, the candidates it raises a minute on each opening, how many of them stand
/// clear of the noise (<see cref="Station.ClearOfNoise"/> times the threshold, which is what holds the channel), the largest correlation value (never over 1) and headers that passed their check. Every build runs the shapes in
/// <see cref="NoiseShapes.Quick"/>, 40 s a seed, through the detector alone.
/// <para>
/// Why it stands: a search that takes its energy from a narrower band than its correlation reads tones outside the band as bursts and held the channel busy 22 to 32% of the time on them (the review of
/// M0LTE.OfdmFm#162). The correlation and the energy are both taken through one band-pass, and this keeps it so.
/// </para>
/// <para><c>SM_MASK_GATE=1</c> runs every shape, 80 s a seed, and a listening station on each as well: the share of time it reads the channel busy with its carrier sense off (so that only the search can make it busy) and
/// on. <c>SM_SHAPE_MEASURE=1</c> with it prints the figures without holding them to the ceilings. Both run on one thread; <c>SM_SHAPE_THREADS</c> gives a measurement more.</para>
/// </summary>
public class DetectorNoiseShapeTests
{
    private static bool Gated => Environment.GetEnvironmentVariable("SM_MASK_GATE") == "1";

    private static bool MeasureOnly => Environment.GetEnvironmentVariable("SM_SHAPE_MEASURE") == "1";

    private static int Threads => int.TryParse(Environment.GetEnvironmentVariable("SM_SHAPE_THREADS"), out int t) ? t : 1;

    public sealed record Figures(double[] PerMinute, double[] StrongPerMinute, double Largest, int HeadersPassed);

    public sealed record Listening(double BusyPercentSenseOff, double LongestBusySeconds, double BusyPercentSenseOn, string FloorTakenAt);

    public static IEnumerable<object[]> QuickNames => NoiseShapes.Quick.Select(s => new object[] { s });

    public static IEnumerable<object[]> ShapeNames => NoiseShapes.All.Select(s => new object[] { s.Name });

    /// <summary>
    /// The ceilings, the same for every shape. Measured on 2026-12-23 over seeds 1 to 8 (8 minutes of each shape after the warm-up): no candidate clear of the noise on any shape, at most
    /// 6.9 candidates a minute in all (hum on hiss), and the channel busy at most 0.11% of the time with the carrier sense off. The ceilings leave room for a few events: half a strong
    /// candidate a minute, fifteen candidates a minute, and 1% busy. Energy-only filtering, the fault this guards against, gave 65 to 298 strong candidates a minute and 22 to 32% busy on the tone bursts.
    /// </summary>
    private const double StrongCeiling = 0.5;
    private const double AllCeiling = 15.0;
    private const double BusyCeiling = 1.0;

    private const long Warm = NoiseShapes.WarmSeconds * 48000L;

    internal static Figures Measure(NoiseShapes.Shape shape, int seconds)
    {
        var all = new int[3];
        var strong = new int[3];
        double largest = 0;
        int passed = 0;
        object gate = new();
        Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
        {
            float[] s = shape.Make(seed, seconds);
            var detector = new StreamingBurstDetector();
            var reader = new HeaderReader();
            var a = new int[3];
            var g = new int[3];
            int p = 0;
            for (int at = 0; at < s.Length;)
            {
                int n = Math.Min(detector.SamplesToNextFrame, s.Length - at);
                detector.Push(s.AsSpan(at, n));
                at += n;
                while (detector.TryTake(out DetectedBurst d))
                {
                    if (d.Index < Warm)
                    {
                        continue;
                    }

                    a[(int)d.Opening]++;
                    if (d.Peak >= Station.ClearOfNoise * detector.ThresholdOf(d.Opening))
                    {
                        g[(int)d.Opening]++;
                    }

                    if (reader.TryRead(s, (int)d.Index, d.Opening, out _))
                    {
                        p++;
                    }
                }
            }

            lock (gate)
            {
                for (int o = 0; o < 3; o++)
                {
                    all[o] += a[o];
                    strong[o] += g[o];
                }

                largest = Math.Max(largest, detector.LargestValue);
                passed += p;
            }
        });
        double minutes = 8 * (seconds - NoiseShapes.WarmSeconds) / 60.0;
        return new Figures([.. all.Select(x => x / minutes)], [.. strong.Select(x => x / minutes)], largest, passed);
    }

    internal static Listening Listen(NoiseShapes.Shape shape, int seconds)
    {
        double busyOff = 0;
        double longest = 0;
        double busyOn = 0;
        var floors = new string[9];
        object gate = new();
        Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
        {
            float[] s = shape.Make(seed, seconds);
            (double Share, double Longest, string Floor) off = ListenOnce(s, seed, sense: false);
            (double Share, double Longest, string Floor) on = ListenOnce(s, seed, sense: true);
            lock (gate)
            {
                busyOff += off.Share / 8;
                longest = Math.Max(longest, off.Longest);
                busyOn += on.Share / 8;
                floors[seed] = on.Floor;
            }
        });
        return new Listening(busyOff, longest, busyOn, string.Join(",", floors.Skip(1)));
    }

    private static (double Share, double Longest, string Floor) ListenOnce(float[] s, int seed, bool sense)
    {
        var station = new Station(new Random(seed), runJobsInline: true) { CarrierSenseEnabled = sense };
        long since = -1;
        long total = 0;
        long most = 0;
        string floor = "-";
        void End(long t)
        {
            if (since >= 0)
            {
                long d = t - Math.Max(since, Warm);
                if (d > 0)
                {
                    total += d;
                    most = Math.Max(most, d);
                }

                since = -1;
            }
        }

        station.ChannelBusy += e =>
        {
            if (e.Busy)
            {
                if (since < 0)
                {
                    since = station.SampleCount;
                }
            }
            else
            {
                End(station.SampleCount);
            }
        };
        for (int at = 0; at < s.Length; at += 480)
        {
            station.Push(s.AsSpan(at, Math.Min(480, s.Length - at)));
            if (floor == "-" && station.CarrierSenseReady)
            {
                floor = (at / 48000.0).ToString("F0", CultureInfo.InvariantCulture);
            }
        }

        End(s.Length);
        return (100.0 * total / (s.Length - Warm), most / 48000.0, floor);
    }

    private static string Line(string name, Figures f) => string.Create(CultureInfo.InvariantCulture,
        $"SHAPE {name} | {f.PerMinute[0]:F1}, {f.PerMinute[1]:F1}, {f.PerMinute[2]:F1} | {f.StrongPerMinute[0]:F2}, {f.StrongPerMinute[1]:F2}, {f.StrongPerMinute[2]:F2} | {f.Largest:F4} | {f.HeadersPassed}");

    internal const string Heading = "SHAPE shape | candidates a minute after the warm-up: full, 3 kHz, 1.5 kHz | of them clear of the noise, a minute | largest value | headers passed | carrier sense off: busy %, longest busy s | carrier sense on: busy %, floor taken at s by seed";

    private static void Hold(Figures f)
    {
        f.Largest.Should().BeLessThanOrEqualTo(1 + 1e-9, "the correlation and the energy are of the same filtered audio");
        if (MeasureOnly)
        {
            return;
        }

        f.HeadersPassed.Should().Be(0, "nothing here is a burst from its start");
        f.StrongPerMinute.Sum().Should().BeLessThanOrEqualTo(StrongCeiling, "candidates clear of the noise are what hold the channel");
        f.PerMinute.Sum().Should().BeLessThanOrEqualTo(AllCeiling, "every candidate costs a header read");
    }

    [Theory]
    [MemberData(nameof(QuickNames))]
    public void Audio_That_Is_Not_A_Burst_Raises_Few_Candidates_And_None_Clear_Of_The_Noise(string name)
    {
        Figures f = Measure(NoiseShapes.All.Single(s => s.Name == name), 40);
        Hostile.Say(Line(name, f));
        Hold(f);
    }

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public void Every_Shape_For_Longer_And_What_A_Listening_Station_Makes_Of_It(string name)
    {
        Assert.SkipWhen(!Gated, "set SM_MASK_GATE=1: every shape, 80 s at each of eight seeds, through the detector and two listening stations");
        NoiseShapes.Shape shape = NoiseShapes.All.Single(s => s.Name == name);
        Figures f = Measure(shape, 80);
        Listening l = Listen(shape, 80);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"{Line(name, f)} | {l.BusyPercentSenseOff:F2}, {l.LongestBusySeconds:F2} | {l.BusyPercentSenseOn:F1}, {l.FloorTakenAt}"));
        Hold(f);
        if (!MeasureOnly)
        {
            l.BusyPercentSenseOff.Should().BeLessThanOrEqualTo(BusyCeiling, "with the carrier sense off only the search can make the channel busy");
        }
    }
}
