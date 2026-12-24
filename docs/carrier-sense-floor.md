# The hiss floor of the carrier sense, case by case

The figures behind [docs/station-design.md](station-design.md), "The floor follows the receiver" (M0LTE.OfdmFm#169, 23 December 2026). `CarrierSenseFloorBench` plays one station a scripted receiver and compares what the carrier sense did with the script. Seeds 1 to 8 for every case; the figures are means over the seeds unless they say otherwise. "a -> b" is main then this change; one figure means both are the same.

- **No floor**: the share of the time the receiver was giving hiss in which the sense was not trusted.
- **Floor error**: the floor less the level the hiss truly reads.
- **Settles**: how long after the last level step the floor came within 1 dB of the truth and stayed there, slowest seed.
- **Busy with nothing on**: how often the channel read busy with no carrier, and the longest such spell.
- **Clear under a deep carrier**: how often it read clear with a carrier on that quiets by 20 dB or more, which is what the sense is for.
- **Wait**: how long a datagram waited to go. No other station answers in these scripts, so waits near 60 s are the station's own back-off and are in the plain hiss case too.
- **Nothing sent**: the same script with the station only listening.

Every seed is in `tools/carrier-sense-169/`: `main`, `branch`, `with-174` (the detector change merged) and `squelch-share` (the discriminator at the end of this page). To run it: `SM_FLOOR_BENCH=1` with `-class M0LTE.OfdmFm.Tests.CarrierSenseFloorBench`; `SM_FLOOR_CASES` picks cases by part of their name and `SM_FLOOR_PART` splits the set.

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
| bare carriers back to back for 3 min, 10 s on, 0.06 s off | 75.6 -> 0.0 | 0.74 -> -0.09 | - | 1.2 (0.1) -> 4.2 (0.1) | 91.0 (99.0) -> 0.0 (0.1) | 8.82 / 68.31 -> 14.91 / 96.40 | 114 / 161 -> 18 / 138 |
| bare carriers back to back for 3 min, 10 s on, 0.06 s off, nothing sent | 0.0 | 0.78 -> -0.09 | - | 0.1 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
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
| bare carrier comes up at 0.25 dB/s to 40 dB, 20 s at full depth | 69.8 -> 12.5 | 0.90 -> -10.52 | - | 1.3 (0.1) | 98.5 (98.7) -> 34.0 (36.7) | 7.98 / 60.55 -> 10.49 / 85.38 | 100 / 172 -> 83 / 156 |
| bare carrier comes up at 0.25 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 -> 12.3 | 0.95 -> -11.58 | - | 0.1 (0.1) -> 0.8 (2.4) | 48.8 (49.6) -> 40.3 (42.4) | - / - | 0 / 0 |
| bare carrier comes up at 0.5 dB/s to 40 dB, 20 s at full depth | 39.5 -> 8.6 | 0.89 -> -0.15 | - | 1.8 (0.1) -> 1.6 (0.1) | 99.8 (99.8) -> 0.9 (2.6) | 8.07 / 60.55 -> 14.61 / 77.51 | 8 / 184 -> 7 / 163 |
| bare carrier comes up at 0.5 dB/s to 40 dB, 20 s at full depth, nothing sent | 0.0 -> 0.9 | 0.93 -> -0.15 | - | 0.1 (0.1) | 6.6 (8.2) -> 1.8 (3.6) | - / - | 0 / 0 |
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
| squelch closes at 60 s (hiss, then digital silence), AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 19.5 (6.4) -> 3.6 (0.3) | 32.2 (34.7) -> 0.5 (0.6) | 8.40 / 62.85 -> 9.51 / 59.25 | 24 / 165 -> 0 / 163 |
| squelch closes at 60 s (hiss, then digital silence), AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 79.2 (6.4) -> 2.5 (0.3) | 0.1 (0.1) -> 0.4 (0.5) | - / - | 0 / 0 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 19.5 (6.4) -> 80.5 (6.4) | 32.2 (34.7) -> 0.1 (0.2) | 8.40 / 62.85 -> 8.64 / 62.86 | 24 / 165 -> 0 / 56 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 79.2 (6.4) -> 79.3 (6.4) | 0.1 (0.1) | - / - | 0 / 0 |
| squelch closes at 60 s onto a sound card's own noise (-86 dBFS), nothing on | 0.0 | 0.97 -> -0.10 | - | 29.3 (60.0) | - (-) | 11.70 / 67.97 | 0 / 156 |
| squelch opens at 60 s (digital silence, then hiss), AFSK packets | 100.0 -> 7.4 | - -> -0.10 | - | 3.1 (1.0) -> 3.4 (1.0) | 51.3 (53.9) -> 11.8 (12.7) | 8.42 / 61.17 -> 7.43 / 57.85 | 41 / 175 -> 12 / 178 |
| squelch opens at 60 s (digital silence, then hiss), AFSK packets, nothing sent | 6.5 | 1.51 -> -0.10 | - | 2.2 (1.0) -> 2.3 (1.0) | 11.6 (13.1) -> 11.9 (13.4) | - / - | 0 / 0 |
| hiss with 4 s of digital silence every 8 s | 1.4 -> 3.8 | 1.28 -> -0.10 | - | 48.1 (4.0) -> 1.2 (1.0) | - (-) | 8.98 / 63.21 -> 6.79 / 59.93 | 0 / 130 -> 0 / 186 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 30 s | 0.0 | 0.76 -> -0.10 | - | 12.3 (30.0) -> 1.7 (0.3) | 41.0 (45.9) -> 0.1 (0.3) | 9.65 / 122.89 -> 8.34 / 60.83 | 49 / 396 -> 0 / 449 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 30 s, nothing sent | 0.0 | 0.81 -> -0.10 | - | 96.9 (30.0) -> 0.5 (0.3) | 0.0 (0.0) -> 0.1 (0.3) | - / - | 0 / 0 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 70 s | 0.0 | 0.76 -> -0.10 | - | 12.8 (60.0) -> 1.2 (0.3) | 45.0 (51.0) -> 0.1 (0.3) | 10.79 / 62.25 -> 9.78 / 60.83 | 6 / 401 -> 0 / 414 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 70 s, nothing sent | 0.0 | 0.81 -> -0.10 | - | 11.1 (60.0) -> 0.2 (0.3) | 45.0 (51.0) -> 0.1 (0.3) | - / - | 0 / 0 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 120 s | 0.0 | 0.76 -> -0.10 | - | 12.3 (60.0) -> 1.1 (0.3) | 45.4 (49.3) -> 0.2 (0.5) | 10.81 / 62.25 -> 8.81 / 60.83 | 11 / 401 -> 0 / 451 |
| squelch shut at 30 s, AFSK packets of 4 s, one every 120 s, nothing sent | 0.0 | 0.81 -> -0.10 | - | 10.6 (60.0) -> 0.1 (0.3) | 45.3 (48.9) -> 0.2 (0.3) | - / - | 0 / 0 |
| bare carrier, overs of 90 s with 3 s gaps | 31.7 -> 27.4 | 0.86 -> -0.10 | - | 1.5 (0.1) | 34.6 (40.2) -> 29.0 (29.3) | 29.80 / 94.06 -> 31.33 / 94.06 | 188 / 224 -> 184 / 219 |
| bare carrier, overs of 90 s with 3 s gaps, nothing sent | 0.0 -> 31.8 | 0.90 -> -0.08 | - | 0.1 (0.1) | 32.0 (32.0) | - / - | 0 / 0 |
| bare carrier, overs of 90 s with 8 s gaps | 40.1 -> 27.3 | 0.97 -> -0.10 | - | 1.3 (0.1) | 45.3 (53.1) -> 30.2 (30.5) | 20.92 / 107.11 -> 24.80 / 98.68 | 238 / 295 -> 183 / 241 |
| bare carrier, overs of 90 s with 8 s gaps, nothing sent | 0.0 -> 31.6 | 1.01 -> -0.10 | - | 0.1 (0.1) | 33.3 (33.3) | - / - | 0 / 0 |
| AFSK carrier, overs of 90 s with 3 s gaps | 31.6 -> 27.3 | 0.86 -> -0.08 | - | 1.4 (0.1) | 33.7 (38.6) -> 28.9 (29.3) | 29.34 / 93.82 -> 31.33 / 93.82 | 192 / 226 -> 186 / 221 |
| AFSK carrier, overs of 90 s with 3 s gaps, nothing sent | 0.0 -> 31.8 | 0.90 -> -0.08 | - | 0.0 (0.1) | 31.9 (32.0) | - / - | 0 / 0 |
| weak carrier, 12 dB for 20 s, deepening to 20.5 dB for 20 s | 25.2 -> 2.8 | 1.13 -> -0.16 | - | 2.2 (0.1) -> 0.9 (0.1) | 49.1 (49.1) -> 0.2 (0.3) | 11.88 / 60.55 -> 17.40 / 61.94 | 8 / 132 -> 0 / 72 |
| weak carrier, 12 dB for 20 s, deepening to 20.5 dB for 20 s, nothing sent | 0.0 | 1.17 -> -0.17 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.1) -> 0.2 (0.3) | - / - | 0 / 0 |
| weak carrier, 12 dB for 20 s, deepening to 21 dB for 20 s | 25.2 -> 2.8 | 1.13 -> -0.16 | - | 2.2 (0.1) -> 0.9 (0.1) | 49.1 (49.1) -> 0.1 (0.1) | 11.88 / 60.55 -> 17.40 / 61.94 | 8 / 132 -> 0 / 72 |
| weak carrier, 12 dB for 20 s, deepening to 21 dB for 20 s, nothing sent | 0.0 | 1.17 -> -0.17 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.0) -> 0.1 (0.1) | - / - | 0 / 0 |
| weak carrier, 12 dB for 20 s, deepening to 24 dB for 20 s | 25.2 -> 2.8 | 1.13 -> -0.16 | - | 2.2 (0.1) -> 0.9 (0.1) | 49.1 (49.1) -> 0.0 (0.0) | 11.88 / 60.55 -> 17.40 / 61.94 | 8 / 132 -> 0 / 72 |
| weak carrier, 12 dB for 20 s, deepening to 24 dB for 20 s, nothing sent | 0.0 | 1.17 -> -0.17 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| weak carrier, 12 dB for 100 s, deepening to 28 dB for 20 s | 79.0 -> 2.0 | 1.04 -> -12.08 | - | 3.9 (0.1) -> 4.6 (0.1) | 99.0 (99.4) -> 0.0 (0.0) | 9.98 / 60.55 -> 12.93 / 67.32 | 29 / 270 -> 0 / 264 |
| weak carrier, 12 dB for 100 s, deepening to 28 dB for 20 s, nothing sent | 0.0 | 1.17 -> -12.08 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| weak carrier, 12 dB for 100 s, deepening to 40 dB for 5 s | 77.9 -> 2.4 | 1.06 -> -12.08 | - | 2.2 (0.1) -> 2.4 (0.1) | 99.8 (100.0) -> 0.0 (0.0) | 12.23 / 60.55 -> 11.80 / 60.55 | 0 / 211 -> 0 / 213 |
| weak carrier, 12 dB for 100 s, deepening to 40 dB for 5 s, nothing sent | 0.0 | 1.17 -> -12.08 | - | 0.1 (0.1) -> 0.2 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| level steps -12 dB at 40 s, then 9 dB carriers, 6 s on, 6 s off | 55.3 -> 0.0 | 13.00 -> -0.09 | never -> 7.8 | 24.7 (7.8) -> 1.3 (0.1) | - (-) | 17.56 / 73.85 -> 9.87 / 62.39 | 0 / 133 -> 0 / 129 |
| level steps -12 dB at 40 s, then 9 dB carriers, 6 s on, 6 s off, nothing sent | 0.0 | 13.04 -> -0.09 | never -> 6.5 | 22.5 (7.8) -> 0.1 (0.1) | - (-) | - / - | 0 / 0 |
| bare carrier 10 s on, 5 s off, 0.3 s of zeros in each second | 4.4 -> 1.2 | 1.04 -> -0.10 | - | 27.7 (0.3) -> 2.7 (0.3) | 6.0 (12.8) -> 0.5 (1.0) | 8.20 / 31.87 -> 9.66 / 65.10 | 5 / 56 -> 0 / 113 |
| bare carrier 10 s on, 5 s off, 0.3 s of zeros in each second, nothing sent | 0.0 | 1.08 -> -0.11 | - | 28.0 (0.3) -> 0.9 (0.3) | 0.0 (0.0) -> 0.4 (0.7) | - / - | 0 / 0 |
| AFSK carrier 10 s on, 5 s off, one 2 s stretch of zeros in each | 9.0 -> 0.0 | 1.14 -> -0.10 | - | 2.9 (0.2) -> 3.0 (0.2) | 9.7 (16.6) -> 0.1 (0.1) | 9.67 / 67.10 -> 9.69 / 67.11 | 34 / 140 -> 0 / 110 |
| AFSK carrier 10 s on, 5 s off, one 2 s stretch of zeros in each, nothing sent | 0.0 | 1.18 -> -0.09 | - | 1.4 (0.2) | 0.1 (0.1) | - / - | 0 / 0 |
| squelch closes at 60 s and gives no tail of hiss, AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 31.1 (6.5) -> 33.7 (2.0) | 26.8 (29.0) -> 0.5 (0.6) | 10.71 / 66.98 -> 7.64 / 64.32 | 20 / 157 -> 0 / 134 |
| squelch closes at 60 s and gives no tail of hiss, AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 28.4 (6.5) -> 31.4 (2.0) | 25.6 (29.3) -> 0.4 (0.5) | - / - | 0 / 0 |
| squelch closes at 60 s, sound card offset of two steps, AFSK packets | 3.7 -> 0.0 | 0.91 -> -0.09 | - | 19.5 (6.4) -> 3.6 (0.3) | 32.2 (34.7) -> 0.5 (0.6) | 8.40 / 62.85 -> 9.51 / 59.25 | 24 / 165 -> 0 / 163 |
| squelch closes at 60 s, sound card offset of two steps, AFSK packets, nothing sent | 0.0 | 0.96 -> -0.09 | - | 79.2 (6.4) -> 2.5 (0.3) | 0.1 (0.1) -> 0.4 (0.5) | - / - | 0 / 0 |
| level steps +6 dB during a 10 s carrier | 0.0 | 1.03 -> -0.11 | never -> 24.7 | 2.0 (2.0) -> 8.8 (15.6) | 0.0 (0.0) | 8.07 / 60.55 -> 8.41 / 60.69 | 0 / 184 |
| level steps +6 dB during a 10 s carrier, nothing sent | 0.0 | 1.06 -> -0.11 | never -> 23.4 | 0.9 (2.0) -> 7.1 (15.0) | 0.0 (0.0) | - / - | 0 / 0 |
| level up 22 dB for 8 s at 60 s and back | 0.0 -> 2.3 | 1.56 -> -0.08 | never -> 64.1 | 1.1 (0.1) -> 29.7 (60.0) | - (-) | 8.07 / 60.55 -> 13.88 / 75.98 | 0 / 184 -> 0 / 168 |
| a steady 12 kHz tone, 15 dB over the band's hiss, 60 to 90 s | 36.1 -> 0.0 | 14.34 -> -0.10 | - | 1.1 (0.1) | - (-) | 7.98 / 60.55 -> 8.07 / 60.55 | 0 / 172 -> 0 / 184 |
| a steady 12 kHz tone, 22 dB over the band's hiss, 60 to 90 s | 0.0 | 1.46 -> -0.10 | - | 1.1 (0.1) | - (-) | 8.07 / 60.55 | 0 / 184 |
| receiver 12 dB hot, level steps -18 dB at 60 s | 50.0 -> 0.0 | 19.19 -> -0.10 | never -> 6.6 | 29.3 (60.0) -> 1.1 (0.1) | - (-) | 12.01 / 68.58 -> 8.07 / 60.55 | 0 / 154 -> 0 / 184 |
| receiver 12 dB hot, level steps -22 dB at 60 s | 50.1 -> 2.3 | 23.19 -> -0.08 | never -> 64.1 | 29.3 (60.0) -> 29.7 (60.0) | - (-) | 11.70 / 67.97 -> 12.45 / 67.97 | 0 / 155 -> 0 / 168 |
| level up 20 dB at 40 s, then 22 dB carriers, 6 s on, 6 s off | 0.0 | -19.00 -> -0.10 | never -> 3.4 | 1.1 (0.1) | 98.8 (99.1) -> 0.2 (0.2) | 8.07 / 60.55 -> 9.55 / 61.16 | 65 / 184 -> 0 / 124 |
| level up 20 dB at 40 s, then 22 dB carriers, 6 s on, 6 s off, nothing sent | 0.0 | -18.95 -> -0.10 | never -> 3.4 | 0.1 (0.1) | 99.9 (100.0) -> 0.2 (0.2) | - / - | 0 / 0 |
| receiver 15 dB hot, started under a 22 dB carrier of 30 s, then 6 s on, 6 s off | 0.0 | -20.70 -> -0.11 | - | 1.0 (0.1) -> 1.2 (0.1) | 98.7 (99.0) -> 12.2 (12.9) | 8.07 / 60.55 -> 9.25 / 62.59 | 108 / 184 -> 32 / 132 |
| receiver 15 dB hot, started under a 22 dB carrier of 30 s, then 6 s on, 6 s off, nothing sent | 0.0 | -20.67 -> -0.11 | - | 0.1 (0.1) | 99.9 (100.0) -> 13.5 (14.1) | - / - | 0 / 0 |
| wide data shaped as the hiss is, carriers 8 s on, 8 s off, 0.2 s bare first | 0.1 -> 5.5 | 1.29 -> 4.24 | - | 1.4 (0.1) -> 1.1 (0.1) | 11.6 (17.6) -> 61.6 (96.3) | 9.30 / 66.21 -> 8.34 / 66.21 | 30 / 155 -> 64 / 167 |
| wide data shaped as the hiss is, carriers 8 s on, 8 s off, 0.2 s bare first, nothing sent | 0.0 | 1.33 -> -0.11 | - | 0.1 (0.1) | 0.0 (0.0) | - / - | 0 / 0 |
| receiver 12 dB hot, level steps -12 dB at 40 s and again at 200 s | 89.2 -> 1.5 | 13.04 -> -0.08 | never -> 64.5 | 1.1 (0.1) -> 20.0 (60.0) | - (-) | 7.05 / 60.55 -> 12.67 / 62.53 | 0 / 270 -> 0 / 272 |
| cold start in AFSK packets for 2 min, 1.5 s on, 0.5 s off | 100.0 -> 53.7 | - -> -0.10 | - | 1.5 (0.1) -> 1.6 (0.1) | 96.3 (98.5) | 7.74 / 60.55 -> 7.91 / 60.55 | 42 / 171 -> 42 / 184 |
| cold start in AFSK packets for 2 min, 1.5 s on, 0.5 s off, nothing sent | 49.2 | 1.25 -> -0.10 | - | 0.3 (0.1) | 96.8 (99.2) | - / - | 0 / 0 |

