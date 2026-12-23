using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>What station 1's transmitter does in a <see cref="ReceiveAudioWidthBase"/> case.</summary>
public enum TransmitterCase
{
    Flat,
    HighPass300,
    ReadingCurve,
}

/// <summary>
/// The unlike-radio traffic (<see cref="UnlikeRadioCase"/>) with the cut at station 1's transmitter, at a weak, a medium and a strong signal, seeds 1 to 8, with each receiver's audio band-limited at
/// <see cref="SimRig.ReceiveAudioTopHz"/> and with it wide, as the other cases run (M0LTE.OfdmFm#151, #153), with a sound card floor at <see cref="SimRig.SoundCardFloorDb"/> on both receivers. Gated; each class prints its table and asserts only what holds on every seed.
/// The level is the signal to noise ratio on a carrier at 1 kHz for a full-band burst at full drive: 0.004 rms of the simulator's noise is 60.36 dB.
/// </summary>
public abstract class ReceiveAudioWidthBase
{
    internal const double Weak = -8;
    internal const double Medium = 5;
    internal const double Strong = 35;

    private protected static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    /// <summary>
    /// Asserts a floor on every seed: at least <paramref name="delivered"/> datagrams of the 39 through the transmitter named, and, when <paramref name="bandTopHz"/> is given, that band learned.
    /// The floors are the lowest seed's figures when these cases were added (23 December 2026, M0LTE.OfdmFm#151).
    /// </summary>
    private protected static void EverySeed(List<UnlikeRun> runs, int delivered, double? bandTopHz = null)
    {
        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(delivered);
            if (bandTopHz is double top)
            {
                run.OneToTwo.BandTopHz.Should().Be(top);
            }
        }
    }

    /// <summary>Asserts that nothing is heard either way on any seed: with wide audio the weak level is beyond reach.</summary>
    private protected static void NothingHeard(List<UnlikeRun> runs)
    {
        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().Be(0);
            run.TwoToOne.Delivered.Should().Be(0);
        }
    }

    /// <summary>Runs the case at the three levels and returns, for each, the eight seeds' figures for station 1 to station 2, the direction through the transmitter named.</summary>
    private protected static Dictionary<double, List<UnlikeRun>> Table(TransmitterCase transmitter, bool bandLimited)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: three levels and eight seeds of four minutes of steady traffic");
        string name = $"{transmitter} {(bandLimited ? "band-limited" : "wide")}";
        var table = new Dictionary<double, List<UnlikeRun>>();
        foreach (double level in new[] { Weak, Medium, Strong })
        {
            var runs = new List<UnlikeRun>();
            for (int seed = 1; seed <= 8; seed++)
            {
                UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.Control, seed, noise: NoiseFor(level), bandLimitedReceiveAudio: bandLimited, soundCardFloorDb: SimRig.SoundCardFloorDb, configure: rig =>
                {
                    if (transmitter == TransmitterCase.HighPass300)
                    {
                        rig.Nodes[0].TransmitHighPassHz = 300;
                    }
                    else if (transmitter == TransmitterCase.ReadingCurve)
                    {
                        rig.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve;
                    }
                });
                UnlikeDirection d = run.OneToTwo;
                Hostile.Say(string.Create(
                    CultureInfo.InvariantCulture,
                    $"AUDIO {name} level {level} seed {seed} | delivered {d.Delivered}/{d.Offered} sent {d.Sent} | bursts {d.Bursts} lost {d.LostBursts} | last 20 mean {TailMean(d):F2} from {d.TailLowRate:F2} to {d.TailHighRate:F2} kbit/s | band {d.LowEdgeHz:F0} to {d.BandTopHz:F0} Hz | back {run.TwoToOne.Delivered}/{run.TwoToOne.Offered}"));
                runs.Add(run);
            }

            Hostile.Say(string.Create(
                CultureInfo.InvariantCulture,
                $"AUDIOTOTAL {name} level {level} | delivered {runs.Sum(r => r.OneToTwo.Delivered)}/{runs.Sum(r => r.OneToTwo.Offered)} | lost bursts {runs.Sum(r => r.OneToTwo.LostBursts)}/{runs.Sum(r => r.OneToTwo.Bursts)} | mean rate {runs.Average(r => TailMean(r.OneToTwo)):F2} kbit/s | back {runs.Sum(r => r.TwoToOne.Delivered)}/{runs.Sum(r => r.TwoToOne.Offered)}"));
            table[level] = runs;
        }

        foreach (List<UnlikeRun> runs in table.Values)
        {
            foreach (UnlikeRun run in runs)
            {
                run.OneToTwo.Duplicates.Should().Be(0, "nothing arrives twice");
                run.TwoToOne.Duplicates.Should().Be(0, "nothing arrives twice");
            }
        }

        return table;
    }

    private static double TailMean(UnlikeDirection d) =>
        d.Formats.Length == 0 ? 0 : d.Formats.Split(',').TakeLast(20).Average(f => StandardFormats.Rate(int.Parse(f, CultureInfo.InvariantCulture)));
}

public class ReceiveAudioBandLimitedFlatTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.Flat, bandLimited: true);
        EverySeed(table[Weak], delivered: 36);
        EverySeed(table[Medium], delivered: 34);
        EverySeed(table[Strong], delivered: 37, bandTopHz: 8000);
    }
}

public class ReceiveAudioWideFlatTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.Flat, bandLimited: false);
        NothingHeard(table[Weak]);
        EverySeed(table[Medium], delivered: 34);
        EverySeed(table[Strong], delivered: 38, bandTopHz: 8000);
    }
}

public class ReceiveAudioBandLimitedHighPassTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.HighPass300, bandLimited: true);
        EverySeed(table[Weak], delivered: 36);
        EverySeed(table[Medium], delivered: 33);
        EverySeed(table[Strong], delivered: 33, bandTopHz: 8000);
    }
}

public class ReceiveAudioWideHighPassTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.HighPass300, bandLimited: false);
        NothingHeard(table[Weak]);
        EverySeed(table[Medium], delivered: 34);
        EverySeed(table[Strong], delivered: 33, bandTopHz: 8000);
    }
}

public class ReceiveAudioBandLimitedReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: true);
        EverySeed(table[Weak], delivered: 37);
        EverySeed(table[Medium], delivered: 37, bandTopHz: 2000);
        EverySeed(table[Strong], delivered: 32, bandTopHz: 2000);
    }
}

public class ReceiveAudioWideReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: false);
        NothingHeard(table[Weak]);

        // At the medium level the seeds differ widely with wide audio (1 to 38 of 39), so nothing is asserted there.
        EverySeed(table[Strong], delivered: 33, bandTopHz: 2000);
    }
}
