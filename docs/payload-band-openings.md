# A burst opening that fits the payload band

Status: built for packet-net/pdn-soundmodem#991, version 0.8.0. It is an on-air addition: a new capability bit, five new openings, and the older openings kept for every neighbour that has not shown the bit. Every figure below is seeds 1 to 8, main 0.7.1 against this branch, both run on the same machine in one session, and every scenario is listed; none was chosen.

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

Each new opening has its own header-code plan: two coded bits a carrier over its carriers and header symbols, so 1076, 820, 648, 308 and 204 coded bits for the 6.5, 5, 4, 2 and 1 kHz bands. The 4, 5 and 6.5 kHz openings carry a second header symbol. The 2 kHz and 1 kHz openings keep two and three header symbols but have fewer carriers, so their headers are the weakest (308 and 204 bits against 480 and 336 on the older openings; `HeaderLowSnrTests` finds them no worse at low signal to noise on a flat channel). They are used only when both directions of the path are cut inside the older opening's band, as set out under "The direction of the narrow-opening rule". The 51 header bits, the training table and the payload are unchanged.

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

### The unlike-radio cases

The cases are the ones in #991's table plus a receiver that is 7, 10 and 13 dB down above 3 kHz (a step in the path that is not a cut). Each is four minutes of steady traffic both ways, 30-byte datagrams every 3 s, 39 each way a seed, 624 offered over the eight seeds. "Mean settled" is the mean of the rate the two directions settled at, over the directions that settled; "not settled" counts the directions of the 16 (two a seed) that never held one rate. Delivered is a light-traffic figure: it shows loss, not capacity, so the settled rate is the capacity figure.

| Case | Offered | Main delivered | Branch delivered | Change | Main mean settled, kbit/s | Branch mean settled, kbit/s | Main not settled | Branch not settled |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| receive cut and first 150 ms lost | 624 | 305 | 332 | +8.9% | 4.7 | 7.0 | 8/16 | 7/16 |
| deaf 300 ms after transmitting | 624 | 624 | 624 | +0.0% | 70.4 | 70.4 | 0/16 | 0/16 |
| receive cut at 3 kHz, one end | 624 | 624 | 612 | -1.9% | 52.3 | 47.9 | 0/16 | 0/16 |
| receive 7 dB down above 3 kHz, one end | 624 | 619 | 619 | +0.0% | 70.4 | 70.4 | 0/16 | 0/16 |
| narrow measured curve, one end | 624 | 608 | 608 | +0.0% | 70.4 | 70.4 | 8/16 | 8/16 |
| trial receive curve B, one end | 624 | 591 | 592 | +0.2% | 70.4 | 70.4 | 8/16 | 8/16 |
| trial receive curve A, one end | 624 | 583 | 584 | +0.2% | 70.4 | 70.4 | 8/16 | 8/16 |
| trial pair, receive and transmit curves | 624 | 410 | 429 | +4.6% | 8.4 | 8.8 | 13/16 | 14/16 |
| trial pair, receive curves, flat transmitters | 624 | 544 | 552 | +1.5% | 0.0 | 14.4 | 16/16 | 8/16 |
| first 150 ms lost, one end | 624 | 377 | 377 | +0.0% | 17.9 | 17.9 | 6/16 | 6/16 |
| control | 624 | 624 | 624 | +0.0% | 70.4 | 70.4 | 0/16 | 0/16 |
| receive cut at 3 kHz, both ends | 624 | 616 | 607 | -1.5% | 34.2 | 25.4 | 0/16 | 0/16 |
| transmit cut at 3 kHz, far end wide | 624 | 564 | 548 | -2.8% | 70.4 | 70.4 | 8/16 | 8/16 |
| receive 10 dB down above 3 kHz, one end | 624 | 609 | 607 | -0.3% | 66.6 | 66.6 | 1/16 | 1/16 |
| receive 13 dB down above 3 kHz, one end | 624 | 590 | 615 | +4.2% | 70.4 | 48.2 | 8/16 | 1/16 |
| Total, all 15 cases | 9360 | 8288 | 8330 | +0.5% | | | | |

Against main, delivered is within 3 percent in every case and 8330 against 8288 over all 15 (+0.5 percent). The rate is another matter on the 3 kHz cuts: the band rule below settles them at 3 kHz and main settles at 4 kHz, so the branch settles at 47.9 kbit/s against 52.3 with one end cut (-8 percent) and at 25.4 against 34.2 with both ends cut (-26 percent), for 12 and 9 fewer datagrams delivered in 624. Where main's rate settles higher on a cut, this branch is slower. At a 13 dB step, in the direction that meets it, the branch settles at 25.4 or 16.3 kbit/s on seven of eight seeds (3 kHz or 2 kHz) and main never settles on any seed, moving between 48 and 62 kbit/s in its last 20 bursts and delivering 34 or 35 of 39; the branch delivers 615 against 590 over both directions and carries about half the rate. The 7 and 10 dB steps learn no narrower band under either and are the same.

