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
        var rig = new SimRig(2, seed: 1, noise: 0.04, drive: true);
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
    public void A_Clean_Link_At_The_Fastest_Format_Is_Not_Probed()
    {
        var rig = new SimRig(2, seed: 1, noise: 0.004, drive: true);
        Traffic(rig, 240);

        rig.Nodes[0].Transmitted[^1].Event.Format.Should().Be(31, "the control path settles at the fastest format");
        rig.Stations[0].TrialBursts.Should().Be(0, "a clean link at the fastest format has no faster rung and is not probed");
        rig.Stations[1].TrialBursts.Should().Be(0);
        rig.Stations[0].DriveAdviceFor(2).Should().Be(0);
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
        int rateBefore = rig.Nodes[0].Transmitted[^1].Event.Format!.Value;

        for (double at = 240; at < 360; at += 3)
        {
            rig.RunTo(at);
            rig.Send(1, 2, (int)at, 100);
            rig.Send(2, 1, (int)(at + 0.5), 100);
        }

        rig.Run(30);
        int driveAfter = rig.Stations[1].DriveAdviceFor(1) ?? 0;
        driveAfter.Should().Be(driveBefore, "a level step is not a reason to change the drive");
        StandardFormats.Rate(rig.Nodes[0].Transmitted[^1].Event.Format!.Value).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(rateBefore), "the rate did not fall at the step");
    }

    [Fact]
    public void A_Station_That_Stops_Tuning_Tells_The_Neighbour_Once()
    {
        var station = new Station(1, new Random(1), runJobsInline: true) { DriveEnabled = true };
        station.WithIdentity("M0S1");
        station.Adaptation.NoteTuneSent(2, shutdown: false, 0);
        station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        nb!.TopEdge = 1; // a learned edge now says this station cannot tune, before it has heard an answer

        station.TuneShutdownDueForTest(2).Should().BeTrue("the station offered the exchange and then stopped, so it owes a no-trials item");
        station.Adaptation.NoteTuneSent(2, shutdown: true, 1);
        station.TuneShutdownDueForTest(2).Should().BeFalse("the shutdown is sent once");
    }

    [Fact]
    public void A_Bar_Is_Read_In_The_Neighbours_Band_Not_Our_Outgoing_One()
    {
        var station = new Station(1, new Random(1), runJobsInline: true).WithIdentity("M0S1");
        LinkAdaptation rules = station.Adaptation;
        rules.NoteDriveBurst(2, FirstList.Old(127), true, 0, 20, 0);
        for (int i = 0; i < 2; i++)
        {
            rules.NoteDriveBurst(2, FirstList.Old(127), true, 1, 20, 1 + (i * 2));
            rules.NoteDriveBurst(2, FirstList.Old(127), true, 0, 20, 2 + (i * 2));
        }

        // The two directions are in different bands, as when one side is capped narrower: the neighbour's trial is at
        // 4 kHz and our own outgoing burst is at 8 kHz. The bar must be read in the neighbour's band, not ours.
        rules.DriveHistoryFor(2).Bars.Should().BeGreaterThan(0, "two misses at 4 kHz bar that drive in the neighbour's band");
        station.TrialsBarredForTest(2, 31).Should().BeTrue("our burst is 8 kHz, but the bar was recorded in the neighbour's 4 kHz band");
    }

    [Fact]
    public void A_Newer_Lower_Station_Gives_Up_On_An_Older_Higher_One()
    {
        var rig = new SimRig(2, seed: 1, noise: 0.04, drive: true);
        rig.Stations[1].CapabilityWordOverride = 0x0001; // measures soundings, no tuning
        rig.Stations[1].DriveIgnored = true;             // and never tunes, as a station built before the feature does
        Traffic(rig, 120);

        rig.Stations[1].LastDriveOffsetTo(1).Should().Be(0, "an older station never uses extra drive");
        rig.Stations[1].AdvisedDriveFor(1).Should().BeNull("the older station sends no Tune item, so there is no advice from it");
        rig.Stations[0].AdvisedDriveFor(2).Should().BeNull("and the newer station does not probe a neighbour that has not advised it");
        rig.Stations[0].TuneItemsSent.Should().BeLessThanOrEqualTo(9, "the newer lower station stops offering Tune items after a few unanswered ones, with the backoff");
    }
}
