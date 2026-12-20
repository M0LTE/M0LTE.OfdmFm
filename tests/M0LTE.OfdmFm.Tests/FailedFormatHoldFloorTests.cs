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
        StandardFormats.Rate(nb.Ceiling!.Value).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(StandardFormats.Slower(r187, 1)));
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
        nb.Hold.Should().Be(r54, "5.4 kbit/s has worked and is the fastest data rate under the failure that has");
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
                station.HeardData(Sender, 0, f, true, quality, t, LinkAdaptation.Footing(f));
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

        var rates = new List<double>();
        for (int k = 0; k < 6; k++)
        {
            int f = nb.Recommended!.Value;
            var quality = new double[StandardFormats.FullBandCarriers];
            Array.Fill(quality, double.NaN);
            Array.Fill(quality, Math.Pow(10, (level!.Value + LinkAdaptation.Footing(f)) / 10), 0, StandardFormats.Describe(f).Carriers);
            station.HeardDataClassified(Sender, 1, f, true, quality, t += 3, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
            rates.Add(StandardFormats.Rate(nb.Recommended!.Value));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"B1REPLAY recommended after each burst: {string.Join(" ", rates.Select(r => r.ToString("0.##", CultureInfo.InvariantCulture)))} kbit/s"));
        rates.Max().Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(FailedFormatRetryBenchReplayTests.FormatOf("8.77")), "the link is back at its working rate within six bursts");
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
