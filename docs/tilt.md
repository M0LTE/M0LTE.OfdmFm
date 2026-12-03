# The tilt lab: can transmit shaping flatten a sloping path?

Status: measured, not shipped. The station is unchanged: the default rendering has no pre-emphasis, and the only test seam is the lab in the test project. This page answers the question design section 2 left open: several paths tilt by 2 to 11 dB across the band, the receiver already equalises each carrier and cannot change signal to noise, so only shaping the transmitted spectrum could flatten the path, and the design estimated that it would not pay. The measurement says whether it does.

## The question

A sloping path gives the carriers at the bottom of the band more signal to noise than the ones at the top. The receiver's equaliser removes the slope from the signal but not from the noise, so the margin is set by the top carriers. Pre-emphasis at the transmitter raises them, at the cost of the bottom carriers and, more importantly, of peak headroom: the sound card, the transmitter and the occupied-bandwidth limit are peak or average limits, and a signal with a bigger peak-to-average ratio cannot use as much average level at the same full scale.

The design's rough calculation on a measured 4 kHz rung put a flattened burst slightly below the tilted one. That was an estimate. This lab measures the ladder and the per-carrier signal to noise, plain against shaped, at the same peak limit.

## The method

Seven cases:

| Case | What it is |
|---|---|
| flat | a control: the path is level from 0 to 10 kHz |
| slope 2 dB | level below 500 Hz, 2 dB down at 8 kHz |
| slope 5 dB | as above, 5 dB down |
| slope 8 dB | as above, 8 dB down |
| slope 11 dB | as above, 11 dB down (the top of the design's range) |
| measured sloping port | a measured audio port with a knee: level at 200 Hz, 13 dB down at 2 kHz, 25 dB at 4 kHz, 44 dB at 8 kHz |
| measured narrow port | a measured narrow port: level to 3 kHz, 3 dB down at 3.9 kHz, 20 dB at 6.3 kHz |

The synthetic slopes are for the range the design names; the two measured ports are the measured shapes the simulator already carries in its unlike-radio cases. The measured sloping port is normalised so its largest gain is 0 dB, so the path never amplifies.

Three transmissions per case:

- **Plain**: the station's rendering, including its 0.95 peak limit.
- **Matched**: per-carrier pre-emphasis of up to +12 dB, the inverse of the path's slope, applied to the constellation before the peak limit. This is the strongest fair version of the design's idea; the boost is capped because the measured sloping port falls 44 dB from 200 Hz to 8 kHz and an uncapped inverse would be a different experiment.
- **Half**: half the inverse in dB, up to +6 dB, as a check on whether a smaller boost keeps more of the average level.

Each carrier's gain is applied in the frequency domain with the cyclic prefix regenerated, so there is no filter delay and no inter-symbol interference. The path's slope is then applied to the signal only; the receiver's noise is added after it and is not tilted, as a path that attenuates the signal does not attenuate the receiver's own noise. The noise is the simulator's FM-shaped noise at 0.32 root mean square, the level the peak-handling lab calibrated so that the ladder's ceilings sit within one rung of the trial's own ladder (see [crest-factor.md](crest-factor.md)). One burst of each rung carries a 30-byte datagram in four payload symbols; the library's own receiver decodes it on seeds 1 to 8. The ladder's ceiling is the fastest rung all eight seeds decode.

The per-carrier figures are the receiver's measured quality, in dB, in the lower, middle and upper third of the band at rung 23, averaged over the seeds that decoded. The receiver rebuilds each burst from a flat reference at the format's drive, so a shaped burst's peak pattern does not match that reference exactly; the figure is what the link's own margin sees, mismatch included, and so is the conservative one. The occupied bandwidth is the 99 percent FM bandwidth at 5.85 kHz full-scale peak deviation from the peak-handling lab's meter, measured on the shaped audio before the path's slope.

## The results

The ladder over seeds 1 to 8: the fastest rate all eight seeds decoded, in kbit/s, for the six standard bands. `matched` is the full inverse up to 12 dB; `half` is half of it in dB, up to 6 dB. The flat control is identical in all three, which is the check that the lab is measuring the shaping and nothing else.

| Case | Method | 2 kHz | 3 kHz | 4 kHz | 5 kHz | 6.5 kHz | 8 kHz |
|---|---|---:|---:|---:|---:|---:|---:|
| flat | plain, matched, half | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 26.13 |
| slope 2 dB | plain | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 23.09 |
| | matched | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 26.13 |
| | half | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 26.13 |
| slope 5 dB | plain | 12.70 | 15.45 | 16.29 | 18.21 | 21.11 | 18.02 |
| | matched | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 23.09 |
| | half | 12.70 | 15.45 | 18.43 | 20.61 | 23.89 | 20.40 |
| slope 8 dB | plain | 11.22 | 13.65 | 16.29 | 18.21 | 16.48 | 18.02 |
| | matched | 12.70 | 15.45 | 14.39 | 16.09 | 18.65 | 20.40 |
| | half | 12.70 | 15.45 | 16.29 | 18.21 | 21.11 | 18.02 |
| slope 11 dB | plain | 11.22 | 13.65 | 14.39 | 16.09 | 14.56 | 15.92 |
| | matched | 12.70 | 13.65 | 11.23 | 14.21 | 16.48 | 10.98 |
| | half | 12.70 | 15.45 | 16.29 | 16.09 | 16.48 | 15.92 |
| measured sloping port | plain | 9.92 | 9.42 | 8.77 | 7.65 | 4.22 | 3.60 |
| | matched | 5.34 | 7.35 | 4.72 | 4.66 | 4.22 | 3.60 |
| | half | 9.92 | 9.42 | 7.75 | 7.65 | 4.78 | 4.61 |
| measured narrow port | plain | 12.70 | 15.45 | 18.43 | 20.61 | 14.56 | 15.92 |
| | matched | 12.70 | 15.45 | 11.23 | 14.21 | 10.04 | 7.57 |
| | half | 12.70 | 15.45 | 18.43 | 20.61 | 16.48 | 14.07 |

The per-carrier signal to noise at rung 23 in the 2 kHz band, in dB, as the lower, middle and upper third of the band. This is the band every case carries, so the three columns show the trade directly: shaping raises the top third and lowers the bottom and middle.

| Case | Method | Low | Middle | High |
|---|---|---:|---:|---:|
| flat | plain, matched, half | 37.0 | 31.4 | 27.9 |
| slope 2 dB | plain | 36.9 | 30.8 | 27.0 |
| | matched | 35.5 | 31.0 | 27.8 |
| | half | 36.7 | 31.0 | 27.4 |
| slope 5 dB | plain | 36.9 | 30.0 | 25.6 |
| | matched | 29.7 | 29.1 | 27.0 |
| | half | 34.6 | 30.3 | 26.7 |
| slope 8 dB | plain | 36.7 | 29.1 | 24.3 |
| | matched | 24.1 | 25.6 | 24.9 |
| | half | 31.8 | 29.2 | 25.8 |
| slope 11 dB | plain | 36.7 | 28.2 | 22.9 |
| | matched | 19.6 | 21.8 | 22.4 |
| | half | 28.7 | 27.7 | 24.8 |
| measured sloping port | plain | 34.9 | 24.6 | 17.1 |
| | matched | no decode | no decode | no decode |
| | half | 19.4 | 21.0 | 19.6 |
| measured narrow port | plain, matched, half | 37.0 | 31.4 | 27.9 |

The 99 percent occupied bandwidth at rung 23, in kHz, at the same peak limit, before the path: the cost of the shaping.

| Case | Method | 2 kHz | 4 kHz | 6.5 kHz |
|---|---|---:|---:|---:|
| flat | plain, matched, half | 10.62 | 12.32 | 13.41 |
| slope 2 dB | matched | 11.30 | 13.52 | 14.64 |
| | half | 10.97 | 12.97 | 14.00 |
| slope 5 dB | matched | 12.33 | 15.15 | 16.95 |
| | half | 11.50 | 13.82 | 15.02 |
| slope 8 dB | matched | 13.34 | 16.75 | 19.22 |
| | half | 12.04 | 14.64 | 16.14 |
| slope 11 dB | matched | 14.16 | 18.26 | 21.11 |
| | half | 12.49 | 15.36 | 17.29 |
| measured sloping port | matched | 16.01 | 19.50 | 21.81 |
| | half | 14.13 | 16.75 | 18.57 |
| measured narrow port | matched | 10.62 | 16.89 | 22.79 |
| | half | 10.62 | 14.61 | 17.13 |

The plain occupied bandwidth is 10.62, 12.32 and 13.41 kHz in the three bands in every case; only the shaped figures change, so they are shown once above.

## What it means

Full inversion, the design's stated idea, does not pay. It does flatten the profile: on the 11 dB slope the matched 2 kHz profile is 19.6, 21.8 and 22.4 dB, within 3 dB across the band, where plain is 36.7, 28.2 and 22.9. But the flat profile is 6 to 17 dB lower at the bottom and middle, and the peak limit takes the average level down faster than the flattening returns it. The ladder says the same: on the 11 dB slope the matched ladder is worse than plain in three of six bands (4 kHz 14.39 to 11.23, 5 kHz 16.09 to 14.21, 8 kHz 15.92 to 10.98), better in one (6.5 kHz 14.56 to 16.48) and equal in two; its total of ceilings is 136 against 140. On the measured sloping port it is 88 against 104, and on the measured narrow port 130 against 146. It also costs up to 8 kHz of occupied bandwidth on the synthetic slopes and 9 kHz on the measured narrow port, which no cap will allow.

Half the inverse is the best shaping tried, and it is still not worth building. It gains one to two rungs in several bands on the 5, 8 and 11 dB slopes (for example the 8 dB slope at 6.5 kHz goes from 16.48 to 21.11, and the 11 dB slope at 4 kHz from 14.39 to 16.29), is close to neutral on the 2 dB slope (one rung at 8 kHz, nothing lost), gains two points of ceiling on the measured sloping port, and is level overall on the measured narrow port (the 6.5 kHz band gains two rungs and the 8 kHz band loses one). But it costs 0.35 to 3.9 kHz of occupied bandwidth on the synthetic slopes, and 3.5 to 5.2 kHz on the measured sloping port. At the cap's own 0.7 kHz per dB as a rough guide, holding the occupied bandwidth to the plain figure takes about 0.5 to 5.5 dB off the drive, which is the same order as, and at the top of the range larger than, the 1 to 2 dB of signal to noise the shaping adds. Under the cap the gain is gone, and at the 11 kHz figure the 2 kHz half-shaped burst (12.49 kHz at 11 dB tilt) does not fit at all.

The measured narrow port shows why shaping is the wrong tool for a cliff: pre-emphasis can lift the carriers a receiver still hears, but it cannot put back the 20 dB the port removes above 6.3 kHz. Half shaping is neutral overall there, and full inversion is 16 points worse because the peak cost is real and the cliff is not a tilt.

The design's estimate is therefore confirmed for the case it was about: full matching, and any shaping in a capped network, does not pay. The only place shaping helps is partial, on a path that tilts and still carries the band: it buys a rung or two at full drive, and the cap takes it back. The larger gain the design names, loading the carriers differently (#820), is not measured here and remains the better direction. Nothing is worth building from this lab; the station is unchanged and no on-air method is proposed.

## Reproducing it

The lab is a gated test class in the library's test project: `SM_TILT_LAB=1` turns on `TiltLabTests`. It prints the ceilings, the eight seed bits for every ceiling, the three-thirds quality and the occupied bandwidth; the tables above are those lines. Run it on the build machine with `dotnet build -c Release` and then the test executable with `-class M0LTE.OfdmFm.Tests.TiltLabTests -parallel none`. Nothing was transmitted and no radio was keyed.