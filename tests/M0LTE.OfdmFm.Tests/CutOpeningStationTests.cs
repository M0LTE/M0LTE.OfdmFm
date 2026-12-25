using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A station whose transmitter is slow to key, and the station that hears it (M0LTE.OfdmFm#133): the hearer says how much of the start was missing, in the Lead item, and recommends only
/// what the cut leaves readable; the slow station lengthens its lead-in and the link goes to the rate the path carries. Twenty-four seeds of the two cases are the gated tier's and the
/// pull request's tables; this is one short run.
/// </summary>
public class CutOpeningStationTests
{
    [Fact]
    public void A_Station_That_Loses_Its_First_150_ms_Is_Told_And_Loses_Only_What_It_Sent_Before_It_Was_Heard()
    {
        UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.LostFirst150ms, 1, trafficSeconds: 72);

        run.CutOpeningsOne.Should().BeGreaterThanOrEqualTo(3, "the far end read bursts whose start was missing");
        run.LeadTwoMs.Should().BeInRange(164, 176, "88 ms of lead-in, the 62 ms that was missing as the far end measured it, and the 20 ms margin");
        run.LeadOneMs.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "the other end's bursts arrive whole");
        // 25 December 2026, M0LTE.OfdmFm#158: was 1. The first burst carries a probe and is a quarter of a second longer, and so is the wait for its answer. In this run the other station's next burst now
        // falls inside that wait, which counts as hearing from it, so the query that used to go before the second burst does not, and the second burst goes at the same opening as the first.
        run.TwoToOne.LostBursts.Should().BeLessThanOrEqualTo(2, "only bursts sent before the far end had heard this station, and so before it could say anything, are lost");
        run.TwoToOne.TailHighRate.Should().Be(StandardFormats.Rate(FirstList.Old(31)));
        StandardFormats.Describe(int.Parse(run.TwoToOne.Formats.Split(',')[^1], System.Globalization.CultureInfo.InvariantCulture)).Opening.Should().Be(FormatOpening.Full, "it ends on the full band");
        run.OneToTwo.LostBursts.Should().Be(0);
    }

    [Fact]
    public void With_Traffic_One_Way_Only_The_Figure_Goes_In_Place_Of_A_Report_Once()
    {
        // The station that hears the cut bursts has nothing of its own to send, so no data burst of its own carries the Lead item: the report it is asked for goes as a data burst with no datagrams.
        UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.LostFirst150ms, 1, trafficSeconds: 120, onlyFrom: 2);

        run.Notices.Should().Be(1, "one burst carries the figure, and once the far end's bursts arrive whole there is nothing more to say");
        run.LeadItems.Should().Be(1);
        run.LeadTwoMs.Should().BeInRange(164, 176);
        run.TwoToOne.LostBursts.Should().Be(0, "the first burst goes at first contact's long opening, which survives the cut, and nothing shorter is recommended until the lead-in has grown");
        run.TwoToOne.TailHighRate.Should().Be(StandardFormats.Rate(FirstList.Old(31)));
        run.TwoToOne.Delivered.Should().Be(run.TwoToOne.Offered);
    }

    [Fact]
    public void A_Lengthening_That_Does_Not_Help_Is_Undone_And_Such_Figures_Are_Left_Alone_For_Ten_Minutes()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;

        station.TakeLeadFigure(2, -2880, 1);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples + 2880 + Station.LeadMarginSamples, "60 ms was missing: the lead-in covers it and the margin");

        // The far end still measures as much missing, however long after: the lengthening took away none of it, so it is not this station's key-up.
        nb.LeadBurstsSent = 200;
        station.TakeLeadFigure(2, -2880, 500);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples, "the lengthening did not help and is undone");

        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 501);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples, "and such a figure from that station is left alone");

        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 500 + Station.LeadCutBarSeconds + 1);
        nb.LeadSamples.Should().BeGreaterThan(BurstRenderer.DefaultLeadSamples, "for ten minutes, not for good");
    }

    [Fact]
    public void A_Lengthening_At_The_Longest_Lead_In_Is_Undone_Too_If_It_Did_Not_Help()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -12000, 1);
        nb.LeadSamples.Should().Be(Station.LeadMaxSamples);

        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -12000, 2);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples, "212 ms more lead-in and as much still missing");
    }

    [Fact]
    public void A_Key_Up_Longer_Than_The_Longest_Lead_In_Keeps_What_Helped()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -12000, 1);
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -12000 + (Station.LeadMaxSamples - BurstRenderer.DefaultLeadSamples), 2);
        nb.LeadSamples.Should().Be(Station.LeadMaxSamples, "the start is short by 212 ms less than it was: the lead-in is what it needed, and there is no more to give");
    }

    [Fact]
    public void A_Lengthening_That_Mostly_Helped_Is_Kept_And_Finished()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 1);
        int first = nb.LeadSamples;

        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -960, 2);
        nb.LeadSamples.Should().Be(first + 960 + Station.LeadMarginSamples, "20 ms is still missing, a third of what was: the key-up was a little longer than first measured");
    }

    [Fact]
    public void A_Slow_Key_Up_With_Traffic_Both_Ways_Keeps_Its_Lead_In_Past_Five_Minutes() => LeadInLasts(seed: 1, seconds: 420, marks: [300]);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_Slow_Key_Up_With_Traffic_Both_Ways_Keeps_Its_Lead_In_For_Fifteen_Minutes(int seed)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: fifteen minutes of traffic both ways with one station losing its first 150 ms, four seeds");
        LeadInLasts(seed, seconds: 900, marks: [300, 600]);
    }

    // Until 25 December 2026 the shorter lead-in was tried again on a query five minutes after a lengthening, any burst from the far end was taken for its answer, and the lead-in went back to
    // 88 ms at about 340 s on four seeds of four, with bursts lost until it had grown again.
    private static void LeadInLasts(int seed, double seconds, double[] marks)
    {
        SimRig? rig = null;
        var leads = new List<(double At, double Ms)>();
        UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.LostFirst150ms, seed, trafficSeconds: seconds, configure: r => rig = r, tick: (r, at) => leads.Add((at, r.Stations[1].LeadFor(1) / 48.0)));

        // By a minute in the far end has said how much was missing and the lead-in covers it.
        leads.Where(l => l.At >= 60).Should().OnlyContain(l => l.Ms >= 164 && l.Ms <= 176, "the lead-in covers the key-up from the first minute to the end");
        run.LeadTwoMs.Should().BeInRange(164, 176);
        run.Lengthened.Should().Be(1, "once is enough");
        run.Shortened.Should().Be(0);

        List<(double At, int Format)> bursts = [.. rig!.Nodes[1].Transmitted.GroupBy(t => t.Clock).OrderBy(g => g.Key).Select(g => (g.Key / 48000.0, g.First().Event.Format!.Value))];
        int[] lost = run.TwoToOne.LostIndices.Length == 0 ? [] : [.. run.TwoToOne.LostIndices.Split(',').Select(i => int.Parse(i, System.Globalization.CultureInfo.InvariantCulture))];
        lost.Should().OnlyContain(i => bursts[i].At < 60, "only bursts sent before the lead-in had grown are lost");
        foreach (double mark in marks)
        {
            List<(double At, int Format)> after = [.. bursts.Where(b => b.At >= mark && b.At < mark + 120)];
            after.Should().HaveCountGreaterThan(10);
            after.Should().OnlyContain(b => b.Format == FirstList.Old(31), "the link stays at the top rate after {0} s", mark);
        }

        run.OneToTwo.LostBursts.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void A_Cut_That_Persists_Is_Told_Again_Until_It_Is_Acted_On()
    {
        // For its first 200 s the slow station leaves such figures alone, as it does for ten minutes after one that did not help. The figure goes twice in that time and is not acted on; if it
        // then never went again, the link would sit at the slow formats for good.
        double before = 0;
        UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.LostFirst150ms, 1, trafficSeconds: 330, tick: (rig, at) =>
        {
            rig.Stations[1].Adaptation.NeighbourAt(1, at).LeadCutBarredUntil = 200;
            if (at < 200)
            {
                before = rig.Stations[1].LeadFor(1) / 48.0;
            }
        });

        before.Should().Be(BurstRenderer.DefaultLeadSamples / 48.0, "nothing was acted on in the first 200 s");
        run.LeadItems.Should().BeInRange(3, 6, "twice, then once a minute at most until the lead-in grows");
        run.LeadTwoMs.Should().BeInRange(164, 176);
        run.TwoToOne.TailHighRate.Should().Be(StandardFormats.Rate(FirstList.Old(31)));
    }
}
