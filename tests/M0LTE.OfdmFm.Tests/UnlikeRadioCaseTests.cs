using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The unlike-radio cases of packet-net/pdn-soundmodem#978, as gated tests. Each prints its table for every seed and asserts only what holds on every
/// seed; the figures are in <c>docs/unlike-radios.md</c>. Four classes so that the eight cases run in a few processes rather than one long one, which is
/// what the gated tier's memory note asks for; run one at a time on a small machine, or with <c>-maxThreads 2</c>.
/// </summary>
internal static class UnlikeRadioTable
{
    public static void Gate() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of four minutes of steady traffic between two unlike radios, for each case");

    public static UnlikeRun Run(UnlikeCase kind, int seed)
    {
        var run = UnlikeRadioCase.Run(kind, seed);
        Hostile.Say($"# {UnlikeRadioCase.Name(kind)}, seed {seed}");
        Row(run.OneToTwo, "1->2");
        Row(run.TwoToOne, "2->1");
        Hostile.Say(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#   lead-in 1->2 {run.LeadOneMs:F0} ms, 2->1 {run.LeadTwoMs:F0} ms"));
        if (seed == 1)
        {
            int lines = Environment.GetEnvironmentVariable("SM_UNLIKE_DETAIL") == "1" ? 200 : 6;
            foreach (string line in run.Trace.Take(lines))
            {
                Hostile.Say($"#     {line}");
            }
        }

        return run;
    }

    private static void Row(UnlikeDirection d, string way) =>
        Hostile.Say(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"#   {way} offered {d.Offered} refused {d.Refused} sent {d.Sent} delivered {d.Delivered} lost {d.Lost} queued {d.NeverSent} | bursts {d.Bursts} lost {d.LostBursts} [{d.LostIndices}] before settling {d.LostBeforeSettling} | {(d.SettledFormat < 0 ? "never settled" : $"settled {d.SettledRate:F1} kbit/s fmt {d.SettledFormat} from burst {d.SettledFrom}")} stayed {d.StayedSettled}; last 20 {d.TailLowRate:F1} to {d.TailHighRate:F1} kbit/s | first heard {d.FirstHeard:F2} s | recommended {d.RecommendRate:F1} kbit/s, estimate at 2k {d.EstimateLowDb:F0} dB 6.3k {d.EstimateHighDb:F0} dB | band to {d.BandTopHz:F0} Hz from {d.LowEdgeHz:F0} Hz"));

    /// <summary>The runs of one case over the eight seeds.</summary>
    public static List<UnlikeRun> Over_Seeds(UnlikeCase kind)
    {
        var runs = new List<UnlikeRun>();
        for (int seed = 1; seed <= 8; seed++)
        {
            runs.Add(Run(kind, seed));
        }

        return runs;
    }
}

/// <summary>A receiver that passes nothing above 3 kHz, at one end and then at both.</summary>
public class UnlikeRadioReceiverCutTests
{
    [Fact]
    public void One_End_Cut_At_3_kHz_Settles_On_The_4_kHz_Band_And_Loses_Nothing()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the wide direction settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.TwoToOne.StayedSettled.Should().BeTrue();

            run.OneToTwo.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the narrow direction settles once the band is learned");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(127), "on the 4 kHz band, the widest the cut leaves usable");
            run.OneToTwo.StayedSettled.Should().BeTrue("the settled run is heard");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(2, "only the first bursts, before the band is learned, are lost");
            run.OneToTwo.SettledTopHz().Should().BeLessThanOrEqualTo(run.OneToTwo.BandTopHz, "the settled format puts nothing outside the band that was learned");
            run.OneToTwo.EstimateHighDb.Should().BeLessThanOrEqualTo(run.OneToTwo.EstimateLowDb - 20, "the narrow station does measure the roll-off");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }

    [Fact]
    public void Both_Ends_Cut_At_3_kHz_Settle_On_The_3_kHz_Band_In_Both_Directions()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kBothEnds);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                d.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "each direction settles once reading the band");
                d.SettledRate.Should().Be(StandardFormats.Rate(127), "on the 4 kHz band, the widest the cut leaves usable");
                d.SettledFrom.Should().BeLessThanOrEqualTo(12, "the rate settles early and a single lost burst does not move it");
                d.Lost.Should().BeLessThanOrEqualTo(2, "only the systematic burst 20 on 1->2 is lost");
                d.SettledTopHz().Should().BeLessThanOrEqualTo(d.BandTopHz, "the settled format puts nothing outside the band that was learned");
                d.EstimateHighDb.Should().BeLessThanOrEqualTo(d.EstimateLowDb - 20, "each narrow station measures the roll-off");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }

            // 17 December 2026, M0LTE.OfdmFm#109: was StayedSettled. Since #52 (failure classes, "not held" reports) the one burst lost at index 20 (the same on all eight seeds, and
            // lost before #52 too; M0LTE.OfdmFm#127) no longer moves the rate, so the run no longer restarts there: it settles from burst 11 on 1->2 (was 24) and from burst 2 on 2->1
            // (was 1), and delivered is unchanged (304 and 312 of 312 over seeds 1 to 8 on both sides of #52). That loss is systematic at the settled format 127 and only occurs on 1->2.
            (run.OneToTwo.LostBursts - run.OneToTwo.LostBeforeSettling).Should().BeLessThanOrEqualTo(1, "the settled run is heard, but for the one burst lost at index 20");
            LostAfterSettling(run.OneToTwo).Should().BeSubsetOf(new[] { 20 }, "the bursts lost after settling are only the systematic burst 20 (M0LTE.OfdmFm#127)");
            run.TwoToOne.StayedSettled.Should().BeTrue("the settled run is heard on 2->1, which loses nothing");
            (run.TwoToOne.LostBursts - run.TwoToOne.LostBeforeSettling).Should().Be(0, "2->1 loses no burst after settling");
        }
    }

    private static int[] LostAfterSettling(UnlikeDirection d) =>
        d.LostIndices.Length == 0
            ? []
            : d.LostIndices.Split(',').Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).Where(i => i >= d.SettledFrom).ToArray();
}

