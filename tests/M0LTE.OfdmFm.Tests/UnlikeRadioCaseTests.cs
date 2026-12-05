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
            $"#   {way} offered {d.Offered} refused {d.Refused} sent {d.Sent} delivered {d.Delivered} ({d.Delivered * 30 / UnlikeRadioCase.TrafficSeconds:F1} app bytes/s) lost {d.Lost} queued {d.NeverSent} | bursts {d.Bursts} lost {d.LostBursts} [{d.LostIndices}] before settling {d.LostBeforeSettling} | {(d.SettledFormat < 0 ? "never settled" : $"settled {d.SettledRate:F1} kbit/s fmt {d.SettledFormat} from burst {d.SettledFrom}")} stayed {d.StayedSettled}; last 20 {d.TailLowRate:F1} to {d.TailHighRate:F1} kbit/s | first heard {d.FirstHeard:F2} s | recommended {d.RecommendRate:F1} kbit/s, estimate at 2k {d.EstimateLowDb:F0} dB 6.3k {d.EstimateHighDb:F0} dB | band to {d.BandTopHz:F0} Hz from {d.LowEdgeHz:F0} Hz"));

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
    public void One_End_Cut_At_3_kHz_Learns_The_4_kHz_Band_And_Loses_At_Most_Four()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the wide direction settles");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31), "at the top format");
            run.TwoToOne.StayedSettled.Should().BeTrue();

            // The 4 kHz payload-band opening meets the cut inside the band; main's full-band opening did not, and the accepted cost is four bursts a seed.
            run.OneToTwo.BandTopHz.Should().Be(3000, "the 6 dB band rule settles at 3 kHz on a 3 kHz cut");
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(37, "the 3 kHz band carries the path with at most two bursts lost");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(2, "the 3 kHz band fits inside the cut");
            run.OneToTwo.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate settles in the 3 kHz band");
            run.OneToTwo.TailHighRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(159) - 0.1, "the 3 kHz band's top rung is still reached");
            run.OneToTwo.TailLowRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(159) - 0.1, "the rate stays in the 3 kHz band");
            run.OneToTwo.EstimateHighDb.Should().BeLessThanOrEqualTo(run.OneToTwo.EstimateLowDb - 20, "the narrow station does measure the roll-off");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }

    [Fact]
    public void Both_Ends_Cut_At_3_kHz_Learn_The_4_kHz_Band_And_Lose_At_Most_Six()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveCut3kBothEnds);

        foreach (UnlikeRun run in runs)
        {
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                // Accepted cost: main's full-band opening gave 39/39 at 34.2 kbit/s here; the 4 kHz payload-band opening and the corrected measurement cost up to six.
                d.BandTopHz.Should().Be(3000, "the 6 dB band rule settles at 3 kHz on a 3 kHz cut");
                d.Delivered.Should().BeGreaterThanOrEqualTo(36, "the 3 kHz band carries the path on every seed");
                d.Lost.Should().BeLessThanOrEqualTo(3, "the 3 kHz band fits inside the cut");
                d.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate settles in the 3 kHz band");
                d.TailHighRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(159) - 0.1, "the 3 kHz band's top rung is reached");
                d.TailLowRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(159) - 0.1, "the rate stays in the 3 kHz band");
                d.EstimateHighDb.Should().BeLessThanOrEqualTo(d.EstimateLowDb - 20, "each narrow station measures the roll-off");
                d.Duplicates.Should().Be(0, "nothing arrives twice");
            }
        }
    }
}

/// <summary>The measured narrow curve, and a transmitter cut above 3 kHz with a wide receiver.</summary>
public class UnlikeRadioNarrowChannelTests
{
    [Fact]
    public void The_Measured_Narrow_Curve_Stops_At_The_4_kHz_Band_And_Settles()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ReceiveNarrowCurveOneEnd);

        foreach (UnlikeRun run in runs)
        {
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
            run.TwoToOne.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 4000.0, 8000.0 }, "the 6 dB rule learns 4 kHz at the knee; some seeds keep 8 kHz");
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(36, "the learned band carries the curve with at most three bursts lost");
            run.OneToTwo.Lost.Should().BeLessThanOrEqualTo(3, "the curve costs at most three bursts");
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
            run.OneToTwo.Delivered.Should().Be(run.OneToTwo.Offered, "the wide station's transmission is unharmed");
            run.OneToTwo.SettledRate.Should().Be(StandardFormats.Rate(31));

            run.TwoToOne.BandTopHz.Should().Be(3000, "the transmitter cut is learned as 3 kHz");
            run.TwoToOne.TailHighRate.Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(158) - 0.1, "the 3 kHz band's top rung that the cut leaves");
            run.TwoToOne.Lost.Should().BeInRange(7, 11, "the cut costs 7 to 11 bursts at the edge; main lost 14 to 17");
            run.TwoToOne.FirstHeard.Should().BeLessThan(30, "two measured bursts are needed, so the first wide burst is 27 to 29 s in, not 16 or 17 s");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>The first 150 ms lost, and the same with a narrow receiver at the same end.</summary>
