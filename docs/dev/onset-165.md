# Why the first 50 ms of a burst read wide, and the training symbols that replace the ones that did it (#165)

Lab findings and the change that followed, 23 December 2026. FM model and simulator only, no radio. Figures are kHz without the guard at 5.85 kHz of peak deviation unless said otherwise; a "window" is the cap meter's, one Hann window over the stretch named.

## Decided

- The cap stays defined over the whole burst and its opening. 1 to 2 dB of drive is not paid to hold every 50 ms slice.
- The training symbols are changed, at no cost in drive or reach: six new rows drawn by a stated rule.
- The probe after a lone report has its own limit (`../occupied-bandwidth.md`).

## The change

**The rule.** Row r of the table is drawn by the generator `x = 1664525 x + 1013904223` (32 bits) from its seed, one step a tone, the quadrant being the top two bits: seeds 101710, 201498, 300006, 400043, 500011, 600014. A test holds the resource to the rule. **The choice** (`TrainingSearchLab`, output in `onset-165/training-search.txt`): rows in order, 3000 draws each, scored on the widest window of one symbol and of 50 ms at any start on a sixteenth of a symbol, over every opening that sends the row, at drives 0, 2, 3 and 6 and 2.5, 5 and 5.85 kHz of deviation, against that opening's row of the cap's table. A draw with a crest or a correlation sidelobe over the middle one of all draws is passed over. The draws differ by 0.4 to 0.6 kHz between the best and the middle one, so no single draw is special.

