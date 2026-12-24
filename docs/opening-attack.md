# A receiver's attack and a failed burst's opening

packet-net/pdn-soundmodem#995. Reading's FT-450D ramps the first four symbols of every burst while its quieting recovers: the ladder recording of 2026-11-30 shows symbol rms of about -40, -39, -37 and -34.5 dB against a steady -33.5 dB, which is -6.5, -5.5, -3.5 and -1 dB. A 2 kHz or 3 kHz format opens with three training symbols and two header symbols, so the training is inside the attack and the header is at its top. The receiver measured the channel from the training alone, so the channel was low, the header symbols left a large residual against it, and a failed burst's opening read 4 to 5 dB below what the same burst's payload would have measured.

That reading is what the rate rules see after a failure. With the 3 dB coarse deduction on a failed opening, one burst that did not decode read 7 to 8 dB below the path and the recommendation collapsed: a failed 176 at Reading turned 2.09 kbit/s into 0.54, and a failed 175 into 0.60, although 174 was decoding seconds earlier. On a path that slopes, the 1.5 kHz band then wins on the flattened estimate and the rate lands far below what the path carries.

## What changed

`PayloadReceiver.MeasureOpening` now compares the opening's power in its header symbols with its power in its training symbols. A receiver's attack is a gain on the first symbols, so the header is stronger than the training; a path that fades inside an opening is the other way round and is left alone. When the header is at least 2 dB (in power) above the training, the channel measured from the training is scaled up by the square root of the ratio before the header symbols are measured against it. The attack is a gain on the whole opening, so one scale serves every carrier, and the header's own fit to the corrected channel is what is left over.

The 2 dB threshold is a starting value: the measured attack is 4.4 dB, and the ratio's own noise over 120 carriers and two or three symbols is well under 0.5 dB. A weaker path lowers the training and the header alike, so the ratio stays at one and nothing is corrected. A path that fades during an opening leaves the header below the training, which is not the attack's shape, and is not corrected either.

## The proof

`OpeningAttackTests` builds each case every time, with Reading's measured receive curve and the measured attack:

| Test | What it pins | Before | After |
|---|---|---|---|
| a ramped opening reads the same level as its payload | a rendered 174, 8 seeds, 12 dB: the median opening quality on the payload's carriers against the payload's own | -8.7 to -10.5 dB | -0.2 to -1.3 dB |
| a weaker path still reads weaker | the same burst with 6 dB less signal: the two opening qualities against each other | 2.5 to 4.7 dB apart | 5.1 to 6.1 dB apart |
| one failed burst in the ladder cut does not collapse the rate | a 2.6 s cut of `rdg-ladder.wav` with one 174 that decoded and one 176 that did not | 174 recommends 2.37, 176 recommends 0.54 | 174 recommends 2.37, 176 recommends 1.44 |

The cut is `tests/M0LTE.OfdmFm.Tests/Recordings/rdg-995-fixture.wav` (250 kB, 48 kHz, 16 bit): 245.30 to 246.50 s of the ladder recording (the 174 that decoded) then 168.50 to 169.60 s (the 176 that failed), with 0.3 s of silence between. It is taken out of time order so that the decoder has a working rate to keep; the audio of each burst is as recorded.

On the whole recording the other failed bursts move the same way. The table is the recommendation after each burst, before and after the change:

| Burst | Format | kbit/s | Before | After |
|---|---|---|---|---|
| 168.8 s | 176 | 2.54 | 198 (0.54) | 206 (1.44) |
| 186.1 s | 176 | 2.54 | 198 (0.54) | 206 (1.44) |
| 204.1 s | 180 | 4.17 | 199 (0.61) | 206 (1.44) |
| 221.8 s | 180 | 4.17 | 236 (0.68) | 209 (2.09) |
| 306.2 s | 175 | 2.24 | 235 (0.60) | 169 (1.07) |

The 174 at 245.6 s and 271.5 s still recommends 210 (2.37), and the failed bursts no longer drag the next successful one down. The 175 at 306.2 s is the one that is still a large step: it was sent after the path had already fallen, and a genuinely weaker path should step down.

## The eight-seed cases

The cases of packet-net/pdn-soundmodem#978 and the trial's curves were rerun over seeds 1 to 8 before and after the change. They are unchanged, as they must be: none of them models a receiver attack, so the condition that fires the correction is never met. The totals of the two directions, out of 312 each:

| Case | Before | After |
|---|---|---|
| wide control | 312, 312 | 312, 312 |
| receive cut at 3 kHz, one end | 312, 312 | 312, 312 |
| receive cut at 3 kHz, both ends | 304, 312 | 304, 312 |
| transmit cut at 3 kHz, far end wide | 312, 245 | 312, 245 |
| trial pair, receive curves, flat transmitters | 266, 277 | 266, 277 |
| trial pair, receive and transmit curves | 240, 236 | 240, 236 |
| Reading receive curve, one end | 271, 312 | 271, 312 |
| Winchester receive curve, one end | 264, 312 | 264, 312 |

The per-seed rows are the ones already in [`band-fitting.md`](band-fitting.md); every row is identical. The change is inert on a receiver that does not ramp, which is why the reproduction and the ladder are the evidence and these are the regression check.

The trial pair and the shaped pair, per seed and per direction, delivered of 39:

| seed | pair 1->2 | pair 2->1 | shaped 1->2 | shaped 2->1 |
|---|---|---|---|---|
| 1 | 34 both | 34 both | 31 both | 28 both |
| 2 | 35 both | 34 both | 30 both | 28 both |
| 3 | 32 both | 35 both | 30 both | 29 both |
| 4 | 33 both | 35 both | 31 both | 31 both |
| 5 | 33 both | 35 both | 30 both | 28 both |
| 6 | 32 both | 35 both | 30 both | 30 both |
| 7 | 32 both | 35 both | 29 both | 31 both |
| 8 | 35 both | 34 both | 29 both | 31 both |

*The rows for filtered cases here were taken with simulator faults (M0LTE.OfdmFm#151): each filtered burst was cut short, and Reading's transmit curve was about 30 dB low. They still compare before and after that change like with like; for current figures see [`band-fitting.md`, "After the harness fix"](band-fitting.md#after-the-harness-fix-151).*

## A sensitivity, not a measured path

A receive attack was also added to the shaped trial pair in a scratch run (each direction filtered twice, which is not a measured path). Its eight-seed total moved from 549 of 624 to 530 with the attack, a 3.5 percent fall. The cause is not the opening measurement: the failed bursts there are 4 kHz formats whose payloads meet the Reading cliff, and the rate no longer collapses into the 1.5 kHz band that happened to carry them, because the 3 kHz opening never reaches above 3 kHz to teach the band rule that 4 kHz is gone. That is the opening gap recorded in [`band-fitting.md`](band-fitting.md), not this change. The measured trial pair is unchanged.

## Where the figures come from

`OpeningAttackTests` is ungated (three tests, about ten seconds). The eight-seed cases are the gated classes named in [`band-fitting.md`](band-fitting.md), `SM_MASK_GATE=1`. The ladder replay is on precision3660-wsl; the recording is the one in the trial's notes, `rdg-ladder.wav`, and the cut is the fixture above. The channel is the simulator's adder with FM-shaped noise; these figures compare rules, not absolute throughput on air.
