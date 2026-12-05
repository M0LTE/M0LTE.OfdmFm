using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The unlike-radio cases with the adaptive drive on and off over the same eight seeds: the control, the receiver deaf for
/// 300 ms after transmitting, the receive cut at one end and the shaped trial pair. The stop rule is the eight-seed total:
/// the drive must not cost more than 3 percent of the datagrams delivered in either direction. Gated, because each case is
/// four minutes of simulated traffic sixteen times; four runs go at a time, each on its own rig.
/// </summary>
public class AdaptiveDriveUnlikeProofTests
{
    private const double RunSeconds = UnlikeRadioCase.TrafficSeconds + UnlikeRadioCase.DrainSeconds;

    private static readonly UnlikeCase[] Cases =
    [
        UnlikeCase.Control,
        UnlikeCase.Deaf300msAfterTransmitting,
        UnlikeCase.ReceiveCut3kOneEnd,
        UnlikeCase.TrialReadingWinchesterShaped,
    ];

    [Fact]
    public void The_Impaired_Cases_Keep_Their_Delivered_Total_With_The_Drive_On()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of four minutes of steady traffic, each case with the drive off and on");

        const int Seeds = 8;
        var results = new UnlikeRun[Cases.Length * Seeds * 2];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            int fit = k / (Seeds * 2);
            int rest = k % (Seeds * 2);
            int seed = (rest / 2) + 1;
            bool drive = (rest & 1) == 1;
            results[k] = UnlikeRadioCase.Run(Cases[fit], seed, drive: drive);
        });

        for (int c = 0; c < Cases.Length; c++)
        {
            int offOne = 0, onOne = 0, offTwo = 0, onTwo = 0;
            for (int seed = 1; seed <= Seeds; seed++)
            {
                UnlikeRun off = results[(c * Seeds * 2) + ((seed - 1) * 2)];
                UnlikeRun on = results[(c * Seeds * 2) + ((seed - 1) * 2) + 1];
                offOne += off.OneToTwo.Delivered;
                onOne += on.OneToTwo.Delivered;
                offTwo += off.TwoToOne.Delivered;
                onTwo += on.TwoToOne.Delivered;
                Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                    $"DRIVEUNLIKE case {UnlikeRadioCase.Name(Cases[c])} seed {seed} off {off.OneToTwo.Delivered}/{off.TwoToOne.Delivered} on {on.OneToTwo.Delivered}/{on.TwoToOne.Delivered} bytes/s off {off.OneToTwo.Delivered * 30 / RunSeconds:F2}/{off.TwoToOne.Delivered * 30 / RunSeconds:F2} on {on.OneToTwo.Delivered * 30 / RunSeconds:F2}/{on.TwoToOne.Delivered * 30 / RunSeconds:F2}"));
            }

            Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                $"DRIVEUNLIKE case {UnlikeRadioCase.Name(Cases[c])} total off {offOne}/{offTwo} on {onOne}/{onTwo} change {(onOne - offOne) * 100.0 / offOne:+0.0;-0.0;0}% / {(onTwo - offTwo) * 100.0 / offTwo:+0.0;-0.0;0}% bytes/s off {offOne * 30 / (Seeds * RunSeconds):F2}/{offTwo * 30 / (Seeds * RunSeconds):F2} on {onOne * 30 / (Seeds * RunSeconds):F2}/{onTwo * 30 / (Seeds * RunSeconds):F2}"));

            onOne.Should().BeGreaterThanOrEqualTo((int)Math.Ceiling(offOne * 0.97), $"{UnlikeRadioCase.Name(Cases[c])}: one direction falls no more than 3 percent over the eight seeds");
            onTwo.Should().BeGreaterThanOrEqualTo((int)Math.Ceiling(offTwo * 0.97), $"{UnlikeRadioCase.Name(Cases[c])}: the other direction falls no more than 3 percent over the eight seeds");
        }
    }
}
