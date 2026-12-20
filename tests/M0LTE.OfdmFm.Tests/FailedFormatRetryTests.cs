using System.Globalization;
using System.Text.RegularExpressions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// M0LTE.OfdmFm#135: a rate that has not worked from a station (it has decoded less often than it failed), failing as too ambitious, is not offered again at the same measured quality two bursts later: the cap waits
/// <see cref="LinkAdaptation.RepeatWait"/> decoded bursts, or until the path measures <see cref="LinkAdaptation.DropDb"/> better. A rate that has decoded at least as often as it failed keeps the usual two bursts, and the cap is
/// the fastest rate under the failure that decoded lately, in whatever band.
/// </summary>
public class FailedFormatRetryTests
{
    private const int Sender = 2;

    /// <summary>The format the tests settle at: band 0, rung 27, at full drive like the faster rungs above it (so a flat quality reads the same on them), and slower than the fastest format, which a 50 dB path supports.</summary>
    private const int Settled = 27;

    [Fact]
    public void A_Rate_That_Never_Worked_Waits_64_Bursts_Each_Time_It_Fails_At_The_Same_Quality()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        StandardFormats.Rate(fast).Should().BeGreaterThan(StandardFormats.Rate(Settled), "the path supports more than the bursts so far were sent at");

        var waits = new List<int>();
        for (int failure = 1; failure <= 3; failure++)
        {
            t = Fail(station, fast, good, t);
            nb.Hold.Should().Be(StandardFormats.Slower(fast, 1), "failure {0}: held one rung slower, faster than the rate that has worked", failure);
            (int bursts, t) = DecodeUntilBackAt(station, nb, fast, good, t);
            waits.Add(bursts);
        }

