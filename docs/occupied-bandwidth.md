# The occupied-bandwidth cap

Status: built (#887, slice 1), with the join to calibration from slice 2 (#54) and the opening window of every burst. One optional setting, a table of occupied bandwidth, a clamp on every burst, and a Transmit item that tells neighbours what the station will use. The figure is unverified until the transmitter's deviation is calibrated and verified once a neighbour's sounding supplies it; the trace says which.

## What it is

`occupied-bandwidth-khz` is the widest 99 percent power bandwidth the station's radio signal may have, as ITU Radio Regulations 1.153 defines occupied bandwidth: 0.5 percent of the mean power may lie outside each edge. Absent, the station has no cap, as before.

It is not a channel spacing and not a mask. A spacing is not a limit until someone says which emission fits it, and that differs by service and country; a mask needs a reference level and a resolution bandwidth and cannot be reduced to one number. The 99 percent figure is what a licence's emission designator states and what an IQ recording measures directly. The usual pairs are guidance only: a 12.5 kHz channel normally carries an 11 kHz emission (11K0) and a 25 kHz channel a 16 kHz one (16K0), so an operator on 12.5 kHz spacing sets 11, not 12.5. Every figure here is an occupied bandwidth.

## The table

The library holds the 99 percent occupied bandwidth of a burst against its standard band and its root mean square deviation, measured from an FM model over the whole burst with the opening included, plus a 0.7 kHz guard for how far the model read under a bench measurement and 0.35 kHz for the spread between formats at one band and drive. The proof found up to 0.33 kHz of that spread in the simulator, with the measured audio responses of a pair of radios. The points are in `OccupiedBandwidth.cs` and the measurement that produced them is `CapTableLabTests` (`SM_CAP_LAB=1`).

The table is a whole-burst figure. The cap is defined over the whole burst and over its opening, not over every short slice of them: a burst is noise-like, and a short slice of it scatters above the long figure (#165). The opening is the widest part of a burst: the renderer sends it on a wider band than the payload, all 333 carriers up to 8 kHz for the formats above 3 kHz, up to 3 kHz for the 3 and 2 kHz bands and up to 1.5 kHz for the 1 and 1.5 kHz bands. An RF check of a measured narrow FM data port, whose transmitter is linear to full scale, found that the payload row is not an upper bound on the opening: the first 88 ms of a 4 or 5 kHz burst measured 12.6 to 15.3 and 12.8 to 17.2 kHz against payload rows of 9.9 to 12.5 and 10.7 to 15.9, while the 8 kHz band's row at the same drive covered it within 0.2 to 0.95 kHz. The 2 kHz band opens on 3 kHz and measured 0 to 0.2 kHz over its payload row; the 1.5 kHz identification holds. The cap therefore uses the higher of the payload band's figure and the opening band's figure.

The model was checked at 5.85 kHz of full-scale peak deviation. A station with a calibration from a neighbour (slice 2, on main) uses its measured peak deviation, and the cap is then true in measured kHz and its trace says the cap is verified; a station without one assumes 5.85, moves the lookup along the same curve, and its trace says the cap is unverified:

```
Occupied bandwidth cap of 11 kHz is unverified: assuming 5.85 kHz peak deviation at full scale until the transmitter is calibrated
```

A band's limit is the highest whole total drive whose figure, both margins included, is no more than the cap over the payload band and over the opening band. A band that does not fit even at drive 0 is not chosen, and a host that names one of its formats is refused, with a message that says what fits. When none fits, which a deviation above the assumed one can bring about, the station still sends its most robust format, below drive 0 by as much as the cap needs. The opening is on a wider band than the payload for every band but the 8 and 1.5 kHz ones, so it sets the limit in the 6.5, 5, 4, 2 and 1 kHz bands. The 4 and 5 kHz bands, and the 6.5 kHz one, are not used under an 11 kHz cap because their openings are on the 8 kHz band; a narrower opening (#991) would restore them. The limits are worked out again when a calibration arrives or grows old. One older than 24 hours is no longer trusted, but it never lowers the deviation assumed: the cap then uses the larger of it and 5.85 kHz. Nothing is kept over a restart, after which 5.85 kHz is assumed until a neighbour measures the station again. A burst built and not yet on the air is built again when the cap or the deviation comes to allow it less. With the assumed deviation:

| cap | 8 kHz | 6.5 kHz | 5 kHz | 4 kHz | 3 kHz | 2 kHz | 1.5 kHz | 1 kHz |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 11 kHz | not used | not used | not used | not used | +2 | +2 | +2 | +2 |
| 16 kHz | +3 | +3 | +3 | +3 | +9 | +9 | +9 | +9 |

Total drive is a format's own drive plus any advised offset. The advised offset is slice 3 (0.5.8, `docs/adaptive-drive.md`); the limit is a total-drive ceiling, so an offset that would pass it is clamped, and a format whose own drive is above its band's limit is rendered at the limit: the 4 kHz band's +6 dB robust formats go at +3 under a 16 kHz cap, for example. A station that has no report and no offset to apply still sends the most robust format it can use, clamped, rather than choosing nothing.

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

The cap is exceeded by a transmitter calibrated above about 7 kHz of deviation (#164).

How far short slices scatter above the cap (#165, decided 23 December 2026): with the 1.05 kHz guard counted, at the drive the cap permits, a 50 ms slice reads up to 1.7 kHz over an 11 kHz cap and 0.7 over a 16 kHz one, a 100 ms slice 1.0 and 0.4, and half a second 0.3 and 0.1. Holding every 50 ms slice inside the cap would cost 1 to 2 dB of drive on most bands (`dev/onset-165.md`). The first training symbols were changed so that the start of a burst is not one of the wide slices.

The figures in the table above differ from what the code computes by up to 0.1 kHz in places.

## The Transmit item

Tag 4, four bytes: a nibble for each of the eight standard bands, band 0 in the top nibble of the first byte and band 7 in the bottom nibble of the fourth. A nibble is the highest total drive in decibels the station will use in that band, 0 to 9, or 15 for "band not used". It travels in the extension block of a burst to one station, beside the capability word and only when "report wanted" is set (so at first contact and whenever a report is being asked for), and in every identification burst after the station id. A station with no cap sends neither: absent means no limits, which is what a receiver assumes anyway. A station that does not know the tag skips it, as it skips any item.

The receiver keeps the limits against the sender. A band marked not used is left out. Every other format is judged at the drive the limit leaves it, which is what the sender renders it at: a 4 kHz band with a limit of +1 judges its +6 dB robust formats at +1, so they remain usable and are not read as a path that has got worse. The limits take effect for the burst that carried them, before its own measurement is used; the receiver measures a clamped burst against the drive that was used, not the format's own. A neighbour whose limits have not been heard is assumed to have none, which is always safe.

An older station shows no item and is treated that way. It may recommend a format a capped station renders below its format drive; the capped station still sends it, clamped, and the older station decodes it and reads the path as worse by up to the reduction, the safe side. A station built before this slice neither announces nor honours limits and still interoperates.

## What the cap costs

The cap is a fact about the licence, not a tuning choice, so its cost is recorded rather than optimised away. The proof is the simulator's unlike-radio cases and the 20-scenario loss baseline at no cap, 11 kHz and 16 kHz, seeds 1 to 8: every burst measured with the same FM model against the cap, over the whole burst and over its opening, the delivered count and rate recorded per scenario, and a pair with one end ignoring the item shown to still deliver. `OccupiedBandwidthCapProofTests` (`SM_MASK_GATE=1`) runs it and prints every figure; the results are below.

## Results

`SM_MASK_GATE=1 dotnet run --project tests/M0LTE.OfdmFm.Tests -- -class "M0LTE.OfdmFm.Tests.CapProof*"` runs the unlike-radio cases and the 20-scenario loss baseline (the 17 baseline scenarios and the three measured-channel ones) at no cap, 11 kHz and 16 kHz, seeds 1 to 8. Every burst was measured with the same FM model at 5.85 kHz full-scale deviation, on the station's own samples after the host's level and the sound card and before the radio's audio filters, over the whole burst and over its opening; the widest window in any capped run is the largest figure any station reached.

*23 December 2026: faults in the simulator skewed the filtered rows behind this table (M0LTE.OfdmFm#151). Rerun with them fixed and the receive window of #152, the six unlike cases with a measured curve or a transmit filter deliver, of 3744, 3559 on the old harness and 3648 on the new with no cap, 3534 and 3700 at 11 kHz, and 3556 and 3644 at 16 kHz; most of the difference is the shaped pair. The loss scenarios use no such filter.*

| cap | unlike delivered | unlike mean settled rate | loss delivered | bursts lost to another station | widest window |
|---|---:|---:|---:|---:|---:|
| none | 6127 of 7488 | 35.0 kbit/s | 8339 of 10448 | 802 | not measured |
| 11 kHz | 6848 of 7488 | 11.8 kbit/s | 8272 of 10448 | 1090 | 10.36 kHz |
| 16 kHz | 6856 of 7488 | 33.6 kbit/s | 8100 of 10448 | 794 | 14.99 kHz |

The 11 kHz cap is the one with a price: the mean settled rate on the unlike cases halves, from 35.0 to 11.8 kbit/s, because the 8, 6.5, 5 and 4 kHz bands do not fit once their openings count. The narrower bands are more robust there, so unlike delivered rises from 6127 to 6848 of 7488, and loss delivered falls only from 8339 to 8272 of 10448. Bursts lost to another station rise from 802 to 1090, almost all in the flutter scenarios, where longer bursts meet the fade more often. The 16 kHz cap is nearly free overall: delivered 8100 of 10448 (-2.9 percent), overlap 794 against 802, the unlike mean rate 33.6 against 35.0, and the widest window 14.99 kHz. The per-scenario falls are larger than the totals: against no cap the worst are three impulses at 372 to 313 (-15.9 percent) and impulses-heavy at 343 to 305 (-11.1) under 11 kHz, and flutter at 3 Hz, depth 0.9, at 261 to 217 (-16.9), step 12 dB at 449 to 377 (-16.0) and flutter sweep, depth 0.9, at 261 to 240 (-8.0) under 16 kHz. The 11 kHz cap improves some of the same impulsive cases that the 16 kHz cap worsens, because the 3 kHz band keeps its +6 dB robust formats where the 4 and 5 kHz bands' are clamped to +3. Several others move by 3 to 8 percent either way; the per-seed page has every figure. #991's narrower opening would remove the clamp and restore the 4 and 5 kHz bands under both caps.

The join itself is proven by `CalibrationCapTests` (seeds 1 to 8; these run ungated): a station at 5.2 kHz per full scale, capped at 11 kHz, sounds a class 1 anchor, takes its 5.20 kHz figure from the answer, works its limits out as `LimitsFor(11, 5.2)`, re-announces them, and every burst it sends stays at or under 11.01 kHz measured at its true 5.2 kHz; its trace says the cap is verified. With soundings suspended it keeps `LimitsFor(11, 5.85)`, sends even lower drives, and says unverified. A station with a figure but no cap announces every band at the highest drive rather than zero.

Every seed of every case is in [`occupied-bandwidth-cap-by-seed.md`](occupied-bandwidth-cap-by-seed.md). The cap is off by default, so the no-cap column is today's station and none of these costs is paid unless an operator sets one.

## Not in this slice

- The sounding burst and the Calibration item are slice 2 and are on main (#54); this slice uses the figure a station already has, and sounds nothing of its own. The advised drive offset and its clip and filter are slice 3 (0.5.8); the limit here is already a total-drive ceiling, so an offset is clamped by it.
- Widening and the tilt lab (slice 4).
- A daemon configuration key: the daemon does not configure this modem yet, so the setting reaches the library through the host program and `pdn-ofdm`.

## Sixteen tops, the low edges and the probe (#158)

Measured for the wider format number (`docs/dev/on-air-change-158.md`). Nothing below changes the cap yet: `OccupiedBandwidth.cs` still holds the eight-band table. All of it is the FM model in the simulator; none of the new shapes has been on a radio.

### Method

The same as the present table's. A data burst of the top rung (31) with the opening included and the lead-in left out, 64 payload symbols, a 30 byte datagram and padding, no clip filter, only the peak limit. Total drives -21 to -3 dB in 3 dB steps and 0 to +9 dB in 1 dB steps. The audio modulates a constant-envelope carrier at 5.85 kHz of full-scale peak deviation; the spectrum is averaged over half-overlapped 8192 point Hann windows and the figure is the width, symmetric about the carrier, holding 99 percent of the power (steps of about 12 Hz). The present table is one burst per point. It adds 0.7 kHz because the model read under a bench measurement and 0.35 kHz for the spread between formats, found in the simulator with the measured audio responses of a pair of radios.

The lab first reproduced the present table: all 136 points (eight bands, 17 drives) to within 0.047 kHz, most of them exactly, and the measured root mean square of every burst, at every top and low edge, within 0.0023 of the table's figure for its drive. The lab's own renderer, needed for tone ranges the library does not have, gives the library's samples bit for bit on the library formats it is tested on (`CapLabWaveTests`).

Run it with `SM_CAP_LAB=1 SM_CAP_LAB_DIR=<dir> M0LTE.OfdmFm.Tests -class "M0LTE.OfdmFm.Tests.CapTableLabTests"` (about 15 minutes on six cores; the two larger measurements carry on where they stopped). The results are in [`occupied-bandwidth-158/`](occupied-bandwidth-158/), with no guard added:

- `bursts.csv`: every top, low edge and drive, eight trials each (rungs 31, 0, 4, 12, 20, 26; payload and burst number).
- `openings.csv`: the opening window, the first 50 ms and bursts of 4, 16 and 252 symbols, every top, low edge and drive, one trial each.
- `spread.csv`: every top and low edge at drives -6, 0, +2, +3, +6 and +9, 96 trials each over all 32 rungs with varied headers, payloads and burst numbers. Of the short bursts, 24 are 4 symbols and 72 are 8 to 16; 8 trials are 252 symbols.
- `clipfilter.csv`: the clip filter, every top and low edge, total drives +1 to +9, 4 to 64 symbols, 16 trials each (4 at 64 symbols).
- `probe-table.csv`, `probe-real.csv`, `probe-caps.csv` and `probe-join.csv`: the probe, in its own dated section below.

Every "largest" figure below is the largest seen in the trials named. None is a bound.

### The sixteen tops

kHz with the 1.05 kHz guard, at the assumed deviation, and the highest total drive each cap would leave, by the present arithmetic (the larger of the top's own row and its opening's row).

| top, Hz | drive 0 | +1 | +2 | +3 | +6 | +9 | 11 kHz cap | 16 kHz cap |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 8000 | 13.4 | 14.2 | 14.9 | 15.6 | 18.1 | 20.6 | not used | +3 |
| 6500 | 12.1 | 12.7 | 13.4 | 14.1 | 16.9 | 19.3 | not used | +3 |
| 5750 (new) | 11.5 | 12.0 | 12.7 | 13.6 | 16.4 | 18.5 | not used | +3 |
| 5000 | 10.7 | 11.3 | 12.2 | 13.1 | 15.9 | 17.8 | not used | +3 |
| 4500 (new) | 10.2 | 11.0 | 11.8 | 12.7 | 15.5 | 17.3 | not used | +3 |
| 4000 | 9.9 | 10.7 | 11.6 | 12.5 | 15.1 | 16.9 | not used | +3 |
| 3500 (new) | 9.6 | 10.4 | 11.3 | 12.2 | 14.8 | 16.4 | not used | +3 |
| 3000 | 9.3 | 10.0 | 10.9 | 11.8 | 14.3 | 15.9 | +2 | +9 |
| 2750 (new) | 9.1 | 9.9 | 10.7 | 11.6 | 14.1 | 15.7 | +2 | +9 |
| 2500 (new) | 9.0 | 9.8 | 10.7 | 11.6 | 14.0 | 15.4 | +2 | +9 |
| 2250 (new) | 8.9 | 9.7 | 10.6 | 11.5 | 13.8 | 15.2 | +2 | +9 |
| 2000 | 8.7 | 9.5 | 10.3 | 11.2 | 13.7 | 14.9 | +2 | +9 |
| 1750 (new) | 8.6 | 9.4 | 10.2 | 11.2 | 13.5 | 14.7 | +2 | +9 |
| 1500 | 8.4 | 9.2 | 10.1 | 11.0 | 13.3 | 14.4 | +2 | +9 |
| 1250 (new) | 8.3 | 9.1 | 10.0 | 11.0 | 13.1 | 14.1 | +2 | +9 |
| 1000 | 8.2 | 9.0 | 9.9 | 10.9 | 13.0 | 13.8 | +2 | +9 |

A new top that opens on the full band (5750, 4500, 3500 Hz) is held by the full-band opening, as 6500, 5000 and 4000 Hz are now, so under 11 kHz none of them is usable.

The largest spread at one point in 96 trials (all low edges, six drives) is 0.39 kHz, at 1000 Hz, 211 Hz low edge, +2. The largest reading over the table's own single trial is 0.20 kHz with the low edge at 211 Hz and 0.25 kHz with it raised.

### The low edge

Cutting tones off the bottom widens the burst a little. 492 Hz against 211 Hz, top rung, one trial, kHz without the guard:

| top | drive 0 | +3 | +6 | +9 |
|---|---:|---:|---:|---:|
| 1000 Hz, from 211 | 7.21 | 9.86 | 11.92 | 12.79 |
| 1000 Hz, from 492 | 7.23 | 9.83 | 12.02 | 12.97 |
| 3000 Hz, from 211 | 8.20 | 10.73 | 13.24 | 14.81 |
| 3000 Hz, from 492 | 8.32 | 10.83 | 13.43 | 15.00 |
| 8000 Hz, from 211 | 12.35 | 14.57 | 17.02 | 19.58 |
| 8000 Hz, from 492 | 12.43 | 14.63 | 17.04 | 19.69 |

The largest reading over the 211 Hz table point with a raised low edge is 0.25 kHz (1250 Hz from 492 Hz, at +9; 96 trials a point). The mean over 96 trials widens from 211 to 492 Hz by 0.10 kHz at 3000 Hz +2, 0.14 at 3000 Hz +9, 0.06 at 8000 Hz +3, 0.07 at 1500 Hz +3 and at most 0.20 (1000 Hz, +9). At very low deviation (the -21 and -18 dB points, one and eight trials) a raised low edge reads up to 0.79 kHz narrower. One row per top is proposed, the 211 Hz one.

That uses the whole 0.35 kHz allowance. The allowance was made for a spread between formats of 0.33 kHz; adding the low edge needs 0.43 to 0.48, so in the worst case it is short by about 0.1 kHz. Keep 0.35. At the two usual caps it just fits: 3000 Hz at +2 comes to about 10.97 kHz under 11, and at +9 about 15.99 under 16 (row, mean widening, 0.33 and the 0.7 guard). A 3000 Hz top with a 492 Hz low edge at those drives is the deciding recording to make at RF.

### The opening and short bursts

The cap accounts for the opening by taking the larger of the top's row and the row of the band the opening is on. For sixteen tops that is: 8000 to 3500 Hz open on the full band (row 8000), 3000 to 1750 Hz on 3000, and 1500 to 1000 Hz on 1500. Largest readings over that figure, 96 trials a point at six drives:

| over the cap's figure, kHz | low edge 211 Hz | raised low edges |
|---|---:|---:|
| opening window | 0.36 | 0.36 |
| 4 symbol bursts (24 trials a point) | 0.23 | 0.27 |
| 8 to 16 symbol bursts (72 trials a point) | 0.25 | 0.28 |
| 252 symbol bursts (8 trials a point) | 0.06 | 0.20 |
| first 50 ms | 1.02 | 1.04 |

The new tops and the present bands come out alike (opening 0.36 for both). The one-trial sweep of all 17 drives (`openings.csv`) has 0.40 for the opening at 8000 Hz, -21 dB, and up to 1.09 for the first 50 ms. The onset is known, not covered by the cap (#165).

A drive offset above zero is rendered with the clip filter, which scales the burst's peak to the limit, so a short burst can end above its nominal level. Compared with the larger of the payload and opening rows at the same total drive, the table does not bound it at total drive +1. The largest reading over in 16 trials a cell is 0.55 kHz (3000 Hz, low edge 305 Hz, 4 symbols); with the low edge at 211 Hz it is 0.52 (2750 Hz, 4 symbols). That is past the 0.35 allowance. It comes from short bursts: 0.55 at 4 symbols, 0.38 at 16, under the table at 64. At +2 one cell reads 0.07 over, and from +3 up every one is under. The review of this work, with the library's own renderer at offset +1, saw 0.42 (format 159, 4 symbols).

### The proposed table

In the form `OccupiedBandwidth.cs` holds it, over the same `Rms` points; `RmsAtDrive` is unchanged. The eight present rows are kept exactly as they are. This table inherits #164.

```csharp
    [0.047, 0.691, 1.336, 2.484, 4.336, 6.902, 9.750, 12.352, 13.125, 13.852, 14.566, 15.293, 16.113, 17.016, 17.906, 18.762, 19.582], // 8000 Hz (as now)
    [0.434, 0.844, 1.605, 2.848, 4.688, 6.973, 9.211, 11.098, 11.695, 12.328, 13.066, 13.969, 14.930, 15.879, 16.770, 17.555, 18.246], // 6500 Hz (as now)
    [0.480, 0.938, 1.734, 3.023, 4.840, 6.879, 8.754, 10.418, 10.957, 11.660, 12.527, 13.477, 14.438, 15.398, 16.207, 16.898, 17.496], // 5750 Hz
    [0.562, 1.055, 1.910, 3.223, 4.898, 6.668, 8.191, 9.645, 10.266, 11.109, 12.012, 12.996, 13.922, 14.801, 15.586, 16.219, 16.793], // 5000 Hz (as now)
    [0.598, 1.148, 2.039, 3.340, 4.910, 6.445, 7.770, 9.188, 9.902, 10.770, 11.695, 12.691, 13.594, 14.414, 15.141, 15.773, 16.277], // 4500 Hz
    [0.680, 1.266, 2.180, 3.445, 4.840, 6.141, 7.289, 8.824, 9.609, 10.500, 11.449, 12.363, 13.254, 14.074, 14.777, 15.352, 15.844], // 4000 Hz (as now)
    [0.762, 1.371, 2.309, 3.504, 4.711, 5.777, 6.797, 8.566, 9.375, 10.219, 11.145, 12.059, 12.949, 13.723, 14.391, 14.918, 15.363], // 3500 Hz
    [0.867, 1.535, 2.438, 3.480, 4.453, 5.309, 6.305, 8.203, 8.977, 9.844, 10.734, 11.648, 12.504, 13.242, 13.898, 14.391, 14.812], // 3000 Hz (as now)
    [0.926, 1.570, 2.461, 3.445, 4.301, 5.074, 6.176, 8.039, 8.824, 9.668, 10.582, 11.496, 12.375, 13.078, 13.699, 14.191, 14.613], // 2750 Hz
    [0.984, 1.641, 2.496, 3.387, 4.137, 4.840, 6.059, 7.957, 8.742, 9.609, 10.512, 11.414, 12.246, 12.938, 13.523, 13.992, 14.355], // 2500 Hz
    [1.031, 1.734, 2.520, 3.281, 3.938, 4.652, 5.953, 7.840, 8.648, 9.516, 10.406, 11.285, 12.105, 12.797, 13.359, 13.805, 14.145], // 2250 Hz
    [1.125, 1.746, 2.449, 3.117, 3.680, 4.465, 5.777, 7.629, 8.402, 9.270, 10.184, 11.109, 11.918, 12.621, 13.137, 13.547, 13.863], // 2000 Hz (as now)
    [1.195, 1.781, 2.391, 2.930, 3.410, 4.348, 5.648, 7.523, 8.320, 9.199, 10.113, 11.016, 11.777, 12.410, 12.938, 13.324, 13.629], // 1750 Hz
    [1.266, 1.781, 2.273, 2.695, 3.199, 4.160, 5.473, 7.371, 8.168, 9.059, 9.973, 10.852, 11.602, 12.211, 12.680, 13.031, 13.301], // 1500 Hz (as now)
    [1.301, 1.734, 2.098, 2.438, 3.070, 4.008, 5.332, 7.254, 8.051, 8.953, 9.902, 10.770, 11.508, 12.070, 12.469, 12.797, 13.031], // 1250 Hz
    [1.277, 1.605, 1.875, 2.320, 2.953, 3.879, 5.227, 7.160, 7.992, 8.871, 9.832, 10.699, 11.402, 11.918, 12.281, 12.562, 12.785], // 1000 Hz (as now)
```

`OpeningBand` becomes `top <= 6 ? 0 : top <= 12 ? 7 : 13`, with tops numbered 0 (8000 Hz) to 15 (1000 Hz).

`MinimumCapKhz` must use row 13 (1500 Hz). It is `KhzAt(6, ...)` today, and row 6 of sixteen is 3500 Hz, which would raise the minimum cap from 8.4 to 9.6 kHz without saying so. The other places that count or index bands: `TransmitLimits` (eight nibbles in 32 bits, four bytes, loops of eight, the shift in `MaxDrive`), the loop and bytes in `LimitsFor`, the band arrays of eight and the `< 8` check in `LinkAdaptation`, the adjacent-band step in its narrow-band learning, the band name in `TraceText`, and the row numbers in `CapRfEvidenceTests` (2, 3, 5, 6 become 3, 5, 11, 13) and `OccupiedBandwidthCapTests`.

### Not established

- Every new figure is simulation. The 0.7 kHz guard comes from a bench measurement of the eight present bands. The 0.35 kHz allowance is not a radio measurement: it came from the cap proof in the simulator, with two radios' measured audio responses. Both are carried over unchecked. The recording that decides most is a 3000 Hz top with a 492 Hz low edge; then 3500, 4500 and 5750 Hz, where the opening decides, and the probe.
- Everything assumes a flat transmitter. On one whose response rises with frequency, a raised low edge moves power to where the deviation is higher and would widen more than 0.2 kHz.
- The new tops' headers were measured with a stand-in format number, since the library cannot yet name them; the header only changes the bits of the opening's symbols.

## The probe (23 December 2026)

The final probe of draft #161: six symbols of random phases, each tone at the power a full-band tone has at full drive, no clip (table and level as at commit 452b085). Measured with the probe's own renderer; all of it is the FM model. To measure again after a change: `tools/occupied-bandwidth-158/probe-lab.sh [ref] [outdir]`.

A "window" is the cap meter's, one Hann window over the stretch named. "Any window" below is the widest of the whole probe, one symbol, two symbols and 50 ms, starting anywhere in steps of a sixteenth of a symbol. The figures for the widest symbol and the whole probe agree with those recorded in #161 to 0.01 kHz.

### The probe's own cap table

kHz, the widest over any window, no guard, by top and calibrated peak deviation (`probe-table.csv`; per window in `probe-real.csv`). This is what a cap should be checked against, with the 1.05 kHz guard added.

| top, Hz | 2 | 3 | 4 | 5 | 5.85 | 6.5 | 7 | 8 | 9 | 10 |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 8000 | 4.62 | 7.48 | 9.77 | 11.62 | 12.77 | 13.59 | 13.92 | 14.84 | 15.56 | 16.55 |
| 6500 | 4.36 | 6.75 | 8.74 | 10.01 | 11.06 | 11.53 | 11.72 | 12.45 | 13.22 | 14.23 |
| 5750 | 4.15 | 6.33 | 8.02 | 9.38 | 9.91 | 10.43 | 10.73 | 11.32 | 12.21 | 12.96 |
| 5000 | 3.91 | 6.05 | 7.45 | 8.20 | 8.91 | 9.30 | 9.54 | 10.17 | 11.09 | 11.98 |
| 4500 | 3.70 | 5.65 | 6.73 | 7.62 | 8.16 | 8.53 | 8.93 | 9.56 | 10.22 | 10.99 |
| 4000 | 3.54 | 5.34 | 6.21 | 6.96 | 7.45 | 7.80 | 8.11 | 8.95 | 9.61 | 10.45 |
| 3500 | 3.38 | 4.99 | 5.81 | 6.33 | 6.75 | 7.03 | 7.24 | 7.85 | 8.79 | 9.61 |
| 3000 | 3.28 | 4.41 | 5.16 | 5.65 | 5.95 | 6.38 | 6.61 | 7.45 | 8.04 | 8.55 |
| 2750 | 3.12 | 4.20 | 4.69 | 5.25 | 5.53 | 5.98 | 6.28 | 6.91 | 7.57 | 8.20 |
| 2500 | 2.91 | 3.75 | 4.38 | 4.80 | 5.25 | 5.74 | 6.21 | 6.59 | 7.20 | 7.88 |
| 2250 | 2.77 | 3.59 | 4.05 | 4.41 | 4.92 | 5.32 | 5.51 | 6.23 | 6.70 | 7.31 |
| 2000 | 2.51 | 3.38 | 3.73 | 4.05 | 4.50 | 4.92 | 5.18 | 5.77 | 6.33 | 6.77 |
| 1750 | 2.32 | 2.95 | 3.31 | 3.56 | 4.15 | 4.50 | 4.69 | 5.23 | 5.72 | 6.33 |
| 1500 | 2.20 | 2.62 | 2.95 | 3.35 | 3.77 | 4.20 | 4.38 | 4.97 | 5.30 | 5.91 |
| 1250 | 1.97 | 2.32 | 2.48 | 3.00 | 3.44 | 3.73 | 3.96 | 4.38 | 4.69 | 5.16 |
| 1000 | 1.69 | 1.90 | 2.37 | 2.58 | 2.88 | 3.19 | 3.33 | 3.68 | 4.08 | 4.41 |

### The widest probe each cap permits

Six symbols, guard included, the top edge in Hz. "Row rule" is the design's: the payload table's row for that top at the probe's own drive.

| deviation, kHz | 11 kHz cap: any window | 11 kHz: row rule | 16 kHz cap: any window | 16 kHz: row rule |
|---:|---:|---:|---:|---:|
| 2 | 8000 | 8000 | 8000 | 8000 |
| 3 | 8000 | 8000 | 8000 | 8000 |
| 4 | 8000 | 8000 | 8000 | 8000 |
| 5 | 5750 | 6500 | 8000 | 8000 |
| 5.85 | 5750 | 5750 | 8000 | 8000 |
| 6.5 | 5000 | 5000 | 8000 | 8000 |
| 7 | 5000 | 5000 | 8000 | 8000 |
| 8 | 4500 | 4500 | 8000 | 8000 |
| 9 | 4000 | 4000 | 6500 | 6500 |
| 10 | 3500 | 3500 | 6500 | 6500 |

The two agree except at an 11 kHz cap and 5 kHz of deviation, where the row rule picks one top too wide (6500 against 5750). The row is close for this probe over its whole length (at most 0.13 kHz under it) and not over short windows, which read up to 0.62 kHz over the row and 0.68 over the probe's own whole figure. Use the probe's own table.

### The join

A burst and the probe straight after it as one piece of audio, at drives 0 and +6, deviations 2, 4, 5.85, 8 and 10 kHz, all sixteen probe tops (`probe-join.csv`). How far a window across the join reads over the widest window of that length on either side, largest of any deviation:

| before the probe | 1 symbol | 2 symbols | 50 ms | whole, over the wider of the two alone |
|---|---:|---:|---:|---:|
| data burst, each top | 0.12 | 0.07 | 0.16 | 0.01 |
| identification | 0.12 | 0.06 | 0.16 | 0.01 |
| lone report | 1.20 | 0.69 | 1.12 | 0.09 |

A report is shorter than one averaging frame, so it and its join are each measured as one window. The one real excess is after a lone 1.5 kHz report at drive 0: up to 1.2 kHz over for one symbol, worst into a 5000 to 6500 Hz probe at 10 kHz of deviation, where it can put a 16 kHz cap over by about 0.5 kHz.

### The join after a lone report

A report followed straight away by a probe can read wider across the join than the report alone, when the probe is wide. So the probe after a lone report has a limit of its own. Measured with every report the cap lets a station send (each opening, every whole drive from 0 to +9 that the opening's row allows, 64 headers), the report read on its own with a resting carrier after it, and the training symbols of #165. A top is allowed when no window of one symbol, two symbols or 50 ms across the join reads over the cap, unless the report alone already reads within 0.1 kHz of it. The permitted top is made never to rise with deviation: each row is the narrowest measured at that deviation or below (`probe-join-row.csv` has both, per top in `probe-join-detail.csv`). Widest probe top, Hz:

| deviation, kHz | 11 kHz cap: probe on its own | 11 kHz: after a lone report | 16 kHz cap: probe on its own | 16 kHz: after a lone report |
|---:|---:|---:|---:|---:|
| 2 | 8000 | 8000 | 8000 | 8000 |
| 3 | 8000 | 8000 | 8000 | 8000 |
| 4 | 8000 | 5000 | 8000 | 8000 |
| 5 | 5750 | 5000 | 8000 | 8000 |
| 5.85 | 5750 | 4000 | 8000 | 8000 |
| 6.5 | 5000 | 3500 | 8000 | 6500 |
| 7 | 5000 | 3500 | 8000 | 6500 |
| 8 | 4500 | 3500 | 8000 | 5000 |
| 9 | 4000 | 3500 | 6500 | 5000 |
| 10 | 3500 | 3500 | 6500 | 5000 |

**Using it.** Between the listed deviations, use the row for the next higher one; rounding down or to the nearest can permit too wide a probe. Above 10 kHz there is no row. It must be measured again after #163, now that the 1.5 kHz opening is six training and four header symbols and the header has grown.

It is stricter than the cap's own definition, which is over the whole burst and the opening and lets short slices scatter over: this is a safe choice, and at the usual setting (11 kHz cap, 5.85 kHz of deviation) it costs a probe after a lone report 5750 -> 4000 Hz. It takes the worst of many reports, and some rows turn on very little: at that setting 4500 Hz is over by 0.02 kHz, one step of the measurement. A narrow probe adds nothing to a report. The join measurements in the section above were made with the earlier training symbols and count the report's own last symbol against the join; this table replaces them.

### Not covered

One flat transmitter model, no filtering, nothing on a radio. The 1.05 kHz guard is the payload table's; nothing has measured how far the model reads under a radio on this probe. The deviations above about 7 kHz also meet #164 on the payload side.
