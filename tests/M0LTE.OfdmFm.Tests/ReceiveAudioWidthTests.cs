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
    private protected static void Holds(List<UnlikeRun> runs, int measured, (double From, double To)? bandTopHz = null)
    {
        runs.Sum(r => r.OneToTwo.Delivered).Should().BeGreaterThanOrEqualTo(measured - Margin, "the eight-seed total");
        foreach (UnlikeRun run in runs)
        {
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(LeastPerSeed);
            if (bandTopHz is var (from, to))
            {
                run.OneToTwo.BandTopHz.Should().BeInRange(from, to);
            }
        }
    }

    // 5 percent of the eight-seed 312, and a floor under any one seed
    private const int Margin = 16;
    private const int LeastPerSeed = 30;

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
        Holds(table[Strong], measured: 310, bandTopHz: (8000, 8000));
    }
}

public class ReceiveAudioWideFlatTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.Flat, bandLimited: false);
        // 24 December 2026, M0LTE.OfdmFm#158 (the burst search through each opening's band): was nothing heard either way on any seed. The noise above the opening's band no longer hides a burst.
        Holds(table[Weak], measured: 297);
        Holds(table[Medium], measured: 283);
        Holds(table[Strong], measured: 311, bandTopHz: (8000, 8000));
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
        Holds(table[Strong], measured: 278, bandTopHz: (8000, 8000));
    }
}

public class ReceiveAudioWideHighPassTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.HighPass300, bandLimited: false);
        // 24 December 2026, M0LTE.OfdmFm#158 (the burst search through each opening's band): was nothing heard either way on any seed. The noise above the opening's band no longer hides a burst.
        Holds(table[Weak], measured: 298);
        Holds(table[Medium], measured: 286);
        Holds(table[Strong], measured: 271, bandTopHz: (8000, 8000));
    }
}

public class ReceiveAudioBandLimitedReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: true);
        Holds(table[Weak], measured: 300);
        // 25 December 2026, M0LTE.OfdmFm#158, all 2048 formats and the probe: the path is held to 2.5 kHz (was 2; there was no top between 2 and 3), a filter that is 7 dB down there. Delivered of 312 and rate:
        // medium 312 at 5.6 kbit/s (was 310 at 5.7), strong 309 at 19.5 (was 304 at 14.4).
        Holds(table[Medium], measured: 312, bandTopHz: (2500, 2750));
        Holds(table[Strong], measured: 309, bandTopHz: (2500, 2750));
    }
}

public class ReceiveAudioWideReadingTests : ReceiveAudioWidthBase
{
    [Fact]
    public void Table_By_Level()
    {
        Dictionary<double, List<UnlikeRun>> table = Table(TransmitterCase.ReadingCurve, bandLimited: false);
        // 24 December 2026, M0LTE.OfdmFm#158 (the burst search through each opening's band): was nothing heard either way on any seed. The noise above the opening's band no longer hides a burst.
        Holds(table[Weak], measured: 298);

        // The same day, the medium level: was not asserted, as the link was partly stuck (183 of 312; the wide noise hid the bursts behind the advice, M0LTE.OfdmFm#166 rule 4). The bursts are found now.
        // 25 December 2026, M0LTE.OfdmFm#158: 2.5 kHz for the reason given above, and 2.75 on one medium seed. Medium 311 at 5.6 kbit/s (was 312 at 5.7), strong 309 at 19.5 (was 304 at 14.4).
        Holds(table[Medium], measured: 311, bandTopHz: (2500, 2750));
        Holds(table[Strong], measured: 309, bandTopHz: (2500, 2750));
    }
}
