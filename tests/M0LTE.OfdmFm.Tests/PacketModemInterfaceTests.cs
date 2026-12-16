using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Proves a station implements the neutral host interface: a two-station exchange whose operations and events
/// go through IPacketModem references, on the simulated channel.
/// </summary>
public class PacketModemInterfaceTests
{
    [Fact]
    public void Two_stations_exchange_datagrams_through_IPacketModem_references()
    {
        var rig = new SimRig(2);
        IPacketModem a = rig.Stations[0];
        IPacketModem b = rig.Stations[1];
        var receivedByA = new List<ReceivedEvent>();
        var receivedByB = new List<ReceivedEvent>();
        var sentByA = new List<TransmittedEvent>();
        var sentByB = new List<TransmittedEvent>();
        var dropped = new List<DroppedEvent>();
        a.Received += receivedByA.Add;
        b.Received += receivedByB.Add;
        a.Transmitted += sentByA.Add;
        b.Transmitted += sentByB.Add;
        a.Dropped += dropped.Add;
        b.Dropped += dropped.Add;

        a.Capabilities.Should().Be(ModemCapabilities.AdaptiveModem);
        b.Capabilities.Should().Be(ModemCapabilities.AdaptiveModem);
        a.SetIdentity("M0S1").Should().Be(IdentityResult.Accepted);
        b.SetIdentity("M0S2").Should().Be(IdentityResult.Accepted);
        a.Cancel(new HostTag(99)).Should().Be(0);
        a.NowSeconds.Should().Be(0);

        rig.RunTo(6);
        a.NowSeconds.Should().Be(6.0);

        byte[] toB = SimRig.Datagram(1, 30);
        byte[] toA = SimRig.Datagram(2, 30);
        a.Send(toB, SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1)).Should().Be(SendResult.Accepted);
        rig.Run(8);
        b.Send(toA, SimRig.Address(1), SimRig.Address(2), LinkProtocol.NoLayer3, new HostTag(2)).Should().Be(SendResult.Accepted);
        rig.Run(12);

        receivedByB.Should().ContainSingle();
        receivedByB[0].Datagram.ToArray().Should().Equal(toB);
        receivedByB[0].Protocol.Should().Be(LinkProtocol.NoLayer3);
        receivedByB[0].Addressing.Should().Be(Addressing.ToThisStation);
        receivedByB[0].From.Should().Be(LinkAddress.FromKey(SimRig.Address(1).Key));
        receivedByB[0].QualityDb.Should().NotBeNull();

        receivedByA.Should().ContainSingle();
        receivedByA[0].Datagram.ToArray().Should().Equal(toA);
        receivedByA[0].From.Should().Be(LinkAddress.FromKey(SimRig.Address(2).Key));

        sentByA.Should().ContainSingle().Which.Tag.Should().Be(new HostTag(1));
        sentByB.Should().ContainSingle().Which.Tag.Should().Be(new HostTag(2));
        dropped.Should().BeEmpty();
        a.Snapshot().Should().ContainSingle(s => s.Address == SimRig.Address(2));
        b.Snapshot().Should().ContainSingle(s => s.Address == SimRig.Address(1));
    }
}
