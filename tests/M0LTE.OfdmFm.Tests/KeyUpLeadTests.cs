using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The key-up lead as the receiver sees it (packet-net/pdn-soundmodem#826, #890): the carrier's edge to the burst's first training symbol, per sender.
/// The edge is the radio's own indication when there is one, and the receiver's audio going quiet when there is not.
/// </summary>
public class KeyUpLeadTests
{
    private const long Second = 48000;

    /// <summary>The bench's open receivers: about -21 dBFS rms hiss, quieting to a low residual while a carrier is present.</summary>
    private static readonly OpenReceiverModel Open = new(0.092, 0.003, 9000);

    private static SenderKeyUp Only(SimRig rig)
    {
        SenderKeyUp lead = rig.Stations[1].KeyUpLeads.Should().ContainSingle("one sender was heard").Subject;
        lead.FromKey.Should().Be(SimRig.Address(1).Key);
        return lead;
    }

    [Fact]
    public void The_radios_indication_of_the_carrier_times_the_senders_lead()
    {
        // The radio reports a carrier 40 ms after the burst's audio reaches the receiver. The burst's own lead-in is 88 ms, so the sender had 48 ms of lead.
        var rig = new SimRig(2, seed: 3);
        rig.Nodes[1].CarrierDelaySamples = 1920;
        rig.Run(6);
        var trace = new List<string>();
        rig.Stations[1].TraceLevel = TraceLevel.Detail;
        rig.Stations[1].Trace += e => trace.Add(e.Text);

        rig.Send(1, 2, tag: 1, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(6);

        SenderKeyUp lead = Only(rig);
        lead.Measured.Should().Be(1);
        lead.Unmeasured.Should().Be(0);
        lead.MedianMilliseconds.Should().BeApproximately(48, 0.1);
        lead.MinimumMilliseconds.Should().Be(lead.MedianMilliseconds);
        lead.MaximumMilliseconds.Should().Be(lead.MedianMilliseconds);
        trace.Should().Contain(t => t.StartsWith("Key-up lead from ", StringComparison.Ordinal) && t.EndsWith(": 48 ms", StringComparison.Ordinal));
        Hostile.Say($"indication 40 ms late: lead {Hostile.F(lead.MedianMilliseconds)} ms");
    }

    [Fact]
    public void With_an_open_receiver_the_lead_is_the_bursts_own_lead_in()
    {
        // No radio indication: the receiver's audio going quiet is the edge, at the burst's key. Nothing removes any of the burst's audio, so the lead is its whole 88 ms lead-in.
        var rig = new SimRig(2, seed: 3, noise: 0.0);
        rig.Nodes[0].OpenReceiver = Open;
        rig.Nodes[1].OpenReceiver = Open;
        rig.Run(8);

        rig.Send(1, 2, tag: 2, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(8);

        SenderKeyUp lead = Only(rig);
        lead.Measured.Should().Be(1);
        lead.MedianMilliseconds.Should().BeInRange(82, 85, "the quieting is dated from the sample its run of quiet began, about 5 ms after the carrier arrived as the band is smoothed over a millisecond");
        Hostile.Say($"open receiver: lead {Hostile.F(lead.MedianMilliseconds)} ms");
    }

    [Fact]
    public void A_carrier_the_station_did_not_see_arrive_is_not_measured()
    {
        // Busy from before the first sample, and held: the station never saw this carrier's edge, so no burst in it can be timed.
        var rig = new SimRig(2, seed: 3);
        rig.Nodes[1].Station.SetExternalBusy(true);
        var trace = new List<string>();
        rig.Stations[1].TraceLevel = TraceLevel.Detail;
        rig.Stations[1].Trace += e => trace.Add(e.Text);

        rig.Run(6);
        rig.Send(1, 2, tag: 3, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(6);

        SenderKeyUp lead = Only(rig);
        lead.Measured.Should().Be(0);
        lead.Unmeasured.Should().Be(1);
        lead.MedianMilliseconds.Should().Be(0, "nothing was measured");
        trace.Should().Contain(t => t.StartsWith("Key-up lead from ", StringComparison.Ordinal) && t.EndsWith(": not measured", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_burst_from_one_sender_adds_to_its_distribution_and_a_burst_started_before_its_edge_is_measured_too()
    {
        var rig = new SimRig(2, seed: 3);
        rig.Nodes[1].CarrierDelaySamples = 0;
        rig.Run(6);

        rig.Send(1, 2, tag: 4, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(4);

        // 20 ms later than the audio: a lead 20 ms shorter.
        rig.Nodes[1].CarrierDelaySamples = 960;
        rig.Send(1, 2, tag: 5, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(4);

        // 20 ms after the first training symbol: the burst began before the receiver saw the carrier, so the lead is negative.
        rig.Nodes[1].CarrierDelaySamples = 5184;
        rig.Send(1, 2, tag: 6, length: 60).Should().Be(SendResult.Accepted);
        rig.Run(6);

        SenderKeyUp lead = Only(rig);
        lead.Measured.Should().Be(3);
        lead.MaximumMilliseconds.Should().BeApproximately(88, 0.1);
        lead.MedianMilliseconds.Should().BeApproximately(68, 0.1);
        lead.MinimumMilliseconds.Should().BeApproximately(-20, 0.1);
        Hostile.Say($"three leads: {Hostile.F(lead.MinimumMilliseconds)} to {Hostile.F(lead.MaximumMilliseconds)} ms, median {Hostile.F(lead.MedianMilliseconds)}");
    }

    [Fact]
    public void Only_the_latest_256_leads_are_kept_and_recording_more_allocates_nothing()
    {
        // packet-net/pdn-soundmodem#998: the leads were a list that grew by one entry per header for ever, on the audio thread.
        var station = new Station(1, new Random(1), runJobsInline: true);
        for (int i = 0; i < Station.KeyUpKept; i++)
        {
            station.RecordKeyUpLead(5, i * 48);
        }

        int next = Station.KeyUpKept;
        Action more = () =>
        {
            for (int i = 0; i < 300; i++)
            {
                station.RecordKeyUpLead(5, next++ * 48);
            }
        };
        AllocationMeasure.Minimum(more).Should().Be(0, "the ring is fixed once the sender is known");

        SenderKeyUp lead = station.KeyUpLeads.Should().ContainSingle().Subject;
        lead.Measured.Should().Be(next, "every lead is counted");
        lead.MaximumMilliseconds.Should().Be(next - 1);
        lead.MinimumMilliseconds.Should().Be(next - Station.KeyUpKept, "only the latest 256 are kept");
        lead.MedianMilliseconds.Should().Be(next - (Station.KeyUpKept / 2) - 0.5);
    }
}