/// <summary>The measured narrow curve, and a transmitter cut above 3 kHz with a wide receiver.</summary>
public class UnlikeRadioNarrowChannelTests
{
    [Fact]
    public void The_Measured_Narrow_Curve_Stops_At_The_5_kHz_Band_But_Still_Does_Not_Settle()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveNarrowCurveOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().Be(5000, "the band stops at the curve's knee");
            run.OneToTwo.SettledFrom.Should().Be(-1, "the margin still moves the rate inside that band, so the last twenty do not settle");
            run.OneToTwo.Lost.Should().Be(2, "the curve costs two bursts on every seed, as it did before the band was learned");
            run.OneToTwo.EstimateHighDb.Should().BeLessThanOrEqualTo(run.OneToTwo.EstimateLowDb - 10, "the station measures the curve");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }

    [Fact]
    public void A_Transmitter_Cut_Above_3_kHz_Learns_4_Or_5_kHz_And_Delivers_More()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TransmitCut3k);

        foreach (UnlikeRun run in runs)
        {
            // The guard costs one confirming burst before the band moves, so the first datagram comes at 27 to 29 s instead of 16 or 17 s. The wider band it
            // then learns (4 or 5 kHz rather than 4 on every seed) more than pays for the wait: 252 delivered against main's 193 over the eight seeds.
            // 16 December 2026, M0LTE.OfdmFm#106: at most two bursts lost (was none). The narrow end's recommendation now rides on a data burst that fails to decode, so the wide end learns its rate later,
            // and on 3 of 32 seeds bursts are lost to same-slot collisions. Deterministic per seed, not a regression in the rules.
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 2, "the wide station's transmission is unharmed but for at most two bursts");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.TwoToOne.BandTopHz.Should().BeOneOf(new[] { 4000.0, 5000.0 }, "the far receiver learns the band from the shape of what reaches it, on two bursts");
            run.TwoToOne.SettledFrom.Should().Be(-1, "the cut still costs enough at the band edge that the rate does not settle");
            // 17 December 2026, M0LTE.OfdmFm#110: at most 13 (was 12). With the 77 ms detector step seed 7 loses 13; seeds 1 to 8 deliver 242 against 235 before, and 32 seeds 986 against 989.
            run.TwoToOne.Lost.Should().BeInRange(5, 13, "the cut costs bursts at the edge; the count is lower than main's 14 to 17 because the wider band carries more rate");
            // 17 December 2026, M0LTE.OfdmFm#106: below 35 (was 30). Over the eight seeds the first wide burst is heard at 27.5 to 30.4 s on seven and 34.2 s on seed 1, the seed that also loses two bursts to a same-slot collision: the narrow end's recommendation rides on a data burst that fails to decode, so the wide end learns later.
            run.TwoToOne.FirstHeard.Should().BeLessThan(35, "two measured bursts are needed, so the first wide burst is 27 to 30 s in (34 on one seed), not 16 or 17 s");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>The first 150 ms lost, and the same with a narrow receiver at the same end.</summary>
