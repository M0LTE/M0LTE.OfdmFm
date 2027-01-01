# M0LTE.OfdmFm

An adaptive OFDM modem for the audio path of an FM radio, for .NET.

**To run it on your own radios, start with the user guide: <https://m0lte.github.io/M0LTE.OfdmFm/>.** This README is for people building the modem into their own software.

Every burst names its own format in its header, so a receiver needs no setting to decode it. There are 2048 standard formats, from four low edges, sixteen top edges and 32 rate steps, up to about 70 kbit/s on a 25 kHz FM channel, with first contact at 0.25 kbit/s. A short probe at first contact measures the audio band a path passes, and stations tell each other over the air what rate the path supports. The protocol is in [docs/adaptation-protocol.md](docs/adaptation-protocol.md), and the header is specified for implementers in [docs/burst-header.md](docs/burst-header.md).

The design of the live station, and what has been built of it so far, is in [docs/station-design.md](docs/station-design.md).

What the modem is for, and what every change to it is judged against, is in [docs/design-goals.md](docs/design-goals.md).

## Install

```sh
dotnet add package M0LTE.OfdmFm
```

## State

In trial on real radios. While the version is 0.x the API will still change ([docs/versioning.md](docs/versioning.md)), and so may the on-air format: run the same release at both ends of a link. Version 0.9.0 has a new on-air format and does not work with 0.8.x, so both ends must be upgraded together. 0.10.0 works on air with 0.9.0.

What is here:

