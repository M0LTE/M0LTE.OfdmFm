# Band edges: sizing the prize

Working files for the question "should the band be two boundary numbers instead of a format's fixed band". Not for merge; the branch exists so the figures can be reproduced.

- `prize.py`: arithmetic on the library's own tables (the bits-a-carrier table, the lift for a narrower band, the rung ladder, the 3 dB margin). `python3 prize.py summary`, `variants`, `sim` or `table -10,0,10`. Needs numpy.
- `firresp.py`: the same arithmetic with the response of the test suite's 129-tap curve filter, to compare like with like against the simulator.
- `BandEdgeProbe` in the test project (on the probe branch `probe/band-edges` only): two stations in the simulator, seeds 1 to 8, a cut at the transmitter or the receiver, at several levels. `SM_EDGE_PROBE=1`, with `SM_EDGE_LEVELS`, `SM_EDGE_CASES`, `SM_EDGE_THREADS`. `SM_CURVE_NORM_1K=1` holds a curve filter to its target at 1 kHz.
- `run1.txt` to `run4.txt`: the probe's output. Run 1 is without `SM_CURVE_NORM_1K`, so its `tx-reading` rows are 30 dB weak. `summ.py run1.txt` tabulates one.

The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive.

## Loading shapes and the safety margin (#113, #158)

- `shapes.py`: loading shapes, a choice of constellation size, finer rate steps, power tilt and the bounds, on the same arithmetic, and what a decibel of margin costs. `python3 shapes.py compute` then `report`; the other modes are listed at the top of the file. `SHAPES_CLIP=lab` or `bench` puts a ceiling on each tone for the peak limit's distortion.
- `benchcount.py`: decoded and failed bursts by rate in the Tait bench record of 19 December 2026.
- The findings are in `docs/dev/shapes-and-margin-sizing.md`.
- Simulator measurements for the same page: `sim/` holds the raw output of the gated classes `MarginLoopProbe`, `MarginCurveProbe` and `ConstellationThresholdProbe` in the test project; `loopsum.py`, `margincurve.py` and `thresholds.py` tabulate it.
