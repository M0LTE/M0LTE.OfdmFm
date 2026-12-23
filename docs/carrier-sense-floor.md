# The hiss floor of the carrier sense, case by case

The figures behind [docs/station-design.md](station-design.md), "The floor follows the receiver" (M0LTE.OfdmFm#169, 23 December 2026). `CarrierSenseFloorBench` plays one station a scripted receiver and compares what the carrier sense did with the script. Seeds 1 to 8 for every case; the figures are means over the seeds unless they say otherwise. "a -> b" is main (4d5fe1f) then this change; one figure means both are the same.

- **No floor**: the share of the time the receiver was giving hiss in which the sense was not trusted.
- **Floor error**: the floor less the level the hiss truly reads.
- **Settles**: how long after the last level step the floor came within 1 dB of the truth and stayed there, slowest seed.
- **Busy with nothing on**: how often the channel read busy with no carrier, and the longest such spell.
- **Clear under a deep carrier**: how often it read clear with a carrier on that quiets by 20 dB or more, which is what the sense is for.
- **Wait**: how long a datagram waited to go. No other station answers in these scripts, so waits near 60 s are the station's own back-off and are in the plain hiss case too.
- **Nothing sent**: the same script with the station only listening.

Every seed is in `tools/carrier-sense-169/main.txt.gz` and `branch.txt.gz`. To run it: `SM_FLOOR_BENCH=1` with `-class M0LTE.OfdmFm.Tests.CarrierSenseFloorBench`; `SM_FLOOR_CASES` picks cases by part of their name.

| Case | No floor % | Floor error dB, median | Settles s (slowest seed) | Busy with nothing on % (longest s) | Clear under a deep carrier % (worst seed) | Wait s, median / longest | Transmissions over a deep carrier / all |
|---|---|---|---|---|---|---|---|
| hiss | 0.0 | 1.60 -> -0.10 | - | 1.1 (0.1) | - (-) | 8.07 / 60.55 | 0 / 184 |
| hiss, nothing sent, 10 min | 0.0 | 2.09 -> -0.10 | - | 0.1 (0.1) | - (-) | - / - | 0 / 0 |
| level steps -3 dB at 60 s | 0.0 | 4.19 -> -0.10 | never -> 6.6 | 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 152 |
| level steps -6 dB at 60 s | 55.1 -> 0.0 | 7.19 -> -0.10 | never -> 6.6 | 1.1 (0.1) -> 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 128 -> 0 / 152 |
| level steps -12 dB at 60 s | 55.1 -> 0.0 | 13.19 -> -0.10 | never -> 6.8 | 1.1 (0.1) -> 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 128 -> 0 / 152 |
| level steps +3 dB at 60 s | 0.0 | 0.95 -> -0.10 | never -> 3.5 | 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 152 |
| level steps +6 dB at 60 s | 0.0 | 0.89 -> -0.10 | never -> 3.5 | 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 152 |
| level steps +12 dB at 60 s | 0.0 | -10.81 -> -0.10 | never -> 3.6 | 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 152 |
| level steps -18 dB at 60 s | 50.0 -> 46.2 | 19.19 -> 17.88 | never | 29.3 (60.0) -> 22.1 (60.0) | - (-) | 12.01 / 68.58 -> 15.57 / 120.96 | 0 / 154 -> 0 / 147 |
| level steps -24 dB at 60 s | 50.1 | 25.19 -> 23.88 | never | 29.3 (60.0) | - (-) | 11.70 / 67.97 | 0 / 155 |
| level down 3 dB every 4 s, four times, from 60 s | 55.1 -> 0.0 | 13.19 -> -0.09 | never -> 6.6 | 1.1 (0.1) -> 1.3 (0.1) | - (-) | 9.72 / 60.55 | 0 / 128 -> 0 / 152 |
| level steps -6 dB at 60 s while sending every 3 s | 56.9 -> 0.0 | 7.15 -> -0.10 | never -> 6.6 | 1.6 (0.1) -> 1.7 (0.1) | - (-) | 8.74 / 59.36 -> 9.26 / 60.50 | 0 / 194 -> 0 / 209 |
| a send at once, carrier until 4 s | 50.0 -> 0.0 | 1.18 -> -0.10 | - | 0.6 (0.1) | - (-) | 7.00 / 29.55 | 0 / 56 |
| a send at once, carrier until 4 s, nothing sent | 0.0 | 1.26 -> -0.10 | - | 0.1 (0.1) | - (-) | - / - | 0 / 0 |
| audio dropped at 1 s | 100.0 -> 0.0 | - -> -0.10 | - | 0.7 (0.1) | - (-) | 6.27 / 32.24 | 0 / 56 |
| squelch closed, a send at once, squelch opens at 20 s | 100.0 -> 4.2 | - -> -0.10 | - | 1.4 (6.5) | - (-) | 9.33 / 32.30 | 0 / 56 |
| bare carrier 3 s on, 3 s off, 40 dB | 4.7 -> 0.0 | 1.30 -> -0.10 | - | 1.4 (0.1) -> 1.3 (0.1) | 10.0 (15.9) -> 0.1 (0.1) | 8.68 / 62.91 -> 9.53 / 62.91 | 15 / 145 -> 0 / 135 |
| bare carrier 3 s on, 3 s off, 40 dB, nothing sent | 0.0 | 1.34 -> -0.10 | - | 0.1 (0.1) | 0.0 (0.0) -> 0.1 (0.1) | - / - | 0 / 0 |
| busy for 2 min (AFSK, 4 s on, 0.4 s off), then hiss | 38.4 -> 0.0 | 0.87 -> -0.08 | - | 2.2 (0.2) -> 2.3 (0.2) | 58.8 (81.2) -> 0.3 (0.3) | 10.06 / 62.13 -> 9.64 / 58.83 | 18 / 182 -> 0 / 178 |
| busy for 2 min (AFSK, 4 s on, 0.4 s off), then hiss, nothing sent | 0.0 | 0.91 -> -0.09 | - | 0.4 (0.2) -> 0.6 (0.2) | 0.2 (0.2) -> 0.2 (0.3) | - / - | 0 / 0 |
| busy for 2 min (AFSK), level -6 dB at 80 s, then hiss | 90.1 -> 0.0 | 6.83 -> -0.06 | never -> 66.7 | 2.0 (0.2) -> 2.2 (0.2) | 80.5 (92.7) -> 0.2 (0.2) | 9.86 / 62.13 -> 9.67 / 62.64 | 19 / 170 -> 0 / 178 |
| busy for 2 min (AFSK), level -6 dB at 80 s, then hiss, nothing sent | 0.0 | 6.87 -> -0.08 | never -> 66.3 | 0.4 (0.2) -> 0.5 (0.2) | 0.1 (0.1) | - / - | 0 / 0 |
| weak bare carrier, 10 dB, 3 s spells | 9.4 | 1.31 -> -0.02 | - | 1.2 (0.1) | - (-) | 7.10 / 60.55 | 0 / 185 |
| weak bare carrier, 10 dB, 3 s spells, nothing sent | 0.0 | 1.34 -> -0.02 | - | 0.1 (0.1) | - (-) | - / - | 0 / 0 |
| weak bare carrier, 12 dB for 20 s, then a 28 dB carrier 2 s later | 22.7 -> 3.6 | 1.33 -> -0.14 | - | 1.5 (0.1) -> 1.4 (0.1) | 21.4 (44.2) -> 0.1 (0.2) | 9.14 / 67.14 -> 8.73 / 67.14 | 4 / 176 -> 0 / 167 |
| weak bare carrier, 12 dB for 20 s, then a 28 dB carrier 2 s later, nothing sent | 0.0 | 1.36 -> -0.12 | - | 0.1 (0.1) | 0.0 (0.1) -> 0.1 (0.2) | - / - | 0 / 0 |
| weak bare carrier, 12 dB for 20 s, deepening at once to 28 dB for 5 s | 31.1 -> 0.6 | 1.34 -> -0.15 | - | 1.3 (0.1) -> 1.6 (0.1) | 98.6 (98.8) -> 0.0 (0.1) | 8.28 / 60.55 -> 11.19 / 66.23 | 16 / 184 -> 0 / 168 |
| weak bare carrier, 12 dB for 20 s, deepening at once to 28 dB for 5 s, nothing sent | 0.0 | 1.36 -> -0.14 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| bare carrier comes up at 0.25 dB/s to 40 dB, 20 s at full depth | 69.8 -> 10.4 | 0.90 -> -11.84 | - | 1.3 (0.1) -> 1.8 (0.1) | 98.5 (98.7) -> 28.4 (33.2) | 7.98 / 60.55 -> 11.26 / 94.52 | 100 / 172 -> 71 / 156 |
| bare carrier comes up at 0.25 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 -> 11.6 | 0.95 -> -11.75 | - | 0.1 (0.1) -> 0.8 (2.4) | 48.8 (49.6) -> 39.3 (42.4) | - / - | 0 / 0 |
| bare carrier comes up at 0.5 dB/s to 40 dB, 20 s at full depth | 39.5 -> 10.7 | 0.89 -> -0.15 | - | 1.8 (0.1) -> 1.6 (0.1) | 99.8 (99.8) -> 0.9 (2.6) | 8.07 / 60.55 -> 14.61 / 77.51 | 8 / 184 -> 7 / 163 |
| bare carrier comes up at 0.5 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 -> 2.7 | 0.93 -> -0.15 | - | 0.1 (0.1) | 6.6 (8.2) -> 1.8 (3.6) | - / - | 0 / 0 |
| bare carrier comes up at 1 dB/s to 40 dB, 20 s at full depth | 26.5 -> 4.9 | 1.21 -> -0.24 | - | 1.9 (0.1) -> 2.1 (0.1) | 49.1 (49.1) -> 0.0 (0.0) | 12.88 / 95.56 -> 12.72 / 61.94 | 16 / 168 -> 0 / 168 |
| bare carrier comes up at 1 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 | 1.24 -> -0.30 | - | 0.1 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| bare carrier comes up at 2 dB/s to 40 dB, 20 s at full depth | 31.9 -> 5.8 | 1.20 -> -0.13 | - | 1.8 (0.1) -> 1.4 (0.1) | 65.5 (65.7) -> 0.0 (0.0) | 8.07 / 60.55 -> 11.95 / 61.90 | 28 / 184 -> 0 / 148 |
| bare carrier comes up at 2 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 | 1.24 -> -0.16 | - | 0.1 (0.1) | 0.0 (0.0) -> 0.0 (0.1) | - / - | 0 / 0 |
| bare carrier comes up at 5 dB/s to 40 dB, 20 s at full depth | 0.0 | 1.28 -> -0.12 | - | 1.8 (0.1) | 0.0 (0.0) -> 0.1 (0.2) | 13.53 / 60.07 | 0 / 144 -> 0 / 145 |
| bare carrier comes up at 5 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 | 1.32 -> -0.12 | - | 0.1 (0.1) | 0.0 (0.0) -> 0.1 (0.2) | - / - | 0 / 0 |
| bare carrier comes up at 20 dB/s to 40 dB, 20 s at full depth | 2.2 -> 0.0 | 1.36 -> -0.10 | - | 1.5 (0.1) | 5.8 (23.3) -> 0.1 (0.2) | 11.70 / 61.22 -> 11.83 / 61.22 | 7 / 150 -> 0 / 144 |
| bare carrier comes up at 20 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 | 1.40 -> -0.11 | - | 0.1 (0.1) | 0.0 (0.0) -> 0.1 (0.2) | - / - | 0 / 0 |
| bare carrier for good from 60 s, 40 dB | 50.0 | 1.19 -> -0.12 | - | 1.2 (0.1) | 63.6 (63.9) | 11.58 / 67.97 | 108 / 156 |
| bare carrier for good from 60 s, 40 dB, nothing sent | 0.0 -> 53.3 | 1.23 -> -0.12 | - | 0.0 (0.1) | 66.7 (66.7) | - / - | 0 / 0 |
| hot receiver (+15 dB), carrier 25 dB for 100 s from 30 s, then hiss | 19.2 -> 2.3 | 0.87 -> -0.10 | - | 1.7 (0.1) | 35.6 (35.6) | 16.38 / 66.56 | 16 / 152 |
| hot receiver (+15 dB), carrier 25 dB for 100 s from 30 s, then hiss, nothing sent | 0.0 -> 2.2 | 0.92 -> -0.10 | - | 0.1 (0.1) | 36.3 (36.4) | - / - | 0 / 0 |
| 1750 Hz bursts, 0.7 s every 6 s | 1.1 -> 0.0 | 1.55 -> -0.10 | - | 1.2 (0.1) -> 1.4 (0.1) | 9.5 (11.5) -> 0.3 (0.6) | 8.49 / 61.63 -> 8.50 / 61.64 | 0 / 188 -> 0 / 183 |
| 1750 Hz bursts, 0.7 s every 6 s, nothing sent | 0.0 | 1.57 -> -0.10 | - | 0.1 (0.1) -> 0.3 (0.1) | 0.0 (0.1) -> 0.2 (0.4) | - / - | 0 / 0 |
| CTCSS 88.5 Hz carriers, 6 s on, 6 s off | 4.7 -> 0.0 | 1.30 -> -0.10 | - | 1.9 (4.1) -> 1.8 (4.1) | 10.5 (22.5) -> 0.0 (0.1) | 9.27 / 63.95 -> 8.97 / 63.95 | 23 / 151 -> 0 / 123 |
| CTCSS 88.5 Hz carriers, 6 s on, 6 s off, nothing sent | 0.0 | 1.33 -> -0.10 | - | 0.5 (4.1) | 0.0 (0.0) | - / - | 0 / 0 |
| CTCSS 250.3 Hz on a weak carrier (12 dB), 20 s on, 10 s off | 33.8 | 1.14 -> -0.10 | - | 1.1 (0.1) | - (-) | 7.41 / 60.91 | 0 / 175 |
| CTCSS 250.3 Hz on a weak carrier (12 dB), 20 s on, 10 s off, nothing sent | 0.0 | 1.16 -> -0.11 | - | 0.0 (0.1) | - (-) | - / - | 0 / 0 |
| hum 50 to 450 Hz on the hiss, bare carriers 3 s on, 9 s off | 3.2 -> 0.0 | 1.46 -> -0.10 | - | 1.2 (0.1) | 12.9 (29.8) -> 0.1 (0.1) | 9.13 / 63.58 -> 9.01 / 63.58 | 5 / 164 -> 0 / 162 |
| hum 50 to 450 Hz on the hiss, bare carriers 3 s on, 9 s off, nothing sent | 0.0 | 1.49 -> -0.10 | - | 0.0 (0.1) | 0.0 (0.0) -> 0.1 (0.1) | - / - | 0 / 0 |
| AFSK 1200 packets, 1.5 s on, 5 s off | 2.9 -> 0.0 | 1.48 -> -0.10 | - | 3.3 (0.3) -> 3.4 (0.3) | 7.2 (10.1) -> 0.8 (0.9) | 8.02 / 59.25 -> 8.16 / 59.25 | 0 / 179 -> 0 / 184 |
| AFSK 1200 packets, 1.5 s on, 5 s off, nothing sent | 0.0 | 1.50 -> -0.10 | - | 2.1 (0.3) | 0.4 (0.5) -> 0.7 (0.7) | - / - | 0 / 0 |
| 9600 packets, 1 s on, 5 s off | 2.1 | 1.52 -> -0.06 | - | 2.2 (0.2) | 72.6 (75.4) | 8.14 / 60.55 | 29 / 189 |
| 9600 packets, 1 s on, 5 s off, nothing sent | 0.0 | 1.54 -> -0.07 | - | 1.2 (0.2) | 72.7 (75.3) | - / - | 0 / 0 |
| voice, 6 s on, 6 s off | 7.8 -> 0.0 | 1.87 -> -0.08 | - | 2.4 (0.4) -> 2.3 (0.4) | 18.6 (21.6) -> 8.3 (11.7) | 9.13 / 67.83 -> 9.44 / 67.84 | 52 / 163 -> 33 / 131 |
| voice, 6 s on, 6 s off, nothing sent | 0.0 | 1.90 -> -0.08 | - | 1.3 (0.4) | 8.3 (11.8) -> 8.6 (12.1) | - / - | 0 / 0 |
| Morse 800 Hz, 8 s on, 8 s off | 5.8 -> 0.0 | 1.28 -> -0.11 | - | 1.4 (0.2) -> 1.3 (0.2) | 11.4 (20.8) -> 0.0 (0.1) | 9.70 / 66.21 -> 10.53 / 66.21 | 24 / 153 -> 0 / 122 |
| Morse 800 Hz, 8 s on, 8 s off, nothing sent | 0.0 | 1.32 -> -0.11 | - | 0.1 (0.2) | 0.0 (0.0) | - / - | 0 / 0 |
| squelched receiver: digital silence, AFSK packets with squelch tails | - | - | - | 3.3 (0.3) | 48.0 (50.5) | 7.49 / 60.94 | 40 / 173 |
| squelched receiver: digital silence, AFSK packets with squelch tails, nothing sent | - | - | - | 2.5 (0.3) | 47.4 (49.7) | - / - | 0 / 0 |
| squelch closes at 60 s (hiss, then digital silence), AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 19.5 (6.4) -> 3.6 (0.3) | 32.2 (34.7) -> 0.2 (0.3) | 8.40 / 62.85 -> 9.51 / 59.25 | 24 / 165 -> 0 / 163 |
| squelch closes at 60 s (hiss, then digital silence), AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 79.2 (6.4) -> 2.5 (0.3) | 0.1 (0.1) | - / - | 0 / 0 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 19.5 (6.4) -> 80.5 (6.4) | 32.2 (34.7) -> 0.1 (0.2) | 8.40 / 62.85 -> 8.64 / 62.86 | 24 / 165 -> 0 / 56 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 79.2 (6.4) -> 79.3 (6.4) | 0.1 (0.1) | - / - | 0 / 0 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), nothing on | 0.0 | 0.97 -> -0.10 | - | 29.3 (60.0) | - (-) | 11.70 / 67.97 | 0 / 156 |
| squelch opens at 60 s (digital silence, then hiss), AFSK packets | 100.0 -> 7.4 | - -> -0.10 | - | 3.1 (1.0) -> 3.4 (1.0) | 51.3 (53.9) -> 11.8 (12.7) | 8.42 / 61.17 -> 7.43 / 57.85 | 41 / 175 -> 12 / 178 |
| squelch opens at 60 s (digital silence, then hiss), AFSK packets, nothing sent | 6.5 | 1.51 -> -0.10 | - | 2.2 (1.0) -> 2.3 (1.0) | 11.6 (13.1) -> 11.9 (13.4) | - / - | 0 / 0 |
| hiss with 4 s of digital silence every 8 s | 1.4 -> 0.0 | 1.28 -> -0.10 | - | 48.1 (4.0) -> 1.1 (1.0) | - (-) | 8.98 / 63.21 -> 6.57 / 59.93 | 0 / 130 -> 0 / 180 |
| bare carriers back to back for 3 min, 10 s on, 0.06 s off | 75.6 -> 0.0 | 0.74 -> -0.09 | - | 1.2 (0.1) -> 4.2 (0.1) | 91.0 (99.0) -> 0.0 (0.1) | 8.82 / 68.31 -> 14.91 / 96.40 | 114 / 161 -> 18 / 138 |
| bare carriers back to back for 3 min, 10 s on, 0.06 s off, nothing sent | 0.0 | 0.78 -> -0.09 | - | 0.1 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |

## What to read in it

- **The level turned down or up by 3 to 12 dB** is followed in 7 s or less. Main never followed it.
- **A carrier already on when the station unkeys** is heard. Transmissions over a bare carrier in 3 s spells: 15 of 145 to none of 135, with the wait on plain hiss unchanged.
- **A squelch that closes to silence** is a clear channel, and a signal that opens it is heard.
- **A weak carrier that deepens to 28 dB** is heard from the moment it deepens: missed 98.6% of the time before, never now.
- **A carrier that comes up at 0.25 dB a second** is still missed about a third of the time (28% sending, 39% listening; main 98% and 49%). The floor can be led down at up to about 0.3 dB a second, because that slow a change is within what steady hiss may do in five seconds.
- **A level that falls by 18 dB or more** still holds the channel for up to 60 s once. The bench's hiss 18 dB down is below the lowest usable floor, so there is nothing to follow it to. The longest wait there went from 69 to 121 s, where the 60 s hold met a 60 s back-off.
- **Not changed by this work**: 9600 baud packets with no bare carrier in front (73% missed) and the 8% of loud speech that main also misses when only listening, whose own audio fills the band the hiss was in; and a carrier on for good, which is let go after 60 s.

## Two and three stations, and the soak

`CarrierSenseComparisonTests` (`SM_MASK_GATE=1`), seeds 1 to 8, with the carrier sense on. With it off every figure is the same on both sides.

