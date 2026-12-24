# The on-air change for #158: band edges in the format number, and a probe

Status: proposal, fourth draft, cleared to build by the reviewer after two adversarial reviews and a check (recorded at the end). The probe's length, detection limit and smoothing width stay open for measurement. Nothing here is built. It becomes part of `docs/adaptation-protocol.md` when it is.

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
- The most robust format is 416 for every neighbour, and it is always allowed as the fallback whatever low edge has been learned. Its payload has more than 10 dB in hand at the point a link is lost (#153), so the power it spends on tones a path does not carry is not what limits it.
- A format slower than first contact is never recommended. The host's "what fits" figure follows the format in use, as now.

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
- **Evidence is shared between near neighbours, not kept per exact rate.** There are 1873 distinct rates where there were 253, on average 0.24% apart, so "has this rate worked" counted per rate would scatter. A format's evidence (worked, failed, recently decoded) is the sum over formats whose rate is within half a rate step (about 6%) of its own and whose rate step number differs by at most one. No grid is used: a grid would put 9.80 and 8.77 kbit/s, the pair the hold was built around, in one bucket. This pools no pair among the 256 old formats, so behaviour is unchanged until new formats are in use. The counts are aged as now (halved at 64), triggered by a format's own count and halving only its own counts, since shared groups overlap. Format 416 never adds to any other format's evidence. A burst whose opening was missed is not a failure of anything.
- **The cap and the hold after a failure.** The cap is the faster of one rate step down within the failed format's own edges and the fastest rate at least half a step under the failure that has decoded in the last 30 s. The hold is the faster of one rate step down and the fastest rate at least half a step under the failure that has worked. When each applies is as now, including no hold at all when nothing under the failure has worked. (On the bench 9.80 failed and 8.77, 10.6% under it, worked: that must stay allowed.)
- **When the recommendation changes.** It is replaced when it is no longer allowed (a cap, a hold, a narrowed edge, new transmit limits), when it loses its margin, or when another format is at least 3% faster on two bursts running, which is today's step-up rule with a floor under it; except while settling (a neighbour's first three measurements, and the first three after a 30 s gap), when it may rise at once, as now. A drop report is sent only when the recommendation has fallen a full rate step from what the neighbour was last told, so small falls add up and none is reported alone.
- **Drive trials** group bursts by drive and opening, not by format number.
- **The header must hold too.** A format is recommended only if its opening's tones, by the estimate, carry the header with 3 dB in hand (a fixed 3 dB, not the steered margin, which payload failures can raise to 12 dB and a missed header never moves). The sum is the two-bit row of the bits table over the opening's tones, times its header symbols, against a requirement measured for each opening at 55 bits (about 178 for the full band; the other two to be measured). Tones not yet measured use the cautious fill, not zero, or a link that has only measured to 1.5 kHz could never be offered a wider opening. This rule narrows the cases in which an opening cannot be found; it does not close #152's stuck link by itself, which also needs the finder limited to the opening's band and a fallback that changes the opening when bursts go unanswered (both in #158).
- **Top edge**, restated in frequency. Passband level L: the median over 0.5 to 2.5 kHz. For a candidate top f, G is the median of the 8 tones ending at f, and A the median of the tones from 1.2f to 1.4f; where the burst's measurement stops short of 1.4f, A is its top six or more measured tones above 1.1f, and with fewer than six the burst says nothing about f. The band is the widest f with G within 14 dB of L; it is an edge if A is at least 3 dB under L and at least 6 dB under G. A tilt of 6 or 12 dB an octave gives 2.4 or 4.8 dB over that span and does not qualify. Two proposals agree if their tops are within a ratio of 1.5 (today's widest gap between neighbouring bands); the narrower is taken. Tests that name a band for a sloping curve may land one step away from today's; each such change is listed in the pull request.
- **Widening** goes straight to the narrowest of the tops that three decoded bursts running each show within 8 dB of the passband (openings that reach it), or (part 2) that two probes show on tones they detected. A probe's "not detected" figure is an upper limit and is never evidence that a tone is open. The switched-path test must still widen from 2 to 3 kHz in three bursts.
- **Low edge.** One measure both ways: the median of a step's first four tones. It is raised, when the lowest tones measured are 15 dB under the passband, to the lowest step whose four tones are within 12 dB of the passband, or to the last step (492 Hz) if none is; two agreeing bursts as now. It is lowered one step when three decoded bursts running show the four tones of the step below within 8 dB of the passband, measured from the opening with a smoother no wider than those tones. Because both directions judge the same four tones, a cut between steps settles on one step and stays there.
- **Recommendation.** The fastest format that holds with the margin, payload and header, whose top is no higher than the learned top and whose low edge is no lower than the learned low edge. A top above the learned top is allowed only if the format opens the same way and holds with every tone above the learned top counted as nothing. A sender's own announced limit is not learned as the path's edge.
- **Bursts that start above the first tone** leave the tones under them unmeasured, as the tones above a payload are now. A gap at the bottom of the estimate is not filled from the top of the measured band: until measured, those tones count as nothing.
- **Whether the learned top is still needed** once the header rule and dead tones are in is to be measured in this part, not assumed. It stays until the seeds say it adds nothing.