### The loss baseline

The 17 scenarios of `docs/channel-sharing.md`, seeds 1 to 8, no cap. Overlapped is the bursts lost to another station's burst overlapping them. The totals computed from this table: delivered 7076 against main's 6837 (+3.5 percent), overlapped 570 against 603 (-5.5 percent); the per-seed figures are in the pull request.

| Scenario | Offered | Main delivered | Branch delivered | Change | Main overlapped | Branch overlapped | Change |
|---|---:|---:|---:|---:|---:|---:|---:|
| flutter-20hz-0.5 | 306 | 252 | 266 | +5.6% | 17 | 14 | -17.6% |
| flutter-20hz-0.9 | 306 | 266 | 275 | +3.4% | 13 | 10 | -23.1% |
| flutter-3hz-0.5 | 306 | 234 | 255 | +9.0% | 16 | 15 | -6.2% |
| flutter-3hz-0.9 | 306 | 261 | 259 | -0.8% | 12 | 17 | +41.7% |
| flutter-off | 306 | 267 | 286 | +7.1% | 14 | 12 | -14.3% |
| flutter-sweep-0.5 | 306 | 252 | 262 | +4.0% | 13 | 16 | +23.1% |
| flutter-sweep-0.9 | 306 | 258 | 270 | +4.7% | 11 | 10 | -9.1% |
| hidden-impulses | 807 | 553 | 596 | +7.8% | 114 | 104 | -8.8% |
| hidden-off | 807 | 737 | 737 | +0.0% | 56 | 56 | +0.0% |
| impulses-heavy | 630 | 354 | 405 | +14.4% | 53 | 34 | -35.8% |
| impulses-light | 630 | 532 | 554 | +4.1% | 27 | 34 | +25.9% |
| impulses-moderate | 630 | 484 | 491 | +1.4% | 29 | 33 | +13.8% |
| impulses-off | 630 | 559 | 571 | +2.1% | 20 | 24 | +20.0% |
| step-12db | 517 | 449 | 435 | -3.1% | 31 | 20 | -35.5% |
| step-off | 517 | 455 | 484 | +6.4% | 20 | 15 | -25.0% |
| three-impulses | 624 | 371 | 374 | +0.8% | 96 | 96 | +0.0% |
| three-off | 624 | 553 | 556 | +0.5% | 61 | 60 | -1.6% |
| **Total** | 8558 | 6837 | 7076 | +3.5% | 603 | 570 | -5.5% |

Scenarios the branch does worse on, by the rules of the brief (overlapped up over 10 percent, delivered down over 3 percent):

- **step-12db**: delivered 435 against 449 (-3.1 percent), past the 3 percent bar. See "The step-12db fall".
- **flutter-3hz-0.9**: delivered 259 against 261 (-0.8 percent, inside the bar) and overlapped 17 against 12 (+41.7 percent).
- **impulses-light**: overlapped 34 against 27 (+25.9 percent).
- **flutter-sweep-0.5**: overlapped 16 against 13 (+23.1 percent).
- **impulses-off**: overlapped 24 against 20 (+20.0 percent).
- **impulses-moderate**: overlapped 33 against 29 (+13.8 percent).

The overlap rises are small counts, 3 to 7 bursts over eight seeds, and the delivered totals in those scenarios are up (impulses-light +4.1, impulses-off +2.1, impulses-moderate +1.4, flutter-sweep-0.5 +4.0 percent) or within 1 percent (flutter-3hz-0.9). They are disclosed, not explained. The gains are larger: impulses-heavy +14.4 percent, flutter-3hz-0.5 +9.0, hidden-impulses +7.8, flutter-off +7.1, step-off +6.4, flutter-20hz-0.5 +5.6.

### The step-12db fall

The one scenario past the bar is a path that drops 12 dB and stays there for 60 s. The earlier explanation here, that the 2 kHz opening's header failed where the 3 kHz one read, does not hold: the flat-channel sweep below finds the 2 kHz header as good as or better, and the burst traces of seed 5 show the loss is on another direction and another opening.

