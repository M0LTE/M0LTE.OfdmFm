# Review experiments for #162: not for merge

Experiment code and raw output from the review of the reach investigation. The switches in `src/` are off unless an environment variable or a bench sets them.

- `ReviewBench.cs` in the test project: `REVIEW_PART=payload`, `shape`, `miss` or `strong`, run with `-method M0LTE.OfdmFm.Tests.ReachBench.Review`. The `strong` part has been written but never run.
- `tools/Sensitivity`: `review FORMAT BYTES LINK FROM:TO:STEP THREADS` splits the FM link model's results by stage. Links are listed in `Review.cs`.
- `REVIEW_TRACK=none` holds the payload timing, `pll` smooths it. `REVIEW_DET=band` filters the detector's energy only, `both` filters the correlation too. `REVIEW_HDR=none` turns the header's timing search off. `REVIEW_ITER` sets the payload decoder's iterations.
- `suite-both-failures.txt`: the ungated tests that fail with `REVIEW_DET=both`.
