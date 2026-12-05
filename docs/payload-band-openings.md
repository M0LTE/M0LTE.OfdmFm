# A burst opening that fits the payload band

Status: built for packet-net/pdn-soundmodem#991, version 0.6.0. It is an on-air addition: a new capability bit, five new openings, and the older openings kept for every neighbour that has not shown the bit. The figures below are from seeds 1 to 8 against main 0.5.7.

## What changed

A burst's opening used to be one of three fixed shapes: the full band, the carriers up to 3 kHz, or the carriers up to 1.5 kHz. A 2 kHz format therefore opened on 3 kHz, and a 4 or 5 kHz format on the full 8 kHz band. On a path cut inside the opening, the header lost the carriers above the cut, and the occasional burst was lost even though the payload's own band was fine.

A burst towards a neighbour that has the new capability now trains and heads on the payload's own carriers, from the bottom carrier to the format's top and nothing above. Five bands needed a new shape; the 3, 1.5 and 8 kHz bands already ended on their own top and keep theirs.

| Band | Carriers | Older opening | Payload-band opening | Training and header symbols |
|---|---:|---|---|---:|
| 8 kHz | 333 | full band | full band (unchanged) | 1 + 1 |
| 6.5 kHz | 269 | full band (333) | up to 6.5 kHz (269) | 1 + 1 |
| 5 kHz | 205 | full band (333) | up to 5 kHz (205) | 1 + 1 |
| 4 kHz | 162 | full band (333) | up to 4 kHz (162) | 1 + 2 |
| 3 kHz | 120 | up to 3 kHz (120) | up to 3 kHz (120, unchanged) | 3 + 2 |
| 2 kHz | 77 | up to 3 kHz (120) | up to 2 kHz (77) | 3 + 2 |
| 1.5 kHz | 56 | up to 1.5 kHz (56) | up to 1.5 kHz (56, unchanged) | 6 + 3 |
| 1 kHz | 34 | up to 1.5 kHz (56) | up to 1 kHz (34) | 6 + 3 |

Each new opening has its own header-code plan: two coded bits a carrier over its carriers and header symbols, so 538, 410, 648, 308 and 204 coded bits for the 6.5, 5, 4, 2 and 1 kHz bands. The 51 header bits, the training table and the payload are unchanged.

## The capability bit and the fallback

The capability word gains bit 2, "payload-band opening" (`CapabilityFlags.PayloadBandOpening`). This version sets it in every capability word it sends. A payload-band opening is used only towards a neighbour whose word has the bit; every other neighbour, first contact, identification, a clash, a burst to everyone and a neighbour not heard from in ten minutes get the older opening. An older station does not search for the new waveforms, so it would not find such a burst; the fallback is what keeps it working.

The receiver searches for all eight openings, so a burst at the 2 kHz format is read on whichever of the 3 kHz and 2 kHz openings it arrives with. The opening it heard is carried through the header read, the payload decode and the path measurement, so nothing assumes the format's older shape.

## The occupied-bandwidth cap

The cap must hold over every window of a burst, the opening included. An older opening is on a wider band than the payload for most bands, and #66's limits were set by it: under an 11 kHz cap the 4, 5 and 6.5 kHz bands were not used at all, and under 16 kHz their robust formats were clamped to +3. A payload-band opening is on the payload's own band, so the payload row alone sets the limit. The station announces that set, and keeps the older-opening set for a neighbour without the bit. The announced limits are in [`occupied-bandwidth.md`](occupied-bandwidth.md).

## The proof

Every figure is over seeds 1 to 8, one process at a time on the build machine. "Delivered" is datagrams the far host received; "app bytes/s" is those datagrams' payload bytes over the traffic time, so it is the application boundary rather than the format's nominal rate.

### The issue's cases

The cases are the ones in #991's table: a wide control, a receiver cut at 3 kHz at one end and at both, the bench's narrow curve at one end, a transmitter cut at 3 kHz, a narrow measured receive curve with a cliff at one end, a sloping measured receive curve at the other, and the trial pair with flat and with shaped transmitters. Each is four minutes of steady traffic both ways, 30-byte datagrams every 3 s. Main is 0.5.7, run with the same harness and seeds. "App bytes/s" is the delivered datagrams' 30 payload bytes over the 240 s of traffic.