| | main | this change |
|---|---|---|
| Two stations: delivered, overlapping | 16 of 16, 0 | 16 of 16, 0 |
| Three stations: delivered, first try | 144 of 144, 127 | 144 of 144, 122 |
| Three stations: collided bursts | 12 of 178 | 22 of 185 |
| Three stations: longest time to notice another's carrier | 232 ms | 11 ms |
| Soak: delivered, lost | 574, 47 | 579, 41 |
| Soak: collided bursts | 38 of 717 | 28 of 707 |

The rise in three-station collisions is seed 4 alone (2 to 12); the other seven seeds are the same on both sides. Seeds 9 to 40 of the same scenario, run to see whether it was chance: 48 of 683 collided on main and 48 of 680 now, first try 505 and 507 of 576.

## Closed squelch behind a noisy sound card: not settled

A closed squelch is recognised only as digital silence: every sample within 4e-5 of zero for 5 ms. A sound card's own noise may be above that line, and then a closed squelch still reads as a carrier.

What the repository's recordings say about the levels, all from one pair of radios and one kind of card, with the hiss at -21 dBFS:

| What | Whole audio, 100 ms | 10 to 16 kHz |
|---|---|---|
| Hiss, no carrier | -21 dBFS | -32 dBFS |
| The quietest audio under a carrier | -63 dBFS | -81 dBFS |
| The card's own noise, estimated from the quietest 19 to 23 kHz under a carrier | -90 dBFS or less | -96 dBFS or less |
| The silence line | -88 dBFS peak | |

