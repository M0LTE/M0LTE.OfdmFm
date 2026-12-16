using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The adaptive drive's stability cases over the eight seeds: a linear path where the advice rises and the changes are
/// counted, a hidden limiter that settles at no extra drive, and a 6 dB path step up that moves the rate but not the drive
/// at the step; a later trial may still raise it on proof. Gated, because each seed is minutes of simulated traffic.
/// </summary>
public class AdaptiveDriveProofStabilityTests
{
    private const double Noise = 0.08;

    private static void Say(string line)
    {
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("SM_DRIVE_OUT") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + "\n");
        }
    }

    private static void Traffic(SimRig rig, double from, double until, double gap = 3.0)
    {
        for (double at = from; at < until; at += gap)
        {
            rig.RunTo(at);
            rig.Send(1, 2, (int)at, 100);
            rig.Send(2, 1, (int)(at + 0.5), 100);
        }
    }

    [Fact]
    public void A_Linear_Path_Raises_The_Advice_And_Counts_Its_Changes()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of minutes of simulated traffic");

        int raised = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(2, seed: seed, noise: Noise, drive: true);
            Traffic(rig, 4, 240);
            rig.Run(30);

            int? advice = rig.Stations[1].DriveAdviceFor(1);
            (int rises, int falls, int bars, _) = rig.Stations[1].DriveHistoryFor(1);
            int last = rig.Stations[0].LastDriveOffsetTo(2);
            Say(string.Create(CultureInfo.InvariantCulture, $"DRIVELINEAR seed {seed} advice {advice?.ToString(CultureInfo.InvariantCulture) ?? "none"} last {last} rises {rises} falls {falls} bars {bars} trials {rig.Stations[0].DriveTrialsTotalTo(2)}"));
            last.Should().BeLessThanOrEqualTo(advice ?? 0, $"seed {seed}: the sender never exceeded the advice it was given");
            if (advice > 0)
            {
                rises.Should().BeGreaterThan(0, $"seed {seed}: a rise was counted");
                raised++;
            }
        }

        raised.Should().BeGreaterThan(0, "some seed on a clean path has drive headroom");
    }

    [Fact]
    public void A_Hidden_Limiter_Settles_At_No_Extra_Drive()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of minutes of simulated traffic");

        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(2, seed: seed, noise: Noise, drive: true);
            rig.Nodes[0].TransmitLimiter = 0.6;
            Traffic(rig, 4, 240);
            rig.Run(30);

            int? advice = rig.Stations[1].DriveAdviceFor(1);
            (int rises, int falls, int bars, _) = rig.Stations[1].DriveHistoryFor(1);
            Say(string.Create(CultureInfo.InvariantCulture, $"DRIVELIMIT seed {seed} advice {advice?.ToString(CultureInfo.InvariantCulture) ?? "none"} last {rig.Stations[0].LastDriveOffsetTo(2)} rises {rises} falls {falls} bars {bars} trials {rig.Stations[0].DriveTrialsTotalTo(2)}"));
            advice.Should().Be(0, $"seed {seed}: the limiter leaves no extra drive");
            rig.Stations[0].LastDriveOffsetTo(2).Should().Be(0);
        }
    }

    [Fact]
    public void A_Six_Decibel_Step_Up_Leaves_The_Drive_Alone_While_The_Rate_Follows()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of minutes of simulated traffic");

        int rateRises = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(2, seed: seed, noise: Noise, drive: true);
            rig.Channel.StepPath(rig.Nodes[0], rig.Nodes[1], 240 * 48000, 6);
            rig.Channel.StepPath(rig.Nodes[1], rig.Nodes[0], 240 * 48000, 6);
            Traffic(rig, 4, 240);
            rig.RunTo(239);
            int driveBefore = rig.Stations[1].DriveAdviceFor(1) ?? 0;
            int rateBefore = rig.Nodes[0].Transmitted[^1].Event.Format!.Value;

            // The step itself must not move the drive. Measure it before ten bursts at the new rate can have held, so a
            // later trial gain is not attributed to the step; a rate change resets the ten-burst hold.
            Traffic(rig, 240, 252);
            int driveAtStep = rig.Stations[1].DriveAdviceFor(1) ?? 0;
            driveAtStep.Should().Be(driveBefore, $"seed {seed}: a level step up is not a reason to change the drive");

            Traffic(rig, 252, 360);
            rig.Run(30);
            int driveAfter = rig.Stations[1].DriveAdviceFor(1) ?? 0;
            int rateAfter = rig.Nodes[0].Transmitted[^1].Event.Format!.Value;
            (int rises, int falls, int bars, _) = rig.Stations[1].DriveHistoryFor(1);
            Say(string.Create(CultureInfo.InvariantCulture, $"DRIVESTEP seed {seed} drive {driveBefore} atstep {driveAtStep} to {driveAfter} lastoffset {rig.Stations[0].LastDriveOffsetTo(2)} rate {StandardFormats.Rate(rateBefore):F2} to {StandardFormats.Rate(rateAfter):F2} kbit/s rises {rises} falls {falls} bars {bars} trials {rig.Stations[0].DriveTrialsTotalTo(2)}"));
            driveAfter.Should().BeGreaterThanOrEqualTo(driveBefore, $"seed {seed}: after the step, a later trial may raise the drive on proof but none may take it back");
            StandardFormats.Rate(rateAfter).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(rateBefore), $"seed {seed}: the rate did not fall at the step");
            if (StandardFormats.Rate(rateAfter) > StandardFormats.Rate(rateBefore))
            {
                rateRises++;
            }
        }

        rateRises.Should().BeGreaterThan(0, "the step moved the rate somewhere in the eight seeds");
    }
}
