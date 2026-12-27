# ADR 0002: The modem stops where the link layer starts

Status: proposed, 27 December 2026, awaiting Tom's acceptance.

## Context

A bench trial (#214) ran connected transfers between two handhelds on Raspberry Pi 4s. The link ran at 7 to 10 kbit/s on air and the transfer managed 1.9 to 2.8, about a third. The causes found:

- A link layer that waited out its timer, about 13 s, after a burst was not decoded. Fixed in the tool's link (packet-net/pdn-soundmodem#1127).
- The sender's next burst colliding with the receiver's answer, because the answer turn did not grow with the burst. Seen only in trial builds with bursts over 4 s. Fixed in 0.10.2 (#215).
- A 2.5 s burst ceiling inherited from the prototype, so turnarounds take much of the time.
- A rate report sent alone, delaying the answer behind it.
- Rate advice that climbs until a burst fails, drops a long way and climbs again.
- A receiver that finishes decoding after the burst has ended: about half a second on a Pi 4 for the shorter bursts, longer for longer bursts and faster formats.

The last is at heart a flow-control problem, and the temptation is to solve it inside the modem. The link layer above already has flow control. Design goals 26 to 28 and docs/adaptation-protocol.md ("what the modem must not do") say not to build it twice; this record turns that into a test for the work ahead.

## Decision

**1. Ship what we have.** The first on-air build is the current design with the fixes already merged. The Raspberry Pi 4 stays supported. In Tom's words: "we ship with what we've got, with roadmapped improvements".

**2. Keep the boundary.** The modem carries datagrams, measures the path, chooses formats and shares the channel. Acknowledgement, retransmission, windows, sequencing and flow control belong to the link layer: AX.25 in the tool, in the packet.net node, and in whatever stack uses the service's port. Every change must pass this test:

> The modem may tell the host facts, and may time its own access to the channel. It may not decide to resend a host's datagram, hold or reorder datagrams to make up for loss, or acknowledge on the host's behalf.

The facts it tells today are: a burst has left (`Transmitted`) or was heard and not decoded (`BurstNotDecoded`); a burst is arriving or has finished; the channel is busy; the rate each way, the bytes one burst holds and the expected reply wait (`LinkState`, from `ReplyWait`); and whether its own queue can take more (`Congestion`).

Some things already sit near the line:

- **The answer turn** keeps the channel clear for the station just spoken to. It is channel access: it does not know whether an answer is owed or what is in it.
- **Holding an answer** for up to 250 ms lets the host's datagrams share one burst. It never outlasts the turn, and it waits for the host, not for the far end.
- **`LinkTuner`** works out a window and an acknowledgement timer. It is arithmetic on the facts, and the link layer owns and applies both.
- **The query** is the closest. When a station goes silent, the modem holds its datagrams while it asks, at most six times, whether the path is still there, then sends them. It asks about the path, not about delivery, and resends nothing. It should not grow further.

**3. Judge each improvement against that test** before designing it.

## Roadmap

Not commitments. Each needs its own design and bench proof.

| Improvement | Side of the boundary |
| --- | --- |
| **A burst ceiling above 2.5 s**, perhaps set by recent failures and by who else is waiting. The answer turn and `LinkTuner`'s own copy of the ceiling must change with it: the review on #214 found the turn too short for an 8 s burst above about 18 kbit/s on a Pi 4. | Modem: channel access. |
| **Prompt answers from a slow receiver.** Hand up datagrams as they decode, so an acknowledgement can go out for what has arrived so far. This needs an on-air change: today one interleaver and one check cover the whole burst, so nothing can be handed up until all of it is in. | Modem delivers sooner. The acknowledgement stays the link layer's. |
| **Running ahead:** more than one burst in flight before an answer. It costs later rate feedback and more to resend after a loss, and reverses the earlier decision that a window is never more than one burst. | Link layer. The modem only advises. |
| **Decoder speed.** Profile on a Pi 4: the hot path, and better use of the cores (it already uses several). Buffering hides latency, but not a decoder slower than real time. | Modem, internal. |
| **Stations saying how fast they decode**, instead of assuming a Pi 4. It would fit packet-net/pdn-soundmodem#883, which does not list it yet. | Modem: a fact, used for the turn and the reply wait. |
| **Rate advice that settles:** remember a format that just failed, a shallower first drop, a calmer opening rate (#214, items 6 and 7). | Modem: format choice. |
| **The report riding on the host's answer.** In progress (#216). | Modem: its own report and its own timing. |
| **The remaining stalls after a lost burst** (packet-net/pdn-soundmodem#1128). The packet.net node already acts on a lost data burst or a plain lost acknowledgement, but not on every case the tool now covers. | Link layer. |

## Consequences

- The first build will not reach the on-air rate on connected transfers. Trial builds with longer bursts and the lost-burst fixes managed 2.3 to 5.3 kbit/s on the same radios.
- A host with no link layer of its own gets no delivery guarantee from the modem.
- Some gains will need work in two places, the modem to state a fact and the link layer to use it, and arrive later for it.
- Accepting this also answers packet-net/pdn-soundmodem#836, repeats inside the modem, with no.