        // Before #135 each came back in three: two bursts, then the step up's second.
        waits.Should().AllSatisfy(w => w.Should().BeInRange(LinkAdaptation.RepeatWait, LinkAdaptation.RepeatWait + 1), string.Join(",", waits));
    }

    [Fact]
    public void A_Rate_That_Has_Worked_Keeps_The_Two_Burst_Wait_On_A_Quiet_Link()
    {
        // A keyboard link: a burst a minute, at a rate that works with about 3% lost. A failure after a quiet spell is put down to the format being too ambitious (it last decoded more
        // than 30 s before), but the rate has decoded far more often than it failed, so the hold is the usual two bursts.
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int failure = 1; failure <= 5; failure++)
        {
            for (int i = 0; i < 30; i++)
            {
                station.HeardDataClassified(Sender, 1, fast, true, good, t += 60, LinkAdaptation.Footing(fast), false, null, null, LossClass.Decoded);
            }

            t += 120;
            LossClass row = station.Classify(Sender, fast, false, default, [0.3, 0.3, 0.3, 0.3, 1, 1, 1, 1, 1, 1, 1, 1], 4, false, t);
            row.Should().Be(LossClass.TooAmbitious, "a failure two minutes after the last decode is held against the path");
            station.HeardDataClassified(Sender, 1, fast, false, good, t, LinkAdaptation.Footing(fast, opening: true), false, null, null, LossClass.TooAmbitious);
            nb.FailedRepeats.Should().Be(0, "failure {0}: the rate has decoded at least as often as it failed", failure);
            (int bursts, t) = DecodeUntilBackAt(station, nb, fast, good, t, gap: 60);
            bursts.Should().BeLessThanOrEqualTo(3, "failure {0}", failure);
        }
    }

    [Fact]
    public void The_Bench_9_8_Pattern_Is_Held_Back_64_Bursts()
    {
        // On the bench 9.8 kbit/s decoded 5 times and failed 26: it has decoded, but far less often than it failed.
        int r98 = FailedFormatRetryBenchReplayTests.FormatOf("9.8");
        int r877 = FailedFormatRetryBenchReplayTests.FormatOf("8.77");
        double[] q = Flat(12);
        var station = new LinkAdaptation(1);
        double t = 0;
        for (int i = 0; i < 4; i++)
        {
            station.HeardDataClassified(Sender, 1, r877, true, q, t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        }

        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        for (int i = 0; i < 5; i++)
        {
            station.HeardDataClassified(Sender, 1, r98, true, q, t += 3, LinkAdaptation.Footing(r98), false, null, null, LossClass.Decoded);
        }

        for (int i = 0; i < 26; i++)
        {
            station.HeardDataClassified(Sender, 1, r98, false, default, t += 3, null, false, null, null, LossClass.TooAmbitious);
            station.HeardDataClassified(Sender, 1, r877, true, q, t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
            if (i < 5)
            {
                nb!.FailedRepeats.Should().Be(0, "failure {0}: five decoded, {0} failed, it has worked", i + 1);
            }
            else
            {
                nb!.FailedRepeats.Should().BeGreaterThan(0, "failure {0}: five decoded and more failed, it has not", i + 1);
            }
        }

        nb!.Hold.Should().NotBeNull("held back for the wait");

        // A failure at 8.77, which has worked, waits its two bursts and leaves 9.8 held back.
        station.HeardDataClassified(Sender, 1, r877, false, default, t += 3, null, false, null, null, LossClass.TooAmbitious);
        for (int i = 0; i < 2; i++)
        {
            station.HeardDataClassified(Sender, 1, r877, true, q, t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        }

        nb.Cap.Should().BeNull("8.77 has worked: two bursts");
        nb.Hold.Should().NotBeNull("9.8 is still held back");
        StandardFormats.Rate(nb.Ceiling!.Value).Should().BeLessThan(StandardFormats.Rate(r98));
    }

    [Fact]
    public void A_Rate_That_Stops_Working_Is_Held_Within_A_Bounded_Number_Of_Failures()
    {
        // 500 decoded, then it fails every time: the counts age, halving at a rate once they pass 64, so the old successes cannot outvote the new failures for ever.
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int i = 0; i < 500; i++)
        {
            station.HeardDataClassified(Sender, 1, fast, true, good, t += 1, LinkAdaptation.Footing(fast), false, null, null, LossClass.Decoded);
        }

        int failures = 0;
        while (nb.Hold is null && failures < 1000)
        {
            station.HeardDataClassified(Sender, 1, fast, false, good, t += 1, LinkAdaptation.Footing(fast, opening: true), false, null, null, LossClass.TooAmbitious);
            failures++;
        }

        nb.Hold.Should().NotBeNull();
        failures.Should().BeLessThanOrEqualTo(LinkAdaptation.RepeatWait, "no more failures than the hold is long before the old successes are outvoted");
    }

    [Fact]
    public void Halving_Rounds_The_Failures_Up_So_A_Rate_That_Has_Not_Worked_Stays_So()
    {
        // 32 decoded and 33 failed pass 64 and halve to 16 and 17, not 16 and 16: still not worked.
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int i = 0; i < 32; i++)
        {
            station.HeardDataClassified(Sender, 1, fast, true, good, t += 1, LinkAdaptation.Footing(fast), false, null, null, LossClass.Decoded);
        }

        for (int i = 0; i < 32; i++)
        {
            station.HeardDataClassified(Sender, 1, fast, false, good, t += 1, LinkAdaptation.Footing(fast, opening: true), false, null, null, LossClass.TooAmbitious);
        }

        nb.Hold.Should().BeNull("32 decoded and 32 failed: it has worked");
        station.HeardDataClassified(Sender, 1, fast, false, good, t += 1, LinkAdaptation.Footing(fast, opening: true), false, null, null, LossClass.TooAmbitious);
        nb.DecodedCount[fast].Should().Be(16);
        nb.FailedCount[fast].Should().Be(17);
        nb.Hold.Should().NotBeNull("32 decoded and 33 failed, halved to 16 and 17: it has not");
    }

    [Fact]
    public void One_Lucky_Decode_Just_Under_The_Failure_Does_Not_Set_The_Hold()
    {
        // 8.77 kbit/s has worked; the rate just under 9.8 decoded once and failed twice (weaker-path failures, which hold nothing), the once in the last 30 s. The hold after 9.8 fails is the slower, 8.77, which keeps 9.73 out too.
        int r98 = FailedFormatRetryBenchReplayTests.FormatOf("9.8");
        int r877 = FailedFormatRetryBenchReplayTests.FormatOf("8.77");
        int lucky = Enumerable.Range(0, StandardFormats.Count).Where(n => StandardFormats.Rate(n) < StandardFormats.Rate(r98) && StandardFormats.Rate(n) > StandardFormats.Rate(r877)).OrderByDescending(StandardFormats.Rate).First();
        double[] q = Flat(12);
        var station = new LinkAdaptation(1);
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(Sender, 1, r877, true, q, t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        }

        station.HeardDataClassified(Sender, 1, lucky, false, default, t += 3, null, false, null, null, LossClass.WeakerPath);
        station.HeardDataClassified(Sender, 1, lucky, false, default, t += 3, null, false, null, null, LossClass.WeakerPath);
        station.HeardDataClassified(Sender, 1, lucky, true, q, t += 3, LinkAdaptation.Footing(lucky), false, null, null, LossClass.Decoded);
        station.HeardDataClassified(Sender, 1, r98, false, default, t += 3, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().Be(r877);
    }

    [Fact]
    public void A_Slow_Rate_That_Never_Worked_Does_Not_Hold_Back_A_Faster_One_That_Has()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int slow = 10;
        StandardFormats.Rate(slow).Should().BeLessThan(StandardFormats.Rate(Settled));
        station.HeardDataClassified(Sender, 1, slow, false, good, t += 1, LinkAdaptation.Footing(slow, opening: true), false, null, null, LossClass.TooAmbitious);
        nb!.Hold.Should().BeNull("the rate that failed is slower than one that has worked");
    }

    [Fact]
    public void With_Nothing_Decoded_Lately_The_Hold_Is_At_The_Fastest_Rate_Under_It_That_Has_Worked()
    {
        // Traffic a minute apart: nothing decoded in the last 30 s, but 8.77 kbit/s has worked, so the hold is there and not one rung down in 9.8's band (8.66).
        int r98 = FailedFormatRetryBenchReplayTests.FormatOf("9.8");
        int r877 = FailedFormatRetryBenchReplayTests.FormatOf("8.77");
        int r866 = FailedFormatRetryBenchReplayTests.FormatOf("8.66");
        double[] q = Flat(12);
        var station = new LinkAdaptation(1);
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(Sender, 1, r877, true, q, t += 60, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        }

        station.HeardDataClassified(Sender, 1, r98, false, default, t += 60, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().Be(r877);
        nb.Cap.Should().Be(r866, "the two-burst cap keeps its own rule");
        for (int i = 0; i < 2; i++)
        {
            station.HeardDataClassified(Sender, 1, r866, true, q, t += 60, LinkAdaptation.Footing(r866), false, null, null, LossClass.Decoded);
        }

        nb.Ceiling.Should().Be(r877, "once the cap lifts, the hold keeps 9.8 out and lets 8.77 back");
    }

    [Fact]
    public void After_9_8_Fails_The_Cap_Is_8_77_In_The_Next_Band_Down_Not_8_66_In_Its_Own()
    {
        // The bench's rungs: 9.8 and 8.66 kbit/s in the 5 kHz band, 8.77 and 7.75 kbit/s in the 4 kHz band.
        int r98 = FailedFormatRetryBenchReplayTests.FormatOf("9.8");
        int r877 = FailedFormatRetryBenchReplayTests.FormatOf("8.77");
        int r866 = FailedFormatRetryBenchReplayTests.FormatOf("8.66");
        int r775 = FailedFormatRetryBenchReplayTests.FormatOf("7.75");
        StandardFormats.Slower(r98, 1).Should().Be(r866);
        double[] q = Flat(12);

        var station = new LinkAdaptation(1);
        double t = 0;
        foreach (int f in new[] { r775, r866, r877, r877 })
        {
            station.HeardDataClassified(Sender, 1, f, true, q, t += 3, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
        }

        station.HeardDataClassified(Sender, 1, r98, false, default, t += 3, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Cap.Should().Be(r877, "8.77 decoded in the last 30 s and is the fastest rate under 9.8 that did");

        // With 8.77 last heard more than 30 s before, the cap is the fastest that decoded since: 8.66 here.
        var later = new LinkAdaptation(1);
        t = 0;
        later.HeardDataClassified(Sender, 1, r877, true, q, t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        t += 40;
        later.HeardDataClassified(Sender, 1, r866, true, q, t += 3, LinkAdaptation.Footing(r866), false, null, null, LossClass.Decoded);
        later.HeardDataClassified(Sender, 1, r98, false, default, t += 3, null, false, null, null, LossClass.TooAmbitious);
        later.TryGetNeighbour(Sender, out LinkNeighbour? nb2).Should().BeTrue();
        nb2!.Cap.Should().Be(r866);

        // Nothing under it decoded lately: one rung slower in its band, as before.
        var cold = new LinkAdaptation(1);
        cold.HeardDataClassified(Sender, 1, r98, false, default, 1, null, false, null, null, LossClass.TooAmbitious);
        cold.TryGetNeighbour(Sender, out LinkNeighbour? nb3).Should().BeTrue();
        nb3!.Cap.Should().Be(r866);
    }

    [Fact]
    public void A_Path_That_Measures_Clearly_Better_Lifts_The_Cap_After_The_Usual_Two_Bursts()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        t = Fail(station, fast, good, t);
        nb.FailedRepeats.Should().Be(1);

        // The path comes up 4 dB: halfway there on the first burst, past the 2 dB on the second.
        double[] better = Flat(54);
        int fmt = nb.Recommended!.Value;
        station.HeardDataClassified(Sender, 1, fmt, true, better, t += 1, LinkAdaptation.Footing(fmt), false, null, null, LossClass.Decoded);
        nb.Ceiling.Should().NotBeNull("one burst is not two");
        station.HeardDataClassified(Sender, 1, fmt, true, better, t += 1, LinkAdaptation.Footing(fmt), false, null, null, LossClass.Decoded);
        nb.Ceiling.Should().BeNull("two decoded bursts on a path measuring clearly better than at the failure lift the hold");
    }

    [Fact]
    public void A_Path_Only_1_5_dB_Better_Does_Not_Lift_The_Cap_Before_Its_Wait()
    {
        var station = new LinkAdaptation(1);
        double t = Settle(station, Flat(50));
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        t = Fail(station, fast, Flat(50), t);
        double[] slightly = Flat(51.5);
        for (int n = 1; n < LinkAdaptation.RepeatWait; n++)
        {
            int f = nb.Recommended!.Value;
            station.HeardDataClassified(Sender, 1, f, true, slightly, t += 1, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
            nb.Ceiling.Should().NotBeNull("decoded burst {0} of {1}, 1.5 dB better, does not lift the hold", n, LinkAdaptation.RepeatWait);
        }

        int g = nb.Recommended!.Value;
        station.HeardDataClassified(Sender, 1, g, true, slightly, t += 1, LinkAdaptation.Footing(g), false, null, null, LossClass.Decoded);
        nb.Ceiling.Should().BeNull("the 64th decoded burst ends the wait");
    }

    [Fact]
    public void A_Path_That_Weakens_Steps_Down_At_Once_While_A_Rate_Is_Held_Back()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        t = Fail(station, fast, good, t);
        int capped = nb.Recommended!.Value;

        // 45 dB down, decoded: the recommendation falls on that burst.
        station.HeardDataClassified(Sender, 1, capped, true, Flat(5), t + 1, LinkAdaptation.Footing(capped), false, null, null, LossClass.Decoded);
        StandardFormats.Rate(nb.Recommended!.Value).Should().BeLessThan(StandardFormats.Rate(capped), "a weaker path is believed at once");
    }

    [Fact]
    public void A_Weaker_Path_Explains_Its_Own_Failures_And_Waits_Only_Two_Bursts()
    {
        var station = new LinkAdaptation(1);
        double t = Settle(station, Flat(50));
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int failure = 1; failure <= 3; failure++)
        {
            t += 1;
            station.HeardDataClassified(Sender, 1, fast, false, Flat(50), t, LinkAdaptation.Footing(fast, opening: true), false, null, null, LossClass.WeakerPath);
            nb.FailedRepeats.Should().Be(0, "a weaker path is a level change, not the format failing");
            (int bursts, t) = DecodeUntilBackAt(station, nb, fast, Flat(50), t);
            bursts.Should().BeLessThanOrEqualTo(3, "failure {0}", failure);
        }
    }

    [Fact]
    public void The_Public_HeardData_Still_Lifts_The_Cap_After_Two_Bursts_However_Often_It_Failed()
    {
        // The prototype's rule, which its recorded vectors pin.
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            station.HeardData(Sender, 1, Settled, true, good, t += 1, LinkAdaptation.Footing(Settled));
        }

        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int failure = 1; failure <= 4; failure++)
        {
            station.HeardData(Sender, 1, fast, false, good, t += 1, LinkAdaptation.Footing(fast, opening: true));
            nb.Cap.Should().Be(StandardFormats.Slower(fast, 1), "one rung slower in its band, as the prototype did");
            nb.FailedRepeats.Should().Be(0);
            for (int k = 1; k <= 2; k++)
            {
                int f = nb.Recommended!.Value;
                station.HeardData(Sender, 1, f, true, good, t += 1, LinkAdaptation.Footing(f));
            }

            nb.Cap.Should().BeNull("failure {0}: two decoded bursts lift the cap", failure);
        }
    }

    [Fact]
    public void A_Failure_With_No_Estimate_To_Compare_Waits_The_Usual_Two_Bursts()
    {
        // A new neighbour's first burst fails: nothing is known of the path, so there is no quality to hold the format to.
        var station = new LinkAdaptation(1);
        station.HeardDataClassified(Sender, 1, 20, false, default, 1, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.FailedRepeats.Should().Be(0);
        double.IsNaN(nb.FailedLevelDb).Should().BeTrue();
        nb.Cap.Should().NotBeNull("the usual cap still applies");
    }

    /// <summary>The same quality on every carrier, dB: 50 dB puts the recommendation at the fastest format, so the margin never keeps it out and only the cap does.</summary>
    private static double[] Flat(double db) => Enumerable.Repeat(Math.Pow(10, db / 10), StandardFormats.FullBandCarriers).ToArray();

    /// <summary>Six bursts decoded at <see cref="Settled"/>, a second apart: the path is measured, and the fastest format it supports has never been sent.</summary>
    private static double Settle(LinkAdaptation station, double[] quality)
    {
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(Sender, 1, Settled, true, quality, t += 1, LinkAdaptation.Footing(Settled), false, null, null, LossClass.Decoded);
        }

        return t;
    }

    /// <summary>A failure at <paramref name="format"/> put down to the path being too ambitious, measured no worse than the estimate.</summary>
    private static double Fail(LinkAdaptation station, int format, double[] quality, double t)
    {
        t += 1;
        station.HeardDataClassified(Sender, 1, format, false, quality, t, LinkAdaptation.Footing(format, opening: true), false, null, null, LossClass.TooAmbitious);
        return t;
    }

    /// <summary>Decoded bursts at the recommendation, at the same quality, <paramref name="gap"/> seconds apart, until it is back at <paramref name="format"/>'s rate: how many it took.</summary>
    private static (int Bursts, double T) DecodeUntilBackAt(LinkAdaptation station, LinkNeighbour nb, int format, double[] quality, double t, double gap = 1)
    {
        for (int n = 1; n <= 2000; n++)
        {
            int f = nb.Recommended!.Value;
            station.HeardDataClassified(Sender, 1, f, true, quality, t += gap, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
            if (StandardFormats.Rate(nb.Recommended!.Value) >= StandardFormats.Rate(format))
            {
                return (n, t);
            }
        }

        throw new InvalidOperationException("the recommendation never came back");
    }
}

/// <summary>What one direction of a <see cref="RetryScenarios"/> run did.</summary>
/// <param name="Bursts">Data bursts sent.</param>
/// <param name="Failed">Of them, those whose datagrams did not arrive.</param>
/// <param name="FailedFaster">Of those, the ones sent at a rate faster than the last burst in that direction that arrived: a faster format tried and failed.</param>
/// <param name="DeliveredBytes">Bytes the far host received, each datagram once.</param>
/// <param name="WindowBytes">The same, of datagrams first sent inside the scenario's window.</param>
/// <param name="MeanRate">The mean rate of the bursts that arrived, kbit/s.</param>
internal sealed record RetryDirection(int Bursts, int Failed, int FailedFaster, long DeliveredBytes, long WindowBytes, double MeanRate);

/// <summary>One scenario of <see cref="RetryScenarios"/>.</summary>
internal sealed record RetrySpec(string Id, string Title, Action<SimRig> Paths, (double From, double Until)? Window = null, double TrafficSeconds = RetryScenarios.TrafficSeconds);

/// <summary>
/// Two stations with steady traffic both ways (100 byte datagrams, exponential gaps of 4 s mean each way, for five minutes, fifteen on the uneven path, and a minute to drain) and a host that resends what the far station
/// reports it could not decode, as a link layer would. Each burst is one try at a format, so a failed try costs the burst and the resend. Run over the eight seeds the other comparisons use.
/// </summary>
internal static class RetryScenarios
{
    public const double TrafficSeconds = 300;
    public const double DrainSeconds = 60;
    public const double GapSeconds = 4;
    public const int DatagramBytes = 100;

    /// <summary>
    /// The stronger direction of the uneven path: -50 dB. Probed on the rules before #135 at seeds 1 and 2: at -48 dB the format one rung up was seldom tried and failed; at -50 dB it was tried, failed as too
    /// ambitious, and tried again about ten bursts later, again and again, as on the bench; at -52 dB the weaker direction, 10 dB down, has no working path at all.
    /// </summary>
    public const double UnevenStrongDb = -50;

    /// <summary>The uneven path runs for fifteen minutes of traffic: a failed try comes back every ten bursts or so, so a five-minute run holds too few of them to show a wait that doubles.</summary>
    public const double UnevenTrafficSeconds = 900;

    /// <summary>How much weaker the other direction is, dB: as on the bench, where one direction was about 10 dB worse.</summary>
    public const double UnevenDb = 10;

    public static IReadOnlyList<RetrySpec> All() =>
    [
        new RetrySpec("uneven", "Uneven: 1 to 2 at -50 dB, 2 to 1 10 dB weaker, for 15 minutes", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(UnevenStrongDb));
            rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).Gain = SimChannel.Db(UnevenStrongDb - UnevenDb);
        }, TrafficSeconds: UnevenTrafficSeconds),
        new RetrySpec("rising", "Rising: both ways from -66 dB, up 1 dB every 10 s from 60 s to 180 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-66));
            Ramp(rig, +1);
        }, (60, 240)),
        new RetrySpec("falling", "Falling: both ways from -48 dB, down 1 dB every 10 s from 60 s to 180 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-48));
            Ramp(rig, -1);
        }, (60, 240)),
        new RetrySpec("step", "Step: both ways at -48 dB, 12 dB lost at 90 s and back at 150 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-48));
            foreach ((SimNode a, SimNode b) in new[] { (rig.Nodes[0], rig.Nodes[1]), (rig.Nodes[1], rig.Nodes[0]) })
            {
                rig.Channel.StepPath(a, b, 90 * 48000L, -12);
                rig.Channel.StepPath(a, b, 150 * 48000L, +12);
            }
        }, (150, 240)),
    ];

    private static void Ramp(SimRig rig, double db)
    {
        for (int k = 0; k < 12; k++)
        {
            long at = (60 + (10 * k)) * 48000L;
            rig.Channel.StepPath(rig.Nodes[0], rig.Nodes[1], at, db);
            rig.Channel.StepPath(rig.Nodes[1], rig.Nodes[0], at, db);
        }
    }

    public static (RetryDirection OneToTwo, RetryDirection TwoToOne) Run(RetrySpec spec, int seed)
    {
        using SimRig rig = HostileScenarios.Make(2, seed, HostileScenarios.Default, false);
        spec.Paths(rig);
        var ledger = new Ledger(rig, seed);
        var rng = new Random(unchecked((seed * 4001) + 13));
        var plan = new List<Ledger.Plan>();
        foreach ((int from, int to) in new[] { (1, 2), (2, 1) })
        {
            double t = 6 + (-Math.Log(1 - rng.NextDouble()) * GapSeconds);
            while (t < spec.TrafficSeconds)
            {
                plan.Add(new Ledger.Plan((long)(t * 48000), from, to, DatagramBytes));
                t += -Math.Log(1 - rng.NextDouble()) * GapSeconds;
            }
        }

        plan.Sort((a, b) => a.Clock.CompareTo(b.Clock));
        // SM_RETRY_DETAIL=1 prints each receiver's verdicts in order: the rate heard, then + decoded or the failure's row.
        bool detail = Environment.GetEnvironmentVariable("SM_RETRY_DETAIL") == "1";
        var calls = new List<string>[2] { [], [] };
        for (int i = 0; i < 2 && detail; i++)
        {
            List<string> mine = calls[i];
            rig.Stations[i].AdaptationCalled = c =>
            {
                if (!c.IsReport)
                {
                    mine.Add(string.Create(CultureInfo.InvariantCulture, $"{StandardFormats.Rate(c.Format):F1}{(c.Decoded ? "+" : "x" + (int)c.Loss)}"));
                }
            };
        }

        ledger.RunWithHost(spec.TrafficSeconds + DrainSeconds, 0.5, plan);
        for (int i = 0; i < 2 && detail; i++)
        {
            Hostile.Say($"RETRYDETAIL id={spec.Id} seed={seed} at=S{i + 1} {string.Join(" ", calls[i])}");
        }
        return (Direction(rig, ledger, spec, 0, 1), Direction(rig, ledger, spec, 1, 0));
    }

    private static RetryDirection Direction(SimRig rig, Ledger ledger, RetrySpec spec, int fromIndex, int toIndex)
    {
        SimNode x = rig.Nodes[fromIndex];
        var received = rig.Nodes[toIndex].Received.Where(r => r.Data.Length >= 4).Select(r => Ledger.Identify(r.Data)).ToHashSet();
        int bursts = 0;
        int failed = 0;
        int failedFaster = 0;
        double rateSum = 0;
        int decodedBursts = 0;
        double? lastDecodedRate = null;
        foreach (IGrouping<long, (long Clock, TransmittedEvent Event)> burst in x.Transmitted.Where(t => t.Event.Address == SimRig.Address(toIndex + 1)).GroupBy(t => t.Clock).OrderBy(g => g.Key))
        {
            double rate = StandardFormats.Rate(burst.First().Event.Format!.Value);
            bool decoded = false;
            foreach ((long _, TransmittedEvent e) in burst)
            {
                SentItem? item = ledger.ItemOf(e.Tag.Value);
                if (item is not null && received.Contains((item.From, item.Seq, (int)(e.Tag.Value % 100))))
                {
                    decoded = true;
                }
            }

            bursts++;
            if (decoded)
            {
                decodedBursts++;
                rateSum += rate;
                lastDecodedRate = rate;
            }
            else
            {
                failed++;
                if (lastDecodedRate is double last && rate > last)
                {
                    failedFaster++;
                }
            }
        }

        IEnumerable<SentItem> mine = ledger.Items.Where(i => i.From == fromIndex + 1 && ledger.Delivered(i));
        long bytes = mine.Sum(i => (long)i.Length);
        long window = spec.Window is { } w ? mine.Where(i => i.FirstSentClock >= w.From * 48000 && i.FirstSentClock < w.Until * 48000).Sum(i => (long)i.Length) : 0;
        return new RetryDirection(bursts, failed, failedFaster, bytes, window, decodedBursts == 0 ? 0 : rateSum / decodedBursts);
    }

    public static string Line(string id, int seed, string direction, RetryDirection d) =>
        string.Create(CultureInfo.InvariantCulture,
            $"RETRY id={id} seed={seed} dir={direction} bursts={d.Bursts} failed={d.Failed} failedfaster={d.FailedFaster} bytes={d.DeliveredBytes} winbytes={d.WindowBytes} meanrate={d.MeanRate:F2}");
}

