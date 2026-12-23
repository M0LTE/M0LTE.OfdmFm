using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The burst search against audio that is not this modem and not steady noise (<see cref="NoiseShapes"/>): for each shape, seeds 1 to 8, the candidates it raises a minute on each opening, how many of them stand
/// clear of the noise (<see cref="Station.ClearOfNoise"/> times the threshold, which is what holds the channel), the largest correlation value (never over 1), headers that passed their check, and the share of
/// time a listening station reads the channel busy with its carrier sense off (so that only the search can make it busy) and on.
/// <para>
/// Why it stands: a search that takes its energy from a narrower band than its correlation reads tones outside the band as bursts and held the channel busy 22 to 32% of the time on them (the review of
/// M0LTE.OfdmFm#162). The correlation and the energy are both taken through one band-pass, and this keeps it so.
/// </para>
/// <para><c>SM_SHAPE_MEASURE=1</c> prints the figures without holding them to the ceilings, for setting the ceilings after a deliberate change. <c>SM_MASK_GATE=1</c> runs 140 s a seed in place of 80.</para>
/// </summary>
public class DetectorNoiseShapeTests
{
    private const int Sym = BurstRenderer.SymbolSamples;

    private static bool MeasureOnly => Environment.GetEnvironmentVariable("SM_SHAPE_MEASURE") == "1";

    private static int Seconds => Environment.GetEnvironmentVariable("SM_MASK_GATE") == "1" ? 140 : 80;

    public sealed record Figures(double[] PerMinute, double[] StrongPerMinute, double Largest, int HeadersPassed, double BusyPercentSenseOff, double LongestBusySeconds, double BusyPercentSenseOn, string FloorTakenAt);

    public static IEnumerable<object[]> ShapeNames => NoiseShapes.All.Select(s => new object[] { s.Name });

    /// <summary>
    /// The ceilings, the same for every shape. Measured on 2026-12-23 over seeds 1 to 8 (8 minutes of each shape after the warm-up): no candidate clear of the noise on any of the twenty shapes, at most
    /// 6.9 candidates a minute in all (hum on hiss), and the channel busy at most 0.11% of the time with the carrier sense off. The ceilings leave room for a few events in the eight minutes: half a strong
    /// candidate a minute, fifteen candidates a minute, and 1% busy. Energy-only filtering, the fault this guards against, gave 65 to 298 strong candidates a minute and 22 to 32% busy on the tone bursts.
    /// </summary>
    private const double StrongCeiling = 0.5;
    private const double AllCeiling = 15.0;
    private const double BusyCeiling = 1.0;

    internal static Figures Measure(NoiseShapes.Shape shape, int seconds, double clearOfNoise = Station.ClearOfNoise)
    {
        var all = new int[3];
        var strong = new int[3];
        double largest = 0;
        int passed = 0;
        double busyOff = 0;
        double longest = 0;
        double busyOn = 0;
        var floors = new string[9];
        object gate = new();
        long warm = NoiseShapes.WarmSeconds * 48000L;
        Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = 8 }, seed =>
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
                    if (d.Index < warm)
                    {
                        continue;
                    }

                    a[(int)d.Opening]++;
                    if (d.Peak >= clearOfNoise * detector.ThresholdOf(d.Opening))
                    {
                        g[(int)d.Opening]++;
                    }

                    if (reader.TryRead(s, (int)d.Index, d.Opening, out _))
                    {
                        p++;
                    }
                }
            }

            (double Share, double Longest, string Floor) Listen(bool sense)
            {
                var station = new Station(new Random(seed), runJobsInline: true) { CarrierSenseEnabled = sense, ClearOfNoiseFactor = clearOfNoise };
                long since = -1;
                long total = 0;
                long most = 0;
                string floor = "-";
                void End(long t)
                {
                    if (since >= 0)
                    {
                        long d = t - Math.Max(since, warm);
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
                return (100.0 * total / (s.Length - warm), most / 48000.0, floor);
            }

            (double Share, double Longest, string Floor) off = Listen(false);
            (double Share, double Longest, string Floor) on = Listen(true);
            lock (gate)
            {
                for (int o = 0; o < 3; o++)
                {
                    all[o] += a[o];
                    strong[o] += g[o];
                }

                largest = Math.Max(largest, detector.LargestValue);
                passed += p;
                busyOff += off.Share / 8;
                longest = Math.Max(longest, off.Longest);
                busyOn += on.Share / 8;
                floors[seed] = on.Floor;
            }
        });
        double minutes = 8 * (seconds - NoiseShapes.WarmSeconds) / 60.0;
        return new Figures([.. all.Select(x => x / minutes)], [.. strong.Select(x => x / minutes)], largest, passed, busyOff, longest, busyOn, string.Join(",", floors.Skip(1)));
    }

    private static string Line(string name, Figures f) => string.Create(CultureInfo.InvariantCulture,
        $"SHAPE {name} | {f.PerMinute[0]:F1}, {f.PerMinute[1]:F1}, {f.PerMinute[2]:F1} | {f.StrongPerMinute[0]:F2}, {f.StrongPerMinute[1]:F2}, {f.StrongPerMinute[2]:F2} | {f.Largest:F4} | {f.HeadersPassed} | {f.BusyPercentSenseOff:F2}, {f.LongestBusySeconds:F2} | {f.BusyPercentSenseOn:F1}, {f.FloorTakenAt}");

    internal const string Heading = "SHAPE shape | candidates a minute after the warm-up: full, 3 kHz, 1.5 kHz | of them clear of the noise, a minute | largest value | headers passed | carrier sense off: busy %, longest busy s | carrier sense on: busy %, floor taken at s by seed";

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public void Audio_That_Is_Not_A_Burst_Raises_Few_Candidates_Clear_Of_The_Noise_And_Does_Not_Hold_The_Channel(string name)
    {
        NoiseShapes.Shape shape = NoiseShapes.All.Single(s => s.Name == name);
        Figures f = Measure(shape, Seconds);
        Hostile.Say(Line(name, f));
        f.Largest.Should().BeLessThanOrEqualTo(1 + 1e-9, "the correlation and the energy are of the same filtered audio");
        if (MeasureOnly)
        {
            return;
        }

        f.HeadersPassed.Should().Be(0, "nothing here is a burst");
        f.StrongPerMinute.Sum().Should().BeLessThanOrEqualTo(StrongCeiling, "candidates clear of the noise are what hold the channel");
        f.PerMinute.Sum().Should().BeLessThanOrEqualTo(AllCeiling, "every candidate costs a header read");
        f.BusyPercentSenseOff.Should().BeLessThanOrEqualTo(BusyCeiling, "with the carrier sense off only the search can make the channel busy");
    }
}
