# The probe, standalone: what was measured (#158, part 2)

The probe's table, renderer and measurer exist as components with tests; nothing in the station uses them. This folder holds the raw output of the measurements that settled the open numbers, and the scripts that tabulate it. The level is the signal to noise ratio on a 1 kHz tone for a full-band burst at full drive, as in the band-edge work.

## Settled

- **Length: 6 symbols.** Steadier than 4 and much steadier than 2 (which has one difference a tone to judge noise by), and the longer probe is also the narrower on the air over short windows.
- **Detection limit: 6 dB** over the noise's own share of a tone's smoothed power. With 6 symbols that is a quality of -12.9 dB on the common footing. 2.0% of tones that were not sent are detected, none reading over -5.0 dB.
- **Smoothing: the opening's, 11 tones (5 either side).** 7 and 17 were no better on the decision; 11 keeps the low-edge steps (4 tones) resolvable.
- **Window slack: 16 samples early**, a quarter of the prefix. A start wrong by 12 samples either way costs under 0.3 dB; 40 samples late costs about 14 dB at a level of 40.

## Where the probe does not do what the design hoped

1. **"Never faster, at most one step slower on 7 seeds of 8" is not met at any length.** A rate step is about 0.6 dB of margin, and one probe's margin is good to about 0.3 dB (levels 0 to 20) or 0.8 to 1.7 dB (levels -8 and -12). With 6 symbols, at levels 0 and up: same format 79%, one step slower 15%, slower still 0%, faster 6%; all 36 cells are within one step on 7 seeds of 8, 25 of 36 are never faster. A format picked faster was one rate step faster (13%) and still had 2.0 dB or more of true margin where 3 dB was asked (50 ppm). Taking 0.5 dB off the probe's figures brings faster down to 0.4% and puts one-step-slower at 40%. At levels -8 and -12 the spread is several steps both ways.
2. **Edges are only located from a level of about 8 up.** Top edge within one step: 100% at level 20, 76% at level 8, and not meaningful at 0 and below, where the upper tones are under the detection limit and (by the design's own rule) read as an upper bound, not a wall.
3. **Agreement with the payload is within 1 dB on average but not burst by burst, and not on a wall with today's receiver.** On flat and low-cut paths the probe reads 0.3 to 0.5 dB under the payload on average, and on the slope within 0.5 dB either way (the payload's own figure reads 0.2 to 0.4 dB over the truth, the probe's within 0.2 dB of it on the flat path); single bursts run from -1.4 to +2.1 dB at levels 0 to 20. On the Reading wall the payload reads 0.6 to 2.3 dB under the probe at level 20 and 7 to 13 dB under at level 35: the payload receiver takes its windows with no slack, and on a linear-phase path that takes in the next symbol. With the probe's windows put where the payload's are, the probe reads 4 to 5 dB low as well. This must be measured again once the receive-window slack (#152) is in.
4. **A sweep sees less of a filter's ringing than a payload does.** Each tone of a sweep is sent at one moment of the symbol, so ringing between symbols shows only on the tones that happen to sit at the join. With windows aligned alike on the wall at level 35, the probe read 2 to 6 dB better than the payload.
5. **The opening's figure cannot be compared with the probe's at 3 dB.** The opening's own estimate reads over the truth by 3 to 4 dB for the full-band opening, 1.5 dB for the 3 kHz opening and 1.2 dB for the 1.5 kHz opening (formats at 0 and 3 dB of drive), and far under it at high levels for formats driven 6 dB over (it saturates). A good probe after a full-band opening reads 2 to 5 dB "worse" than it. Against a decoded payload, 3 dB is safe (the natural spread is -1.4 to +1.1 dB) and 2 dB would do.
6. **A clock offset of 950 ppm costs about 1.5 dB of margin** (0.4 to 1.2 dB at levels 0 to 20, more below), against none at 0, 50 and 100 ppm.
7. **Short windows are wide whatever the shifts.** Over 3200 shift sets the widest window of one or two symbols of a full-width probe occupied 14.2 to 15.2 kHz at 5.85 kHz of deviation and 10.2 to 12.8 kHz at 3 kHz. The table chosen reads 14.55 and 11.99.

## The table

Sweep constant 63/64, shifts 288, 2032, 1288, 1728, 1448, 1104 samples. Full-band crest factor 5.23 dB, rising to 14.6 dB at 34 tones because the level a tone is fixed; the largest sample is 0.54 to 0.59 at every one of the sixteen widths (limit 0.95). Largest correlation with any opening's training, at any width and alignment, for 2, 4 or 6 symbols: 0.155 (bound 0.2).

## The decision, 6 symbols, limit 6 dB, 11 tones, 50 ppm

All 12 path and receiver cases (flat, 300 and 400 Hz high-pass, Reading wall, Winchester slope, wall plus 400 Hz high-pass; each band-limited at 8 kHz and wide), noise seeds 1 to 32.

| Level | Faster % | Same % | One step slower % | Slower still % | Margin error, mean and spread dB | Least true margin of a pick dB | Top edge within one step (wall and slope paths) % |
|---|---|---|---|---|---|---|---|
| -12 | 13.0 | 17.2 | 25.5 | 44.3 | -1.44, 1.69 | 1.56 | not meaningful |
| -8 | 15.9 | 32.0 | 27.6 | 24.5 | -0.55, 0.82 | 1.72 | not meaningful |
| 0 | 4.9 | 74.0 | 21.1 | 0.0 | -0.13, 0.35 | 2.03 | not meaningful |
| 8 | 13.0 | 63.3 | 23.7 | 0.0 | -0.09, 0.27 | 2.34 | 76 |
| 20 | 1.0 | 99.0 | 0.0 | 0.0 | -0.28, 0.21 | 2.66 | 100 |

By length, over all levels (limit 6 dB, 11 tones, 50 ppm): 2 symbols 11.3 / 39.6 / 22.5 / 26.6, margin spread 1.23 dB; 4 symbols 9.4 / 50.1 / 20.2 / 20.4, 0.88 dB; 6 symbols 9.6 / 57.1 / 19.6 / 13.8, 0.67 dB.

"Faster" and "slower" compare rates; "one step" is the same band one rate step down. The comparison uses the present margin arithmetic, in which a tone under -10 dB counts the same whether detected or not; the dead-tone rule of part 1 is not in it.

## Reproducing

Build the tests in Release, then run the test executable with `-class "M0LTE.OfdmFm.Tests.ProbeBench"` and `SM_HOSTILE_OUT=<file>`:

- `SM_PROBE_BENCH=decision`: `decision.txt.gz`. `python3 decision.py decision.txt.gz B` (by setting), `L` (by level), `M 6 5 6 50` (by path), `T` (figures taken down), `X 6 5 6` (true margins).
- `SM_PROBE_BENCH=detect`: `detect.txt`.
- `SM_PROBE_BENCH=agreement SM_PROBE_LENGTHS=6`: `agreement.txt`; `python3 agreement.py agreement.txt`.
- The same with `SM_PROBE_PATHS=wall,wall+hp400 SM_PROBE_FORMATS=160,170,180,183,191,128,151,159 SM_PROBE_LEVELS=20,35,50`: `agreement-wall.txt`; and with `SM_PROBE_PATHS=wall SM_PROBE_FORMATS=128,183,191 SM_PROBE_LEVELS=20,35 SM_PROBE_START_ERROR=16` (0, -16): `agreement-wall-start*.txt`.
- `SM_PROBE_TABLE=1 SM_PROBE_TABLE_TRIES=400 SM_PROBE_TABLE_CONSTANTS=56,58,59,60,61,62,63,64 -class "M0LTE.OfdmFm.Tests.ProbeTableLab"`: `table-search.txt` (the best twelve and the spread).
