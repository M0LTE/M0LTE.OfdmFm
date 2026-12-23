# The on-air change for #158: band edges in the format number, and a probe

Status: proposal, second draft after an adversarial review (recorded at the end). Nothing here is built. It becomes part of `docs/adaptation-protocol.md` when it is.

It is one on-air break, version 1 of the header. Compatibility with version 0 does not matter (Tom, 23 December 2026).

## Goals

1. A payload uses the tones a path really carries: it can start above the first tone and end between today's bands.
2. A receiver measures the band a sender can use, instead of guessing above the first-contact band and learning edges from lost bursts.
3. Every burst still decodes cold: from its header and the fixed tables in the protocol document, with no per-link state.

It is built in two parts with their own evidence: the band edges first, then the probe.

## Part 1: the format number

Eleven bits: low edge (2), top edge (4), rate step (5). `number = 512 * low + 32 * top + step`.

| Field | Values, as transform bins (23.4375 Hz each) |
|---|---|
| Low edge | 0: bin 9 (211 Hz, the first tone), 1: bin 13 (305 Hz), 2: bin 17 (398 Hz), 3: bin 21 (492 Hz) |
| Top edge | 0 to 15: last bin 341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42 (8000, 6500, 5750, 5000, 4500, 4000, 3500, 3000, 2750, 2500, 2250, 2000, 1750, 1500, 1250, 1000 Hz) |
| Rate step | the 32 rungs as now: information bits a tone, and from that the constellation, code rate and drive |

- The tables are defined by bin, not by hertz, so no comparison against a rounded frequency can drop a tone.
- The payload's tones are every bin from the low edge's bin to the top edge's last bin. The fewest is 22 (492 to 1000 Hz).
- Every combination means something: 2048 formats. Version 0's 256 formats are the ones with low edge 0 and one of the eight old tops; their payloads are bit for bit what they were.
- The opening follows from the top edge as now (up to 1.5 kHz, up to 3 kHz, full band) and always starts at the first tone. It is levelled to the payload as now.
- The first-contact format is unchanged in content and is number 416 (low 0, top 1.5 kHz, step 0). It was 192.
- Information bits: the step's bits a tone, times tones, times payload symbols, rounded down to a whole byte. Coded bits: tones times constellation bits times symbols.
- "One step slower" is the same edges, one rate step down. At step 0 it is the most robust format, unless this format is already slower than that, as now.
- The most robust format for a neighbour with a learned low edge is step 0 at 1.5 kHz with that low edge, not number 416, which would spend power on tones that path does not carry. Towards everyone, and for first contact, it is 416.
- A raised low edge shortens the longest burst at step 0 (352 bytes at 1.5 kHz falls to 327, 302 or 277). A format slower than first contact is never recommended, and the host's "what fits" figure follows the format in use, as now.

### The header, version 1

| Field | Bits | Change |
|---|---|---|
| Version | 2 | now 1 |
| Burst type | 3 | unchanged |
| Sender | 6 | unchanged |
| Destination | 6 | unchanged |
| Format | 11 | was 8. In a report: the format recommended. |
| Probe follows | 1 | new, used by part 2; sent as 0 until then |
| Length | 6 | unchanged |
| Burst number | 4 | unchanged |
| Check | 16 | CRC over the 39 bits before it |

55 bits through the same header code: 0.33 dB of header reach by rate, 0.2 to 0.3 dB by the cost measured when it last grew. If #153 finds header reach limits the modem, the probe bit moves into three of the four spare burst types (data, report and identification "with probe") and the header is 54 bits.

The data prelude stays two bytes: its flag byte has three spare bits, which carry the top three bits of the recommended format.

### Rules that change with the format number

These must land before the recommender may choose anything beyond the 256 old formats.

