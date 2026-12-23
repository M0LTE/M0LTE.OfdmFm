# Why the first 50 ms of a burst reads wide (#165)

Lab findings, 23 December 2026. FM model only, no radio, no library change. Figures are kHz without the guard at 5.85 kHz of peak deviation unless said otherwise; a "window" is the cap meter's, one Hann window over the stretch named.

## In short

- **The first 50 ms is wide on the narrow openings because of one particular training symbol.** Another choice removes it at no cost in drive, with detection unchanged.
- **It is not a start transient.** Ramps of 2, 5 and 10 ms change nothing.
- **The start is not the only short stretch over the cap.** Any 50 ms of payload can read over the row: by up to 0.9 kHz on the widest tops and 2.6 kHz on the narrowest. The rows were measured over whole bursts (66 symbols and up, about 3 s), so this was never inside them.
- **Holding every 50 ms inside the cap costs 1 to 2 dB of drive** at both usual caps, on most tops, and fewer tones do not buy it back.

Recommendation: change the first training symbol now, while the on-air format is open; keep the cap defined over the whole burst and the whole opening; state in the documentation that 50 ms slices scatter above it (up to 1.7 kHz at an 11 kHz cap with the guard allowed for, 0.3 over half a second). That is Tom's call: his preference is that the cap holds at all times unless that is a large cost, and 2 dB on every burst at 11 kHz is the cost.

## The cause

Three openings, seven tops, drives 0, +3, +6 (`onset-165/causes.csv`).

| candidate cause | test | result |
|---|---|---|
| step from silence into the first symbol | windows straddling the start; fade-ins | straddling windows read at most 0.42 over the first window; fade-ins change nothing |
| the estimator reads wide on 50 ms | mean of 50 ms windows of a steady payload against the long average | the mean is unbiased (within 0.3); single windows scatter |
| scatter of a random signal | widest 50 ms window of the payload | 0.7 to 2.8 over the long average |
| this training symbol | 200 other random symbols of the same size in its place | on the 3 and 1.5 kHz openings ours is wider than 78 to 98 per cent of them, 0.2 to 1.15 over the median one. On the full opening it is ordinary |
| clipping | first symbol's level and crest against the body | same level (within 0.1 dB); not the cause |

## The radio figures

| top, drive | whole: radio less model | first 50 ms: radio less model |
|---|---:|---:|
| 2 kHz, 0 / +3 / +6 | 0.75 / 0.75 / 0.90 | 1.29 / 1.15 / 0.80 |
| 4, 5 and 1.5 kHz | 0.39 to 0.77 | 0.49 to 0.90 |

The radio reads wider than the model everywhere, which the 0.7 kHz guard is for. On the 2 kHz band at 0 and +3 the first 50 ms is about 0.4 to 0.5 further over than the whole burst. There is no sign of a large key-up transient, and the lab cannot rule out a small one. The 0.63 kHz over the guarded row in #165 is the training symbol in the model plus the radio's offset at the start. With another first symbol the model's figure there falls by 1.1 to 1.6 kHz, which would put the radio's under the guarded row if it follows the model.

## Remedies at the source

**Ramps** (`remedies.csv`, `detection.csv`; every top, drives 0 to +9, three deviations). A fade-in ahead of the burst, over the first symbol's cyclic continuation, leaves the burst itself untouched: the first window cannot change, the windows across the start do not, and detection and header reading are identical over 400 noise seeds a level. A fade-in over the burst's own first 2, 5 or 10 ms moves the figure by 0.03 at most and costs detection: at the noise level where the full opening is found 248 times in 400, it is found 194, 142 and 48. Neither is worth doing.

**Another first training symbol** (`training.csv`, `training-detection.csv`). The best of 1500 random draws, judged on all three openings at drives 0, +3 and +6:

| first 50 ms over the cap's figure, worst of drives 0, 2, 3, 6, 9 | 8000 to 3500 Hz | 3000 to 1750 Hz | 1500 to 1000 Hz |
|---|---:|---:|---:|
| today | -0.20 | +0.59 | +0.93 |
| candidate | -0.20 | -0.21 | -0.11 |

The finder's own statistic and threshold, each symbol against its own training, on the same 400 noise seeds: found about as often on all three openings (within a few of 400, either way). It is an on-air change (row 0 of the training table) and would need the finder's and header reader's vectors regenerated. Not done here: header reading with the new symbol (the reader uses the library's table), and its crest after clipping. It fixes the first 50 ms only. Training symbols 2 to 6 are also fixed and could be chosen the same way; the header symbols are data and scatter like payload.

## Short windows everywhere

Share of payload time over the cap at the drive the cap permits today, the 1.05 kHz guard taken as used up by the radio, and the furthest over (`windows.csv`, worst top):

| window | 11 kHz: share | furthest, kHz | 16 kHz: share | furthest, kHz |
|---|---:|---:|---:|---:|
| 50 ms | up to 39% | 1.7 | up to 30% | 0.7 |
| 100 ms | 36% | 1.0 | 21% | 0.4 |
| 200 ms | 35% | 0.65 | 11% | 0.26 |
| 500 ms | 23% | 0.31 | 4% | 0.08 |
| 1 s | 21% | 0.18 | 0 | 0 |

The large shares are the 3000 Hz top, whose row sits right at the cap; its average is under.

## What holding it would cost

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

`SM_ONSET_LAB=1 SM_ONSET_LAB_DIR=<dir> M0LTE.OfdmFm.Tests -class "M0LTE.OfdmFm.Tests.CapOnsetLabTests"`, about half an hour on six cores. The data is in [`onset-165/`](onset-165/).