public class UnlikeRadioKeyUpTests
{
    [Fact]
    public void Losing_The_First_150_ms_Of_Every_Transmission_At_One_End_Silences_That_End_Completely()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst150ms);

        foreach (UnlikeRun run in runs)
        {
            // 18 December 2026, M0LTE.OfdmFm#123: the key-up end learns a longer lead-in for its neighbour (packet-net/pdn-soundmodem#890) after three answers in a row are lost, and adds a step once heard, so
            // its full-band bursts are heard and it settles at the top format.
            // 19 December 2026, M0LTE.OfdmFm#133: the far end recommends the 3 kHz band's long opening (formats 145 to 147), which the cut leaves readable, so the key-up end tries a lead-in two symbols longer
            // and keeps it when the far end then recommends a full opening. Seeds 3 and 5, which stayed on format 146 at 88 ms before, now settle at the top format like the rest. The key-up end delivers 37 or
            // 38 of 39 on every seed (29 to 38 before, 265 of 312 against 302 now); the bursts lost are the first ones, before the far end has measured it.
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 1, "the other direction is unharmed but for at most one burst at the top rate");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31), "and settles at the top format, because reports now come back from the key-up end");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 2, "the lead-in is tried longer while the far end still reads the long opening, before a full-band burst is lost");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the key-up still costs the first burst");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format once the lead-in has grown, on every seed");
            run.LeadTwoMs.Should().Be(176, "two steps over the default: the trial's");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "the other end keeps the default: its bursts are heard");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }

    [Fact]
    public void The_Narrow_Receiver_And_The_Lost_150_ms_At_One_End_Leave_Only_The_Key_Up_One_Way()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kAndLostFirst150ms);

        foreach (UnlikeRun run in runs)
        {
            // 18 December 2026, M0LTE.OfdmFm#123: with the key-up end's lead-in learned, its reports reach the wide end. The narrow end's band is learned at 4 kHz, and on two seeds of eight the one-band
            // widening rule takes it to 5 kHz late in the run; each probe above the cut costs a burst (36 on seeds 7 and 8), besides the systematic burst 20 (M0LTE.OfdmFm#127) and one before settling on seed 2.
            // On three seeds the rate moves between formats 126 and 127 to the end of the run, so it has no final settled run. Over 1200 s the probes go on: 1 to 10 of 199 lost a seed, and the one-end cut
            // without the key-up loses 2 of 199 on every seed the same way (M0LTE.OfdmFm#132).
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 2, "the narrow receiver loses only the systematic burst and a widening probe: its band is learned and the sender stays in it");
            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 4000.0, 5000.0 }, "the band is learned at 4 kHz, the widest the cut leaves usable, and the widening rule may probe one band above");
            run.OneToTwo.SettledFormat.Should().BeOneOf(new[] { -1, 127 }, "on the 4 kHz band when it settles");
            // 19 December 2026, M0LTE.OfdmFm#133: the lead-in trial on the long opening, as in the case above: 37 or 38 of 39 on every seed (30 to 38 before), at the top format and 176 ms on every seed.
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 2, "the end with both faults is heard once its lead-in has grown");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the first bursts are still lost to the key-up");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));
            run.LeadTwoMs.Should().Be(176);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>
