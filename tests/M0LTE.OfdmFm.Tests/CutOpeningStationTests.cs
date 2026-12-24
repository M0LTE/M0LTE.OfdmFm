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
        run.TwoToOne.LostBursts.Should().BeLessThanOrEqualTo(1, "only a burst sent before the far end had heard this station, and so before it could say anything, is lost");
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
    public void A_Lengthening_That_Does_Not_Help_Is_Undone_And_Not_Tried_Again()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;

        station.TakeLeadFigure(2, -2880, 1);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples + 2880 + Station.LeadMarginSamples, "60 ms was missing: the lead-in covers it and the margin");

        // The far end still measures as much missing on the bursts sent at the longer lead-in: it is not this station's key-up.
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 2);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples, "the lengthening did not help and is undone");

        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 3);
        nb.LeadSamples.Should().Be(BurstRenderer.DefaultLeadSamples, "and such a figure from that station is not acted on again");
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
    public void A_Cut_Long_After_A_Lengthening_Is_A_New_One()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        LinkNeighbour nb = station.Adaptation.NeighbourAt(2, 0);
        nb.LeadBurstsSent = Station.LeadWindow;
        station.TakeLeadFigure(2, -2880, 1);
        int first = nb.LeadSamples;

        nb.LeadBurstsSent = Station.LeadCureBursts + 1;
        station.TakeLeadFigure(2, -2880, 600);
        nb.LeadSamples.Should().Be(first + 2880 + Station.LeadMarginSamples, "a figure that comes long after the lengthening is about a new key-up, not about whether the lengthening helped");
    }
}
