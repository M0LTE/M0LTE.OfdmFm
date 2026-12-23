using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The station's part of the fallback that changes the opening (M0LTE.OfdmFm#152, point 3): the last query before the station gives up asking opens a step narrower.</summary>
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
    public void The_Last_Query_Before_Giving_Up_Opens_A_Step_Narrower()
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
        RunUntil(rig, () => rig.Stations[0].QueriesSent >= 6, 150);

        StandardFormats.Describe(a.Transmitted[^1].Item2.Format!.Value).Opening.Should().Be(FormatOpening.Full, "a clean wide path is given a full-band format");
        int[] queries = a.ModemSent.Skip(before).Where(m => m.Kind == ModemSentKind.Report).Select(m => m.Format).Take(6).ToArray();
        queries.Length.Should().Be(6);
        for (int i = 0; i < 5; i++)
        {
            StandardFormats.Describe(queries[i]).Opening.Should().Be(FormatOpening.Full, "the first five queries open as the data did");
        }

        StandardFormats.Describe(queries[5]).Opening.Should().Be(FormatOpening.UpTo3000Hz, "the last opens one step narrower");
    }
}
