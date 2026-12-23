using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The cases the on-air review of PR #54 named: a late joiner still sounds, an opening is not believed on its own,
/// a drift does not sound the wrong station, two measurers cap the set, a lost sounding retries sooner, and host data
/// is not dropped for an owed item. The direct state seams are the station's internal test hooks, as elsewhere.
/// </summary>
public class CalibrationReviewTests
{
    private const int Format = StandardFormats.FirstContact;

    [Fact]
    public void An_Opening_Never_Anchors_A_Receiver()
    {
        var rig = new SimRig(2, seed: 1);
        Station b = rig.Stations[1];
        b.TellNeighbourDeviationForTest(1, 5.2);
        double drive = Math.Pow(10, StandardFormats.Describe(Format).DriveDb / 20.0);
        double rms = 5.2 * BurstRenderer.RmsFull * drive * 700;

        for (int i = 0; i < 4; i++)
        {
            b.NoteBurstLevelForTest(1, BurstKind.Data, Format, rms * Math.Pow(10, 0.2 / 20.0 * i));
        }

        b.ReceiveUnitsForTest.Should().BeNull("an opening's level depends on the format's drive, the receiver's filtering and the sender's clipping; only a sounding's fitted ladder is an anchor");
    }

    [Fact]
    public void A_Drift_In_A_Neighbours_Bursts_Does_Not_Sound_Anyone_And_Drops_That_Figure()
    {
        var rig = new SimRig(2, seed: 1);
        Station a = rig.Stations[0];
        a.SetReceiveScale(1000);
        a.TellNeighbourDeviationForTest(2, 5.2);
        double drive = Math.Pow(10, StandardFormats.Describe(Format).DriveDb / 20.0);
        double expected = 5.2 * BurstRenderer.RmsFull * drive * 1000;

        a.NoteBurstLevelForTest(2, BurstKind.Data, Format, expected);
        a.NoteBurstLevelForTest(2, BurstKind.Data, Format, expected);
        a.DeviationOf(2).Should().NotBeNull();

        a.NoteBurstLevelForTest(2, BurstKind.Data, Format, expected * Math.Pow(10, 2.0 / 20.0));
        a.DeviationOf(2).Should().BeNull("the figure is no longer trusted");
        a.SoundingDueForTest(2).Should().BeFalse("the drift says nothing about this station's transmitter");
    }

    [Fact]
    public void A_Late_Joiner_Sounds_A_Calibrated_Neighbour_That_Announces_A_Figure()
    {
        var rig = new SimRig(2, seed: 1);
        rig.Stations[1].TellOwnDeviationForTest(1, 5.2);
        rig.Stations[0].SoundingsSuspended = false;

        rig.Send(2, 1, 1, reportWanted: true);
        rig.Run(120);

        rig.Stations[0].SoundingsSent.Should().BeGreaterThanOrEqualTo(1, "the joiner holds no figure of its own, so a neighbour's announced figure does not excuse it");
    }

    [Fact]
    public void Two_Measurers_Cap_Which_Neighbours_Are_Sounded()
    {
        var rig = new SimRig(4, seed: 1);
        Station d = rig.Stations[0];
        d.SoundingsSuspended = true;
        for (int i = 2; i <= 4; i++)
        {
            rig.Send(i, 1, i, reportWanted: true);
            rig.Run(8);
        }

        d.TellNeighbourDeviationForTest(2, 5.2);
        d.TellNeighbourDeviationForTest(3, 0.86);
        d.TellNeighbourDeviationForTest(4, 2.0);
        d.TellOwnDeviationForTest(2, 5.2);
        d.TellOwnDeviationForTest(3, 0.85);

        d.NoteCapabilityForTest(4, 1);
        d.SoundingDueForTest(4).Should().BeFalse("two fresh figures are held, and the design asks at most two measurers");
    }

    [Fact]
    public void Host_Data_At_Full_Room_Is_Not_Dropped_For_A_Figure_Or_An_Owed_Item()
    {
        var rig = new SimRig(2, seed: 1);
        Station a = rig.Stations[0];
        rig.Stations[0].Send(SimRig.Datagram(1, 333), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1),
            reportWanted: false, SendPriority.Ordinary, Format).Should().Be(SendResult.Accepted);

        // The figure and the owed item arrive after the host's datagram was accepted at the room it then had.
        a.TellOwnDeviationForTest(2, 5.2);
        a.OweCalibrationForTest(2);
        rig.Run(60);

