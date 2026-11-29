# Bounded reply turn: simulated measurements

**Known costs accepted for 0.3.6:** across the same eight seeds, hidden stations with impulses delivered 529 datagrams instead of 554 (-4.51%), and light impulses delivered 523 instead of 543 (-3.68%). These were the only loss scenarios where delivery fell by more than 3%. The mixed soak delivered 945 instead of 865, and the two-station exchange time was unchanged with either form of carrier detection. The [decision and traces](https://github.com/packet-net/pdn-soundmodem/issues/986) record why the reply turn was retained.

## Why ordinary stations were keying together

In the three-station control, seed 3, S1 drew zero slots (ready to go at sample 10,796,039) and S2 drew one slot (10,788,118). Both granted and keyed at 10,807,318, exactly the end of their common reservation. The old lower bound erased the difference. The existing ordinary hold-off after a lone report used the same arithmetic, although only the report addressee applies that hold-off.

Ordinary requests now draw afresh at release and count every slot from release or the end of the ordinary clear wait, whichever is later. Clear time already spent during the hold is credited. Non-ordinary priority and the named peer's first-slot reply are unchanged.

| Three-station control, seeds 1 to 8 | 0.3.5 | Reservation clamp | Draw after release |
|---|---:|---:|---:|
| Delivered datagrams | 560 | 529 | 557 |
| Bursts lost to overlap | 56 | 85 | 61 |
| Ordinary pairs keying on the same reservation-end sample | n/a | 14 | 5 |
| Of those pairs, different drawn slots | n/a | 7 | 0 |

0.3.5 and the 0.3.6 candidate, same scenarios and seeds. Each pair is before / after. Loss means an offered datagram not delivered, dropped or still queued. Overlap counts bursts that did not decode because another station transmitted.

## Eight-seed totals

The Stop column marks the original review threshold: delivery down more than 3% or overlap up. The measured costs were reviewed and accepted.

| Scenario | Delivered | Change | Overlap | Stop |
|---|---:|---:|---:|---|
| flutter-20hz-0.5 | 229 / 233 | +1.75% | 22 / 15 |  |
| flutter-20hz-0.9 | 248 / 244 | -1.61% | 22 / 16 |  |
| flutter-3hz-0.5 | 232 / 240 | +3.45% | 21 / 9 |  |
| flutter-3hz-0.9 | 239 / 247 | +3.35% | 21 / 11 |  |
| flutter-off | 260 / 267 | +2.69% | 17 / 7 |  |
| flutter-sweep-0.5 | 236 / 246 | +4.24% | 20 / 12 |  |
| flutter-sweep-0.9 | 235 / 255 | +8.51% | 22 / 9 |  |
| hidden-impulses | 554 / 529 | -4.51% | 77 / 93 | yes |
| hidden-off | 713 / 732 | +2.66% | 77 / 56 |  |
| impulses-heavy | 394 / 405 | +2.79% | 50 / 51 | yes |
| impulses-light | 543 / 523 | -3.68% | 26 / 36 | yes |
| impulses-moderate | 479 / 472 | -1.46% | 29 / 45 | yes |
| impulses-off | 559 / 565 | +1.07% | 26 / 27 | yes |
| step-12db | 441 / 443 | +0.45% | 19 / 19 |  |
| step-off | 464 / 460 | -0.86% | 17 / 18 | yes |
| three-impulses | 348 / 371 | +6.61% | 82 / 94 | yes |
| three-off | 560 / 557 | -0.54% | 56 / 61 | yes |

### Open-receiver comparisons (#966)

| Scenario | Carrier sensing | Delivered | Overlapping or collided | Stop |
|---|---|---:|---:|---|
| two stations | detection alone | 0 / 0 | 8 / 8 |  |
| two stations | carrier sense | 16 / 16 | 0 / 0 |  |
| three stations | detection alone | 144 / 144 | 94 / 51 |  |
| three stations | carrier sense | 144 / 144 | 24 / 21 |  |
| soak | detection alone | 505 / 504 | 110 / 105 |  |
| soak | carrier sense | 563 / 573 | 34 / 30 |  |

### Access comparisons (#972)

| Scenario | Measure | Before | After |
|---|---|---:|---:|
| Three stations, detection alone | Collided bursts | 70 | 61 |
| Two-station exchange, detection alone | Mean seconds | 9.99 | 9.99 |
| Three stations, carrier indication | Collided bursts | 44 | 71 |
| Two-station exchange, carrier indication | Mean seconds | 15.43 | 15.43 |
| Mixed soak, seeds 1 to 8 | Delivered | 865 | 945 |
| Mixed soak, seeds 1 to 8 | Collided | 525 | 400 |

## Each loss scenario by seed

| Scenario | Seed | Offered | Delivered | Lost | Delivered B/s | Undecoded bursts | Lost to overlap | Worse |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| flutter-20hz-0.5 | 1 | 45 / 45 | 37 / 34 | 8 / 11 | 20.56 / 18.89 | 7 / 8 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.5 | 2 | 38 / 38 | 29 / 25 | 9 / 13 | 16.11 / 13.89 | 7 / 11 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.5 | 3 | 30 / 30 | 24 / 24 | 6 / 6 | 13.33 / 13.33 | 6 / 6 | 2 / 0 |  |
| flutter-20hz-0.5 | 4 | 35 / 35 | 27 / 27 | 8 / 8 | 15.0 / 15.0 | 8 / 8 | 0 / 0 |  |
| flutter-20hz-0.5 | 5 | 32 / 32 | 20 / 25 | 12 / 7 | 11.11 / 13.89 | 9 / 6 | 6 / 1 |  |
| flutter-20hz-0.5 | 6 | 39 / 39 | 27 / 25 | 12 / 14 | 15.0 / 13.89 | 10 / 12 | 4 / 5 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.5 | 7 | 49 / 49 | 34 / 43 | 15 / 6 | 18.89 / 23.89 | 14 / 6 | 6 / 2 |  |
| flutter-20hz-0.5 | 8 | 38 / 38 | 31 / 30 | 7 / 8 | 17.22 / 16.67 | 7 / 7 | 0 / 0 | delivered, lost, throughput |
| flutter-20hz-0.9 | 1 | 45 / 45 | 39 / 35 | 6 / 10 | 21.67 / 19.44 | 6 / 8 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.9 | 2 | 38 / 38 | 30 / 27 | 8 / 11 | 16.67 / 15.0 | 6 / 9 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.9 | 3 | 30 / 30 | 25 / 25 | 5 / 5 | 13.89 / 13.89 | 5 / 5 | 2 / 1 |  |
| flutter-20hz-0.9 | 4 | 35 / 35 | 29 / 29 | 6 / 6 | 16.11 / 16.11 | 6 / 6 | 1 / 0 |  |
| flutter-20hz-0.9 | 5 | 32 / 32 | 22 / 26 | 10 / 6 | 12.22 / 14.44 | 8 / 5 | 6 / 1 |  |
| flutter-20hz-0.9 | 6 | 39 / 39 | 31 / 26 | 8 / 13 | 17.22 / 14.44 | 7 / 11 | 4 / 5 | delivered, lost, throughput, undecoded, overlap |
| flutter-20hz-0.9 | 7 | 49 / 49 | 38 / 43 | 11 / 6 | 21.11 / 23.89 | 10 / 6 | 5 / 2 |  |
| flutter-20hz-0.9 | 8 | 38 / 38 | 34 / 33 | 4 / 5 | 18.89 / 18.33 | 4 / 5 | 0 / 0 | delivered, lost, throughput, undecoded |
| flutter-3hz-0.5 | 1 | 45 / 45 | 38 / 34 | 7 / 11 | 21.11 / 18.89 | 6 / 8 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-3hz-0.5 | 2 | 38 / 38 | 28 / 25 | 10 / 13 | 15.56 / 13.89 | 8 / 11 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-3hz-0.5 | 3 | 30 / 30 | 23 / 25 | 7 / 5 | 12.78 / 13.89 | 7 / 5 | 2 / 0 |  |
| flutter-3hz-0.5 | 4 | 35 / 35 | 31 / 31 | 4 / 4 | 17.22 / 17.22 | 4 / 4 | 0 / 0 |  |
| flutter-3hz-0.5 | 5 | 32 / 32 | 22 / 27 | 10 / 5 | 12.22 / 15.0 | 8 / 5 | 6 / 1 |  |
| flutter-3hz-0.5 | 6 | 39 / 39 | 27 / 31 | 12 / 8 | 15.0 / 17.22 | 10 / 7 | 4 / 0 |  |
| flutter-3hz-0.5 | 7 | 49 / 49 | 31 / 38 | 18 / 11 | 17.22 / 21.11 | 13 / 7 | 5 / 0 |  |
| flutter-3hz-0.5 | 8 | 38 / 38 | 32 / 29 | 6 / 9 | 17.78 / 16.11 | 5 / 8 | 0 / 0 | delivered, lost, throughput, undecoded |
| flutter-3hz-0.9 | 1 | 45 / 45 | 38 / 33 | 7 / 12 | 21.11 / 18.33 | 6 / 9 | 2 / 5 | delivered, lost, throughput, undecoded, overlap |
| flutter-3hz-0.9 | 2 | 38 / 38 | 27 / 25 | 11 / 13 | 15.0 / 13.89 | 9 / 11 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-3hz-0.9 | 3 | 30 / 30 | 24 / 25 | 6 / 5 | 13.33 / 13.89 | 6 / 5 | 2 / 1 |  |
| flutter-3hz-0.9 | 4 | 35 / 35 | 29 / 29 | 6 / 6 | 16.11 / 16.11 | 6 / 6 | 0 / 0 |  |
| flutter-3hz-0.9 | 5 | 32 / 32 | 22 / 27 | 10 / 5 | 12.22 / 15.0 | 8 / 5 | 6 / 1 |  |
| flutter-3hz-0.9 | 6 | 39 / 39 | 30 / 33 | 9 / 6 | 16.67 / 18.33 | 8 / 5 | 4 / 0 |  |
| flutter-3hz-0.9 | 7 | 49 / 49 | 37 / 42 | 12 / 7 | 20.56 / 23.33 | 11 / 5 | 5 / 0 |  |
| flutter-3hz-0.9 | 8 | 38 / 38 | 32 / 33 | 6 / 5 | 17.78 / 18.33 | 5 / 5 | 0 / 0 |  |
| flutter-off | 1 | 45 / 45 | 40 / 37 | 5 / 8 | 22.22 / 20.56 | 5 / 6 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| flutter-off | 2 | 38 / 38 | 32 / 28 | 6 / 10 | 17.78 / 15.56 | 5 / 8 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| flutter-off | 3 | 30 / 30 | 27 / 27 | 3 / 3 | 15.0 / 15.0 | 3 / 3 | 2 / 0 |  |
| flutter-off | 4 | 35 / 35 | 31 / 31 | 4 / 4 | 17.22 / 17.22 | 4 / 4 | 0 / 0 |  |
| flutter-off | 5 | 32 / 32 | 22 / 28 | 10 / 4 | 12.22 / 15.56 | 8 / 4 | 6 / 1 |  |
| flutter-off | 6 | 39 / 39 | 35 / 36 | 4 / 3 | 19.44 / 20.0 | 4 / 3 | 0 / 0 |  |
| flutter-off | 7 | 49 / 49 | 37 / 45 | 12 / 4 | 20.56 / 25.0 | 11 / 4 | 5 / 0 |  |
| flutter-off | 8 | 38 / 38 | 36 / 35 | 2 / 3 | 20.0 / 19.44 | 2 / 3 | 0 / 0 | delivered, lost, throughput, undecoded |
| flutter-sweep-0.5 | 1 | 45 / 45 | 39 / 35 | 6 / 10 | 21.67 / 19.44 | 6 / 8 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-sweep-0.5 | 2 | 38 / 38 | 29 / 26 | 9 / 12 | 16.11 / 14.44 | 7 / 10 | 2 / 5 | delivered, lost, throughput, undecoded, overlap |
| flutter-sweep-0.5 | 3 | 30 / 30 | 25 / 25 | 5 / 5 | 13.89 / 13.89 | 5 / 5 | 2 / 1 |  |
| flutter-sweep-0.5 | 4 | 35 / 35 | 30 / 29 | 5 / 6 | 16.67 / 16.11 | 5 / 6 | 0 / 0 | delivered, lost, throughput, undecoded |
| flutter-sweep-0.5 | 5 | 32 / 32 | 20 / 26 | 12 / 6 | 11.11 / 14.44 | 9 / 5 | 6 / 1 |  |
| flutter-sweep-0.5 | 6 | 39 / 39 | 27 / 31 | 12 / 8 | 15.0 / 17.22 | 9 / 6 | 2 / 0 |  |
| flutter-sweep-0.5 | 7 | 49 / 49 | 34 / 42 | 15 / 7 | 18.89 / 23.33 | 14 / 7 | 6 / 1 |  |
| flutter-sweep-0.5 | 8 | 38 / 38 | 32 / 32 | 6 / 6 | 17.78 / 17.78 | 5 / 5 | 0 / 0 |  |
| flutter-sweep-0.9 | 1 | 45 / 45 | 38 / 36 | 7 / 9 | 21.11 / 20.0 | 7 / 7 | 2 / 4 | delivered, lost, throughput, overlap |
| flutter-sweep-0.9 | 2 | 38 / 38 | 31 / 28 | 7 / 10 | 17.22 / 15.56 | 6 / 8 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| flutter-sweep-0.9 | 3 | 30 / 30 | 25 / 27 | 5 / 3 | 13.89 / 15.0 | 5 / 3 | 2 / 0 |  |
| flutter-sweep-0.9 | 4 | 35 / 35 | 28 / 28 | 7 / 7 | 15.56 / 15.56 | 7 / 7 | 0 / 0 |  |
| flutter-sweep-0.9 | 5 | 32 / 32 | 20 / 26 | 12 / 6 | 11.11 / 14.44 | 9 / 5 | 6 / 1 |  |
| flutter-sweep-0.9 | 6 | 39 / 39 | 25 / 33 | 14 / 6 | 13.89 / 18.33 | 10 / 5 | 4 / 0 |  |
| flutter-sweep-0.9 | 7 | 49 / 49 | 35 / 45 | 14 / 4 | 19.44 / 25.0 | 13 / 4 | 6 / 0 |  |
| flutter-sweep-0.9 | 8 | 38 / 38 | 33 / 32 | 5 / 6 | 18.33 / 17.78 | 4 / 5 | 0 / 0 | delivered, lost, throughput, undecoded |
| hidden-impulses | 1 | 99 / 99 | 68 / 60 | 31 / 39 | 18.89 / 16.67 | 30 / 37 | 13 / 19 | delivered, lost, throughput, undecoded, overlap |
| hidden-impulses | 2 | 110 / 110 | 70 / 80 | 40 / 30 | 19.44 / 22.22 | 33 / 27 | 10 / 8 |  |
| hidden-impulses | 3 | 100 / 100 | 76 / 68 | 24 / 32 | 21.11 / 18.89 | 21 / 29 | 7 / 7 | delivered, lost, throughput, undecoded |
| hidden-impulses | 4 | 106 / 106 | 80 / 76 | 26 / 30 | 22.22 / 21.11 | 23 / 26 | 5 / 9 | delivered, lost, throughput, undecoded, overlap |
| hidden-impulses | 5 | 89 / 89 | 59 / 54 | 30 / 35 | 16.39 / 15.0 | 26 / 30 | 9 / 12 | delivered, lost, throughput, undecoded, overlap |
| hidden-impulses | 6 | 96 / 96 | 66 / 64 | 30 / 32 | 18.33 / 17.78 | 28 / 27 | 7 / 11 | delivered, lost, throughput, overlap |
| hidden-impulses | 7 | 113 / 113 | 75 / 68 | 38 / 45 | 20.83 / 18.89 | 35 / 40 | 15 / 18 | delivered, lost, throughput, undecoded, overlap |
| hidden-impulses | 8 | 94 / 94 | 60 / 59 | 34 / 35 | 16.67 / 16.39 | 29 / 27 | 11 / 9 | delivered, lost, throughput |
| hidden-off | 1 | 99 / 99 | 84 / 83 | 15 / 16 | 23.33 / 23.06 | 14 / 13 | 13 / 13 | delivered, lost, throughput |
| hidden-off | 2 | 110 / 110 | 101 / 102 | 9 / 8 | 28.06 / 28.33 | 8 / 7 | 7 / 6 |  |
| hidden-off | 3 | 100 / 100 | 89 / 94 | 11 / 6 | 24.72 / 26.11 | 9 / 6 | 8 / 5 |  |
| hidden-off | 4 | 106 / 106 | 98 / 99 | 8 / 7 | 27.22 / 27.5 | 7 / 5 | 6 / 5 |  |
| hidden-off | 5 | 89 / 89 | 81 / 82 | 8 / 7 | 22.5 / 22.78 | 8 / 6 | 7 / 6 |  |
| hidden-off | 6 | 96 / 96 | 92 / 94 | 4 / 2 | 25.56 / 26.11 | 3 / 2 | 2 / 0 |  |
| hidden-off | 7 | 113 / 113 | 89 / 94 | 24 / 19 | 24.72 / 26.11 | 21 / 14 | 20 / 13 |  |
| hidden-off | 8 | 94 / 94 | 79 / 84 | 15 / 10 | 21.94 / 23.33 | 14 / 8 | 14 / 8 |  |
| impulses-heavy | 1 | 80 / 80 | 48 / 42 | 32 / 38 | 13.33 / 11.67 | 27 / 30 | 8 / 9 | delivered, lost, throughput, undecoded, overlap |
| impulses-heavy | 2 | 87 / 87 | 49 / 61 | 38 / 26 | 13.61 / 16.94 | 32 / 22 | 2 / 5 | overlap |
| impulses-heavy | 3 | 79 / 79 | 49 / 50 | 30 / 29 | 13.61 / 13.89 | 24 / 22 | 13 / 8 |  |
| impulses-heavy | 4 | 72 / 72 | 52 / 46 | 20 / 26 | 14.44 / 12.78 | 18 / 22 | 3 / 1 | delivered, lost, throughput, undecoded |
| impulses-heavy | 5 | 67 / 67 | 38 / 40 | 29 / 27 | 10.56 / 11.11 | 24 / 23 | 5 / 8 | overlap |
| impulses-heavy | 6 | 76 / 76 | 41 / 57 | 35 / 19 | 11.39 / 15.83 | 30 / 17 | 8 / 5 |  |
| impulses-heavy | 7 | 94 / 94 | 70 / 63 | 24 / 31 | 19.44 / 17.5 | 20 / 25 | 6 / 10 | delivered, lost, throughput, undecoded, overlap |
| impulses-heavy | 8 | 75 / 75 | 47 / 46 | 28 / 29 | 13.06 / 12.78 | 23 / 23 | 5 / 5 | delivered, lost, throughput |
| impulses-light | 1 | 80 / 80 | 71 / 67 | 9 / 13 | 19.72 / 18.61 | 8 / 11 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| impulses-light | 2 | 87 / 87 | 77 / 76 | 10 / 11 | 21.39 / 21.11 | 7 / 9 | 0 / 0 | delivered, lost, throughput, undecoded |
| impulses-light | 3 | 79 / 79 | 72 / 66 | 7 / 13 | 20.0 / 18.33 | 6 / 12 | 0 / 5 | delivered, lost, throughput, undecoded, overlap |
| impulses-light | 4 | 72 / 72 | 64 / 62 | 8 / 10 | 17.78 / 17.22 | 8 / 10 | 3 / 4 | delivered, lost, throughput, undecoded, overlap |
| impulses-light | 5 | 67 / 67 | 54 / 54 | 13 / 13 | 15.0 / 15.0 | 10 / 10 | 2 / 3 | overlap |
| impulses-light | 6 | 76 / 76 | 70 / 64 | 6 / 12 | 19.44 / 17.78 | 6 / 12 | 2 / 3 | delivered, lost, throughput, undecoded, overlap |
| impulses-light | 7 | 94 / 94 | 80 / 81 | 14 / 13 | 22.22 / 22.5 | 13 / 11 | 7 / 6 |  |
| impulses-light | 8 | 75 / 75 | 55 / 53 | 20 / 22 | 15.28 / 14.72 | 17 / 19 | 10 / 12 | delivered, lost, throughput, undecoded, overlap |
| impulses-moderate | 1 | 80 / 80 | 61 / 61 | 19 / 19 | 16.94 / 16.94 | 16 / 16 | 2 / 6 | overlap |
| impulses-moderate | 2 | 87 / 87 | 69 / 68 | 18 / 19 | 19.17 / 18.89 | 15 / 16 | 0 / 3 | delivered, lost, throughput, undecoded, overlap |
| impulses-moderate | 3 | 79 / 79 | 64 / 61 | 15 / 18 | 17.78 / 16.94 | 12 / 17 | 1 / 9 | delivered, lost, throughput, undecoded, overlap |
| impulses-moderate | 4 | 72 / 72 | 55 / 57 | 17 / 15 | 15.28 / 15.83 | 15 / 14 | 3 / 4 | overlap |
| impulses-moderate | 5 | 67 / 67 | 52 / 50 | 15 / 17 | 14.44 / 13.89 | 12 / 14 | 1 / 2 | delivered, lost, throughput, undecoded, overlap |
| impulses-moderate | 6 | 76 / 76 | 58 / 55 | 18 / 21 | 16.11 / 15.28 | 17 / 20 | 3 / 5 | delivered, lost, throughput, undecoded, overlap |
| impulses-moderate | 7 | 94 / 94 | 73 / 72 | 21 / 22 | 20.28 / 20.0 | 20 / 19 | 7 / 6 | delivered, lost, throughput |
| impulses-moderate | 8 | 75 / 75 | 47 / 48 | 28 / 27 | 13.06 / 13.33 | 22 / 20 | 12 / 10 |  |
| impulses-off | 1 | 80 / 80 | 74 / 76 | 6 / 4 | 20.56 / 21.11 | 5 / 4 | 2 / 0 |  |
| impulses-off | 2 | 87 / 87 | 81 / 79 | 6 / 8 | 22.5 / 21.94 | 4 / 7 | 0 / 3 | delivered, lost, throughput, undecoded, overlap |
| impulses-off | 3 | 79 / 79 | 68 / 75 | 11 / 4 | 18.89 / 20.83 | 8 / 4 | 4 / 0 |  |
| impulses-off | 4 | 72 / 72 | 66 / 64 | 6 / 8 | 18.33 / 17.78 | 6 / 8 | 3 / 4 | delivered, lost, throughput, undecoded, overlap |
| impulses-off | 5 | 67 / 67 | 54 / 58 | 13 / 9 | 15.0 / 16.11 | 10 / 7 | 5 / 3 |  |
| impulses-off | 6 | 76 / 76 | 72 / 72 | 4 / 4 | 20.0 / 20.0 | 4 / 4 | 0 / 0 |  |
| impulses-off | 7 | 94 / 94 | 81 / 81 | 13 / 13 | 22.5 / 22.5 | 12 / 12 | 6 / 9 | overlap |
| impulses-off | 8 | 75 / 75 | 63 / 60 | 12 / 15 | 17.5 / 16.67 | 10 / 13 | 6 / 8 | delivered, lost, throughput, undecoded, overlap |
| step-12db | 1 | 65 / 65 | 55 / 57 | 10 / 8 | 20.37 / 21.11 | 9 / 7 | 2 / 0 |  |
| step-12db | 2 | 72 / 72 | 60 / 63 | 12 / 9 | 22.22 / 23.33 | 9 / 7 | 4 / 2 |  |
| step-12db | 3 | 66 / 66 | 55 / 57 | 11 / 9 | 20.37 / 21.11 | 11 / 8 | 5 / 4 |  |
| step-12db | 4 | 59 / 59 | 51 / 53 | 8 / 6 | 18.89 / 19.63 | 7 / 5 | 2 / 1 |  |
| step-12db | 5 | 56 / 56 | 49 / 44 | 7 / 12 | 18.15 / 16.3 | 6 / 9 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| step-12db | 6 | 61 / 61 | 51 / 54 | 10 / 7 | 18.89 / 20.0 | 9 / 7 | 2 / 1 |  |
| step-12db | 7 | 78 / 78 | 70 / 66 | 8 / 12 | 25.93 / 24.44 | 8 / 12 | 2 / 6 | delivered, lost, throughput, undecoded, overlap |
| step-12db | 8 | 60 / 60 | 50 / 49 | 10 / 11 | 18.52 / 18.15 | 8 / 8 | 0 / 1 | delivered, lost, throughput, overlap |
| step-off | 1 | 65 / 65 | 58 / 58 | 7 / 7 | 21.48 / 21.48 | 6 / 6 | 2 / 1 |  |
| step-off | 2 | 72 / 72 | 65 / 67 | 7 / 5 | 24.07 / 24.81 | 6 / 4 | 2 / 0 |  |
| step-off | 3 | 66 / 66 | 59 / 59 | 7 / 7 | 21.85 / 21.85 | 7 / 6 | 4 / 4 |  |
| step-off | 4 | 59 / 59 | 54 / 54 | 5 / 5 | 20.0 / 20.0 | 4 / 4 | 2 / 1 |  |
| step-off | 5 | 56 / 56 | 49 / 44 | 7 / 12 | 18.15 / 16.3 | 6 / 8 | 2 / 4 | delivered, lost, throughput, undecoded, overlap |
| step-off | 6 | 61 / 61 | 55 / 54 | 6 / 7 | 20.37 / 20.0 | 6 / 7 | 1 / 3 | delivered, lost, throughput, undecoded, overlap |
| step-off | 7 | 78 / 78 | 71 / 70 | 7 / 8 | 26.3 / 25.93 | 7 / 8 | 3 / 4 | delivered, lost, throughput, undecoded, overlap |
| step-off | 8 | 60 / 60 | 53 / 54 | 7 / 6 | 19.63 / 20.0 | 6 / 6 | 1 / 1 |  |
| three-impulses | 1 | 76 / 76 | 46 / 48 | 30 / 28 | 12.78 / 13.33 | 28 / 28 | 9 / 14 | overlap |
| three-impulses | 2 | 89 / 89 | 50 / 51 | 39 / 38 | 13.89 / 14.17 | 35 / 34 | 20 / 15 |  |
| three-impulses | 3 | 77 / 77 | 39 / 41 | 38 / 36 | 10.83 / 11.39 | 32 / 35 | 8 / 22 | undecoded, overlap |
| three-impulses | 4 | 75 / 75 | 42 / 41 | 33 / 34 | 11.67 / 11.39 | 30 / 32 | 8 / 14 | delivered, lost, throughput, undecoded, overlap |
| three-impulses | 5 | 67 / 67 | 38 / 41 | 29 / 26 | 10.56 / 11.39 | 26 / 25 | 4 / 5 | overlap |
| three-impulses | 6 | 72 / 72 | 42 / 46 | 30 / 26 | 11.67 / 12.78 | 30 / 26 | 7 / 6 |  |
| three-impulses | 7 | 91 / 91 | 52 / 59 | 39 / 32 | 14.44 / 16.39 | 38 / 31 | 20 / 12 |  |
| three-impulses | 8 | 77 / 77 | 39 / 44 | 38 / 33 | 10.83 / 12.22 | 36 / 30 | 6 / 6 |  |
| three-off | 1 | 76 / 76 | 70 / 68 | 6 / 8 | 19.44 / 18.89 | 6 / 8 | 5 / 8 | delivered, lost, throughput, undecoded, overlap |
| three-off | 2 | 89 / 89 | 68 / 78 | 21 / 11 | 18.89 / 21.67 | 19 / 10 | 18 / 10 |  |
| three-off | 3 | 77 / 77 | 72 / 71 | 5 / 6 | 20.0 / 19.72 | 5 / 6 | 4 / 6 | delivered, lost, throughput, undecoded, overlap |
| three-off | 4 | 75 / 75 | 67 / 67 | 8 / 8 | 18.61 / 18.61 | 8 / 8 | 8 / 8 |  |
| three-off | 5 | 67 / 67 | 64 / 61 | 3 / 6 | 17.78 / 16.94 | 3 / 6 | 3 / 6 | delivered, lost, throughput, undecoded, overlap |
| three-off | 6 | 72 / 72 | 72 / 70 | 0 / 2 | 20.0 / 19.44 | 0 / 2 | 0 / 2 | delivered, lost, throughput, undecoded, overlap |
| three-off | 7 | 91 / 91 | 82 / 76 | 9 / 15 | 22.78 / 21.11 | 8 / 12 | 8 / 12 | delivered, lost, throughput, undecoded, overlap |
| three-off | 8 | 77 / 77 | 65 / 66 | 12 / 11 | 18.06 / 18.33 | 11 / 9 | 10 / 9 |  |

## Access and carrier-sense comparisons

The scenario output for every seed, with both observations wherever they differ. The fixed-number soak includes its original ninth run.

- **answer, seed 1, carrier indication**: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 26.76 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 27.06 s (delivered True)
- **answer, seed 1, detection alone**: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 26.55 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 29.13 s (delivered True)
- **answer, seed 2, carrier indication**: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.76 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 28.06 s (delivered False)
- **answer, seed 2, detection alone**: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 27.45 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 30.03 s (delivered True)
- **answer, seed 3, carrier indication**: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.86 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.76 s (delivered True)
- **answer, seed 3, detection alone**: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 28.35 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 29.13 s (delivered True)
- **answer, seed 4, carrier indication**: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 26.76 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 26.96 s (delivered True)
- **answer, seed 4, detection alone**: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 26.55 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 28.23 s (delivered True)
- **answer, seed 5, carrier indication**: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 26.86 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 27.06 s (delivered True)
- **answer, seed 5, detection alone**: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 26.55 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 29.13 s (delivered True)
- **answer, seed 6, carrier indication**: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.86 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.96 s (delivered True)
- **answer, seed 6, detection alone**: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 28.35 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 30.03 s (delivered True)
- **answer, seed 7, carrier indication**: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 27.66 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.31 s (delivered True); C's datagram queued then and started at 28.06 s (delivered False)
- **answer, seed 7, detection alone**: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 27.45 s (delivered True)
  - After: B's reply queued at 26.30 s and started at 26.30 s (delivered True); C's datagram queued then and started at 30.03 s (delivered True)
- **answer, seed 8, carrier indication**: B's reply queued at 25.40 s and started at 25.41 s (delivered True); C's datagram queued then and started at 26.86 s (delivered True) (unchanged).
- **answer, seed 8, detection alone**: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 26.55 s (delivered True)
  - After: B's reply queued at 25.40 s and started at 25.40 s (delivered True); C's datagram queued then and started at 28.23 s (delivered True)
- **exchange, seed 1, carrier indication**: first datagram at 20.00 s, last reply received at 35.43 s, 15.43 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 1, detection alone**: first datagram at 20.00 s, last reply received at 29.57 s, 9.57 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 2, carrier indication**: first datagram at 20.00 s, last reply received at 35.85 s, 15.85 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 2, detection alone**: first datagram at 20.00 s, last reply received at 30.41 s, 10.41 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 3, carrier indication**: first datagram at 20.00 s, last reply received at 35.85 s, 15.85 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 3, detection alone**: first datagram at 20.00 s, last reply received at 30.41 s, 10.41 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 4, carrier indication**: first datagram at 20.00 s, last reply received at 34.60 s, 14.60 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 4, detection alone**: first datagram at 20.00 s, last reply received at 29.57 s, 9.57 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 5, carrier indication**: first datagram at 20.00 s, last reply received at 35.85 s, 15.85 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 5, detection alone**: first datagram at 20.00 s, last reply received at 29.57 s, 9.57 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 6, carrier indication**: first datagram at 20.00 s, last reply received at 35.02 s, 15.02 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 6, detection alone**: first datagram at 20.00 s, last reply received at 30.41 s, 10.41 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 7, carrier indication**: first datagram at 20.00 s, last reply received at 35.85 s, 15.85 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 7, detection alone**: first datagram at 20.00 s, last reply received at 30.41 s, 10.41 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 8, carrier indication**: first datagram at 20.00 s, last reply received at 35.02 s, 15.02 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **exchange, seed 8, detection alone**: first datagram at 20.00 s, last reply received at 29.57 s, 9.57 s for 5 datagrams A to B and 5 B to A (A received 5, B received 5) (unchanged).
- **idle start, same moment, seed 1, carrier indication**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 20.80 s, start gap 0.00 s, collided True, both delivered False (unchanged).
- **idle start, same moment, seed 1, detection alone**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 20.80 s, start gap 0.00 s, collided True, both delivered False (unchanged).
- **idle start, same moment, seed 2, carrier indication**: A sent at 20.00 s and started at 24.17 s, B sent at 20.00 s and started at 20.80 s, start gap -3.37 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 24.27 s, B sent at 20.00 s and started at 20.80 s, start gap -3.47 s, collided True, both delivered False
- **idle start, same moment, seed 2, detection alone**: A sent at 20.00 s and started at 25.34 s, B sent at 20.00 s and started at 20.80 s, start gap -4.54 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 26.25 s, B sent at 20.00 s and started at 20.80 s, start gap -5.45 s, collided False, both delivered True
- **idle start, same moment, seed 3, carrier indication**: A sent at 20.00 s and started at 23.87 s, B sent at 20.00 s and started at 20.80 s, start gap -3.07 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 23.97 s, B sent at 20.00 s and started at 20.80 s, start gap -3.17 s, collided False, both delivered True
- **idle start, same moment, seed 3, detection alone**: A sent at 20.00 s and started at 23.67 s, B sent at 20.00 s and started at 20.80 s, start gap -2.87 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 25.34 s, B sent at 20.00 s and started at 20.80 s, start gap -4.54 s, collided False, both delivered True
- **idle start, same moment, seed 4, carrier indication**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 24.17 s, start gap 3.37 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 24.27 s, start gap 3.47 s, collided True, both delivered False
- **idle start, same moment, seed 4, detection alone**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 26.25 s, start gap 5.45 s, collided False, both delivered True (unchanged).
- **idle start, same moment, seed 5, carrier indication**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.87 s, start gap 3.07 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.97 s, start gap 3.17 s, collided False, both delivered True
- **idle start, same moment, seed 5, detection alone**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.67 s, start gap 2.87 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 25.34 s, start gap 4.54 s, collided False, both delivered True
- **idle start, same moment, seed 6, carrier indication**: A sent at 20.00 s and started at 23.87 s, B sent at 20.00 s and started at 20.80 s, start gap -3.07 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 23.97 s, B sent at 20.00 s and started at 20.80 s, start gap -3.17 s, collided False, both delivered True
- **idle start, same moment, seed 6, detection alone**: A sent at 20.00 s and started at 23.67 s, B sent at 20.00 s and started at 20.80 s, start gap -2.87 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 25.34 s, B sent at 20.00 s and started at 20.80 s, start gap -4.54 s, collided False, both delivered True
- **idle start, same moment, seed 7, carrier indication**: A sent at 20.00 s and started at 24.07 s, B sent at 20.00 s and started at 20.80 s, start gap -3.27 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 24.17 s, B sent at 20.00 s and started at 20.80 s, start gap -3.37 s, collided False, both delivered True
- **idle start, same moment, seed 7, detection alone**: A sent at 20.00 s and started at 26.25 s, B sent at 20.00 s and started at 20.80 s, start gap -5.45 s, collided False, both delivered True (unchanged).
- **idle start, same moment, seed 8, carrier indication**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.87 s, start gap 3.07 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.97 s, start gap 3.17 s, collided False, both delivered True
- **idle start, same moment, seed 8, detection alone**: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 23.67 s, start gap 2.87 s, collided False, both delivered True
  - After: A sent at 20.00 s and started at 20.80 s, B sent at 20.00 s and started at 25.34 s, start gap 4.54 s, collided False, both delivered True
- **seed 1, mean gap 9 s, detection alone**: soak: offered 85 (refused 0), transmitted 85, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 58; addressed datagrams lost on the air 24 (21 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 5 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 100, collided 25; bytes delivered by sender 1266/1659/1280; longest a station with traffic went without transmitting 8.5 s; at most in flight 1, candidates waiting 9, timers 3, queued 3; A's formats 192,29,29,27,192,26,192,31,31,31,31,31,28,192,28,20,31,20,31,20,20,20,29,29,29,29,31,192,31,20
  - After: soak: offered 85 (refused 0), transmitted 84, dropped 1 (1 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 62; addressed datagrams lost on the air 20 (17 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 6 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 94, collided 23; bytes delivered by sender 1465/2107/1232; longest a station with traffic went without transmitting 16.0 s; at most in flight 1, candidates waiting 10, timers 3, queued 3; A's formats 192,29,28,28,27,28,192,28,28,31,31,31,29,192,29,20,31,88,31,87,87,28,28,28,29,29,87,192,24,31
- **seed 2, mean gap 9 s, carrier indication**: soak: offered 73 (refused 0), transmitted 73, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 68; addressed datagrams lost on the air 5 (4 in a burst another station overlapped, 1 not); duplicates 0, delivered with no Transmitted event 0, hints 1 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 82, collided 4; bytes delivered by sender 1285/1322/971; longest a station with traffic went without transmitting 10.5 s; at most in flight 1, candidates waiting 8, timers 2, queued 2; A's formats 29,192,29,29,192,31,28,30,29,192,31,31,88,88,88,31,31,30,25,25,31,31
  - After: soak: offered 73 (refused 0), transmitted 73, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 60; addressed datagrams lost on the air 13 (10 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 5 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 88, collided 11; bytes delivered by sender 1229/1120/963; longest a station with traffic went without transmitting 11.0 s; at most in flight 1, candidates waiting 8, timers 2, queued 2; A's formats 29,192,29,29,192,31,31,30,29,192,31,30,20,20,20,31,31,30,25,25,31,31
- **seed 3, mean gap 4 s, detection alone**: soak: offered 185 (refused 0), transmitted 185, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 97; addressed datagrams lost on the air 82 (76 in a burst another station overlapped, 6 not); duplicates 0, delivered with no Transmitted event 0, hints 13 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 186, collided 84; bytes delivered by sender 1395/2009/2565; longest a station with traffic went without transmitting 9.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 4; A's formats 192,29,29,31,31,192,31,31,30,30,192,31,31,30,31,30,29,29,28,29,28,31,31,28,31,31,192,20,20,192,20,29,29,29,29,192,19,24,192,28
  - After: soak: offered 185 (refused 0), transmitted 182, dropped 3 (3 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 134; addressed datagrams lost on the air 43 (40 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 8 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 164, collided 50; bytes delivered by sender 2265/2571/3790; longest a station with traffic went without transmitting 11.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 5; A's formats 192,192,192,31,31,192,31,31,192,31,31,31,31,29,31,31,29,29,31,29,30,30,30,29,30,30,192,20,192,20,20,20,20,20,20,29,20,31,192,20
- **seed 4, mean gap 4 s, carrier indication**: soak: offered 174 (refused 1), transmitted 171, dropped 2 (2 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 123; addressed datagrams lost on the air 46 (43 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 6 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 164, collided 48; bytes delivered by sender 2356/2889/4004; longest a station with traffic went without transmitting 20.0 s; at most in flight 1, candidates waiting 10, timers 3, queued 6; A's formats 192,192,192,29,29,192,31,31,31,31,31,192,31,192,30,29,25,29,30,30,192,179,28,20,56,20,25,25,25,20,20,31,192,31,31,20,31,192,25,31
  - After: soak: offered 174 (refused 1), transmitted 171, dropped 2 (2 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 112; addressed datagrams lost on the air 55 (52 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 4 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 159, collided 58; bytes delivered by sender 2068/3411/2543; longest a station with traffic went without transmitting 16.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 6; A's formats 192,192,192,31,31,192,31,31,30,30,192,31,192,59,30,29,30,29,31,31,192,31,28,20,31,88,31,31,31,87,87,31,192,31,31,87,86,192,25,27
- **seed 5, mean gap 2 s, detection alone**: soak: offered 351 (refused 10), transmitted 333, dropped 8 (8 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 173; addressed datagrams lost on the air 141 (139 in a burst another station overlapped, 2 not); duplicates 0, delivered with no Transmitted event 0, hints 12 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 244, collided 137; bytes delivered by sender 1958/3630/4098; longest a station with traffic went without transmitting 13.5 s; at most in flight 1, candidates waiting 11, timers 3, queued 16; A's formats 192,192,192,29,29,29,29,29,29,192,192,29,29,29,31,31,31,31,31,31,29,31,31,31,23,31,31,31,31,31,31,28,28,31,28,30,28,28,27,27
  - After: soak: offered 351 (refused 1), transmitted 343, dropped 7 (7 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 240; addressed datagrams lost on the air 93 (83 in a burst another station overlapped, 10 not); duplicates 0, delivered with no Transmitted event 0, hints 5 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 207, collided 54; bytes delivered by sender 4400/4327/4498; longest a station with traffic went without transmitting 17.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 11; A's formats 192,29,29,29,29,29,192,29,29,29,29,29,29,29,29,192,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,29,29,31,29,29,31,29,31,31
- **seed 6, mean gap 3 s, detection alone**: soak: offered 238 (refused 1), transmitted 235, dropped 2 (2 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 130; addressed datagrams lost on the air 96 (92 in a burst another station overlapped, 4 not); duplicates 0, delivered with no Transmitted event 0, hints 9 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 212, collided 102; bytes delivered by sender 2639/2879/2650; longest a station with traffic went without transmitting 8.5 s; at most in flight 1, candidates waiting 11, timers 3, queued 4; A's formats 192,192,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,31,28,31,28,31,28,28,31,28,28,31,27,27,20,20,20,20,20
  - After: soak: offered 238 (refused 1), transmitted 234, dropped 3 (3 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 154; addressed datagrams lost on the air 71 (64 in a burst another station overlapped, 7 not); duplicates 0, delivered with no Transmitted event 0, hints 11 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 192, collided 62; bytes delivered by sender 2968/3042/3074; longest a station with traffic went without transmitting 9.0 s; at most in flight 1, candidates waiting 11, timers 3, queued 6; A's formats 192,192,31,29,29,29,31,31,31,31,31,31,31,31,30,30,30,31,30,30,31,31,29,29,31,29,29,31,29,29,29,31,31,31,31,88,88,88,88,88
- **seed 7, mean gap 3 s, carrier indication**: soak: offered 239 (refused 1), transmitted 234, dropped 4 (4 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 137; addressed datagrams lost on the air 90 (86 in a burst another station overlapped, 4 not); duplicates 0, delivered with no Transmitted event 0, hints 8 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 186, collided 78; bytes delivered by sender 3248/2187/4220; longest a station with traffic went without transmitting 14.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 6; A's formats 29,29,29,31,31,31,31,31,31,31,192,31,31,31,192,31,31,30,29,192,30,30,29,29,192,31,29,29,31,29,31,31,31,31,192,88,88,88,88,31
  - After: soak: offered 239 (refused 1), transmitted 234, dropped 4 (4 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 99; addressed datagrams lost on the air 124 (120 in a burst another station overlapped, 4 not); duplicates 0, delivered with no Transmitted event 0, hints 10 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 187, collided 104; bytes delivered by sender 2474/1692/2920; longest a station with traffic went without transmitting 15.0 s; at most in flight 1, candidates waiting 11, timers 3, queued 7; A's formats 29,29,29,31,29,31,31,31,31,31,31,192,31,31,31,192,31,31,29,192,30,29,29,30,192,28,28,30,30,28,31,31,31,31,192,20,20,20,20,31
- **seed 8, mean gap 6 s, detection alone**: soak: offered 115 (refused 0), transmitted 115, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 79; addressed datagrams lost on the air 35 (32 in a burst another station overlapped, 3 not); duplicates 0, delivered with no Transmitted event 0, hints 11 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 130, collided 47; bytes delivered by sender 982/2229/1521; longest a station with traffic went without transmitting 10.5 s; at most in flight 1, candidates waiting 10, timers 3, queued 3; A's formats 192,192,192,31,31,31,31,31,29,31,29,29,31,31,29,30,20,20,20,19,29,19,19,19,19,31,31,28,31,192,31,28,31,31,31,31
  - After: soak: offered 115 (refused 0), transmitted 115, dropped 0 (0 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 84; addressed datagrams lost on the air 30 (28 in a burst another station overlapped, 2 not); duplicates 0, delivered with no Transmitted event 0, hints 5 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 122, collided 38; bytes delivered by sender 1380/2233/1642; longest a station with traffic went without transmitting 9.0 s; at most in flight 1, candidates waiting 11, timers 3, queued 3; A's formats 192,192,28,31,31,31,31,31,29,31,29,29,31,31,29,31,20,20,20,88,30,30,31,88,88,31,31,87,31,192,30,87,87,30,30,87
- **seed 9, mean gap 6 s, carrier indication**: soak: offered 111 (refused 0), transmitted 107, dropped 4 (4 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 73; addressed datagrams lost on the air 32 (31 in a burst another station overlapped, 1 not); duplicates 0, delivered with no Transmitted event 0, hints 3 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 118, collided 39; bytes delivered by sender 1484/1893/1339; longest a station with traffic went without transmitting 21.0 s; at most in flight 2, candidates waiting 11, timers 3, queued 4; A's formats 29,192,28,27,27,29,31,28,31,31,31,31,31,192,31,192,19,19,28,29,30,29,31,31,31,31,31,31,31,31
  - After: soak: offered 111 (refused 0), transmitted 110, dropped 1 (1 cancelled by the host, 0 no longer fit after the format fell), still queued 0, delivered 82; addressed datagrams lost on the air 27 (26 in a burst another station overlapped, 1 not); duplicates 0, delivered with no Transmitted event 0, hints 1 (wrong 0), path reports with no burst or report to explain them 0, ordinary datagrams reordered 0, log clocks going backwards 0; bursts 115, collided 28; bytes delivered by sender 2175/2432/1772; longest a station with traffic went without transmitting 11.5 s; at most in flight 1, candidates waiting 11, timers 3, queued 4; A's formats 29,29,31,29,27,31,192,31,31,29,31,31,31,31,31,192,31,192,87,87,87,29,31,29,31,31,31,31,31,31,30,31
- **soak, carrier sense, seed 1**: delivered 76, lost 8 of which overlapped 5, bursts 93, collided 6, notice median 9 ms longest 331 ms (168 counted, 7 not noticed before the burst ended)
  - After: delivered 78, lost 7 of which overlapped 4, bursts 93, collided 6, notice median 9 ms longest 419 ms (169 counted, 7 not noticed before the burst ended)
- **soak, carrier sense, seed 2**: delivered 68, lost 5 of which overlapped 2, bursts 85, collided 2, notice median 9 ms longest 338 ms (154 counted, 12 not noticed before the burst ended)
  - After: delivered 69, lost 4 of which overlapped 2, bursts 88, collided 4, notice median 9 ms longest 338 ms (166 counted, 4 not noticed before the burst ended)
- **soak, carrier sense, seed 3**: delivered 69, lost 6 of which overlapped 0, bursts 87, collided 0, notice median 9 ms longest 11 ms (154 counted, 15 not noticed before the burst ended)
  - After: delivered 69, lost 6 of which overlapped 0, bursts 87, collided 0, notice median 9 ms longest 313 ms (159 counted, 9 not noticed before the burst ended)
- **soak, carrier sense, seed 4**: delivered 65, lost 8 of which overlapped 4, bursts 85, collided 6, notice median 9 ms longest 419 ms (147 counted, 17 not noticed before the burst ended)
  - After: delivered 67, lost 7 of which overlapped 3, bursts 85, collided 6, notice median 9 ms longest 10 ms (146 counted, 17 not noticed before the burst ended)
- **soak, carrier sense, seed 5**: delivered 74, lost 6 of which overlapped 2, bursts 95, collided 3, notice median 9 ms longest 320 ms (167 counted, 13 not noticed before the burst ended)
  - After: delivered 73, lost 6 of which overlapped 2, bursts 91, collided 5, notice median 9 ms longest 10 ms (160 counted, 13 not noticed before the burst ended)
- **soak, carrier sense, seed 6**: delivered 65, lost 11 of which overlapped 7, bursts 85, collided 7, notice median 9 ms longest 153 ms (143 counted, 19 not noticed before the burst ended)
  - After: delivered 68, lost 9 of which overlapped 5, bursts 83, collided 5, notice median 9 ms longest 104 ms (143 counted, 12 not noticed before the burst ended)
- **soak, carrier sense, seed 7**: delivered 74, lost 6 of which overlapped 2, bursts 91, collided 4, notice median 9 ms longest 93 ms (168 counted, 10 not noticed before the burst ended)
  - After: delivered 76, lost 4 of which overlapped 0, bursts 93, collided 0, notice median 9 ms longest 273 ms (174 counted, 10 not noticed before the burst ended)
- **soak, carrier sense, seed 8**: delivered 72, lost 8 of which overlapped 5, bursts 92, collided 6, notice median 9 ms longest 174 ms (167 counted, 3 not noticed before the burst ended)
  - After: delivered 73, lost 7 of which overlapped 4, bursts 92, collided 4, notice median 9 ms longest 170 ms (169 counted, 3 not noticed before the burst ended)
- **soak, detection alone, seed 1**: delivered 63, lost 20 of which overlapped 17, bursts 98, collided 22, notice median 237 ms longest 530 ms (92 counted, 83 not noticed before the burst ended)
  - After: delivered 60, lost 24 of which overlapped 21, bursts 93, collided 19, notice median 252 ms longest 570 ms (99 counted, 70 not noticed before the burst ended)
- **soak, detection alone, seed 2**: delivered 55, lost 18 of which overlapped 15, bursts 89, collided 17, notice median 239 ms longest 568 ms (83 counted, 81 not noticed before the burst ended)
  - After: delivered 58, lost 15 of which overlapped 11, bursts 90, collided 13, notice median 243 ms longest 568 ms (71 counted, 99 not noticed before the burst ended)
- **soak, detection alone, seed 3**: delivered 65, lost 10 of which overlapped 4, bursts 89, collided 6, notice median 260 ms longest 573 ms (78 counted, 92 not noticed before the burst ended)
  - After: delivered 64, lost 12 of which overlapped 6, bursts 92, collided 13, notice median 253 ms longest 573 ms (78 counted, 92 not noticed before the burst ended)
- **soak, detection alone, seed 4**: delivered 56, lost 16 of which overlapped 14, bursts 89, collided 21, notice median 253 ms longest 523 ms (93 counted, 67 not noticed before the burst ended)
  - After: delivered 65, lost 6 of which overlapped 2, bursts 85, collided 6, notice median 282 ms longest 562 ms (77 counted, 81 not noticed before the burst ended)
- **soak, detection alone, seed 5**: delivered 73, lost 6 of which overlapped 2, bursts 93, collided 2, notice median 295 ms longest 572 ms (75 counted, 105 not noticed before the burst ended)
  - After: delivered 64, lost 16 of which overlapped 12, bursts 93, collided 15, notice median 272 ms longest 572 ms (77 counted, 98 not noticed before the burst ended)
- **soak, detection alone, seed 6**: delivered 61, lost 15 of which overlapped 9, bursts 94, collided 15, notice median 214 ms longest 491 ms (71 counted, 104 not noticed before the burst ended)
  - After: delivered 58, lost 19 of which overlapped 17, bursts 84, collided 16, notice median 214 ms longest 557 ms (71 counted, 84 not noticed before the burst ended)
- **soak, detection alone, seed 7**: delivered 69, lost 10 of which overlapped 6, bursts 95, collided 9, notice median 242 ms longest 540 ms (85 counted, 98 not noticed before the burst ended)
  - After: delivered 67, lost 13 of which overlapped 9, bursts 95, collided 10, notice median 256 ms longest 574 ms (80 counted, 102 not noticed before the burst ended)
- **soak, detection alone, seed 8**: delivered 63, lost 17 of which overlapped 13, bursts 91, collided 18, notice median 241 ms longest 575 ms (84 counted, 85 not noticed before the burst ended)
  - After: delivered 68, lost 12 of which overlapped 8, bursts 92, collided 13, notice median 242 ms longest 469 ms (74 counted, 100 not noticed before the burst ended)
- **three all hear all, seed 1**: collided bursts 14 with a carrier indication, 6 with detection alone
  - After: collided bursts 11 with a carrier indication, 4 with detection alone
- **three all hear all, seed 2**: collided bursts 0 with a carrier indication, 5 with detection alone
  - After: collided bursts 9 with a carrier indication, 7 with detection alone
- **three all hear all, seed 3**: collided bursts 4 with a carrier indication, 6 with detection alone
  - After: collided bursts 10 with a carrier indication, 7 with detection alone
- **three all hear all, seed 4**: collided bursts 4 with a carrier indication, 9 with detection alone
  - After: collided bursts 10 with a carrier indication, 8 with detection alone
- **three all hear all, seed 5**: collided bursts 12 with a carrier indication, 14 with detection alone
  - After: collided bursts 10 with a carrier indication, 11 with detection alone
- **three all hear all, seed 6**: collided bursts 4 with a carrier indication, 12 with detection alone
  - After: collided bursts 8 with a carrier indication, 7 with detection alone
- **three all hear all, seed 7**: collided bursts 2 with a carrier indication, 15 with detection alone
  - After: collided bursts 6 with a carrier indication, 11 with detection alone
- **three all hear all, seed 8**: collided bursts 4 with a carrier indication, 3 with detection alone
  - After: collided bursts 7 with a carrier indication, 6 with detection alone
- **three stations, carrier sense, seed 1**: delivered 18/18 (first try 16), collided bursts 0 of 22, notice median 9 ms longest 311 ms (38 counted, 4 not noticed before the burst ended)
  - After: delivered 18/18 (first try 18), collided bursts 0 of 20, notice median 9 ms longest 250 ms (33 counted, 4 not noticed before the burst ended)
- **three stations, carrier sense, seed 2**: delivered 18/18 (first try 15), collided bursts 9 of 29, notice median 9 ms longest 419 ms (40 counted, 6 not noticed before the burst ended)
  - After: delivered 18/18 (first try 16), collided bursts 2 of 24, notice median 9 ms longest 195 ms (34 counted, 8 not noticed before the burst ended)
- **three stations, carrier sense, seed 3**: delivered 18/18 (first try 16), collided bursts 0 of 22, notice median 10 ms longest 93 ms (34 counted, 5 not noticed before the burst ended)
  - After: delivered 18/18 (first try 16), collided bursts 0 of 22, notice median 10 ms longest 333 ms (35 counted, 4 not noticed before the burst ended)
- **three stations, carrier sense, seed 4**: delivered 18/18 (first try 13), collided bursts 4 of 27, notice median 10 ms longest 80 ms (40 counted, 6 not noticed before the burst ended)
  - After: delivered 18/18 (first try 14), collided bursts 8 of 26, notice median 9 ms longest 11 ms (38 counted, 8 not noticed before the burst ended)
- **three stations, carrier sense, seed 5**: delivered 18/18 (first try 11), collided bursts 5 of 28, notice median 9 ms longest 157 ms (42 counted, 9 not noticed before the burst ended)
  - After: delivered 18/18 (first try 15), collided bursts 3 of 24, notice median 9 ms longest 511 ms (31 counted, 7 not noticed before the burst ended)
- **three stations, carrier sense, seed 6**: delivered 18/18 (first try 14), collided bursts 2 of 22, notice median 10 ms longest 313 ms (41 counted, 1 not noticed before the burst ended)
  - After: delivered 18/18 (first try 15), collided bursts 4 of 24, notice median 9 ms longest 237 ms (37 counted, 7 not noticed before the burst ended)
- **three stations, carrier sense, seed 7**: delivered 18/18 (first try 17), collided bursts 0 of 23, notice median 9 ms longest 93 ms (34 counted, 8 not noticed before the burst ended)
  - After: delivered 18/18 (first try 17), collided bursts 0 of 21, notice median 10 ms longest 93 ms (33 counted, 8 not noticed before the burst ended)
- **three stations, carrier sense, seed 8**: delivered 18/18 (first try 14), collided bursts 4 of 23, notice median 9 ms longest 419 ms (33 counted, 8 not noticed before the burst ended)
  - After: delivered 18/18 (first try 13), collided bursts 4 of 25, notice median 10 ms longest 419 ms (37 counted, 3 not noticed before the burst ended)
- **three stations, detection alone, seed 1**: delivered 18/18 (first try 6), collided bursts 22 of 43, notice median 185 ms longest 533 ms (34 counted, 36 not noticed before the burst ended)
  - After: delivered 18/18 (first try 11), collided bursts 8 of 27, notice median 194 ms longest 326 ms (23 counted, 25 not noticed before the burst ended)
- **three stations, detection alone, seed 2**: delivered 18/18 (first try 12), collided bursts 6 of 30, notice median 100 ms longest 475 ms (21 counted, 27 not noticed before the burst ended)
  - After: delivered 18/18 (first try 12), collided bursts 7 of 32, notice median 93 ms longest 475 ms (21 counted, 34 not noticed before the burst ended)
- **three stations, detection alone, seed 3**: delivered 18/18 (first try 14), collided bursts 7 of 26, notice median 303 ms longest 503 ms (15 counted, 29 not noticed before the burst ended)
  - After: delivered 18/18 (first try 14), collided bursts 8 of 24, notice median 53 ms longest 502 ms (17 counted, 27 not noticed before the burst ended)
- **three stations, detection alone, seed 4**: delivered 18/18 (first try 12), collided bursts 13 of 36, notice median 160 ms longest 594 ms (33 counted, 28 not noticed before the burst ended)
  - After: delivered 18/18 (first try 11), collided bursts 10 of 31, notice median 261 ms longest 594 ms (35 counted, 23 not noticed before the burst ended)
- **three stations, detection alone, seed 5**: delivered 18/18 (first try 5), collided bursts 20 of 43, notice median 196 ms longest 577 ms (34 counted, 37 not noticed before the burst ended)
  - After: delivered 18/18 (first try 16), collided bursts 4 of 20, notice median 196 ms longest 577 ms (17 counted, 19 not noticed before the burst ended)
- **three stations, detection alone, seed 6**: delivered 18/18 (first try 16), collided bursts 3 of 20, notice median 304 ms longest 501 ms (21 counted, 14 not noticed before the burst ended)
  - After: delivered 18/18 (first try 16), collided bursts 2 of 22, notice median 311 ms longest 501 ms (16 counted, 25 not noticed before the burst ended)
- **three stations, detection alone, seed 7**: delivered 18/18 (first try 6), collided bursts 14 of 38, notice median 226 ms longest 545 ms (40 counted, 27 not noticed before the burst ended)
  - After: delivered 18/18 (first try 14), collided bursts 6 of 23, notice median 220 ms longest 512 ms (20 counted, 16 not noticed before the burst ended)
- **three stations, detection alone, seed 8**: delivered 18/18 (first try 15), collided bursts 9 of 26, notice median 233 ms longest 430 ms (22 counted, 17 not noticed before the burst ended)
  - After: delivered 18/18 (first try 15), collided bursts 6 of 22, notice median 222 ms longest 430 ms (21 counted, 16 not noticed before the burst ended)
- **two stations, carrier sense, seed 1**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 2**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 3**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 4**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended)
  - After: delivered 2/2, overlapping transmissions 0, notice median 9 ms longest 9 ms (2 counted, 1 not noticed before the burst ended)
- **two stations, carrier sense, seed 5**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 6**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 7**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, carrier sense, seed 8**: delivered 2/2, overlapping transmissions 0, notice median 10 ms longest 10 ms (2 counted, 1 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 1**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 2**: delivered 0/2, overlapping transmissions 1, notice median 126 ms longest 126 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 3**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 4**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 5**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 6**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 7**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
- **two stations, detection alone, seed 8**: delivered 0/2, overlapping transmissions 1, notice median 200 ms longest 200 ms (1 counted, 0 not noticed before the burst ended) (unchanged).
