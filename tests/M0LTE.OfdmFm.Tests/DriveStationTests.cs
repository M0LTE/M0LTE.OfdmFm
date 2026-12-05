using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The adaptive drive in a pair of stations: the receiver advises, the sender tries one decibel over the advice at the pace the
/// design sets, and the advice rises only on two gains. A hidden limiter leaves it at zero, and a level step moves the rate but
/// not the drive.
/// </summary>
public class DriveStationTests
{
    private static void Traffic(SimRig rig, double seconds, double gap = 4.0)
    {
        for (double at = 4; at < seconds; at += gap)
        {
            rig.RunTo(at);
            rig.Send(1, 2, (int)at, 100);
            rig.Send(2, 1, (int)(at + 0.5), 100);
        }

        rig.Run(seconds + 30);
    }

    [Fact]
    public void On_A_Linear_Path_The_Advice_Rises_And_The_Sender_Obeys()
    {
        // 0.08 leaves the rate below the fastest format, where a trial can still reach a faster rung; a clean link at the
        // fastest format is deliberately not probed.
        var rig = new SimRig(2, seed: 1, noise: 0.08, drive: true);
        Traffic(rig, 600, 3.0);

        int advice = rig.Stations[1].DriveAdviceFor(1) ?? 0;
        rig.Stations[0].TrialBursts.Should().BeGreaterThan(0, "the clean path tried drive");
        rig.Stations[0].AdvisedDriveFor(2).Should().Be(advice, "the advice travelled in the Tune item");
        rig.Stations[0].LastDriveOffsetTo(2).Should().BeLessThanOrEqualTo(advice, "the sender never exceeded the last advice");
        int trialEnds = rig.Nodes[0].BurstsSent.Count(b => !rig.Nodes[0].Transmitted.Any(t => t.Clock == b.End));
        trialEnds.Should().Be((int)rig.Stations[0].TrialBursts, "a trial carries no datagram, so no Transmitted event");

        // Remove the diagnostic later if it is not wanted.
    }

    [Fact]
    public void A_Hidden_Limiter_Settles_At_No_Extra_Drive()
    {
        var rig = new SimRig(2, seed: 1, noise: 0.04, drive: true);
        rig.Nodes[0].TransmitLimiter = 0.6;
        Traffic(rig, 240, 3.0);

        rig.Stations[1].DriveAdviceFor(1).Should().Be(0, "the receiver's trials showed no gain");
        rig.Stations[0].LastDriveOffsetTo(2).Should().Be(0);
    }

    [Fact]
    public void A_Six_Decibel_Path_Step_Leaves_The_Drive_Alone_While_The_Rate_Follows()
    {
        var rig = new SimRig(2, seed: 1, noise: 0.04, drive: true);
        rig.Channel.StepPath(rig.Nodes[0], rig.Nodes[1], 240 * 48000, 6);
        rig.Channel.StepPath(rig.Nodes[1], rig.Nodes[0], 240 * 48000, 6);
        for (double at = 4; at < 240; at += 3)
        {
            rig.RunTo(at);
            rig.Send(1, 2, (int)at, 100);
            rig.Send(2, 1, (int)(at + 0.5), 100);
        }

        rig.RunTo(239);
        int driveBefore = rig.Stations[1].DriveAdviceFor(1) ?? 0;
        int rateBefore = rig.Nodes[0].Transmitted[^1].Event.Format;

        for (double at = 240; at < 360; at += 3)
        {
            rig.RunTo(at);
            rig.Send(1, 2, (int)at, 100);
            rig.Send(2, 1, (int)(at + 0.5), 100);
        }

        rig.Run(30);
        int driveAfter = rig.Stations[1].DriveAdviceFor(1) ?? 0;
        driveAfter.Should().Be(driveBefore, "a level step is not a reason to change the drive");
        StandardFormats.Rate(rig.Nodes[0].Transmitted[^1].Event.Format).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(rateBefore), "the rate did not fall at the step");
    }

    [Fact]
    public void An_Older_Station_Is_Neither_Driven_Nor_Asked_To_Drive()
    {
        var rig = new SimRig(2, seed: 1, noise: 0.04, drive: true);
        rig.Stations[0].CapabilityWordOverride = 0x0001; // measures soundings, no tuning
        rig.Stations[0].DriveIgnored = true;             // and never tunes, as a station built before the feature does
        Traffic(rig, 120);

        rig.Stations[0].LastDriveOffsetTo(2).Should().Be(0, "an older station never uses extra drive");
        rig.Stations[0].AdvisedDriveFor(2).Should().BeNull("the older station sends no Tune item, so the exchange never starts");
        rig.Stations[1].AdvisedDriveFor(1).Should().BeNull("the older station sends no Tune item, so there is no advice from it");
        rig.Stations[1].LastDriveOffsetTo(1).Should().Be(0, "and the newer station does not probe a neighbour that has not advised it");
    }
}