In the trace of seed 5 (435 delivered against main's 449 over the eight seeds; seed 5 itself 44 against 51), the station that has not yet learned the drop keeps sending 14.6 kbit/s bursts, a 6.5 kHz format. On main they go on the full-band opening: the far station detects the first one at once, reads its header, fails the payload and reports it, and the sender drops its rate. On the branch they go on the 6.5 kHz payload-band opening and the far station does not detect them: no "heard" line, no report, for five bursts and 30 s, until the next burst is found. The weak direction here was the sender's, not the 2 kHz one.

`OpeningReachTests` finds the cause on the loss baseline's own path (gain 0.004 against noise 0.004) with a 12 dB step: the same format, 4 seeds of 3 bursts, counting bursts the far station found and bursts whose header it read. Found equals read in every row, so the header is not what fails: the burst is not detected.

| Format band | Rung | Drop | 4, 5 or 6.5 kHz opening | Older full-band opening |
|---|---:|---:|---:|---:|
| 6.5 kHz | 20 | 9 dB | 12/12 | 12/12 |
| 6.5 kHz | 20 | 12 dB | 5/12 | 11/12 |
| 5 kHz | 20 | 12 dB | 0/12 | 10/12 |
| 4 kHz | 20 | 9 dB | 11/12 | 12/12 |
| 4 kHz | 20 | 12 dB | 0/12 | 9/12 |

The payload-band openings of the 4, 5 and 6.5 kHz bands train on fewer carriers than the full band's 333 (162, 205 and 269), so their one training symbol carries less energy to the detector and they are found about 1 to 3 dB less far down than the full-band opening. At the top rung of each band the gap opens at a 6 dB drop: 6 of 12 on the 6.5 kHz opening and 0 of 12 on the 5 and 4 kHz ones, against 12 of 12 on the older opening. A lone report already keeps the older opening for this reason. A data burst on a path that has just dropped does not, and no rule in this change addresses it; a fix would be an on-air change beyond this one (more training on these openings, or the older opening while a path is unproven), which this change does not make.

### The direction of the narrow-opening rule

The 2 kHz and 1 kHz payload-band openings have the least header, so they are used only where the older opening would lose carriers, on a path cut inside its band. The band a station measures, `BandTopFor`, is the band of the path from the neighbour to it: the other direction from the one its own burst takes. The earlier rule read it as the band of its own transmissions. A path cut at one receiver only, which is common (one radio's audio is narrower), then sent the cut station's bursts to a wide receiver on the 2 kHz opening.

The rule now needs both: the band measured from the neighbour's bursts is cut inside the older opening's band, and the format the neighbour last told this station to send, which is the neighbour's reading of this station's direction, is in the cut band too (`LinkAdaptation.ToldBandFor`). A path cut in one direction only keeps the older opening in the other. A weak, wide path in this direction that is cut in the other still takes the narrow opening, because a weak path is also told a narrow format; the rule cannot tell weak from cut by the told format alone, and the proof does not cover that case.

`OpeningRuleTests` pins the rule: a cut measured with a wide format told, a narrow format told with a wide measurement, nothing told yet, and both cut at 2 kHz and at 1 kHz; an uncut path keeps the older opening for every narrow format; a lone report keeps the older opening and falls back to the payload-band one under an 11 kHz cap where the older one is illegal; and the once-a-minute widening probe. `OpeningDirectionProofTests` puts a 2 kHz cut at one receiver and hands each station three 2 kHz-band bursts for the other once the cut is learned, both orientations, seeds 1 to 8: no burst goes on the 2 kHz opening in either direction. On the earlier rule the same test fails in the orientation where the cut station has the neighbour's capability: six of eight seeds sent the cut station's bursts on the 2 kHz opening to a wide receiver. In the other orientation the cut station never had the neighbour's capability usable in the simulation and sent the older opening under either rule, so that half is a no-regression check.

### The band rule

A band is taken as the path's top when its own top is within 6 dB of the passband (main: 14 dB), and a narrowed band widens back when the band above is within 4 dB (main: 8 dB), so the two cannot chase. The change was made because the 14 dB test learned 4 kHz on a 3 kHz cut, where the 4 kHz band's top rung met the cut.

What it costs: a path whose band above dips 7 to 13 dB, with the 6 dB step the rule needs, settles one band narrower than main would carry, and cannot widen back, because the band above is never within 4 dB however many bursts measure it (`BandLearningTests`, dips of 7, 10 and 13 dB; a 3 dB dip widens back after three bursts). In the simulator the effect is on a 3 kHz cut and on a 13 dB step: the settled rate falls from 34.2 to 25.4 kbit/s with both ends cut at 3 kHz and from 52.3 to 47.9 with one end cut (above), and at a 13 dB step the branch settles at 25.4 or 16.3 kbit/s where main moves between 48 and 62 and loses more bursts. At a 7 and a 10 dB step neither learns a narrower band. The rule trades rate for fewer lost bursts on a cut path; whether that is right on air is a judgement for the operator, not a result.

### The occupied-bandwidth cap

The unlike cases and the loss baseline at 11 and 16 kHz, every burst measured over its whole length and over its opening. The figures are for the announced payload-band limits, with the older-opening limits for a neighbour without the bit. Re-run on the final tree after the direction fix, seeds 1 to 8, 97 tests, 0 failed, and the same figures as before it except the 16 kHz mean settled rate, 29.5 kbit/s (the mean of the twelve case means) against the 29.4 recorded earlier, which is not reproduced.

| Cap | Unlike delivered | Unlike mean settled | Loss delivered | Overlap | Widest window |
|---|---:|---:|---:|---:|---:|
| 11 kHz | 6928/7488 | 23.5 kbit/s | 8257/10448 | 1056 | 10.26 kHz |
| 16 kHz | 6225/7488 | 29.5 kbit/s | 8581/10448 | 798 | 15.46 kHz |

At 11 kHz the cost #66 recorded is won back: the 4 and 5 kHz bands are used again on their own openings, unlike delivered is 6928 of 7488 (92.5 percent) against 6489 without a cap, mean settled 23.5 kbit/s, loss delivered 8257 of 10448 (79.0 percent) against 8601, overlap 1056 against 810, widest window 10.26 kHz. The format choice now uses the limits of the opening the burst will actually have, so a capable pair on a channel with an older third station no longer picks a band that fits only on the payload-band opening and then sends the older one over the cap. At 16 kHz the loss baseline is 8581 of 10448 with overlap 798 and a widest window of 15.46 kHz; the unlike total is 6225 of 7488 with mean settled 29.5 kbit/s, driven by the first-150-ms-lost case at 244 of 624 under the cap against 377 without one. The same 244 comes with the older openings, so that fall is the higher drive the 16 kHz cap allows, not the opening; it is recorded as the accepted cost.

### The real-radio corpus

The 19 clips of `docs/real-radio-corpus.md` (18 from #65 and the top-rate fade clip from #67) replay unchanged and all 19 hold: the new openings are additions, and every clip was recorded on an older opening.

## Widening

The band-widening rule reads the carriers above the payload from an opening that reaches there. A payload-band opening does not, and before the review fix a pair using one could not widen at all: the band stayed where two agreeing fades had put it for as long as traffic flowed.

While the learned band is below 8 kHz, a capable pair now sends the older, wider opening on one data burst a minute as a widening probe (`LinkAdaptation.TakeWidenProbe`, 60 s). The widening rule needs three decoded openings that reach above the band, so a path that has become wider widens within about three minutes; a path that is genuinely narrow loses one burst a minute to the probe. The probe is the older opening of the format being sent, so a narrowed 2 kHz band probes up to 3 kHz and a narrowed 4 or 5 kHz band probes on the full band. Under a cap, a band whose older opening does not fit the cap is not probed: the wider opening would go over the cap, and that band recovers only by the sounding's multitone. `WideningProbeTests` shows the probe going out on the older opening once a minute and the payload-band opening otherwise; `WideningSwitchTests` keeps the switched-filter case without the bit, where every burst is on the older opening.

## The trace

The Detail trace names the payload-band opening a burst was sent on (`Sent ... opening up to 4 kHz`), the opening a header was read on (`Header read on the opening up to 4 kHz`), the opening it could not be read on, and a neighbour's capability word when it changes (`S2 has capability word 0x0005: measures soundings, payload-band opening`). An older opening is not named on a sent or measured line, because the format's band names it. `docs/trace.md` has the exact lines and `TraceCatalogueTests` holds the two together.

## Where the figures come from

`UnlikeRadioCaseTests`, `UnlikeRadioTrialCurveTests`, `LossBaselineTests`, `OccupiedBandwidthCapProofTests` and `RealRadioCorpusTests`; the gated ones run with `SM_MASK_GATE=1`. The new openings' own unit proof is `PayloadBandOpeningTests`: every shape, every header-code plan, every opening found by the detector, every band round-tripped through the renderer and both receivers, and a pair with and without the capability bit shown to get the openings it should. The review fixes add `OpeningIsolationTests` (every opening's report and data bursts read under every opening; the 4 kHz header that decodes under the full-band opening identified by its own check), `SharedChannelOpeningTests` (a third station without the bit stops the new openings for ten minutes; the trace names the opening and the word), `WideningProbeTests` (the older opening on one burst a minute, the payload-band one otherwise) and `HeaderLowSnrTests` (the 1 and 2 kHz headers against the older ones on a flat channel). The direction fix adds `OpeningRuleTests` (which opening goes out for each combination of measured band, told format, lone report, cap and probe), `OpeningDirectionProofTests` (a receiver cut at 2 kHz at one end, both orientations, every seed), `OpeningReachTests` (how far down a path each opening is found and read; the step-12db cause), the 7, 10 and 13 dB dip cases in `UnlikeRadioCaseTests` and `BandLearningTests`, and `SM_LOSS_TRACE=1` for the Detail trace of one loss scenario.
