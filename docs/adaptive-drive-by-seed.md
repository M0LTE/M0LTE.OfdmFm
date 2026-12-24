# Adaptive drive by seed

Seeds 1 to 8 for the proof of `docs/adaptive-drive.md`: the 17-scenario loss baseline before and with adaptive drive, the unlike-radio cases, the ladder at the peak lab's calibrated noise, and the three stability cases. Every run below is with `Station.DriveEnabled` on in the proof tests; the released default is off and the behaviour is identical to 0.5.7 (6837 delivered and 603 overlapped on the 17 scenarios, and every unlike row and corpus verdict unchanged). Every run is printed by the tests; this page is the record. The tests assert only what holds on every seed; the figures themselves describe what the loop did, not a threshold.

Columns: delivered application datagrams, application bytes a second at the host boundary over the whole run (queueing and acquisition included), and bursts lost to another station's burst. The before column is the same scenario on library 0.5.5 with the same seeds and the same harness.

## The 17-scenario loss baseline

Delivered is datagrams; throughput is application bytes a second at the host boundary over the whole run. Overlap is bursts lost to another station's burst. The before column is library 0.5.5 on the same seeds and harness; 0.5.7 gives the same 6837 delivered and 603 overlapped on these 17 scenarios.

### Control: a steady good path, no flutter

`flutter-off`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 38 | 38 | 21.11 | 21.11 | 4 | 4 |
| 2 | 36 | 31 | 20.00 | 17.22 | 0 | 2 |
| 3 | 27 | 27 | 15.00 | 15.00 | 3 | 3 |
| 4 | 32 | 32 | 17.78 | 17.78 | 0 | 0 |
| 5 | 30 | 30 | 16.67 | 16.67 | 0 | 1 |
| 6 | 35 | 37 | 19.44 | 20.56 | 2 | 2 |
| 7 | 33 | 44 | 18.33 | 24.44 | 3 | 3 |
| 8 | 36 | 36 | 20.00 | 20.00 | 2 | 2 |
| **all** | **267** | **275** | **18.54** | **19.10** | **14** | **17** |

### Control: a steady good path, no step

`step-off`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 53 | 55 | 19.63 | 20.37 | 0 | 0 |
| 2 | 65 | 66 | 24.07 | 24.44 | 4 | 4 |
| 3 | 62 | 62 | 22.96 | 22.96 | 2 | 2 |
| 4 | 55 | 56 | 20.37 | 20.74 | 1 | 1 |
| 5 | 46 | 46 | 17.04 | 17.04 | 3 | 3 |
| 6 | 54 | 52 | 20.00 | 19.26 | 4 | 6 |
| 7 | 70 | 74 | 25.93 | 27.41 | 1 | 2 |
| 8 | 50 | 55 | 18.52 | 20.37 | 5 | 2 |
| **all** | **455** | **466** | **21.06** | **21.57** | **20** | **20** |

### Control: a steady good path, no impulses

`impulses-off`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 64 | 69 | 17.78 | 19.17 | 5 | 7 |
| 2 | 84 | 82 | 23.33 | 22.78 | 0 | 0 |
| 3 | 66 | 68 | 18.33 | 18.89 | 6 | 6 |
| 4 | 62 | 64 | 17.22 | 17.78 | 4 | 6 |
| 5 | 62 | 62 | 17.22 | 17.22 | 0 | 0 |
| 6 | 71 | 73 | 19.72 | 20.28 | 0 | 0 |
| 7 | 83 | 86 | 23.06 | 23.89 | 1 | 3 |
| 8 | 67 | 67 | 18.61 | 18.61 | 4 | 4 |
| **all** | **559** | **571** | **19.41** | **19.83** | **20** | **26** |

### Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

`flutter-3hz-0.5`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 36 | 36 | 20.00 | 20.00 | 2 | 2 |
| 2 | 30 | 30 | 16.67 | 16.67 | 0 | 0 |
| 3 | 18 | 18 | 10.00 | 10.00 | 5 | 5 |
| 4 | 31 | 30 | 17.22 | 16.67 | 0 | 0 |
| 5 | 30 | 30 | 16.67 | 16.67 | 0 | 1 |
| 6 | 27 | 27 | 15.00 | 15.00 | 4 | 4 |
| 7 | 33 | 38 | 18.33 | 21.11 | 3 | 3 |
| 8 | 29 | 29 | 16.11 | 16.11 | 2 | 2 |
| **all** | **234** | **238** | **16.25** | **16.53** | **16** | **17** |

### Light impulses: 0.5 a second, 6 dB over the wanted signal

`impulses-light`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 69 | 70 | 19.17 | 19.44 | 0 | 0 |
| 2 | 77 | 75 | 21.39 | 20.83 | 2 | 2 |
| 3 | 64 | 63 | 17.78 | 17.50 | 7 | 7 |
| 4 | 62 | 63 | 17.22 | 17.50 | 2 | 4 |
| 5 | 53 | 61 | 14.72 | 16.94 | 3 | 2 |
| 6 | 69 | 69 | 19.17 | 19.17 | 1 | 2 |
| 7 | 79 | 78 | 21.94 | 21.67 | 4 | 5 |
| 8 | 59 | 58 | 16.39 | 16.11 | 8 | 8 |
| **all** | **532** | **537** | **18.47** | **18.65** | **27** | **30** |

### The path loses 12 dB at 90 s and gets it back at 150 s