## What to read in it

- **The level turned down or up by 3 to 12 dB** is followed in 7 s or less, and 18 dB down too where the hiss is still loud enough to be a floor. Main never followed it.
- **A carrier already on when the station unkeys** is heard. Transmissions over a bare carrier in 3 s spells: 15 of 145 to none of 135, with the wait on plain hiss unchanged.
- **A squelch that closes to silence** is a clear channel, and a signal that opens it is heard, however long it was shut.
- **Overs longer than a minute**: the sense lets go at 60 s, so the last third of a 90 s over is missed, as on main, and the next over is heard after a 3 s gap.
- **A weak carrier that deepens within ten minutes** is heard from the moment it deepens, and does not flap at a depth between the two levels.
- **Zeros inside a carrier** do not clear the channel for two seconds. A longer stretch does, until the audio is back.
- **Data that fills the audio band as the hiss does** is held for as long as any burst lasts, if its carrier is bare for a moment first (what is left is below).
- **A carrier that quiets the band to a level the receiver was at before** is heard, on a level turned up 20 dB and on a hot receiver started under a carrier.
- **An old level back after the 60 s bound** is the floor again after a second.

## What is still missed, or held too long

- **One hold of up to 60 s** if the level goes up 22 dB for a moment and comes back, or is turned down twice by 12 dB within ten minutes (both new here), or falls by 18 dB or more (as on main). In the plain 18 dB case the bench's hiss ends up below the lowest usable floor, and the longest wait went from 69 to 121 s, where the hold met a 60 s back-off.
- **The level turned up under a carrier** holds the channel for fifteen seconds after the carrier goes (main two seconds). That is the price of holding data that looks like hiss.
- **Data shaped exactly as the hiss is, when the station sends:** 64 of 167 transmissions over it (main 30 of 155), and none missed while only listening. A station that unkeys into the middle of such a burst has not seen the bare carrier before it, reads the data as the receive level turned up after two seconds, and then misses the bursts that follow until the hiss is read again. It would take a slower rise of the floor to avoid, which costs every receiver whose level really goes up.
- **A hot receiver started under a carrier** misses that carrier, whose noise is all it has to go by, and hears the next.
- **A carrier that comes up at 0.25 dB a second** is missed 34% of the time sending and 40% listening (main 98% and 49%). The floor can be led down at up to about 0.3 dB a second, because that slow a change is within what steady hiss may do in five seconds.
- **A squelch that closes with no tail of hiss** holds the channel two seconds more after each carrier: busy with nothing on 34% of the time in that case (main 31%, in spells of up to 6.5 s). With a one second hold it is 18%, but a two second dropout in a carrier then clears the channel for its second half.
- **9600 baud packets with no bare carrier in front** (73% missed) and **speech** (8%), whose own audio fills the band the hiss was in; a receiver squelched from the start, which has no hiss to read (48%); and a station started on a busy channel, until its first clear seconds (96%). Main is the same or worse in all four.