The first five rows depend only on the openings that send them, so an up to 1.5 kHz opening of five training symbols (planned, #163) keeps the same five.

**How wide** (`training-widths.csv`; every top, drives 0, 2, 3, 6, 9, three deviations, four headers). Largest reading over the cap's figure:

| | first 50 ms, before -> after | windows inside the training, before -> after |
|---|---:|---:|
| full band opening (8000 to 3500 Hz) | -0.14 -> +0.01 | +0.16 -> -0.05 |
| up to 3 kHz | +0.59 -> +0.19 | +0.82 -> +0.45 |
| up to 1.5 kHz | +0.90 -> -0.02 | +1.18 -> +0.48 |

The whole opening, header symbols included, still reads up to 1.3 over: the header is data and scatters like payload. The rows of the cap's table measured again with the new symbols move by at most 0.024 kHz.

**Crest and peaks** (`training-peaks.csv`). Crest of each training symbol 8.1 to 10.8 dB (before 7.7 to 11.2). Neither table is clipped at drive 0; both are a little at +3 (under 0.4% of samples), 3 to 4% at +6 and about 14% at +9, as payload is. No QPSK table of random phases avoids clipping at those drives.

**Correlation** (`training-correlation.csv`), as the finder computes it. With itself: full band 0.18 -> 0.22, up to 3 kHz 0.155 -> 0.148, up to 1.5 kHz 0.129 -> 0.119. With payload and with the probe: 0.21 or under, as before. Between openings the figures are as before (up to 0.68), because the openings are nested cuts of the same rows. With the other signal first cut to the reference's own band, as a band-limited finder hears it, the up to 1.5 kHz reference reads 0.21 (before 0.13) against a full band burst and 0.51 (before 0.49) against a 3 kHz one. Only the header check separates those, and a finder with a floor near 0.18 will raise them.

**Reach** (`reach-before.csv`, `reach-after.csv`, `reach-wall-*.csv`; the same bursts and noise both times, on main). Formats 0, 128 and 192 (the three openings), flat, 300 and 400 Hz high-pass, and the Reading wall, receive audio stopped at 8 kHz, levels in 1 dB steps, 400 bursts a point (200 on the wall). Found by the detector, found with the energy taken in the opening's band, header read, and payload decoded by both receivers: the level at which half and nine in ten succeed moves by at most 0.33 dB, either way, on every one that reaches it. No loss. The finder's timing error is unchanged (2 to 19 samples by path, the same before and after). On the wall the header and payload were read 16 samples early, standing in for the receive window of #162 and #168; without that, nothing decodes there on main with either table. The full band opening does not decode through the wall with either.

**The opening reads better, which adaptation will see** (`opening-reading.csv`; the receiver's quality figure from the opening alone, mean over its tones, 64 bursts a point). The first-contact and 3 kHz openings are sent at +6 dB, where their training was clipped, and the clipping set the ceiling of what the receiver could read. With the new symbols the up to 1.5 kHz reading rises by 0.3 dB at level -6, 0.9 at 4, 2.5 at 14 and 3.8 at high levels (ceiling 23.6 -> 27.4 dB); up to 3 kHz by 0.3, 0.5, 1.8 and 5.0 (23.8 -> 28.8). The full band opening reads the same within 0.6, and formats not driven over full are unchanged. It was reading far under the truth there before, so this is nearer to it, but the rate chosen from a first contact rests on this figure: **the eight-seed adaptation baselines have not been run with the new symbols and should be**.

**False detections** on an hour of noise: full band 27291 before, 27309 after; the other two none. With the in-band variant 267/52/62 before and 283/68/68 after. None passes the header's check.

**What moved in the tests.**

- The prototype's vectors that carry training (15 files) are regenerated by the prototype with the new table, after it had first reproduced the old files byte for byte. Its table is on a branch of the lab repository.
- The test that held the table to the prototype's rows now holds it to the rule.
- Three trace lines: signal readings of 72, 74 and 74 dB read 73, 73 and 71.
- Carrier sense: spells under 0.1 s are no longer counted in the tone-and-Morse and stuck-carrier tests. They are noise candidates; over 48 seeds each, with either table, every extra spell was one.
- Open receiver start-up: the busy share allowed goes from 5% to 7%. Over 64 seeds, 5% is passed by 10 with the earlier table and 7 with the new, so seeds 1 to 8 had held by chance.
- Recorded radio audio was made with the earlier symbols and cannot be made again without the radios. The tests that play it back read the earlier table through an internal test seam: the bench recordings (three tests), the real radio corpus and the ladder-cut replay.
- Also on the earlier table: three detector threshold tests and one allocation test whose levels or case were tuned to it, and the drift recovery test, whose one case is kept as it was (no regenerated case reaches a third attempt).

**To check again** on top of #162 (band-limited detector), #163 (opening lengths, format numbers) and #168 (receive window): reach and false detections, the cross-correlation between openings against the new floor, five training symbols' widths, and the join limit.

## Before the change

What follows is the investigation that led to it, made with the earlier symbols.

### The cause

Three openings, seven tops, drives 0, +3, +6 (`onset-165/causes.csv`).

| candidate cause | test | result |
|---|---|---|
| step from silence into the first symbol | windows straddling the start; fade-ins | straddling windows read at most 0.42 over the first window; fade-ins change nothing |
| the estimator reads wide on 50 ms | mean of 50 ms windows of a steady payload against the long average | the mean is unbiased (within 0.3); single windows scatter |
| scatter of a random signal | widest 50 ms window of the payload | 0.7 to 2.8 over the long average |
| this training symbol | 200 other random symbols of the same size in its place | on the 3 and 1.5 kHz openings ours is wider than 78 to 98 per cent of them, 0.2 to 1.15 over the median one. On the full opening it is ordinary |
| clipping | first symbol's level and crest against the body | same level (within 0.1 dB); not the cause |

### The radio figures

| top, drive | whole: radio less model | first 50 ms: radio less model |
|---|---:|---:|
| 2 kHz, 0 / +3 / +6 | 0.75 / 0.75 / 0.90 | 1.29 / 1.15 / 0.80 |
| 4, 5 and 1.5 kHz | 0.39 to 0.77 | 0.49 to 0.90 |

The radio reads wider than the model everywhere, which the 0.7 kHz guard is for. On the 2 kHz band at 0 and +3 the first 50 ms is about 0.4 to 0.5 further over than the whole burst. There is no sign of a large key-up transient, and the lab cannot rule out a small one. The 0.63 kHz over the guarded row in #165 is the training symbol in the model plus the radio's offset at the start. With another first symbol the model's figure there falls by 1.1 to 1.6 kHz, which would put the radio's under the guarded row if it follows the model.

### Remedies at the source

**Ramps** (`remedies.csv`, `detection.csv`; every top, drives 0 to +9, three deviations). A fade-in ahead of the burst, over the first symbol's cyclic continuation, leaves the burst itself untouched: the first window cannot change, the windows across the start do not, and detection and header reading are identical over 400 noise seeds a level. A fade-in over the burst's own first 2, 5 or 10 ms moves the figure by 0.03 at most and costs detection: at the noise level where the full opening is found 248 times in 400, it is found 194, 142 and 48. Neither is worth doing.

**Another first training symbol** (`training.csv`, `training-detection.csv`). The best of 1500 random draws, judged on all three openings at drives 0, +3 and +6:

| first 50 ms over the cap's figure, worst of drives 0, 2, 3, 6, 9 | 8000 to 3500 Hz | 3000 to 1750 Hz | 1500 to 1000 Hz |
|---|---:|---:|---:|
| today | -0.20 | +0.59 | +0.93 |
| candidate | -0.20 | -0.21 | -0.11 |

The finder's own statistic and threshold, each symbol against its own training, on the same 400 noise seeds: found about as often on all three openings (within a few of 400, either way). That was taken further: all six rows were chosen, above.

### Short windows everywhere

Share of payload time over the cap at the drive the cap permits today, the 1.05 kHz guard taken as used up by the radio, and the furthest over (`windows.csv`, worst top):

| window | 11 kHz: share | furthest, kHz | 16 kHz: share | furthest, kHz |
|---|---:|---:|---:|---:|
| 50 ms | up to 39% | 1.7 | up to 30% | 0.7 |
| 100 ms | 36% | 1.0 | 21% | 0.4 |
| 200 ms | 35% | 0.65 | 11% | 0.26 |
| 500 ms | 23% | 0.31 | 4% | 0.08 |
| 1 s | 21% | 0.18 | 0 | 0 |

The large shares are the 3000 Hz top, whose row sits right at the cap; its average is under.

### What holding it would cost

The highest drive with every 50 ms window inside the cap, guard included, against today's rule (`allowance.csv`). The widest of a sample (8 bursts of 16 payload symbols), so a longer sample would be as strict or stricter.

| cap | tops | today | every opening window | every window |
|---|---|---:|---:|---:|
| 11 kHz | 3000 to 1250 Hz | +2 | +1 | 0 |
| 11 kHz | 1000 Hz | +2 | +1 | not usable |
| 16 kHz | 8000 to 3500 Hz | +3 | +2 | +2 |
| 16 kHz | 3000 to 1750 Hz | +9 | +7 or +8 | +7 or +8 |
| 16 kHz | 1500 to 1000 Hz | +9 | +9 | +9 |

Narrowing the top is no way round it: at one drive the rows from 3000 down to 1000 Hz differ by about 1 kHz, and the narrower tops scatter more. At 4 kHz of deviation the cost is 1 dB or nothing. At 8 kHz it is far larger (most tops lose 3 dB or more, or are not usable), on top of #164.

The opening-window column used today's training; a new first symbol improves the first window only.

## Running it again

The change: `SM_TRAINING_LAB=1` with `TrainingSearchLab` (the search, `SM_TRAINING_COUNTS` for the openings' lengths), and `SM_TRAINING_OLD` and `SM_PROBE_FILE` with `TrainingPropertiesLab`. Reach and false detections: `SM_TRAINING_REACH=1` with `TrainingReachLab`, on main and on main plus the new table (`SM_PATHS=wall SM_EARLY=16 SM_FIRST_LEVEL=-6 SM_LAST_LEVEL=30 SM_TRIALS=200` for the wall). The investigation:

`SM_ONSET_LAB=1 SM_ONSET_LAB_DIR=<dir> M0LTE.OfdmFm.Tests -class "M0LTE.OfdmFm.Tests.CapOnsetLabTests"`, about half an hour on six cores. The data is in [`onset-165/`](onset-165/).
