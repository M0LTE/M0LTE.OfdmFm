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
    public void One_End_Cut_At_3_kHz_At_The_Receiver_Costs_Nothing_In_This_Simulator()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the wide direction settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.TwoToOne.StayedSettled.Should().BeTrue();

            // 23 December 2026, M0LTE.OfdmFm#152 (receive window): was "settles on the 4 kHz band" (format 127, 34.2 kbit/s, band learned as 4 kHz, the estimate 20 dB lower at 6.3 kHz than at 2 kHz, up to
            // 2 lost). That was the late start, not the cut: the low-pass pulled the found start 5 to 6 samples late, which capped every tone (35 dB at 2 kHz and 11 dB at 6.3 kHz on a 60 dB path).
            // Read from the window's start the estimate is 52 to 56 dB at 2 kHz and 43 to 46 dB at 6.3 kHz, the band stays at 8 kHz, and the direction settles at the top format from its second
            // burst with nothing lost, on all eight seeds. The simulator adds its noise before the receive filter and none after, so a cut at the receiver takes signal and noise alike and
            // costs nothing here; a real receiver's audio chain has a floor of its own, which this harness does not model.
            run.OneToTwo.SettledFrom.Should().BeInRange(0, 1, "the direction into the cut receiver settles at once");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format: the cut takes signal and noise alike");
            run.OneToTwo.StayedSettled.Should().BeTrue("the settled run is heard");
            run.OneToTwo.Lost.Should().Be(0, "nothing is lost");
            run.OneToTwo.BandTopHz.Should().Be(8000, "no band is learned: the tones above the cut measure nearly as well as those below");
            run.OneToTwo.EstimateHighDb.Should().BeGreaterThanOrEqualTo(run.OneToTwo.EstimateLowDb - 16, "the cut no longer reads as an edge");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }

    [Fact]
    public void Both_Ends_Cut_At_3_kHz_At_The_Receiver_Cost_Nothing_In_This_Simulator()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kBothEnds);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                // 23 December 2026, M0LTE.OfdmFm#152 (receive window): was format 127 (34.2 kbit/s) on a learned 4 kHz band in both directions, settled by burst 12, at most 2 lost, the estimate 20 dB lower
                // at 6.3 kHz than at 2 kHz, and the one systematic loss at burst 20 on 1->2 (M0LTE.OfdmFm#127). All of it was the late start a low-pass gives (see the one-end case above). Now each
                // direction settles at the top format from its second burst and loses nothing on any of the eight seeds, the burst at index 20 included: 312 of 312 each way (was 304 and 312).
                d.SettledFrom.Should().BeInRange(0, 1, "each direction settles at once");
                d.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format: a cut at the receiver takes signal and noise alike");
                d.StayedSettled.Should().BeTrue("the settled run is heard");
                d.Lost.Should().Be(0, "nothing is lost");
                d.BandTopHz.Should().Be(8000, "no band is learned");
                d.EstimateHighDb.Should().BeGreaterThanOrEqualTo(d.EstimateLowDb - 16, "the cut no longer reads as an edge");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }
        }
    }
}