- **The waveform.** Render and receive bursts in any of the 2048 formats, pinned to a prototype by test vectors.
- **The rate rules.** What a station measures, what it recommends to a sender, and what it chooses to send at.
- **The 0.9.0 on-air format** (#158). Header version 1, and format numbers made of a low edge, a top edge and a rate step: 2048 formats in all. A short probe at first contact measures the path; the station learns both edges and fits its tones to the audio band each radio passes. A receiver reads a clipped start as a slow key-up and the sender lengthens its lead-in by itself. Not compatible with 0.8.x.
- **A live station** (`Station`). It takes a continuous audio stream and a host's datagrams and does the rest: finds and decodes bursts, measures the path with the probe at first contact, fits the tones to the band the path passes, decides when it may transmit, picks the rate for each neighbour, tells other stations what their path supports and hears the same back, identifies itself, picks its own on-air number, and learns where the host's link addresses live. It has no threads, no clock and no I/O of its own: a host pushes audio in and is called back.
- **The occupied-bandwidth cap** (0.4.3, packet-net/pdn-soundmodem#887; held at every deviation from 0.9.0, #164). The one setting: an ITU 99 percent occupied bandwidth in kHz. The station holds every transmission to it, at any transmit deviation the station knows of, including the probe, and announces its per-top-edge limits and its calibrated deviation to neighbours; the Morse identification is held to it too in pdn-soundmodem. The table and the figures are in [docs/occupied-bandwidth.md](docs/occupied-bandwidth.md).
- **Adaptive drive** (0.5.8, packet-net/pdn-soundmodem#887, slice 3). The mechanism is in the code but off by default (`Station.AdaptiveDriveOnByDefault` false), so every station behaves exactly as 0.5.7; the drive proofs pass with it on in their own tests. When on, the receiver advises 0 to +3 dB of extra drive, one decibel at a time, and raises it only after two trials that each gain; it bars a drive that does not and takes a rise back after a failure. Above 0 the burst is rendered with the peak lab's per-symbol clip and filter; 0 is byte for byte as before. [docs/adaptive-drive.md](docs/adaptive-drive.md).
- **Carrier sense from the receiver's audio** (0.3.5; the floor follows the receive level since 0.9.0, #169). Where the radio gives no carrier indication, the station also hears a carrier in the receiver's own hiss going quiet, from the edge, so that it stops keying into the time burst detection takes. The floor follows the receive level up and down, so an open squelch is enough and no carrier wiring is needed. Receive audio that stops below 10 kHz, such as a handheld's speaker connector, is listened to lower down (0.10.0, #205). A receiver with no usable hiss floor is left to detection alone.

How far it has been tried:

- The waveform and the rate rules ran between two real radios as a prototype, from a strong signal down to about -124 dBm.
- The live station has run between pairs of real FM radios on a bench since November 2026, under the `pdn-ofdm` tool, the pdn-soundmodem daemon and a packet.net node, carrying AX.25 transfers in both directions.
- On 25 December 2026, two short bench runs of 0.9.0 on two Tait TM8110 radios through attenuators gave about 61 kbit/s both ways at about -78 dBm, and 33.5 kbit/s both ways at about -100 dBm (19.8 kbit/s under an 11 kHz cap). The 70 kbit/s format was not chosen in either. Everything else about 0.9.0 is simulation.
- In simulation it runs two and three stations on a simulated FM channel, with a hidden station, interference part-way through a burst, a path cut and restored, and soaks of several minutes. Nothing is delivered twice, nothing is lost without the host being told, and no station gets stuck.
- The receiver has been replayed over short captures of real-radio bursts, from a narrow, sloping data port through a flat IQ tap to a transmitter at full drive; the corpus and the baselines it holds are in [docs/real-radio-corpus.md](docs/real-radio-corpus.md).
- It has not yet had a long run over a real antenna path between other people's stations; that is what the current trial is for. The simulated channel's model of what an FM receiver does when signals overlap is an assumption, not a measurement.

The design, and what each step found, is in [docs/station-design.md](docs/station-design.md); addressing is in [docs/station-numbers.md](docs/station-numbers.md). What a station did and why, line by line, for diagnosing a flow, is in [docs/trace.md](docs/trace.md). What the simulated channel does between unlike radios (narrow receivers, a cut transmitter, lost key-ups and deafness) is in [docs/unlike-radios.md](docs/unlike-radios.md). The short real-radio captures the tests replay, and how to add one, are in [docs/real-radio-corpus.md](docs/real-radio-corpus.md).

Extracted from [pdn-soundmodem](https://github.com/packet-net/pdn-soundmodem); see [PROVENANCE.md](PROVENANCE.md).

| Type | What it is |
| --- | --- |
| `BurstRenderer` | Header and payload to 48 kHz audio samples. |
| `BurstFinder`, `HeaderReader` | Finds burst starts in a capture, then reads a burst's header. |
| `PayloadReceiver`, `TrackedReceiver` | Receive a burst's payload; the tracked one also follows a far station's sample clock through the burst. |
| `BurstHeader`, `BurstHeaderCodec`, `StandardFormats` | The header, its 55-bit form, and the format list. |
| `PayloadCodec` | Packs datagrams into a payload and unpacks them; packs and unpacks an identification burst's payload (callsign, capability word, items). |
| `LinkAdaptation`, `StandardFormats.Recommend` | What a station remembers about each station it hears, the format it recommends to each, and the format it chooses to send at; and which format a measured quality supports. A host drives it and passes the time in. |
| `Station` | The live station, one per radio channel: its sample clock, `Push` and `Skip`, reception (`RunOne`, `RunPending`, `DeliverResults`; events `Received`, `PathReport`, `LinkState`), the channel (`SetExternalBusy`, event `ChannelBusy`, and the occupancy over the last minute and ten minutes: event `ChannelOccupancyReported`, `ChannelOccupancy`), the transmit request handshake with the audio layer (`TransmitStarted`, `TransmitEnded`, `TransmitRefused`), the count of bursts dropped from the decode queue (`BurstsDropped`), and the host's operations (`AddOwnAddress`, `Send`, `Cancel`, `Snapshot`; events `Transmitted`, `Dropped`, `Congestion`), all by link address, and identification (`IdentificationDue`, `ModemSent`, `Identified`). One audio thread plus any number of worker threads; the thread rules are in the class's documentation. |
| `IPacketModem`, `ModemCapabilities`, `LinkAddress` (1 to 32 opaque bytes, and its 4-byte `Key`), `HostTag`, `SendPriority`, `SendResult`, `IdentityResult`, `DropReason`, `LinkKnowledge`, `LinkProtocol`, `Addressing`, host `*Event` types | The host interface, from the `Packet.ModemHost` package. `Station` implements `IPacketModem` and reports `ModemCapabilities.AdaptiveModem`. |
| `Interleaver`, `Constellation`, `Demapper` | The pieces of the chain, usable on their own. |

The `M0LTE.OfdmFm.Hosting` namespace has `LinkTuner`, with `LinkView` and `Tuning`, turns what the modem says about a link into its window and acknowledgement timer. The tuner takes one host frame's byte size as an input, so the AX.25 sizes stay with the caller.

## Build and test

Needs the .NET 10 SDK.

```sh
dotnet test
```

The long tier of the tracked-receiver tests is off by default; set `SM_MASK_GATE=1` to run it.

To time the tracked receiver on a dense burst and on the longest low-rate burst, run `SM_BENCH=1 dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- -class M0LTE.OfdmFm.Tests.TrackedReceiverBenchmark`; it prints figures and asserts none. `SM_DUMP=<file>` (with `SM_DUMP_FULL=1` for the long synthetic bursts) writes everything the tracked receiver finds, bit for bit, so two builds can be compared.

## Example

```csharp
using M0LTE.OfdmFm;

// Transmit: pack a datagram, pick the shortest burst of a format that carries it, render it.
int format = StandardFormats.MostRobust;
byte[] payload = new byte[256];
int length = PayloadCodec.Pack(null, new[] { new ReadOnlyMemory<byte>(datagram) }, payload);
int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
var header = BurstHeader.Data(sender: 1, destination: 0, format, symbols, burstNumber: 0);
var renderer = new BurstRenderer();
float[] audio = new float[renderer.SamplesFor(format, symbols)];
renderer.RenderData(header, payload.AsSpan(0, length), audio);

// Receive: find the burst, read its header, receive the payload.
FormatOpening opening = StandardFormats.Describe(format).Opening;
BurstCandidate found = BurstFinder.Find(audio, opening).Single();
var headerReader = new HeaderReader();
headerReader.TryRead(audio, found.Index, opening, out BurstHeader read);
var receiver = new PayloadReceiver();
byte[] received = new byte[PayloadReceiver.PayloadRoom(read)];
PayloadReceiveResult result = receiver.Receive(audio, found.Index, read, headerReader.Bits, received);
PayloadCodec.TryUnpack(received.AsSpan(0, result.PayloadBytes), toEveryone: true, out _, out DatagramReader datagrams);
```

A host sends a datagram through a station (inline, so the example needs no worker threads). The host gives the station its callsign first: a station with none receives and never transmits. The audio layer's part is the three calls that follow the request:

```csharp
var station = new Station(new Random(1), runJobsInline: true);
station.SetIdentity("M0LTE");                           // the callsign it identifies with; until it has one the station only listens. It picks its own station number then: the host never sees one
var peer = LinkAddress.FromAscii("G9XYZ");
var me = LinkAddress.FromAscii("M0LTE-1");              // an address of the host's own: datagrams are sent from it, and the station learns from it where this host is
station.AddOwnAddress(me);                              // say which addresses are this host's, so that others can find it before it has sent anything

long id = 0;
ReadOnlyMemory<float> audio = default;
station.TransmitRequest += r => (id, audio) = (r.Id, r.Samples);
station.Transmitted += e => Console.WriteLine($"tag {e.Tag.Value} went at {e.RateBitsPerSecond} bit/s");

SendResult accepted = station.Send(datagram, peer, me, LinkProtocol.NoLayer3, new HostTag(1));
float[] input = new float[4800];                        // the radio's audio, 0.1 s at a time (silence here)
while (sent.Count == 0)                                 // a station that has not identified identifies first: the first request is its identification, the datagram's follows it
{
    while (id == 0) station.Push(input);                // the station listens for 5 s first, then asks to transmit
    long playing = id;
    id = 0;
    station.TransmitStarted(playing, station.SampleCount); // play audio.Span to the radio, and say when it began ...
    for (long left = audio.Length; left > 0; left -= input.Length)
    {
        station.Push(input.AsSpan(0, (int)Math.Min(left, input.Length)));
    }

    station.TransmitEnded(playing, station.SampleCount); // ... and when it ended: Transmitted is raised here for a datagram
}
```

Identification (a licence condition, so the station does it by itself). Before a transmission of its own accord (datagrams, an announcement, a notice about a station number) a station that has not identified in the last fifteen minutes sends its identification burst, and the transmission follows it without a fresh wait. A lone report goes first and the identification follows it. There is no Morse tail: the identification burst is the whole identification. A host that sends the callsign in Morse sends it as a transmission of its own; `IdentificationDue` is raised once each time an identification falls due. A host that is stopped and started again within fifteen minutes tells the station how long ago it last identified with `SetLastIdentification(secondsAgo)`, before the first transmission; the moment to write down is `ModemSent` with kind `Identification`, raised as the burst goes on air.

The modem works at 48 kHz. These examples run as tests, `ReadmeExampleTests`.

## Licence

AGPL-3.0-or-later. See [LICENSE](LICENSE) and [PROVENANCE.md](PROVENANCE.md).