## With the burst detector change (#174)

Every case was run again with that branch (96a06fb) merged, on this change as it was at 505bde4. The floor behaves the same: no case has more than 1.2 points more time without a floor, and settling is the same to 0.2 s. Busy with nothing on falls (AFSK packets 3.4% to 1.4%). Four cases get worse, because false candidates used to hold the channel by chance where the carrier sense hears nothing:

| Case | Missed, this change | Missed, with #174 |
|---|---|---|
| 9600 packets, 1 s on, 5 s off | 73% | 99% |
| Receiver squelched from the start, AFSK packets | 48% | 99% |
| Squelch opens at 60 s, AFSK packets (the first minute has no floor) | 12% | 23% |
| Speech, 6 s on, 6 s off | 8% | 11% |

So with both, a signal that is not this modem's and brings no quiet moment with it is not heard at all by a receiver that has no hiss to lose. A signal of this modem's own is still found by its bursts.

## Two and three stations, and the soak

`CarrierSenseComparisonTests` (`SM_MASK_GATE=1`), seeds 1 to 8, with the carrier sense on. With it off, main and this change are the same.

| | Main | This change | With #174 |
|---|---|---|---|
| Two stations: delivered, overlapping | 16 of 16, 0 | 16 of 16, 0 | 16 of 16, 0 |
| Three stations: delivered, first try | 144 of 144, 127 | 144 of 144, 122 | 144 of 144, 126 |
| Three stations: collided bursts | 12 | 22 | 16 |
| Three stations: longest time to notice another's carrier | 232 ms | 11 ms | 11 ms |
| Soak: delivered, lost | 574, 47 | 579, 41 | 585, 36 |
| Soak: collided bursts | 38 | 28 | 16 |

