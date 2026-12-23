using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The probe's table (M0LTE.OfdmFm#158, part 2): that the resource is the rule's, and that it has the properties it was chosen for, at every width a sender may probe.</summary>
public class ProbeSymbolsTests
{
    [Fact]
    public void The_Resource_Is_What_The_Rule_Generates()
    {
        ProbeSymbols.RowSeeds.Length.Should().Be(ProbeSymbols.Rows);
        var want = new short[ProbeSymbols.Carriers];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            ProbeSymbols.Generate(ProbeSymbols.RowSeeds[s], want);
            ProbeSymbols.Phases(s).ToArray().Should().Equal(want);
        }
    }

    [Fact]
    public void The_Rule_Is_The_Stated_Generator()
    {
        // Worked by hand from the rule: x = 1664525 x + 1013904223 modulo 2^32, the top two bits as quarter turns plus an eighth (512 of 4096).
        var row = new short[4];
        ProbeSymbols.Generate(1, row);
        uint x = 1;
        for (int c = 0; c < 4; c++)
        {
            x = (uint)(((1664525UL * x) + 1013904223UL) % 4294967296UL);
            ((int)row[c]).Should().Be(512 + (1024 * (int)(x / 1073741824U)));
        }

        // The first step from 1 is 1015568748, whose top two bits are 0: an eighth of a turn.
        ((int)row[0]).Should().Be(512);
    }

    [Fact]
    public void Every_Phase_Is_One_Of_The_Four_And_All_Four_Are_Used_Alike()
    {
        var re = new double[ProbeSymbols.Carriers];
        var im = new double[ProbeSymbols.Carriers];
        var counts = new int[4];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            ProbeSymbols.Points(s, re, im);
            ReadOnlySpan<short> p = ProbeSymbols.Phases(s);
            for (int c = 0; c < ProbeSymbols.Carriers; c++)
            {
                ((p[c] - 512) % 1024).Should().Be(0);
                counts[(p[c] - 512) / 1024]++;
                ((re[c] * re[c]) + (im[c] * im[c])).Should().BeApproximately(1.0, 1e-12);
                Math.Abs(re[c]).Should().BeApproximately(Math.Sqrt(0.5), 1e-12);
            }
        }

        // 1998 phases, about 500 of each.
        counts.Min().Should().BeGreaterThan(440);
        counts.Max().Should().BeLessThan(560);
    }

    [Fact]
    public void The_Peak_Has_Clear_Headroom_And_The_Crest_Is_Low_At_Every_Width()
    {
        short[] table = ProbeKit.Frozen();
        foreach (int width in ProbeKit.Widths)
        {
            (double peak, double crest) = ProbeKit.Crest(table, 6, width);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | crest {crest:F2} dB | largest sample {peak:F3} | total drive {ProbeRenderer.TotalDriveDb(width):F1} dB"));

            // The rows were chosen for the lowest worst crest over the widths: 9.9 dB. The full width has the largest sample, 2.4 dB under the limit.
            crest.Should().BeLessThan(10.0);
            peak.Should().BeLessThan(0.72);
            peak.Should().BeLessThan(BurstRenderer.PeakLimit);
        }
    }

    [Fact]
    public void No_Opening_Is_Mistaken_For_It_At_Any_Width_Or_Alignment()
    {
        short[] table = ProbeKit.Frozen();
        foreach (FormatOpening opening in ProbeKit.Openings)
        {
            double worst = 0;
            int at = 0;
            foreach (int width in ProbeKit.Widths)
            {
                double peak = ProbeKit.FinderPeak(table, 6, width, opening);
                if (peak > worst)
                {
                    worst = peak;
                    at = width;
                }
            }

            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE against {opening}: largest correlation {worst:F3} (at {at} tones)"));
            worst.Should().BeLessThan(0.2);
        }
    }

    [Fact]
    public void Its_Symbols_Are_Unlike_Each_Other()
    {
        // Each pair of symbols over their whole length, at any offset within a prefix either way. Random rows of 34 tones are alike by chance now and then; 0.45 is this table's bound with room.
        short[] table = ProbeKit.Frozen();
        double worst = 0;
        foreach (int width in ProbeKit.Widths)
        {
            double whole = ProbeKit.SymbolLikeness(table, 6, width);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | symbols alike {whole:F3}"));
            worst = Math.Max(worst, whole);
        }

        worst.Should().BeLessThan(0.45);
    }

    [Fact]
    public void Its_Short_Windows_Occupy_What_The_Search_Found()
    {
        // The cap lab's windowed measure over windows of one symbol's length and of two at any alignment (a window every 64 samples), and over the whole probe, at every
        // one of the sixteen widths: what the bandwidth lane's table for the probe is to be made from. The bounds hold the widths the search judged to what it found.
        short[] table = ProbeKit.Frozen();
        var bounds = new Dictionary<int, (double High, double Low)> { [333] = (12.9, 7.6), [120] = (6.1, 4.5), [56] = (3.9, 2.7), [34] = (3.0, 2.0) };
        foreach (int width in ProbeKit.Widths)
        {
            double one = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 5850, 64);
            double two = ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 5850, 64);
            double oneLow = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 3000, 64);
            double twoLow = ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 3000, 64);
            double[] body = ProbeKit.Body(table, 6, width);
            double whole = PeakHandlingLab.FmOccupiedKhz(body, 5850, 0, body.Length);
            double wholeLow = PeakHandlingLab.FmOccupiedKhz(body, 3000, 0, body.Length);
            (double _, double crest) = ProbeKit.Crest(table, 6, width);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | crest {crest:F2} dB | occupied kHz, widest window of one symbol's length, of two, any alignment, and the whole probe: at 5.85 kHz {one:F2}, {two:F2}, {whole:F2}; at 3 kHz {oneLow:F2}, {twoLow:F2}, {wholeLow:F2}"));
            if (bounds.TryGetValue(width, out (double High, double Low) b))
            {
                Math.Max(one, two).Should().BeLessThan(b.High);
                Math.Max(oneLow, twoLow).Should().BeLessThan(b.Low);
            }
        }
    }
}
