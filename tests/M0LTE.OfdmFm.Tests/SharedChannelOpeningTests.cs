using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/pdn-soundmodem#991 review, finding 3: a payload-band opening is used only while every station heard in the last
/// ten minutes has the capability bit. An older third station cannot read such a header (it checks under the older opening and
/// fails), so it cannot tell how long the burst is and may start sending over the end of it.
/// </summary>
public class SharedChannelOpeningTests
{
    [Fact]
    public void New_openings_stop_when_an_older_station_is_heard()
    {
        var rig = new SimRig(3, seed: 1);
        rig.Nodes[0].ReceiveLowPassHz = 2200; // A hears B's path cut at 2 kHz and keeps that band
        rig.Nodes[1].ReceiveLowPassHz = 2200; // B learns the path from A as 2 kHz and recommends a 2 kHz format
        rig.Stations[0].Adaptation.NoteBandForTest(2, 5, 0); // A has measured B's path cut at 2 kHz, so A sends the 2 kHz opening
        rig.Stations[2].PayloadBandOpeningUnadvertised = true; // C is a station built before the capability

        var seen = new List<(double At, FormatOpening Opening)>();
        rig.Stations[1].CandidateJudged = (index, opening, read, at) =>
        {
            if (read)
            {
                seen.Add((at / 48000.0, opening));
            }
        };

        int tag = 0;
        Exchange(rig, ref tag, 6, 2); // A hears B's capability word
        rig.RunTo(22);
        rig.Stations[0].Send(SimRig.Datagram(++tag, 30), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3,
            new HostTag(tag), format: 180).Should().Be(SendResult.Accepted);
        rig.RunTo(26);
        Exchange(rig, ref tag, 26, 2);

        seen.Should().Contain(s => s.Opening == FormatOpening.UpTo2000Hz,
            "with only capable stations heard, A uses B's payload-band opening");
        int before = seen.Count;

        // C is heard by A: an older station, sending to A with its capability word (which lacks bit 2).
        rig.RunTo(45);
        rig.Send(3, 1, ++tag, reportWanted: true);
        rig.RunTo(52);
        Exchange(rig, ref tag, 55, 4);

        rig.Stations[0].Adaptation.TryGetNeighbour(3, out LinkNeighbour? c).Should().BeTrue("A heard C");
        c!.LastHeard.Should().NotBeNull("C is a station heard in the last ten minutes");
        (c.Capability.GetValueOrDefault() & CapabilityFlags.PayloadBandOpening).Should().Be(0, "C is an older station");

        seen.Skip(before).Should().NotContain(s => OpeningShapes.IsPayloadBand(s.Opening),
            "an older third station has been heard, so A and B keep the older opening");
    }

    [Fact]
    public void The_trace_names_the_opening_sent_the_opening_read_and_the_capability_bit()
    {
        var rig = new SimRig(2, seed: 1);
        var cliff = new AudioCurve((200, 0), (2500, 0), (2600, -3), (2800, -40), (8000, -60));
        rig.Nodes[0].TransmitCurve = cliff;
        rig.Nodes[1].TransmitCurve = cliff;
        var tap = new TraceTap(rig.Stations[0], TraceLevel.Detail);

        int tag = 0;
        Exchange(rig, ref tag, 6, 6);

        tap.Texts.Should().Contain(t => t.StartsWith("Sent ", StringComparison.Ordinal) && t.Contains(", opening up to ", StringComparison.Ordinal),
            "a burst sent on a payload-band opening names it");
        tap.Texts.Should().Contain(t => t.StartsWith("Header read on the opening up to ", StringComparison.Ordinal),
            "a header read on a payload-band opening names it");
        tap.Texts.Should().Contain(t => t.StartsWith("S2 has capability word ", StringComparison.Ordinal) && t.Contains("payload-band opening", StringComparison.Ordinal),
            "a neighbour's capability word says whether it has the bit");
    }

    [Fact]
    public void A_third_station_without_the_bit_stops_the_new_openings_for_ten_minutes()
    {
        var link = new LinkAdaptation { Number = 1 };
        double[] quality = [.. Enumerable.Repeat(1.0, StandardFormats.FullBandCarriers)];
        int format = (5 * StandardFormats.Rungs) + 15;

        link.HeardData(2, 1, format, true, quality, 10.0, capability: CapabilityFlags.MeasuresSoundings | CapabilityFlags.PayloadBandOpening);
        link.PayloadBandUsable(2, 10.0).Should().BeTrue("the neighbour has the bit and no other station has been heard");

        link.HeardData(3, 1, format, true, quality, 20.0, capability: CapabilityFlags.MeasuresSoundings);
        link.PayloadBandUsable(2, 20.0).Should().BeFalse("a station heard in the last ten minutes does not have the bit");
        link.PayloadBandUsable(2, 620.0).Should().BeFalse("C was heard within the last ten minutes");
        link.PayloadBandUsable(2, 621.0).Should().BeTrue("C has not been heard for ten minutes");
    }

    private static void Exchange(SimRig rig, ref int tag, double from, int rounds)
    {
        rig.RunTo(from);
        for (int round = 0; round < rounds; round++)
        {
            rig.RunTo(from + 3 + (round * 6));
            rig.Send(1, 2, ++tag, reportWanted: true);
            rig.RunTo(from + 6 + (round * 6));
            rig.Send(2, 1, ++tag, reportWanted: true);
        }

        rig.RunTo(from + (rounds * 6) + 4);
    }
}