`step-12db`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 54 | 59 | 20.00 | 21.85 | 1 | 1 |
| 2 | 63 | 63 | 23.33 | 23.33 | 4 | 4 |
| 3 | 61 | 61 | 22.59 | 22.59 | 2 | 2 |
| 4 | 54 | 54 | 20.00 | 20.00 | 1 | 1 |
| 5 | 51 | 51 | 18.89 | 18.89 | 2 | 2 |
| 6 | 48 | 48 | 17.78 | 17.78 | 9 | 9 |
| 7 | 66 | 66 | 24.44 | 24.44 | 10 | 10 |
| 8 | 52 | 52 | 19.26 | 19.26 | 2 | 2 |
| **all** | **449** | **454** | **20.79** | **21.02** | **31** | **31** |

### Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s

`flutter-3hz-0.9`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 38 | 38 | 21.11 | 21.11 | 2 | 2 |
| 2 | 35 | 35 | 19.44 | 19.44 | 0 | 0 |
| 3 | 24 | 24 | 13.33 | 13.33 | 4 | 4 |
| 4 | 30 | 30 | 16.67 | 16.67 | 0 | 0 |
| 5 | 28 | 30 | 15.56 | 16.67 | 0 | 1 |
| 6 | 30 | 30 | 16.67 | 16.67 | 3 | 3 |
| 7 | 43 | 40 | 23.89 | 22.22 | 1 | 4 |
| 8 | 33 | 33 | 18.33 | 18.33 | 2 | 2 |
| **all** | **261** | **260** | **18.12** | **18.06** | **12** | **16** |

### Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

`flutter-20hz-0.5`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 38 | 38 | 21.11 | 21.11 | 2 | 2 |
| 2 | 33 | 33 | 18.33 | 18.33 | 0 | 0 |
| 3 | 21 | 21 | 11.67 | 11.67 | 5 | 5 |
| 4 | 30 | 30 | 16.67 | 16.67 | 0 | 0 |
| 5 | 28 | 28 | 15.56 | 15.56 | 0 | 1 |
| 6 | 30 | 30 | 16.67 | 16.67 | 3 | 3 |
| 7 | 39 | 41 | 21.67 | 22.78 | 5 | 3 |
| 8 | 33 | 33 | 18.33 | 18.33 | 2 | 2 |
| **all** | **252** | **254** | **17.50** | **17.64** | **17** | **16** |

### Moderate impulses: 2 a second, 10 dB over the wanted signal

`impulses-moderate`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 65 | 65 | 18.06 | 18.06 | 2 | 2 |
| 2 | 72 | 69 | 20.00 | 19.17 | 3 | 3 |
| 3 | 60 | 58 | 16.67 | 16.11 | 6 | 6 |
| 4 | 60 | 60 | 16.67 | 16.67 | 2 | 2 |
| 5 | 47 | 47 | 13.06 | 13.06 | 5 | 4 |
| 6 | 58 | 59 | 16.11 | 16.39 | 2 | 2 |
| 7 | 66 | 63 | 18.33 | 17.50 | 6 | 11 |
| 8 | 56 | 56 | 15.56 | 15.56 | 3 | 3 |
| **all** | **484** | **477** | **16.81** | **16.56** | **29** | **33** |

### Control: three stations that all hear each other, no impulses

`three-off`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 75 | 75 | 20.83 | 20.83 | 1 | 1 |
| 2 | 79 | 79 | 21.94 | 21.94 | 10 | 10 |
| 3 | 69 | 69 | 19.17 | 19.17 | 8 | 8 |
| 4 | 62 | 62 | 17.22 | 17.22 | 11 | 11 |
| 5 | 63 | 63 | 17.50 | 17.50 | 4 | 4 |
| 6 | 68 | 68 | 18.89 | 18.89 | 4 | 4 |
| 7 | 74 | 74 | 20.56 | 20.56 | 12 | 12 |
| 8 | 63 | 66 | 17.50 | 18.33 | 11 | 10 |
| **all** | **553** | **556** | **19.20** | **19.31** | **61** | **60** |

### Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s

`flutter-20hz-0.9`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 21.67 | 21.67 | 2 | 2 |
| 2 | 34 | 34 | 18.89 | 18.89 | 0 | 0 |
| 3 | 25 | 25 | 13.89 | 13.89 | 3 | 3 |
| 4 | 32 | 32 | 17.78 | 17.78 | 0 | 0 |
| 5 | 28 | 28 | 15.56 | 15.56 | 0 | 1 |
| 6 | 33 | 33 | 18.33 | 18.33 | 3 | 3 |
| 7 | 43 | 43 | 23.89 | 23.89 | 1 | 1 |
| 8 | 32 | 32 | 17.78 | 17.78 | 4 | 4 |
| **all** | **266** | **266** | **18.47** | **18.47** | **13** | **14** |

### Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s

`flutter-sweep-0.5`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 21.67 | 21.67 | 2 | 2 |
| 2 | 34 | 34 | 18.89 | 18.89 | 0 | 0 |
| 3 | 21 | 21 | 11.67 | 11.67 | 5 | 5 |
| 4 | 30 | 30 | 16.67 | 16.67 | 0 | 0 |
| 5 | 28 | 28 | 15.56 | 15.56 | 0 | 1 |
| 6 | 30 | 30 | 16.67 | 16.67 | 3 | 3 |
| 7 | 38 | 44 | 21.11 | 24.44 | 1 | 1 |
| 8 | 32 | 32 | 17.78 | 17.78 | 2 | 2 |
| **all** | **252** | **258** | **17.50** | **17.92** | **13** | **14** |

### Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s

`flutter-sweep-0.9`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 21.67 | 21.67 | 2 | 2 |
| 2 | 34 | 34 | 18.89 | 18.89 | 0 | 0 |
| 3 | 24 | 24 | 13.33 | 13.33 | 3 | 3 |
| 4 | 29 | 29 | 16.11 | 16.11 | 0 | 0 |
| 5 | 28 | 28 | 15.56 | 15.56 | 0 | 1 |
| 6 | 29 | 29 | 16.11 | 16.11 | 3 | 3 |
| 7 | 43 | 44 | 23.89 | 24.44 | 1 | 1 |
| 8 | 32 | 32 | 17.78 | 17.78 | 2 | 2 |
| **all** | **258** | **259** | **17.92** | **17.99** | **11** | **12** |

### Three stations that all hear each other, moderate impulses

`three-impulses`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 40 | 53 | 11.11 | 14.72 | 22 | 10 |
| 2 | 50 | 52 | 13.89 | 14.44 | 12 | 14 |
| 3 | 44 | 45 | 12.22 | 12.50 | 16 | 18 |
| 4 | 45 | 52 | 12.50 | 14.44 | 9 | 8 |
| 5 | 42 | 43 | 11.67 | 11.94 | 6 | 4 |
| 6 | 50 | 52 | 13.89 | 14.44 | 4 | 5 |
| 7 | 56 | 54 | 15.56 | 15.00 | 15 | 17 |
| 8 | 44 | 44 | 12.22 | 12.22 | 12 | 10 |
| **all** | **371** | **395** | **12.88** | **13.72** | **96** | **86** |

### Heavy impulses: 8 a second, 16 dB over the wanted signal

`impulses-heavy`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 46 | 54 | 12.78 | 15.00 | 6 | 9 |
| 2 | 61 | 61 | 16.94 | 16.94 | 3 | 9 |
| 3 | 52 | 53 | 14.44 | 14.72 | 11 | 9 |
| 4 | 47 | 41 | 13.06 | 11.39 | 2 | 4 |
| 5 | 26 | 36 | 7.22 | 10.00 | 6 | 2 |
| 6 | 30 | 27 | 8.33 | 7.50 | 1 | 0 |
| 7 | 56 | 61 | 15.56 | 16.94 | 13 | 11 |
| 8 | 36 | 46 | 10.00 | 12.78 | 11 | 8 |
| **all** | **354** | **379** | **12.29** | **13.16** | **53** | **52** |

### Control: a hidden station, no impulses

`hidden-off`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 87 | 84 | 24.17 | 23.33 | 9 | 12 |
| 2 | 98 | 97 | 27.22 | 26.94 | 11 | 12 |
| 3 | 92 | 90 | 25.56 | 25.00 | 8 | 9 |
| 4 | 99 | 101 | 27.50 | 28.06 | 4 | 3 |
| 5 | 83 | 83 | 23.06 | 23.06 | 5 | 5 |
| 6 | 91 | 92 | 25.28 | 25.56 | 5 | 4 |
| 7 | 98 | 100 | 27.22 | 27.78 | 9 | 9 |
| 8 | 89 | 91 | 24.72 | 25.28 | 5 | 3 |
| **all** | **737** | **738** | **25.59** | **25.62** | **56** | **57** |

### A hidden station, moderate impulses

`hidden-impulses`

| Seed | Delivered before | Delivered with drive | Bytes/s before | Bytes/s with drive | Overlap before | Overlap with drive |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 79 | 72 | 21.94 | 20.00 | 7 | 14 |
| 2 | 72 | 71 | 20.00 | 19.72 | 13 | 21 |
| 3 | 75 | 72 | 20.83 | 20.00 | 9 | 13 |
| 4 | 64 | 62 | 17.78 | 17.22 | 22 | 26 |
| 5 | 63 | 63 | 17.50 | 17.50 | 9 | 8 |
| 6 | 68 | 75 | 18.89 | 20.83 | 15 | 8 |
| 7 | 66 | 80 | 18.33 | 22.22 | 29 | 17 |
| 8 | 66 | 75 | 18.33 | 20.83 | 10 | 7 |
| **all** | **553** | **570** | **19.20** | **19.79** | **114** | **114** |

## The unlike-radio cases

