using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The trial's measured audio curves, as gated cases over seeds 1 to 8: the FT-450D at Reading, whose passband ends in a cliff just above 2.5 kHz, and the
/// Alinco at Winchester, which only tilts (see docs/band-fitting.md and the trial's receiver sweeps). One class each so that a run can put them on separate cores.
/// </summary>
public class UnlikeRadioReadingOneEndTests
{
    [Fact]
    public void Reading_At_One_End_Learns_Two_kHz_And_Loses_At_Most_Three()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReadingOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 1, "the wide station's transmission is unharmed but for at most one burst at the top rate");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#151: the curve filter has 1025 taps (was 129, which left out most of the cliff and its ringing) and the sound card's noise follows it. With the window fix (#152) and the
            // old filter: 3 kHz, format 159, 1 or 2 lost. Now every seed learns 2 kHz, settles on format 190 by its fifth burst and loses 1 to 3 before that. 300 of 312 are delivered over the eight seeds.
            run.OneToTwo.BandTopHz.Should().Be(2000, "the cliff is learned as 2 kHz from the confirming wide burst");
            run.OneToTwo.Lost.Should().BeInRange(1, 3, "only the wide bursts sent before the band was learned");
            run.OneToTwo.LostBursts.Should().Be(run.OneToTwo.LostBeforeSettling, "nothing is lost once the rate has settled");
            run.OneToTwo.SettledFrom.Should().BeInRange(0, 4, "the rate settles once the band is learned");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(FirstList.Old(190)), "at the top of the 2 kHz band");
            run.OneToTwo.StayedSettled.Should().BeTrue();
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>The Winchester curve at one end: a tilt with a knee, no cliff.</summary>
public class UnlikeRadioWinchesterOneEndTests
{
    [Fact]
    public void Winchester_At_One_End_Loses_At_Most_One()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.WinchesterOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#151: with the sound card's noise after the curve (and 1025 taps) the far end learns 6.5 or 8 kHz and ends on format 63 or 31, losing at most one burst
            // (311 of 312). Without the noise it was never narrowed and lost nothing.
            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 6500.0, 8000.0 }, "the tilt takes the top of the band under the sound card's noise on some seeds");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(1);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // 23 December 2026, M0LTE.OfdmFm#151: 65.7 kbit/s measured over the eight seeds, less a tenth
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(59, "the eight-seed mean rate of the last twenty bursts, through the tilt");
    }
}

/// <summary>The trial pair: Reading's receive curve at one end and Winchester's at the other.</summary>
public class UnlikeRadioTrialPairTests
{
    [Fact]
    public void The_Trial_Pair_Stays_Within_Three_Percent_Over_Eight_Seeds()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TrialReadingWinchester);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                // 16 December 2026, M0LTE.OfdmFm#106: at most 8 (was 7). Seeds 3 and 17 lose 8 with the reply hold; the branch delivers +1.4 percent more than main over 32 seeds and the total floor below is unchanged.
                d.Lost.Should().BeLessThanOrEqualTo(8, "the pair's losses are the two openings, not the bands");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 6500.0, 8000.0 }, "Winchester's tilt is not capped below 6.5 kHz");
            // 23 December 2026, M0LTE.OfdmFm#151: 2 kHz with 1025 taps; 3 kHz with the 129-tap filter, which did not render the cliff.
            run.TwoToOne.BandTopHz.Should().Be(2000, "Reading's cliff is learned at 2 kHz in the pair");
            (run.OneToTwo.Delivered + run.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(64, "the guard can cost one early burst while Reading's band is confirmed; no seed loses more than 8 in a direction (17 December 2026, M0LTE.OfdmFm#106: was 66, 7 in a direction; the eight-seed total floor below is unchanged)");
        }

        // main 2ff0ab2 delivered 556 of 624 over the eight seeds; 3 percent below that is 539.3, so 540 pins the brief's limit on the scenario as a whole.
        runs.Sum(r => r.OneToTwo.Delivered + r.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(540, "the eight-seed total stays within 3 percent of main's 556");
    }
}

/// <summary>The pair with each end's transmit curve the same shape as its receive curve: a sensitivity, not a measured path.</summary>
public class UnlikeRadioTrialShapedTests
{
    [Fact]
    public void The_Shaped_Trial_Pair_Delivers_Most_Of_What_Is_Offered()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TrialReadingWinchesterShaped);

        foreach (UnlikeRun run in runs)
        {
            // 23 December 2026, M0LTE.OfdmFm#151: the floors were 28 and 26, recording a harness that cut the end off every burst and put Reading's transmit curve 30 dB low. With both fixed, 1025 taps
            // and the sound card's noise after the receive curves, both ends learn 2 kHz and each direction delivers 33 to 37 of 39 a seed: 284 and 282 of 312 over the eight.
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(30);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(30);
            run.OneToTwo.BandTopHz.Should().Be(2000);
            run.TwoToOne.BandTopHz.Should().Be(2000);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // 5 percent of the 624 under the 566 measured
        runs.Sum(r => r.OneToTwo.Delivered + r.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(535, "the eight-seed total");

        // 14.2 kbit/s measured each way (the mean of the last twenty bursts, over the eight seeds), less a tenth
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(12.8, "the eight-seed mean rate, 1 to 2");
        runs.Average(r => r.TwoToOne.TailMeanRate()).Should().BeGreaterThanOrEqualTo(12.8, "the eight-seed mean rate, 2 to 1");
    }
}
