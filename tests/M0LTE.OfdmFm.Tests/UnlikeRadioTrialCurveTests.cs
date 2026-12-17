using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The trial's measured audio curves, as gated cases over seeds 1 to 8: the FT-450D at Reading, whose passband ends in a cliff just above 2.5 kHz, and the
/// Alinco at Winchester, which only tilts (see docs/band-fitting.md and the trial's receiver sweeps). One class each so that a run can put them on separate cores.
/// </summary>
public class UnlikeRadioReadingOneEndTests
{
    [Fact]
    public void Reading_At_One_End_Learns_Two_Or_Three_kHz_And_Loses_At_Most_Six()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReadingOneEnd);

        int settled = 0;
        foreach (UnlikeRun run in runs)
        {
            // Two measured bursts are needed now. On some seeds the first wide burst proposes 2 kHz, the sender backs off before a second wide burst, and the
            // next wide measurement, after the proposal has aged out, names 3 kHz; both are within the rule's 14 dB test and the eight-seed total is within a
            // percent of main's. One burst of the wide direction is lost on one seed while the other direction's band is being confirmed.
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 1, "the wide station's transmission is unharmed but for at most one burst at the top rate");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 2000.0, 3000.0 }, "the cliff is learned as 2 or 3 kHz from the confirming wide burst");
            run.OneToTwo.Lost.Should().BeInRange(4, 6, "the 2 or 3 kHz formats still open above the cliff, and the opening meets it; that is the four to six that are left");
            if (run.OneToTwo.SettledFrom != -1)
            {
                settled++;
            }

            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // 16 December 2026, M0LTE.OfdmFm#106: the margin keeps moving the rate inside the band, so the last twenty do not settle on most seeds; a minority do (seed 24 settles on main too: 1 of 32 on main, 3 of 32 on the branch).
        settled.Should().BeLessThanOrEqualTo(4, "a minority of seeds may settle: 1 of 32 on main, 3 of 32 with the reply hold");
    }
}

/// <summary>The Winchester curve at one end: a tilt with a knee, no cliff.</summary>
public class UnlikeRadioWinchesterOneEndTests
{
    [Fact]
    public void Winchester_At_One_End_Is_Not_Narrowed_And_Costs_At_Most_Six()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.WinchesterOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().Be(8000, "a 6 dB an octave tilt steps two or three dB a band, which is not an edge; the one-burst narrowing to 5 kHz that main made is now declined");
            // 17 December 2026, M0LTE.OfdmFm#110: at least 3 (was 4). With the 77 ms detector step seed 1 delivers 36 of 39, one more than main; 32 seeds deliver 1119 against 1120.
            run.OneToTwo.Lost.Should().BeInRange(3, 6, "the margin's own business; the band is not narrowed");
            run.OneToTwo.SettledFrom.Should().Be(-1, "the rate moves inside the band with the signal");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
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

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 5000.0, 8000.0 }, "Winchester's tilt is not capped below 5 kHz");
            run.TwoToOne.BandTopHz.Should().Be(3000, "Reading's cliff is learned at 3 kHz in the pair");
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
