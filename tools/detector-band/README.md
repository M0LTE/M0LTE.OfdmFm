# The burst search through each opening's own band (#158, #153): raw output

Everything behind the tables in the pull request. Simulator only, seeds 1 to 8 unless a name says otherwise. "before" is main with the receive window (#168), "after" is main with this change.

| Files | What | How |
|---|---|---|
| `shape.txt` | Audio that is not a burst: candidates, strong candidates, busy share | `SM_MASK_GATE=1 $T -class M0LTE.OfdmFm.Tests.DetectorNoiseShapeTests` |
| `clear-fm.txt`, `clear-white.txt` | One weak distant station: what is read, what only holds the channel, busy share, by "clear of the noise" factor | `SM_CLEAR_BENCH=1 $T -method M0LTE.OfdmFm.Tests.DetectorClearOfNoiseBench.Bench` (`SM_CLEAR_NOISE=white SM_CLEAR_LEVELS=-24:-10:1` for the second) |
| `send-sense-on.txt`, `send-sense-off.txt` | The time a station takes to transmit beside that station | `SM_CLEAR_BENCH=1 $T -method M0LTE.OfdmFm.Tests.DetectorClearOfNoiseBench.Time_to_transmit` |
| `review-strong.txt` | The same question counted on the review's bench (branch `review/162-experiments`) | `REVIEW_PART=strong SM_REACH_VARIANTS=current,bandboth SM_REACH_CASES=flat-lp8,txhp400-lp8 SM_REACH_LEVELS=-26:-6:2 $T -method M0LTE.OfdmFm.Tests.ReachBench.Review` |
| `two-*.txt` | #153's two-station cases; `forget` and `restart` add a second four minutes after the ten-minute forget, or after one end forgets the other | `SM_EDGE_PROBE=1 [SM_EDGE_RECORD=forget] SM_EDGE_LEVELS=... SM_EDGE_CASES=... $T -class M0LTE.OfdmFm.Tests.ReachTwoStationProbe`, tabled by `two.py` |
| `two-full-old-base-*.txt` | All cases and levels, both sides built before the receive window merged | as above |
| `three-stations.txt` | Three stations that all hear each other: at level 4 (`narrow`), and on modelled receivers (`open`: hiss with 19 dB quieting, with 6 dB, digital silence); `hidden-off`. Main and this branch, before and with #172 | the review's scenarios (16 datagram flows, 300 s, `LossScenarios.Run`) and `SM_LOSS_ID=hidden-off` |
| `sense-*.txt` | The carrier-sense comparison, both sides with #172 | `SM_MASK_GATE=1 $T -class M0LTE.OfdmFm.Tests.CarrierSenseComparisonTests`, tabled by `sense.py` |
| `unlike-*.txt` | The unlike-radio tier and the wide and band-limited audio tables, both sides with #167 and #172 | the classes listed in #168, `SM_MASK_GATE=1`, tabled by `unlike.py` |
| `loss-*.txt` | The loss baseline of the branch as first reviewed, before the channel access change; seeds 9 to 24 of two scenarios; those two with the threshold's floor raised to 0.24 | `SM_MASK_GATE=1 SM_LOSS_ID=... SM_LOSS_SEEDS=...`, tabled by `loss.py` |
| `window-*.txt` | The receive window's bench. `Offset_sweep` and `Boundary` are line for line the same before and after, so are not kept | `SM_WINDOW_BENCH=1 $T -method M0LTE.OfdmFm.Tests.ReceiveWindowBench.Single_bursts` (and `Choice`) |
