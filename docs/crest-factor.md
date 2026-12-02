# Using the drive headroom: what peak handling buys

Status: measured, not shipped. The station's rendering is unchanged: the default is the prototype's, and the method below is behind an internal test seam. The numbers say the headroom is worth about 2 dB of average level and at most one ladder rung, not the 4 to 6 dB a 12 dB crest factor suggests, and the bands do not all gain. The decision and the on-air check are the supervisor's.

## The question

A burst is built as OFDM symbols and scaled so that its root mean square level is 12.8 dB under full scale at the format's 0 dB drive, then held at 0.95 of full scale. The crest factor of the payload is 10.9 to 14.1 dB, so the peaks set the level and most of the sound card's range is unused. In FM the root mean square deviation is what buys signal to noise, so the question is how much average level can be won by handling the peaks, and what the peak handling costs in in-band error and occupied bandwidth.

The sound card is the hard limit: GB7WIN's audio path is linear to full scale, 5.2 kHz peak deviation at 0 dBFS and no limiting anywhere, so a burst driven above full scale is clipped by the card and the clipped audio is what deviates the carrier. A clipped audio waveform has harmonics, and in FM those harmonics are deviation at those frequencies, so plain clipping widens the radio spectrum. A filter after the clip removes them, at the cost of peak regrowth.

## The model

`SimNode.SoundCardClip` (test project) is the sound card: when set, the samples the station hands to the audio layer are held at that level before the radio's own filters, and the count of samples it touched is kept on the node. `SimNode.HostLevelDb` is the host's level before it, as `pdn-ofdm --level` is. The card is null and the host level 0 by default, so no existing test changes.

`BurstRenderer.ExtraDriveDb` (internal, test seam) drives a burst above its format's level. `Station.RenderExtraDriveDb` passes the same to every renderer the station makes, so the loss scenarios and the unlike-radio cases can be run at a drive without changing the station's default. Both are off (0) by default.

The renderer's method applies to data and identification bursts. A lone report is a header-only burst with no payload, and it stays at its own drive in this work: driving it would subject its training and header to the same clip and filter, and the far end measures a report's path from that opening, so the question is part of the receiver model below rather than a free gain. The candidates are implemented in the test project's `PeakHandlingLab`, which renders a burst at a stated extra drive and applies one of:

- **Plain**: the station's existing rendering, scale to the drive and clip at 0.95.
- **Clip and filter, per symbol**: each symbol is clipped at 0.95, transformed, held to the carriers the opening already occupies, transformed back, and its cyclic prefix is copied from the filtered tail; four passes, then the burst is scaled to the 0.95 peak. This is the candidate that would ship: it cannot add spectrum outside the band the burst already uses.
- **Peak window**: each sample over the limit is scaled by a raised-cosine trough 64 samples either side. A standard receiver-transparent shaper, measured for comparison.
- **Tone reservation**: poorer, because the spare carriers are only spare during the payload. A level step between the opening and the payload is not something the present receiver tolerates: with the opening at its old level and the payload 4 dB hotter, the payload's check fails even on a clean channel. That is recorded, not pursued.

## Peak, error and spectrum against drive

The figures are for one burst of the format named, 32 payload symbols, at the stated extra drive, after the method. Root mean square is over the body, peak to average is peak over root mean square, EVM is the per-carrier error against the clean burst at the same drive with each carrier's own complex gain fitted out over the symbols, and `fm` is the 99 percent occupied bandwidth of the FM signal at 5.85 kHz full-scale deviation, computed from the burst's audio by integrating it to phase and taking the complex baseband's spectrum. The model gives 8.9 kHz for a 4 kHz format at its own drive and 14.2 kHz at 6 dB over, against the trial's measured 9.6 and 14.1, so it is the right instrument for the occupied-bandwidth question.

| format, band | method | drive | rms gain, dB | PAPR, dB | EVM, dB | worst carrier, dB | FM 99 percent, kHz |
|---|---|---|---|---|---|---|---|
| 124, 4 kHz | plain | 0 | 0.0 | 12.4 | clean | clean | 8.9 |
| 124, 4 kHz | plain | +2 | 2.0 | 10.4 | -43.1 | -40.9 | 10.5 |
| 124, 4 kHz | plain | +4 | 3.9 | 8.4 | -31.9 | -29.3 | 12.4 |
| 124, 4 kHz | plain | +6 | 5.7 | 6.6 | -23.9 | -21.0 | 14.2 |
| 124, 4 kHz | clip-filter | +2 | 1.8 | 10.5 | -39.8 | -38.3 | 10.4 |
| 124, 4 kHz | clip-filter | +4 | 3.4 | 8.9 | -29.2 | -26.8 | 11.9 |
| 124, 4 kHz | clip-filter | +6 | 4.9 | 7.4 | -22.0 | -19.6 | 13.2 |
| 190, 2 kHz | plain | +2 | 2.0 | 10.4 | -41.8 | -40.1 | 9.3 |
| 190, 2 kHz | clip-filter | +2 | 1.6 | 10.7 | -37.9 | -36.2 | 9.0 |
| 90, 5 kHz | plain | +2 | 2.0 | 10.4 | -40.8 | -38.7 | 11.2 |
| 90, 5 kHz | clip-filter | +2 | 1.7 | 10.6 | -37.8 | -35.6 | 10.9 |
| 31, 8 kHz | plain | +2 | 2.0 | 10.4 | -46.9 | -44.5 | 13.9 |
| 31, 8 kHz | clip-filter | +2 | 1.6 | 10.8 | -40.5 | -38.1 | 13.6 |

