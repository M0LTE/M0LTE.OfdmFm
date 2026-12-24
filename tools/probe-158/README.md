# The probe, standalone: what was measured (#158, part 2)

The probe's table, renderer and measurer exist as components with tests; nothing in the station uses them. This folder holds the raw output of the measurements on the final probe and the scripts that tabulate it. The level is the signal to noise ratio on a 1 kHz tone for a full-band burst at full drive. "Truth" is the path's response over the long-run noise in each tone's bin; it leaves out a filter's ringing between symbols.

The probe is six symbols of random phases at full drive. A low-peak sweep 3 dB hotter was built and measured first; its runs are kept in `sweep/` because the choice between the two, and the choice of the delay search, were made on them.

## The wall and slope figures on the longer filter (24 December 2026, #151)

The "Reading wall" and "Winchester slope" paths come from the test suite's curve filter. It had 129 taps of linear phase, which left out most of the wall's ringing; it now has 1025 taps of minimum phase, and the probe channel takes its delay from the filter. The tables below this section are kept as measured on the old filter. Rerun on the new one (same seeds; the flat and high-pass rows of the pooled tables are the published ones):

- **Agreement with a payload, wall path, 8 kHz receiver: no longer meets the requirement at levels 20 and 28.** Mean probe less payload, and bursts within 1.5 dB: level 0 -0.60 dB, 96%; level 8 -0.19 dB, 100%; level 20 +0.56 dB, 90% (0 ppm) and +0.57 dB, 92% (100 ppm); level 28 +2.1 dB, 40%. On the old filter level 28 read -0.08 dB with all bursts within 1.5 dB. Ringing is now the limit from level 20, and it costs the payload more than the probe. The slope path meets it at levels 8 and 20 (100% and 96 to 98%) and not at 28 (+0.7 dB, 84 to 85%; was +0.06 dB, 94%).
- **Clock offsets, worst error over the slope and wall paths at levels 8 to 35:** -3.2, -3.1, -3.3, -3.1, -3.3 dB at 0, 50, 100, 200 and 950 ppm for the method in use (was -0.2, -0.2, -0.2, -0.4, -0.3); mean absolute 0.6 dB (was 0.2). Still flat across offsets, so the offset handling is not what moved.
- **Target (pooled, six paths):** met where it was met before. 333 and 56 tones from level 0 to 35: none under 1.5 dB, least 1.88 dB or more. 34 tones at level 4 improves from 98.83% and 21 under 1.5 dB to 99.74% and 6; at levels 0 and 8, 9 and 2 under 1.5 dB (were 10 and none).
- **Sender's limit known:** 2 dB or more on 99.87% or better at every row from level 0 up, none under 1.5 dB (as before).
- **Edges, slope rows of `edge.txt`:** much as before.

## The probe

- **Table**: each row drawn by `x = 1664525 x + 1013904223` (mod 2^32) from a starting value, the top two bits of x giving one of the training's four phases. Starting values 179302, 148534, 145459, 136927, 44876, 131877: of 200,000, among the sixteen with the lowest worst crest factor over the sixteen widths; of 300 sets of six of those, the one with the least occupied bandwidth of a one-symbol window at 333, 120, 56 and 34 tones together, among sets with a correlation of 0.17 or less (`table-search.txt`).
- **Level**: each tone at the power of a full-band symbol's tone at full drive. `ProbeRenderer.Render(symbols, tones, samples)`.
- **Crest factor 9.4 to 9.9 dB at every width. Largest sample 0.71 at full width** (limit 0.95), falling to 0.22 at 34 tones.
- **Largest correlation with any opening's training, any width and alignment: 0.158 with the probe alone; 0.167 straight after a burst** (the reviewer's measurement, all three openings and sixteen widths; payloads themselves reach 0.165). Bound 0.2. Without noise or a path filter.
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