        rig.Nodes[0].Transmitted.Should().ContainSingle("the datagram goes even though the items would not fit with it");
        rig.Nodes[1].Received.Should().ContainSingle().Which.Data.Length.Should().Be(333);
    }

    [Fact]
    public void A_Neighbour_Unheard_For_Ten_Minutes_Loses_Its_Sounding_State()
    {
        var rig = new SimRig(2, seed: 1);
        Station d = rig.Stations[0];
        d.SoundingsSuspended = false;
        d.SoundingInterval = 60 * 48000;
        rig.Stations[1].SoundingsSuspended = true;

        rig.Send(2, 1, 1, reportWanted: true);
        rig.Run(1700);

        d.SoundingDueAtForTest(2).Should().Be(long.MaxValue, "a neighbour unheard for ten minutes is not sounded again");
        d.SoundingsSent.Should().BeGreaterThanOrEqualTo(1, "it was sounded while it was still there");
    }

    [Fact]
    public void A_Class_Two_Anchor_Is_Replaced_Only_By_A_Verified_Sounding_Or_Fewer_Hops()
    {
        var rig = new SimRig(1, seed: 1);
        Station a = rig.Stations[0];
        a.AnchorForTest(700, 1, fromSounding: true).Should().BeTrue();
        a.ReceiveUnitsForTest.Should().Be(700);

        a.AnchorForTest(720, 1, fromSounding: false).Should().BeFalse("scatter of under a decibel is not a new scale");
        a.AnchorForTest(720, 1, fromSounding: true).Should().BeFalse("even a sounding must differ by more than a decibel at equal hops");
        a.AnchorForTest(790, 1, fromSounding: true).Should().BeTrue("a changed receive volume is corrected by a verified sounding");
        a.ReceiveUnitsForTest.Should().Be(790);
        a.AnchorForTest(900, 2, fromSounding: true).Should().BeFalse("more hops is a worse anchor");
        a.AnchorForTest(900, 0, fromSounding: false).Should().BeTrue("fewer hops is a better anchor");
    }

    [Fact]
    public void A_Suspended_Capability_Note_Allocates_Nothing()
    {
        var rig = new SimRig(1, seed: 1);
        Station a = rig.Stations[0];
        a.SoundingsSuspended = true;
        AllocationMeasure.Minimum(static () => { }).Should().Be(0);
        AllocationMeasure.Minimum(() => a.SoundingDueForTest(2)).Should().Be(0);
        AllocationMeasure.Minimum(() => a.NoteCapabilityForTest(2, 1)).Should().Be(0);
    }

    [Fact]
    public void A_Measured_Figure_Expires_After_The_Designs_Day()
    {
        var rig = new SimRig(1, seed: 1);
        Station a = rig.Stations[0];
        a.TellOwnDeviationForTest(2, 5.2);
        a.OwnDeviationKhz.Should().NotBeNull();
        a.CalibrationMaxAge = 60 * 48000;
        rig.Run(61);
        a.OwnDeviationKhz.Should().BeNull("a figure a day old is not kept, as the design says");
    }

    [Fact]
    public void A_Longer_Transmit_Item_Is_Read_From_Its_End_And_Extra_Calibration_Bytes_Are_Ignored()
    {
        // The eight bytes of limits come first; the two calibration bytes are read from the end.
        byte[] transmit = [0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 104, 0x10];
        CalibrationCodec.TryReadDeviation(transmit, out double khz, out int anchorClass, out int hops).Should().BeTrue();
        khz.Should().BeApproximately(5.2, 0.001);
        anchorClass.Should().Be(CalibrationCodec.AnchorDemodulator);
        hops.Should().Be(0);

        byte[] calibration = [104, 0x10, 0x05, 0x87, 0xAA];
        CalibrationCodec.TryReadCalibration(calibration, out khz, out anchorClass, out hops, out double? onset, out double response3, out double responseTop).Should().BeTrue();
        khz.Should().BeApproximately(5.2, 0.001);
        onset.Should().Be(-0.5);
        response3.Should().Be(-8);
        responseTop.Should().Be(7);
    }

    [Fact]
    public void A_Lost_Sounding_Retries_At_Five_Twenty_And_Sixty_Minutes_Then_Daily()
    {
        Station.RetryDelayForTest(1).Should().Be(5L * 60 * 48000);
        Station.RetryDelayForTest(2).Should().Be(20L * 60 * 48000);
        Station.RetryDelayForTest(3).Should().Be(60L * 60 * 48000);
        Station.RetryDelayForTest(4).Should().Be(24L * 60 * 60 * 48000);
    }
}
