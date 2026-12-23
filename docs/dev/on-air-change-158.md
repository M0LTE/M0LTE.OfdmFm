# The on-air change for #158: band edges in the format number, and a probe at first contact

Status: proposal for adversarial review. Nothing here is built. It becomes part of `docs/adaptation-protocol.md` when it is.

It is one on-air break, version 1 of the header. Compatibility with version 0 does not matter (Tom, 23 December 2026); a version 0 station is not catered for.

## Goals

1. A payload uses the tones a path really carries: it can start above the first tone and end between today's bands.
2. A receiver knows the whole band after the first exchange, by measuring it, instead of guessing above the first-contact band and learning edges from lost bursts.
3. Every burst still decodes cold. A station that has never heard either end reads any burst from its header and the fixed tables in the protocol document. No per-link state is needed to decode.

## The format number

Eleven bits: low edge (2), top edge (4), rate step (5). `number = 512 * low + 32 * top + step`.

| Field | Values |
|---|---|
| Low edge | 0: 211 Hz (bin 9, the first tone), 1: 305 Hz (bin 13), 2: 398 Hz (bin 17), 3: 492 Hz (bin 21) |
| Top edge | 0 to 15: 8000, 6500, 5750, 5000, 4500, 4000, 3500, 3000, 2750, 2500, 2250, 2000, 1750, 1500, 1250, 1000 Hz |
| Rate step | the 32 rungs as now: information bits a tone, and from that the constellation, code rate and drive |

- The payload's tones are every bin from the low edge's bin up to the last bin at or below the top edge.
- Every combination means something: 2048 formats. The 256 formats of version 0 are the ones with low edge 0 and a top that was one of the eight bands; their payloads are bit for bit what they were.
- The opening follows from the top edge as now: up to 1.5 kHz for tops of 1.5 kHz and under, up to 3 kHz for tops of 3 kHz and under, otherwise full band. The opening always starts at the first tone, whatever the low edge. It is levelled to the payload as now (scaled by the square root of payload tones over opening tones).
- The first-contact and most robust format is unchanged: low edge 0, top 1.5 kHz, rate step 0.
- Information bits in a burst: rate step's bits a tone, times tones, times payload symbols, rounded down to a whole byte. Coded bits: tones times constellation bits times symbols. The payload code and interleaver already take any pair of sizes.
- "One step slower" stays within the same edges. "Faster" and "slower" across edges go by rate, as now.

