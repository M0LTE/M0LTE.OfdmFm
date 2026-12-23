# The occupied-bandwidth cap

Status: built (#887, slice 1), with the join to calibration from slice 2 (#54) and the opening window of every burst. One optional setting, a table of occupied bandwidth, a clamp on every burst, and a Transmit item that tells neighbours what the station will use. The figure is unverified until the transmitter's deviation is calibrated and verified once a neighbour's sounding supplies it; the trace says which.

## What it is

`occupied-bandwidth-khz` is the widest 99 percent power bandwidth the station's radio signal may have, as ITU Radio Regulations 1.153 defines occupied bandwidth: 0.5 percent of the mean power may lie outside each edge. Absent, the station has no cap, as before.

It is not a channel spacing and not a mask. A spacing is not a limit until someone says which emission fits it, and that differs by service and country; a mask needs a reference level and a resolution bandwidth and cannot be reduced to one number. The 99 percent figure is what a licence's emission designator states and what an IQ recording measures directly. The usual pairs are guidance only: a 12.5 kHz channel normally carries an 11 kHz emission (11K0) and a 25 kHz channel a 16 kHz one (16K0), so an operator on 12.5 kHz spacing sets 11, not 12.5. Every figure here is an occupied bandwidth.

## The table

The library holds the 99 percent occupied bandwidth of a burst against its standard band and its root mean square deviation, measured from an FM model over the whole burst with the opening included, plus a 0.7 kHz guard for how far the model read under a bench measurement and 0.35 kHz for the spread between formats at one band and drive. The proof found up to 0.33 kHz of that spread on a pair of radios with measured audio responses. The points are in `OccupiedBandwidth.cs` and the measurement that produced them is `CapTableLabTests` (`SM_CAP_LAB=1`).

The table is a whole-burst figure, and the cap must hold over every window of a burst. The opening is the widest window: the renderer sends it on a wider band than the payload, all 333 carriers up to 8 kHz for the formats above 3 kHz, up to 3 kHz for the 3 and 2 kHz bands and up to 1.5 kHz for the 1 and 1.5 kHz bands. An RF check of a measured narrow FM data port, whose transmitter is linear to full scale, found that the payload row is not an upper bound on the opening: the first 88 ms of a 4 or 5 kHz burst measured 12.6 to 15.3 and 12.8 to 17.2 kHz against payload rows of 9.9 to 12.5 and 10.7 to 15.9, while the 8 kHz band's row at the same drive covered it within 0.2 to 0.95 kHz. The 2 kHz band opens on 3 kHz and measured 0 to 0.2 kHz over its payload row; the 1.5 kHz identification holds. The cap therefore uses the higher of the payload band's figure and the opening band's figure.

The model was checked at 5.85 kHz of full-scale peak deviation. A station with a calibration from a neighbour (slice 2, on main) uses its measured peak deviation, and the cap is then true in measured kHz and its trace says the cap is verified; a station without one assumes 5.85, moves the lookup along the same curve, and its trace says the cap is unverified:

```
Occupied bandwidth cap of 11 kHz is unverified: assuming 5.85 kHz peak deviation at full scale until the transmitter is calibrated
```

A band's limit is the highest whole total drive whose figure, both margins included, is no more than the cap over the payload band and over the opening band. A band that does not fit even at drive 0 is not used. The opening is on a wider band than the payload for every band but the 8 and 1.5 kHz ones, so it sets the limit in the 6.5, 5, 4, 2 and 1 kHz bands. The 4 and 5 kHz bands, and the 6.5 kHz one, are not used under an 11 kHz cap because their openings are on the 8 kHz band; a narrower opening (#991) would restore them. The limits are worked out again when a calibration arrives or ages out. With the assumed deviation:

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

## The Transmit item

Tag 4, four bytes: a nibble for each of the eight standard bands, band 0 in the top nibble of the first byte and band 7 in the bottom nibble of the fourth. A nibble is the highest total drive in decibels the station will use in that band, 0 to 9, or 15 for "band not used". It travels in the extension block of a burst to one station, beside the capability word and only when "report wanted" is set (so at first contact and whenever a report is being asked for), and in every identification burst after the station id. A station with no cap sends neither: absent means no limits, which is what a receiver assumes anyway. A station that does not know the tag skips it, as it skips any item.

The receiver keeps the limits against the sender. A band marked not used is left out. Every other format is judged at the drive the limit leaves it, which is what the sender renders it at: a 4 kHz band with a limit of +1 judges its +6 dB robust formats at +1, so they remain usable and are not read as a path that has got worse. The limits take effect for the burst that carried them, before its own measurement is used; the receiver measures a clamped burst against the drive that was used, not the format's own. A neighbour whose limits have not been heard is assumed to have none, which is always safe.

An older station shows no item and is treated that way. It may recommend a format a capped station renders below its format drive; the capped station still sends it, clamped, and the older station decodes it and reads the path as worse by up to the reduction, the safe side. A station built before this slice neither announces nor honours limits and still interoperates.

## What the cap costs

The cap is a fact about the licence, not a tuning choice, so its cost is recorded rather than optimised away. The proof is the simulator's unlike-radio cases and the 20-scenario loss baseline at no cap, 11 kHz and 16 kHz, seeds 1 to 8: every burst measured with the same FM model against the cap, over the whole burst and over its opening, the delivered count and rate recorded per scenario, and a pair with one end ignoring the item shown to still deliver. `OccupiedBandwidthCapProofTests` (`SM_MASK_GATE=1`) runs it and prints every figure; the results are below.

## Results

`SM_MASK_GATE=1 dotnet run --project tests/M0LTE.OfdmFm.Tests -- -class "M0LTE.OfdmFm.Tests.CapProof*"` runs the unlike-radio cases and the 20-scenario loss baseline (the 17 baseline scenarios and the three measured-channel ones) at no cap, 11 kHz and 16 kHz, seeds 1 to 8. Every burst was measured with the same FM model at 5.85 kHz full-scale deviation, on the station's own samples after the host's level and the sound card and before the radio's audio filters, over the whole burst and over its opening; the widest window in any capped run is the largest figure any station reached.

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

The same as the present table's. A data burst of the top rung (31) with the opening included and the lead-in left out, 64 payload symbols, a 30 byte datagram and padding, no clip filter, only the peak limit. Total drives -21 to -3 dB in 3 dB steps and 0 to +9 dB in 1 dB steps. The audio modulates a constant-envelope carrier at 5.85 kHz of full-scale peak deviation; the spectrum is averaged over half-overlapped 8192 point Hann windows and the figure is the width, symmetric about the carrier, holding 99 percent of the power (steps of about 12 Hz). The present table is one burst per point. It adds 0.7 kHz because the model read under a bench measurement and 0.35 kHz for the spread between formats on a measured pair of radios.

The lab first reproduced the present table: all 136 points (eight bands, 17 drives) to within 0.047 kHz, most of them exactly, and the measured root mean square of every burst, at every top and low edge, within 0.0023 of the table's figure for its drive. The lab's own renderer, needed for tone ranges the library does not have, gives the library's samples bit for bit on the library's formats (`CapLabWaveTests`).

Run it with `SM_CAP_LAB=1 SM_CAP_LAB_DIR=<dir> M0LTE.OfdmFm.Tests -class "M0LTE.OfdmFm.Tests.CapTableLabTests"` (about two and a half minutes on six cores). The results are in [`occupied-bandwidth-158/`](occupied-bandwidth-158/): `bursts.csv` (every top, low edge and drive, over eight trials that vary the rung, payload and burst number), `openings.csv`, `clipfilter.csv` and `probe.csv`. Figures in the files have no guard added.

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

Spread over the eight trials at one point is at most 0.21 kHz (largest at the narrow tops), and no trial read more than 0.15 kHz over the table's own trial.

### The low edge

Cutting tones off the bottom does not matter at the drives a transmitter near the assumed deviation uses. 492 Hz against 211 Hz, top rung, kHz without the guard:

| top | drive 0 | +3 | +6 | +9 |
|---|---:|---:|---:|---:|
| 1000 Hz, from 211 | 7.21 | 9.86 | 11.92 | 12.79 |
| 1000 Hz, from 492 | 7.23 | 9.83 | 12.02 | 12.97 |
| 3000 Hz, from 211 | 8.20 | 10.73 | 13.24 | 14.81 |
| 3000 Hz, from 492 | 8.32 | 10.83 | 13.43 | 15.00 |
| 8000 Hz, from 211 | 12.35 | 14.57 | 17.02 | 19.58 |
| 8000 Hz, from 492 | 12.43 | 14.63 | 17.04 | 19.69 |

Over every top, drive, trial and the three raised low edges, the widest reading above the 211 Hz table point is 0.21 kHz. At very low deviation (the -21 and -18 dB points, which a calibrated low-deviation transmitter's lookup can reach) a raised low edge reads up to 0.79 kHz narrower, never materially wider. So one row per top is enough and it is the 211 Hz one. The 0.21 kHz comes out of the same 0.35 kHz allowance as the format spread; the two together have not been measured on radios.

### The opening and short bursts

The cap accounts for the opening by taking the larger of the top's row and the row of the band the opening is on. For sixteen tops that is: 8000 to 3500 Hz open on the full band (row 8000), 3000 to 1750 Hz on 3000, and 1500 to 1000 Hz on 1500. Measured over the opening window alone, the new tops exceed that figure by at most 0.26 kHz, as the present bands do (0.24 at 3000 Hz; 0.40 at 8000 Hz at the -21 dB point only). Whole bursts of 4, 16 and 252 symbols exceed it by at most 0.21 kHz. The first 50 ms reads up to 0.97 kHz over it in the narrow openings, the present bands included; the RF check already allows the onset that much.

A drive offset above zero is rendered with the clip filter, which sets the level by the peak and not by the drive. Over every top, offsets to total drive +9, and 8, 16 and 64 symbols, it never read more than 0.04 kHz over the table (usually well under), so the table still bounds it. This was measured with the low edge at 211 Hz only.

### The probe

**Provisional: the real probe table does not exist yet and this must be measured again on it.** The waveform here is built from the design's description: constant amplitude, phase quadratic in the tone index, a different cyclic shift each symbol, from the first tone to each top, each tone at the power of a full-band tone at 3 dB over full drive. Its crest factor came out at 5.1 to 5.6 dB (design: about 5.5).

| top, Hz | tones | total drive, dB | 64 symbols | 2 | 4 | 6 | widest single symbol | table row at that drive |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 8000 | 333 | +3.0 | 14.05 | 13.73 | 13.69 | 13.78 | 14.91 | 14.57 |
| 6500 | 269 | +2.1 | 11.55 | 11.45 | 11.45 | 11.47 | 12.21 | 12.38 |
| 5750 | 237 | +1.5 | 10.36 | 10.20 | 10.21 | 10.22 | 10.90 | 11.32 |
| 5000 | 205 | +0.9 | 9.23 | 8.99 | 9.03 | 9.11 | 9.61 | 10.20 |
| 4500 | 184 | +0.4 | 8.45 | 8.25 | 8.30 | 8.37 | 8.81 | 9.49 |
| 4000 | 162 | -0.1 | 7.62 | 7.45 | 7.51 | 7.57 | 7.97 | 8.75 |
| 3500 | 141 | -0.7 | 6.94 | 6.63 | 6.82 | 6.90 | 7.12 | 8.08 |
| 3000 | 120 | -1.4 | 6.15 | 5.99 | 6.07 | 6.11 | 6.47 | 7.21 |
| 2750 | 109 | -1.9 | 5.77 | 5.54 | 5.70 | 5.74 | 6.21 | 6.82 |
| 2500 | 98 | -2.3 | 5.39 | 5.19 | 5.29 | 5.38 | 5.91 | 6.44 |
| 2250 | 88 | -2.8 | 5.07 | 4.79 | 4.95 | 5.07 | 5.65 | 6.07 |
| 2000 | 77 | -3.4 | 4.73 | 4.45 | 4.63 | 4.72 | 5.34 | 5.59 |
| 1750 | 66 | -4.0 | 4.36 | 4.05 | 4.24 | 4.33 | 4.97 | 5.15 |
| 1500 | 56 | -4.7 | 4.03 | 3.80 | 3.97 | 4.00 | 4.57 | 4.66 |
| 1250 | 45 | -5.7 | 3.59 | 3.46 | 3.53 | 3.55 | 4.03 | 4.12 |
| 1000 | 34 | -6.9 | 3.12 | 3.02 | 3.06 | 3.08 | 3.40 | 3.56 |

kHz without the guard. The 64 symbol column is the table's method; 2, 4 and 6 are one window each. The steady figure is 0.46 to 1.14 kHz under the table row at the probe's drive, so taking the cap figure from that row, as the design says, is safe for this waveform. The one thing over the row is a single full-width symbol, by 0.34 kHz. With no cap the full-width probe is 14.05 kHz by the model (15.1 with the guard), against the design's estimate of about 15.6. By the table row, under a 16 kHz cap the probe can use all the tones and under 11 kHz it reaches 4500 Hz.

### The proposed table

In the form `OccupiedBandwidth.cs` holds it, over the same `Rms` points; `RmsAtDrive` is unchanged. The eight present rows are kept exactly as they are.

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

### Not established

- Every new figure is simulation. The 0.7 kHz guard and 0.35 kHz spread come from radio measurements of the eight present bands and are carried over unchecked. An IQ recording of a few new tops (3500, 4500 and 5750 Hz, where the opening decides), a raised low edge and the real probe would confirm it.
- The new tops' headers were measured with a stand-in format number, since the library cannot yet name them; the header only changes the bits of the opening's symbols.
