# The occupied-bandwidth cap

Status: built (#887, slice 1), with the join to calibration from slice 2 (#54) and the opening window of every burst. One optional setting, a table of occupied bandwidth, a clamp on every burst, and a Transmit item that tells neighbours what the station will use. The figure is unverified until the transmitter's deviation is calibrated and verified once a neighbour's sounding supplies it; the trace says which.

## What it is

`occupied-bandwidth-khz` is the widest 99 percent power bandwidth the station's radio signal may have, as ITU Radio Regulations 1.153 defines occupied bandwidth: 0.5 percent of the mean power may lie outside each edge. Absent, the station has no cap, as before.

It is not a channel spacing and not a mask. A spacing is not a limit until someone says which emission fits it, and that differs by service and country; a mask needs a reference level and a resolution bandwidth and cannot be reduced to one number. The 99 percent figure is what a licence's emission designator states and what an IQ recording measures directly. The usual pairs are guidance only: a 12.5 kHz channel normally carries an 11 kHz emission (11K0) and a 25 kHz channel a 16 kHz one (16K0), so an operator on 12.5 kHz spacing sets 11, not 12.5. Every figure here is an occupied bandwidth.

## The table

The library holds the 99 percent occupied bandwidth of a burst against its standard band and its root mean square deviation, measured from an FM model over the whole burst with the opening included, plus a 0.7 kHz guard for how far the model read under a bench measurement and 0.35 kHz for the spread between formats at one band and drive. The proof found up to 0.33 kHz of that spread on a pair of radios with measured audio responses. The points are in `OccupiedBandwidth.cs` and the measurement that produced them is `CapTableLabTests` (`SM_CAP_LAB=1`).

The table is a whole-burst figure, and the cap must hold over every window of a burst. The opening is the widest window. An older opening is sent on a wider band than the payload: all 333 carriers up to 8 kHz for the formats above 3 kHz, up to 3 kHz for the 3 and 2 kHz bands and up to 1.5 kHz for the 1 and 1.5 kHz bands. An RF check of a measured narrow FM data port, whose transmitter is linear to full scale, found that the payload row is not an upper bound on that opening: the first 88 ms of a 4 or 5 kHz burst measured 12.6 to 15.3 and 12.8 to 17.2 kHz against payload rows of 9.9 to 12.5 and 10.7 to 15.9, while the 8 kHz band's row at the same drive covered it within 0.2 to 0.95 kHz. The 2 kHz band opens on 3 kHz and measured 0 to 0.2 kHz over its payload row; the 1.5 kHz identification holds. The cap therefore uses the higher of the payload band's figure and the opening band's figure for an older opening.

A payload-band opening (#991) is on the payload's own band, so its window is the payload row and nothing more. The station keeps two limit sets: the announced one, worked out with the payload-band openings, and one for a neighbour that has not shown the capability bit, worked out with the older openings. A burst to such a neighbour is held to the older-opening set and may use a narrower band or a lower drive than the announcement says; that neighbour reads the path as worse by the difference, the safe side. This is what lets the 4 and 5 kHz bands come back under an 11 kHz cap, where the older full-band opening does not fit.

The model was checked at 5.85 kHz of full-scale peak deviation. A station with a calibration from a neighbour (slice 2, on main) uses its measured peak deviation, and the cap is then true in measured kHz and its trace says the cap is verified; a station without one assumes 5.85, moves the lookup along the same curve, and its trace says the cap is unverified:

```
Occupied bandwidth cap of 11 kHz is unverified: assuming 5.85 kHz peak deviation at full scale until the transmitter is calibrated
```

A band's limit is the highest whole total drive whose figure, both margins included, is no more than the cap over the payload band and over the opening band. A band that does not fit even at drive 0 is not used. For an older opening, the opening band sets the limit in the 6.5, 5, 4, 2 and 1 kHz bands, because it is wider than the payload; under an 11 kHz cap the 4, 5 and 6.5 kHz bands are not used. For the payload-band opening the limit is the payload row alone, and under 11 kHz the 4 kHz band has +2 and the 5 kHz band +1, which is the cost #66 recorded won back. The limits are worked out again when a calibration arrives or ages out. The announced set, with the assumed deviation, is worked out with the payload-band openings:

| cap | 8 kHz | 6.5 kHz | 5 kHz | 4 kHz | 3 kHz | 2 kHz | 1.5 kHz | 1 kHz |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 11 kHz | not used | not used | 0 | +1 | +2 | +2 | +2 | +3 |
| 16 kHz | +3 | +5 | +6 | +7 | +9 | +9 | +9 | +9 |

The older-opening set, used for a neighbour without the capability bit, is the one #66 recorded:

| cap | 8 kHz | 6.5 kHz | 5 kHz | 4 kHz | 3 kHz | 2 kHz | 1.5 kHz | 1 kHz |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 11 kHz | not used | not used | not used | not used | +2 | +2 | +2 | +2 |
| 16 kHz | +3 | +3 | +3 | +3 | +9 | +9 | +9 | +9 |

Total drive is a format's own drive plus any advised offset. The advised offset is slice 3 (0.5.8, `docs/adaptive-drive.md`); the limit is a total-drive ceiling, so an offset that would pass it is clamped. Towards a neighbour with the payload-band opening the 4 kHz band's +6 dB robust formats go at +1 under an 11 kHz cap and at their own +6 under 16 kHz; towards one without it, the older full-band opening means they are not sent at all under 11 kHz and go at +3 under 16 kHz. A station that has no report and no offset to apply still sends the most robust format it can use, clamped, rather than choosing nothing.

The figures, in kHz with the guard, at the assumed deviation:

| band | drive 0 | +1 | +2 | +3 | +6 |
|---|---:|---:|---:|---:|---:|
| 8 kHz | 13.4 | 14.1 | 14.9 | 15.6 | 18.1 |
| 6.5 kHz | 12.2 | 12.7 | 13.4 | 14.1 | 16.9 |
| 5 kHz | 10.7 | 11.4 | 12.2 | 13.0 | 15.9 |
| 4 kHz | 9.9 | 10.7 | 11.5 | 12.5 | 15.1 |
| 3 kHz | 9.3 | 10.0 | 10.9 | 11.8 | 14.3 |
| 2 kHz | 8.7 | 9.4 | 10.3 | 11.2 | 13.7 |
| 1.5 kHz | 8.4 | 9.2 | 10.1 | 11.0 | 13.3 |
| 1 kHz | 8.2 | 9.0 | 9.9 | 10.9 | 13.0 |

## The Transmit item

Tag 4, four bytes: a nibble for each of the eight standard bands, band 0 in the top nibble of the first byte and band 7 in the bottom nibble of the fourth. A nibble is the highest total drive in decibels the station will use in that band, 0 to 9, or 15 for "band not used". It travels in the extension block of a burst to one station, beside the capability word and only when "report wanted" is set (so at first contact and whenever a report is being asked for), and in every identification burst after the station id. A station with no cap sends neither: absent means no limits, which is what a receiver assumes anyway. A station that does not know the tag skips it, as it skips any item.

The receiver keeps the limits against the sender. A band marked not used is left out. Every other format is judged at the drive the limit leaves it, which is what the sender renders it at: a 4 kHz band with a limit of +1 judges its +6 dB robust formats at +1, so they remain usable and are not read as a path that has got worse. The limits take effect for the burst that carried them, before its own measurement is used; the receiver measures a clamped burst against the drive that was used, not the format's own. A neighbour whose limits have not been heard is assumed to have none, which is always safe.

An older station shows no item and is treated that way. It may recommend a format a capped station renders below its format drive; the capped station still sends it, clamped, and the older station decodes it and reads the path as worse by up to the reduction, the safe side. A station built before this slice neither announces nor honours limits and still interoperates.

## What the cap costs

The cap is a fact about the licence, not a tuning choice, so its cost is recorded rather than optimised away. The proof is the simulator's unlike-radio cases and the 20-scenario loss baseline at no cap, 11 kHz and 16 kHz, seeds 1 to 8: every burst measured with the same FM model against the cap, over the whole burst and over its opening, the delivered count and rate recorded per scenario, and a pair with one end ignoring the item shown to still deliver. `OccupiedBandwidthCapProofTests` (`SM_MASK_GATE=1`) runs it and prints every figure.

The figures below are #66's, taken with the older openings only, before #991. They are kept because they are the cost that change recorded. #991's payload-band openings and the limits they win back are measured in [`payload-band-openings.md`](payload-band-openings.md).

## Results

`SM_MASK_GATE=1 dotnet run --project tests/M0LTE.OfdmFm.Tests -- -class "M0LTE.OfdmFm.Tests.CapProof*"` runs the unlike-radio cases and the 20-scenario loss baseline (the 17 baseline scenarios and the three measured-channel ones) at no cap, 11 kHz and 16 kHz, seeds 1 to 8. Every burst was measured with the same FM model at 5.85 kHz full-scale deviation, on the station's own samples after the host's level and the sound card and before the radio's audio filters, over the whole burst and over its opening; the widest window in any capped run is the largest figure any station reached.

| cap | unlike delivered | unlike mean settled rate | loss delivered | bursts lost to another station | widest window |
|---|---:|---:|---:|---:|---:|
| none | 6127 of 7488 | 35.0 kbit/s | 8339 of 10448 | 802 | not measured |
| 11 kHz | 6848 of 7488 | 11.8 kbit/s | 8272 of 10448 | 1090 | 10.36 kHz |
| 16 kHz | 6856 of 7488 | 33.6 kbit/s | 8100 of 10448 | 794 | 14.99 kHz |

The 11 kHz cap was the one with a price before #991: the mean settled rate on the unlike cases halved, from 35.0 to 11.8 kbit/s, because the 8, 6.5, 5 and 4 kHz bands did not fit once their full-band openings counted. The narrower bands are more robust there, so unlike delivered rose from 6127 to 6848 of 7488, and loss delivered fell only from 8339 to 8272 of 10448. Bursts lost to another station rose from 802 to 1090, almost all in the flutter scenarios, where longer bursts meet the fade more often. The 16 kHz cap was nearly free overall: delivered 8100 of 10448 (-2.9 percent), overlap 794 against 802, the unlike mean rate 33.6 against 35.0, and the widest window 14.99 kHz. The per-scenario falls are larger than the totals: against no cap the worst were three impulses at 372 to 313 (-15.9 percent) and impulses-heavy at 343 to 305 (-11.1) under 11 kHz, and flutter at 3 Hz, depth 0.9, at 261 to 217 (-16.9), step 12 dB at 449 to 377 (-16.0) and flutter sweep, depth 0.9, at 261 to 240 (-8.0) under 16 kHz. The 11 kHz cap improved some of the same impulsive cases that the 16 kHz cap worsened, because the 3 kHz band kept its +6 dB robust formats where the 4 and 5 kHz bands' were clamped to +3.

#991's payload-band openings change that picture. These figures predate the 6 dB band-rule change; the cap limits and widest windows are unchanged, and the delivered figures will be re-measured once the rule is settled. With the announced limits worked out on the payload's own band, at 11 kHz the 4 and 5 kHz bands are used again: unlike delivered 6875 of 7488, mean settled 19.8 kbit/s, loss delivered 8208 of 10448, overlap 1092, widest window 10.35 kHz. The 11 kHz cost #66 recorded is won back in rate and delivery; loss delivered is 0.8 percent lower. At 16 kHz the loss baseline is 8272 of 10448 with overlap 827, but the unlike total is 6224 of 7488 against main's 6856, driven by the first-150-ms-lost case at 244 of 624 against 377 without a cap; the same 244 comes with the older openings, so the fall is the higher drive the 16 kHz cap allows, not the opening. Both costs, and the 3 kHz both-ends case (607 against main's 616, within 3 percent), are recorded in [`payload-band-openings.md`](payload-band-openings.md).

The join itself is proven by `CalibrationCapTests` (seeds 1 to 8; these run ungated): a station at 5.2 kHz per full scale, capped at 11 kHz, sounds a class 1 anchor, takes its 5.20 kHz figure from the answer, works its limits out as `LimitsFor(11, 5.2)`, re-announces them, and every burst it sends stays at or under 11.01 kHz measured at its true 5.2 kHz; its trace says the cap is verified. With soundings suspended it keeps `LimitsFor(11, 5.85)`, sends even lower drives, and says unverified. A station with a figure but no cap announces every band at the highest drive rather than zero.

Every seed of every case is in [`occupied-bandwidth-cap-by-seed.md`](occupied-bandwidth-cap-by-seed.md). The cap is off by default, so the no-cap column is today's station and none of these costs is paid unless an operator sets one.

## Not in this slice

- The sounding burst and the Calibration item are slice 2 and are on main (#54); this slice uses the figure a station already has, and sounds nothing of its own. The advised drive offset and its clip and filter are slice 3 (0.5.8); the limit here is already a total-drive ceiling, so an offset is clamped by it.
- Widening and the tilt lab (slice 4).
- A daemon configuration key: the daemon does not configure this modem yet, so the setting reaches the library through the host program and `pdn-ofdm`.