Why these steps: on the measured and modelled radios (#154) sixteen tops and four low edges come within about two points of an exact fit; the low steps matter more than extra tops, and a ninth top needs the fourth bit anyway.

## The header, version 1

In the order sent:

| Field | Bits | Change |
|---|---|---|
| Version | 2 | now 1 |
| Burst type | 3 | unchanged |
| Sender | 6 | unchanged |
| Destination | 6 | unchanged |
| Format | 11 | was 8. In a report: the format recommended. |
| Probe follows | 1 | new |
| Length | 6 | unchanged |
| Burst number | 4 | unchanged, including the report's flag bits |
| Check | 16 | CRC over the 39 bits before it, same polynomial |

55 bits, from 51, through the same header code (it has room for 90). By the cost measured when the header last grew (9 bits for 0.5 to 0.75 dB) this is about 0.2 to 0.35 dB of header reach. Whether header reach is what limits the modem at all is being measured (#153); if it is, that work decides whether these four bits must be paid for elsewhere.

The data prelude's "recommended format" grows from one byte to two.

## The probe

A probe is P training symbols on all 333 tones, sent straight after the last symbol of a burst (after the payload; after the header in a lone report), when the header's "probe follows" bit is set. The symbols are the first P rows of the training table. They are sent at the burst's own drive and with the same total power as its other symbols.

- **When a sender sets it**: on every burst that asks for a report (first contact, a neighbour that had been forgotten, a report gone stale, a query), and on every identification burst. Nothing else. So both directions of a new link are probed in the first exchange, and stations that only overhear identifications already hold a picture of the path.
- **What a receiver does with it**: the channel on each tone from the mean of the P symbols against the known training, the noise from their scatter about it, smoothed across neighbouring tones as the opening's measurement is. That is a quality figure for every tone, put on the common footing for a full-band symbol at that drive, and fed to the path estimate as a measured burst that reaches the whole band. It is used whether or not the burst's payload decoded, provided the header was read.
- **P**: to be fixed by measurement at weak signal, from 2, 4 and 8 (44 ms each). The target is that at the weakest level at which first contact works, the edges read from one probe are within one step of the truth on at least 7 seeds of 8.
- **Trust**: a probe is one measurement. It replaces the guess above the measured band at once (so the recommendation stops leaning on tones that are not there), but an edge still needs two agreeing measurements at least two seconds apart, as now. A probe and a later wide burst, or two probes, can be the pair.
- **Other stations**: one that is not the destination holds the channel for the probe as it does for the rest of the burst.

What it removes: the estimate above the first-contact band being filled in at 20 dB a decade (#139); edges learned only by losing wide bursts; widening that stops at 3 kHz because no opening sees higher; the stuck link of #152.

## The receiver's rules

- **Estimate**: unchanged in form, a figure for every tone. Tones a probe has measured are no longer filled in.
- **Top edge**: learned on the sixteen steps. The principle is unchanged and must still hold in the tests that pin it today: a step in the response is an edge, a tilt is not, a weak signal is not, a burst that does not reach above an edge says nothing about it. The present test compares adjacent bands, which are now 250 Hz apart below 3 kHz, so it has to be restated in terms of frequency (how far the response falls over a fixed span above the candidate edge) and not in terms of the next step.
- **Low edge**: learned as now and rounded up to a step. It can come back down: every opening starts at the first tone, so a decoded burst's opening measures the tones under the edge, and three decoded bursts running that show them within reach lower it one step; a probe counts as one of them. This mirrors the top edge's widening rule.
- **Widening the top**: as now from openings up to 3 kHz. Above that, two agreeing measurements that reach there (probes or wide bursts) widen it, the same evidence narrowing needs.
- **Recommendation**: the fastest format with the margin, among those whose top is no higher than the learned top and whose low edge is no lower than the learned low edge. A format whose top is above the learned top may be recommended only if it opens the same way and still holds with every tone above the learned top counted as carrying nothing.
- **Dead tones count as nothing.** The margin arithmetic holds a tone at the bits table's first entry (about 0.1 bit) however weak it is. Below the table's first point a tone's bits must fall with its signal.
- **Cold starts**: a fresh record, one after the ten-minute forget and one after a restart hold no edges and no estimate; the first burst to such a neighbour asks for a report and so carries a probe. An estimate built only from a first-contact burst now also holds that burst's probe.

## What else changes

- **The Transmit item (tag 4)** carries a drive limit for each of eight bands. It needs sixteen (eight bytes), and the occupied-bandwidth cap's per-band limits have to be worked out for the new tops by the method that produced the present ones. The low edge does not change the occupied bandwidth materially.
- **Footing**: the power a tone gets follows the count of tones between the edges.
- **Vectors**: the prototype's payload vectors for the 256 old formats still apply, renumbered. The header's vectors, and vectors for formats with a raised low edge or a new top, are generated by this library and frozen, and checked by a small independent model of the tone sets and bit counts.
- **Public API**: a format stays an integer; `FormatSpec` gains the low edge and first tone; `StandardFormats.Count` is 2048.
- **Hosts and docs**: the trace text, `pdn-ofdm`'s run log and the user guide say a rate and a band where they now give a format number alone.

## Order of building

1. Header version 1 with both new fields, the format tables, renderer and receiver for any first tone, footing, the margin fix for dead tones, vectors. No rule changes: the recommender still only picks the 256 old formats.
2. The probe: rendering, measuring, feeding the estimate.
3. The rules: learning on sixteen tops and four low steps, the low edge coming down, widening from probes, recommending across all 2048.
4. The cap's tables and the Transmit item.

Each is judged on seeds 1 to 8 against the one before.

## Open points for the reviewer to attack

- Is one bit for the probe the right signalling, against a burst type or tying it to "report wanted" implicitly?
- Does a probe at the first-contact format's drive (6 dB over, into the peak limit) measure the upper tones honestly, given the clipping products it puts there?
- Can the probe's tail collide with the reply turn or the channel-access timing?
- Does anything in the cold-start list still guess?
- Is the learned top still needed once every tone is measured, or is it now only a second opinion that can disagree with the estimate?
- Does a raised low edge hurt the opening's levelling or the receiver's channel estimate at the payload's first tone, where the opening still has tones below it?
