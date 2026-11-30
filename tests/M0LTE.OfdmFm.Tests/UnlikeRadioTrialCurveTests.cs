using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The trial's measured audio curves, as gated cases over seeds 1 to 8: the FT-450D at Reading, whose passband ends in a cliff just above 2.5 kHz, and the
/// Alinco at Winchester, which only tilts (see docs/band-fitting.md and the trial's receiver sweeps). One class each so that a run can put them on separate cores.
/// </summary>
public class UnlikeRadioReadingOneEndTests
{
    [Fact]
    public void Reading_At_One_End_Settles_On_The_2_kHz_Band_And_Loses_Five_Or_Six()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReadingOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().Be(2000, "the band is learned from the cliff");
            run.OneToTwo.Lost.Should().BeInRange(5, 6, "the 2 kHz formats still open on 3 kHz, and the opening meets the cliff; that is the five or six that are left (twelve or thirteen before the band was learned)");
            run.OneToTwo.SettledFrom.Should().Be(-1, "the margin keeps moving the rate inside 2 kHz, so the last twenty do not settle");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>The Winchester curve at one end: a tilt with a knee, no cliff.</summary>
public class UnlikeRadioWinchesterOneEndTests
{
    [Fact]
    public void Winchester_At_One_End_Is_Not_Narrowed_And_Costs_Six()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.WinchesterOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().Be(8000, "a 6 dB an octave tilt steps two or three dB a band, which is not an edge");
            run.OneToTwo.Lost.Should().Be(6, "the margin's own business; the band is not narrowed");
            run.OneToTwo.SettledFrom.Should().Be(-1, "the rate moves inside the band with the signal");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>The trial pair: Reading's receive curve at one end and Winchester's at the other.</summary>
public class UnlikeRadioTrialPairTests
{
    [Fact]
    public void The_Trial_Pair_Carries_At_Least_As_Much_As_Before()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TrialReadingWinchester);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                d.Lost.Should().BeLessThanOrEqualTo(7, "the pair's losses are the two openings, not the bands");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 5000.0, 8000.0 }, "Winchester's tilt is not capped below 5 kHz");
            run.TwoToOne.BandTopHz.Should().Be(3000, "Reading's cliff is learned at 3 kHz in the pair");
            (run.OneToTwo.Delivered + run.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(67, "the pair delivered 67 or 68 of 78 before the change");
        }
    }
}

/// <summary>The pair with each end's transmit curve the same shape as its receive curve: a sensitivity, not a measured path.</summary>
public class UnlikeRadioTrialShapedTests
{
    [Fact]
    public void The_Shaped_Trial_Pair_Delivers_More_Than_Before()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TrialReadingWinchesterShaped);

        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(29, "the shaped pair delivered 25 to 29 before the change");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(28);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}
