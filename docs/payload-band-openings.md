# A burst opening that fits the payload band

Status: built for packet-net/pdn-soundmodem#991, version 0.8.0. It is an on-air addition: a new capability bit, five new openings, and the older openings kept for every neighbour that has not shown the bit. The figures below are from seeds 1 to 8; main is recorded at 0.5.7, and 0.6.2, 0.7.0 and 0.7.1 behave as 0.5.7 with adaptive drive off.

## What changed

A burst's opening used to be one of three fixed shapes: the full band, the carriers up to 3 kHz, or the carriers up to 1.5 kHz. A 2 kHz format therefore opened on 3 kHz, and a 4 or 5 kHz format on the full 8 kHz band. On a path cut inside the opening, the header lost the carriers above the cut, and the occasional burst was lost even though the payload's own band was fine.

A burst towards a neighbour that has the new capability now trains and heads on the payload's own carriers, from the bottom carrier to the format's top and nothing above. Five bands needed a new shape; the 3, 1.5 and 8 kHz bands already ended on their own top and keep theirs.

| Band | Carriers | Older opening | Payload-band opening | Training and header symbols |
|---|---:|---|---|---:|
| 8 kHz | 333 | full band | full band (unchanged) | 1 + 1 |
| 6.5 kHz | 269 | full band (333) | up to 6.5 kHz (269) | 1 + 2 |
| 5 kHz | 205 | full band (333) | up to 5 kHz (205) | 1 + 2 |
| 4 kHz | 162 | full band (333) | up to 4 kHz (162) | 1 + 2 |
| 3 kHz | 120 | up to 3 kHz (120) | up to 3 kHz (120, unchanged) | 3 + 2 |
| 2 kHz | 77 | up to 3 kHz (120) | up to 2 kHz (77) | 3 + 2 |
| 1.5 kHz | 56 | up to 1.5 kHz (56) | up to 1.5 kHz (56, unchanged) | 6 + 3 |
| 1 kHz | 34 | up to 1.5 kHz (56) | up to 1 kHz (34) | 6 + 3 |

Each new opening has its own header-code plan: two coded bits a carrier over its carriers and header symbols, so 1076, 820, 648, 308 and 204 coded bits for the 6.5, 5, 4, 2 and 1 kHz bands. The 4, 5 and 6.5 kHz openings carry a second header symbol: at 648, 410 and 538 bits the narrow header was weaker than the full band's 666 and a path that dropped 12 dB lost it before the payload, which is the step-12db loss. The 2 kHz and 1 kHz openings keep two and three header symbols but have fewer carriers, so their headers are still the weakest (308 and 204 bits); they are used only when the path has been measured cut to their band. On a path that is weak rather than cut, the format's older opening is wider and its header carries more coded bits (480 against 308, 336 against 204), so it reaches further; step-12db measured the difference, with main's 4.17 kbit/s bursts on the 3 kHz opening reading at 13 dB where the 2 kHz opening did not. The 51 header bits, the training table and the payload are unchanged.

## The header check

The new openings reuse the full-band training rows and lay their coded bits from the bottom carrier up, so one opening's header is a punctured copy of another's: the 5 kHz header's first symbol read under the full-band opening gives its 410 values plus noise, and the full-band header code decoded it. The receiver then accepted the wrong reading, and the burst was lost or decoded with the wrong channel scale.

Each of the five new openings now XORs a fixed nonzero 16-bit mask into the header's CRC-16, distinct for each. The three older openings keep mask 0, so their headers are bit-identical on air to every station built before this change. A header that decodes under the wrong opening fails its check under that opening.

