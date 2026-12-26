using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The From item as runs (a key, a protocol byte and a count), the protocol byte on every datagram, a reply to a key alone, the rate both ways in <see cref="LinkStateEvent"/>, and a station answering for its own addresses
/// (a burst to everyone for one of them is answered with an announcement, a data burst with no datagrams, from which everyone who hears it learns the address).
/// </summary>
public class LinkAddressRunsAndAnswersTests
{
    private static LinkAddress S(int n) => SimRig.Address(n);

    private static SimRig Nothing(int stations, int seed = 1) => new(stations, seed: seed, locates: (_, _) => false);

    private static (BurstHeader Header, byte[] Payload) DecodeBurst(float[] audio)
    {
        FormatOpening opening = StandardFormats.Describe(StandardFormats.FirstContact).Opening;
        BurstCandidate found = BurstFinder.Find(audio, opening).Single();
        var headerReader = new HeaderReader();
        headerReader.TryRead(audio, found.Index, opening, out BurstHeader header).Should().BeTrue();
        var receiver = new PayloadReceiver();
        byte[] payload = new byte[PayloadReceiver.PayloadRoom(header)];
        receiver.Receive(audio, found.Index, header, headerReader.Bits, payload).CheckPassed.Should().BeTrue();
        return (header, payload);
    }

    private static List<(uint Key, byte Protocol, int Count)> RunsOf(byte[] payload, bool toEveryone)
    {
        PayloadCodec.TryUnpack(payload, toEveryone, out _, out ExtensionReader ext, out _).Should().BeTrue();
        var runs = new List<(uint, byte, int)>();
        while (ext.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == PayloadCodec.FromTag)
            {
                for (int i = 0; i < value.Length; i += PayloadCodec.RunBytes)
                {
                    runs.Add((PayloadCodec.ReadKey(value[i..]), value[i + 4], value[i + 5]));
                }
            }
        }