The first thing the table settles is that the crest factor is not free. At +2 dB the in-band error is still 38 to 47 dB below the signal, so the level gain is almost all available; at +4 the error is 29 to 32 dB down, and the effective signal to noise falls at the top rungs where the per-carrier requirement is 21 to 30 dB. At +6 the error is 22 to 24 dB down and the rungs that were working stop. The sweet spot is +2 to +3 dB, not the 5 or 6 dB the 12 dB crest suggests. Filtering the out-of-band products costs about 0.2 to 0.5 dB of the average gain (the peak regrows) but keeps the spectrum inside the band: the plain clip at +4 takes the 4 kHz format to 12.4 kHz occupied, the clip-filter to 11.9, and at +6 to 14.2 against 13.2.

## The rate ladder

The ladder is one burst of each format, the fewest symbols that carry a 30 byte datagram (four at the top rungs), over the simulator's FM-shaped noise, decoded by the library's own receiver on seeds 1 to 8. The noise is 0.32 root mean square at path gain 1. That is the level at which the baseline's ceilings are within one rung of the trial's 13:54 ladder: 2 kHz 29 against 28, 4 kHz 26 against 26, 5 kHz 25 against 23, and at each the next rung fails on most or all seeds as it did on the trial. The measured per-carrier quality at this noise is 21 to 29 dB on the top rungs, against the trial's 23 to 29. The numbers below are the fastest rung all eight seeds decoded.

| band | baseline | plain +2 | clip-filter +2 | best gain |
|---|---|---|---|---|
| 2 kHz | 29 (12.70) | 30 (14.38) | 29 | plain, one rung |
| 3 kHz | 27 (15.45) | 27 | 27 | none |
| 4 kHz | 26 (18.43) | 27 (20.86) | 27 | either, one rung |
| 5 kHz | 25 (20.61) | 25 (26 is 7/8) | 25 | none on the eight-seed rule |
| 6.5 kHz | 24 (23.89) | 25 (27.04) | 25 (27.04) | either, one rung |
| 8 kHz | 23 (26.13) | 24 (29.58) | 23 | plain, one rung |

So a uniform +2 dB drive with plain clipping, the simplest candidate, buys one rung in four of the six bands and nothing in two. The clip-filter at +2 buys one rung in the 4 and 6.5 kHz bands, because its average gain is 0.2 to 0.4 dB smaller and the 2 and 8 kHz thresholds sit just above. The effective signal-to-noise gain is 1.95 dB for plain (2.0 dB of drive less 0.05 dB of error at the top rungs) and 1.6 to 1.75 dB for the clip-filter. There is no band where either method makes a working rung fail: the top rung of each band was already failing, and the +4 and +6 runs show where the next steps cost more than they buy.

At +3 plain the 2 kHz band returns to 29 (rung 30 falls from 8/8 to 2/8) and the 4 kHz stays at 27; at +4 the 4 kHz returns to 26. The extra drive is not monotonically good: the error grows faster than the level once the effective signal to noise passes about 20 dB. The 5 kHz band's rung 26 is 7/8 at +2 and +4, close enough that another seed set could call it a gain, but the eight-seed rule does not.

## The occupied bandwidth and #887

At +2 plain, the 99 percent occupied bandwidth grows by 1.3 to 1.6 kHz in every band: 2 kHz 7.7 to 9.3, 4 kHz 8.9 to 10.5, 5 kHz 9.7 to 11.2, 6.5 kHz 11.1 to 12.4, 8 kHz 12.4 to 13.9. The 4 and 5 and 2 kHz formats stay inside a 12.5 kHz channel; the 6.5 kHz format is at its edge; the 8 kHz format is already at 12.4 at its own drive and is not a 12.5 kHz signal at either level. The clip-filter at +2 is 0.1 to 0.4 kHz narrower than plain, because it removes the products above the opening's band, but the growth that remains is the average deviation itself, not splatter: a band-limited signal with a higher root mean square deviation has a wider FM spectrum even with no new audio frequencies. There is no method here that raises the average level without widening the occupied band. That is the cost #887's cap has to weigh.