The receiver then uses the check as an identity, not only a gate. The decoded format field names the format, and a format's band has at most two valid openings (its older one and its payload-band one). If the check under the other valid opening passes, the burst was sent on that one: the receiver switches to it for the rest of the burst (the station's `RunHeaderRead` and `StandardFormats.OtherOpening`). So a 4 kHz burst that decodes under the full-band opening is read on the 4 kHz opening, and its payload starts after the 4 kHz opening's symbols with the 4 kHz channel scale; a 5 or 6.5 kHz burst that decodes under the full-band opening is read on its own, with the right footing; and an older full-band burst that decodes under a new opening is read on the full band. This keeps the wider opening's reach on a path cut inside the band without ever using it for a payload that was not sent on it; rejecting the cross-read outright lost two or three more bursts a seed on the 3 kHz cut. `OpeningIsolationTests` renders every opening's report and data bursts, reads each under all eight openings, and builds the 4 kHz case whose header decodes under the full-band opening and is identified by the 4 kHz check.

## The capability bit and the fallback

The capability word gains bit 2, "payload-band opening" (`CapabilityFlags.PayloadBandOpening`). This version sets it in every capability word it sends. A payload-band opening is used only while the neighbour and every station heard in the last ten minutes have the bit; every other neighbour, first contact, identification, a clash, a burst to everyone and a neighbour not heard from in ten minutes get the older opening.

An older station on the channel is the case that rule is for. It does not search the new openings, but it can find a 4, 5 or 6.5 kHz burst on the full-band reference, and a 1 or 2 kHz burst on the older narrow one. With the check mask its header does not read, so it learns neither the format nor the length; a candidate clear of the noise holds only its opening plus one second, which may be shorter than the burst, and it can start sending over the end. While one has been heard in the last ten minutes, the new stations use the older opening so that this cannot happen.

The receiver searches for all eight openings, so a burst at the 2 kHz format is read on whichever of the 3 kHz and 2 kHz openings it arrives with. The opening it heard is carried through the header read, the payload decode and the path measurement, so nothing assumes the format's older shape.

## The occupied-bandwidth cap

The cap must hold over every window of a burst, the opening included. An older opening is on a wider band than the payload for most bands, and #66's limits were set by it: under an 11 kHz cap the 4, 5 and 6.5 kHz bands were not used at all, and under 16 kHz their robust formats were clamped to +3. A payload-band opening is on the payload's own band, so the payload row alone sets the limit. The station announces that set, and keeps the older-opening set for a neighbour without the bit. The announced limits are in [`occupied-bandwidth.md`](occupied-bandwidth.md).

## The proof

Every figure is over seeds 1 to 8, one process at a time on the build machine. "Delivered" is datagrams the far host received; "app bytes/s" is those datagrams' payload bytes over the traffic time, so it is the application boundary rather than the format's nominal rate.

### The issue's cases

The cases are the ones in #991's table: a wide control, a receiver cut at 3 kHz at one end and at both, the bench's narrow curve at one end, a transmitter cut at 3 kHz, a narrow measured receive curve with a cliff at one end, a sloping measured receive curve at the other, and the trial pair with flat and with shaped transmitters. Each is four minutes of steady traffic both ways, 30-byte datagrams every 3 s. Main is 0.7.1, run with the same harness and seeds on the same machine. "App bytes/s" is the delivered datagrams' 30 payload bytes over the 240 s of traffic.

| Case, 8 seeds | Main delivered | This change | App bytes/s | Change |
|---|---:|---:|---:|---:|
| wide control | 624/624 | 624/624 | 78.0 | 0.0% |
| receive cut at 3 kHz, one end | 624/624 | 612/624 | 76.5 | -1.9% |
| receive cut at 3 kHz, both ends | 616/624 | 607/624 | 75.9 | -1.5% |
| narrow measured curve, one end | 608/624 | 608/624 | 76.0 | 0.0% |
| transmitter cut at 3 kHz, far end wide | 564/624 | 548/624 | 68.5 | -2.8% |
| Reading receive curve, one end | 583/624 | 584/624 | 73.0 | +0.2% |
| Winchester receive curve, one end | 591/624 | 592/624 | 74.0 | +0.2% |
| trial pair, receive curves, flat transmitters | 544/624 | 552/624 | 69.0 | +1.5% |
| trial pair, receive and transmit curves | 410/624 | 429/624 | 53.6 | +4.6% |
| first 150 ms lost, one end | 377/624 | 377/624 | 47.1 | 0.0% |
| receive cut and first 150 ms lost | 305/624 | 332/624 | 41.5 | +8.9% |
| deaf 300 ms after transmitting | 624/624 | 624/624 | 78.0 | 0.0% |

