using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The three scenarios whose overlap rose in the eight-seed proof, run over seeds 1 to 32 with the drive off and on. The stop
/// rules are the 32-seed totals: delivered no worse, and overlap up by less than 10 percent. Gated, because it is minutes of
/// simulated traffic 192 times; six runs go at a time, each on its own rig.
/// </summary>
public class AdaptiveDriveLongRunProofTests
{
    private static readonly bool Shipping = Station.AdaptiveDriveOnByDefault;

    private static readonly string[] Ids = ["impulses-off", "step-off", "flutter-3hz-0.9"];

    [Fact]
    public void The_Three_Overlap_Bases_Over_Thirty_Two_Seeds()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: seeds 1 to 32, three scenarios, drive off and on");

        string? only = Environment.GetEnvironmentVariable("SM_DRIVE_LONG_IDS");
        string[] wanted = only is { Length: > 0 } ? only.Split(',') : Ids;
        List<LossSpec> specs = LossScenarios.All().Where(s => wanted.Contains(s.Id)).ToList();
        specs.Should().NotBeEmpty();
        const int Seeds = 32;
        var results = new (LossRun Off, LossRun On)[specs.Count * Seeds];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            LossSpec spec = specs[k / Seeds];
            int seed = (k % Seeds) + 1;
            results[k] = (LossScenarios.Run(spec, seed), LossScenarios.Run(spec, seed, drive: true));
        });

        for (int s = 0; s < specs.Count; s++)
        {
            int off = 0, on = 0, overlapOff = 0, overlapOn = 0;
            long bytesOff = 0, bytesOn = 0;
            double secondsOff = 0, secondsOn = 0;
            for (int i = 0; i < Seeds; i++)
            {
                (LossRun a, LossRun b) = results[(s * Seeds) + i];
                off += a.Delivered;
                on += b.Delivered;
                overlapOff += a.Causes[1];
                overlapOn += b.Causes[1];
                bytesOff += a.DeliveredBytes;
                bytesOn += b.DeliveredBytes;
                secondsOff += a.Seconds;
                secondsOn += b.Seconds;
                Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                    $"DRIVELONG {specs[s].Id} seed {i + 1} delivered {a.Delivered}/{b.Delivered} bytes {a.DeliveredBytes}/{b.DeliveredBytes} overlap {a.Causes[1]}/{b.Causes[1]}"));
            }

            Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                $"DRIVELONG {specs[s].Id} total delivered {off}/{on} change {(on - off) * 100.0 / off:+0.00;-0.00;0}% bytes/s {bytesOff / secondsOff:F2}/{bytesOn / secondsOn:F2} overlap {overlapOff}/{overlapOn} change {(overlapOff == 0 ? 0 : (overlapOn - overlapOff) * 100.0 / overlapOff):+0.0;-0.0;0}%"));

            if (Shipping)
            {
                // The ship gate. While the drive is off this only records the figures; a release that switches it on must meet them.
                on.Should().BeGreaterThanOrEqualTo(off, $"{specs[s].Id}: delivered is no worse over 32 seeds");
                overlapOn.Should().BeLessThanOrEqualTo((int)Math.Floor(overlapOff * 1.10), $"{specs[s].Id}: overlap rises by less than 10 percent over 32 seeds");
            }
        }
    }
}
