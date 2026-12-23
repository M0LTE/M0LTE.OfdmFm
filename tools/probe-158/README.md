# The probe, standalone: what was measured (#158, part 2)

The probe's table, renderer and measurer exist as components with tests; nothing in the station uses them. This folder holds the raw output of the measurements on the final probe and the scripts that tabulate it. The level is the signal to noise ratio on a 1 kHz tone for a full-band burst at full drive. "Truth" is the path's response over the long-run noise in each tone's bin; it leaves out a filter's ringing between symbols.

The probe is six symbols of random phases at full drive. A low-peak sweep 3 dB hotter was built and measured first; its runs are kept in `sweep/` because the choice between the two, and the choice of the delay search, were made on them.

## The probe

- **Table**: each row drawn by `x = 1664525 x + 1013904223` (mod 2^32) from a starting value, the top two bits of x giving one of the training's four phases. Starting values 179302, 148534, 145459, 136927, 44876, 131877: of 200,000, among the sixteen with the lowest worst crest factor over the sixteen widths; of 300 sets of six of those, the one with the least occupied bandwidth of a one-symbol window at 333, 120, 56 and 34 tones together (`table-search.txt`).
- **Level**: each tone at the power of a full-band symbol's tone at full drive. `ProbeRenderer.Render(symbols, tones, samples)`.
- **Crest factor 9.4 to 9.9 dB at every width. Largest sample 0.71 at full width** (limit 0.95), falling to 0.22 at 34 tones.
- **Largest correlation with any opening's training, any width and alignment: 0.158** (bound 0.2).
- **Occupied bandwidth** (the cap lab's windowed model; the bandwidth lane makes the cap's table from the waveform). Widest window of one symbol's length at any alignment, and the whole probe:

| Tones | 5.85 kHz deviation: window, whole | 3 kHz deviation: window, whole | Crest dB |
|---|---|---|---|
| 333 | 12.77, 12.32 | 7.48, 7.09 | 9.88 |
| 269 | 11.06, 10.49 | 6.75, 6.41 | 9.93 |
| 237 | 9.91, 9.53 | 6.33, 5.99 | 9.79 |
| 205 | 8.91, 8.53 | 6.05, 5.60 | 9.79 |
| 184 | 8.16, 7.96 | 5.65, 5.26 | 9.60 |
| 162 | 7.45, 7.11 | 5.37, 4.90 | 9.73 |
| 141 | 6.75, 6.40 | 5.02, 4.51 | 9.84 |
| 120 | 5.95, 5.72 | 4.41, 4.10 | 9.75 |
| 109 | 5.53, 5.38 | 4.20, 3.87 | 9.39 |
| 98 | 5.25, 5.02 | 3.75, 3.57 | 9.88 |
| 88 | 4.92, 4.63 | 3.59, 3.30 | 9.47 |
| 77 | 4.50, 4.22 | 3.38, 3.04 | 9.84 |
| 66 | 4.15, 3.81 | 2.95, 2.76 | 9.87 |
| 56 | 3.77, 3.45 | 2.62, 2.47 | 9.69 |
| 45 | 3.45, 3.04 | 2.32, 2.13 | 9.81 |
| 34 | 2.88, 2.61 | 1.90, 1.81 | 9.48 |

A first-contact burst by the same measure: 12.9 and 12.2 kHz at 5.85 kHz of deviation, 7.3 and 6.8 at 3 kHz. The sweep at +3 dB read 14.9 and 14.2, 12.8 and 10.1, and at 34 tones 6.4 kHz where this reads 2.9.

## The measurer

- Six symbols; detection limit 6 dB over the noise's own share (a quality of -9.9 dB on the common footing at this level; 2.1% of unsent tones detected, none over -1.8 dB); smoothing over 11 tones; windows 20 samples early; the start is where the payload's tracking ended.
- **Not measured.** `Measure` returns false, with `Outcome` NothingFound, when fewer than 20 tones are detected: noise alone, a stretch of payload, or the probe half a symbol out (tests). That is not a measurement of a dead path and the caller is to treat it as no probe.
- **What an integrator needs for the 300 ppm rule.** The offset over the burst is the payload tracker's: the slope over the burst of the delay it ended on (`TrackedReceiver.Curve` plus `Delays`, the same two the probe's start is taken from; see `ProbeChannel.TrackedStart` in the tests). The measurer also reports the offset it found across the probe's own six symbols (`ClockOffsetPpm`, good to 30 ppm on a strong probe, held towards zero on a weak one), which can serve as a second check.
- **The smoothing carries a sender's last tones up to five tones past its edge.** Those read as present. An integrator must not take them for sent; the edge rules work in steps of ten tones or more, so they are not moved by it.