## What it did to the baseline

The 17-scenario loss baseline over seeds 1 to 8, with every station driven 2 dB over its format's drive (`SM_TX_EXTRA_DB=2`, plain clipping, the sound card limit off), against the committed 0.4.0 run on the parent commit (`docs/channel-sharing.md`, "After the classification (#976)"):

| measure | before | after | change |
|---|---:|---:|---:|
| delivered, all 17 | 6855 | 7034 | +2.61 percent |
| bursts lost to another station | 591 | 416 | -29.6 percent |
| impulses-heavy delivered | 343 | 398 | +16.0 percent |
| three-impulses delivered | 372 | 397 | +6.7 percent |
| hidden-impulses delivered | 565 | 597 | +5.7 percent |
| flutter-20hz-0.5 delivered | 259 | 252 | -2.7 percent |
| impulses-moderate bursts lost to another station | 25 | 33 | +32 percent |

No scenario's delivered total falls by more than 3 percent: the worst is `flutter-20hz-0.5` at -2.7. One scenario's overlap rises by more than 10 percent: `impulses-moderate`, 25 to 33, on a small base. That is the brief's stop condition as well as the every-band one. The heavy impulses gain most, which is what a 2 dB rise in signal should do; the total overlap falls by 30 percent because the higher rate shortens bursts.

## What it did to the unlike radios

Seeds 1 to 8, each direction of each case, with the same +2 dB. The measured trial pair is neutral: 293 and 263 delivered of 312 before, 293 and 259 after. Reading at one end improves 274 to 279 and Winchester at one end 266 to 300 (12.8 percent); the transmitter cut at 3 kHz improves 202 to 239 (18.3 percent); the receiver cut with a lost first 150 ms more than doubles, 83 to 168 and 46 to 146. The narrow measured curve falls 296 to 288 and the receiver cut at both ends 304 to 296, both under 3 percent. The shaped trial pair's Reading direction falls 229 to 178 (22.3 percent) while its other direction rises 179 to 203; that case is a sensitivity, with each end filtered twice, not a measured path. The tests that pin these cases were already failing on the parent commit after #976, so not every failure is this change.

## The decision

Not shipped. The method is a clear win in four bands and a near miss in the fifth, and it widens the occupied bandwidth by 1.3 to 1.6 kHz, which is within a 12.5 kHz channel for the 2 to 5 kHz formats but not for the 6.5 and 8 kHz ones. It is not a clear win in every band, and the `impulses-moderate` overlap rises from 25 to 33 (32 percent), which is the brief's other stop condition. The default stays as it is and this is a DECIDE for the supervisor. The on-air check worth running is the 13:54 three-band ladder again, full power and 5 W, at formats 190, 124 and 90, with the station's internal 2 dB and without: if 190, 124 or 90 moves from 0/2 to 2/2, the 2 dB is real on the path; if not, the simulator's 2 dB is the same 2 dB the trial's margin already said was not enough. That check needs a test build, because the host's `--level` still refuses anything past +0.4 dB: the station's own peak is 0.95 and the tool has no way to ask for the internal drive. The meaning of `--level 0` is unchanged, a burst at -12.8 dBFS root mean square and 0.95 peak, because nothing shipped.

What would change the decision: a crest-factor method with no in-band error at 5 or 6 dB of average gain. Tone reservation on the carriers between the payload band and the opening band is the obvious one, and it fails here for a receiver reason rather than a radio one: the present receiver's equaliser and noise estimate take the opening's level as the burst's level, so a payload 4 dB hotter than its opening fails its check even on a clean channel. That is worth its own piece of work before the peak headroom can be spent further. The receiver's quality measurement also rebuilds each burst through the sender's peak limit at the format's drive; a peak-handled burst no longer matches that model, which is why the measured quality went invalid at the higher drives even when the payload decoded. Any shipped method needs the receiver's model changed with it.

## Reproducing it

The lab and the ladder are gated tests in the library's test project. `SM_PEAK_LAB=1` turns on `PeakHandlingLabTests` (the table above), `PeakNoiseCalibrationTests`, and `PeakLadderTests` (`SM_LADDER=cal` for the noise calibration, `plain` or `icf` or `renderer` for the ladder at the top rungs, `fail` for the per-seed verdicts). The loss baseline and the unlike-radio cases are the library's usual gated classes; `SM_TX_EXTRA_DB=2` puts every station 2 dB over its format's drive with the sound card limit off, and `SM_TX_PEAK_HANDLING=1` uses the clip-filter instead. Nothing here was transmitted and neither radio was keyed.
