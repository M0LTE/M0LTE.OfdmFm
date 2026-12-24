using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// What giving up an opening is for, and what it must not do, in the simulator (M0LTE.OfdmFm#152, point 3; #166). A wall at one transmitter can hide the full-band opening. If it was there from the
/// start, the far end recommends a full-band format from the first-contact burst alone and never finds it; if it appears later, nothing more is found from that station. Either way nothing fails, no
/// failure rule acts, and the walled direction is dead. An outage looks the same from the receiving end while it lasts, and must cost nothing once it is over.
/// Gated behind SM_MASK_GATE=1.
/// </summary>
public class OpeningFallbackSimTests
{
    private static OutageBench.Way[][] Seeds(string name)
    {
        var ways = new OutageBench.Way[8][];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => ways[i] = OutageBench.One(OutageBench.Named(name), i + 1).Ways);
        return ways;
    }

    // 0.004 rms of the simulator's noise puts a carrier at 1 kHz of a full-band burst at full drive at 60.36 dB: this is 7 dB, the middle of the levels, 6 to 9 dB, at which every seed sticks without
    // the fallback. The test was first written at 5 dB, where they stuck on the short curve filter that #167 replaced (24 December 2026).
    private static readonly double Level7 = 0.004 * Math.Pow(10, (60.36 - 7.0) / 20);

    [Fact]
    public void A_Wall_That_Hides_The_Full_Band_Opening_From_The_Start_Does_Not_Stick_The_Link_On_Any_Seed()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of four minutes of steady traffic");
        ReadingCurveGainAt1kHzDb().Should().BeGreaterThan(-6, "the curve filter must hold its passband (M0LTE.OfdmFm#151), or this is a 30 dB weaker path and not the case meant");
        var runs = new UnlikeRun[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            runs[i] = UnlikeRadioCase.Run(UnlikeCase.Control, i + 1, noise: Level7, configure: rig => rig.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve));
        foreach (UnlikeRun run in runs)
        {
            UnlikeDirection walled = run.OneToTwo;
            Hostile.Say($"wall from the start, level 7, seed {run.Seed}: 1->2 {walled}");
            Hostile.Say($"wall from the start, level 7, seed {run.Seed}: 2->1 {run.TwoToOne}");
            walled.Offered.Should().Be(39);

            // 24 December 2026: the floors here and below are the least the eight seeds deliver, with nothing to spare, since a run repeats exactly. The other direction delivers all 39 while the
            // link is stuck, so its floor is a price of the fallback, not a fix.
            walled.Delivered.Should().BeGreaterThanOrEqualTo(24, "seed {0}: the walled direction carries its traffic once the queries have run their course, about a minute in (stuck, it delivered 1 of 39)", run.Seed);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(26, "seed {0}: and so does the other, whose datagrams wait while its queries go unanswered", run.Seed);
            int[] formats = walled.Formats.Split(',').Select(int.Parse).ToArray();
            formats.TakeLast(10).Should().AllSatisfy(f => StandardFormats.Describe(f).Opening.Should().NotBe(FormatOpening.Full, "seed {0}: the link ends on formats whose opening gets through the wall", run.Seed));
        }
    }

    [Fact]
    public void A_Wall_That_Appears_On_A_Working_Link_Costs_A_Few_Minutes_And_Not_The_Direction()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of a quarter of an hour");
        ReadingCurveGainAt1kHzDb().Should().BeGreaterThan(-6, "the curve filter must hold its passband (M0LTE.OfdmFm#151), or this is a 30 dB weaker path and not the case meant");
        OutageBench.Way[][] seeds = Seeds("wall-5");
        for (int i = 0; i < seeds.Length; i++)
        {
            OutageBench.Way walled = seeds[i][0];
            Hostile.Say($"wall appears, level 5, seed {i + 1}: 1->2 {walled.Delivered} of {walled.Offered}, 2->1 {seeds[i][1].Delivered} of {seeds[i][1].Offered}");
            walled.Offered.Should().Be(149);

            // without the fallback the walled direction is dead until the record is forgotten ten minutes later: 40 to 70 delivered
            // 24 December 2026, later: 117, was 126. An ask that goes unfound now counts only once they have been heard again, so that a second outage cannot bar a good link (the gap test below); a real
            // wall takes one more round of queries to show itself, about 78 s.
            // 24 December 2026, with the burst search through each opening's band (M0LTE.OfdmFm#174): 148, was 117. The bursts are found again through the wall, so the walled direction hardly stops (1191 of 1192 over the
            // eight seeds, was 1010). The other direction, which now shares the channel with it all the way, delivers 141 to 147 (143 to 148 before; 1153 of 1200 over the eight, was 1169).
            walled.Delivered.Should().BeGreaterThanOrEqualTo(148, "seed {0}: the walled direction carries on at an opening that gets through", i + 1);
            seeds[i][1].Delivered.Should().BeGreaterThanOrEqualTo(141, "seed {0}: and so does the other", i + 1);
            walled.Formats.TakeLast(10).Should().AllSatisfy(f => StandardFormats.Describe(f).Opening.Should().NotBe(FormatOpening.Full, "seed {0}: the link ends on formats whose opening gets through the wall", i + 1));
        }
    }

    [Fact]
    public void An_Outage_On_A_Good_Link_Costs_Nothing_Once_It_Is_Over()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of a quarter of an hour");
        OutageBench.Way[][] seeds = Seeds("both-200");
        for (int i = 0; i < seeds.Length; i++)
        {
            foreach (OutageBench.Way way in seeds[i])
            {
                way.Back.Should().BeInRange(0, 20, "seed {0}: back at its old rate with its first bursts", i + 1);
                way.Slower.Should().Be(0, "seed {0}: nothing goes at a lower rate first", i + 1);
                way.Delivered.Should().Be(way.Offered, "seed {0}", i + 1);
            }
        }
    }

    [Fact]
    public void A_Wall_That_Appears_Under_One_Way_Traffic_Does_Not_Kill_It()
    {
        // The receiver has nothing to send, so it never queries: only the sender's narrowed queries say that something is wrong. Ignored, not one datagram arrived in the quarter of an hour.
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of a quarter of an hour");
        ReadingCurveGainAt1kHzDb().Should().BeGreaterThan(-6, "the curve filter must hold its passband (M0LTE.OfdmFm#151), or this is a 30 dB weaker path and not the case meant");
        OutageBench.Way[][] seeds = Seeds("wall-5-onesided");
        for (int i = 0; i < seeds.Length; i++)
        {
            // 24 December 2026: the least the eight seeds deliver
            seeds[i][0].Offered.Should().Be(149);
            seeds[i][0].Delivered.Should().BeGreaterThanOrEqualTo(114, "seed {0}", i + 1);
        }
    }

    [Fact]
    public void An_Outage_That_Returns_For_Ten_Seconds_And_Goes_Again_Does_Not_Hold_A_Good_Link_Slow()
    {
        // Gone 200 s, back 10 s, gone 90 s. The wide opening is asked for again in the ten seconds, and the ask may be lost: counted as unfound, it held one direction slow for ten minutes on six seeds.
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of a quarter of an hour");
        OutageBench.Way[][] seeds = Seeds("gap10");
        for (int i = 0; i < seeds.Length; i++)
        {
            foreach (OutageBench.Way way in seeds[i])
            {
                // about a minute, as without the fallback: the query cycle, not the opening, sets it
                way.Back.Should().BeInRange(0, 62, "seed {0}", i + 1);
                way.Slower.Should().BeLessThanOrEqualTo(2, "seed {0}", i + 1);
                way.Delivered.Should().Be(way.Offered, "seed {0}", i + 1);
            }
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
