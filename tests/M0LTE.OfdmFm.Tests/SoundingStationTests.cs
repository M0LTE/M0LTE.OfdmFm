using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Slice 2 of docs/self-tuning-design.md end to end: a station sounds, its neighbour measures the sounding with a known
/// receiver scale, the figure comes back in a Calibration item, and the station announces its own deviation in the
/// Transmit item so that a third station can anchor to it. The transmitters' peak deviations and limiters are the
/// simulator's, not the station's: it learns them only from what goes over the air.
/// </summary>
public class SoundingStationTests
{
    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 8).Select(seed => new object[] { seed });

    /// <summary>A's transmitter is linear at full scale; B's either linear or hard-limited at 0.35 of full scale.</summary>
    public static IEnumerable<object[]> Transmitters()
    {
        foreach (int seed in Enumerable.Range(1, 8))
        {
            yield return [seed, false];
            yield return [seed, true];
        }
    }

    [Theory]
    [MemberData(nameof(Transmitters))]
    public void A_Neighbour_Measures_A_Sounding_And_The_Figure_Comes_Back(int seed, bool limited)
    {
        var rig = new SimRig(2, seed: seed, noise: 0.004, gain: 1.0);
        rig.Nodes[0].ReceiveUnitsPerKhz = 1000;   // A's receiver: 1000 audio units per kHz, which its host tells it
        rig.Nodes[1].ReceiveUnitsPerKhz = 1000;   // B's receiver does not know its scale
        rig.Nodes[0].TransmitPeakDeviationKhz = 0.86;
        rig.Nodes[1].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[1].TransmitLimiter = limited ? 0.35 : null;
        rig.Stations[0].SetReceiveScale(1000);

        // A short interval for the test: a sounding lost to a collision is tried again within the run, where the design's
        // daily interval would put it out of reach. The station's behaviour is otherwise the design's.
        foreach (Station s in rig.Stations)
        {
            s.SoundingsSuspended = false;
            s.SoundingInterval = 60 * 48000;
        }

        // First contact both ways, asking for a report so that each prelude carries the capability word. Apart, so that
        // the two first bursts do not collide on an idle channel.
        rig.Send(1, 2, 1, reportWanted: true);
        rig.Run(10);
        rig.Send(2, 1, 2);
        RunUntil(rig, () => rig.Stations[1].OwnDeviationKhz is not null, 400);

        double truth = limited ? 5.2 * 0.35 : 5.2;
        Console.WriteLine($"SOUNDSTATION seed={seed} limited={limited} soundings={rig.Stations[1].SoundingsSent} measured={rig.Stations[0].CalibrationsMeasured} received={rig.Stations[1].CalibrationsReceived} own={rig.Stations[1].OwnDeviationKhz:F2} seen={rig.Stations[0].DeviationOf(2):F2} truth={truth:F2}");
        rig.Stations[1].SoundingsSent.Should().BeGreaterThanOrEqualTo(1);
        rig.Stations[0].CalibrationsMeasured.Should().BeGreaterThanOrEqualTo(1);
        rig.Stations[0].DeviationOf(2).Should().NotBeNull();
        rig.Stations[0].DeviationOf(2)!.Value.Should().BeApproximately(truth, 0.5 * truth / 20.0);
        rig.Stations[1].CalibrationsReceived.Should().BeGreaterThanOrEqualTo(1);
        rig.Stations[1].OwnDeviationKhz.Should().NotBeNull();
        rig.Stations[1].OwnDeviationKhz!.Value.Should().BeApproximately(truth, 0.5 * truth / 20.0);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_Third_Station_Anchors_To_One_Whose_Deviation_Was_Measured(int seed)
    {
        var rig = new SimRig(3, seed: seed, noise: 0.004, gain: 1.0);
        foreach (SimNode n in rig.Nodes)
        {
            n.ReceiveUnitsPerKhz = 1000;
        }

        rig.Nodes[0].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[1].TransmitPeakDeviationKhz = 0.86;
        rig.Nodes[2].TransmitPeakDeviationKhz = 5.2;
        rig.Stations[0].SetReceiveScale(1000);
        foreach (Station s in rig.Stations)
        {
            s.SoundingsSuspended = false;
            s.SoundingInterval = 60 * 48000;
        }


        // A first contacts B, then C, far enough apart that the two soundings A's flag makes due do not collide at A.
        rig.Send(1, 2, 1, reportWanted: true);
        rig.Run(15);
        rig.Send(1, 3, 2, reportWanted: true);
        RunUntil(rig, () => rig.Stations[1].OwnDeviationKhz is not null && rig.Stations[2].OwnDeviationKhz is not null, 300);

        // B and C now exchange a first burst each, spaced, so that each hears the other's announced deviation and
        // anchors its own receiver to it, and each owes the other a sounding after the channel falls idle.
        rig.Send(2, 3, 3, reportWanted: true);
        rig.Run(12);
        rig.Send(3, 2, 4, reportWanted: true);
        RunUntil(rig, () => rig.Stations[1].DeviationOf(3) is not null && rig.Stations[2].DeviationOf(2) is not null, 300);

        Console.WriteLine($"SOUNDCHAIN seed={seed} a={rig.Stations[0].ReceiveAnchorClass}/0 b={rig.Stations[1].ReceiveAnchorClass}/{rig.Stations[1].ReceiveAnchorHops} c={rig.Stations[2].ReceiveAnchorClass}/{rig.Stations[2].ReceiveAnchorHops} "
            + $"b_own={rig.Stations[1].OwnDeviationKhz:F2} c_own={rig.Stations[2].OwnDeviationKhz:F2} b_of_c={rig.Stations[1].DeviationOf(3):F2} c_of_b={rig.Stations[2].DeviationOf(2):F2}");
        rig.Stations[1].OwnDeviationKhz.Should().BeApproximately(0.86, 0.2);
        rig.Stations[2].OwnDeviationKhz.Should().BeApproximately(5.2, 0.2);
        rig.Stations[1].DeviationOf(3).Should().NotBeNull();
        rig.Stations[2].DeviationOf(2).Should().NotBeNull();
        rig.Stations[1].DeviationOf(3)!.Value.Should().BeApproximately(5.2, 0.3);
        rig.Stations[2].DeviationOf(2)!.Value.Should().BeApproximately(0.86, 0.3);

        // The anchor spread: at least one of B and C measured the other through the announced figure (class 2).
        (rig.Stations[1].ReceiveAnchorClass == 2 || rig.Stations[2].ReceiveAnchorClass == 2).Should().BeTrue();
    }

    private static void RunUntil(SimRig rig, Func<bool> done, double limitSeconds)
    {
        long end = rig.Channel.Clock + (long)(limitSeconds * 48000);
        while (!done() && rig.Channel.Clock < end)
        {
            rig.Run(1);
        }
    }
}