- Six symbols; detection limit 6 dB over the noise's own share (a quality of -9.9 dB on the common footing at this level); smoothing over 11 tones; windows 20 samples early; the start is where the payload's tracking ended.
- **A tone is not detected on its neighbours' strength.** The smoothing reaches five tones either way, so it shows a tone what its neighbours had. A detected tone must be borne out by the tones' own unsmoothed power: the three tones ending at it and the three starting at it must each hold at least 0.12 of what the smoothed figure claims, and the tone reads no more than three times what the weaker of those sides shows over the noise, so a side that is under the noise's own mean leaves it undetected. That last condition does most of the work and the cap matters; the 0.12 share matters little. See "Past a sender's edge" below.
- **`bound` is an upper limit, never evidence.** Only detected tones count towards widening a band or holding a format. At level 0 and below the bound (-9.9 dB) is within 14 dB of the passband, so every top "looks open" by the bound alone; that says nothing.
- **Not measured.** `Measure` returns false, with `Outcome` NothingFound, when fewer than 20 tones are detected. Noise alone is taken for a measurement 4 times in 12,000 (`noise.txt`: none in 6000 on the band-limited receiver, 4 in 6000 on the wide one, at most 21 tones, none reading over -3.1 dB). It is rare but not never: two agreeing measurements should be needed before anything narrows on a probe. A stretch of strong payload, or the probe half a symbol out, is refused (tests).
- **A real narrow probe on a weak path is refused too.** On 34 tones 61% of probes at level -12 and 17% at -8 are not measured; on 56 tones 49% and 3%; at full width 40% and 1%; none from level 0 up. That is safe (no probe, so the cautious fill), but the sender has counted the probe as sent and may not send another for five minutes.
- **What an integrator needs for the 300 ppm rule.** The offset over the burst is the payload tracker's: the slope over the burst of the delay it ended on (`TrackedReceiver.Curve` plus `Delays`; see `ProbeChannel.TrackedStart` in the tests). The reviewer checked that slope at 250 and 400 ppm. The measurer's own `ClockOffsetPpm`, across the probe's six symbols, is good to 30 ppm at level 20 but **is not usable below level 8**: at a true 400 ppm it reads about 0 at level -8 and 50 to 200 at level 0, because the search leans to no offset when the tones cannot say.
- **For integration: one position, one slack.** The delays the payload tracker reports are relative to where the burst was read from, which is 0 to 30 samples before the found start and differs from burst to burst (the receive-window work, #168). The probe's position must be worked out from that read start plus the burst's read-back, not from the found start, before it is handed to `Measure`; and the measurer's `WindowSlack` and the reader's slack must be one constant, not two. The tests' `ProbeChannel.TrackedStart` reads every burst exactly 20 samples early and so does not show this.
- **Weak tones that are detected read high**, because the lucky ones are the ones detected: at full width the detected tones read 1.9 to 6.6 dB over the truth at level -8 (6.6 on the wall) and 0.6 to 1.9 dB over at level 0 (`clock.txt`; before the guard on a tone's own support it was 3.0 to 9.1 and 1.2 to 2.9). It hardly moves a pick, but anything that compares tone levels (edges, widening, "3 dB worse than a payload") should not lean on tones near the limit.

## Past a sender's edge (`edge.txt`)

The five tones after the last one a sender sent, flat path, 50 ppm, 64 seeds: mean reading where detected, and how often detected. Without the guard, and with it.

| Sent, level (last sent tone truly) | Without: readings dB | Without: detected % | With: readings dB | With: detected % |
|---|---|---|---|---|
| 34 tones, 8 (8.0) | -0.1, -6.1, -8.2, -8.6, -7.6 | 100, 91, 5, 5, 5 | -8.9, -8.1, -6.0, -, - | 41, 31, 2, 0, 0 |
| 34 tones, 20 (20.0) | 11.8, 5.7, -7.5, -4.9, -2.5 | 100, 100, 66, 97, 100 | -, -0.4, -11.3, -8.1, -9.1 | 0, 5, 16, 19, 27 |
| 34 tones, 35 (35.0) | 26.7, 20.6, 6.3, 10.2, 12.6 | all 100 | none | all 0 |
| 56 tones, 20 (16.5) | 8.6, 2.6, -7.5, -6.7, -5.7 | 100, 100, 33, 55, 88 | -, -3.8, -7.3, -13.6, -9.5 | 0, 19, 6, 5, 19 |
| 56 tones, 35 (31.5) | 23.5, 17.5, 3.3, 7.0, 9.4 | all 100 | -, -, -2.6, -, - | 0, 0, 6, 0, 0 |
| 120 tones, 20 (11.1) | 2.9, -3.5, -7.9, -8.3, -7.4 | 100, 100, 9, 27, 39 | -4.7, -8.6, -6.8, -10.2, -12.1 | 23, 52, 5, 12, 11 |
| 120 tones, 35 (26.1) | 17.8, 11.8, -2.5, 1.6, 4.1 | all 100 | -, -, -7.8, -7.0, -2.1 | 0, 0, 25, 12, 3 |
| any width, 45 | 17 to 37 | all 100 | none | all 0 |

Strong claims are refused outright. What slips through at weak and middling levels reads a few dB at most: in the tests (34, 45, 56 and 120 tones, levels 0 to 45, seeds 1 to 8) nothing unsent reads over -1.1 dB, `edge.txt` has 0.5 dB, and over all paths the third check saw 3.6 dB (34 tones, level 20, 200 ppm, 16 dB under the signal). The sender's own last five tones are still detected (100% where they stand clear of the noise) and read 1.1 dB under the truth, as they did before. The cost of the guard is at the weak end: tones truly at -10 to -5 dB are detected 61% of the time where it was 68% (`detect.txt`), which is the rate picked at the weakest levels (below).

## Clock offsets (`clock.txt`)

Mean error of the detected tones against the truth, worst case over flat, slope and wall paths, 34, 56, 120 and 333 tones, levels 8 to 35, 16 independent seeds a case:

| Offset, ppm | 0 | 50 | 100 | 200 | 950 |
|---|---|---|---|---|---|
| Every coherent tone the same say (as first pushed) | -2.7 | -3.4 | -5.9 | -11.7 | -23.5 |
| Say follows signal to noise, resampled twice (now) | -0.2 | -0.2 | -0.2 | -0.4 | -0.3 |

At levels -8 and 0 the two are the same within 0.2 dB. The choice among eleven variants is in `sweep/clock-variants.txt.gz`. The 400 Hz high-pass is left out because ringing is the limit there at any offset.

## The target (`target.txt.gz`)

With 3 dB asked, the true margin of the format picked from one probe, on the design's 2048 formats with the dead-tone arithmetic. Six paths, each with the receiver band-limited at 8 kHz and wide; 64 independent seeds a case; 0, 50, 100 and 200 ppm pooled: 3072 probes a row. The probe follows a first-contact burst, read 20 samples before its found start, and is measured from the tracked end. True margins come from a search that stops at 0.05 dB, so `target.py` counts 1.95 as 2 and 1.45 as 1.5.

The target as now worded: from level 0 up, 2 dB or more on 99% of probes, under 1.5 dB on no more than 1 in 1000, never under 0; at -8 and -12, 2 dB or more on 95% of measured probes.

| Tones, level | Measured of 3072 | 2 dB or more (measured) | Under 1.5 dB | Least dB | Mean rate against the true pick's (measured) |
|---|---|---|---|---|---|
| 333, -12 | 1833 | 99.35% | 8 | -0.34 | 0.62 |
| 333, -8 | 3039 | 99.61% | 1 | 1.09 | 0.74 |
| 333, 0 | all | 99.97% | none | 1.83 | 0.95 |
| 333, 4 | all | 100% | none | 2.03 | 0.98 |
| 333, 8 | all | 100% | none | 2.15 | 0.98 |
| 333, 20 | all | 100% | none | 2.38 | 1.00 |
| 333, 28 | all | 100% | none | 2.27 | 1.00 |
| 333, 35 | all | 100% | none | 2.73 | 0.99 |
| 56, -12 | 1559 | 99.23% | 7 | 0.51 | 0.65 |
| 56, -8 | 2974 | 99.60% | 3 | 1.12 | 0.75 |
| 56, 0 | all | 99.93% | none | 1.88 | 0.99 |
| 56, 4 | all | 99.97% | none | 1.83 | 0.99 |
| 56, 8 | all | 100% | none | 2.32 | 1.00 |
| 56, 20 | all | 100% | none | 2.24 | 1.00 |
| 56, 28 | all | 100% | none | 2.85 | 0.98 |
| 56, 35 | all | 100% | none | 2.32 | 0.98 |
| 34, -12 | 1197 | 98.91% | 4 | -1.07 | 0.67 |
| 34, -8 | 2552 | 99.53% | 3 | 1.01 | 0.82 |
| 34, 0 | all | 99.41% | 10 | 0.92 | 0.98 |
| 34, 4 | all | 98.83% | 21 | does not hold | 0.99 |
| 34, 8 | all | 99.54% | none | 1.50 | 0.99 |
| 34, 20 | all | 100% | none | 2.00 | 0.98 |
| 34, 28 | all | 100% | none | 5.31 | 0.99 |
| 34, 35 | all | 100% | none | 8.97 | 0.98 |

- **Full width and 56 tones: met at every level from 0 to 35.** None under 1.5 dB in 3072 probes a row (18,432 from level 0 up for each width); least 1.83 dB.
- **At -8 and -12: 2 dB or more on 98.9% of measured probes or better, so that part is met. "Never under 0" is not: at -12 the least is -0.34 dB at full width and -1.07 dB on 34 tones** (a handful in a few thousand).
- **34 tones at levels 0 and 4: not met.** At level 0, 10 of 3072 under 1.5 dB (3 in 1000); at level 4, 98.83% and 21 under 1.5 dB. Nineteen of those 21 are on one case (the wall with a 400 Hz low cut, wide receiver) and have 1.09 dB; the two that do not hold are one on the wall (the search's floor) and one behind the 400 Hz cut (-2.98 dB), both on the 8 kHz receiver. In every case the pick is one top wider than the sender (a 1.5 kHz top on a sender of 1 kHz). **About three quarters of the shortfall rests on a tone or two just past the edge still reading weakly detected (-1 to -8 dB); the rest on dead tones alone** (a format that reaches past the sender on tones counted as nothing, its margin resting on the sent tones being near the top of what their constellation carries). The third check of this pull request separated the two (3072 probes a row, new seeds):

| 34 tones, level | One of the five tones past the edge within 10 dB of the passband | Under 2 dB, guard off | Guard on (least) | Guard on, unsent tones zeroed, wider tops still allowed | Pick kept inside the sender |
|---|---|---|---|---|---|
| 0 | 17.7% | 1.73% | 0.72% (0.13 dB) | 0.13% | 0% |
| 4 | 8.1% | 3.61% | 1.24% (1.09 dB) | 0.36% | 0.07% |
| 8 | 1.9% | 3.35% | 0.52% (0.39 dB) | 0.07% | 0.03% |

  Example: flat path, level 0, tones 34 and 35 read -4.6 and -8.6 dB; the pick is 56 tones wide with 1.15 dB; with those two zeroed it is 34 tones wide with 4.35 dB, at the same rate within 0.3%. On 45 tones the shortfall is 0.1 to 0.2%; on 56 tones and wider 0.13% or less. From level 20 up there is none at any width.
- **The design's rule closes it.** After a probe, the top recommended is no wider than the widest top whose edge the probe shows open, where an undetected tone counts as nothing at the edge (the eight tones ending at the top) and the passband it is compared with is the median over detected tones only. (With undetected tones standing at their limit a narrow sender fills so little of the passband that every top looks open, and the rule protects nobody.) A median of eight is hardly touched by stray detections far out, which defeat "the last detected tone". With the rule, on the measurer's output: 0.07, 0.07 and 0.03% of 34-tone picks under 2 dB at levels 0, 4 and 8 (the third check's figures). **Its cost** is in rate where the path, not the sender, is the limit: mean rate against the true pick's goes from 0.98 to 0.89 for 56 tones at level 0, 0.99 to 0.88 for 88 tones at level 4, and at full width 0.74 to 0.71 at -8, 0.95 to 0.94 at 0 and 0.98 to 0.94 at 4; recovered as payloads are decoded. For a capped sender it costs nothing real, since it could not send the wider format. The rule is not built here.
- **What moved with the guard**: nothing at level 4 and up at full width; the levels 28 and 35 and the 34-tone rows are new; "pick wider than the sender with no margin" at 56 tones and levels 28 and 35 (the review's finding: 13 to 50% under 2 dB) is gone (100% at 2 dB or more). The cost is at the weakest levels: the rate picked at -8 is 0.74 of the true pick's where it was 0.83, at level 0 0.95 where it was 0.97, and more probes are not measured at -12 (40% at full width where it was 21 to 24%).

**When the sender's limit is known** (`target-known-limit.txt.gz`; no format may use a tone the sender does not send, for the probe's pick and the true one alike; 3072 probes a row):

| Tones, level | 2 dB or more | Under 1.5 dB | Least dB |
|---|---|---|---|
| 34, -8 (2552 measured) | 99.76% | 2 | 1.01 |
| 34, 0 | 99.84% | none | 1.56 |
| 34, 4 | 100% | none | 2.00 |
| 34, 8 | 100% | none | 2.12 |
| 34, 20 | 100% | none | 3.17 |
| 56, 0 | 99.93% | none | 1.88 |
| 56, 4 | 99.97% | none | 1.83 |
| 56, 8 and 20 | 100% | none | 2.24 |

So the 34-tone shortfall is wholly in picks that reach past the sender, whichever of the two causes lets them: with the limit known, the target is met on 34 tones too. This table removes both causes at once and does not tell them apart.

**Only where noise is the limit does this margin mean a decode.** (`S built 333 50`, `S built 56 50`.) On flat and sloping paths the picks decode. Behind a low cut or a wall at levels 8 and 20 the format the true response itself picks often does not decode (after a 56-tone probe at level 20, picks decode 4 to 8% of the time behind the high-pass filters while their true margin is over 2 dB), and the probe's picks follow it. The learned top and the header rule do nothing for a low cut under a narrow sender; the low edge, and a payload outranking the probe after a first loss, are what help there. Integration needs a decode-based test of the first pick behind a 300 Hz high-pass.

**Found bursts.** The bench uses the true start when the finder misses the first-contact burst: found on about 15% at -12, 50% at -8 and 67% at level 0 (at level 0 every miss is on the wide receiver behind a low cut or a wall). A missed burst carries no probe in a station. `python3 target.py target.txt.gz F` gives the rows for probes after a found and decoded burst only; they are few at -12 (100 to 117 of 768 a row), too few to judge a 95% line on one row. Another lane's detector fix will change how many are found; those rows should be run again after it.

**Edges** (`E`): top within one step on 66% of probes at level 8 and 100% from 20 up; low edge the same step on 71% at 8, 87% at 20, 100% at 28 and 61% at 35 (at 35 the ringing of the low cut is the limit).

**Beyond 200 ppm** the design discards the probe (tracked offset over 300 ppm).

## Agreement with a decoded payload (`agreement.txt.gz`)

The probe's figures less the payload's on the tones they share, both on the common footing; 19 formats of every opening and drive, 8 bursts each, 0 and 100 ppm.

| Path | Levels where noise is the limit | Mean dB | Bursts within 1.5 dB |
|---|---|---|---|
| Flat | 0 to 28 | -0.36 to -0.52 | 100% |
| Reading wall | 0 to 28 | -0.08 to -0.65 | 96 to 100% |
| Winchester slope | 0 to 20 | -0.08 to -0.46 | 97 to 100% |
| 300 and 400 Hz high-pass | 0 and 8 | -0.35 to +0.20 | 99 to 100% |

The requirement (mean within 0.6 dB, 95% of bursts within 1.5 dB) holds there, bar the wall at level 0 (-0.65 dB), and is an ungated test on the flat path (96 bursts: mean -0.46 dB, all within 1.5 dB; by format the mean runs from -0.2 to -0.7). The steady half decibel is the payload's own figure, which reads 0.4 dB over the truth. Where ringing or a format's own clipping is the limit the payload reads 1 to 4 dB under the probe on average and no figure is asked: the two are sent at different powers and ringing goes with the signal.

Not measured again: the opening's own estimate, which in the first round read 3 to 4 dB over the truth for the full-band opening and 1.2 to 1.7 dB over for the others. A rule that discards a probe "3 dB worse than the opening" should be checked against that before it is built.

## Reproducing

Build the tests in Release, then run the test executable with `-class "M0LTE.OfdmFm.Tests.ProbeBench"`, `SM_HOSTILE_OUT=<file>` and `SM_PROBE_BENCH=` one of:

- `target` with `SM_PROBE_SEEDS=64` (45 minutes on 4 threads): `python3 target.py <file> N` (the table above), `W` (the sender's limit known), `T` (every offset), `F` (found, decoded and measured only), `S built 333 50` (decodes by path), `E` (edges). `target-known-limit.txt.gz` is the same with `SM_PROBE_WIDTHS=34,56 SM_PROBE_LEVELS=-8,0,4,8,20`. (In `target.txt.gz` the last column is an earlier variant, the pick kept to the last detected tone; stray detections far out defeat it and it is not used.)
- `edge` (1 minute), `noise` (1 minute), `agreement` (4 minutes; `python3 agreement.py <file> P`), `clock` with `SM_PROBE_VARIANTS=same-say,snr30-x2` (`grep -v "| hp400 |" <file> > f; python3 clock.py f`), `kinds`, `detect`.
- Table search (3 minutes): `SM_PROBE_TABLE=1`, class `ProbeTableLab`.
- The widths' crest and bandwidth: class `ProbeSymbolsTests` prints them.
