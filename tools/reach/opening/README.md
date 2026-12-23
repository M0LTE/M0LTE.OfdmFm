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