### What else part 1 touches

- Everything sized for eight bands: the Transmit item (tag 4, now sixteen nibbles), the occupied-bandwidth table and its per-band limits (worked out for the new tops by the lab method that produced the present ones, with one run at 492 to 1000 Hz to confirm the low edge does not matter), the opening-band table, and the per-band drive and bar arrays in the adaptation state.
- Footing follows the count of tones between the edges.
- The recommender walks eight times as many formats: its cost is measured on a Pi 4, and formats outside the learned edges are skipped before any arithmetic.
- Timing on 22 tones over 500 Hz tracks drift worse than today's narrowest band: tested on a long burst with a clock offset.
- Counting dead tones as nothing changes the margin and recommendation figures that `StandardFormatsRecommendTests` pins to the prototype; those vectors are regenerated from this library and the change recorded, deliberately. The recorded rule scenarios replayed in `LinkAdaptationTests` may move too, through dead tones and the change rule; each that does is listed with the reason.
- Vectors: the prototype's payload vectors for the 256 old formats apply, renumbered. The header's vectors and those for new tone sets are generated by this library and frozen, and checked by a small independent model of the tone sets and bit counts.
- Identification bursts go through the classified measurement path, so a failed one cannot clear a hold. A failure at 416 sets no cap when a faster rate has decoded in the last 30 s.

## Part 2: the probe

A probe is P symbols on the tones the sender is permitted to use, sent straight after the last symbol of a burst whose header has "probe follows" set.

- **The symbols** come from a table of their own: random phases, as training has, with rows chosen for a low peak and for a tested correlation under 0.2 against each of the three openings' training (the level at which a station holds the channel; unrelated symbols of this size already reach about 0.14), so a station that missed the header does not take the probe for a new burst.
- **The level** is fixed in the protocol: each tone has the power a tone of a full-band symbol has at full drive. It is levelled on its own, outside the burst body's level arithmetic, never passes through the clip filter and never reaches the peak limit. The receiver therefore knows its footing whatever the burst's drive, including on a lone report. A low-peak sweep 3 dB hotter was built and measured first; it reads the path as well, but it is wider than a first contact over short windows (14.9 kHz against 12.9 over one symbol at 5.85 kHz deviation, 12.8 against 7.3 at 3 kHz), where this probe is as wide as the first-contact burst itself at every window length (within 0.2 to 0.4 kHz). The price is the first choice of format after one probe at the two weakest levels (about 14 percent slower at level -8 and 25 to 29 percent at -12, nothing from level 8 up), which later bursts correct.
- **The tones** run from the first tone to the widest top the sender's occupied-bandwidth cap permits; with no cap, all 333. What a cap permits comes from a table of the probe's own measured occupied bandwidth, for each of the sixteen tops and each calibrated deviation, taken over the widest window of any length and alignment, with the cap's usual guard. A payload's row of the cap table must not be used: the first probe built (a sweep) read up to 4 kHz over the payload row on narrow tops and short windows, because at a fixed level a tone a narrow probe has a high crest. A sender whose cap permits no top sends no probe. Tones a sender does not send read as not detected, which is the truth about that sender. With no cap, a probe occupies about 12.4 kHz over the whole probe and about 13.1 kHz over the worst single-symbol window (5.85 kHz deviation, simulation), which is what a first-contact burst occupies (12.2 and 12.9); first contacts and identifications do not grow. A capped station stays within its cap.
- **The burst's extent includes the probe** everywhere timing uses an extent: the channel hold, the streaming capture, the reply waits and turn timing, `SamplesFor` and `ReportSamples`. The 2.5 s burst ceiling, and so the room a host is told a burst has, covers the opening and payload only; a probe adds up to 0.26 s on top, so a host that fills a burst exactly is not pushed into a second one. A report with a probe goes through a receive job and is acted on after its end.

