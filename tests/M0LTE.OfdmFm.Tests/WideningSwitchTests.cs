using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The widening rule of design section 4 in the simulator, over seeds 1 to 8: a receiver whose path ends in a brick wall and is then made flat widens the learned band by one and
/// does not flap; a receiver whose passband ends in a brick wall stays where it is; and a wide path is untouched. Gated: minutes of simulated traffic per seed.
/// </summary>
public class WideningSwitchTests
{
    private const double SwitchAt = 90.0;
    private const double Until = 240.0;
    private const double SendFrom = 6.0;

    /// <summary>A receiver that is level to 2 kHz and 10 dB down at 8 kHz: the flat path the switched receiver becomes.</summary>
    private static readonly AudioCurve Flat = new((200, 0), (2000, 0), (4000, -3), (8000, -10), (10000, -14));

    /// <summary>A receiver that stops dead just above 2.5 kHz: the cliff the band rule must not cross.</summary>
    private static readonly AudioCurve Cliff = new((200, 0), (2500, 0), (2600, -3), (2800, -40), (8000, -60));

    private enum Case
    {
        /// <summary>A receiver with the cliff, swapped for a flat one at 90 s.</summary>
        Switched,

        /// <summary>One that keeps its cliff all run.</summary>
        Cliff,

        /// <summary>Two wide radios, no curve at all.</summary>
        Wide,
    }

    private sealed record Run(Case Case, int Seed, double[] Band, double[] Rate);

    private static Run Play(Case kind, int seed)
    {
        var rig = new SimRig(2, seed: seed);
        if (kind == Case.Switched)
        {
            // 23 December 2026, M0LTE.OfdmFm#152: was a fourth-order low-pass at 1.5 kHz, learned as 2 kHz. Since the receive window fix such a gentle cut really does carry 3 kHz on this path, so there was
            // nothing to widen from. The cliff's ringing still makes a 2 kHz path.
            rig.Nodes[1].SetReceiveCurve(Cliff);
        }
        else if (kind == Case.Cliff)
        {
            rig.Nodes[1].SetReceiveCurve(Cliff);
        }

        var band = new double[(int)Until + 1];
        var rate = new double[(int)Until + 1];
        int tag = 0;
        for (int t = 0; t <= (int)Until; t++)
        {
            if (t == (int)SwitchAt && kind == Case.Switched)
            {
                rig.Nodes[1].SetReceiveCurve(Flat);
            }

            if (t >= SendFrom && (t - (int)SendFrom) % 3 == 0)
            {
                int from = (((t - (int)SendFrom) / 3) & 1) == 0 ? 1 : 2;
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
            return StandardFormats.TopHz(Math.Max(nb.TopEdge, nb.ProbeTop)); // the learned edge, or what the last probe saw: either way the widest top recommended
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
    public void A_Receiver_Switched_From_A_Filtered_Curve_To_A_Flat_One_Widens_To_What_Its_Openings_Reach_And_Stays()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Switched, seed);
            Say(run);
            for (int t = 40; t < (int)SwitchAt; t++)
            {
                run.Band[t].Should().BeInRange(2250, 2750, $"seed {seed}: the filtered path is held to where it ends by 40 s");
            }

            // 24 December 2026, M0LTE.OfdmFm#158: was 2 kHz and then one band up, 3 kHz, and no further. The openings of the formats in use reach 3 kHz, and the better path they lead to brings a probe.
            int widenedAt = Array.FindIndex(run.Band, (int)SwitchAt, b => b >= 3000);
            widenedAt.Should().BeGreaterThanOrEqualTo(0, $"seed {seed}: the flat path widens to 3 kHz at least");
            widenedAt.Should().BeLessThan((int)SwitchAt + 60, $"seed {seed}: three decoded bursts after the switch are enough");
            for (int t = widenedAt + 1; t < run.Band.Length; t++)
            {
                run.Band[t].Should().BeGreaterThanOrEqualTo(run.Band[t - 1], $"seed {seed}: once widened it does not go back");
            }
        }
    }

    [Fact]
    public void A_Receiver_With_A_Brick_Wall_At_2_6_kHz_Stays_Under_It()
    {
        Hostile.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            Run run = Play(Case.Cliff, seed);
            Say(run);
            // 16 December 2026, M0LTE.OfdmFm#106: this used to pin 2000 on every seed, but on main too the first band learned is 3000 on some seeds (22 percent of 240 seeds on main, 20 percent on the branch);
            // neither ever widens from 2000 to 3000. So the pin is that the band is 2000 or 3000 and never rises after it was first learned.
            // 24 December 2026, M0LTE.OfdmFm#158: with a 2.25 kHz top to learn, the pin is anything from there to 3 kHz.
            for (int t = 40; t < run.Band.Length; t++)
            {
                run.Band[t].Should().BeInRange(2250, 3000, $"seed {seed}: the cliff at 2.6 kHz");
                run.Band[t].Should().BeLessThanOrEqualTo(run.Band[40], $"seed {seed}: the band never rises after it was first learned");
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