# The opening question (#158): where first contact stops, and what a change to the 1.5 kHz opening buys

Not for merge. Measurements on the experiment switches in `src/M0LTE.OfdmFm/OpeningExperiment.cs`, with the review's smoothed payload timing (`REVIEW_TRACK=pll`) standing in for the timing fix and the detector filtered in both correlation and energy (`bandboth`).

- `runs/op-<variant>-<fm|white>.txt`: the simulator's stage tables (`ReachBench`, 200 bursts a point, seeds 1 to 8, 20-byte first contact), FM-shaped and white noise, flat and with a 300 or 400 Hz high-pass at the transmitter.
- `runs/real-<variant>-<link>-<bytes>.txt`: the FM link model (`tools/Sensitivity review 192 BYTES LINK -3:0.5:0.5`), 200 bursts a point.
- `table.py runs` makes `table.md`: the half and nine-in-ten levels of the header, the payload and the whole chain.

Variants are named bits-training-header symbols, with `f305` or `f398` where the header's symbols start at that tone: `51b-6t-3h` is today's opening.

```sh
T=tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests
SM_REACH_BENCH=1 SM_HOSTILE_OUT=$PWD/op.txt SM_REACH_PARTS=stages SM_REACH_VARIANTS=bandboth REVIEW_TRACK=pll SM_REACH_CASES=flat-lp8,txhp300-lp8,txhp400-lp8 SM_REACH_LEVELS=-23:-13:1 REACH_HDR_BITS=55 REACH_HDR_SYMS=4 REACH_TRAIN=5 $T -class M0LTE.OfdmFm.Tests.ReachBench
REACH_HDR_BITS=55 REACH_HDR_SYMS=4 REACH_TRAIN=5 tools/Sensitivity/bin/Release/net10.0/Sensitivity review 192 20 cut400 -3:0.5:0.5 20
```

Add `SM_REACH_NOISE=white` for white noise and levels `-21:-11:1`.

## The 3 kHz and full-band openings

`runs/real2-*.txt`, tabled by `table2.py runs` in `table2.md`. The realistic FM link, 144-byte bursts in the slowest format of each opening (128 for 3 kHz, 96 for the full band), 55 header bits, 200 bursts a point, half-decibel steps. A variant is training symbols + header symbols; today's are 3+2 and 1+1. A payload figure equal to the lowest level run is a bound, not a measurement.

The detector finds every burst at every point, and at nine in ten the header is what stops both of these openings today.

| Opening | Reach at nine in ten against today's (flat, 300 Hz cut, 400 Hz cut) | Airtime |
|---|---|---|
| 3 kHz, 2+3 | +0.4, +0.4, +0.4 dB | the same |
| 3 kHz, 3+3 | +0.5, +0.6, +0.7 dB | 44 ms more on every burst that opens this way |
| Full band, 1+2 | +1.0, +1.0, +1.0 dB | 44 ms more on every full-band burst: a lone report goes from 88 to 132 ms on air plus its lead-in, a 0.35 s data burst grows by an eighth |

- The gain is only at the weakest formats that use each opening. A faster format stops on its payload well above these levels and gains nothing, but pays the airtime.
- 3+3 is 0.1 to 0.3 dB better than 2+3, which is close to what 200 bursts a point can tell apart. By then the header and the payload stop at nearly the same level, so more header symbols would buy little.
- Not measured for 2+3: what two training symbols do to the search. By the formula behind the 0.18 floor, a reference two thirds as long has a noise level 1.22 times higher, so the threshold would settle near 0.21 for this opening. Every burst was still found here, but these runs used a floor of 0.18, and false candidates and the opening's own measurement of the path were not looked at.
- The payload column stands on the review's crude timing loop, not on the fix in #173.

```sh
REACH_HDR_BITS=55 REACH_3K_TRAIN=2 REACH_3K_SYMS=3 $S review 128 144 cut400 -2.5:1.5:0.5 6
REACH_HDR_BITS=55 REACH_FULL_SYMS=2 $S review 96 144 cut400 0.5:4.5:0.5 6
```

`$S` is `tools/Sensitivity/bin/Release/net10.0/Sensitivity`. Four samples of the 1.5 kHz table (today's opening and 5+4, simulator and realistic link) were rerun from a clean build of the same commit: every line is the same.