- **Dead tones count as nothing.** Below the bits table's first point (-10 dB) a tone's bits are the first entry times the linear ratio of its signal to -10 dB. A tone marked "not detected" (part 2) is zero.
- **Evidence is kept by rate step, not by rate.** There are 1873 distinct rates where there were 253, on average 0.24% apart. "Has this rate worked", the cap after a failure, the hold and the retry are counted on the rate rounded to the 13% step. The cap and the hold sit at least one full step under the rate that failed. The current recommendation is kept unless the new one is a full step faster or the current one has lost its margin. A drop report is sent only for a fall of a full step. Drive trials group by rate step and opening.
- **The header must hold too.** A format is recommended only if its opening's tones, by the estimate, carry the header with the margin. This is what stops a recommendation whose opening cannot be found through a wall (#152's stuck link), and it works from the first measurement.
- **Top edge**, restated in frequency. Passband level L: the median over 0.5 to 2.5 kHz. For a candidate top f, G is the median of the 8 tones ending at f, and A the median of the tones from 1.2f to 1.4f (at least 6 measured, otherwise the burst says nothing about f; above 5.75 kHz, the top 6 or more measured tones above 1.1f). The band is the widest f with G within 14 dB of L; it is an edge if A is at least 3 dB under L and at least 6 dB under G. A tilt of 6 or 12 dB an octave gives 2.4 or 4.8 dB over that span and does not qualify. Two proposals agree if their tops are within a ratio of 1.3; the narrower is taken.
- **Widening** goes straight to the widest top within 8 dB of the passband, on three decoded bursts whose openings reach it, or (part 2) two probes. The switched-path test must still widen from 2 to 3 kHz in three bursts.
- **Low edge.** Learned as now, rounded up to a step, and held at the last step (492 Hz) if the cut is higher; the tones above it that are dead count as nothing. It comes down one step when three decoded bursts running show the four tones under it within 8 dB of the passband, measured from the opening with a smoother no wider than those tones.
- **Recommendation.** The fastest format that holds with the margin, payload and header, whose top is no higher than the learned top and whose low edge is no lower than the learned low edge. A top above the learned top is allowed only if the format opens the same way and holds with every tone above the learned top counted as nothing.
- **Bursts that start above the first tone** leave the tones under them unmeasured, as the tones above a payload are now. The estimate does not fill a gap at the bottom from the top of the measured band.
- **Whether the learned top is still needed** once the header rule and dead tones are in is to be measured in this part, not assumed. It stays until the seeds say it adds nothing.

### What else part 1 touches

- Everything sized for eight bands: the Transmit item (tag 4, now sixteen nibbles), the occupied-bandwidth table and its per-band limits (worked out for the new tops by the lab method that produced the present ones, with one run at 492 to 1000 Hz to confirm the low edge does not matter), the opening-band table, and the per-band drive and bar arrays in the adaptation state.
- Footing follows the count of tones between the edges.
- The recommender walks eight times as many formats: its cost is measured on a Pi 4, and formats outside the learned edges are skipped before any arithmetic.
- Timing on 22 tones over 500 Hz tracks drift worse than today's narrowest band: tested on a long burst with a clock offset.
- Vectors: the prototype's payload vectors for the 256 old formats apply, renumbered. The header's vectors and those for new tone sets are generated by this library and frozen, and checked by a small independent model of the tone sets and bit counts.
- Identification bursts go through the classified measurement path, so a failed one cannot clear a hold.

## Part 2: the probe

A probe is P symbols on the tones the sender is permitted to use, sent straight after the last symbol of a burst whose header has "probe follows" set.

- **The symbols** come from a table of their own: constant amplitude with quadratic phases across the tones, each symbol a different cyclic shift. It is chosen for a low peak (about 5.5 dB crest, so it never reaches the peak limit) and for a tested low correlation against all three openings' training, so a station that missed the header does not take the probe for a new burst.
- **The level** is fixed in the protocol: each tone has the power a tone of a full-band symbol has at 3 dB over full drive. It is levelled on its own, outside the burst body's level arithmetic, and never passes through the clip filter. The receiver therefore knows its footing whatever the burst's drive, including on a lone report.
- **The tones** run from the first tone to the top of the widest band the sender's occupied-bandwidth cap permits at that level; with no cap, all 333. A sender whose cap permits no band at that level sends no probe. Tones a sender does not send read as not detected, which is the truth about that sender. With no cap, a probe occupies about 15.6 kHz, as a full-band data burst at that drive does; first contacts and identifications were about 13.3 kHz. A capped station stays within its cap.
- **The burst's extent includes the probe** everywhere an extent is used: the channel hold, the streaming capture, the burst ceiling, the reply waits and turn timing, `SamplesFor` and `ReportSamples`. A report with a probe goes through a receive job and is acted on after its end.