## Clock offsets (`clock.txt`)

Mean error of the detected tones against the truth, worst case over flat, slope and wall paths, 34, 56, 120 and 333 tones, levels 8 to 35, 16 independent seeds a case:

| Offset, ppm | 0 | 50 | 100 | 200 | 950 |
|---|---|---|---|---|---|
| Every coherent tone the same say (as first pushed) | -2.7 | -3.4 | -5.9 | -11.7 | -23.5 |
| Say follows signal to noise, resampled twice (now) | -0.2 | -0.2 | -0.2 | -0.4 | -0.3 |

At levels -8 and 0 the two are the same within 0.2 dB. The choice among eleven variants is in `sweep/clock-variants.txt.gz`. The 400 Hz high-pass is left out because ringing is the limit there at any offset.

## The target (`target.txt.gz`)

With 3 dB asked, the true margin of the format picked from one probe, on the design's 2048 formats with the dead-tone arithmetic. Six paths, each with the receiver band-limited at 8 kHz and wide; 32 independent seeds a case, 384 probes a row; 0, 50, 100 and 200 ppm, 333 tones and 56. The probe follows a first-contact burst, read 20 samples before its found start, and is measured from the tracked end. `python3 target.py target.txt.gz T` prints every row; the figures over all four offsets:

| Level | 2.5 dB or more | 2 dB or more | Least dB | Within one step slower | Mean rate | Not measured of 384 |
|---|---|---|---|---|---|---|
| -12, 333 tones | 97.4 to 98.7% | 97.9 to 99.2% | 0.04 | 17 to 21% | 0.59 to 0.61 | 81 to 92 |
| -8, 333 tones | 93.5 to 96.9% | 97.9 to 99.7% | 0.89 | 42 to 47% | 0.82 to 0.84 | 0 to 1 |
| 0, 333 tones | 98.2 to 99.0% | 99.7 to 100% | 1.77 | 97.1 to 98.7% | 0.96 to 0.97 | 0 |
| 8, 333 tones | 98.7 to 99.7% | 100% | 2.15 | 100% | 0.98 | 0 |
| 20, 333 tones | 99.7 to 100% | 100% | 2.38 | 100% | 1.00 | 0 |
| -12, 56 tones | 95.3 to 98.2% | 97.1 to 98.7% | 0.48 | 17 to 22% | 0.57 to 0.59 | 106 to 119 |
| -8, 56 tones | 94.0 to 96.1% | 98.2 to 99.7% | 0.77 | 41 to 47% | 0.81 to 0.83 | 1 to 6 |
| 0, 56 tones | 96.4 to 97.9% | 99.2 to 100% | 1.56 | 99.7 to 100% | 0.99 | 0 |
| 8, 56 tones | 99.5 to 100% | 100% | 2.32 | 100% | 1.00 | 0 |
| 20, 56 tones | 98.2 to 99.5% | 100% | 2.21 | 100% | 1.01 | 0 |

Against the design's target (from level 0 up: 2.5 dB on 95%, never under 2 dB, within one step slower on 95%; at -8 and -12: 2 dB on 95%, never under 0):

- **Met**, except "never under 2 dB" at level 0: one probe of 384 at full width (1.77 dB, at 50 ppm) and up to three of 384 on 56 tones (least 1.56 dB) fell under it. At levels 8 and 20 the least is 2.15 dB.
- At -8 and -12 it is met (2 dB on 97% or more, least 0.04 dB), with the cost the design expects in the rate picked: 0.82 of the true pick's at -8 and 0.6 at -12. At -12 a fifth to a third of probes are not measured at all (under 20 tones detected) and count here as a pick of the first-contact format.

