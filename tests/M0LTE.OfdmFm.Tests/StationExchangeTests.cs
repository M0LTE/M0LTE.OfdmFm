using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Two or three stations in one process, exchanging datagrams through the simulated channel (step 5 of docs/station-design.md). Every test steps the channel; none waits. Datagrams are short, so that even
/// at the fastest formats a burst is a few symbols and receiving it is quick.
/// </summary>
public class StationExchangeTests
{
    private static readonly double FirstContactRate = SimRig.FirstContactRate;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void An_expedited_follow_up_waits_while_the_peer_decodes_and_answers(int seed)
    {
        var rig = new SimRig(2, seed: seed);
        SimNode sender = rig.Nodes[0];
        SimNode peer = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(0.01);
        SimTransmission first = Assert.Single(sender.Transmissions);
        long end = first.Start + first.Length;
        rig.Channel.Run(end);
        peer.Received.Should().BeEmpty("the sender can queue another frame before the peer has finished decoding");
        rig.Send(1, 2, 2, priority: SendPriority.Expedited);
        rig.Channel.Run(end + ChannelAccess.AnswerWindow);
        peer.Received.Should().ContainSingle();
        rig.Send(2, 1, 3);
        rig.Run(12);

        // A later lone report can follow the reply. Check the first key-up and both
        // deliveries, rather than counting that legitimate report as another answer.
        SimTransmission reply = peer.Transmissions.First();
        reply.Start.Should().Be(end + ChannelAccess.AnswerWindow, "a reply ready on the last eligible sample gets the turn");
        sender.Transmitted.Select(t => t.Event.Tag.Value).Should().Equal(1, 2);
        sender.Transmissions[1].Start.Should().BeGreaterThanOrEqualTo(reply.Start + reply.Length);
        sender.Received.Should().ContainSingle();
        peer.Received.Should().HaveCount(2);
    }

