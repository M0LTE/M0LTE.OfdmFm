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

        // Both stations sound the other once the channel has been clear for 30 s, with a draw between two slots, so a quarter of the tries collide, and they try again together 5 and then 20 minutes on. The hosts
        // say something now and then, or the stations would forget each other in between. (24 December 2026: was 400 s and no traffic, which was two tries; with first contacts longer by a probe one of
        // the sixteen cases loses both.)
        for (int i = 0; i < 9 && rig.Stations[1].OwnDeviationKhz is null; i++)
        {
            RunUntil(rig, () => rig.Stations[1].OwnDeviationKhz is not null, 200);
            rig.Send(1 + (i % 2), 2 - (i % 2), 10 + i);
        }

        double truth = limited ? 5.2 * 0.35 : 5.2;
        Console.WriteLine($"SOUNDSTATION seed={seed} limited={limited} soundings={rig.Stations[1].SoundingsSent} measured={rig.Stations[0].CalibrationsMeasured} received={rig.Stations[1].CalibrationsReceived} own={rig.Stations[1].OwnDeviationKhz:F2} seen={rig.Stations[0].DeviationOf(2):F2} truth={truth:F2}");
        rig.Stations[1].SoundingsSent.Should().BeGreaterThanOrEqualTo(1);
        rig.Stations[1].LastSoundingSteps.Should().Be(Sounding.FirstSoundingSteps, "the first sounding stops at -6 dBFS");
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
        var rig = new SimRig(4, seed: seed, noise: 0.004, gain: 1.0);
        // Different physical receiver scales: a station that reused another's scale would measure the wrong kHz.
        rig.Nodes[0].ReceiveUnitsPerKhz = 1000;
        rig.Nodes[1].ReceiveUnitsPerKhz = 700;
        rig.Nodes[2].ReceiveUnitsPerKhz = 1300;
        rig.Nodes[3].ReceiveUnitsPerKhz = 1700;

        rig.Nodes[0].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[1].TransmitPeakDeviationKhz = 0.86;
        rig.Nodes[2].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[3].TransmitPeakDeviationKhz = 2.0;
        rig.Stations[0].SetReceiveScale(1000);
        foreach (Station s in rig.Stations)
        {
            s.SoundingsSuspended = true;
            s.SoundingInterval = 60 * 48000;
        }

        // One sounding at a time, by enabling one station at each stage, so that the anchor is what is measured and
        // not a collision. A is the class 1 anchor.

        // B sounds A, and A's calibration gives B its own figure. One station is enabled at each stage, so the
        // soundings never collide.
        rig.Stations[1].SoundingsSuspended = false;
        rig.Send(1, 2, 1, reportWanted: true);
        rig.Run(10);
        RunUntil(rig, () => rig.Stations[1].OwnDeviationKhz is not null, 900);
        rig.Stations[1].SoundingsSuspended = true;

        // C sounds A the same way.
        rig.Stations[2].SoundingsSuspended = false;
        rig.Send(1, 3, 2, reportWanted: true);
        rig.Run(10);
        RunUntil(rig, () => rig.Stations[2].OwnDeviationKhz is not null, 900);

        // C announces its figure to B, then sounds B. B is unanchored until this, and takes its scale from the fitted
        // ladder of C's sounding, whose deviation C has announced.
        rig.Send(3, 2, 4, reportWanted: true);
        rig.Run(10);
        rig.Send(2, 3, 3, reportWanted: true);
        rig.Run(10);
        RunUntil(rig, () => rig.Stations[1].ReceiveAnchorClass == CalibrationCodec.AnchorTransmitter, 900);
        rig.Stations[2].SoundingsSuspended = true;

        // D is a fourth transmitter B did not anchor from. B's flag makes D sound it, and B's class 2 scale must
        // measure D's 2.0 kHz: the shared-scale mistake would read 2.0 * 1000 / 700 = 2.86 kHz.
        rig.Stations[3].SoundingsSuspended = false;
        rig.Send(2, 4, 7, reportWanted: true);
        rig.Run(10);
        RunUntil(rig, () => rig.Stations[1].DeviationOf(4) is not null, 900);

        Console.WriteLine($"SOUNDCHAIN seed={seed} a={rig.Stations[0].ReceiveAnchorClass}/0 b={rig.Stations[1].ReceiveAnchorClass}/{rig.Stations[1].ReceiveAnchorHops} c={rig.Stations[2].ReceiveAnchorClass}/{rig.Stations[2].ReceiveAnchorHops} "
            + $"b_own={rig.Stations[1].OwnDeviationKhz:F2} c_own={rig.Stations[2].OwnDeviationKhz:F2} b_of_c={rig.Stations[1].DeviationOf(3):F2} c_of_b={rig.Stations[2].DeviationOf(2):F2} b_of_d={rig.Stations[1].DeviationOf(4):F2}");
        rig.Stations[1].OwnDeviationKhz.Should().BeApproximately(0.86, 0.2);
        rig.Stations[2].OwnDeviationKhz.Should().BeApproximately(5.2, 0.2);
        rig.Stations[1].ReceiveAnchorClass.Should().Be(CalibrationCodec.AnchorTransmitter, "B anchored to C's sounding");
        rig.Stations[1].DeviationOf(4).Should().NotBeNull();
        rig.Stations[1].DeviationOf(4)!.Value.Should().BeApproximately(2.0, 0.3, "B measured a transmitter it did not anchor from, with its own scale taken from C");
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