**Weak levels as a station sees them.** The bench uses the true start when the finder misses the first-contact burst, which it does often at the weakest levels (found on 16% at -12 and 50% at -8, mostly the receiver that is not band-limited). A missed burst carries no probe in a station. Counting only probes after a burst that was found and decoded, and that were measured (`python3 target.py target.txt.gz F`): at -12, 55 to 61 of 384, 2 dB or more on 94.5 to 100%, least 1.18, mean rate 0.71 to 0.83; at -8, 190 to 192 of 384, 2 dB or more on 97.9 to 100%, least 0.77, mean rate 0.82 to 0.85. Another lane's detector fix will change how many are found; these rows should be run again after it.

**Do the picks decode?** (`S built 333 50`.) On flat and sloping paths, yes. On walled and low-cut paths at levels 8 and 20 the format the true response itself picks often does not decode, and the probe's picks follow it: margin on the response alone does not promise a decode there, which is what the learned top and the header rule are for.

**Edges** (`E`): top within one step on 66% of probes at level 8 and 100% at 20; low edge the same step on 67% at 8 and 88% at 20. Below level 8 the upper tones are under the limit and say nothing. (The sweep 3 dB hotter gave 81% and 70% at level 8.)

**Beyond 200 ppm** the design discards the probe (tracked offset over 300 ppm). On the sweep a steady 950 ppm left the payload's tracking tens to hundreds of samples from the truth and the probe misplaced (`sweep/target.txt.gz`). The picks that "did not hold at all" there were not a misreading of tones: with very strong figures inside the band, the five tones the smoothing carries past a 56-tone sender's edge let a format one top wider hold by the dead-tone arithmetic, and the bench's truth is exactly zero past the edge. A capped sender cannot be recommended wider than it announces. Tested directly: a probe 12, 40 or 70 samples out detects no more unsent tones than noise does (2%), with either table.

## Agreement with a decoded payload (`agreement.txt.gz`)

The probe's figures less the payload's on the tones they share, both on the common footing; 19 formats of every opening and drive, 8 bursts each, 0 and 100 ppm.

| Path | Levels where noise is the limit | Mean dB | Bursts within 1.5 dB |
|---|---|---|---|
| Flat | 0 to 28 | -0.36 to -0.45 | 100% |
| Reading wall | 0 to 28 | -0.06 to -0.58 | 98 to 100% |
| Winchester slope | 0 to 20 | -0.05 to -0.29 | 97 to 100% |
| 300 and 400 Hz high-pass | 0 and 8 | -0.14 to +0.23 | 98 to 100% |

The requirement (mean within 0.6 dB, 95% of bursts within 1.5 dB) holds there and is an ungated test on the flat path (96 bursts: mean -0.46 dB, all within 1.5 dB; by format the mean runs from -0.2 to -0.7). The steady half decibel is the payload's own figure, which reads 0.4 dB over the truth. Where ringing or a format's own clipping is the limit the payload reads 1 to 4 dB under the probe on average and no figure is asked: the two are sent at different powers and ringing goes with the signal.

Not measured again: the opening's own estimate, which in the first round read 3 to 4 dB over the truth for the full-band opening and 1.2 to 1.7 dB over for the others. A rule that discards a probe "3 dB worse than the opening" should be checked against that before it is built.

## Reproducing

Build the tests in Release, then run the test executable with `-class "M0LTE.OfdmFm.Tests.ProbeBench"`, `SM_HOSTILE_OUT=<file>` and `SM_PROBE_BENCH=` one of:

- `target` (9 minutes on 4 threads): `python3 target.py <file> T` (every row), `F` (found, decoded and measured only), `S built 333 50` (decodes by path), `E` (edges).
- `agreement` (5 minutes): `python3 agreement.py <file> P` (by path and level), `D` (by opening and drive).
- `clock` with `SM_PROBE_VARIANTS=same-say,snr30-x2` (1 minute): `grep -v "| hp400 |" <file> > f; python3 clock.py f`.
- `kinds`, `detect`.
- Table search (3 minutes): `SM_PROBE_TABLE=1`, class `ProbeTableLab`.
- The widths' crest and bandwidth: class `ProbeSymbolsTests` prints them.