| Case, 8 seeds | Main delivered | This change | App bytes/s | Change |
|---|---:|---:|---:|---:|
| wide control | 624/624 | 624/624 | 78.0 | 0.0% |
| receive cut at 3 kHz, one end | 624/624 | 608/624 | 76.0 | -2.6% |
| receive cut at 3 kHz, both ends | 616/624 | 583/624 | 72.9 | **-5.3%** |
| narrow measured curve, one end | 608/624 | 624/624 | 78.0 | +2.6% |
| transmitter cut at 3 kHz, far end wide | 564/624 | 576/624 | 72.0 | +1.9% |
| narrow measured curve with a cliff, one end | 583/624 | 586/624 | 73.3 | +0.5% |
| sloping measured curve, one end | 576/624 | 581/624 | 72.6 | +0.9% |
| trial pair, receive curves, flat transmitters | 544/624 | 552/624 | 69.0 | +1.3% |
| trial pair, receive and transmit curves | 410/624 | 485/624 | 60.6 | +12.0% |
| first 150 ms lost, one end | 377/624 | 409/624 | 51.1 | +5.1% |
| receive cut and first 150 ms lost | 305/624 | 331/624 | 41.4 | +4.2% |
| deaf 300 ms after transmitting | 624/624 | 624/624 | 78.0 | 0.0% |

The two costs are accepted and recorded here. On a receiver cut at 3 kHz at both ends, the 4 kHz payload-band opening meets the cut inside the band; main's full-band opening did not, and this change loses two or three bursts a seed, 583 against 616, -5.3 percent. At one end the same cost is -2.6 percent, inside the brief's 3 percent. The 4 kHz band's top is about 9 dB below the 2 kHz level on that path, which is inside the 14 dB band rule, so the band is learned as 4 kHz; the margin then still recommends the 4 kHz top rung (format 125, 1024-QAM), and two or three of those bursts fail. A band-rule threshold change would settle the band at 3 kHz, but that is a design change and is not in this pull request.

### The loss baseline

The 17 scenarios of `docs/channel-sharing.md`, the same seeds, at no cap: 6902 delivered of 8558, 552 bursts overlapped, 690,200 application bytes over 37,440 s of traffic, 18.4 bytes a second. Main 0.5.7 delivered 6855 of 8558 with 591 overlapped, so the baseline holds: delivered is up 0.7 percent and overlap down 6.6 percent.

### The occupied-bandwidth cap

The unlike cases and the loss baseline at 11 and 16 kHz, every burst measured over its whole length and over its opening. The figures are for the announced payload-band limits, with the older-opening limits for a neighbour without the bit.

| Cap | Unlike delivered | Unlike mean settled | Loss delivered | Overlap | Widest window |
|---|---:|---:|---:|---:|---:|
| 11 kHz | 6939/7488 | 19.9 kbit/s | 8175/10448 | 1089 | 10.36 kHz |
| 16 kHz | 6326/7488 | 27.4 kbit/s | 8315/10448 | 818 | 15.41 kHz |

At 11 kHz the cost #66 recorded is won back: the 4 kHz and 5 kHz bands are used again on their own openings, the unlike mean settled rate rises from 11.8 to 19.9 kbit/s, and unlike delivered rises from 6848 to 6939, while loss delivered falls 1.2 percent (8272 to 8175) and overlap is unchanged (1090 to 1089). At 16 kHz the loss baseline improves (8100 to 8315 delivered, overlap 794 to 818) but the unlike total falls from 6856 to 6326, driven by the first-150-ms-lost case: it delivers 244 of 624 under the cap against 409 without one. The same 244 comes with the older openings, so that fall is the higher drive the 16 kHz cap allows, not the opening; it is recorded as the second accepted cost.

### The real-radio corpus

The 19 clips of `docs/real-radio-corpus.md` (18 from #65 and the top-rate fade clip from #67) replay unchanged and all 19 hold: the new openings are additions, and every clip was recorded on an older opening.

## Widening

The band-widening rule reads the carriers above the payload from an opening that reaches there. A payload-band opening does not, so a pair using one cannot widen from it; the design says the calibration sounding's multitone does that job instead (section 4). The rule still works on the older openings, which is what a neighbour without the bit is sent, and `WideningSwitchTests` exercises it there. This is the one place where #991 leaves a gap the design already names.

## Where the figures come from

`UnlikeRadioCaseTests`, `UnlikeRadioTrialCurveTests`, `LossBaselineTests`, `OccupiedBandwidthCapProofTests` and `RealRadioCorpusTests`; the gated ones run with `SM_MASK_GATE=1`. The new openings' own unit proof is `PayloadBandOpeningTests`: every shape, every header-code plan, every opening found by the detector, every band round-tripped through the renderer and both receivers, and a pair with and without the capability bit shown to get the openings it should.