/// <summary>The scenarios of M0LTE.OfdmFm#135 behind <c>SM_MASK_GATE=1</c>, every run printed as one line (SM_HOSTILE_OUT names a file to collect them).</summary>
public class FailedFormatRetryScenarioTests
{
    [Theory]
    [InlineData("uneven")]
    [InlineData("rising")]
    [InlineData("falling")]
    [InlineData("step")]
    public void Scenario(string id)
    {
        Hostile.Gate();
        if (Environment.GetEnvironmentVariable("SM_RETRY_ID") is { Length: > 0 } only && only != id)
        {
            return;
        }

        RetrySpec spec = RetryScenarios.All().Single(s => s.Id == id);
        Hostile.Say($"RETRYHEAD id={spec.Id} title={spec.Title}");
        foreach (int seed in LossScenarios.Seeds)
        {
            (RetryDirection one, RetryDirection two) = RetryScenarios.Run(spec, seed);
            Hostile.Say(RetryScenarios.Line(id, seed, "1to2", one));
            Hostile.Say(RetryScenarios.Line(id, seed, "2to1", two));
            foreach (RetryDirection d in new[] { one, two })
            {
                d.Bursts.Should().BeGreaterThan(0, $"seed {seed}");
                d.FailedFaster.Should().BeLessThanOrEqualTo(d.Failed, $"seed {seed}");
                d.DeliveredBytes.Should().BeGreaterThan(0, $"seed {seed}");
            }
        }
    }
}

