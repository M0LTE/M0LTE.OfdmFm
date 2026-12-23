# The probe, standalone: what was measured (#158, part 2)

The probe's table, renderer and measurer exist as components with tests; nothing in the station uses them. This folder holds the raw output of the measurements and the scripts that tabulate it. The level is the signal to noise ratio on a 1 kHz tone for a full-band burst at full drive. "Truth" is the path's response over the long-run noise in each tone's bin; it leaves out a filter's ringing between symbols.

This is the second round, after the review of pull request 161. Three things from the first round are withdrawn or replaced: the claim that a sweep sees less of a filter's ringing than a payload (an artefact of comparing two signals sent at different powers after taking their footings off), the decision percentages against "the true response's format" (replaced by true margin, below), and the disagreement with the payload on a wall (gone once the payload is read with slack).

## Settled

- **Length 6 symbols, detection limit 6 dB** over the noise's own share (a quality of -12.9 dB on the common footing; 2.0% of unsent tones detected, none over -5.3 dB), **smoothing over 11 tones**. As the design now records.
- **Windows 20 samples early**, the same as the header's and payload's readers are to take (#152). The probe's start is where the payload's tracking ended, not the found start plus the burst's nominal length.
- **The delay search**: a tone's say follows its signal to noise ratio up to 30 dB; the delays are found again after the resampling and the capture resampled once more if they moved; priors of 20 millionths of a second a symbol on the offset and 1 on each symbol's distance from the line. Chosen from eleven variants (`clock-variants.txt.gz`).

## Clock offsets (`clock.txt`)

Mean error of the detected tones against the truth, worst case over flat, slope and wall paths, 34, 56, 120 and 333 tones, levels 8 to 35, 16 independent seeds a case:

| Offset, ppm | 0 | 50 | 100 | 200 | 950 |
|---|---|---|---|---|---|
| Every coherent tone the same say (as first pushed) | -2.5 | -5.5 | -8.0 | -13.6 | -26.4 |
| Say follows signal to noise, resampled twice (now) | -0.4 | -0.2 | -0.2 | -0.3 | -0.7 |

At levels -8 and 0 the two are the same within 0.1 dB up to 200 ppm, and 950 ppm reads up to 1.5 dB low. The 2.7 dB that a 34-tone probe read low at level 35 with no offset at all had the same cause: with the priors left in charge on a strong probe, each symbol's delay wandered inside the prior and showed as noise. It now reads within 0.2 dB. The 400 Hz high-pass is left out of the table because ringing is the limit there (a narrow strong probe reads up to 15 dB under the response alone at any offset, which is what a payload on those tones would see too).

## The target (`target.txt.gz`)

With 3 dB asked, the true margin of the format picked from one probe, on the design's 2048 formats with the dead-tone arithmetic. Six paths, each with the receiver band-limited at 8 kHz and wide; 32 independent seeds a case, 384 probes a row. The probe follows a first-contact burst that is found by the finder (the true start when the finder misses it), read from 20 samples before, and the probe measured from the tracked end. Full width, 50 ppm:

| Level | 2.5 dB or more | 2 dB or more | Least dB | Within one rate step slower | Mean rate against the true pick's |
|---|---|---|---|---|---|
| -12 | 94.5% | 96.9% | 0.74 | 47.7% | 0.83 |
| -8 | 91.4% | 98.2% | 1.59 | 77.6% | 0.95 |
| 0 | 99.2% | 100% | 2.03 | 100% | 0.99 |
| 8 | 99.2% | 100% | 2.38 | 100% | 0.99 |
| 20 | 100% | 100% | 2.56 | 100% | 1.00 |

The design's target (from level 0 up: 2.5 dB on 95%, never under 2 dB, within one step slower on 95%; at -8 and -12: 2 dB on 95%, never under 0) is met at 0, 50 and 100 ppm, full width and on 56 tones (a capped sender; least margins there 2.00 at level 0, at the line, and 0.24 at -12). `python3 target.py target.txt.gz T` prints every row.

**It is not met at a steady 950 ppm.** The payload's own tracking ends tens to hundreds of samples from the truth there (it decodes, after many passes), so the probe is measured in the wrong place: of the probes after a decoded burst at level 20, 12 of 384 started within the slack. Full width the picks are then slow (0.89 of the true rate at level 20) but hold; on 56 tones at level 20, 6% of picks did not hold at all. The measurer itself follows 950 ppm when given the right start (tests). Either the tracking has to end in the right place at 950 ppm or the probe has to be placed by a search of its own; neither is in this pull request.

**Do the picks decode?** For the 256 present formats, 16 bursts of each format picked. On flat and sloping paths the picks decode 84 to 100% of the time. On the walled and low-cut paths at levels 8 and 20 the format the true response itself picks often does not decode (format 114 on the wall with a low cut at level 8: 0 to 6%; 119 on the wall at 20: 0 to 12%; 221 behind a low cut at 20: 0 to 6%), and the probe's picks follow it. That is not the probe misreading: margin on the response alone does not promise a decode there, which is what the learned top and the header rule are for. `python3 target.py target.txt.gz S sweep+3 333 50`.

**Edges** (the design's rules on the probe's figures against the same rules on the truth): top within one step on 81% of probes at level 8 and 100% at 20; low edge the same step on 70% at 8 and 98% at 20. At level 0 and below the upper tones are under the limit and say nothing, as the design intends.

## Agreement with a decoded payload (`agreement.txt.gz`)

The probe's figures less the payload's on the tones they share, both on the common footing; the burst read 20 samples before the found start, the probe from the tracked end; 19 formats of every opening and drive, 8 bursts each, 0 and 100 ppm.

| Path | Levels where noise is the limit | Mean dB | Bursts within 1.5 dB |
|---|---|---|---|
| Flat | 0 to 28 | -0.35 to -0.49 | 100% |
| Reading wall | 0 to 28 | -0.11 to -0.50 | 100% |
| Winchester slope | 0 to 20 | -0.09 to -0.46 | 98 to 100% |
| 300 and 400 Hz high-pass | 0 and 8 | -0.16 to +0.22 | 98 to 100% |

The requirement (mean within 0.6 dB, 95% of bursts within 1.5 dB) holds there and is an ungated test on the flat path. The steady half decibel is the payload's own figure, which reads 0.4 dB over the truth; the probe reads within 0.1 dB of it. By format the mean runs from -0.2 to -0.7 dB. Where ringing or a format's own clipping is the limit (the high-pass paths from level 20, the wall and slope at 35, a few bursts on the flat path at 35) the payload reads 1 to 4 dB under the probe on average: the two are sent at different powers and ringing goes with the signal, so no figure is asked there.

Not measured again in this round: the opening's own estimate, which in the first round read 3 to 4 dB over the truth for the full-band opening and 1.2 to 1.7 dB over for the others. A rule that discards a probe "3 dB worse than the opening" should be checked against that before it is built.

## A probe at full drive instead of 3 dB over (`kinds.txt`, `target.txt.gz`)

The sweep at +3 dB (as built), the same sweep at 0 dB, and rows of random phases (four values, as the training) at 0 dB. Full width, 50 ppm.

| | Sweep +3 dB | Sweep 0 dB | Random 0 dB | A first-contact burst |
|---|---|---|---|---|
| Occupied, whole probe, 5.85 kHz deviation | 14.2 kHz | 12.5 | 12.4 | 12.2 |
| Occupied, widest one-symbol window, 5.85 kHz | 14.9 | 14.2 | 13.1 | 12.9 |
| Occupied, whole probe, 3 kHz deviation | 10.1 | 7.2 | 7.1 | 6.8 |
| Occupied, widest one-symbol window, 3 kHz | 12.8 | 10.1 | 7.7 | 7.3 |
| Largest sample (limit 0.95) | 0.58 | 0.41 | 0.89 | |
| Rate picked against the true pick's, level -12 | 0.83 | 0.62 | 0.59 | |
| level -8 | 0.95 | 0.82 | 0.82 | |
| level 0 | 0.99 | 0.96 | 0.97 | |
| level 8 | 0.99 | 0.98 | 0.98 | |
| level 20 | 1.00 | 1.00 | 1.00 | |
| 2 dB or more of true margin, levels -12 / -8 | 96.9% / 98.2% | 97.9% / 98.7% | 97.4% / 99.2% | |
| Least true margin, levels -12 / 0 | 0.74 / 2.03 | 0.60 / 2.32 | 0.36 / 2.29 | |

All three meet the margin target. Giving up 3 dB costs nothing measurable from level 8 up, 2 to 3% of the rate picked at level 0, 14% at -8 and 25 to 29% at -12 (the pick after one probe; later bursts measure the band in use and correct it). The sweep at 0 dB saves bandwidth over the whole probe but its short windows stay wide, because a window on the top of the sweep is what is wide. The random rows at 0 dB are as narrow as the first-contact burst they follow at every window length, to within 0.2 to 0.4 kHz.

**Recommendation: random phases at 0 dB**, if first contacts and identifications are not to grow wider than they are now and a capped station's probe is to stay inside its cap at every moment. The price is the rate picked at the two weakest levels. Before adopting it: choose the rows for a lower peak (these are the first drawn, 0.89 of full scale; the limit is 0.95), and run this folder's measurements again on that table. The measurer needs no change: it takes any table and level.

## The table as built

Sweep constant 62/64, shifts 184, 1328, 544, 1872, 960, 712 samples. Full-band crest 5.08 dB; largest sample 0.54 to 0.58 at the sixteen widths. Largest correlation with any opening's training at any width and alignment, 2, 4 or 6 symbols: 0.157 (bound 0.2). Occupied bandwidth of the widest window of one or two symbols' length at any alignment: 14.86 kHz at 5.85 kHz of deviation and 12.75 kHz at 3 kHz. Over 1600 shift sets that figure ran from 14.86 to 15.54 and from 12.73 to 14.18, so the shifts buy little (`table-search.txt`). The first round counted windows of whole symbols only and understated it (14.55 and 11.99 for the table then).

## Reproducing

Build the tests in Release, then run the test executable with `-class "M0LTE.OfdmFm.Tests.ProbeBench"`, `SM_HOSTILE_OUT=<file>` and `SM_PROBE_BENCH=` one of:

- `target` (about 11 minutes on 4 threads): `python3 target.py <file> T` (every row), `S sweep+3 333 50` (decodes by path), `Q` (950 ppm), `E` (edges).
- `agreement` (3 minutes): `python3 agreement.py <file> P` (by path and level), `D` (by opening and drive).
- `clock` (4 minutes; `SM_PROBE_VARIANTS=same-say,snr30-x2,snr40-x2,snr40` for `clock.txt`, all eleven for `clock-variants.txt.gz`, which was run on the previous shift set): `grep -v "| hp400 |" <file> > f; python3 clock.py f`.
- `kinds`, `detect`.
- Table search: `SM_PROBE_TABLE=1 SM_PROBE_TABLE_TRIES=200 SM_PROBE_TABLE_CONSTANTS=56,58,59,60,61,62,63,64`, class `ProbeTableLab`.