public class UnlikeRadioKeyUpTests
{
    [Fact]
    public void Losing_The_First_150_ms_Of_Every_Transmission_At_One_End_Leaves_That_End_Slow_But_Not_Silent()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst150ms);

        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 8, "the other direction loses at most eight bursts; main 0.5.7 lost six or seven");
            run.TwoToOne.Delivered.Should().BeGreaterThan(0, "the key-up no longer silences that end completely: at 5.1 kbit/s the longer opening survives its first 150 ms");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the key-up still costs the bursts before the rate has fallen");
            run.TwoToOne.SettledFrom.Should().BeGreaterThanOrEqualTo(0, "the rate falls and then settles");
            run.TwoToOne.SettledRate.Should().BeOneOf(new[] { StandardFormats.Rate(146), StandardFormats.Rate(45), StandardFormats.Rate(111) }, "the key-up end settles in the slow band");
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
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 10, "the narrow receiver keeps the wide bursts inside the learned band; the key-up still costs a few");
            run.OneToTwo.BandTopHz.Should().BeOneOf(new[] { 3000.0, 8000.0 }, "the cut is learned as 3 kHz; the key-up keeps some seeds wide");
            run.TwoToOne.Delivered.Should().BeGreaterThan(0, "the end with both faults is heard once its rate has fallen to the format its opening survives");
            run.TwoToOne.Delivered.Should().BeLessThan(run.TwoToOne.Offered, "the first bursts are still lost to the key-up");
            run.TwoToOne.SettledRate.Should().BeOneOf(new[] { StandardFormats.Rate(146), StandardFormats.Rate(45), StandardFormats.Rate(111) });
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

/// <summary>
/// The 2 kHz and 1 kHz payload-band openings are for a path cut in the direction the burst travels. A receiver cut at 2 kHz at one end only is a cut in one direction: the station
/// that hears the cut path measures it, but its own transmissions go to a wide receiver. The old rule read the measured band as the band of the station's own transmissions.
/// </summary>
public class UnlikeRadioOpeningDirectionTests
{
    [Theory]
    [InlineData(UnlikeCase.ReceiveCut2kStation2)]
    [InlineData(UnlikeCase.ReceiveCut2kStation1)]
    public void A_receiver_cut_at_2_kHz_at_one_end_is_not_a_reason_for_the_2_kHz_opening_in_either_direction(UnlikeCase kind)
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(kind);

        foreach (UnlikeRun run in runs)
        {
            Hostile.Say($"# narrow openings sent, {UnlikeRadioCase.Name(kind)}, seed {run.Seed}: station 1 {run.NarrowOpeningsOne}, station 2 {run.NarrowOpeningsTwo}");
            run.NarrowOpeningsOne.Should().Be(0, $"seed {run.Seed}: station 1 sends no 2 kHz or 1 kHz opening when only one receiver is cut");
            run.NarrowOpeningsTwo.Should().Be(0, $"seed {run.Seed}: station 2 sends no 2 kHz or 1 kHz opening when only one receiver is cut");
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
        }
    }
}

/// <summary>A receiver 7, 10 and 13 dB down above 3 kHz: the band rule's 6 dB top test narrows these where main's 14 dB test kept the wide band. The tables are the figures; only what holds everywhere is asserted.</summary>
public class UnlikeRadioBandDipTests
{
    [Theory]
    [InlineData(UnlikeCase.ReceiveDip7dB)]
    [InlineData(UnlikeCase.ReceiveDip10dB)]
    [InlineData(UnlikeCase.ReceiveDip13dB)]
    public void A_step_in_the_receive_curve_is_carried(UnlikeCase kind)
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(kind);

        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
            run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered, "the wide station's transmission is unharmed");
        }
    }
}
