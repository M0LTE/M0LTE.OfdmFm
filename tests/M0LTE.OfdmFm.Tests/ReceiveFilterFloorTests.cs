using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// What a filter at station 2's receiver costs station 1's traffic (<see cref="UnlikeRadioCase"/>) at a medium and a strong signal, seeds 1 to 8, with the sound card's noise floor at several levels and without one
/// (<see cref="SimNode.SoundCardFloorDbBelowFullScale"/>). Receive audio is band-limited at <see cref="SimRig.ReceiveAudioTopHz"/> in every case. Gated; prints its table and asserts only that nothing arrives twice.
/// The floor figures are dB below a full-drive burst as it arrives (7 dB under full scale): 70, 65 (<see cref="SimRig.SoundCardFloorDb"/>), 60 and 50, and no floor.
/// </summary>
public abstract class ReceiveFilterFloorBase
{
    private static readonly double?[] Floors = [null, 77, SimRig.SoundCardFloorDb, 67, 57];

    private protected static void Table(string filter)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: five floors, two levels and eight seeds of four minutes of steady traffic");
        foreach (double level in new[] { 5.0, 35.0 })
        {
            foreach (double? floor in Floors)
            {
                var runs = new List<UnlikeDirection>();
                for (int seed = 1; seed <= 8; seed++)
                {
                    UnlikeDirection d = UnlikeRadioCase.Run(UnlikeCase.Control, seed, noise: 0.004 * Math.Pow(10, (60.36 - level) / 20), bandLimitedReceiveAudio: true, soundCardFloorDb: floor, configure: rig =>
                    {
                        if (filter == "receive wall at 3 kHz")
                        {
                            // the audio limit at the other receiver stays as it is; this one is narrower
                            rig.Nodes[1].ReceiveLowPassHz = UnlikeRadioCase.Cut3k;
                        }
                        else if (filter == "Reading receive curve")
                        {
                            rig.Nodes[1].ReceiveCurve = UnlikeRadioCase.ReadingCurve;
                        }
                        else if (filter == "receive low cut at 300 Hz")
                        {
                            rig.Nodes[1].ReceiveHighPassHz = 300;
                        }
                    }).OneToTwo;
                    d.Duplicates.Should().Be(0, "nothing arrives twice");
                    runs.Add(d);
                }

                Hostile.Say(string.Create(
                    CultureInfo.InvariantCulture,
                    $"FLOOR {filter} level {level} floor {(floor is double f ? (f - 7).ToString(CultureInfo.InvariantCulture) : "none")} | delivered {runs.Sum(r => r.Delivered)}/{runs.Sum(r => r.Offered)} by seed {string.Join(" ", runs.Select(r => r.Delivered))} | lost bursts {runs.Sum(r => r.LostBursts)}/{runs.Sum(r => r.Bursts)} | mean rate {runs.Average(Tail):F2} kbit/s | band {runs.Min(r => r.LowEdgeHz):F0}-{runs.Max(r => r.LowEdgeHz):F0} to {runs.Min(r => r.BandTopHz):F0}-{runs.Max(r => r.BandTopHz):F0} Hz"));
            }
        }
    }

    private static double Tail(UnlikeDirection d) =>
        d.Formats.Length == 0 ? 0 : d.Formats.Split(',').TakeLast(20).Average(f => StandardFormats.Rate(int.Parse(f, CultureInfo.InvariantCulture)));
}

public class ReceiveFilterFloorControlTests : ReceiveFilterFloorBase
{
    [Fact]
    public void Table_By_Floor() => Table("control");
}

public class ReceiveFilterFloorWallTests : ReceiveFilterFloorBase
{
    [Fact]
    public void Table_By_Floor() => Table("receive wall at 3 kHz");
}

public class ReceiveFilterFloorReadingTests : ReceiveFilterFloorBase
{
    [Fact]
    public void Table_By_Floor() => Table("Reading receive curve");
}

public class ReceiveFilterFloorLowCutTests : ReceiveFilterFloorBase
{
    [Fact]
    public void Table_By_Floor() => Table("receive low cut at 300 Hz");
}
