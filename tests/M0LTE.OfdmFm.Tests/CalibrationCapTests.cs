using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Step 3 of the calibration slice (packet-net/pdn-soundmodem#887): the join between a station's sounding and the occupied-bandwidth cap.
/// A station with a measured deviation works its band limits out in true kHz and re-announces them, and its trace says the cap is verified;
/// one with no figure assumes the design's 5.85 kHz and says the cap is unverified. A station with a figure but no cap announces every band
/// at the highest drive rather than the zero an unknown set of limits would otherwise write.
/// </summary>
public class CalibrationCapTests
{

    [Fact]
    public void A_Measured_Deviation_Verifies_The_Cap_And_Re_Announces_Its_Limits()
    {
        var rig = new SimRig(2, seed: 1, occupiedBandwidthKhz: 11.0);
        Station a = rig.Stations[0];
        Station b = rig.Stations[1];
        rig.Nodes[0].ReceiveUnitsPerKhz = 1000;
        a.SetReceiveScale(1000);
        rig.Nodes[0].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[1].TransmitPeakDeviationKhz = 5.2;
        b.SoundingsSuspended = false;
        rig.Nodes[1].CapMeterPeakDeviationKhz = 5.2;
        var lines = new List<string>();
        b.Trace += e => lines.Add(e.Text);

        // A first contacts B, showing it measures soundings, so B sounds A. A measures B at 5.2 kHz and B's cap limits move from the
        // assumed 5.85 to the measured figure.
        rig.Send(1, 2, 1, reportWanted: true);
        RunUntil(rig, () => b.OwnDeviationKhz is not null, 300);

        b.OwnDeviationKhz.Should().NotBeNull();
        b.OwnDeviationKhz!.Value.Should().BeApproximately(5.2, 0.2);
        TransmitLimits measured = OccupiedBandwidth.LimitsFor(11.0, b.OwnDeviationKhz.Value);
        for (int band = 0; band < StandardFormats.Tops; band++)
        {
            b.OwnTransmitLimits.MaxDrive(band).Should().Be(measured.MaxDrive(band), "the cap uses the measured kHz");
        }

        // The next burst to A carries the new limits and the figure, and A keeps them.
        rig.Send(2, 1, 2, reportWanted: true);
        rig.Run(30);
        TransmitLimits atA = a.TransmitLimitsOf(b.StationNumber);
        for (int band = 0; band < StandardFormats.Tops; band++)
        {
            atA.MaxDrive(band).Should().Be(b.OwnTransmitLimits.MaxDrive(band), "the limits are re-announced in the Transmit item");
        }

        a.DeviationOf(b.StationNumber).Should().NotBeNull("the figure rides in the same item");
        a.DeviationOf(b.StationNumber)!.Value.Should().BeApproximately(5.2, 0.2);
        lines.Should().Contain(l => l.Contains("is verified", StringComparison.Ordinal) && l.Contains("5.2", StringComparison.Ordinal), "the trace says the cap is verified in measured kHz");
        rig.Nodes[1].PeakOccupiedBandwidthKhz.Should().BeGreaterThan(0, "B transmitted");
        rig.Nodes[1].PeakOccupiedBandwidthKhz.Should().BeLessThanOrEqualTo(11.01, "every burst is inside the cap at B's true 5.2 kHz peak deviation");
        rig.Nodes[1].PeakOccupiedWindowKhz.Should().BeLessThanOrEqualTo(11.01, "every window, the opening included, is inside the cap at B's true 5.2 kHz peak deviation");
    }

    [Fact]
    public void An_Unmeasured_Deviation_Leaves_The_Cap_Unverified()
    {
        var rig = new SimRig(2, seed: 1, occupiedBandwidthKhz: 11.0);
        Station b = rig.Stations[1];
        rig.Nodes[1].TransmitPeakDeviationKhz = 5.2;
        rig.Nodes[1].CapMeterPeakDeviationKhz = 5.2;
        var lines = new List<string>();
        b.Trace += e => lines.Add(e.Text);

        rig.Send(2, 1, 1, reportWanted: true);
        rig.Run(40);

        b.OwnDeviationKhz.Should().BeNull("nobody measured it, and soundings are suspended");
        TransmitLimits assumed = OccupiedBandwidth.LimitsFor(11.0, OccupiedBandwidth.AssumedPeakDeviationKhz);
        for (int band = 0; band < StandardFormats.Tops; band++)
        {
            b.OwnTransmitLimits.MaxDrive(band).Should().Be(assumed.MaxDrive(band), "the cap assumes 5.85 kHz until the transmitter is calibrated");
        }

        lines.Should().Contain(l => l.Contains("is unverified", StringComparison.Ordinal), "the trace says the cap is unverified");
        rig.Nodes[1].PeakOccupiedBandwidthKhz.Should().BeLessThanOrEqualTo(11.01, "the assumed figure is higher than the true one, so the cap is safely held");
        rig.Nodes[1].PeakOccupiedWindowKhz.Should().BeLessThanOrEqualTo(11.01, "the assumed figure covers every window, the opening included");
    }

    [Fact]
    public void A_Figure_Without_A_Cap_Announces_No_Limits()
    {
        var rig = new SimRig(2, seed: 1);
        Station a = rig.Stations[0];
        a.TellOwnDeviationForTest(2, 6.4);
        rig.Nodes[0].TransmitPeakDeviationKhz = 6.4;
        rig.Nodes[1].CapMeterPeakDeviationKhz = 6.4;

        rig.Send(1, 2, 1, reportWanted: true);
        rig.Run(40);

        TransmitLimits atB = rig.Stations[1].TransmitLimitsOf(a.StationNumber);
        atB.Known.Should().BeTrue("the item carries the figure");
        for (int band = 0; band < StandardFormats.Tops; band++)
        {
            atB.MaxDrive(band).Should().Be(TransmitLimits.Highest, "no cap leaves every band at the highest drive, not the unknown set's zero");
        }

        rig.Stations[1].DeviationOf(a.StationNumber).Should().NotBeNull();
        rig.Stations[1].DeviationOf(a.StationNumber)!.Value.Should().BeApproximately(6.4, 0.2);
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
