using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The 17-scenario loss baseline with the adaptive drive on and off over the same eight seeds. It prints every seed's delivered
/// count, application bytes a second at the host boundary (all overheads included) and bursts lost to another station's burst,
/// and asserts the two stop rules over each scenario's eight-seed total: delivered falls by no more than 3 percent, and the
/// overlap rises by no more than 10 percent. The second rule is the ship gate and is checked only while the drive is on. Gated,
/// because it is the whole baseline twice; four runs go at a time, each on its own rig.
/// </summary>
public class AdaptiveDriveBaselineProofTests
{
    private static readonly bool Shipping = Station.AdaptiveDriveOnByDefault;

    [Fact]
    public void The_Seventeen_Scenarios_Are_Within_The_Stop_Rules()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: the 17 scenarios at eight seeds, with the drive off and on");

        List<LossSpec> specs = LossScenarios.All();
        int seeds = LossScenarios.Seeds.Length;
        var results = new (LossRun Off, LossRun On)[specs.Count * seeds];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            LossSpec spec = specs[k / seeds];
            int seed = LossScenarios.Seeds[k % seeds];
            results[k] = (LossScenarios.Run(spec, seed), LossScenarios.Run(spec, seed, drive: true));
        });

        var breaches = new List<string>();
        for (int s = 0; s < specs.Count; s++)
        {
            int off = 0, on = 0, overlapOff = 0, overlapOn = 0;
            long bytesOff = 0, bytesOn = 0;
            double secondsOff = 0, secondsOn = 0;
            for (int i = 0; i < seeds; i++)
            {
                (LossRun a, LossRun b) = results[(s * seeds) + i];
                off += a.Delivered;
                on += b.Delivered;
                overlapOff += a.Causes[1];
                overlapOn += b.Causes[1];
                bytesOff += a.DeliveredBytes;
                bytesOn += b.DeliveredBytes;
                secondsOff += a.Seconds;
                secondsOn += b.Seconds;
                Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                    $"DRIVELOSS {specs[s].Id} seed {LossScenarios.Seeds[i]} delivered {a.Delivered}/{b.Delivered} bytes {a.DeliveredBytes}/{b.DeliveredBytes} overlap {a.Causes[1]}/{b.Causes[1]}"));
            }

            Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                $"DRIVELOSS {specs[s].Id} total delivered {off}/{on} change {(on - off) * 100.0 / off:+0.00;-0.00;0}% bytes/s {bytesOff / secondsOff:F2}/{bytesOn / secondsOn:F2} overlap {overlapOff}/{overlapOn} change {(overlapOff == 0 ? 0 : (overlapOn - overlapOff) * 100.0 / overlapOff):+0.0;-0.0;0}%"));

            // Every scenario is printed and checked before the test fails, so one breach does not hide the rest.
            if (on < (int)Math.Ceiling(off * 0.97))
            {
                breaches.Add($"{specs[s].Id}: delivered {on} against {off} with the drive off, more than 3 percent down over the eight seeds");
            }

            if (Shipping)
            {
                // The ship gate. While the drive is off this only records the figure; a release that switches it on must meet it.
                if (overlapOn > (int)Math.Floor(overlapOff * 1.10))
                {
                    breaches.Add($"{specs[s].Id}: overlap {overlapOn} against {overlapOff} with the drive off, more than 10 percent up over the eight seeds");
                }
            }
        }

        breaches.Should().BeEmpty("the stop rules hold in every scenario");
    }
}
