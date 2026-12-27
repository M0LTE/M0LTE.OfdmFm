using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The link-tuneables facts in <see cref="LinkStateEvent"/> (packet-net/pdn-soundmodem#1012, #1013 and #1014): the bytes one burst carries within the airtime ceiling, the reply waits built from the station's fixed constants,
/// and the path state. By construction: a burst filled with frames carries the number the burst room predicts at every standard format, a first-slot reply starts inside the typical wait with and without a carrier indication,
/// and every path-state transition is built from the query tests' own cases.
/// </summary>
public class LinkStateTuneablesTests
{
    private const double Rate = 48000;

    private static LinkAddress S(int n) => SimRig.Address(n);

    private static void RunUntil(SimRig rig, Func<bool> done, double limit = 40)
    {
        for (double t = 0; t < limit && !done(); t += 0.1)
        {
            rig.Run(0.1);
        }

        done().Should().BeTrue("the condition was met within the time allowed");
    }

    private static LinkStateEvent StateFor(SimRig rig, int station, int address) =>
        rig.Stations[station - 1].Snapshot().Single(s => s.Address == S(address));

    [Fact]
    public void A_real_burst_carries_exactly_the_frames_the_burst_room_predicts_at_every_standard_format()
    {
        // Frames are ten bytes here, so each takes its own two-byte length. The burst room leaves out the block for one From run, and every 255 datagrams from one address starts another run of six bytes, which the prediction counts.
        const int frameBytes = 10;
        foreach (bool located in new[] { true, false })
        {
            foreach (bool extras in located ? new[] { false, true } : new[] { false })
            {
                // Each format has a station of its own, so they run side by side: in turn they took longer than the rest of the suite.
                bool withExtras = extras;
                bool isLocated = located;
                Parallel.For(0, StandardFormats.Count, format =>
                {
                    var station = new Station(1, 0xC0DE0001u, new Random(1), runJobsInline: true) { IdentificationSuspended = true };
                    station.WithIdentity("M0TST");
                    if (isLocated)
                    {
                        station.Locate(S(2), 2);
                    }

                    if (withExtras)
                    {
                        // The cap, wide enough for every format named here, makes the Transmit item due, and the owed Calibration and Tune items join it. The packer must drop them rather than carry fewer frames.
                        station.OccupiedBandwidthKhz = 20;
                        station.OweCalibrationForTest(2);
                        station.DriveEnabled = true;
                        station.TellNeighbourDeviationForTest(2, 5.2);
                        station.NoteCapabilityForTest(2, CalibrationCodec.FeatureTuning);
                    }

                    var layer = new FakeAudioLayer(station);
                    var sent = new List<TransmittedEvent>();
                    station.Transmitted += sent.Add;
                    station.Send(SimRig.Datagram(1, frameBytes), S(2), S(1), LinkProtocol.NoLayer3, new HostTag(1), format: format).Should().Be(SendResult.Accepted);
                    int room = Station.BurstRoomFor(format, located, withFor: !located);
                    int predicted = FrameCount(room, frameBytes + 2);
                    if (predicted == 0 && !FirstList.Has(format))
                    {
                        // A slow format on a tone set narrower than the first list had (fewer than 34 tones) has no room for a frame within the burst ceiling.
                        // No station chooses such a format, and the host is told what fits (BurstRoomFor) before it sends.
                        StandardFormats.Describe(format).Carriers.Should().BeLessThan(34);
                        return;
                    }

                    predicted.Should().BeGreaterThan(0, $"format {format}, located {located}, extras {extras}: at least one frame fits");
                    for (int i = 1; i <= predicted; i++)
                    {
                        station.Send(SimRig.Datagram(100 + i, frameBytes), S(2), S(1), LinkProtocol.NoLayer3, new HostTag(100 + i), format: format).Should().Be(SendResult.Accepted);
                    }

                    layer.PlayEveryRequest(0);
                    for (int i = 0; i < 400 && sent.Count < predicted; i++)
                    {
                        layer.Run(station.SampleCount + 4800);
                    }

                    var first = sent.GroupBy(e => e.Burst).OrderBy(g => g.Key).First();
                    first.Count().Should().Be(predicted, $"format {format}, located {located}, extras {extras}: the first burst carries exactly the room's frames, and one more was queued");
                });
            }
        }
    }

    /// <summary>The most frames of <paramref name="perFrame"/> bytes (length included) that fit the room, counting the extra From run the packer starts after every 255 datagrams.</summary>
    private static int FrameCount(int room, int perFrame)
    {
        int frames = room / perFrame;
        while (frames > 0 && (frames * perFrame) + (((frames + 254) / 255) - 1) * PayloadCodec.RunBytes > room)
        {
            frames--;
        }

        return frames;
    }

    [Fact]
    public void The_event_gives_the_burst_room_reply_waits_and_path_state_for_a_located_address_and_the_wider_burst_for_one_not_located()
    {
        var rig = new SimRig(2);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);

        LinkStateEvent located = StateFor(rig, 1, 2);
        located.Located.Should().BeTrue();
        located.Format.Should().NotBeNull();
        located.BurstRoom.Should().Be(Station.BurstRoomFor(located.Format!.Value, located: true, withFor: false));
        // The 1.2 constants for a full burst, written out: the fixed parts 1.607 and 3.993 s plus the decode at 1.40 per second of airtime, and a full burst is at most the 2.5 s ceiling.
        double typicalDecode = located.ReplyWaitTypicalSeconds!.Value - 1.607;
        double upperDecode = located.ReplyWaitUpperSeconds!.Value - 3.993;
        upperDecode.Should().BeApproximately(typicalDecode, 2e-3, "the typical and upper differ by the fixed parts only");
        (typicalDecode / 1.40).Should().BeInRange(0.5, 2.5, "the decode term is 1.40 per second of a full burst's airtime");
        located.ReplyWaitTypicalSeconds!.Value.Should().BeLessThan(located.ReplyWaitUpperSeconds!.Value);
        located.PathState.Should().Be(LinkPathState.Up);

        // The first-contact format's ceiling carries 57 bytes: the prelude (4) and a block with one From run (9) leave 44 for datagrams to a located address, and a block with a For key (15) leaves 42 for one not located.
        PayloadCodec.Capacity(StandardFormats.FirstContact, Station.CeilingSymbolsFor(StandardFormats.FirstContact)).Should().Be(57);
        Station.BurstRoomFor(StandardFormats.FirstContact, located: true, withFor: false).Should().Be(44);
        Station.BurstRoomFor(StandardFormats.FirstContact, located: false, withFor: true).Should().Be(42);

        var blind = new SimRig(2, locates: (_, _) => false);
        blind.Send(1, 2, 10).Should().Be(SendResult.Accepted);
        LinkStateEvent unlocated = blind.Stations[0].Snapshot().Single(s => s.Address == S(2));
        unlocated.Located.Should().BeFalse();
        unlocated.PathState.Should().BeNull("there is no path to describe yet");
        unlocated.ReplyWaitTypicalSeconds.Should().BeNull();
        unlocated.ReplyWaitUpperSeconds.Should().BeNull();
        unlocated.BurstRoom.Should().Be(42, "a burst to everyone for one address carries its For key");

        var capped = new SimRig(2, occupiedBandwidthKhz: 11);
        capped.Send(1, 2, 20).Should().Be(SendResult.Accepted);
        LinkStateEvent withCap = capped.Nodes[0].LinkStates.First(l => l.Address == S(2));
        withCap.BurstRoom.Should().Be(44, "the Transmit item is dropped rather than carried in place of a frame");
        withCap.DatagramRoom.Should().Be(333, "the Transmit, Calibration and Tune items never make a datagram too large");
    }

    [Fact]
    public void A_short_then_a_long_burst_at_one_format_leave_the_link_state_on_the_full_burst_and_the_transmitted_figures_on_what_was_sent()
    {
        // Before a turn-round is measured the transmitted figure is built from the burst's own airtime, so the long burst's is the larger.
        var unmeasured = new SimRig(2);
        unmeasured.RunTo(6);
        unmeasured.Stations[0].Adaptation.HeardReport(2, 31, failed: false, now: unmeasured.Stations[0].Seconds);
        unmeasured.Send(1, 2, 1, length: 20).Should().Be(SendResult.Accepted);
        unmeasured.Run(8);
        TransmittedEvent shortUnmeasured = unmeasured.Nodes[0].Transmitted.Single(t => t.Event.Tag.Value == 1).Event;
        for (int i = 0; i < 8; i++)
        {
            unmeasured.Send(1, 2, 2 + i, length: 300).Should().Be(SendResult.Accepted);
        }

        unmeasured.Run(8);
        TransmittedEvent longUnmeasured = unmeasured.Nodes[0].Transmitted.Single(t => t.Event.Tag.Value == 2).Event;
        longUnmeasured.AirtimeSeconds.Should().BeGreaterThan(shortUnmeasured.AirtimeSeconds, "the second burst was the long one");
        longUnmeasured.ReplyWaitUpperSeconds.Should().BeGreaterThan(shortUnmeasured.ReplyWaitUpperSeconds, "before a measurement the transmitted figure is the one for the burst that actually went");

        // The same at a settled format with no turn-round measured: before a data reply the link state is the full-burst constant and the transmitted figure is the one for the burst that went.
        var rig = new SimRig(2);
        rig.RunTo(6);
        rig.Stations[0].Adaptation.HeardReport(2, 31, failed: false, now: rig.Stations[0].Seconds);
        rig.Send(1, 2, 1, length: 20).Should().Be(SendResult.Accepted);
        rig.Run(8);
        LinkStateEvent afterShort = StateFor(rig, 1, 2);
        TransmittedEvent shortBurst = rig.Nodes[0].Transmitted.Single(t => t.Event.Tag.Value == 1).Event;

        // Eight datagrams queued before the audio runs: one long burst at the same format.
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 2 + i, length: 300).Should().Be(SendResult.Accepted);
        }

        rig.Run(8);
        LinkStateEvent afterLong = StateFor(rig, 1, 2);
        TransmittedEvent longBurst = rig.Nodes[0].Transmitted.Single(t => t.Event.Tag.Value == 2).Event;

        afterLong.Format.Should().Be(afterShort.Format, "the path did not change");
        afterLong.ReplyWaitTypicalSeconds.Should().Be(afterShort.ReplyWaitTypicalSeconds, "the link state is the full burst at the format, not the last burst sent");
        afterLong.ReplyWaitUpperSeconds.Should().Be(afterShort.ReplyWaitUpperSeconds);
        (afterLong.ReplyWaitUpperSeconds!.Value - 3.993).Should().BeInRange(0.5 * 1.40, 2.5 * 1.40, "the link state's figure is the 3.993 s fixed part plus the decode of a full burst");
        longBurst.AirtimeSeconds.Should().BeGreaterThan(shortBurst.AirtimeSeconds, "the second burst was the long one");
        longBurst.ReplyWaitUpperSeconds.Should().BeGreaterThan(shortBurst.ReplyWaitUpperSeconds, "the transmitted figure is the one for the burst that actually went");
    }

    [Fact]
    public void A_first_slot_reply_starts_inside_the_typical_reply_wait_with_and_without_a_carrier_indication()
    {
        foreach (bool indication in new[] { false, true })
        {
            var rig = new SimRig(2);
            SimNode a = rig.Nodes[0];
            SimNode b = rig.Nodes[1];
            if (indication)
            {
                b.CarrierDelaySamples = 4800;
            }

            rig.RunTo(6);
            rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => b.Received.Count == 1);
            a.Transmitted.Should().ContainSingle();
            double ended = a.Transmitted[0].Event.TimeOutSeconds;

            // The peer's host answers at once: an expedited datagram in the first slot after it was spoken to.
            int before = b.Transmissions.Count;
            rig.Send(2, 1, 2, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => b.Transmissions.Count > before);

            double gap = (b.Transmissions[before].Start / Rate) - ended;
            gap.Should().BeGreaterThan(0, $"indication {indication}: the reply follows the burst");
            gap.Should().BeLessThan(StateFor(rig, 1, 2).ReplyWaitTypicalSeconds!.Value, $"indication {indication}: a first-slot reply is inside the typical figure");
        }
    }

    [Fact]
    public void Path_state_is_up_then_being_queried_then_up_again_after_the_query_is_answered()
    {
        var rig = new SimRig(2, queries: true);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);
        StateFor(rig, 1, 2).PathState.Should().Be(LinkPathState.Up);

        double aToB = rig.Channel.Link(a, b).Gain;
        double bToA = rig.Channel.Link(b, a).Gain;
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 2, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueryOutstanding(2));
        Func<LinkStateEvent?> latest = () => a.LinkStates.LastOrDefault(l => l.Address == S(2));
        latest()!.Value.PathState.Should().Be(LinkPathState.BeingQueried, "the station is asking whether the path is still there");
        latest()!.Value.Located.Should().BeTrue();

        rig.Channel.Link(a, b).Gain = aToB;
        rig.Channel.Link(b, a).Gain = bToA;
        RunUntil(rig, () => !rig.Stations[0].QueryOutstanding(2));
        latest()!.Value.PathState.Should().Be(LinkPathState.Up, "the answer says the path is there");
    }

    [Fact]
    public void A_query_that_gives_up_reports_gone_until_the_station_is_heard_again()
    {
        var rig = new SimRig(2, queries: true);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);
        StateFor(rig, 1, 2).PathState.Should().Be(LinkPathState.Up);

        double aToB = rig.Channel.Link(a, b).Gain;
        double bToA = rig.Channel.Link(b, a).Gain;
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 2, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => rig.Stations[0].QueryOutstanding(2));
        RunUntil(rig, () => !rig.Stations[0].QueryOutstanding(2), 500);

        Func<LinkStateEvent?> latest = () => a.LinkStates.LastOrDefault(l => l.Address == S(2));
        latest()!.Value.PathState.Should().Be(LinkPathState.Gone, "the sixth query went unanswered and the station stopped asking");
        latest()!.Value.Located.Should().BeTrue("the address is still located; its traffic goes again");
        latest()!.Value.Gone.Should().BeFalse("the address has not been forgotten");

        rig.Channel.Link(a, b).Gain = aToB;
        rig.Channel.Link(b, a).Gain = bToA;
        rig.Send(1, 2, 3, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => latest()?.PathState == LinkPathState.Up, 120);
        latest()!.Value.PathState.Should().Be(LinkPathState.Up, "a header from the station says the path is there again");
    }

    [Fact]
    public void A_station_heard_again_reports_up_at_once_with_nothing_else_changing()
    {
        var rig = new SimRig(3, queries: true);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);

        double bToA = rig.Channel.Link(b, a).Gain;
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        rig.Send(1, 2, 2, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => !rig.Stations[0].QueryOutstanding(2) && a.LinkStates.Any(l => l.Address == S(2) && l.PathState == LinkPathState.Gone), 500);

        int before = a.LinkStates.Count;
        rig.Channel.Link(b, a).Gain = bToA;
        rig.Send(2, 3, 3).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.LinkStates.Count > before, 60);
        a.LinkStates.Skip(before).First(l => l.Address == S(2)).PathState.Should().Be(LinkPathState.Up, "a header from the station raises the path state at once, before anything else about it changes");
    }

    [Fact]
    public void A_forgotten_address_is_gone_and_an_address_never_located_has_no_path_state()
    {
        var rig = new SimRig(2);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);
        StateFor(rig, 1, 2).PathState.Should().Be(LinkPathState.Up);

        rig.Stations[0].Skip(10 * 60 * 48000 + 48000);
        rig.Stations[0].DeliverResults();
        LinkStateEvent gone = StateFor(rig, 1, 2);
        gone.Located.Should().BeFalse("ten minutes of the sample clock have passed without a word");
        gone.Gone.Should().BeTrue();
        gone.PathState.Should().Be(LinkPathState.Gone);
        gone.ReplyWaitTypicalSeconds.Should().BeNull();
    }
}