/// A slow key-up on a weak path with no carrier indication: a handheld that loses the first 150 ms of each transmission, talking to a base that cannot see its carrier, where the control settles around
/// 10 kbit/s (M0LTE.OfdmFm#133). Before, the lead-in grew only where this station recommended the neighbour 10 kbit/s or more, so on these paths it mostly stayed at 88 ms.
/// </summary>
public class UnlikeRadioWeakPathKeyUpTests
{
    [Fact]
    public void A_Weak_Path_With_Nothing_Wrong_Grows_No_Lead_In()
    {
        UnlikeRadioTable.Gate();
        foreach (UnlikeCase kind in new[] { UnlikeCase.WeakPath, UnlikeCase.WeakerPath })
        {
            foreach (UnlikeRun run in UnlikeRadioTable.Over_Seeds(kind))
            {
                run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "losses on a weak path come both ways, so they grow no lead-in");
                run.LeadTwoMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0);
                run.OneToTwo.Duplicates.Should().Be(0);
                run.TwoToOne.Duplicates.Should().Be(0);
            }
        }
    }

    [Fact]
    public void An_Uneven_Weak_Path_Grows_At_Most_One_Confirmed_Step()
    {
        UnlikeRadioTable.Gate();
        foreach (UnlikeRun run in UnlikeRadioTable.Over_Seeds(UnlikeCase.TransmitCut3kWeakerPath))
        {
            // 20 December 2026, M0LTE.OfdmFm#133 review: the narrow transmitter's full-opening bursts are lost whole now and then, which looks like a key-up until a growth is tried. On seeds 2 and 6 three such
            // in a row came with nothing lost the other way, the lead-in grew, three full-opening bursts were then heard in a row, and the growth was confirmed at 176 ms; once confirmed, fewer answers were
            // lost there than before (the rate had moved to a 3 kHz format), so the comparison keeps it. Delivered 31 and 24 of 39, against 29 and 30 on main. Without the confirmation and the path-loss
            // counting the same seeds went on to 264 ms. The other six keep 88 ms, as on main.
            run.LeadTwoMs.Should().BeOneOf(new[] { BurstRenderer.DefaultLeadSamples / 48.0, 176.0 }, "a growth is confirmed once, and lost answers after it are the path's");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "the wide end's bursts are heard");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 15, "seed 6 delivers 24, against 30 on main");
            run.OneToTwo.Duplicates.Should().Be(0);
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }

    [Fact]
    public void Key_Ups_Longer_Than_A_Step_And_Its_Margin_Are_Learned()
    {
        UnlikeRadioTable.Gate();

        // 20 December 2026, M0LTE.OfdmFm#133 second review: with no carrier sense at either end. Main learned 220 or 264 ms for the 220 ms key-up and delivered 132 of 312; here every seed reaches at least
        // 220 ms and 207 are delivered (seed 2 learns 220 ms only late and delivers 6). For the 250 ms key-up main delivered 160; here the trial on the long opening steps from 176 to 220 ms while the far end
        // reads it better, every seed settles on a full-band format, and 284 are delivered.
        List<UnlikeRun> slow = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst220ms);
        foreach (UnlikeRun run in slow)
        {
            run.LeadTwoMs.Should().BeGreaterThanOrEqualTo(220, "the lead-in covers the key-up");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0);
            run.TwoToOne.Duplicates.Should().Be(0);
        }

        slow.Sum(r => r.TwoToOne.Delivered).Should().BeGreaterThanOrEqualTo(200);

        foreach (UnlikeRun run in UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst250ms))
        {
            run.LeadTwoMs.Should().BeGreaterThanOrEqualTo(220, "the trial reaches the full opening");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 4);
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }

    [Fact]
    public void A_Slow_Key_Up_On_A_Weak_Path_Grows_Its_Lead_In()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst150msWeakPath);

        foreach (UnlikeRun run in runs)
        {
            // 19 December 2026: before, the lead-in grew on three seeds of eight and the other five stayed at 88 ms on format 145 (4.5 kbit/s, the 3 kHz band's long opening). Now it grows on every seed,
            // by the trial on the long opening or by lost answers, and the link runs at the 10 kbit/s the control does. The key-up end delivers 28 to 35 of 39 (28 to 38 before, 278 of 312 against 266 now; the
            // control delivers 33 to 37 at 10 kbit/s): format 145 lost less than the faster formats the path then carries, at less than half the rate.
            run.LeadTwoMs.Should().Be(176, "the key-up end learns the lead-in on every seed");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "the other end keeps the default");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 11);
            run.OneToTwo.Duplicates.Should().Be(0);
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }

    [Fact]
    public void A_Slow_Key_Up_On_A_Weaker_Path_Is_No_Longer_Silenced()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst150msWeakerPath);

        foreach (UnlikeRun run in runs)
        {
            // 19 December 2026: before, the far end recommended format 109 (3.7 kbit/s, full opening), every burst lost its opening, the lead-in never grew below 10 kbit/s, and the key-up end delivered 2
            // to 5 of 39 on every seed (23 of 312). Now it delivers 28 to 33 (247), against 34 to 38 for the control. 20 December 2026: 28 on seed 2, where it was 30, since a growth now waits for
            // three full openings heard in a row before its margin step.
            run.LeadTwoMs.Should().Be(176, "the lost answers grow the lead-in, whatever the rate");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 11, "the key-up end is heard once the lead-in has grown");
            run.OneToTwo.Duplicates.Should().Be(0);
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }
}

/// <summary>The control, and the 300 ms of deafness after transmitting.</summary>
public class UnlikeRadioDeafnessTests
{
    [Fact]
    public void Two_Wide_Radios_Carry_Everything_At_The_Top_Rate_On_Every_Seed()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.Control);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                d.Delivered.Should().Be(d.Offered, "a good path with two wide radios loses nothing");
                d.SettledRate.Should().Be(StandardFormats.Rate(31), "and settles at the top format");
                d.SettledFrom.Should().BeGreaterThanOrEqualTo(0);
                d.StayedSettled.Should().BeTrue();
                d.Duplicates.Should().Be(0);
            }
        }
    }

    [Fact]
    public void Three_Hundred_Milliseconds_Of_Deafness_After_Transmitting_Costs_Nothing_At_This_Traffic()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.Deaf300msAfterTransmitting);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                d.Lost.Should().Be(0, "ordinary traffic waits far longer than 300 ms after the other station stops, so the deaf spell never meets a burst");
                d.SettledRate.Should().Be(StandardFormats.Rate(31));
                d.StayedSettled.Should().BeTrue();
                d.Duplicates.Should().Be(0);
            }
        }
    }
}
