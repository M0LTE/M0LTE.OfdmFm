using System.Globalization;
using System.Text.RegularExpressions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The bench of 20 December 2026 behind the fix to M0LTE.OfdmFm#135: on a fresh link the first data burst, at 18.7 kbit/s, failed as too ambitious when the only rate decoded from that station was
/// its identification at the first-contact rate, 0.25 kbit/s. The hold fell to that rate and kept the link there for 64 bursts, about eleven minutes. The hold is no floor: the first-contact format
/// never counts as a rate that has worked, and with no data rate under the failure that has worked there is no hold, only the cap.
/// </summary>
public class FailedFormatHoldFloorTests
{
    private const int Sender = 2;

    private static double[] Flat(double db) => Enumerable.Repeat(Math.Pow(10, db / 10), StandardFormats.FullBandCarriers).ToArray();

    [Fact]
    public void A_Fresh_Link_Whose_First_Data_Burst_Fails_Is_Not_Held_Below_One_Rung_Under_It()
    {
        int r187 = FailedFormatRetryBenchReplayTests.FormatOf("18.7");
        var station = new LinkAdaptation(1);

        // The identification, at the first-contact format, through the public path as the station gives it, then the first data burst failing as too ambitious.
        station.HeardData(Sender, 0, StandardFormats.FirstContact, true, Flat(21), 1.0, LinkAdaptation.Footing(StandardFormats.FirstContact));
        station.HeardDataClassified(Sender, 1, r187, false, default, 2.0, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().BeNull("no data rate under 18.7 kbit/s has worked, so nothing is held back");
        nb.Cap.Should().Be(StandardFormats.Slower(r187, 1), "the cap is one rung slower, as it always was");
        AssertNoLimitUnderOneRung(nb, r187);
    }

    [Fact]
    public void The_Cap_Is_Never_Lower_Than_One_Rung_Slower()
    {
        // A data rate far under the failure decoded lately: the cap stays at one rung slower in the failed format's band.
        int r187 = FailedFormatRetryBenchReplayTests.FormatOf("18.7");
        int r54 = FailedFormatRetryBenchReplayTests.FormatOf("5.4");
        var station = new LinkAdaptation(1);
        station.HeardDataClassified(Sender, 1, r54, true, Flat(12), 1.0, LinkAdaptation.Footing(r54), false, null, null, LossClass.Decoded);
        station.HeardDataClassified(Sender, 1, r187, false, default, 2.0, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Cap.Should().Be(StandardFormats.Slower(r187, 1));
        nb.Hold.Should().Be(StandardFormats.Slower(r187, 1), "the hold only keeps 18.7 out: one rung slower, not down at the 5.4 kbit/s that has worked");
        AssertNoLimitUnderOneRung(nb, r187);
    }

    [Fact]
    public void A_Slow_First_Data_Rate_Does_Not_Pin_The_Link()
    {
        // A cautious cold start: the first data burst goes at about 2 kbit/s and decodes, then 18.7 kbit/s fails as too ambitious. The hold is one rung under 18.7, not at 2 kbit/s.
        int r187 = FailedFormatRetryBenchReplayTests.FormatOf("18.7");
        int slow = FirstList.All.Where(n => n != StandardFormats.FirstContact && StandardFormats.Rate(n) <= 2.0).OrderByDescending(StandardFormats.Rate).First();
        var station = new LinkAdaptation(1);
        station.HeardData(Sender, 0, StandardFormats.FirstContact, true, Flat(21), 1.0, LinkAdaptation.Footing(StandardFormats.FirstContact));
        station.HeardDataClassified(Sender, 1, slow, true, Flat(21), 4.0, LinkAdaptation.Footing(slow), false, null, null, LossClass.Decoded);
        station.HeardDataClassified(Sender, 1, r187, false, default, 7.0, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().Be(StandardFormats.Slower(r187, 1));
        AssertNoLimitUnderOneRung(nb, r187);
    }

    [Fact]
    public void A_Fresh_Record_With_Nothing_Heard_Before_Holds_Nothing()
    {
        int r187 = FailedFormatRetryBenchReplayTests.FormatOf("18.7");
        var station = new LinkAdaptation(1);
        station.HeardDataClassified(Sender, 1, r187, false, default, 1.0, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().BeNull();
        AssertNoLimitUnderOneRung(nb, r187);
    }

    [Fact]
    public void After_The_Ten_Minute_Forget_Nothing_Old_Sets_The_Hold()
    {
        // 8.77 kbit/s worked, then ten minutes unheard: the record goes, and a failure after it is a fresh link's.
        int r187 = FailedFormatRetryBenchReplayTests.FormatOf("18.7");
        int r877 = FailedFormatRetryBenchReplayTests.FormatOf("8.77");
        var station = new LinkAdaptation(1);
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(Sender, 1, r877, true, Flat(12), t += 3, LinkAdaptation.Footing(r877), false, null, null, LossClass.Decoded);
        }

        t += LinkAdaptation.ForgetSeconds + 1;
        station.HeardDataClassified(Sender, 1, r187, false, default, t, null, false, null, null, LossClass.TooAmbitious);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().BeNull("what worked before the forget is gone");
        AssertNoLimitUnderOneRung(nb, r187);
    }

    /// <summary>No limit after a failure at <paramref name="failed"/> sits more than one rung under it unless a rate that has worked is between.</summary>
    private static void AssertNoLimitUnderOneRung(LinkNeighbour nb, int failed)
    {
        double floor = StandardFormats.Rate(StandardFormats.Slower(failed, 1));
        foreach (int? limit in new[] { nb.Cap, nb.Hold, nb.Ceiling })
        {
            if (limit is int l)
            {
                StandardFormats.Rate(l).Should().BeGreaterThanOrEqualTo(floor, "no limit more than one rung under the failure");
            }
        }
    }

    [Fact]
    public void The_Bench_B1_Link_Reaches_Its_Working_Rate_Within_A_Few_Bursts()
    {
        // Replay of leg B1 up to and including the failed first data burst, then bursts at whatever the rules recommend, decoding at the level the bench measured. On the bench, held at
        // 0.25 kbit/s, the next 85 bursts all went at 0.25 kbit/s; the same link in leg A1 worked at 8.77 kbit/s.
        (List<(double T, string Kind, string Rate, double SignalDb)> events, int benchSlowBursts) = Load();
        benchSlowBursts.Should().Be(85, "on the bench every burst after the failure went at the first-contact rate");

        var station = new LinkAdaptation(1);
        double? level = null;
        double t = 0;
        foreach ((double at, string kind, string rate, double signal) in events)
        {
            t = at;
            if (kind == "identified")
            {
                int f = StandardFormats.FirstContact;
                var quality = new double[StandardFormats.FullBandCarriers];
                Array.Fill(quality, double.NaN);
                Array.Fill(quality, Math.Pow(10, signal / 10), 0, StandardFormats.Describe(f).Carriers);
                station.HeardDecodedAs(Sender, 0, f, true, quality, t, LinkAdaptation.Footing(f));
                level = signal - LinkAdaptation.Footing(f);
                continue;
            }

            int format = FailedFormatRetryBenchReplayTests.FormatOf(rate);
            station.HeardDataClassified(Sender, 1, format, false, default, t, null, false, null, null, LossClass.TooAmbitious);
            break;
        }

        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Hold.Should().BeNull("nothing but the first-contact format had decoded");
        level.Should().NotBeNull();

        // Then bursts at whatever the rules recommend, under the bench's decode model for this direction (leg A1): at or under 8.77 kbit/s a burst decodes at the level measured, above it it
        // fails, put down to the format being too ambitious unless the station's hit-at-the-start rule would let it off.
        // The rules now choose among 2048 formats, so what they settle on is not 8.77 itself but a rate near it: within one rate step.
        double working = 0.89 * StandardFormats.Rate(FailedFormatRetryBenchReplayTests.FormatOf("8.77"));
        var sent = new List<(double Rate, bool Decoded)>();
        int reachedAt = -1;
        for (int k = 0; k < 30; k++)
        {
            int f = nb.Recommended!.Value;
            bool decoded = FailedFormatRetryBenchReplayTests.BenchDecodes(f);
            t += 3;
            if (decoded)
            {
                var quality = new double[StandardFormats.FullBandCarriers];
                Array.Fill(quality, double.NaN);
                Array.Fill(quality, Math.Pow(10, (level!.Value + LinkAdaptation.Footing(f)) / 10), 0, StandardFormats.Describe(f).Carriers);
                station.HeardDataClassified(Sender, 1, f, true, quality, t, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
            }
            else
            {
                station.HeardDataClassified(Sender, 1, f, false, default, t, null, false, null, null, FailedFormatRetryBenchReplayTests.RowFor(nb, f, t));
            }

            sent.Add((StandardFormats.Rate(f), decoded));
            if (decoded && StandardFormats.Rate(f) >= working && reachedAt < 0)
            {
                reachedAt = k + 1;
            }
        }

        int failures = sent.Count(b => !b.Decoded);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"B1REPLAY bursts {string.Join(" ", sent.Select(b => b.Rate.ToString("0.##", CultureInfo.InvariantCulture) + (b.Decoded ? "+" : "x")))}; failed {failures}, first decoded at 8.77 kbit/s on burst {reachedAt} of {sent.Count}"));
        // The replay is deterministic: 8.77 decodes first, the estimate then offers 14.6 kbit/s and the rungs under it fail one by one (the estimate from a narrow first-contact burst flatters the
        // upper carriers, and this recording has no probe); 7.84 decodes, 8.87 is tried once more and fails, and the link sits at 7.84. Where the bench sent 85 more bursts at 0.25 kbit/s.
        // 24 December 2026, M0LTE.OfdmFm#158: with the 256 formats of the first list it was 8.77 at once and five failures. With 2048 formats and a margin of 3 dB over what the decoder needs it sat at
        // 8.61 with four; with 2 dB the format next over the one that decodes is 1 percent too fast for this model, its failure caps the rate half a step under it, and that leaves 7.84 with six.
        reachedAt.Should().Be(1);
        failures.Should().Be(6);
        int settledFrom = sent.FindLastIndex(b => !b.Decoded || b.Rate < working) + 2;
        settledFrom.Should().Be(11, "from the eleventh burst on, every burst goes at the working rate and decodes");
    }

    /// <summary>
    /// The receiver's events of the fixture in order, up to the first failed data burst: identifications with their signal, and the failure with the rate the sender's line gives it (paired as the
    /// bench's analysis did: the first receiver line from 0.3 s before the burst to 1.5 s after it ended). Also how many of the sender's bursts after that failure went at 0.25 kbit/s.
    /// </summary>
    private static (List<(double T, string Kind, string Rate, double SignalDb)> Events, int SlowAfter) Load()
    {
        var line = new Regex(@"^(\S+) r([12]) (\d\d):(\d\d):(\d\d\.\d+) ofdmtrace +[\d.]+ +(.*)$");
        var sent = new Regex(@"^Sent \d+ datagrams? to M0LTE-1 at ([\d.]+) kbit/s, ([\d.]+) s on air");
        var signal = new Regex(@"signal (-?\d+) dB");
        var tx = new List<(double T, string Rate, double Air)>();
        var rx = new List<(double T, string Text)>();
        foreach (string raw in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Vectors", "bench-2026-12-20-b1-fresh-link.txt")))
        {
            if (raw.StartsWith('#') || raw.Length == 0)
            {
                continue;
            }

            Match m = line.Match(raw);
            m.Success.Should().BeTrue(raw);
            double t = (int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) * 3600) + (int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) * 60) + double.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
            string text = m.Groups[6].Value;
            if (m.Groups[2].Value == "2")
            {
                Match s = sent.Match(text);
                tx.Add((t, s.Groups[1].Value, double.Parse(s.Groups[2].Value, CultureInfo.InvariantCulture)));
            }
            else if (text.StartsWith("Heard ", StringComparison.Ordinal))
            {
                rx.Add((t, text));
            }
        }

        double t0 = rx[0].T;
        var events = new List<(double, string, string, double)>();
        int failedTx = -1;
        foreach ((double t, string text) in rx)
        {
            if (text.Contains("identified as", StringComparison.Ordinal))
            {
                events.Add((t - t0, "identified", "", double.Parse(signal.Match(text).Groups[1].Value, CultureInfo.InvariantCulture)));
            }
            else if (text.Contains("could not decode", StringComparison.Ordinal))
            {
                failedTx = tx.FindIndex(b => t >= b.T - 0.3 && t <= b.T + b.Air + 1.5);
                failedTx.Should().BeGreaterThanOrEqualTo(0, "the failure pairs with a burst the sender sent");
                events.Add((t - t0, "failed", tx[failedTx].Rate, double.NaN));
                break;
            }
        }

        return (events, tx.Skip(failedTx + 1).Count(b => b.Rate == "0.25"));
    }
}
