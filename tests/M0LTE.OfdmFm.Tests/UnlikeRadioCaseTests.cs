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

    /// <summary>
    /// Station numbers for the two ends, for a figure that is judged on its mean. A number is in every header a station sends and the header seeds the payload's scrambler, so each pair gives every burst of a run
    /// another waveform with nothing else changed; which bursts are lost at the edge of what a path carries moves with it by more than most changes do (24 December 2026, M0LTE.OfdmFm#158: over eight waveforms
    /// the count delivered in one case had a standard deviation of 7 to 13 of 312). A fixed rule, eight apart, not a choice among results.
    /// </summary>
    public static readonly int[][] NumberPairs = [[1, 2], [9, 10], [17, 18], [25, 26]];

    public static UnlikeRun Run(UnlikeCase kind, int seed, int[]? numbers = null)
    {
        var run = UnlikeRadioCase.Run(kind, seed, numbers: numbers);
        Hostile.Say($"# {UnlikeRadioCase.Name(kind)}, seed {seed}{(numbers is null ? string.Empty : $", stations {numbers[0]} and {numbers[1]}")}");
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
            $"#   {way} offered {d.Offered} refused {d.Refused} sent {d.Sent} delivered {d.Delivered} lost {d.Lost} queued {d.NeverSent} | bursts {d.Bursts} lost {d.LostBursts} [{d.LostIndices}] before settling {d.LostBeforeSettling} | {(d.SettledFormat < 0 ? "never settled" : $"settled {d.SettledRate:F1} kbit/s fmt {d.SettledFormat} from burst {d.SettledFrom}")} stayed {d.StayedSettled}; last 20 {d.TailLowRate:F1} to {d.TailHighRate:F1} mean {d.TailMeanRate():F2} kbit/s | first heard {d.FirstHeard:F2} s | recommended {d.RecommendRate:F1} kbit/s, estimate at 2k {d.EstimateLowDb:F0} dB 6.3k {d.EstimateHighDb:F0} dB | band to {d.BandTopHz:F0} Hz from {d.LowEdgeHz:F0} Hz"));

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

    /// <summary>Datagrams delivered one way over eight seeds (of 312), the mean over the pairs of station numbers.</summary>
    public static double MeanDelivered(List<UnlikeRun> runs, Func<UnlikeRun, UnlikeDirection> way) => runs.Sum(r => way(r).Delivered) / (double)NumberPairs.Length;

    /// <summary>The runs of one case over the eight seeds with each pair of station numbers: 32 runs, for figures judged on their mean.</summary>
    public static List<UnlikeRun> Over_Seeds_And_Headers(UnlikeCase kind)
    {
        var runs = new List<UnlikeRun>();
        foreach (int[] numbers in NumberPairs)
        {
            for (int seed = 1; seed <= 8; seed++)
            {
                runs.Add(Run(kind, seed, numbers));
            }
        }

        return runs;
    }
}

/// <summary>A receiver that passes nothing above 3 kHz, at one end and then at both.</summary>
public class UnlikeRadioReceiverCutTests
{
    [Fact]
    public void One_End_Cut_At_3_kHz_At_The_Receiver_Settles_On_The_5_kHz_Band_And_Loses_Nothing()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.ReceiveCut3kOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the wide direction settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.TwoToOne.StayedSettled.Should().BeTrue();