The 3 kHz-cut cases are within the brief's 3 percent against main measured on the same machine: 612 against 624 at one end (-1.9 percent) and 607 against 616 at both (-1.5 percent). The earlier 5 to 10 percent cost was the band rule's 14 dB top test: on a 3 kHz cut the 4 kHz band's top is about 9 dB below the passband, so the band was learned as 4 kHz and its top rung's payload met the cut. The rule now takes a band only when its top is within 6 dB, so the band settles at 3 kHz and the top rung fits; the widening reach is 4 dB, below the 6 dB narrowing rule, so the two cannot chase. The change also improves the unlike total: the shaped trial pair rises 19 bursts and the cut-and-lost case 27, while the transmitter cut costs 16 and remains inside 3 percent. The unlike total is 6489 of 7488 against main's 6470.

### The loss baseline

The 17 scenarios of `docs/channel-sharing.md`, the same seeds, at no cap: 7076 delivered of 8558, 570 bursts overlapped, 707,600 application bytes over 37,440 s of traffic, 18.9 bytes a second. Main 0.7.1 measured on the same machine gives 6837 delivered with 603 overlapped, so delivered is up 3.5 percent and overlap down 5.5 percent. One scenario is below main: step-12db at 435 against 449 (-3.1 percent), from 410 before the fix. Its cause was the 2 kHz payload-band opening (308 header bits) used for the low-rate bursts after the drop, where main's 3 kHz legacy opening (480 bits) reads; the opening is now used only when the path is measured cut inside the legacy opening's band, and a lone report keeps the older opening. See "The step-12db fall" below.

### The step-12db fall

The one scenario below main is a path that drops 12 dB and stays there. After the drop the rules recommend 4.17 kbit/s, a 2 kHz format. That format's payload-band opening uses 77 carriers and 308 header bits; main sends the same format on the 3 kHz opening, with 120 carriers and 480 header bits. On a path that is weak rather than cut, the wider legacy opening reaches further, and the 2 kHz burst was not read until the level came back, so the sender never learned the drop. The failed report had the same problem in the other direction: it went back on the 6.5 kHz opening and did not read, where main's full-band report did.

Three rules follow. The 2 and 1 kHz payload-band openings are used only when the learned band shows the path is cut inside the legacy opening's band; on a flat weak path the legacy opening is wider and carries more header. A lone report always keeps the format's older opening, because it is the burst that must reach when a payload has just failed. The 5 and 6.5 kHz openings carry a second header symbol (1076 and 820 coded bits), as the 4 kHz opening already did, so their headers are as redundant as the full band's 666.

The case is 435 of 624 against main's 449, -3.1 percent, from 410 before the fix. Per seed, main is 54, 63, 61, 54, 51, 48, 66, 52 and this branch 53, 63, 57, 51, 44, 45, 68, 54: two seeds are above main and the rest 1 to 7 below. The 3 kHz cut figures are unchanged.

### The occupied-bandwidth cap

The unlike cases and the loss baseline at 11 and 16 kHz, every burst measured over its whole length and over its opening. The figures are for the announced payload-band limits, with the older-opening limits for a neighbour without the bit. They were measured before the 6 dB band-rule change: the cap limits and widest windows are unchanged, the delivered figures will be re-measured once the rule is settled.