The rise in three-station collisions is seed 4 alone (2 to 12); the other seven seeds are the same on both sides. Seeds 9 to 40 of the same scenario, run to see whether it was chance: 48 of 683 collided on main and 48 of 680 on this change as first reviewed (a041696), first try 505 and 507 of 576.

## Closed squelch behind a noisy sound card: not settled

A closed squelch is recognised only as digital silence: samples within one 16-bit step of each other for 5 ms. A sound card's own noise may be above that line, and then a closed squelch still reads as a carrier.

What the repository's recordings say, all from one pair of radios and one kind of card, with the hiss at -21 dBFS:

| What | Whole audio, 100 ms | 10 to 16 kHz | The band's share of the whole audio, over 20 ms |
|---|---|---|---|
| Hiss, no carrier | -21 dBFS | -32 dBFS | -11 dB |
| The quietest audio under a carrier | -63 dBFS | -81 dBFS | -16.5 to -20 dB, highest 1% -14.5 dB |
| The same, 12 dB lower, with a card's noise at -86 dBFS added | -75 dBFS | | -14.5 to -17 dB, highest 1% -12.7 dB |
| A card's own noise, if it is flat | -90 dBFS or less, estimated | -96 dBFS or less, estimated | -6 dB, highest 1% -5.5 dB |