### When a sender probes

One rule: a probe goes on the next data burst or report to a neighbour (never a sounding) if no probe has ever been sent to it, or no report has come from it since the last probe sent to it (a recommendation in a data prelude counts as a report), or five minutes have passed since that probe, or the format it recommends has risen three rate steps since then; and on every station identification (not clash notices), which counts as a probe sent to every neighbour.

That covers first contact, a forgotten neighbour, a query, and a lone report to a station that has told us nothing; it keeps a working two-way link, which never asks for reports, measured every five minutes; it re-measures a link that has recovered from a fade without waiting; and it stops one-way traffic, which asks for a report on every third burst, from probing each time. A neighbour that never reports back is probed every five minutes only, once its queries have been given up.

### What a receiver does with it

- It follows the delay symbol by symbol, as the opening's measurement does, before combining the symbols; without that, two sound cards 50 ppm apart cap an 8 kHz tone near 12 dB over eight symbols.
- Channel from the combined symbols against the known table, noise from their scatter, the noise's own contribution taken out of the channel power, smoothed across neighbouring tones.
- A tone whose signal is under the measurement's detection limit (a stated figure above the noise's own contribution, fixed with P) is marked **not detected**. In the margin arithmetic it counts as nothing. In the edge tests it has the value of the detection limit, as an upper bound, so a weak but wide path whose upper tones sink under the limit is not taken for a wall. It is never lifted by movement on other tones and is cleared only by a later measurement that reaches it; the three-step rule above is what brings that measurement promptly when a path recovers.
- The probe is measured from the tracked end of the payload (or of the header, in a lone report), not from the found start plus the nominal length, and with the receive window's slack (one figure, `ReceiveWindow.Slack`); after a long payload the nominal position is wrong by enough to cost 5 to 13 dB at ordinary clock offsets.
- The probe is discarded when the burst's loss is classed as sudden, isolated symbols, a hit at the start or flutter, and when it reads more than 3 dB worse than a decoded payload on the tones they share and noise, not ringing, limits those tones. It is not compared with the opening, whose own estimate reads 1 to 5 dB over a good probe.
- A decoded payload's figure outranks the probe's on tones both measured, and a probe never raises those tones. The common footing does not hold where a filter's ringing limits a tone: there the ratio does not rise with transmit power, so a probe sent at one level predicts too much for a format sent at a higher one. A probe on a failed burst never raises the estimate; on tones with no estimate it is taken less 3 dB, as a failed opening is now.
- Payload and probe of one burst are one measurement for the settling count, and means are compared only on tones present both times.
- Its level must agree with a payload's where noise is the limit: the mean within 0.6 dB and single bursts within 1.5 dB on 95 percent, at every drive and opening (a test). No figure is set where ringing is the limit. The failure classification's own comparison of an opening with the estimate takes a flat 3 dB off the opening, which is wrong for the narrow openings (they read about 1.0 to 1.4 dB over, the full band about 3.2 dB); it is corrected to a measured offset for each opening and drive in the rules slice.
- An edge still needs two agreeing measurements. Probe pairs may be up to ten minutes apart, matching the forget. A measurement in between that reaches past the proposed edge and contradicts it cancels the first; one that merely does not reach it does not.
- The cautious fill above the measured band stays for neighbours with no probe: a capped sender, one known only from overheard data, or a probe that was discarded.

### P

Six symbols; four is defensible (it costs about 2 to 8 percent of delivered rate at the weakest levels, nothing measurable from level 0 up, and saves 88 ms). The detection limit is 6 dB over the noise's own share and the smoothing is over 11 tones, both from measurement (PR #161 and its review).