/// <summary>
/// The bench run of 19 December 2026 behind M0LTE.OfdmFm#135, replayed through the receiver's rules: the weaker direction's bursts, as the sender sent them and the receiver heard them
/// (Vectors/bench-2026-12-19-weak-direction.txt, the trace lines verbatim). The trace gives each burst's rate, whether it decoded and, when it did, the signal measured on the format's carriers;
/// the replay gives the rules that as a flat quality on those carriers. The trace does not say how the receiver classified a failure, so the rows are inferred: a hit at the start where the station's
/// rule would allow it (five decoded running, at no faster than a rate decoded in the last 30 s), otherwise a format too ambitious, since the bench's signal was steady. No failure is put down to a
/// weaker path, so the replay does not exercise that row. Where the rules' ceiling would not have let the sender go as fast as it did, the sender is taken to have sent at the ceiling instead,
/// decoding there at the last level measured or failing, by the bench's decode model (<see cref="BenchDecodes"/>: at or under 8.77 kbit/s it decodes, above it it fails).
/// </summary>
public class FailedFormatRetryBenchReplayTests
{
    private const int Sender = 2;

    /// <summary>One burst of the weaker direction: when it was sent, seconds into the leg, its rate as the trace prints it, whether it decoded, and the signal it measured (NaN when it failed or the line gave none).</summary>
    internal readonly record struct BenchBurst(double T, string Rate, bool Decoded, double SignalDb);

