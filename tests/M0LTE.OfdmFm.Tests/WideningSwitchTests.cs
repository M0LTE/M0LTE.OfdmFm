using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The widening rule of design section 4 in the simulator, over seeds 1 to 8: a receiver whose path is cut and is then made flat widens the learned band by one and
/// does not flap; a receiver whose passband ends in a brick wall stays where it is; and a wide path is untouched. Gated: minutes of simulated traffic per seed.
/// </summary>
public class WideningSwitchTests
{
    private const double SwitchAt = 90.0;
    private const double Until = 240.0;

    /// <summary>The capable pair needs three probes after the switch, one a minute, before the band can widen.</summary>
    private const double CapableUntil = 360.0;
    private const double SendFrom = 6.0;

    /// <summary>A receiver's passband that learns 2 kHz: a fourth-order low-pass at 1.5 kHz.</summary>
    private const double FilteredLowPassHz = 1500.0;

    /// <summary>A receiver that is level to 2 kHz and 10 dB down at 8 kHz: the flat path the switched receiver becomes.</summary>
    private static readonly AudioCurve Flat = new((200, 0), (2000, 0), (4000, -3), (8000, -10), (10000, -14));

    /// <summary>A receiver that stops dead just above 2.5 kHz: the cliff the band rule must not cross.</summary>
    private static readonly AudioCurve Cliff = new((200, 0), (2500, 0), (2600, -3), (2800, -40), (8000, -60));

    private enum Case
    {
        /// <summary>A filtered receiver swapped for a flat one at 90 s.</summary>
        Switched,

        /// <summary>One that keeps its cliff all run.</summary>
        Cliff,

        /// <summary>Two wide radios, no curve at all.</summary>
        Wide,

        /// <summary>Two capable radios on the filtered and then flat path, with the payload-band openings in use: the
        /// older, wider opening must still probe the band above so that it can widen.</summary>
        Capable,
    }

    private sealed record Run(Case Case, int Seed, double[] Band, double[] Rate);

    private static Run Play(Case kind, int seed)
    {
        var rig = new SimRig(2, seed: seed);

        // The widening rule reads the carriers above the payload from an opening that reaches there. A payload-band opening
        // does not (it stops at the payload's own top), so a capable pair sends the older, wider opening as a probe now and
        // then (Station.Send's OpeningFor and LinkAdaptation.TakeWidenProbe); the cases below without the capability exercise
        // the rule on every burst, which is what a neighbour without the bit is sent.
        if (kind != Case.Capable)
        {
            rig.Stations[0].PayloadBandOpeningUnadvertised = true;
            rig.Stations[1].PayloadBandOpeningUnadvertised = true;
        }
        else
        {
            // Seed the capability directly, so the pair is capable before the first burst and the traffic pattern stays what the other cases run.
            int word = CapabilityFlags.MeasuresSoundings | CapabilityFlags.PayloadBandOpening;
            rig.Stations[0].Adaptation.NoteCapabilityForTest(2, word, 0.0);
            rig.Stations[1].Adaptation.NoteCapabilityForTest(1, word, 0.0);
        }

        if (kind == Case.Switched)
        {
            rig.Nodes[1].SetReceiveLowPass(FilteredLowPassHz);
        }
        else if (kind == Case.Cliff)
        {
            rig.Nodes[1].SetReceiveCurve(Cliff);
        }

        int until = kind == Case.Capable ? (int)CapableUntil : (int)Until;
        var band = new double[until + 1];
        var rate = new double[until + 1];
        int tag = 0;
        for (int t = 0; t <= until; t++)
        {
            if (t == (int)SwitchAt && kind == Case.Switched)
            {
                rig.Nodes[1].SetReceiveLowPass(null);
                rig.Nodes[1].SetReceiveCurve(Flat);
            }

            if (t >= SendFrom && (t - (int)SendFrom) % 3 == 0)
            {
                int from = (((t - (int)SendFrom) / 3) & 1) == 0 ? 1 : 2;

                // A capable pair can exchange the capability word only in a data burst's prelude, which is sent when a report
                // is wanted; the cases without it do not need the word and keep the traffic as it was.
                rig.Send(from, 3 - from, ++tag);
            }

            rig.RunTo(t);
            band[t] = BandOf(rig, receiver: 1, sender: 1);
            rate[t] = RateOf(rig, receiver: 1, sender: 1);
        }

        return new Run(kind, seed, band, rate);
    }

