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
    /// Asserts, of station 1's 312 datagrams over the eight seeds, a total of at least <paramref name="measured"/> less <see cref="Margin"/>, and of each seed's 39 at least <see cref="LeastPerSeed"/>;
    /// and, when <paramref name="bandTopHz"/> is given, that band learned on every seed. <paramref name="measured"/> is the total on 23 December 2026 (M0LTE.OfdmFm#151).
    /// </summary>
    private protected static void Holds(List<UnlikeRun> runs, int measured, double? bandTopHz = null)
    {
        runs.Sum(r => r.OneToTwo.Delivered).Should().BeGreaterThanOrEqualTo(measured - Margin, "the eight-seed total");
        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(LeastPerSeed);
            if (bandTopHz is double top)
            {
                run.OneToTwo.BandTopHz.Should().Be(top);
            }
        }
    }

    // 5 percent of the eight-seed 312, and a floor under any one seed
    private const int Margin = 16;
    private const int LeastPerSeed = 30;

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
                    $"AUDIO {name} level {level} seed {seed} | delivered {d.Delivered}/{d.Offered} sent {d.Sent} | bursts {d.Bursts} lost {d.LostBursts} | last 20 mean {d.TailMeanRate():F2} from {d.TailLowRate:F2} to {d.TailHighRate:F2} kbit/s | band {d.LowEdgeHz:F0} to {d.BandTopHz:F0} Hz | back {run.TwoToOne.Delivered}/{run.TwoToOne.Offered}"));
                runs.Add(run);
            }

            Hostile.Say(string.Create(
                CultureInfo.InvariantCulture,
                $"AUDIOTOTAL {name} level {level} | delivered {runs.Sum(r => r.OneToTwo.Delivered)}/{runs.Sum(r => r.OneToTwo.Offered)} | lost bursts {runs.Sum(r => r.OneToTwo.LostBursts)}/{runs.Sum(r => r.OneToTwo.Bursts)} | mean rate {runs.Average(r => r.OneToTwo.TailMeanRate()):F2} kbit/s | back {runs.Sum(r => r.TwoToOne.Delivered)}/{runs.Sum(r => r.TwoToOne.Offered)}"));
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
}

public class ReceiveAudioBandLimitedFlatTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.Flat, bandLimited: true);
        Holds(table[Weak], measured: 299);
        Holds(table[Medium], measured: 291);
        Holds(table[Strong], measured: 310, bandTopHz: 8000);
    }
}

public class ReceiveAudioWideFlatTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.Flat, bandLimited: false);
        NothingHeard(table[Weak]);
        Holds(table[Medium], measured: 283);
        Holds(table[Strong], measured: 311, bandTopHz: 8000);
    }
}

public class ReceiveAudioBandLimitedHighPassTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.HighPass300, bandLimited: true);
        Holds(table[Weak], measured: 296);
        Holds(table[Medium], measured: 273);
        Holds(table[Strong], measured: 278, bandTopHz: 8000);
    }
}

public class ReceiveAudioWideHighPassTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.HighPass300, bandLimited: false);
        NothingHeard(table[Weak]);
        Holds(table[Medium], measured: 286);
        Holds(table[Strong], measured: 271, bandTopHz: 8000);
    }
}

public class ReceiveAudioBandLimitedReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: true);
        Holds(table[Weak], measured: 300);
        Holds(table[Medium], measured: 307, bandTopHz: 2000);
        Holds(table[Strong], measured: 304, bandTopHz: 2000);
    }
}

public class ReceiveAudioWideReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: false);
        NothingHeard(table[Weak]);

        // At the medium level with wide audio nothing is asserted: the link is partly stuck (19 to 26 of 39 a seed; 1 to 22 before the window fix, M0LTE.OfdmFm#152). The wide noise hides the second burst and the advice behind
        // it is renewed: the first-contact burst (format 192) decodes; station 2 has measured nothing above 1.5 kHz but recommends a format in the 8 kHz band; through Reading's transmit curve that burst is not even
        // detected, so station 2 counts no failure; and each of station 2's queries repeats the advice, which station 1 takes as fresh and clears its silence. See M0LTE.OfdmFm#139 (the optimistic first
        // estimate) and the pull request M0LTE.OfdmFm#166 (rule 4).
        Holds(table[Strong], measured: 303, bandTopHz: 2000);
    }
}