/// <summary>The measured narrow curve, and a transmitter cut above 3 kHz with a wide receiver.</summary>
public class UnlikeRadioNarrowChannelTests
{
    [Fact]
    public void The_Measured_Narrow_Curve_At_The_Receiver_Costs_Nothing_In_This_Simulator()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveNarrowCurveOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#152 (receive window): was "stops at the 5 kHz band but still does not settle": band 5 kHz, never settled, 2 lost on every seed, the estimate at least 10 dB
            // lower at 6.3 kHz. The curve is a low-pass at the receiver, and what it cost was the late start it gave. Now the band stays at 8 kHz and the direction settles at the top format from
            // its second burst with nothing lost on all eight seeds (312 of 312, was 296); the estimate is 54 to 57 dB at 2 kHz and 45 to 47 dB at 6.3 kHz. As with the cut above, the simulator
            // has no noise after the receive filter, so the curve takes signal and noise alike.
            run.OneToTwo.BandTopHz.Should().Be(8000, "no band is learned");
            run.OneToTwo.SettledFrom.Should().BeInRange(0, 1, "the direction settles at once");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.OneToTwo.Lost.Should().Be(0, "nothing is lost");
            run.OneToTwo.EstimateHighDb.Should().BeGreaterThanOrEqualTo(run.OneToTwo.EstimateLowDb - 16, "the curve no longer reads as an edge");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }

    [Fact]
    public void A_Transmitter_Cut_Above_3_kHz_Learns_3_kHz_And_Loses_Nothing()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.TransmitCut3k);

        foreach (UnlikeRun run in runs)
        {
            // 23 December 2026, M0LTE.OfdmFm#152 (receive window): was "learns 4 or 5 kHz and delivers more": band 4 or 5 kHz, never settled, 5 to 13 lost in the cut direction, its first burst heard
            // at 27 to 34 s, and up to two lost the other way. A cut at the transmitter does take the signal and leave the noise, so there is a real edge here, and it is now measured for what it
            // is: 50 to 53 dB at 2 kHz and 14 to 22 dB at 6.3 kHz. The band is learned as 3 kHz on every seed, the direction settles on format 159 (25.4 kbit/s, the top of that band) from its
            // third burst and loses nothing, and its first burst is heard at 9.5 to 10.5 s. Over the eight seeds 312 of 312 are delivered each way (was 258 in the cut direction).
            run.OneToTwo.Delivered.Should().Be(run.OneToTwo.Offered, "the wide station's transmission is unharmed");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.TwoToOne.BandTopHz.Should().Be(3000, "the far receiver learns the band from the shape of what reaches it");
            run.TwoToOne.SettledFrom.Should().BeInRange(0, 2, "the rate settles as soon as the band is learned");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(FirstList.Old(159)), "at the top of the 3 kHz band");
            run.TwoToOne.StayedSettled.Should().BeTrue();
            run.TwoToOne.Lost.Should().Be(0, "nothing is lost");
            run.TwoToOne.EstimateHighDb.Should().BeLessThanOrEqualTo(run.TwoToOne.EstimateLowDb - 20, "the far receiver does measure the cut");
            run.TwoToOne.FirstHeard.Should().BeLessThan(12, "the first burst is heard on the first exchange");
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
            // its full-band bursts are heard and it settles at the top format. On seeds 3 and 5 the link never leaves format 146's longer opening, nothing is lost to the key-up after the first burst, and the
            // lead-in stays at the default. Over the eight seeds the key-up end delivers 26 to 38 of 39 (it delivered 6 or 7 before); the bursts lost are the ones before the lead-in has grown.
            // 23 December 2026, M0LTE.OfdmFm#152 (receive window): no assertion changed, but seeds 3 and 5 no longer stay on format 146. A burst that has lost its first 150 ms is read through what is
            // left of a three-symbol opening and measures 8 dB on a 60 dB path, an estimate of -2.3 dB, at which format 146 (3 kHz band, 5.07 kbit/s, an opening that survives the key-up) and
            // format 111 (5 kHz band, 4.72 kbit/s, a one-symbol opening that does not) are within a hair of each other in the receiver's choice. Those two seeds used to fall on 146 and sit at
            // 5.07 kbit/s for the whole run with one or two lost; they now fall on 111 like the other six, lose the bursts sent before the lead-in has grown, and then run at 70.4 kbit/s. So all
            // eight seeds settle at the top format with a 176 ms lead-in, and the key-up end delivers 259 of 312 over the eight seeds where it delivered 265 (29 to 34 a seed, was 29 to 38).
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 1, "the other direction is unharmed but for at most one burst at the top rate");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31), "and settles at the top format, because reports now come back from the key-up end");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 13, "the lead-in grows after three lost answers, and the key-up costs nothing after it");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the key-up still costs the first burst");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate settles");
            run.TwoToOne.SettledRate.Should().BeOneOf(new[] { StandardFormats.Rate(31), StandardFormats.Rate(FirstList.Old(146)) }, "the top format once the lead-in has grown, or format 146 where the link never left its longer opening");
            run.LeadTwoMs.Should().Be(run.TwoToOne.SettledFormat == FirstList.Old(146) ? BurstRenderer.DefaultLeadSamples / 48.0 : 176, "two steps: the one that made the bursts heard and one in hand");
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
            // 23 December 2026, M0LTE.OfdmFm#152 (receive window): the direction into the cut receiver was "at most 2 lost, band 4 or 5 kHz, format 127 when it settles" (it settled on five seeds of eight).
            // The cut at the receiver no longer costs anything in this simulator (see UnlikeRadioReceiverCutTests): the band stays at 8 kHz and the direction settles at the top format from its
            // third burst and loses nothing, on all eight seeds (312 of 312, was 306). The key-up direction's assertions are unchanged; over the eight seeds it delivers 251 of 312 where it
            // delivered 262: seed 4 no longer sits on format 146 at 5.07 kbit/s (the same near-tie as in the test above; 33 delivered, was 38), and on the other seeds the lead-in grows after 4 to 10
            // lost bursts where it was 5 to 9, which moves with the timing of the other direction's now shorter bursts.
            run.OneToTwo.Delivered.Should().Be(run.OneToTwo.Offered, "the cut receiver loses nothing");
            run.OneToTwo.BandTopHz.Should().Be(8000, "no band is learned");
            run.OneToTwo.SettledFormat.Should().Be(31, "the top format");
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 13, "the end with both faults is heard once its lead-in has grown");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the first bursts are still lost to the key-up");
            run.TwoToOne.SettledRate.Should().BeOneOf(new[] { StandardFormats.Rate(31), StandardFormats.Rate(FirstList.Old(146)) });
            run.LeadTwoMs.Should().Be(run.TwoToOne.SettledFormat == FirstList.Old(146) ? BurstRenderer.DefaultLeadSamples / 48.0 : 176);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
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
