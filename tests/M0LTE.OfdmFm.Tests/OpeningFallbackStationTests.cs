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

    [Fact]
    public void A_First_Query_After_A_Quiet_Spell_Does_Not_Cost_A_Working_Link_Its_Opening()
    {
        // A uneven link: B's transmitter passes nothing above 3 kHz, A's is wide. A knows B on 3 kHz formats and B asks A for full-band ones.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        b.TransmitCurve = new AudioCurve((200, 0), (2900, 0), (3100, -40), (8000, -60));
        for (int i = 0; i < 12; i++)
        {
            rig.RunTo(6 + (6 * i));
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(3);
            rig.Send(2, 1, 200 + i, reportWanted: true).Should().Be(SendResult.Accepted);
        }

        rig.Run(6);
        StandardFormats.Describe(a.Transmitted[^1].Event.Format!.Value).Opening.Should().Be(FormatOpening.Full, "A's data to B opens on the full band and arrives");

        // Six quiet minutes: A's report from B ages, and A falls back towards its own estimate, which is of the narrow direction. Then one answer is lost.
        rig.Run(360);
        int before = a.ModemSent.Count;
        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 300, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueriesSent > 0 && a.ModemSent.Skip(before).Any(m => m.Kind == ModemSentKind.Report), 60);
        rig.Channel.Link(b, a).Gain = 1;
        rig.Run(3);

        int query = a.ModemSent.Skip(before).First(m => m.Kind == ModemSentKind.Report).Format;
        StandardFormats.Describe(query).Opening.Should().Be(FormatOpening.UpTo3000Hz, "this is the case meant: a first query a step narrower than B asked for");
        rig.Stations[1].Adaptation.TryGetNeighbour(1, out LinkNeighbour? view).Should().BeTrue();
        view!.OpeningsLeftOut.Should().Be(0, "one lost answer says nothing about an opening that was arriving");
    }
}