    private static double BandOf(SimRig rig, int receiver, int sender)
    {
        if (rig.Stations[receiver].Adaptation.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null)
        {
            return LinkAdaptation.BandTops[nb.BandTop];
        }

        return 0;
    }

    private static double RateOf(SimRig rig, int receiver, int sender)
    {
        if (rig.Stations[receiver].Adaptation.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null && nb.Recommended is int format)
        {
            return StandardFormats.Rate(format);
        }

        return 0;
    }

    private static void Say(Run run)
    {
        var changes = new List<string>();
        for (int t = 1; t < run.Band.Length; t++)
        {
            if (run.Band[t] != run.Band[t - 1])
            {
                changes.Add($"{t}s {run.Band[t - 1]:F0}->{run.Band[t]:F0}");
            }
        }

        Hostile.Say($"WIDEN case={run.Case} seed={run.Seed} before={run.Band[(int)SwitchAt - 1]:F0} atSwitch={run.Band[(int)SwitchAt]:F0} end={run.Band[^1]:F0} rateBefore={run.Rate[(int)SwitchAt - 1]:F1} rateEnd={run.Rate[^1]:F1} changes=[{string.Join(", ", changes)}]");
    }

    [Fact]
    public void A_Receiver_Switched_From_A_Filtered_Curve_To_A_Flat_One_Widens_By_One_And_Stays()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Switched, seed);
            Say(run);
            for (int t = 40; t < (int)SwitchAt; t++)
            {
                run.Band[t].Should().Be(2000, $"seed {seed}: the filtered path is learned as 2 kHz by 40 s");
            }

            int widenedAt = Array.FindIndex(run.Band, (int)SwitchAt, b => b == 3000);
            widenedAt.Should().BeGreaterThanOrEqualTo(0, $"seed {seed}: the flat path widens the band to 3 kHz");
            widenedAt.Should().BeLessThan((int)SwitchAt + 60, $"seed {seed}: three decoded bursts after the switch are enough");
            for (int t = widenedAt; t < run.Band.Length; t++)
            {
                run.Band[t].Should().Be(3000, $"seed {seed}: once widened to 3 kHz it does not go back");
            }
        }
    }

    [Fact]
    public void A_Receiver_With_A_Brick_Wall_At_2_6_kHz_Stays_At_2_kHz()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Cliff, seed);
            Say(run);
            for (int t = 40; t < run.Band.Length; t++)
            {
                run.Band[t].Should().Be(2000, $"seed {seed}: the cliff is not within the widening rule's reach");
            }
        }
    }

    [Fact]
    public void A_Capable_Pair_Widens_On_The_Older_Opening_Probe()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Capable, seed);
            Say(run);
            for (int t = 40; t < (int)SwitchAt; t++)
            {
                run.Band[t].Should().Be(2000, $"seed {seed}: the filtered path is learned as 2 kHz by 40 s");
            }

            int widenedAt = Array.FindIndex(run.Band, (int)SwitchAt, b => b == 3000);
            widenedAt.Should().BeGreaterThanOrEqualTo(0, $"seed {seed}: the older opening's probes widen the flat path to 3 kHz");
            widenedAt.Should().BeLessThan((int)CapableUntil - 30, $"seed {seed}: three probes a minute after the switch are enough");
            for (int t = widenedAt; t < run.Band.Length; t++)
            {
                run.Band[t].Should().Be(3000, $"seed {seed}: once widened to 3 kHz it does not go back");
            }
        }
    }

    [Fact]
    public void A_Wide_Control_Is_Not_Widened_Or_Narrowed()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Wide, seed);
            Say(run);
            for (int t = 10; t < run.Band.Length; t++)
            {
                run.Band[t].Should().Be(8000, $"seed {seed}: a wide path stays wide");
            }
        }
    }
}