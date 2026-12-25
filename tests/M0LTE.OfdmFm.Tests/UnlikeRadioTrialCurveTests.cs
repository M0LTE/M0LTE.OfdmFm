using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The trial's measured audio curves, as gated cases over seeds 1 to 8 and four pairs of station numbers (24 December 2026, M0LTE.OfdmFm#158: 32 runs a case; it was one pair, so the bounds
/// held one waveform, and main failed 7 of 32 of these tests with only the waveform changed). What is judged for one waveform now is judged on the mean of the four; what must hold on every run still does.
/// "Main" below is main at 8e8708e over eight waveforms and the same seeds, the reference for a loss, given for the 312 datagrams of eight seeds with the standard deviation between waveforms: the FT-450D at Reading, whose passband ends in a cliff just above 2.5 kHz, and the
/// Alinco at Winchester, which only tilts (see docs/band-fitting.md and the trial's receiver sweeps). One class each so that a run can put them on separate cores.
/// </summary>
public class UnlikeRadioReadingOneEndTests
{
    [Fact]
    public void Reading_At_One_End_Runs_Under_Its_Cliff_And_Loses_Little()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.ReadingOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 1, "the wide station's transmission is unharmed but for at most one burst at the top rate");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#151: the curve filter has 1025 taps (was 129, which left out most of the cliff and its ringing) and the sound card's noise follows it. With the window fix (#152) and the
            // old filter: 3 kHz, format 159, 1 or 2 lost. Now every seed learns 2 kHz, settles on format 190 by its fifth burst and loses 1 to 3 before that. 300 of 312 are delivered over the eight seeds.
            // 24 December 2026, M0LTE.OfdmFm#158: over the four waveforms 8 of 32 runs do not end in one unbroken run at that format (main does this too), and 3 lose a fourth burst; the rest is as it was.
            // 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): was 2 kHz and 14.4 kbit/s. The cliff allows 2.5 or 2.75 kHz above a low edge of 398 Hz, at 19.0 or 21.3 kbit/s. Lost: none on 3 runs, 1 on 17, 2 on 8, 3 or 4 on 4.
            run.OneToTwo.BandTopHz.Should().BeInRange(2500, 2750, "the cliff is found by the probe");
            run.OneToTwo.Lost.Should().BeInRange(0, 5, "a burst now and then at the edge of what the path carries");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // main 297.1 (6.8); measured here 295.3. Three standard errors of a mean of four under main.
        UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo).Should().BeGreaterThanOrEqualTo(287, "the mean over the waveforms");

        // main 14.36 kbit/s, the top of the 2 kHz band being 14.38; measured here 14.32. 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): 20.93 measured, no run under 19.0; 3 of 32 still move between two rates at the end.
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(20.5, "the last twenty bursts run well over what a 2 kHz band carries");
        runs.Min(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(18.5, "on every run");
    }
}

/// <summary>The Winchester curve at one end: a tilt with a knee, no cliff.</summary>
public class UnlikeRadioWinchesterOneEndTests
{
    [Fact]
    public void Winchester_At_One_End_Loses_At_Most_One()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.WinchesterOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#151: with the sound card's noise after the curve (and 1025 taps) the far end learns 6.5 or 8 kHz and ends on format 63 or 31, losing at most one burst
            // (311 of 312). Without the noise it was never narrowed and lost nothing.
            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 5000.0, 6500.0, 8000.0 }, "the tilt takes the top of the band under the sound card's noise on some runs");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(3, "a loss is rare; the mean below holds how rare");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // main 309.5 (5.2); measured here 312. Three standard errors of a mean of four under main.
        UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo).Should().BeGreaterThanOrEqualTo(302, "the mean over the waveforms");
        runs.Count(r => r.OneToTwo.BandTopHz < 6500).Should().BeLessThanOrEqualTo(4, "5 kHz is learned only now and then (1 of 32 measured)");

        // 23 December 2026, M0LTE.OfdmFm#151: 65.7 kbit/s measured over the eight seeds, less a tenth. 24 December 2026: 66.5 over the 32 runs, main 67.2.
        // 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): was 59. The probe takes the knee for an edge at 6.5 kHz on every run, where the opening used to say 8 kHz on most, so the direction runs at 56.9 kbit/s, a seventh slower, and loses nothing (312 of 312).
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(51, "the rate of the last twenty bursts, through the tilt");
    }
}