At the weakest working level the upper tones are far under the noise, so no probe locates an edge there, and none needs to: no format using those tones holds. The target is stated in true margin, since with 2048 formats a quarter of a percent apart an unbiased estimate is "faster by a hair" much of the time: with 3 dB asked, from level 0 up the format chosen after one probe has at least 2 dB of true margin on 99 percent of probes, under 1.5 dB on no more than 1 in 1000, and never under 0, and is within one rate step slower on 95 percent; at levels -8 and -12, at least 2 dB on 95 percent of the probes that were measured and never under 0. (Restated after the second review of the groundwork: over 7200 probes a row the least seen at levels 0 and 4 was 0.8 dB, so "never under 2 dB" was not a claim any length of probe could carry.) The target means something only where noise is the limit; on a low cut or a wall the test is whether the first pick decodes, and that is tested by decoding. The chosen formats must also really decode with part 1's rules in place, which the true response alone does not guarantee on a walled path (the learned top and the header rule are what protect it). No fixed bias is put on the probe's figures. Clock offsets of 0, 50, 100 and 200 ppm are part of the test, on narrow probes as well as full width. At a steady 950 ppm the payload's own tracking ends in the wrong place, so the probe would be measured in the wrong place: a probe is discarded when the tracked clock offset over the burst is beyond 300 ppm, and the cautious fill is used instead. (950 ppm was seen as drift across a first transmission after key-up, not as a steady offset between two sound cards.)

## Order of building

1. Header version 1, the tables, renderer and receiver for any first tone, footing, vectors (the wire format); then dead tones, evidence shared between near neighbours, the cap, hold and change rules, and the header rule. The recommender still picks only the 256 old formats.
2. The rules on sixteen tops and four low steps, and the recommender across all 2048; the eight-band tables and the cap.
3. The probe: table, rendering, extents, measuring, trust rules, the sending rules, P.

Each is judged on seeds 1 to 8 against the one before, including the band-limited and wide-audio cases.

## For Tom to see

With no bandwidth cap set, every first contact and identification gains a short tail about as wide as the first-contact burst itself (12.8 kHz over its widest symbol against 12.9 kHz). A station with a cap stays inside it.

## Review record

First draft reviewed adversarially on 23 December 2026. Twelve blocking points, all taken: the probe's drive was unknowable on a lone report; it broke the bandwidth cap; it reused the opening's training and looked like a new burst; its place in the level and clip arithmetic was undefined; using it on failed bursts contradicted the loss rules; undetected tones could be lifted later; widening above 3 kHz could not happen on a working link; step-at-a-time learning broke pinned behaviour; 2048 rates scattered the evidence the hold depends on; the target for P could not be met; averaging without timing correction capped the top tones; a low cut above 492 Hz left no format. Also taken: the header rule in place of relying on the learned top, the two-byte prelude, building the edges before the probe, and the non-blocking points on queries, means, the first exchange, bottom-up measurement, eight-band arrays, the most robust format, small payloads and identifications.

Second review, the same day: the wire format of part 1 was found ready; ten further points on the rules and the probe, all taken in this draft. Four of them corrected advice from the first review: a cap a full step under a failure would have forbidden the rate the bench showed working (now half a step); evidence in buckets would have merged the two rates the hold separates (now shared between near neighbours with no grid); a full-step hysteresis would have cancelled the gain from finer edges (now 3% on two bursts); and the per-neighbour most robust format contradicted the rule against formats slower than first contact (dropped). Also taken: the first-contact format never lends evidence; the top-edge rule works from a burst that stops at 3 kHz and agrees within a ratio of 1.5; the low edge uses one measure both ways so it cannot flap; an undetected tone is an upper bound in edge tests; a probe after a three-step rise; the probe outside the burst ceiling; a ten-minute pair age; one sending rule in place of four; and the header rule's claim softened, since it does not close the stuck link alone.

Check of the third draft: three sentences corrected (the cap uses rates decoded in the last 30 s and the hold rates that have worked; the settling exception; what counts as a report for the probe rule) and six smaller clarifications. The reviewer's verdict: both parts ready to build with those edits, no further review of the text needed.

The probe's groundwork (PR #161) and its adversarial review, the same day, changed part 2 in these ways: the target for the probe's length is restated in true margin; six symbols, a 6 dB detection limit and 11-tone smoothing are fixed by measurement; the probe is measured from the tracked end of the payload; it is compared with a decoded payload only, never the opening; a decoded payload outranks it on shared tones; the level-agreement requirement is 0.6 dB in the mean and 1.5 dB for single bursts where noise is the limit; and the learned top is kept, since on a walled path the true response alone picks formats that do not decode. A claim in the groundwork that a low-peak sweep is blind to a filter's ringing was shown to be an artefact of the footing and is not adopted; a random-phase probe was built and predicted payloads no better. (The sweep was later dropped all the same, for its width on narrow tops: the probe is random phases at full drive.)

After the groundwork's fixes: the probe becomes random phases at full drive in place of a low-peak sweep 3 dB hotter, so that a first contact or identification is no wider than it is today (the owner's preference is that a signal does not grow); and a probe is discarded beyond 300 ppm of tracked clock offset.

