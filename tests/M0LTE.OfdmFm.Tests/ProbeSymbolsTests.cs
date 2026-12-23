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
        ProbeSymbols.Shifts.Length.Should().Be(ProbeSymbols.Rows);
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            short[] row = ProbeSymbols.Phases(s).ToArray();
            row.Length.Should().Be(ProbeSymbols.Carriers);
            for (int c = 0; c < ProbeSymbols.Carriers; c++)
            {
                ((int)row[c]).Should().Be(ProbeSymbols.Generate(ProbeSymbols.PhaseConstant, ProbeSymbols.Shifts[s], c));
            }
        }
    }

    [Fact]
    public void The_Rule_Is_The_Quadratic_Sweep_With_A_Cyclic_Shift()
    {
        // The rule in floating point, to a 4096th of a turn: phase = pi A c^2 / (333 * 64) - 2 pi (9 + c) d / 2048.
        foreach (int shift in new[] { 0, 1, 520, 2032 })
        {
            for (int c = 0; c < ProbeSymbols.Carriers; c++)
            {
                double turns = ((double)ProbeSymbols.PhaseConstant * c * c / (2.0 * 333 * 64)) - ((9.0 + c) * shift / 2048);
                double want = (turns - Math.Floor(turns)) * ProbeSymbols.Steps;
                double got = ProbeSymbols.Generate(ProbeSymbols.PhaseConstant, shift, c);
                double miss = Math.Abs(got - want);
                Math.Min(miss, ProbeSymbols.Steps - miss).Should().BeLessThanOrEqualTo(0.5 + 1e-6);
            }
        }
    }

    [Fact]
    public void Every_Point_Has_Unit_Size()
    {
        var re = new double[ProbeSymbols.Carriers];
        var im = new double[ProbeSymbols.Carriers];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            ProbeSymbols.Points(s, re, im);
            for (int c = 0; c < ProbeSymbols.Carriers; c++)
            {
                ((re[c] * re[c]) + (im[c] * im[c])).Should().BeApproximately(1.0, 1e-12);
            }
        }
    }

    [Fact]
    public void The_Full_Band_Crest_Factor_Is_No_More_Than_Five_And_A_Half_Decibels()
    {
        (double _, double crest) = ProbeKit.Crest(ProbeKit.Frozen(), 6, 333);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE full band crest {crest:F2} dB"));
        crest.Should().BeLessThan(5.5);
        crest.Should().BeGreaterThan(3.0);
    }

    [Fact]
    public void The_Peak_Is_Under_The_Limit_At_Every_Width()
    {
        short[] table = ProbeKit.Frozen();
        foreach (int width in ProbeKit.Widths)
        {
            (double peak, double crest) = ProbeKit.Crest(table, 6, width);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | crest {crest:F2} dB | largest sample {peak:F3} | total drive {ProbeRenderer.TotalDriveDb(width):F1} dB"));

            // The sweep's size is the same at any width, so the peak is; 0.65 leaves 3.3 dB under the limit.
            peak.Should().BeLessThan(0.65);
            peak.Should().BeLessThan(BurstRenderer.PeakLimit);
        }
    }

    [Fact]
    public void No_Opening_Is_Mistaken_For_It_At_Any_Width_Or_Alignment()
    {
        short[] table = ProbeKit.Frozen();
        foreach (int symbols in new[] { 2, 4, 6 })
        {
            foreach (FormatOpening opening in ProbeKit.Openings)
            {
                double worst = 0;
                int at = 0;
                foreach (int width in ProbeKit.Widths)
                {
                    double peak = ProbeKit.FinderPeak(table, symbols, width, opening);
                    if (peak > worst)
                    {
                        worst = peak;
                        at = width;
                    }
                }

                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE {symbols} symbols against {opening}: largest correlation {worst:F3} (at {at} tones)"));
                worst.Should().BeLessThan(0.2);
            }
        }
    }

    [Fact]
    public void Its_Symbols_Are_Unlike_Each_Other()
    {
        short[] table = ProbeKit.Frozen();
        double worstWhole = 0;
        double worstEnds = 0;
        foreach (int width in ProbeKit.Widths)
        {
            double whole = ProbeKit.SymbolLikeness(table, 6, width);
            double ends = ProbeKit.NeighbourLikeness(table, 6, width, 64);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | symbols alike {whole:F3} | neighbours alike where they meet {ends:F3}"));
            worstWhole = Math.Max(worstWhole, whole);
            worstEnds = Math.Max(worstEnds, ends);
        }

        // Whole symbols are unlike at every width. Where neighbours meet they are less so: a stretch of 64 samples is short, and for a narrow probe a fraction of a cycle of
        // its low tones. 0.7 over a prefix's length (64 samples) is the bound the search held its tables to. Whether a filter's ringing is seen in practice is measured in the probe bench.
        worstWhole.Should().BeLessThan(0.25);
        worstEnds.Should().BeLessThan(0.7);
    }

    [Fact]
    public void The_Shifts_Are_All_Different_By_More_Than_A_Prefix()
    {
        int[] d = ProbeSymbols.Shifts.ToArray();
        for (int i = 0; i < d.Length; i++)
        {
            for (int j = i + 1; j < d.Length; j++)
            {
                int gap = Math.Abs(d[i] - d[j]);
                Math.Min(gap, 2048 - gap).Should().BeGreaterThanOrEqualTo(128);
            }
        }
    }

    [Fact]
    public void Its_Short_Windows_Occupy_What_The_Search_Found()
    {
        // The cap lab's windowed measure over windows of one symbol's length and of two, at any alignment (a window every 64 samples) and, for the record, at whole symbols only.
        // A window centred on the top of the sweep is the widest, wherever the shifts put it, so the shifts move the any-alignment figure little; the bounds hold this table to
        // what it reads. The narrower widths are printed for the record.
        short[] table = ProbeKit.Frozen();
        foreach (int width in ProbeKit.Widths)
        {
            double one = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 5850, 64);
            double two = ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 5850, 64);
            double oneLow = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 3000, 64);
            double twoLow = ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 3000, 64);
            double aligned = Math.Max(ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 5850), ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 5850));
            double alignedLow = Math.Max(ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 3000), ProbeKit.WorstOccupiedKhz(table, 6, width, 2, 3000));
            double[] body = ProbeKit.Body(table, 6, width);
            double whole = PeakHandlingLab.FmOccupiedKhz(body, 5850, 0, 6 * BurstRenderer.SymbolSamples);
            double wholeLow = PeakHandlingLab.FmOccupiedKhz(body, 3000, 0, 6 * BurstRenderer.SymbolSamples);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-TABLE width {width} tones | occupied kHz, widest window of one symbol's length, of two, any alignment: at 5.85 kHz {one:F2}, {two:F2}; at 3 kHz {oneLow:F2}, {twoLow:F2} | whole symbols only: {aligned:F2}; {alignedLow:F2} | the whole probe of 6: {whole:F2}; {wholeLow:F2}"));
            if (width == 333)
            {
                Math.Max(one, two).Should().BeLessThan(15.0);
                Math.Max(oneLow, twoLow).Should().BeLessThan(12.9);
            }
        }
    }
}
