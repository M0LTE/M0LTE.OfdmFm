using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The station's part of the fallback that changes the opening (M0LTE.OfdmFm#152, point 3): each query that follows an unanswered one opens a step narrower, ending at the first-contact format.</summary>
public class OpeningFallbackStationTests
{
    private static void RunUntil(SimRig rig, Func<bool> done, double limit)
    {
        for (double t = 0; t < limit && !done(); t += 0.25)
        {
            rig.Run(0.25);
        }

        done().Should().BeTrue("the condition was met within the time allowed");
    }

    [Fact]
    public void Queries_That_Go_Unanswered_Open_Narrower_Each_Time_And_End_At_The_First_Contact_Format()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];

        // Settle both ways on a clean, wide path: A's data to B goes at a format that opens on the full band.
        rig.RunTo(6);
        rig.Send(2, 1, 10, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);
        rig.Send(1, 2, 11, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);

        // Nothing of B's reaches A from here: A's burst that asks for a report gets no answer, and nor do its queries.
        rig.Channel.Link(b, a).Gain = 0;
        int before = a.ModemSent.Count;
        rig.Send(1, 2, 12, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueriesSent >= 4, 60);

        StandardFormats.Describe(a.Transmitted[^1].Item2.Format!.Value).Opening.Should().Be(FormatOpening.Full, "a clean wide path is given a full-band format");
        int[] queries = a.ModemSent.Skip(before).Where(m => m.Kind == ModemSentKind.Report).Select(m => m.Format).Take(4).ToArray();
        queries.Length.Should().Be(4);
        StandardFormats.Describe(queries[0]).Opening.Should().Be(FormatOpening.Full, "the first query opens as the data did");
        StandardFormats.Describe(queries[1]).Opening.Should().Be(FormatOpening.UpTo3000Hz, "the second opens one step narrower");
        queries[2].Should().Be(StandardFormats.FirstContact, "the third is at the first-contact format");
        queries[3].Should().Be(StandardFormats.FirstContact, "and so is every one after it");
    }
}
