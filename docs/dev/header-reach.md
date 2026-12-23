# What an opening must carry for its header to be read

Measured 23 December 2026 for M0LTE.OfdmFm#158 ("the header must hold too"), with `HeaderReachProbe` in the test project.

## Why

A burst whose header is not read is not heard at all: no report names it and no margin moves. So a format is recommended only if its opening, by the estimate of the path, carries the header with 3 dB in hand. "Carries" is a sum: the two-bit row of the bits table at each of the opening's tones (the header is sent two bits a tone), over the opening's tones, times its header symbols. This page is where the figure each opening is held to comes from.

## How it was measured

- The real `HeaderReader`, given the burst's true start, reading a report (an opening and a header, no payload) with random fields. A read counts when the fields come back exactly.
- Each opening at 0, 3 and 6 dB of drive, which is every drive a format has. The peak limit takes 0.4 to 0.6 dB from an opening at 6 dB; that is inside the figures, as it is on the air.
- Two shapes of noise: white, and noise that rises with frequency as the simulator's FM noise does. In both the noise power in each tone's bin is known exactly, so the signal to noise ratio on a tone is not estimated.
- The ratio on a tone is taken as the recommender takes it: what a tone of a full-band burst at full drive would have in that noise, times the opening's lift (its power on fewer tones, and its drive).
- 2000 reads at each noise level, levels a quarter of a decibel apart. Near nine in ten the read rate climbs about 20 points a decibel, so 2000 reads place the nine-in-ten point within about 0.05 dB.
- The header is 51 bits. The next header is 55 bits through the same code; the header code is fixed at 51 in this library, so the 55-bit column is the 51-bit point moved by the rate, 10 log10(55/51) = 0.33 dB, not a measurement. When the header last grew the cost measured was 0.2 to 0.3 dB, so this should be on the safe side. It wants measuring once the 55-bit header exists.

## Result

The sum at the noise level where nine headers in ten are read:

| Noise | Opening | Drive | Tones | Header symbols | Sum at 51 bits | Sum at 55 bits, by rate | Mean tone at that point |
|---|---|---|---|---|---|---|---|
| white | full band | 0 dB | 333 | 1 | 167.9 | 175.1 | -3.89 dB |
| white | full band | 3 dB | 333 | 1 | 169.7 | 177.0 | -3.80 dB |
| white | full band | 6 dB | 333 | 1 | 177.0 | 184.3 | -3.47 dB |
| white | up to 3 kHz | 0 dB | 120 | 2 | 111.0 | 118.6 | -4.36 dB |
| white | up to 3 kHz | 3 dB | 120 | 2 | 111.6 | 119.1 | -4.33 dB |
| white | up to 3 kHz | 6 dB | 120 | 2 | 119.5 | 124.7 | -3.98 dB |
| white | up to 1.5 kHz | 0 dB | 56 | 3 | 92.2 | 97.4 | -3.21 dB |
| white | up to 1.5 kHz | 3 dB | 56 | 3 | 92.6 | 98.1 | -3.18 dB |
| white | up to 1.5 kHz | 6 dB | 56 | 3 | 97.0 | 104.8 | -2.90 dB |
| rising | full band | 0 dB | 333 | 1 | 117.8 | 122.8 | -8.82 dB |
| rising | full band | 3 dB | 333 | 1 | 118.9 | 124.0 | -8.75 dB |
| rising | full band | 6 dB | 333 | 1 | 124.5 | 129.8 | -8.39 dB |
| rising | up to 3 kHz | 0 dB | 120 | 2 | 107.6 | 113.0 | -6.31 dB |
| rising | up to 3 kHz | 3 dB | 120 | 2 | 107.7 | 113.1 | -6.30 dB |
| rising | up to 3 kHz | 6 dB | 120 | 2 | 113.3 | 118.9 | -5.96 dB |
| rising | up to 1.5 kHz | 0 dB | 56 | 3 | 100.9 | 106.3 | -3.69 dB |
| rising | up to 1.5 kHz | 3 dB | 56 | 3 | 101.1 | 106.5 | -3.68 dB |
| rising | up to 1.5 kHz | 6 dB | 56 | 3 | 107.3 | 112.8 | -3.30 dB |

## What the recommender uses

The largest figure for each opening, rounded up: **177** for the full band, **120** up to 3 kHz, **108** up to 1.5 kHz (51 bits). By rate, 55 bits needs 185, 125 and 113.

## What this shows about the sum

The sum is not the same in every shape of noise. For the full-band opening it is 168 to 177 in white noise and 118 to 125 in rising noise: with the low tones strong, the reader's channel and timing estimates are good and it reads the header on less. Using the largest figure means a full-band opening on a path whose noise rises steeply is held to about 3 dB more than it needs, on top of the 3 dB in hand. The two narrower openings differ much less between the shapes, by 4 to 10 in the sum. The cost shows only at weak signal, where a full-band format would give way to a 3 kHz one a little early; the eight-seed runs in the pull request are where to see whether that matters.

The figure is for the header reader alone, with the start known. Finding the burst is a separate step with its own limit, which this does not measure.

## To repeat it

```
SM_HEADER_REACH=1 SM_HEADER_TRIALS=2000 SM_HEADER_THREADS=8 tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests -class M0LTE.OfdmFm.Tests.HeaderReachProbe
```

Lines beginning HEADERREACH are the table above; HEADERPOINT lines are every point of every curve.