            // 23 December 2026, M0LTE.OfdmFm#151: a receiver cut has the sound card's noise after it (UnlikeRadioCase). The same day, with the window fix (#152) and no such noise, the cut cost nothing:
            // the top format, 8 kHz band. With it the tones above the cut are weaker than those below: every seed learns 5 kHz and settles on format 95 by its fifth burst, losing nothing.
            run.OneToTwo.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the direction into the cut receiver settles once the band is learned; the mean below holds how soon");
            // 24 December 2026, M0LTE.OfdmFm#158: was format 95, the top of the 5 kHz band (43.3 kbit/s). A wider band may now be used when it opens the same way, with every carrier above the learned top counted as nothing: format 61, 6.5 kHz wide, holds on the carriers under 5 kHz and carries 44.4 kbit/s. Still nothing lost on any seed.
            // 25 December 2026, M0LTE.OfdmFm#158: an edge is a wall now, and this corner seldom reads as one: 26 of 32 runs stay at the top format from their second burst, and the other six settle on 45.7 to 50.1 kbit/s, under a
            // learned top of 5 or 5.75 kHz. It was 44.4. Nothing lost.
            run.OneToTwo.SettledRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(61), "no slower than on the carriers under the cut alone");
            run.OneToTwo.StayedSettled.Should().BeTrue("the settled run is heard");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(1, "a loss is rare; the mean below holds how rare");
            run.OneToTwo.BandTopHz.Should().BeGreaterThanOrEqualTo(5000, "the cut takes no more than is behind it");
            run.OneToTwo.EstimateHighDb.Should().BeLessThanOrEqualTo(run.OneToTwo.EstimateLowDb - 10, "the station measures the cut");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        // 24 December 2026, M0LTE.OfdmFm#158: judged on the mean over four waveforms (UnlikeRadioTable.NumberPairs). With one, whether seed 2 settled by its fifth or its seventh burst was chance.
        runs.Average(r => r.OneToTwo.SettledFrom).Should().BeLessThanOrEqualTo(4, "the rate settles within the first bursts");
        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(60, "most runs use the whole band (66.6 measured)");
        UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo).Should().BeGreaterThanOrEqualTo(311, "next to nothing is lost");
    }

    [Fact]
    public void Both_Ends_Cut_At_3_kHz_At_The_Receiver_Settle_On_The_5_kHz_Band()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kBothEnds);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                // 23 December 2026, M0LTE.OfdmFm#151: with the sound card's noise after each cut, both directions learn 5 kHz and settle on format 95 by the sixth burst, losing nothing (as one end above).
                // 25 December 2026, M0LTE.OfdmFm#158: 14 of the 16 directions stay at the top format from their second burst. One settles on format 95 from its sixth, and one on format 62 from its 24th, having crept up to it.
                d.SettledFrom.Should().BeInRange(0, 23, "each direction settles");
                d.SettledRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(61), "no slower than on the carriers under the cut alone, as one end above");
                d.StayedSettled.Should().BeTrue("the settled run is heard");
                d.Lost.Should().Be(0, "nothing is lost");
                d.BandTopHz.Should().BeGreaterThanOrEqualTo(5000, "the cut takes no more than is behind it");
                d.EstimateHighDb.Should().BeLessThanOrEqualTo(d.EstimateLowDb - 10, "each station measures the cut");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }
        }

        runs.SelectMany(r => new[] { r.OneToTwo, r.TwoToOne }).Count(d => d.SettledFrom <= 5).Should().BeGreaterThanOrEqualTo(14, "all but one or two settle within five bursts, as before (15 of 16 measured)");
    }
}

/// <summary>The measured narrow curve, and a transmitter cut above 3 kHz with a wide receiver.</summary>
public class UnlikeRadioNarrowChannelTests
{
    [Fact]
    public void The_Measured_Narrow_Curve_At_The_Receiver_Settles_On_The_6_5_kHz_Band_And_Loses_Nothing()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveNarrowCurveOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            // 23 December 2026, M0LTE.OfdmFm#151: with the sound card's noise after the curve (and 1025 taps) the direction learns 6.5 kHz and settles on format 63, losing nothing; without the noise it was
            // the top format on the 8 kHz band.
            // 25 December 2026, M0LTE.OfdmFm#158: an edge is a wall now, and this curve is a slope: 8 kHz and the top format (70.4 kbit/s, was 56.9) from the second burst on every seed. Still nothing lost.
            run.OneToTwo.BandTopHz.Should().Be(8000, "a slope needs no edge");
            // 24 December 2026, M0LTE.OfdmFm#158 (the burst search through each opening's band): the limit was burst 16, which seed 2 used in full. Bursts fall at other moments of the noise, and the two that must agree
            // before a band is learned come at 14, 21, 8, 13, 10, 4, 12 and 13 (were 13, 16, 8, 13, 10, 4, 10 and 14). Until then the direction runs at the top format and loses nothing.
            run.OneToTwo.SettledFrom.Should().BeInRange(0, 5, "the direction settles");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.OneToTwo.Lost.Should().Be(0, "nothing is lost");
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