The second review of the groundwork (same PR) added these rules:

- **A tone is detected on its own power.** Smoothing must not carry a sender's last tones onto tones it did not send: unsent tones past a narrow sender's edge read 12 to 27 dB and moved the pick wider than the sender on most probes. The measurer tests each tone's own unsmoothed power before calling it detected.
- **A station fitting a recommendation to its own limits keeps the margin.** When the recommended format is wider than the sender may send, the sender chooses from the neighbour's reported tone figures the fastest format inside its own limits that holds the margin, not the one nearest in rate. If it has no tone figures it takes one step down in its own edges per step of width lost.
- **A lone report that carries a probe carries the sender's limits too**, so the receiver never recommends on tones the sender cannot use.
- **One measurement never narrows anything.** Noise alone passes for a probe about once in 120; two agreeing measurements are needed before a probe narrows an edge.
- **A discarded probe counts as not sent** when the report that comes back shows it was not measured, so the sender does not wait five minutes on it.
- **A format never reaches past the edge the probe shows.** After a probe, the top recommended is no wider than the widest top whose edge the probe shows open on detected tones (the top edge rule, with "not detected" as an upper limit). In that test an undetected tone counts as nothing at the edge (the eight tones ending at the top), and the passband it is compared with is the median over detected tones only. (Read any other way the rule protects nobody: with undetected tones standing at their limit, a narrow sender fills so little of the passband that every top looks open.) A median of eight is hardly touched by stray detections far out, which defeat "the last detected tone". Why: on a 34-tone sender whose limit is not known, picks one top wider than the sender were the shortfall at levels 0 to 8 (0.5 to 1.2 percent under 2 dB); about three quarters of those rested on a tone or two just past the edge still reading as weakly detected, the rest on dead tones. With the rule, 0.03 to 0.07 percent. The rule costs rate where the path, not the sender, is the limit: about 2 to 11 percent at levels -8 to 4 on the first pick, recovered as payloads are decoded. With this rule the lone report needs no limits item, and the rule above about it is withdrawn.
- **The target at the weakest levels** is stated per thousand, not as "never": at -8 and -12, at least 2 dB on 95 percent of measured probes and under 0 on no more than 1 in 1000 (seen: least -1.07 dB, a handful in thousands).

**The 1.5 kHz opening is six training symbols and four header symbols** (was six and three; one symbol, 44 ms, longer). An earlier version of this section took the fourth header symbol from the training (five and four, the same length); see the note of 24 December below for why that was reversed. The measurement behind it: With the receiver's timing and detector faults fixed, the header is what stops a first contact, by 1.6 to 2.4 dB in the simulator and about 1 dB of carrier to noise on the realistic link; a fourth header symbol in place of a training symbol recovers 0.8 to 1.0 dB (about 0.5 dB on the realistic link) for no airtime, the same within measurement as adding a symbol. Moving the header's tones off the low edge was measured and rejected. The 3 kHz and full-band openings are being measured the same way.

**Decisions of 24 December**, after the reviews of the detector, timing, rules, wire format, training symbols and carrier sense work:

- **Six and four, not five and four.** With the payload's timing fixed, the header is plainly what stops the slow formats (on the realistic link the payload decodes 200 of 200 where the whole chain manages 103), so the fourth header symbol is wanted. But a training symbol fewer cost more than it first looked: three times the noise candidates, a noise threshold over the detector's 0.18 floor, full-band bursts raising a 1.5 kHz candidate on 71 percent, the channel held after a Morse carrier, and 220 ms of opening instead of 264 to survive a slow key-up and to show that a start was cut. 44 ms on bursts of half a second to two and a half is cheap. The 3 kHz and full-band openings stay three and two, and one and one.
- **A cut opening is read honestly.** A radio slow to key loses the start of its burst; the opening's quality and the path estimate come only from the training symbols that arrived, and a cut start is recognised as one. The lead-in then grows by the existing rule. (Whether the receiver also tells the sender is to be measured.)
- **An opening already found on a record is never barred by silence.** Silence after working contact is an outage, not a wall.
- **Formats that use the fallback's own opening are exempt from the header refusal**, at first contact's drive or more.
- **A format a host names that the cap does not allow is refused.**
- **The report-into-probe pair and the sounding are judged as whole transmissions**, as the cap is defined, not slice by slice.
- **"Version 0" in the tests means the whole old on-air shape**: old header, old training rows, six and three.