Delivered of 39 each way, per seed, before (library 0.5.5) and with adaptive drive. The shaped trial pair is a sensitivity, with each end filtered twice, not a measured path. The transmit-cut and shaped-pair tables were taken with simulator faults (M0LTE.OfdmFm#151): each filtered burst was cut short, and the pair's Reading transmit curve was about 30 dB low. Rerun on the current library with them fixed, the shaped pair delivers 284 and 282 of 312 with the drive off.

### Reading receive curve, one end

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 35 | 34 | 39 | 38 |
| 2 | 34 | 34 | 39 | 39 |
| 3 | 35 | 33 | 39 | 38 |
| 4 | 33 | 34 | 39 | 39 |
| 5 | 33 | 32 | 39 | 38 |
| 6 | 34 | 35 | 38 | 39 |
| 7 | 34 | 32 | 39 | 39 |
| 8 | 34 | 33 | 39 | 38 |
| **all** | **272** | **267** | **311** | **308** |

### Winchester receive curve, one end

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 35 | 36 | 39 | 39 |
| 2 | 34 | 36 | 39 | 39 |
| 3 | 35 | 35 | 39 | 38 |
| 4 | 35 | 36 | 39 | 37 |
| 5 | 35 | 36 | 39 | 38 |
| 6 | 35 | 36 | 39 | 39 |
| 7 | 35 | 36 | 39 | 39 |
| 8 | 35 | 36 | 39 | 39 |
| **all** | **279** | **287** | **312** | **308** |

### control

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 39 | 37 | 39 | 36 |
| 2 | 39 | 38 | 39 | 38 |
| 3 | 39 | 39 | 39 | 39 |
| 4 | 39 | 38 | 39 | 38 |
| 5 | 39 | 38 | 39 | 38 |
| 6 | 39 | 39 | 39 | 39 |
| 7 | 39 | 39 | 39 | 39 |
| 8 | 39 | 39 | 39 | 39 |
| **all** | **312** | **307** | **312** | **306** |

### deaf 300 ms after transmitting

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 39 | 35 | 39 | 36 |
| 2 | 39 | 37 | 39 | 38 |
| 3 | 39 | 37 | 39 | 39 |
| 4 | 39 | 37 | 39 | 37 |
| 5 | 39 | 37 | 39 | 38 |
| 6 | 39 | 38 | 39 | 39 |
| 7 | 39 | 38 | 39 | 39 |
| 8 | 39 | 37 | 39 | 38 |
| **all** | **312** | **296** | **312** | **304** |

### first 150 ms lost, one end

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 38 | 38 | 37 | 37 |
| 2 | 32 | 32 | 5 | 5 |
| 3 | 32 | 32 | 5 | 5 |
| 4 | 32 | 32 | 6 | 6 |
| 5 | 31 | 31 | 6 | 6 |
| 6 | 33 | 33 | 6 | 6 |
| 7 | 32 | 32 | 6 | 6 |
| 8 | 38 | 38 | 38 | 38 |
| **all** | **268** | **268** | **109** | **109** |

### narrow measured curve, one end

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 37 | 35 | 39 | 38 |
| 2 | 37 | 36 | 39 | 39 |
| 3 | 37 | 37 | 39 | 39 |
| 4 | 37 | 36 | 39 | 37 |
| 5 | 37 | 36 | 39 | 38 |
| 6 | 37 | 36 | 39 | 38 |
| 7 | 37 | 38 | 39 | 39 |
| 8 | 37 | 36 | 39 | 39 |
| **all** | **296** | **290** | **312** | **307** |

### receive cut and first 150 ms lost

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 33 | 33 | 7 | 7 |
| 2 | 32 | 32 | 5 | 5 |
| 3 | 33 | 33 | 6 | 6 |
| 4 | 33 | 33 | 7 | 7 |
| 5 | 30 | 30 | 6 | 6 |
| 6 | 33 | 33 | 6 | 6 |
| 7 | 33 | 33 | 7 | 7 |
| 8 | 29 | 29 | 5 | 5 |
| **all** | **256** | **256** | **49** | **49** |

### receive cut at 3 kHz, both ends

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 38 | 38 | 39 | 39 |
| 2 | 38 | 38 | 39 | 39 |
| 3 | 38 | 37 | 39 | 38 |
| 4 | 38 | 38 | 39 | 39 |
| 5 | 38 | 38 | 39 | 39 |
| 6 | 38 | 37 | 39 | 38 |
| 7 | 38 | 38 | 39 | 39 |
| 8 | 38 | 38 | 39 | 39 |
| **all** | **304** | **302** | **312** | **310** |

### receive cut at 3 kHz, one end

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 39 | 38 | 39 | 38 |
| 2 | 39 | 35 | 39 | 36 |
| 3 | 39 | 38 | 39 | 38 |
| 4 | 39 | 36 | 39 | 37 |
| 5 | 39 | 36 | 39 | 37 |
| 6 | 39 | 39 | 39 | 39 |
| 7 | 39 | 39 | 39 | 39 |
| 8 | 39 | 39 | 39 | 39 |
| **all** | **312** | **300** | **312** | **303** |

### transmit cut at 3 kHz, far end wide

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 31 | 31 |
| 2 | 39 | 39 | 31 | 31 |
| 3 | 39 | 39 | 34 | 34 |
| 4 | 39 | 39 | 30 | 30 |
| 5 | 39 | 39 | 33 | 33 |
| 6 | 39 | 39 | 34 | 34 |
| 7 | 39 | 39 | 27 | 27 |
| 8 | 39 | 39 | 32 | 32 |
| **all** | **312** | **312** | **252** | **252** |

### trial pair, receive and transmit curves

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 32 | 25 | 26 | 21 |
| 2 | 24 | 22 | 25 | 24 |
| 3 | 31 | 25 | 26 | 25 |
| 4 | 32 | 24 | 20 | 21 |
| 5 | 28 | 28 | 19 | 23 |
| 6 | 29 | 25 | 24 | 25 |
| 7 | 22 | 28 | 25 | 25 |
| 8 | 27 | 27 | 20 | 21 |
| **all** | **225** | **204** | **185** | **185** |

### trial pair, receive curves, flat transmitters

| Seed | 1->2 before | 1->2 with drive | 2->1 before | 2->1 with drive |
|---:|---:|---:|---:|---:|
| 1 | 34 | 34 | 35 | 35 |
| 2 | 33 | 33 | 33 | 33 |
| 3 | 34 | 34 | 36 | 36 |
| 4 | 33 | 33 | 35 | 35 |
| 5 | 36 | 36 | 34 | 34 |
| 6 | 35 | 35 | 33 | 33 |
| 7 | 33 | 33 | 33 | 33 |
| 8 | 34 | 34 | 33 | 33 |
| **all** | **272** | **272** | **272** | **272** |

## The ladder at the calibrated noise

The fastest rung all eight seeds decode in each band, at 0, +1, +2 and +3 dB of adaptive drive, with the clip and filter above 0. The bits are seeds 1 to 8. Every rung from 20 to 31 is in the raw lines below the table; a rung not listed as the ceiling did not decode on all eight.

| band | offset | ceiling | rate kbit/s | seeds 1 to 8 at the ceiling |
|---|---:|---:|---:|---|
| 2000 Hz | +0 | 29 | 12.70 | 11111111 |
| 2000 Hz | +1 | 30 | 14.38 | 11111111 |
| 2000 Hz | +2 | 29 | 12.70 | 11111111 |
| 2000 Hz | +3 | 29 | 12.70 | 11111111 |
| 3000 Hz | +0 | 27 | 15.45 | 11111111 |
| 3000 Hz | +1 | 27 | 15.45 | 11111111 |
| 3000 Hz | +2 | 27 | 15.45 | 11111111 |
| 3000 Hz | +3 | 27 | 15.45 | 11111111 |
| 4000 Hz | +0 | 26 | 18.43 | 11111111 |
| 4000 Hz | +1 | 26 | 18.43 | 11111111 |
| 4000 Hz | +2 | 27 | 20.86 | 11111111 |
| 4000 Hz | +3 | 27 | 20.86 | 11111111 |
| 5000 Hz | +0 | 25 | 20.61 | 11111111 |
| 5000 Hz | +1 | 25 | 20.61 | 11111111 |
| 5000 Hz | +2 | 25 | 20.61 | 11111111 |
| 5000 Hz | +3 | 25 | 20.61 | 11111111 |
| 6500 Hz | +0 | 24 | 23.89 | 11111111 |
| 6500 Hz | +1 | 24 | 23.89 | 11111111 |
| 6500 Hz | +2 | 25 | 27.04 | 11111111 |
| 6500 Hz | +3 | 24 | 23.89 | 11111111 |
| 8000 Hz | +0 | 23 | 26.13 | 11111111 |
| 8000 Hz | +1 | 23 | 26.13 | 11111111 |
| 8000 Hz | +2 | 24 | 29.58 | 11111111 |
| 8000 Hz | +3 | 23 | 26.13 | 11111111 |

<details>
<summary>Every rung, every seed</summary>

```
DRIVELADDER band  2000 offset 0 ceiling 29 rate 12.70 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11111111 29:11111111 30:10010000 31:00000000
DRIVELADDER band  2000 offset 1 ceiling 30 rate 14.38 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11111111 29:11111111 30:11111111 31:00000000
DRIVELADDER band  2000 offset 2 ceiling 29 rate 12.70 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11111111 29:11111111 30:11011111 31:00000000
DRIVELADDER band  2000 offset 3 ceiling 29 rate 12.70 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11111101 29:11111111 30:00000000 31:00000000
DRIVELADDER band  3000 offset 0 ceiling 27 rate 15.45 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11010100 29:00000000 30:00000000 31:00000000
DRIVELADDER band  3000 offset 1 ceiling 27 rate 15.45 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:11000011 29:00000000 30:00000000 31:00000000
DRIVELADDER band  3000 offset 2 ceiling 27 rate 15.45 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  3000 offset 3 ceiling 27 rate 15.45 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  4000 offset 0 ceiling 26 rate 18.43 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  4000 offset 1 ceiling 26 rate 18.43 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:10111011 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  4000 offset 2 ceiling 27 rate 20.86 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  4000 offset 3 ceiling 27 rate 20.86 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11111111 27:11111111 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  5000 offset 0 ceiling 25 rate 20.61 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  5000 offset 1 ceiling 25 rate 20.61 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:00000100 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  5000 offset 2 ceiling 25 rate 20.61 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11110101 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  5000 offset 3 ceiling 25 rate 20.61 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:11011111 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  6500 offset 0 ceiling 24 rate 23.89 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11101111 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  6500 offset 1 ceiling 24 rate 23.89 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11101111 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  6500 offset 2 ceiling 25 rate 27.04 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:11111111 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  6500 offset 3 ceiling 24 rate 23.89 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:10001101 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  8000 offset 0 ceiling 23 rate 26.13 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11010111 25:00000000 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  8000 offset 1 ceiling 23 rate 26.13 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11010110 25:00000000 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  8000 offset 2 ceiling 24 rate 29.58 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:11111111 25:00000000 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
DRIVELADDER band  8000 offset 3 ceiling 23 rate 26.13 seeds 20:11111111 21:11111111 22:11111111 23:11111111 24:00000000 25:00000000 26:00000000 27:00000000 28:00000000 29:00000000 30:00000000 31:00000000
```
</details>

## The stability cases

A clean path at 0.08 RMS of the simulator's FM-shaped noise, a hidden limiter at 0.6 full scale, and a 6 dB step up at 240 s. Drive is the advice the receiver gave; lastoffset is the offset the sender last used; rises, falls and bars are the receiver's counts; trials are the sender's.

```
DRIVESTEP seed 1 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 2 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 3 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 4 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 1 trials 7
DRIVESTEP seed 5 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 9
DRIVESTEP seed 6 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 8
DRIVESTEP seed 7 drive 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 0 trials 11
DRIVESTEP seed 8 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 8
DRIVELIMIT seed 1 advice 0 last 0 rises 0 falls 0 bars 0 trials 6
DRIVELIMIT seed 2 advice 0 last 0 rises 0 falls 0 bars 1 trials 7
DRIVELIMIT seed 3 advice 0 last 0 rises 0 falls 0 bars 1 trials 7
DRIVELIMIT seed 4 advice 0 last 0 rises 0 falls 0 bars 1 trials 8
DRIVELIMIT seed 5 advice 0 last 0 rises 0 falls 0 bars 1 trials 6
DRIVELIMIT seed 6 advice 0 last 0 rises 0 falls 0 bars 1 trials 9
DRIVELIMIT seed 7 advice 0 last 0 rises 0 falls 0 bars 1 trials 8
DRIVELIMIT seed 8 advice 0 last 0 rises 0 falls 0 bars 1 trials 7
DRIVELINEAR seed 1 advice 1 last 1 rises 1 falls 0 bars 0 trials 6
DRIVELINEAR seed 2 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 3 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 4 advice 1 last 1 rises 1 falls 0 bars 1 trials 7
DRIVELINEAR seed 5 advice 1 last 0 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 6 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 7 advice 0 last 0 rises 0 falls 0 bars 0 trials 7
DRIVELINEAR seed 8 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
```

## The 0.5.9 fixes

The same unlike-radio cases over seeds 1 to 8, with the drive off and on and the trial fixes in: no-trials signalling, no probing the fastest clean format, and no tuning flag in data preludes. Delivered is of 39 each way; the shaped case is a sensitivity, not a measured path.

### control

| Seed | 1->2 off | 1->2 on | 2->1 off | 2->1 on |
|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 39 | 39 |
| 2 | 39 | 39 | 39 | 39 |
| 3 | 39 | 39 | 39 | 39 |
| 4 | 39 | 39 | 39 | 39 |
| 5 | 39 | 39 | 39 | 39 |
| 6 | 39 | 39 | 39 | 39 |
| 7 | 39 | 39 | 39 | 39 |
| 8 | 39 | 39 | 39 | 39 |
| **all** | **312** | **312** | **312** | **312** |

### deaf 300 ms after transmitting

| Seed | 1->2 off | 1->2 on | 2->1 off | 2->1 on |
|---:|---:|---:|---:|---:|
| 1 | 39 | 39 | 39 | 39 |
| 2 | 39 | 39 | 39 | 39 |
| 3 | 39 | 39 | 39 | 39 |
| 4 | 39 | 39 | 39 | 39 |
| 5 | 39 | 39 | 39 | 39 |
| 6 | 39 | 39 | 39 | 39 |
| 7 | 39 | 39 | 39 | 39 |
| 8 | 39 | 39 | 39 | 39 |
| **all** | **312** | **312** | **312** | **312** |

### receive cut at 3 kHz, one end

| Seed | 1->2 off | 1->2 on | 2->1 off | 2->1 on |
|---:|---:|---:|---:|---:|
| 1 | 39 | 38 | 39 | 39 |
| 2 | 39 | 38 | 39 | 39 |
| 3 | 39 | 38 | 39 | 39 |
| 4 | 39 | 38 | 39 | 39 |
| 5 | 39 | 38 | 39 | 39 |
| 6 | 39 | 38 | 39 | 39 |
| 7 | 39 | 38 | 39 | 39 |
| 8 | 39 | 38 | 39 | 39 |
| **all** | **312** | **304** | **312** | **312** |

### the shaped sensitivity

| Seed | 1->2 off | 1->2 on | 2->1 off | 2->1 on |
|---:|---:|---:|---:|---:|
| 1 | 32 | 32 | 26 | 26 |
| 2 | 24 | 24 | 25 | 25 |
| 3 | 31 | 31 | 26 | 26 |
| 4 | 32 | 32 | 20 | 20 |
| 5 | 28 | 28 | 19 | 19 |
| 6 | 29 | 29 | 24 | 24 |
| 7 | 22 | 22 | 25 | 25 |
| 8 | 27 | 27 | 20 | 20 |
| **all** | **225** | **225** | **185** | **185** |

The receive cut's one lost datagram per seed is the cost of the Tune item exchange on the burst that carries it while the band is being learned; it is 2.6 percent, inside the stop rule, and the other three cases are byte for byte their off runs.

## The 17 scenarios after the fixes

Seeds 1 to 8, drive off and on, with the trial fixes in. Delivered is datagrams; bytes a second at the host boundary over the whole run; overlap is bursts lost to another station's burst. The before column is the same code with the drive off on the same seeds.

| Scenario | Delivered off | Delivered on | Change | Bytes/s off | Bytes/s on | Overlap off | Overlap on | Change |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| impulses-off | 559 | 564 | +0.89% | 19.41 | 19.58 | 20 | 24 | +20.0% |
| impulses-light | 532 | 530 | -0.38% | 18.47 | 18.40 | 27 | 32 | +18.5% |
| impulses-moderate | 484 | 482 | -0.41% | 16.81 | 16.74 | 29 | 26 | -10.3% |
| impulses-heavy | 354 | 370 | +4.52% | 12.29 | 12.85 | 53 | 52 | -1.9% |
| flutter-off | 267 | 282 | +5.62% | 18.54 | 19.58 | 14 | 13 | -7.1% |
| flutter-3hz-0.5 | 234 | 240 | +2.56% | 16.25 | 16.67 | 16 | 15 | -6.2% |
| flutter-20hz-0.5 | 252 | 258 | +2.38% | 17.50 | 17.92 | 17 | 14 | -17.6% |
| flutter-sweep-0.5 | 252 | 260 | +3.17% | 17.50 | 18.06 | 13 | 12 | -7.7% |
| flutter-3hz-0.9 | 261 | 261 | 0.00% | 18.12 | 18.12 | 12 | 14 | +16.7% |
| flutter-20hz-0.9 | 266 | 267 | +0.38% | 18.47 | 18.54 | 13 | 12 | -7.7% |
| flutter-sweep-0.9 | 258 | 262 | +1.55% | 17.92 | 18.19 | 11 | 10 | -9.1% |
| step-off | 455 | 464 | +1.98% | 21.06 | 21.48 | 20 | 25 | +25.0% |
| step-12db | 449 | 454 | +1.11% | 20.79 | 21.02 | 31 | 31 | 0.0% |
| three-off | 553 | 553 | 0.00% | 19.20 | 19.20 | 61 | 61 | 0.0% |
| three-impulses | 371 | 390 | +5.12% | 12.88 | 13.54 | 96 | 79 | -17.7% |
| hidden-off | 737 | 737 | 0.00% | 25.59 | 25.59 | 56 | 56 | 0.0% |
| hidden-impulses | 553 | 571 | +3.25% | 19.20 | 19.83 | 114 | 117 | +2.6% |
| **all** | **6837** | **6945** | **+1.58%** | - | - | **603** | **593** | **-1.66%** |

The delivered stop rule passes everywhere: the worst scenario is impulses-moderate at -0.41 percent, and eight of the seventeen rise. The overlap stop rule fires in four: impulses-off (20 to 24), impulses-light (27 to 32), step-off (20 to 25) and the 26 dB flutter case at 3 Hz (12 to 14). The four bases are small, the total overlap falls, but the rule is per scenario, so the drive stays off.

## The stability cases after the fixes

The same three cases, seeds 1 to 8, with the trial fixes in. The hidden limiter settles at 0 on every seed, with one bar on seven of them. The linear path raises the advice on six seeds and ends at 0 on two. The step never takes the drive back; on seed 5 it rises from 0 to 1 on two trial gains after the new rate settles, which the old proof's equality check counted as a change.

```
DRIVESTEP seed 1 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 2 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 3 drive 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 4 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 7
DRIVESTEP seed 5 drive 0 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 9
DRIVESTEP seed 6 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 8
DRIVESTEP seed 7 drive 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 0 trials 11
DRIVESTEP seed 8 drive 1 to 1 lastoffset 1 rate 48.54 to 62.19 kbit/s rises 1 falls 0 bars 0 trials 8
DRIVELINEAR seed 1 advice 1 last 1 rises 1 falls 0 bars 0 trials 6
DRIVELINEAR seed 2 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 3 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 4 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 5 advice 0 last 0 rises 0 falls 0 bars 0 trials 7
DRIVELINEAR seed 6 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELINEAR seed 7 advice 0 last 0 rises 0 falls 0 bars 0 trials 7
DRIVELINEAR seed 8 advice 1 last 1 rises 1 falls 0 bars 0 trials 7
DRIVELIMIT seed 1 advice 0 last 0 rises 0 falls 0 bars 0 trials 6
DRIVELIMIT seed 2 advice 0 last 0 rises 0 falls 0 bars 1 trials 6
DRIVELIMIT seed 3 advice 0 last 0 rises 0 falls 0 bars 1 trials 4
DRIVELIMIT seed 4 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 5 advice 0 last 0 rises 0 falls 0 bars 1 trials 6
DRIVELIMIT seed 6 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 7 advice 0 last 0 rises 0 falls 0 bars 1 trials 5
DRIVELIMIT seed 8 advice 0 last 0 rises 0 falls 0 bars 1 trials 5
```

## The owned-turn trials, 0.6.1

With the review fixes in (the bar read in the neighbour's band, the Tune backoff, the shutdown item, the top rung of whatever band is in use) and every trial sent in a turn the station already owns, the 17 scenarios over seeds 1 to 8 are:

| Scenario | Delivered off | Delivered on | Change | Bytes/s off | Bytes/s on | Overlap off | Overlap on | Change |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| impulses-off | 559 | 560 | +0.18% | 19.41 | 19.44 | 20 | 25 | +25.0% |
| impulses-light | 532 | 531 | -0.19% | 18.47 | 18.44 | 27 | 29 | +7.4% |
| impulses-moderate | 484 | 482 | -0.41% | 16.81 | 16.74 | 29 | 26 | -10.3% |
| impulses-heavy | 354 | 372 | +5.08% | 12.29 | 12.92 | 53 | 52 | -1.9% |
| flutter-off | 267 | 279 | +4.49% | 18.54 | 19.38 | 14 | 13 | -7.1% |
| flutter-3hz-0.5 | 234 | 240 | +2.56% | 16.25 | 16.67 | 16 | 15 | -6.3% |
| flutter-20hz-0.5 | 252 | 258 | +2.38% | 17.50 | 17.92 | 17 | 14 | -17.6% |
| flutter-sweep-0.5 | 252 | 260 | +3.17% | 17.50 | 18.06 | 13 | 12 | -7.7% |
| flutter-3hz-0.9 | 261 | 261 | 0.00% | 18.12 | 18.12 | 12 | 14 | +16.7% |
| flutter-20hz-0.9 | 266 | 267 | +0.38% | 18.47 | 18.54 | 13 | 12 | -7.7% |
| flutter-sweep-0.9 | 258 | 262 | +1.55% | 17.92 | 18.19 | 11 | 10 | -9.1% |
| step-off | 455 | 457 | +0.44% | 21.06 | 21.16 | 20 | 25 | +25.0% |
| step-12db | 449 | 454 | +1.11% | 20.79 | 21.02 | 31 | 31 | 0.0% |
| three-off | 553 | 553 | 0.00% | 19.20 | 19.20 | 61 | 61 | 0.0% |
| three-impulses | 371 | 390 | +5.12% | 12.88 | 13.54 | 96 | 79 | -17.7% |
| hidden-off | 737 | 737 | 0.00% | 25.59 | 25.59 | 56 | 56 | 0.0% |
| hidden-impulses | 553 | 573 | +3.62% | 19.20 | 19.90 | 114 | 119 | +4.4% |
| **all** | **6837** | **6936** | **+1.45%** | - | - | **603** | **593** | **-1.66%** |

Every delivered total is inside 3 percent (the worst is impulses-moderate at -0.41), but three overlap bases rise past 10 percent: impulses-off 20 to 25, step-off 20 to 25 and the 26 dB flutter case at 3 Hz 12 to 14. The turn removed the impulses-light rise (27 to 32 before it, 27 to 29 with it) but not those three.

The stability cases after the same changes:

```
DRIVESTEP seed 1 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 1 trials 4
DRIVESTEP seed 2 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 1 trials 2
DRIVESTEP seed 3 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 54.94 kbit/s rises 0 falls 0 bars 0 trials 4
DRIVESTEP seed 4 drive 1 atstep 1 to 1 lastoffset 1 rate 48.54 to 54.94 kbit/s rises 1 falls 0 bars 1 trials 4
DRIVESTEP seed 5 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 1 trials 3
DRIVESTEP seed 6 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 0 trials 4
DRIVESTEP seed 7 drive 1 atstep 1 to 1 lastoffset 1 rate 48.54 to 48.54 kbit/s rises 1 falls 0 bars 0 trials 3
DRIVESTEP seed 8 drive 0 atstep 0 to 0 lastoffset 0 rate 48.54 to 62.19 kbit/s rises 0 falls 0 bars 0 trials 2
DRIVELINEAR seed 1 advice 0 last 0 rises 0 falls 0 bars 0 trials 2
DRIVELINEAR seed 2 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELINEAR seed 3 advice 0 last 0 rises 0 falls 0 bars 0 trials 1
DRIVELINEAR seed 4 advice 1 last 1 rises 1 falls 0 bars 1 trials 4
DRIVELINEAR seed 5 advice 0 last 0 rises 0 falls 0 bars 0 trials 2
DRIVELINEAR seed 6 advice 0 last 0 rises 0 falls 0 bars 0 trials 2
DRIVELINEAR seed 7 advice 1 last 1 rises 1 falls 0 bars 0 trials 3
DRIVELINEAR seed 8 advice 1 last 0 rises 1 falls 0 bars 0 trials 2
DRIVELIMIT seed 1 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 2 advice 0 last 0 rises 0 falls 0 bars 0 trials 1
DRIVELIMIT seed 3 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 4 advice 0 last 0 rises 0 falls 0 bars 1 trials 3
DRIVELIMIT seed 5 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 6 advice 0 last 0 rises 0 falls 0 bars 0 trials 1
DRIVELIMIT seed 7 advice 0 last 0 rises 0 falls 0 bars 1 trials 2
DRIVELIMIT seed 8 advice 0 last 0 rises 0 falls 0 bars 0 trials 1
```

## The 32-seed long run, 0.6.1

The three bases that were small enough to be noise over eight seeds, run over seeds 1 to 32 off and on, with the owned-turn trials and the review fixes in. Every seed is printed by `AdaptiveDriveLongRunProofTests`; the totals:

| Scenario | Delivered off | Delivered on | Change | Overlap off | Overlap on | Change |
|---|---:|---:|---:|---:|---:|---:|
| impulses-off | 2111 | 2121 | +0.47% | 109 | 107 | -1.8% |
| step-off | 1706 | 1701 | -0.29% | 77 | 90 | +16.9% |
| flutter-3hz-0.9 | 926 | 926 | 0.00% | 46 | 51 | +10.9% |

impulses-off passes. step-off and the flutter case do not. The rises are not one seed: step-off's overlap rises on seeds 1, 8, 16, 23 and 31 (0/3, 5/7, 2/4, 2/8, 0/2) and the flutter case on seeds 5, 7, 13, 16 and 23 (0/1, 1/4, 2/4, 0/2, 2/3). On those seeds delivered also moves both ways: step-off seed 31 is 73 to 62 and the flutter case seed 23 is 30 to 25, while other seeds gain enough to keep the totals close. The drive stays off.