            // 24 December 2026, M0LTE.OfdmFm#158 (2048 formats and the probe): was 3 kHz and format 159 (25.4 kbit/s). There is a 3.5 kHz top to choose now, and it carries 30.4 kbit/s. Still nothing lost.
            run.TwoToOne.BandTopHz.Should().Be(3500, "the far receiver learns the band from the shape of what reaches it");
            // 25 December 2026: burst 3 on six seeds and 4 on two (was 3 on all).
            run.TwoToOne.SettledFrom.Should().BeInRange(0, 3, "the rate settles as soon as the band is learned");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(157), "two steps under the top of the 3.5 kHz band");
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
            // 24 December 2026, M0LTE.OfdmFm#133: the far end reads the cut opening from the training that arrived, tells this end how much was missing (61 ms) in the Lead item, and
            // recommends only formats whose opening survives the cut until a burst arrives whole. So the lead-in goes to 168 ms in one step after three bursts and nothing is lost but
            // what was sent before the far end had heard this station at all, or before two cut bursts running had shown the cut for a key-up's: 1 to 3 bursts a seed over twenty-four
            // seeds (899 of 936 delivered; main delivers the same 899 and sits at 5.07 kbit/s on every one). No seed may end slow: format 146 as an end state was the fault, and is no
            // longer allowed.
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 3, "only what is sent before the far end knows of the key-up is lost");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the key-up still costs the first burst");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "the top format on every seed");
            run.LeadTwoMs.Should().Be(168, "the 88 ms it had, the 61 ms the far end measured as missing, to the Lead item's 4 ms, and the 20 ms margin");
            run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "the other end keeps the default: its bursts are heard");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }

    [Fact]
    public void The_Narrow_Receiver_And_The_Lost_150_ms_At_One_End_Leave_Only_The_Key_Up_One_Way()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds_And_Headers(UnlikeCase.ReceiveCut3kAndLostFirst150ms);

        foreach (UnlikeRun run in runs)
        {
            // 18 December 2026, M0LTE.OfdmFm#123: with the key-up end's lead-in learned, its reports reach the wide end. The narrow end's band is learned at 4 kHz, and on two seeds of eight the one-band
            // widening rule takes it to 5 kHz late in the run; each probe above the cut costs a burst (36 on seeds 7 and 8), besides the systematic burst 20 (M0LTE.OfdmFm#127) and one before settling on seed 2.
            // On three seeds the rate moves between formats 126 and 127 to the end of the run, so it has no final settled run. Over 1200 s the probes go on: 1 to 10 of 199 lost a seed, and the one-end cut
            // without the key-up loses 2 of 199 on every seed the same way (M0LTE.OfdmFm#132).
            // 23 December 2026, M0LTE.OfdmFm#152 and #151: the direction into the cut receiver has the sound card's noise after the cut. It learns 5 kHz, settles on format 95 and loses nothing on any seed.
            // The key-up direction delivers 261 of 312 over the eight seeds (30 to 34 a seed).
            // 24 December 2026, M0LTE.OfdmFm#158 (the burst search through each opening's band): it loses one datagram of 312, on seed 2, to a collision: station 2 keyed a query 0.19 s after station 1 had keyed,
            // before any station can have found the burst. When a query falls moves with when bursts are noticed. The key-up direction delivers 251.
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 1, "the cut receiver loses next to nothing: see the mean below");
            run.OneToTwo.BandTopHz.Should().BeGreaterThanOrEqualTo(4500, "the cut takes no more than is behind it");
            // 24 December 2026, M0LTE.OfdmFm#158: was format 95; format 61 for the reason given at the receiver cut above.
            // 25 December 2026, M0LTE.OfdmFm#158: an edge is a wall now, as at the receiver cut above: 28 of 32 runs stay at the top format, three settle on format 61 under a learned top of 5 kHz (44.4) and one on format 60 under 4.5 kHz (39.2).
            run.OneToTwo.SettledRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(60), "about what the carriers under the cut alone carry, or more");
            // 24 December 2026, M0LTE.OfdmFm#133: as the case above. 1 to 3 bursts lost a seed over twenty-four seeds (899 of 936 delivered), every seed at the top format; seed 8, which
            // two crossing queries and the fallback's bar left at format 159 on main, among them: the cut is measured and the lead-in lengthened before any query is owed.
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 3, "the end with both faults loses only what it sends before it is heard");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the first burst is still lost to the key-up");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));
            run.LeadTwoMs.Should().Be(168);
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }

        runs.Average(r => r.OneToTwo.TailMeanRate()).Should().BeGreaterThanOrEqualTo(60, "most runs use the whole band (67.0 measured)");

        // 24 December 2026, M0LTE.OfdmFm#158: judged on the mean over four waveforms; it was every datagram of eight seeds, with one waveform. 309.75 of 312 measured, main 311 with one waveform: seeds 4 and 7
        // lose their fourth burst, keyed 0.3 s after a burst of the other station, before any station can have found it. That is the same kind of collision main has on seed 2, and nothing else is lost but one burst.
        UnlikeRadioTable.MeanDelivered(runs, r => r.OneToTwo).Should().BeGreaterThanOrEqualTo(309, "the cut receiver loses nothing but what is keyed over");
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