/// <summary>The trial pair: Reading's receive curve at one end and Winchester's at the other.</summary>
public class UnlikeRadioTrialPairTests
{
    [Fact]
    public void The_Trial_Pair_Stays_Within_Three_Percent_Over_Eight_Seeds()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.TrialReadingWinchester);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                // 16 December 2026, M0LTE.OfdmFm#106: at most 8 (was 7). Seeds 3 and 17 lose 8 with the reply hold; the branch delivers +1.4 percent more than main over 32 seeds and the total floor below is unchanged.
                d.Lost.Should().BeLessThanOrEqualTo(8, "the pair's losses are the two openings, not the bands");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 5000.0, 6500.0, 8000.0 }, "Winchester's tilt is seldom capped below 6.5 kHz: see the count below");
            // 23 December 2026, M0LTE.OfdmFm#151: 2 kHz with 1025 taps; 3 kHz with the 129-tap filter, which did not render the cliff.
            // 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): was 2 kHz; 2.75 kHz on 28 runs of 32 and 3 kHz on 4, at 21.4 kbit/s in the mean (was 14.4).
            run.TwoToOne.BandTopHz.Should().BeInRange(2500, 3000, "Reading's cliff is found in the pair");
            (run.OneToTwo.Delivered + run.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(64, "the guard can cost one early burst while Reading's band is confirmed; no seed loses more than 8 in a direction (17 December 2026, M0LTE.OfdmFm#106: was 66, 7 in a direction; the eight-seed total floor below is unchanged)");
        }

        runs.Count(r => r.OneToTwo.BandTopHz < 6500).Should().BeLessThanOrEqualTo(6, "5 kHz is learned only now and then (2 of 32 measured)");

        // Main delivers 601.7 of 624, the mean over eight waveforms; 3 percent below that is 583.7, so 584 pins the brief's limit on the scenario as a whole (it was 540, from main 2ff0ab2's 556). Measured here 606.8.
        (UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo) + UnlikeRadioTable.MeanDelivered(runs, r => r.TwoToOne)).Should().BeGreaterThanOrEqualTo(584, "the mean total of eight seeds stays within 3 percent of main's");
    }
}

/// <summary>The pair with each end's transmit curve the same shape as its receive curve: a sensitivity, not a measured path.</summary>
public class UnlikeRadioTrialShapedTests
{
    [Fact]
    public void The_Shaped_Trial_Pair_Delivers_Most_Of_What_Is_Offered()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.TrialReadingWinchesterShaped);

        foreach (UnlikeRun run in runs)
        {
            // 23 December 2026, M0LTE.OfdmFm#151: the floors were 28 and 26, recording a harness that cut the end off every burst and put Reading's transmit curve 30 dB low. With both fixed, 1025 taps
            // and the sound card's noise after the receive curves, both ends learn 2 kHz and each direction delivers 33 to 37 of 39 a seed: 284 and 282 of 312 over the eight.
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(30);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(30);
            // 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): was 2 kHz both ways at 14.2 kbit/s; 2.5 or 2.75 kHz now, at about 18, and a few more delivered.
            run.OneToTwo.BandTopHz.Should().BeInRange(2500, 2750);
            run.TwoToOne.BandTopHz.Should().BeInRange(2500, 2750);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // 5 percent of the 624 under the 566 measured on 23 December 2026. 24 December 2026: main 569.1, the mean over eight waveforms; measured here 566.3.
        (UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo) + UnlikeRadioTable.MeanDelivered(runs, r => r.TwoToOne)).Should().BeGreaterThanOrEqualTo(535, "the mean total of eight seeds");

        // 14.2 kbit/s measured each way (the mean of the last twenty bursts, over the eight seeds), less a tenth
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(12.8, "the eight-seed mean rate, 1 to 2");
        runs.Average(r => r.TwoToOne.TailMeanRate()).Should().BeGreaterThanOrEqualTo(12.8, "the eight-seed mean rate, 2 to 1");
    }
}
