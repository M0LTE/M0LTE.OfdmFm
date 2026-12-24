using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The stuck link of M0LTE.OfdmFm#152, point 3, in the simulator: a wall at one transmitter (the Reading curve), wide receive audio, a medium signal. Before the fallback that changes the opening,
/// every one of the eight seeds delivered one datagram of 39 in the walled direction (six of eight before the receive window of #168): the far end recommended a 4 kHz format from the first-contact burst alone, never found its full-band opening through
/// the wall, and said so to nobody. Gated behind SM_MASK_GATE=1. It needs the curve filter fixes of #151 and fails, not skips, without them: until #167 lands they are borrowed behind SM_CURVE_NORM_1K=1.
/// </summary>
public class OpeningFallbackSimTests
{
    // 0.004 rms of the simulator's noise puts a carrier at 1 kHz of a full-band burst at full drive at 60.36 dB: this is 5 dB.
    private static readonly double Level5 = 0.004 * Math.Pow(10, (60.36 - 5.0) / 20);

    [Fact]
    public void A_Wall_That_Hides_The_Full_Band_Opening_No_Longer_Sticks_The_Link_On_Any_Seed()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of four minutes of steady traffic");
        ReadingCurveGainAt1kHzDb().Should().BeGreaterThan(-6, "the curve filter must hold its passband (M0LTE.OfdmFm#151), or this is a 30 dB weaker path and not the case meant: until #167 lands, set SM_CURVE_NORM_1K=1");
        var runs = new UnlikeRun[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            runs[i] = UnlikeRadioCase.Run(UnlikeCase.Control, i + 1, noise: Level5, configure: rig => rig.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve));
        foreach (UnlikeRun run in runs)
        {
            UnlikeDirection walled = run.OneToTwo;
            Hostile.Say($"wall at the transmitter, wide receive audio, level 5, seed {run.Seed}: 1->2 {walled}");
            Hostile.Say($"wall at the transmitter, wide receive audio, level 5, seed {run.Seed}: 2->1 {run.TwoToOne}");
            walled.Offered.Should().Be(39);

            // 24 December 2026: each floor is the least the eight seeds deliver, with nothing to spare, since a run repeats exactly. The other direction delivered all 39 while the link was stuck, so its
            // floor (first written as 28, a guess made before the test had run) is a price of the fallback, not a fix. Both were set on the borrowed filter: set them again when #167 lands.
            walled.Delivered.Should().BeGreaterThanOrEqualTo(27, "seed {0}: the walled direction carries its traffic once the queries have run their course, about a minute in (stuck, it delivered 1 of 39)", run.Seed);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(23, "seed {0}: and so does the other, whose datagrams wait while its queries go unanswered", run.Seed);
            int[] formats = walled.Formats.Split(',').Select(int.Parse).ToArray();
            formats.TakeLast(10).Should().AllSatisfy(f => StandardFormats.Describe(f).Opening.Should().NotBe(FormatOpening.Full, "seed {0}: the link ends on formats whose opening gets through the wall", run.Seed));
        }
    }

    // what the filter does to a 1 kHz tone once it has settled
    private static double ReadingCurveGainAt1kHzDb()
    {
        float[] tone = [.. Enumerable.Range(0, 9600).Select(i => (float)Math.Sin(2 * Math.PI * 1000.0 * i / 48000))];
        UnlikeRadioCase.ReadingCurve.Build().Process(tone);
        return 10 * Math.Log10(tone.Skip(4800).Average(v => (double)v * v) / 0.5);
    }
}
