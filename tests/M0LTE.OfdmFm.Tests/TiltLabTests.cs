using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Prints the tilt lab's tables and asserts only what must hold on every seed. Gated behind <c>SM_TILT_LAB=1</c>: about seven cases, three methods, six bands and
/// twelve rungs over eight seeds. The figures are quoted in <c>docs/tilt.md</c>; nothing here changes the station.
/// </summary>
public class TiltLabTests
{
    private static void Gate() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_TILT_LAB") != "1", "set SM_TILT_LAB=1: the tilt ladder over seeds 1 to 8");

    private static readonly int[] Bands = [5, 4, 3, 2, 1, 0];

    private static string F(double v, string format = "F1") => v.ToString(format, CultureInfo.InvariantCulture);

    [Fact]
    public void The_Ladder_And_The_Per_Carrier_Signal_To_Noise_Over_Seeds_1_To_8()
    {
        Gate();
        foreach (TiltLab.Slope slope in TiltLab.Cases)
        {
            Hostile.Say($"TILT case={slope.Id} name=\"{slope.Name}\"");
            foreach (TiltLab.Method method in Enum.GetValues<TiltLab.Method>())
            {
                var ceilings = new List<string>();
                int sum = 0;
                foreach (int band in Bands)
                {
                    int rung = TiltLab.Ceiling(band, slope, method);
                    ceilings.Add(rung < 0 ? "-" : F(StandardFormats.Rate((band * StandardFormats.Rungs) + rung), "F2"));
                    if (rung >= 0)
                    {
                        (_, string bits) = TiltLab.Rung(band, rung, slope, method);
                        Hostile.Say($"TILTBITS case={slope.Id} method={method} band={(int)StandardFormats.Describe((band * StandardFormats.Rungs) + rung).TopHz} rung={rung} bits={bits}");
                    }

                    sum += rung;
                }

                Hostile.Say($"TILTRUNG case={slope.Id} method={method} rungsum={sum} ceilings={string.Join(" ", ceilings)}");
                foreach (int band in Bands)
                {
                    (double low, double middle, double high, int seeds) = TiltLab.Profile(band, 23, slope, method);
                    Hostile.Say($"TILTQ case={slope.Id} method={method} band={(int)StandardFormats.Describe(band * StandardFormats.Rungs + 23).TopHz} seeds={seeds} low={F(low)} mid={F(middle)} high={F(high)}");
                }

                foreach (int band in new[] { 5, 3, 1 })
                {
                    int format = (band * StandardFormats.Rungs) + 23;
                    (_, double ok) = TiltLab.Transmit(format, 4, slope, method);
                    Hostile.Say($"TILTOB case={slope.Id} method={method} band={(int)StandardFormats.Describe(format).TopHz} khz={F(ok, "F2")}");
                }
            }
        }
    }

    [Fact]
    public void Plain_And_Shaped_Are_The_Same_When_The_Path_Is_Flat()
    {
        Gate();
        foreach (TiltLab.Slope slope in TiltLab.Cases.Where(s => s.Id == "flat"))
        {
            foreach (int band in Bands)
            {
                int plain = TiltLab.Ceiling(band, slope, TiltLab.Method.Plain);
                int matched = TiltLab.Ceiling(band, slope, TiltLab.Method.Matched);
                plain.Should().BeGreaterThanOrEqualTo(20, $"band {band}: the flat control's ladder has a ceiling in the top half");
                matched.Should().Be(plain, $"band {band}: with nothing to flatten, pre-emphasis is the same transmission");
            }
        }
    }

    [Fact]
    public void Every_Case_Decodes_The_Most_Robust_Rung_Where_The_Path_Still_Carries()
    {
        Gate();
        foreach (TiltLab.Slope slope in TiltLab.Cases)
        {
            foreach (TiltLab.Method method in Enum.GetValues<TiltLab.Method>())
            {
                foreach (int band in new[] { 5, 4 })
                {
                    (int count, string bits) = TiltLab.Rung(band, 0, slope, method);
                    count.Should().Be(8, $"{slope.Id} {method} band {band}: the bottom rung is the floor of the ladder ({bits})");
                }
            }
        }
    }
}