**There is no recording of a closed squelch through a sound card**, so the last row is an estimate. The bench's -86 dBFS case stands for such a card.

What it costs, with a squelch closing at 60 s and packets opening it: on main the station went blind after its own transmissions, so it still sent 165 times, 24 of them over a carrier. Now that it is not blind it holds between packets, because each packet's squelch tail starts the 60 s bound again: 56 transmissions, none over a carrier. With nothing on the channel both are the same: one hold of 60 s, then the floor is given up and the channel is clear. Squelched audio is not a supported arrangement (docs/design-goals.md).

**A discriminator, measured and not built.** Take the band's share of the whole audio over 20 ms, while the band is quiet, and call it a closed squelch above a line:

| Line | Noisy card, packets: transmissions, busy with nothing on | Noisy card, nothing on: busy | Bare carrier 3 s on, 3 s off: missed | Carriers back to back: missed |
|---|---|---|---|---|
| None (as built) | 56, 81% | 29% | 0.1% | 0.0% |
| -7 dB | 131, 41% | 2.4% | 0.1% | 0.0% |
| -9 dB | 137, 41% | 2.1% | 21% | 73% |
| -12 dB | 133, 40% | 2.1% | 24% | 77% |

By the recordings any line from -12 to -7 dB would do. The bench says otherwise: its strong carrier has noise that rises with frequency and no hum, and that puts the share between -9 and -7 dB, so only -7 dB is safe, 1 dB from a flat card's -6 dB. The recorded carriers sit much lower because of what is at the low end of their audio, which another radio may not have. A card whose noise is not flat, or that has hum, falls below the line and reads as a carrier, as now.

The ways out:

1. **Leave it.** What is built. The cost is the case above, on an unsupported arrangement.
2. **The discriminator at -7 dB.** No carrier missed in the bench and 131 transmissions in place of 56, with 1 dB to spare on a card that has not been measured.
3. **Count the 60 s across quietings until steady hiss is read again.** Measured on the first version: 150 transmissions, 25 over a carrier, and carriers back to back missed 64% of the time.
4. **A silence line at about -80 dBFS.** Not built: a quieter receiver, or a low receive level, would have its carriers taken for a closed squelch.

A recording of each bench radio with its squelch closed, and with a carrier on, at two receive levels would say whether 2 has the margin it needs.