    /// <summary>
    /// M0LTE.OfdmFm#214: a sender with more to send than one burst holds, and a peer that takes longer than a second to decode a long one. The answer is handed over at the end of the turn, as late as the turn allows, and
    /// neither the sender's leftover nor a third station's traffic may be on air with it.
    /// </summary>
    [Theory]
    [InlineData(SendPriority.Ordinary)]
    [InlineData(SendPriority.Expedited)]
    public void What_is_left_after_a_long_burst_waits_for_an_answer_that_takes_over_a_second_to_come(SendPriority answer)
    {
        const int format = 8; // about 4 kbit/s
        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(3, seed: seed);
            foreach (SimNode node in rig.Nodes)
            {
                node.CarrierDelaySamples = 4800;
            }

            SimNode sender = rig.Nodes[0];
            SimNode peer = rig.Nodes[1];
            SimNode third = rig.Nodes[2];
            rig.RunTo(6);
            void FromSender(int tag, int length) =>
                rig.Stations[0].Send(SimRig.Datagram(tag, length), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(tag), false, SendPriority.Ordinary, format).Should().Be(SendResult.Accepted);
            FromSender(1, 2400);
            FromSender(2, 100);
            rig.Channel.Run(rig.Channel.Clock + (15 * 48000), () => sender.Transmitted.Count > 0);
            SimTransmission first = sender.Transmissions.Should().ContainSingle().Subject;
            long end = first.Start + first.Length;
            int window = ChannelAccess.AnswerWindowFor(format, first.Length);
            window.Should().BeGreaterThan(ChannelAccess.AnswerWindow + ChannelAccess.ExternalNotice + 4800, "the burst is long enough for the case to be the one the bench saw");
            rig.Send(3, 1, 9);
            long ready = end + window - 9600;
            rig.Channel.Run(ready);
            sender.Transmissions.Should().ContainSingle($"seed {seed}: the turn is the peer's");
            third.Transmissions.Should().BeEmpty($"seed {seed}: the turn is the peer's");
            rig.Send(2, 1, 3, priority: answer);
            rig.Run(12);

            SimTransmission reply = peer.Transmissions[0];
            reply.Start.Should().BeInRange(ready, end + window, $"seed {seed}: the answer goes straight on");
            foreach (SimTransmission other in sender.Transmissions.Skip(1).Concat(third.Transmissions))
            {
                other.Start.Should().BeGreaterThanOrEqualTo(reply.Start + reply.Length, $"seed {seed}: nothing is sent over the answer");
            }

            peer.Received.Should().HaveCount(2, $"seed {seed}");
            sender.Received.Should().HaveCount(2, $"seed {seed}: the answer and the third station's datagram");
        }
    }

    private static byte[] Take(byte[] buffer, int tag)
    {
        byte[] copy = SimRig.Datagram(tag, buffer.Length);
        copy.CopyTo(buffer, 0);
        return copy;
    }

    [Fact]
    public void Two_Stations_With_Traffic_Both_Ways_Deliver_Every_Datagram_Once_In_Order_And_The_Rate_Climbs()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        var sentByA = new List<byte[]>();
        var sentByB = new List<byte[]>();
        byte[] buffer = new byte[30];
        rig.RunTo(6);
        for (int i = 0; i < 5; i++)
        {
            // The caller's buffer is its own again when Send returns: it is overwritten with junk at once, and the datagram must still arrive as it was.
            sentByA.Add(Take(buffer, 100 + i));
            rig.Stations[0].Send(buffer, SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(100 + i)).Should().Be(SendResult.Accepted);
            Array.Fill(buffer, (byte)0xEE);
            rig.Run(8);
            sentByB.Add(Take(buffer, 200 + i));
            rig.Stations[1].Send(buffer, SimRig.Address(1), SimRig.Address(2), LinkProtocol.NoLayer3, new HostTag(200 + i)).Should().Be(SendResult.Accepted);
            Array.Fill(buffer, (byte)0xEE);
            rig.Run(8);
        }

        // Every datagram once, in order, nothing else.
        b.Received.Select(r => r.Data).Should().BeEquivalentTo(sentByA, o => o.WithStrictOrdering());
        a.Received.Select(r => r.Data).Should().BeEquivalentTo(sentByB, o => o.WithStrictOrdering());
        b.Received.Should().OnlyContain(r => r.Sender == 1 && !r.Everyone);
        a.Received.Should().OnlyContain(r => r.Sender == 2 && !r.Everyone);

        // A Transmitted for every tag, in order, none dropped.
        a.Transmitted.Select(t => t.Event.Tag.Value).Should().Equal(Enumerable.Range(100, 5).Select(i => (long)i));
        b.Transmitted.Select(t => t.Event.Tag.Value).Should().Equal(Enumerable.Range(200, 5).Select(i => (long)i));
        a.Dropped.Should().BeEmpty();
        b.Dropped.Should().BeEmpty();

        // The first burst each way goes at first contact; once preludes carry recommendations the rate is far above it: from the fourth burst each way it is more than ten times the first-contact rate.
        a.Transmitted[0].Event.RateBitsPerSecond.Should().Be(FirstContactRate);
        a.Transmitted.Skip(3).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r > 10 * FirstContactRate);
        b.Transmitted.Skip(2).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r > 10 * FirstContactRate);
        rig.Nodes[0].Transmitted.Select(t => t.Event.Burst).Should().Equal(0, 1, 2, 3, 4);
    }

    [Fact]
    public void A_Datagram_To_Everyone_Is_Heard_By_Both_Listeners_With_No_Prelude_At_The_First_Contact_Format()
    {
        var rig = new SimRig(3);
        float[]? audio = null;
        rig.Stations[0].TransmitRequest += r => audio = r.Samples.ToArray();
        rig.RunTo(6);
        byte[] datagram = SimRig.Datagram(1, 30);
        rig.Stations[0].Send(datagram, LinkAddress.Everyone, SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1), reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(14);

        foreach (int listener in new[] { 1, 2 })
        {
            SimReceived got = rig.Nodes[listener].Received.Should().ContainSingle().Subject;
            got.Data.Should().Equal(datagram);
            got.Everyone.Should().BeTrue();
            got.Sender.Should().Be(1);
            rig.Nodes[listener].PathReports.Should().BeEmpty("a burst for everyone carries no report");
        }

        TransmittedEvent sent = rig.Nodes[0].Transmitted.Should().ContainSingle().Subject.Event;
        sent.Address.Should().Be(LinkAddress.Everyone);
        sent.Format.Should().Be(StandardFormats.FirstContact);
        rig.Stations[0].Adaptation.TryGetNeighbour(2, out LinkNeighbour? near).Should().BeFalse("nothing was asked of anyone, so nothing is awaited");
        near.Should().BeNull();

        // Unpack the burst as it went on air: a header for everyone, and a payload that is the leading block (empty, for now) and the datagram behind its length, with no prelude in front.
        audio.Should().NotBeNull();
        FormatOpening opening = StandardFormats.Describe(sent.Format!.Value).Opening;
        BurstCandidate found = BurstFinder.Find(audio, opening).Single();
        var headerReader = new HeaderReader();
        headerReader.TryRead(audio, found.Index, opening, out BurstHeader header).Should().BeTrue();
        header.Destination.Should().Be(0);
        header.Sender.Should().Be(1);
        header.Format.Should().Be(StandardFormats.FirstContact);
        header.BurstNumber.Should().Be(sent.Burst);
        var receiver = new PayloadReceiver();
        byte[] payload = new byte[PayloadReceiver.PayloadRoom(header)];
        PayloadReceiveResult result = receiver.Receive(audio, found.Index, header, headerReader.Bits, payload);
        result.CheckPassed.Should().BeTrue();
        // The leading block: eight bytes of one From item (tag 1, six bytes: one run of the key of the address S1 it was sent from, the protocol byte 0xF0 and a count of 1) and no For (the burst is for everyone); then the datagram behind its length.
        byte[] run = new byte[6];
        PayloadCodec.WriteRun(SimRig.Address(1).Key, LinkProtocol.NoLayer3, 1, run);
        payload.AsSpan(0, 9).ToArray().Should().Equal([8, 1, 6, .. run]);
        payload[9].Should().Be(0);
        payload[10].Should().Be(30, "the first thing after the leading block is the datagram's length");
        payload.AsSpan(11, 30).ToArray().Should().Equal(datagram);
    }

    [Fact]
    public void A_Burst_Granted_And_Then_Withdrawn_Because_The_Other_Station_Started_First_Still_Arrives_Once_And_Unchanged()
    {
        // Station 1 sends an expedited datagram at 6 s and goes at once (first slot). Station 2 has an expedited datagram of its own queued 0.1 s later, so it too goes at once, before it can have noticed station 1's burst
        // (the earliest a candidate comes out is the lead-in, two symbols and a detector step after the start, 0.25 s);
        // its audio layer takes 1.2 s to key (longer than the 0.9 s it can take to notice a burst), so it hears station 1 first and withdraws the request. An ordinary datagram would now wait its random draw and would
        // not be granted before station 1's burst was heard (packet-net/pdn-soundmodem#899), so this uses the expedited class to build the race.
        var rig = new SimRig(2, seed: 2);
        rig.Nodes[1].StartLatencySamples = 57600;
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(0.1);
        rig.Send(2, 1, 2, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(30);

        SimNode one = rig.Nodes[0];
        SimNode two = rig.Nodes[1];
        two.WithdrawnBeforeStart.Should().ContainSingle("station 2 was granted, then heard station 1 before it keyed");
        two.Received.Select(r => r.Data).Should().BeEquivalentTo(new[] { SimRig.Datagram(1, 30) }, o => o.WithStrictOrdering());
        one.Received.Select(r => r.Data).Should().BeEquivalentTo(new[] { SimRig.Datagram(2, 30) }, o => o.WithStrictOrdering());

        // The same burst, unchanged, was handed over again: same audio, same burst number, one Transmitted. After it station 2 owes station 1 the report it asked for (the burst had been built before station 1's was heard, so the
        // recommendation could not ride on it), and that goes alone: a third request, which the burst's block of link addresses now makes certain by giving the station enough of station 1's burst to estimate the path from.
        two.Requests.Should().HaveCount(3);
        two.Requests[1].Checksum.Should().Be(two.Requests[0].Checksum);
        two.Requests[1].Length.Should().Be(two.Requests[0].Length);
        two.Requests[1].Clock.Should().BeGreaterThan(two.Requests[0].Clock);
        two.Requests[2].Length.Should().BeLessThan(two.Requests[0].Length, "a lone report");
        two.ModemSent.Should().ContainSingle().Which.Kind.Should().Be(ModemSentKind.Report);
        two.Transmitted.Should().ContainSingle().Which.Event.Burst.Should().Be(0);
        one.Transmitted.Should().ContainSingle();
        two.Dropped.Should().BeEmpty();
        two.Transmissions.Should().HaveCount(2, "only the second hand-over of the burst was keyed, and then the report");
        two.Transmissions[0].Length.Should().Be(two.Requests[0].Length);
        two.Transmissions[0].Start.Should().BeGreaterThan(one.Transmissions[0].Start + one.Transmissions[0].Length, "it waited for station 1's burst to end");
        rig.Stations[1].NextBurstNumber.Should().Be(1);
    }

    [Fact]
    public void A_Path_That_Goes_Quiet_Is_Queried_And_The_Format_Does_Not_Step_Down()
    {
        // Station 1 hears one burst from station 2 (so it has its own estimate of that path, and no report), then station 2 goes away: nothing it sends is heard and nothing comes back.
        // The first bursts into the cut go at the settled format; the one that asks for a report gets no answer, so the station owes a query and leaves the format alone.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(2, 1, 1).Should().Be(SendResult.Accepted);
        rig.Run(12);
        a.Received.Should().ContainSingle();
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        LinkAdaptation rules = rig.Stations[0].Adaptation;
        rules.TryGetNeighbour(2, out LinkNeighbour? far).Should().BeTrue();
        int first = StandardFormats.Slower(far!.Recommended!.Value, LinkAdaptation.Caution);
        first.Should().BeGreaterThan(StandardFormats.Slower(first, 2), "the steps must be visible");
        StandardFormats.Rate(first).Should().BeGreaterThan(StandardFormats.Rate(StandardFormats.FirstContact));

        int before = a.Transmitted.Count;
        long queriesBefore = rig.Stations[0].QueriesSent;
        for (int k = 0; k < 3; k++)
        {
            rig.Send(1, 2, 10 + k).Should().Be(SendResult.Accepted);
            rig.Run(10);
        }

        a.Transmitted.Skip(before).Select(t => t.Event.Format).Should().OnlyContain(f => f == first, "the format does not step down");
        rig.Stations[0].QueriesSent.Should().BeGreaterThan(queriesBefore, "the unanswered burst is followed by a query");
        far.Silences.Should().Be(0, "the station no longer counts silences");
        rig.Stations[0].LocatedNow(SimRig.Address(2)).Should().Be(2, "the address is not forgotten");

        // Further datagrams wait while the query is owed: no more data goes into the cut.
        int afterQueries = a.Transmitted.Count;
        rig.Send(1, 2, 20).Should().Be(SendResult.Accepted);
        rig.Run(15);
        a.Transmitted.Count.Should().Be(afterQueries, "the datagram waits for the path to be queried");

        // The path is back: the query is answered and the waiting datagram goes at the same format.
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        rig.Run(40);
        b.Received.Any(r => r.Data.SequenceEqual(SimRig.Datagram(20, 30))).Should().BeTrue("the waiting datagram was delivered");
        a.Transmitted.Skip(afterQueries).Select(t => t.Event.Format).Should().OnlyContain(f => StandardFormats.Rate(f!.Value) >= StandardFormats.Rate(first), "the format does not fall after the restore");
        far.ReportFormat.Should().NotBeNull("the query was answered with a report");
    }

    private static List<string> Scenario(int block, int seed, int noiseSeed = 5)
    {
        var rig = new SimRig(2, block, seed);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(8);
        rig.Send(2, 1, 2).Should().Be(SendResult.Accepted);
        rig.Run(8);
        rig.Send(1, 2, 3).Should().Be(SendResult.Accepted);
        rig.Send(1, 2, 4, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Send(1, LinkAddress.Everyone, 5).Should().Be(SendResult.Accepted);
        rig.Run(12);
        _ = noiseSeed;
        return rig.Channel.Log;
    }

    /// <summary>
    /// The log in two parts for each station. Events raised in the call that makes them happen (a request, a withdrawal, a busy change, a transmission ending) carry the exact clock whatever the block size.
    /// Events that come from applying a received burst's result (a datagram, a path report, a link state) are raised at the end of the call that finds the result ready, so their clock moves with the block size;
    /// their text and their order do not, and the clock is cut from them.
    /// </summary>
    private static Dictionary<string, (List<string> Exact, List<string> Results)> Canonical(List<string> log)
    {
        var parts = new Dictionary<string, (List<string>, List<string>)>();
        foreach (string line in log)
        {
            string[] w = line.Split(' ', 3);
            if (!parts.TryGetValue(w[1], out (List<string> Exact, List<string> Results) p))
            {
                p = ([], []);
                parts[w[1]] = p;
            }

            bool result = w[2].StartsWith("rx ", StringComparison.Ordinal) || w[2].StartsWith("path ", StringComparison.Ordinal) || w[2].StartsWith("link ", StringComparison.Ordinal);
            (result ? p.Results : p.Exact).Add(result ? w[2] : line);
        }

        return parts;
    }

    [Fact]
    public void The_Same_Seeds_Give_The_Same_Log_Of_Every_Event_At_Both_Stations_Whatever_The_Lockstep_Block_Size()
    {
        List<string> reference = Scenario(4800, 1);
        reference.Count(l => l.Contains(" rx from ", StringComparison.Ordinal)).Should().Be(5, "tags 1, 3, 4 and 5 at station 2 and tag 2 at station 1");
        reference.Should().Contain(l => l.Contains("transmitted tag 5 to everyone", StringComparison.Ordinal));
        reference.Count(l => l.Contains(" request ", StringComparison.Ordinal)).Should().BeGreaterThan(3);

        // Run twice: the log is identical, line for line.
        Scenario(4800, 1).Should().Equal(reference);

        // A different block size cuts the steps differently and nothing the stations do depends on it.
        foreach (int block in new[] { 1000, 100000 })
        {
            var other = Canonical(Scenario(block, 1));
            var expected = Canonical(reference);
            other.Keys.Should().Equal(expected.Keys);
            foreach (string station in expected.Keys)
            {
                other[station].Exact.Should().Equal(expected[station].Exact, $"station {station}, block {block}");
                other[station].Results.Should().Equal(expected[station].Results, $"station {station}, block {block}");
            }
        }

        // And the seeds matter: another seed draws other waits.
        Scenario(4800, 2).Should().NotEqual(reference);
    }
}