    [Fact]
    public void The_Fixture_Holds_What_The_Bench_Saw()
    {
        IReadOnlyList<(string Leg, List<BenchBurst> Bursts)> legs = Load();
        legs.Should().HaveCount(12);
        List<BenchBurst> all = [.. legs.SelectMany(l => l.Bursts)];
        all.Count(b => b.Rate == "9.8").Should().Be(31);
        all.Count(b => b.Rate == "9.8" && !b.Decoded).Should().Be(26, "9.8 kbit/s lost 26 of 31");
        all.Count(b => b.Rate is "16.5" or "18.7").Should().Be(9);
        all.Count(b => b.Rate is "16.5" or "18.7" && !b.Decoded).Should().Be(9, "16.5 and 18.7 lost 9 of 9");
    }

    [Fact]
    public void A_Failed_Rate_Is_Tried_Again_Far_Less_Often_Than_On_The_Bench()
    {
        int benchRetries = 0;
        int benchFailures = 0;
        int replayRetries = 0;
        int replayFailures = 0;
        int keptBack = 0;
        int benchAmbitious = 0;
        int benchAmbitiousFailed = 0;
        int replayAmbitious = 0;
        int replayAmbitiousFailed = 0;
        double benchKbit = 0;
        double replayKbit = 0;
        int benchCount = 0;
        int replayCount = 0;
        IReadOnlyList<(string Leg, List<BenchBurst> Bursts)> legs = Load();

        // The rates that held on the bench, nine tries in ten or better; a try faster than the fastest of them is an ambitious one. Each leg's first burst, sent before anything was measured, is not counted.
        double held = legs.SelectMany(l => l.Bursts).GroupBy(b => b.Rate).Where(g => g.Count(b => b.Decoded) >= 0.9 * g.Count()).Max(g => StandardFormats.Rate(FormatOf(g.Key)));
        foreach ((string leg, List<BenchBurst> bursts) in legs)
        {
            benchKbit += bursts.Where(b => b.Decoded).Sum(b => StandardFormats.Rate(FormatOf(b.Rate)));
            benchCount += bursts.Count;
            foreach (BenchBurst b in bursts.Skip(1).Where(b => StandardFormats.Rate(FormatOf(b.Rate)) > held))
            {
                benchAmbitious++;
                benchAmbitiousFailed += b.Decoded ? 0 : 1;
            }

            (int r, int f) = Retries(bursts.Select(b => (StandardFormats.Rate(FormatOf(b.Rate)), b.Decoded)).ToList());
            benchRetries += r;
            benchFailures += f;
            (List<(double Rate, bool Decoded)> replayed, int kept) = Replay(bursts);
            (r, f) = Retries(replayed);
            replayRetries += r;
            replayFailures += f;
            keptBack += kept;
            replayKbit += replayed.Where(x => x.Decoded).Sum(x => x.Rate);
            replayCount += replayed.Count;
            foreach ((double rate, bool decoded) in replayed.Skip(1).Where(x => x.Rate > held))
            {
                replayAmbitious++;
                replayAmbitiousFailed += decoded ? 0 : 1;
            }

            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"BENCHREPLAY leg={leg} bursts={bursts.Count} bench_failed={Retries(bursts.Select(b => (StandardFormats.Rate(FormatOf(b.Rate)), b.Decoded)).ToList()).Failures} replay_failed={f} replay_retries={r} kept_back={kept} replay={string.Join(" ", replayed.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Rate:0.##}{(x.Decoded ? "+" : "x")}")))}"));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"BENCHREPLAY total bench failed {benchFailures}, retried within 5 bursts {benchRetries}, tries above {held:0.##} kbit/s {benchAmbitious} ({benchAmbitiousFailed} failed); replayed failed {replayFailures}, retried {replayRetries}, tries above {replayAmbitious} ({replayAmbitiousFailed} failed); kept back {keptBack}; decoded kbit/s per burst sent: bench {benchKbit / benchCount:F2}, replay {replayKbit / replayCount:F2}"));
        benchRetries.Should().Be(12, "the bench retried a failed rate within five bursts 12 times");
        benchAmbitious.Should().Be(32, "the bench tried a rate above the fastest that held 32 times after the legs' first bursts");

        // The replay is deterministic; these are its figures (49 failed, 12 retried, 32 ambitious tries on the bench; 41, 9 and 21 replayed), held with a little room. In four legs the first
        // 9.8 kbit/s failure comes straight after a failed first burst, which the replay has no measurement of, so nothing is held then; the station would have measured that burst's opening.
        replayFailures.Should().BeLessThanOrEqualTo(benchFailures * 17 / 20, $"bench {benchFailures}, replay {replayFailures}");
        replayRetries.Should().BeLessThanOrEqualTo(benchRetries * 3 / 4, $"bench {benchRetries}, replay {replayRetries}");
        replayAmbitious.Should().BeLessThanOrEqualTo(benchAmbitious * 7 / 10, $"bench {benchAmbitious}, replay {replayAmbitious}");

        // No loss in what is delivered per burst sent; the small gain the replay shows rests on its assumption that a burst kept back at the cap decodes, and is not claimed.
        (replayKbit / replayCount).Should().BeGreaterThanOrEqualTo(benchKbit / benchCount, "keeping a failed rate back costs nothing in what is delivered per burst");
    }

    [Fact]
    public void The_Weaker_Direction_Rarely_Moves_2_dB_Between_Decoded_Bursts()
    {
        // The exemption for a path that measures 2 dB better would undo the longer wait if the bench's measurements swung that much from one burst to the next. They seldom did.
        var swings = new List<double>();
        foreach ((string _, List<BenchBurst> bursts) in Load())
        {
            double? last = null;
            foreach (BenchBurst b in bursts.Where(b => b.Decoded && !double.IsNaN(b.SignalDb)))
            {
                double level = b.SignalDb - LinkAdaptation.Footing(FormatOf(b.Rate));
                if (last is double l)
                {
                    swings.Add(level - l);
                }

                last = level;
            }
        }

        int up = swings.Count(s => s >= LinkAdaptation.DropDb);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"BENCHSWING decoded pairs {swings.Count}, up 2 dB or more {up}, either way {swings.Count(s => Math.Abs(s) >= LinkAdaptation.DropDb)}, median {swings.Select(Math.Abs).Order().ElementAt(swings.Count / 2):F1} dB"));
        up.Should().BeLessThan(swings.Count / 20, "fewer than one decoded burst in twenty measures 2 dB or more over the one before");
    }

    /// <summary>Failed bursts, and of them those followed within five bursts by one at the same rate or faster.</summary>
    private static (int Retries, int Failures) Retries(List<(double Rate, bool Decoded)> bursts)
    {
        int retries = 0;
        int failures = 0;
        for (int i = 0; i < bursts.Count; i++)
        {
            if (bursts[i].Decoded)
            {
                continue;
            }

            failures++;
            for (int j = i + 1; j < Math.Min(bursts.Count, i + 6); j++)
            {
                if (bursts[j].Rate >= bursts[i].Rate)
                {
                    retries++;
                    break;
                }
            }
        }

        return (retries, failures);
    }

    private static (List<(double Rate, bool Decoded)> Bursts, int KeptBack) Replay(List<BenchBurst> bursts)
    {
        var station = new LinkAdaptation(1);
        var replayed = new List<(double, bool)>();
        int kept = 0;
        int run = 0;
        var decodedAt = new List<(double T, double Rate)>();
        double? level = null;
        foreach (BenchBurst b in bursts)
        {
            double t = b.T;
            int format = FormatOf(b.Rate);
            station.TryGetNeighbour(Sender, out LinkNeighbour? nb);
            if (nb?.Ceiling is int cap && StandardFormats.Rate(format) > StandardFormats.Rate(cap) && level is double at)
            {
                // the rules would not have let it go this fast: it goes at the ceiling, and decodes there at the last level measured if the bench's decode model says it would
                kept++;
                if (BenchDecodes(cap))
                {
                    Heard(station, cap, at + LinkAdaptation.Footing(cap), t);
                    run++;
                    decodedAt.Add((t, StandardFormats.Rate(cap)));
                }
                else
                {
                    station.HeardDataClassified(Sender, 1, cap, false, default, t, null, false, null, null, RowFor(nb!, cap, t));
                    run = 0;
                }

                replayed.Add((StandardFormats.Rate(cap), BenchDecodes(cap)));
                continue;
            }

            if (b.Decoded && !double.IsNaN(b.SignalDb))
            {
                level = b.SignalDb - LinkAdaptation.Footing(format);
                Heard(station, format, b.SignalDb, t);
            }
            else if (b.Decoded)
            {
                station.HeardDataClassified(Sender, 1, format, true, default, t, null, false, null, null, LossClass.Decoded);
            }
            else
            {
                // the station's own rows, as far as the trace can say: behind five decoded running, at no faster than a rate decoded in the last 30 s, a hit at the start; otherwise too ambitious
                // (the bench's signal was steady, so the opening is taken as not weak)
                bool hit = run >= LinkAdaptation.StartHitAfter && decodedAt.Any(d => t - d.T <= 30 && d.Rate >= StandardFormats.Rate(format));
                station.HeardDataClassified(Sender, 1, format, false, default, t, null, false, null, null, hit ? LossClass.HitAtStart : LossClass.TooAmbitious);
            }

            if (b.Decoded)
            {
                run++;
                decodedAt.Add((t, StandardFormats.Rate(format)));
            }
            else
            {
                run = 0;
            }

            replayed.Add((StandardFormats.Rate(format), b.Decoded));
        }

        return (replayed, kept);
    }

    /// <summary>A decoded burst measuring <paramref name="signalDb"/> on each of its format's carriers, as the trace's signal figure is the mean over them.</summary>
    private static void Heard(LinkAdaptation station, int format, double signalDb, double t)
    {
        var quality = new double[StandardFormats.FullBandCarriers];
        Array.Fill(quality, double.NaN);
        Array.Fill(quality, Math.Pow(10, signalDb / 10), 0, StandardFormats.Describe(format).Carriers);
        station.HeardDataClassified(Sender, 1, format, true, quality, t, LinkAdaptation.Footing(format), false, null, null, LossClass.Decoded);
    }

    /// <summary>The bench's decode model for its weaker direction: a burst at or under 8.77 kbit/s decodes, one above it fails (8.77 kbit/s held 312 of 322 and 8.66 held 83 of 84; 9.8 lost 26 of 31).</summary>
    internal static bool BenchDecodes(int format) => StandardFormats.Rate(format) <= StandardFormats.Rate(FormatOf("8.77")) + 1e-9;

    /// <summary>The station's row for a failure the trace does not classify: a hit at the start behind five decoded running at no faster than a rate decoded in the last 30 s, otherwise too ambitious.</summary>
    internal static LossClass RowFor(LinkNeighbour nb, int format, double now) =>
        nb.DecodedRun >= LinkAdaptation.StartHitAfter && nb.LastDecodedFormat is int worked && nb.LastDecodedAt is double at && now - at <= LinkAdaptation.FreshSeconds
        && StandardFormats.Rate(format) <= StandardFormats.Rate(worked) ? LossClass.HitAtStart : LossClass.TooAmbitious;

    /// <summary>The format a trace's rate names: the one format with that rate as the trace prints it, the 4 kHz band's where two share it (6.84 kbit/s).</summary>
    internal static int FormatOf(string rate)
    {
        int[] matches = [.. Enumerable.Range(0, StandardFormats.Count).Where(n => Printed(StandardFormats.Rate(n)) == rate)];
        matches.Should().NotBeEmpty($"a format prints as {rate} kbit/s");
        return matches.OrderBy(n => Math.Abs(StandardFormats.Describe(n).TopHz - 4000)).First();
    }

    private static string Printed(double kbit) => kbit < 10 ? kbit.ToString("0.##", CultureInfo.InvariantCulture) : kbit.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The legs of the fixture, each a list of the weaker direction's bursts, the sender's lines paired with the receiver's as the bench's analysis did: the first "Heard" from 0.3 s before the burst to 1.5 s after it ended.</summary>
    internal static IReadOnlyList<(string Leg, List<BenchBurst> Bursts)> Load()
    {
        var byLeg = new SortedDictionary<string, (List<(double T, string Text)> Sent, List<(double T, string Text)> Heard)>(StringComparer.Ordinal);
        var line = new Regex(@"^(\S+) r([12]) (\d\d):(\d\d):(\d\d\.\d+) ofdmtrace +[\d.]+ +(.*)$");
        foreach (string raw in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Vectors", "bench-2026-12-19-weak-direction.txt")))
        {
            if (raw.StartsWith('#') || raw.Length == 0)
            {
                continue;
            }

            Match m = line.Match(raw);
            m.Success.Should().BeTrue(raw);
            double t = (int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) * 3600) + (int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) * 60) + double.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
            string leg = m.Groups[1].Value;
            if (!byLeg.TryGetValue(leg, out var lists))
            {
                lists = ([], []);
                byLeg[leg] = lists;
            }

            string text = m.Groups[6].Value;
            if (m.Groups[2].Value == "2")
            {
                lists.Sent.Add((t, text));
            }
            else if (text.StartsWith("Heard ", StringComparison.Ordinal))
            {
                lists.Heard.Add((t, text));
            }
        }

        var sent = new Regex(@"^Sent \d+ datagrams? to M0LTE-1 at ([\d.]+) kbit/s, ([\d.]+) s on air");
        var signal = new Regex(@"signal (-?\d+) dB");
        var legs = new List<(string, List<BenchBurst>)>();
        foreach ((string leg, (List<(double T, string Text)> tx, List<(double T, string Text)> rx)) in byLeg)
        {
            var used = new HashSet<int>();
            var bursts = new List<BenchBurst>();
            foreach ((double t, string text) in tx)
            {
                Match m = sent.Match(text);
                string rate = m.Groups[1].Value;
                double air = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int hit = -1;
                for (int i = 0; i < rx.Count; i++)
                {
                    if (used.Contains(i))
                    {
                        continue;
                    }

                    if (rx[i].T >= t - 0.3 && rx[i].T <= t + air + 1.5)
                    {
                        hit = i;
                        break;
                    }

                    if (rx[i].T > t + air + 1.5)
                    {
                        break;
                    }
                }

                if (hit < 0)
                {
                    continue; // not heard at all: says nothing to the receiver's rules
                }

                used.Add(hit);
                string heard = rx[hit].Text;
                bool decoded = !heard.Contains("could not decode", StringComparison.Ordinal);
                Match level = signal.Match(heard);
                bursts.Add(new BenchBurst(t - tx[0].T, rate, decoded, decoded && level.Success ? double.Parse(level.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN));
            }

            legs.Add((leg, bursts));
        }

        return legs;
    }
}