So on that card a carrier and a closed squelch are about 27 dB apart at the bench's level and about 15 dB apart with the receive level 12 dB lower. But the card's noise there is an estimate: **there is no recording of a closed squelch through a sound card**, the card's peaks would be over the silence line, and a quieter receiver or a noisier card closes the gap. The bench's -86 dBFS case stands for such a card.

What that costs, with a squelch closing at 60 s and packets opening it: on main the station went blind after its own transmissions, so it still sent 165 times, 24 of them over a carrier. Now that it is not blind it holds between packets, because each packet's squelch tail starts the 60 s bound again: 56 transmissions, none over a carrier. With nothing on the channel both are the same: one hold of 60 s, then the floor is given up and the channel is clear. Squelched audio is not a supported arrangement (docs/design-goals.md).

The ways out:

1. **Leave it.** What is built. The cost is the case above, on an unsupported arrangement.
2. **Count the 60 s across quietings until steady hiss is read again.** Measured, not built: the noisy squelch sends 150 times instead of 56, but 25 of those are over a carrier, and a channel that really is busy pays for it. Carriers back to back for three minutes are missed 64% of the time (0% now), and packets with 0.4 s gaps 12.5% (0.3% now).
3. **A higher silence line, about -80 dBFS over 100 ms.** Not built: a quieter receiver, or a receive level set low, would have its carriers taken for a closed squelch, and nothing in the repository says how near other radios come.
4. **The shape of the noise.** A card's noise is flat to 24 kHz and a carrier's falls with frequency (by 15 dB from 10 kHz to 23 kHz in the recordings). Not built: it needs a recording of a closed squelch, and at a low receive level the top of the band is the card's noise under a carrier too.

A recording of each bench radio with its squelch closed, and with a carrier on, at two receive levels would decide between 3 and 4.