### When a sender probes

- On every burst that asks for a report (first contact, a neighbour that had been forgotten, a report gone stale, a query).
- On a lone report to a neighbour that has never given this station a recommendation, so a one-way exchange still probes both directions.
- On identification bursts (station identifications, not clash notices).
- On the next data burst to a neighbour when no probe has gone to it for five minutes, so a working two-way link, which never asks for reports, still learns that a path has widened.

### What a receiver does with it

- It follows the delay symbol by symbol, as the opening's measurement does, before combining the symbols; without that, two sound cards 50 ppm apart cap an 8 kHz tone near 12 dB over eight symbols.
- Channel from the combined symbols against the known table, noise from their scatter, the noise's own contribution taken out of the channel power, smoothed across neighbouring tones.
- A tone whose signal is under the measurement's detection limit is marked **not detected**. It counts as nothing, is never lifted by movement on other tones, and is cleared only by a later measurement that reaches it.
- The probe is discarded when the burst's loss is classed as sudden, isolated symbols, a hit at the start or flutter, and when it reads more than 3 dB worse than the opening or payload on the tones they share. A probe on a failed burst never raises the estimate.
- Payload and probe of one burst are one measurement for the settling count, and means are compared only on tones present both times.
- Its level must agree with the payload's within 1 dB at every drive and opening (a test), because the failure classification compares an opening with the estimate.
- An edge still needs two agreeing measurements. Probe pairs may be up to twenty minutes apart, since identifications are fifteen.
- The cautious fill above the measured band stays for neighbours with no probe: a capped sender, one known only from overheard data, or a probe that was discarded.

### P

Fixed by measurement from 2, 4 and 6. At the weakest working level the upper tones are far under the noise (about -14 dB at 2.5 kHz, -20 dB at 5 kHz), so no probe of sensible length locates an edge there, and none needs to: no format using those tones holds. The target is about the decision: at levels -12, -8, 0, 8 and 20, the format recommended after one probe is never faster than the true response supports and at most one step slower, on 7 seeds of 8; and edges are within one step at levels where a format reaching that edge would hold. Clock offsets of 0, 50, 100 and 950 ppm are part of the test.

## Order of building

1. Header version 1, the tables, renderer and receiver for any first tone, footing, dead tones, evidence by rate step, the header rule, vectors. The recommender still picks only the 256 old formats.
2. The rules on sixteen tops and four low steps, and the recommender across all 2048; the eight-band tables and the cap.
3. The probe: table, rendering, extents, measuring, trust rules, the sending rules, P.

Each is judged on seeds 1 to 8 against the one before, including the band-limited and wide-audio cases.

## For Tom to see

With no bandwidth cap set, every first contact and identification gains a short tail about 15.6 kHz wide where the whole burst was about 13.3 kHz. That is no wider than the full-band data bursts the modem already sends on a strong path, and a station with a cap stays inside it.

## Review record

First draft reviewed adversarially on 23 December 2026. Twelve blocking points, all taken: the probe's drive was unknowable on a lone report; it broke the bandwidth cap; it reused the opening's training and looked like a new burst; its place in the level and clip arithmetic was undefined; using it on failed bursts contradicted the loss rules; undetected tones could be lifted later; widening above 3 kHz could not happen on a working link; step-at-a-time learning broke pinned behaviour; 2048 rates scattered the evidence the hold depends on; the target for P could not be met; averaging without timing correction capped the top tones; a low cut above 492 Hz left no format. Also taken: the header rule in place of relying on the learned top, the two-byte prelude, building the edges before the probe, and the non-blocking points on queries, means, the first exchange, bottom-up measurement, eight-band arrays, the most robust format, small payloads and identifications.