        return runs;
    }

    // ---- runs on the wire ----

    [Fact]
    public void Datagrams_From_One_Address_With_One_Protocol_Are_One_Run_And_A_Change_Of_Either_Starts_A_New_One_In_The_Order_They_Go()
    {
        var rig = new SimRig(2, locates: (i, j) => i == 1 && j == 2);
        var audio = new List<float[]>();
        rig.Stations[0].TransmitRequest += r => audio.Add(r.Samples.ToArray());
        LinkAddress x = LinkAddress.FromAscii("RUN-X");
        LinkAddress y = LinkAddress.FromAscii("RUN-Y");
        rig.RunTo(1);
        Station a = rig.Stations[0];

        // Six small datagrams: x/IP, x/IP, x/ARP (the protocol changes), y/ARP (the address changes), y/ARP, x/IP (back again: a new run, not a merge).
        (LinkAddress From, byte Protocol)[] plan = [(x, LinkProtocol.Ip), (x, LinkProtocol.Ip), (x, LinkProtocol.Arp), (y, LinkProtocol.Arp), (y, LinkProtocol.Arp), (x, LinkProtocol.Ip)];
        for (int i = 0; i < plan.Length; i++)
        {
            a.Send(new byte[] { (byte)(10 + i) }, S(2), plan[i].From, plan[i].Protocol, new HostTag(i)).Should().Be(SendResult.Accepted);
        }

        rig.Run(40);
        audio.Should().HaveCount(1, "six one-byte datagrams fit one burst");
        (_, byte[] payload) = DecodeBurst(audio[0]);
        List<(uint Key, byte Protocol, int Count)> runs = RunsOf(payload, false);
        runs.Should().Equal(
            (x.Key, LinkProtocol.Ip, 2),
            (x.Key, LinkProtocol.Arp, 1),
            (y.Key, LinkProtocol.Arp, 2),
            (x.Key, LinkProtocol.Ip, 1));
        runs.Sum(r => r.Count).Should().Be(6, "the counts add up to the datagrams");

        // The receiving host gets each datagram with the key and protocol of its run.
        rig.Nodes[1].Received.Select(r => (r.Data[0], r.From?.Key, r.Protocol)).Should().Equal(
            ((byte)10, x.Key, LinkProtocol.Ip), ((byte)11, x.Key, LinkProtocol.Ip), ((byte)12, x.Key, LinkProtocol.Arp), ((byte)13, y.Key, LinkProtocol.Arp), ((byte)14, y.Key, LinkProtocol.Arp), ((byte)15, x.Key, LinkProtocol.Ip));
    }

    [Fact]
    public void Expedited_Datagrams_Are_In_The_Runs_Where_They_Go_Ahead_Of_The_Ordinary_Ones()
    {
        var rig = new SimRig(2, locates: (i, j) => i == 1 && j == 2);
        var audio = new List<float[]>();
        rig.Stations[0].TransmitRequest += r => audio.Add(r.Samples.ToArray());
        LinkAddress x = LinkAddress.FromAscii("RUN-X");
        rig.RunTo(1);
        Station a = rig.Stations[0];
        a.Send(new byte[] { 1 }, S(2), S(1), LinkProtocol.Ip, new HostTag(1)).Should().Be(SendResult.Accepted);
        a.Send(new byte[] { 2 }, S(2), x, LinkProtocol.Arp, new HostTag(2), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(40);
        audio.Should().HaveCount(1);
        RunsOf(DecodeBurst(audio[0]).Payload, false).Should().Equal((x.Key, LinkProtocol.Arp, 1), (S(1).Key, LinkProtocol.Ip, 1));
    }

    [Fact]
    public void A_Run_Never_Passes_255_Datagrams()
    {
        // 300 one-byte datagrams from one address: a recorded burst to everyone, built the way a station builds it, is read as 300 datagrams; the run builder starts a second run at 255.
        using var rig = new ReceiveRig(0);
        var seen = new List<(uint Key, byte Protocol)>();
        rig.Station.Received += e => seen.Add((e.From!.Value.Key, e.Protocol));
        byte[][] grams = [.. Enumerable.Range(0, 300).Select(i => new[] { (byte)i })];
        var b = new StreamBuilder().Silence(1.2);
        b.Add(TestBurst.Data(7, 0, 31, grams, null, 0, 0, from: [LinkAddress.FromAscii("BIG").Key]));
        b.Silence(2.5).Noise(0.01, 3);
        rig.Push(b.ToArray(), () => 4800);
        rig.Finish();
        seen.Should().HaveCount(300).And.OnlyContain(x => x.Key == LinkAddress.FromAscii("BIG").Key && x.Protocol == LinkProtocol.NoLayer3);
    }

    // ---- received: the From key and protocol of each datagram, and what is malformed ----

    [Fact]
    public void Received_Carries_The_From_Key_And_Protocol_Of_Each_Datagram_In_A_Mixed_Burst_And_How_It_Was_Addressed()
    {
        using var rig = new ReceiveRig(0);
        var got = new List<ReceivedEvent>();
        rig.Station.Received += e => got.Add(e with { Datagram = e.Datagram.ToArray() });
        uint k1 = LinkAddress.FromAscii("ONE").Key;
        uint k2 = LinkAddress.FromAscii("TWO").Key;
        var b = new StreamBuilder().Silence(1.2);
        b.Add(TestBurst.Data(7, 1, 12, [[1, 1], [2, 2], [3, 3], [4, 4]], new PayloadPrelude(false, null, false, null), 0, 12,
            from: [k1, k1, k2, k1], protocols: [LinkProtocol.Ip, LinkProtocol.Ip, LinkProtocol.NetRom, LinkProtocol.Ax25Frame]));
        b.Silence(1.0);
        b.Add(TestBurst.Data(8, 0, 12, [[5, 5]], null, 1, 12, from: [k2], protocols: [LinkProtocol.Arp], forKey: LinkAddress.FromAscii("SOMEONE").Key));
        b.Silence(2.5).Noise(0.01, 3);
        rig.Push(b.ToArray(), () => 4800);
        rig.Finish();

        got.Select(e => (e.Datagram.Span[0], e.From?.Key, e.Protocol, e.Addressing)).Should().Equal(
            ((byte)1, k1, LinkProtocol.Ip, Addressing.ToThisStation),
            ((byte)2, k1, LinkProtocol.Ip, Addressing.ToThisStation),
            ((byte)3, k2, LinkProtocol.NetRom, Addressing.ToThisStation),
            ((byte)4, k1, LinkProtocol.Ax25Frame, Addressing.ToThisStation),
            ((byte)5, k2, LinkProtocol.Arp, Addressing.ForAddressNotYetLocated));
        got[4].For.Should().Be(LinkAddress.FromKey(LinkAddress.FromAscii("SOMEONE").Key));
        got[0].For.Should().BeNull();
        rig.Station.LocatedNow(LinkAddress.FromAscii("ONE")).Should().Be(7);
        rig.Station.LocatedNow(LinkAddress.FromAscii("TWO")).Should().Be(8);
    }

    [Fact]
    public void A_Datagram_From_A_Station_Known_Only_By_Its_Key_Arrives_With_A_Key_Only_From()
    {
        using var rig = new ReceiveRig(0);
        var got = new List<ReceivedEvent>();
        rig.Station.Received += e => got.Add(e with { Datagram = e.Datagram.ToArray() });
        LinkAddress sender = LinkAddress.FromAscii("SENDER");
        LinkAddress addressee = LinkAddress.FromAscii("ADDRESSEE");
        var b = new StreamBuilder().Silence(1.2);
        b.Add(TestBurst.Data(7, 0, 12, [[1, 1]], null, 1, 12, from: [sender.Key], protocols: [LinkProtocol.Ip], forKey: addressee.Key));
        b.Silence(2.5).Noise(0.01, 3);
        rig.Push(b.ToArray(), () => 4800);
        rig.Finish();

        ReceivedEvent received = got.Should().ContainSingle().Subject;
        received.From.Should().Be(LinkAddress.FromKey(sender.Key), "the station knows the sender only by its key");
        received.From!.Value.IsKeyOnly.Should().BeTrue();
        received.From.Value.Key.Should().Be(sender.Key);
        received.For.Should().Be(LinkAddress.FromKey(addressee.Key));
    }

    [Theory]
    [InlineData("counts that add up to fewer datagrams")]
    [InlineData("counts that add up to more datagrams")]
    [InlineData("a length that is not whole runs")]
    [InlineData("no From item")]
    [InlineData("an empty From item")]
    public void A_Burst_Whose_Runs_Do_Not_Add_Up_To_Its_Datagrams_Delivers_Nothing_And_Teaches_Nothing(string case_)
    {
        using var rig = new ReceiveRig(0);
        var got = new List<ReceivedEvent>();
        rig.Station.Received += e => got.Add(e);
        uint key = LinkAddress.FromAscii("BAD").Key;
        byte[] Runs(params (int Count, bool _)[] counts)
        {
            var bytes = new byte[counts.Length * PayloadCodec.RunBytes];
            for (int i = 0; i < counts.Length; i++)
            {
                PayloadCodec.WriteRun(key, LinkProtocol.NoLayer3, counts[i].Count, bytes.AsSpan(i * PayloadCodec.RunBytes));
            }

            return bytes;
        }

        ExtensionItem[]? extra = case_ switch
        {
            "counts that add up to fewer datagrams" => [new ExtensionItem(PayloadCodec.FromTag, Runs((1, false)))],
            "counts that add up to more datagrams" => [new ExtensionItem(PayloadCodec.FromTag, Runs((2, false), (1, false)))],
            "a length that is not whole runs" => [new ExtensionItem(PayloadCodec.FromTag, new byte[7])],
            "an empty From item" => [new ExtensionItem(PayloadCodec.FromTag, Array.Empty<byte>())],
            _ => null,
        };
        var b = new StreamBuilder().Silence(1.2);
        b.Add(TestBurst.Data(7, 1, 12, [[1, 1], [2, 2]], new PayloadPrelude(false, FirstList.Old(77), false, null), 0, 12, noFrom: true, extra: extra));
        b.Silence(2.5).Noise(0.01, 3);
        rig.Push(b.ToArray(), () => 4800);
        rig.Finish();

        got.Should().BeEmpty("nothing is delivered from a burst whose runs are not whole");
        rig.Station.LearnedAddresses.Count.Should().Be(0, "and nothing is learned from it");
        rig.Calls.Should().ContainSingle().Which.Decoded.Should().BeTrue("the burst itself decoded and was measured as any other");
    }

    // ---- a reply to a key alone ----

    [Fact]
    public void A_Reply_Sent_To_A_Key_Alone_Reaches_The_Sender_Addressed_Not_To_Everyone()
    {
        SimRig rig = Nothing(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 100).Should().Be(SendResult.Accepted);
        rig.Run(14);
        SimReceived first = b.Received.Should().ContainSingle().Subject;
        first.From.Should().Be(LinkAddress.FromKey(S(1).Key));

        // B's host knows the sender of that datagram only by its key, and answers to it.
        LinkAddress sender = first.From!.Value;
        rig.Stations[1].Send(SimRig.Datagram(200, 30), sender, S(2), LinkProtocol.NoLayer3, new HostTag(200)).Should().Be(SendResult.Accepted);
        rig.Run(14);

        SimReceived reply = a.Received.Should().ContainSingle().Subject;
        reply.Addressing.Should().Be(Addressing.ToThisStation, "B had learned where that key lives from the burst's From, so the reply is addressed");
        reply.From.Should().Be(LinkAddress.FromKey(S(2).Key));
        b.Transmitted.Single().Event.Address.Should().Be(sender);
        rig.Stations[1].LocatedNow(sender).Should().Be(1);

        // The same queue is found by the full address, and by the key: Cancel takes either.
        rig.Stations[1].Send(SimRig.Datagram(201, 30), S(1), S(2), LinkProtocol.NoLayer3, new HostTag(201)).Should().Be(SendResult.Accepted);
        while (b.Transmitted.Count < 2)
        {
            rig.Run(0.5);
        }

        rig.Stations[1].Send(SimRig.Datagram(202, 30), S(1), S(2), LinkProtocol.NoLayer3, new HostTag(202)).Should().Be(SendResult.Accepted);
        rig.Stations[1].QueuedFor(sender).Should().Be(1, "the first went out before the second was offered, so the second waits its ordinary draw");
        rig.Stations[1].Cancel(sender).Should().Be(1);
        rig.Stations[1].QueuedFor(S(1)).Should().Be(0);
    }

    // ---- the rate both ways ----

    [Fact]
    public void LinkState_Gives_The_Rate_To_The_Address_And_The_Rate_Recommended_To_It_And_Both_Are_There_After_Traffic_Each_Way()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        rig.RunTo(6);
        for (int i = 0; i < 4; i++)
        {
            rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
            rig.Run(8);
            rig.Send(2, 1, 200 + i).Should().Be(SendResult.Accepted);
            rig.Run(8);
        }

        a.LinkStates.First().RecommendedRateBitsPerSecond.Should().BeNull("nothing has been recommended to B yet");
        LinkStateEvent last = a.LinkStates.Last();
        last.RateBitsPerSecond.Should().NotBeNull().And.BeGreaterThan(10 * SimRig.FirstContactRate, "the rate A sends to B at");
        last.RecommendedRateBitsPerSecond.Should().NotBeNull().And.BeGreaterThan(10 * SimRig.FirstContactRate, "the rate of the format A has recommended to B");
        rig.Stations[0].Adaptation.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        last.RecommendedRateBitsPerSecond.Should().Be(StandardFormats.Rate(nb!.Told!.Value) * 1000.0);
        a.LinkStates.Select(l => l.RecommendedRateBitsPerSecond).Where(r => r is not null).Should().NotBeEmpty();
        rig.Stations[0].Snapshot().Single().RecommendedRateBitsPerSecond.Should().Be(last.RecommendedRateBitsPerSecond);
    }

    // ---- answering for its own addresses ----

    private static void OwnTheAddress(SimRig rig, int station)
    {
        // The host has sent from its own address once, and the datagram was cancelled before it went: the station now answers for that address.
        Station s = rig.Stations[station - 1];
        s.Send(SimRig.Datagram(900, 10), LinkAddress.FromAscii("ELSEWHERE"), S(station), LinkProtocol.NoLayer3, new HostTag(900)).Should().Be(SendResult.Accepted);
        s.Cancel(new HostTag(900)).Should().Be(1);
    }

    [Fact]
    public void A_Flood_For_An_Address_Whose_Host_Has_Sent_From_It_Is_Answered_With_An_Announcement_So_One_Way_Traffic_Becomes_Addressed_And_Climbs()
    {
        SimRig rig = Nothing(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        OwnTheAddress(rig, 2);
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 110 + i).Should().Be(SendResult.Accepted);
            rig.Run(10);
        }

        // B's host never sent a datagram. The first burst went to everyone; B announced the address after the wait (a data burst with no datagrams); A learned it from that and every later burst was addressed.
        b.Transmitted.Should().BeEmpty();
        b.ModemSent.Select(m => m.Kind).Should().StartWith([ModemSentKind.Announcement]).And.Subject.Count(k => k == ModemSentKind.Announcement).Should().Be(1, "one announcement; the lone reports after it are ordinary ones (A asks for them)");
        b.Received.Select(r => r.Addressing).Should().Equal([Addressing.ForAddressNotYetLocated, .. Enumerable.Repeat(Addressing.ToThisStation, 7)]);
        rig.Stations[0].LocatedNow(S(2)).Should().Be(2);
        a.LinkStates.Should().Contain(l => l.Located);
        a.Transmitted.Skip(1).Select(t => t.Event.RateBitsPerSecond).Last().Should().BeGreaterThan(50 * SimRig.FirstContactRate, "the rate climbs although nothing ever comes back from the host");
        b.Received.Select(r => r.Data).Should().BeEquivalentTo(Enumerable.Range(110, 8).Select(t => SimRig.Datagram(t, 30)), o => o.WithStrictOrdering());
    }

    // ---- a host that only listens ----

    /// <summary>
    /// A sends one datagram after another to B's address, each as soon as the one before it has gone, until <paramref name="count"/> have. B's host never sends. Both identify, as stations on the air do. With a carrier wire both hosts
    /// report the channel clear before anything is sent, so ordinary traffic draws from the short slots and A's next burst always starts inside B's requested-report wait.
    /// </summary>
    private static SimRig Stream(int seed, int count, bool declare, bool carrierWire)
    {
        SimRig rig = Nothing(2, seed);
        foreach (Station s in rig.Stations)
        {
            s.IdentificationSuspended = false;
        }

        if (carrierWire)
        {
            foreach (SimNode n in rig.Nodes)
            {
                n.CarrierDelaySamples = 2400;
                n.Station.SetExternalBusy(false);
            }
        }

        if (declare)
        {
            rig.Stations[1].AddOwnAddress(S(2));
        }

        rig.RunTo(6);
        for (int i = 0; i < count; i++)
        {
            rig.Send(1, 2, 100 + i, length: 300).Should().Be(SendResult.Accepted);
            while (rig.Nodes[0].Transmitted.Count == i)
            {
                rig.Channel.Clock.Should().BeLessThan(600 * 48000L, "every datagram goes in the end");
                rig.Run(0.1);
            }
        }

        rig.Run(5);
        return rig;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    public void A_Listener_That_Has_Declared_Its_Address_Is_Found_While_The_Sender_Keeps_Sending(int seed, bool carrierWire)
    {
        using SimRig rig = Stream(seed, 8, declare: true, carrierWire);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];

        b.Transmitted.Should().BeEmpty("B's host sent nothing");
        b.ModemSent.Count(m => m.Kind == ModemSentKind.Announcement).Should().Be(1);
        rig.Stations[0].LocatedNow(S(2)).Should().Be(2);
        b.Received.Count(r => r.Addressing == Addressing.ForAddressNotYetLocated).Should().BeLessThanOrEqualTo(2, "the second burst may start before the answer to the first, and the answer then follows it");
        b.Received.Last().Addressing.Should().Be(Addressing.ToThisStation);
        a.Transmitted.Last().Event.RateBitsPerSecond.Should().BeGreaterThan(10 * SimRig.FirstContactRate);
        b.Received.Select(r => r.Data).Should().BeEquivalentTo(Enumerable.Range(100, 8).Select(t => SimRig.Datagram(t, 300)), o => o.WithStrictOrdering());
    }

    [Fact]
    public void A_Listener_That_Has_Declared_Nothing_And_Sent_Nothing_Is_Never_Found()
    {
        using SimRig rig = Stream(1, 4, declare: false, carrierWire: false);
        rig.Nodes[1].ModemSent.Should().BeEmpty();
        rig.Stations[0].LocatedNow(S(2)).Should().Be(0);
        rig.Nodes[0].Transmitted.Should().HaveCount(4).And.OnlyContain(t => t.Event.Format == StandardFormats.FirstContact);
    }

    [Fact]
    public void Only_A_Declared_Address_Is_Answered_For_And_It_May_Be_Declared_Before_The_Identity()
    {
        var rig = new SimRig(2, locates: (_, _) => false, identified: i => i == 1);
        rig.Stations[1].AddOwnAddress(S(2));
        rig.Stations[1].AddOwnAddress(S(2));
        rig.Stations[1].SetIdentity("M0S2").Should().Be(IdentityResult.Accepted);
        rig.RunTo(6);
        rig.Send(1, LinkAddress.FromAscii("NOBODY"), 1).Should().Be(SendResult.Accepted);
        rig.Run(20);
        rig.Nodes[1].ModemSent.Should().BeEmpty("the key is not one of B's own");
        rig.Send(1, 2, 2).Should().Be(SendResult.Accepted);
        rig.Run(20);
        rig.Nodes[1].ModemSent.Select(m => m.Kind).Should().Equal(ModemSentKind.Announcement);
        rig.Stations[0].LocatedNow(S(2)).Should().Be(2);
    }

    [Fact]
    public void An_Own_Address_Is_Not_Everyone_Or_Empty()
    {
        var station = new Station(new Random(1));
        station.Invoking(s => s.AddOwnAddress(LinkAddress.Everyone)).Should().Throw<ArgumentException>();
        station.Invoking(s => s.AddOwnAddress(default)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Declaring_An_Address_The_Host_Has_Sent_From_Changes_Nothing()
    {
        static List<SimRequest> Exchange(bool declare)
        {
            using SimRig rig = Nothing(2);
            rig.RunTo(6);
            rig.Send(2, 1, 200).Should().Be(SendResult.Accepted);
            rig.Run(14);
            rig.Send(1, 2, 99).Should().Be(SendResult.Accepted);
            rig.Run(14);
            if (declare)
            {
                rig.Stations[0].AddOwnAddress(S(1));
                rig.Stations[1].AddOwnAddress(S(2));
            }

            for (int i = 0; i < 4; i++)
            {
                rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
                rig.Run(8);
                rig.Send(2, 1, 201 + i).Should().Be(SendResult.Accepted);
                rig.Run(8);
            }

            return [.. rig.Nodes[0].Requests, .. rig.Nodes[1].Requests];
        }

        Exchange(declare: true).Should().Equal(Exchange(declare: false));
    }

    [Fact]
    public void A_Path_That_Goes_Quiet_Keeps_The_Address_And_The_Queued_Datagrams_Go_Addressed_When_It_Returns()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        OwnTheAddress(rig, 2);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.Run(12);
        rig.Channel.Link(a, b).Gain = 0;
        rig.Channel.Link(b, a).Gain = 0;
        long queriesBefore = rig.Stations[0].QueriesSent;
        for (int k = 0; k < 7; k++)
        {
            rig.Send(1, 2, 10 + k).Should().Be(SendResult.Accepted);
            rig.Run(10);
        }

        rig.Stations[0].LocatedNow(S(2)).Should().Be(2, "the address stays located while the path is queried");
        rig.Stations[0].QueriesSent.Should().BeGreaterThan(queriesBefore, "the station asks with queries");

        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        rig.Run(40);
        b.Received.Last().Addressing.Should().Be(Addressing.ToThisStation, "the address was never forgotten");
        b.Received.Any(r => r.Data.SequenceEqual(SimRig.Datagram(16, 30))).Should().BeTrue("the datagrams still queued when the path came back were delivered");
        b.Transmitted.Should().BeEmpty("B's host sent nothing");
    }

    [Fact]
    public void A_Station_Whose_Host_Has_Never_Sent_From_The_Address_Does_Not_Answer()
    {
        SimRig rig = Nothing(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 100).Should().Be(SendResult.Accepted);
        rig.Run(20);
        b.Received.Should().ContainSingle().Which.Addressing.Should().Be(Addressing.ForAddressNotYetLocated);
        b.ModemSent.Should().BeEmpty();
        b.Transmissions.Should().BeEmpty();
        rig.Stations[0].LocatedNow(S(2)).Should().Be(0);
        rig.Stations[1].ReportsOwedCount.Should().Be((0L, 0L, 0L));
    }

    [Fact]
    public void No_Report_Is_Sent_For_A_True_Broadcast_Or_For_A_Key_That_Is_Not_The_Stations_Own()
    {
        SimRig rig = Nothing(2);
        SimNode b = rig.Nodes[1];
        OwnTheAddress(rig, 2);
        rig.RunTo(6);
        rig.Send(1, LinkAddress.Everyone, 1).Should().Be(SendResult.Accepted);
        rig.Run(14);
        rig.Send(1, LinkAddress.FromAscii("NOBODY"), 2).Should().Be(SendResult.Accepted);
        rig.Run(14);
        b.Received.Select(r => r.Addressing).Should().Equal(Addressing.ToEveryone, Addressing.ForAddressNotYetLocated);
        b.ModemSent.Should().BeEmpty();
        b.Transmissions.Should().BeEmpty();
    }

    [Fact]
    public void The_Announcement_Is_Covered_When_The_Far_Host_Replies_From_The_Address_Inside_The_Wait_And_The_Address_Is_Still_Learned_From_The_Reply()
    {
        SimRig rig = Nothing(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        OwnTheAddress(rig, 2);
        rig.RunTo(6);
        rig.Send(1, 2, 110).Should().Be(SendResult.Accepted);
        while (b.Received.Count == 0)
        {
            rig.Run(0.1);
        }

        // B's host answers at once, from the address named in For, as an acknowledgement would be: the reply goes in the first slot and carries the key in its From.
        rig.Stations[1].Send(SimRig.Datagram(200, 30), S(1), S(2), LinkProtocol.NoLayer3, new HostTag(200), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(20);
        b.ModemSent.Should().BeEmpty("the reply carried the address, so no announcement was needed");
        rig.Stations[1].ReportsCovered.Should().BeGreaterThan(0);
        a.Received.Should().ContainSingle().Which.From.Should().Be(LinkAddress.FromKey(S(2).Key));
        rig.Stations[0].LocatedNow(S(2)).Should().Be(2, "learned from the reply's From, as from any burst");
        rig.Stations[1].AnnouncementsOwed.Should().Be(0);
    }

    [Fact]
    public void A_Reply_From_A_Different_Address_Does_Not_Cover_The_Announcement()
    {
        SimRig rig = Nothing(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        OwnTheAddress(rig, 2);
        LinkAddress other = LinkAddress.FromAscii("S2-OTHER");
        rig.RunTo(6);
        rig.Send(1, 2, 110).Should().Be(SendResult.Accepted);
        while (b.Received.Count == 0)
        {
            rig.Run(0.1);
        }

        rig.Stations[1].Send(SimRig.Datagram(200, 30), S(1), other, LinkProtocol.NoLayer3, new HostTag(200), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Run(20);
        b.ModemSent.Select(m => m.Kind).Should().Equal(ModemSentKind.Announcement);
        rig.Stations[0].LocatedNow(S(2)).Should().Be(2);
        rig.Stations[0].LocatedNow(other).Should().Be(2);
    }

    [Fact]
    public void A_Third_Station_That_Overhears_The_Announcement_Learns_The_Address_Too()
    {
        SimRig rig = Nothing(3);
        OwnTheAddress(rig, 2);
        rig.RunTo(6);
        rig.Send(1, 2, 110).Should().Be(SendResult.Accepted);
        rig.Run(20);
        rig.Nodes[1].ModemSent.Select(m => m.Kind).Should().Equal(ModemSentKind.Announcement);
        rig.Stations[2].LocatedNow(S(2)).Should().Be(2, "C decoded the announcement, which is a burst to A, and learned the address from its From as from any burst");
        rig.Nodes[2].Received.Select(r => r.Addressing).Should().Equal(Addressing.ForAddressNotYetLocated);
    }

    [Fact]
    public void A_Lone_Report_From_A_Third_Station_While_A_Flood_Is_Outstanding_Binds_Nothing()
    {
        // The fault found in the first form of the answer, which bound the address of an outstanding flood to whoever sent the next lone report. In miniature, from the path-cut scenario: A sends a flood for an address nobody owns (X) and a datagram
        // to C that asks for a report; C's lone report reaches A while the flood is outstanding. X must not end up at C, and no datagram for X may go to C.
        var rig = new SimRig(3, locates: (i, j) => i == 1 && j == 3);
        LinkAddress x = LinkAddress.FromAscii("NOBODY-HAS-THIS");
        SimNode a = rig.Nodes[0];
        rig.RunTo(6);
        rig.Stations[0].Send(SimRig.Datagram(1, 20), x, S(1), LinkProtocol.NoLayer3, new HostTag(1), priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.Stations[0].Send(SimRig.Datagram(2, 20), S(3), S(1), LinkProtocol.NoLayer3, new HostTag(2), reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Stations[0].Send(SimRig.Datagram(3, 20), x, S(1), LinkProtocol.NoLayer3, new HostTag(3)).Should().Be(SendResult.Accepted);
        rig.Run(40);
        rig.Nodes[2].ModemSent.Should().Contain(m => m.Kind == ModemSentKind.Report, "C reported to A");
        a.PathReports.Should().Contain(p => p.Address == S(3), "A heard it");
        rig.Stations[0].LocatedNow(x).Should().Be(0, "a report cannot say what it answers");
        a.BurstsSent.Where(b => b.Address == x).Should().OnlyContain(b => b.Dest == 0, "every datagram for X went to everyone");
    }

    [Fact]
    public void A_Count_Of_Zero_Announces_An_Address_And_Is_Skipped_When_The_Burst_Has_Datagrams()
    {
        using var rig = new ReceiveRig(0);
        var got = new List<ReceivedEvent>();
        rig.Station.Received += e => got.Add(e);
        uint announced = LinkAddress.FromAscii("ANNOUNCED").Key;
        uint real = LinkAddress.FromAscii("REAL").Key;
        byte[] Runs(params (uint Key, byte Protocol, int Count)[] runs)
        {
            var bytes = new byte[runs.Length * PayloadCodec.RunBytes];
            for (int i = 0; i < runs.Length; i++)
            {
                PayloadCodec.WriteRun(runs[i].Key, runs[i].Protocol, runs[i].Count, bytes.AsSpan(i * PayloadCodec.RunBytes));
            }

            return bytes;
        }

        var b = new StreamBuilder().Silence(1.2);

        // An announcement: no datagrams, one run of count 0.
        b.Add(TestBurst.Data(7, 1, 12, [], new PayloadPrelude(false, FirstList.Old(77), false, null), 0, 12, noFrom: true, extra: [new ExtensionItem(PayloadCodec.FromTag, Runs((announced, 0, 0)))]));
        b.Silence(1.0);

        // A burst with datagrams and a run of count 0 in front of, and between, the runs that hold them: the datagrams are still attributed correctly.
        b.Add(TestBurst.Data(8, 1, 12, [[1, 1], [2, 2], [3, 3]], new PayloadPrelude(false, FirstList.Old(77), false, null), 1, 12, noFrom: true,
            extra: [new ExtensionItem(PayloadCodec.FromTag, Runs((announced, 0, 0), (real, LinkProtocol.Ip, 2), (announced, 0, 0), (real, LinkProtocol.Arp, 1)))]));
        b.Silence(2.5).Noise(0.01, 3);
        rig.Push(b.ToArray(), () => 4800);
        rig.Finish();

        got.Select(e => (e.Datagram.Span[0], e.From?.Key, e.Protocol)).Should().Equal(((byte)1, real, LinkProtocol.Ip), ((byte)2, real, LinkProtocol.Ip), ((byte)3, real, LinkProtocol.Arp));
        rig.Station.LocatedNow(LinkAddress.FromAscii("ANNOUNCED")).Should().Be(8, "learned from the first announcement at 7, then from the second burst's run at 8: the latest wins");
        rig.Station.LocatedNow(LinkAddress.FromAscii("REAL")).Should().Be(8);
    }
}