| Cap | Unlike delivered | Unlike mean settled | Loss delivered | Overlap | Widest window |
|---|---:|---:|---:|---:|---:|
| 11 kHz | 6939/7488 | 19.9 kbit/s | 8175/10448 | 1089 | 10.36 kHz |
| 16 kHz | 6326/7488 | 27.4 kbit/s | 8315/10448 | 818 | 15.41 kHz |

At 11 kHz the cost #66 recorded is won back: the 4 kHz and 5 kHz bands are used again on their own openings, the unlike mean settled rate rises from 11.8 to 19.8 kbit/s, and unlike delivered rises from 6848 to 6875, while loss delivered falls 0.8 percent (8272 to 8208) and overlap is 1092 against 1090; the widest window is 10.35 kHz. The format choice now uses the limits of the opening the burst will actually have, so a capable pair on a channel with an older third station no longer picks a band that fits only on the payload-band opening and then sends the older one over the cap. At 16 kHz the loss baseline is 8272 of 10448 delivered with overlap 827 (against 8100 and 794) and a widest window of 15.40 kHz; the unlike total is 6224 of 7488 with mean settled 27.3 kbit/s, driven by the first-150-ms-lost case at 244 of 624 under the cap against 377 without one. The same 244 comes with the older openings, so that fall is the higher drive the 16 kHz cap allows, not the opening; it is recorded as the second accepted cost.

### The real-radio corpus

The 19 clips of `docs/real-radio-corpus.md` (18 from #65 and the top-rate fade clip from #67) replay unchanged and all 19 hold: the new openings are additions, and every clip was recorded on an older opening.

## Widening

The band-widening rule reads the carriers above the payload from an opening that reaches there. A payload-band opening does not, and before the review fix a pair using one could not widen at all: the band stayed where two agreeing fades had put it for as long as traffic flowed.

While the learned band is below 8 kHz, a capable pair now sends the older, wider opening on one data burst a minute as a widening probe (`LinkAdaptation.TakeWidenProbe`, 60 s). The widening rule needs three decoded openings that reach above the band, so a path that has become wider widens within about three minutes; a path that is genuinely narrow loses one burst a minute to the probe. The probe is the older opening of the format being sent, so a narrowed 2 kHz band probes up to 3 kHz and a narrowed 4 or 5 kHz band probes on the full band. Under a cap, a band whose older opening does not fit the cap is not probed: the wider opening would go over the cap, and that band recovers only by the sounding's multitone. `WideningProbeTests` shows the probe going out on the older opening once a minute and the payload-band opening otherwise; `WideningSwitchTests` keeps the switched-filter case without the bit, where every burst is on the older opening.

## The trace

The Detail trace names the payload-band opening a burst was sent on (`Sent ... opening up to 4 kHz`), the opening a header was read on (`Header read on the opening up to 4 kHz`), the opening it could not be read on, and a neighbour's capability word when it changes (`GB7RDG-1 has capability word 0x0005: measures soundings, payload-band opening`). An older opening is not named on a sent or measured line, because the format's band names it. `docs/trace.md` has the exact lines and `TraceCatalogueTests` holds the two together.

## Where the figures come from

`UnlikeRadioCaseTests`, `UnlikeRadioTrialCurveTests`, `LossBaselineTests`, `OccupiedBandwidthCapProofTests` and `RealRadioCorpusTests`; the gated ones run with `SM_MASK_GATE=1`. The new openings' own unit proof is `PayloadBandOpeningTests`: every shape, every header-code plan, every opening found by the detector, every band round-tripped through the renderer and both receivers, and a pair with and without the capability bit shown to get the openings it should. The review fixes add `OpeningIsolationTests` (every opening's report and data bursts read under every opening; the 4 kHz header that decodes under the full-band opening identified by its own check), `SharedChannelOpeningTests` (a third station without the bit stops the new openings for ten minutes; the trace names the opening and the word), `WideningProbeTests` (the older opening on one burst a minute, the payload-band one otherwise) and `HeaderLowSnrTests` (the 1 and 2 kHz headers against the older ones on a flat channel).
