# Baseline by seed after the answer rule (#901)

29 November 2026: the same 17 scenarios over seeds 1 to 8, run on library 0.3.8 (after packet-net/pdn-soundmodem#901; #902 was already built by the reply turn of #986). The before figures are in channel-sharing-baseline-by-seed-after-899.md and the totals are side by side in channel-sharing.md, "After the answer rule (#901, #902)".

Columns: datagrams offered, delivered, dropped; useful throughput in bytes a second; airtime at the slowest, slow, middle and fast formats in percent; data bursts sent; bursts not decoded; of those by cause (path too weak / another station / fade / impulse / none); falls to the slowest format and how many had no weak-signal cause; silences counted; addresses lost.

## Control: a steady good path, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 76 | 0 | 21.1 | 4/0/0/27 | 73 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 79 | 0 | 21.9 | 4/0/0/27 | 69 | 7 | 3/3/0/0/1 | 0 (0) | 0 | 0 |
| 3 | 79 | 75 | 0 | 20.8 | 4/0/0/26 | 70 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 72 | 64 | 0 | 17.8 | 4/0/2/23 | 65 | 8 | 4/4/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 58 | 0 | 16.1 | 4/0/2/20 | 57 | 7 | 3/3/0/0/1 | 0 (0) | 1 | 0 |
| 6 | 76 | 72 | 0 | 20.0 | 4/0/0/26 | 70 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 94 | 81 | 0 | 22.5 | 4/0/0/31 | 85 | 12 | 2/9/0/0/1 | 0 (0) | 2 | 0 |
| 8 | 75 | 60 | 0 | 16.7 | 4/0/0/24 | 61 | 13 | 5/8/0/0/0 | 0 (0) | 2 | 0 |

## Light impulses: 0.5 a second, 6 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 67 | 0 | 18.6 | 4/0/4/25 | 73 | 11 | 4/3/0/4/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 76 | 0 | 21.1 | 4/0/3/24 | 69 | 9 | 4/0/0/5/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 66 | 0 | 18.3 | 4/0/5/23 | 71 | 12 | 2/5/0/5/0 | 0 (0) | 1 | 0 |
| 4 | 72 | 62 | 0 | 17.2 | 4/0/4/23 | 67 | 10 | 4/4/0/2/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 54 | 0 | 15.0 | 4/0/7/16 | 53 | 10 | 1/3/0/5/1 | 0 (0) | 1 | 0 |
| 6 | 76 | 64 | 0 | 17.8 | 4/0/8/20 | 69 | 12 | 1/3/0/6/2 | 0 (0) | 0 | 0 |
| 7 | 94 | 81 | 0 | 22.5 | 4/0/2/30 | 84 | 11 | 0/6/0/5/0 | 0 (0) | 0 | 0 |
| 8 | 75 | 53 | 0 | 14.7 | 4/0/6/20 | 60 | 19 | 2/12/0/5/0 | 0 (0) | 3 | 0 |

## Moderate impulses: 2 a second, 10 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 61 | 0 | 16.9 | 4/0/20/14 | 72 | 16 | 0/6/0/10/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 68 | 0 | 18.9 | 4/0/24/12 | 73 | 16 | 0/3/0/12/1 | 0 (0) | 0 | 0 |
| 3 | 79 | 61 | 0 | 16.9 | 4/0/22/10 | 69 | 17 | 0/9/0/8/0 | 0 (0) | 1 | 0 |
| 4 | 72 | 57 | 0 | 15.8 | 4/0/17/15 | 66 | 14 | 0/4/0/10/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 50 | 0 | 13.9 | 4/0/15/14 | 56 | 14 | 0/2/0/12/0 | 0 (0) | 0 | 0 |
| 6 | 76 | 55 | 0 | 15.3 | 9/0/13/18 | 68 | 20 | 0/5/0/14/1 | 0 (0) | 0 | 0 |
| 7 | 94 | 72 | 0 | 20.0 | 4/0/22/19 | 82 | 19 | 1/6/0/12/0 | 0 (0) | 1 | 0 |
| 8 | 75 | 48 | 0 | 13.3 | 4/0/15/14 | 60 | 20 | 0/10/0/10/0 | 0 (0) | 2 | 0 |

## Heavy impulses: 8 a second, 16 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 42 | 0 | 11.7 | 17/140/34/0 | 68 | 30 | 0/9/0/21/0 | 0 (0) | 3 | 0 |
| 2 | 87 | 61 | 0 | 16.9 | 56/98/30/0 | 79 | 22 | 0/5/0/17/0 | 4 (4) | 0 | 0 |
| 3 | 79 | 50 | 0 | 13.9 | 14/98/32/0 | 67 | 22 | 0/8/0/14/0 | 0 (0) | 1 | 0 |
| 4 | 72 | 46 | 0 | 12.8 | 4/44/48/0 | 64 | 22 | 0/1/0/21/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 40 | 0 | 11.1 | 36/69/24/0 | 58 | 23 | 0/8/0/15/0 | 1 (1) | 2 | 0 |
| 6 | 76 | 57 | 0 | 15.8 | 22/100/30/0 | 71 | 17 | 0/5/0/12/0 | 1 (1) | 0 | 0 |
| 7 | 94 | 63 | 0 | 17.5 | 44/108/44/0 | 76 | 25 | 0/10/0/15/0 | 2 (2) | 1 | 0 |
| 8 | 75 | 46 | 0 | 12.8 | 4/35/49/0 | 62 | 23 | 0/5/0/18/0 | 0 (0) | 3 | 0 |

## Control: a steady good path, no flutter

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 37 | 0 | 20.6 | 4/0/0/13 | 37 | 6 | 1/3/0/0/2 | 0 (0) | 0 | 0 |
| 2 | 38 | 28 | 0 | 15.6 | 4/0/0/11 | 30 | 8 | 5/3/0/0/0 | 0 (0) | 2 | 0 |
| 3 | 30 | 27 | 0 | 15.0 | 4/0/0/10 | 27 | 3 | 2/0/0/0/1 | 0 (0) | 1 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 4/0/0/12 | 33 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 28 | 0 | 15.6 | 4/0/0/10 | 26 | 4 | 1/1/0/0/2 | 0 (0) | 1 | 0 |
| 6 | 39 | 36 | 0 | 20.0 | 4/0/0/13 | 35 | 3 | 3/0/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 45 | 0 | 25.0 | 4/0/0/16 | 42 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 35 | 0 | 19.4 | 4/0/0/10 | 27 | 3 | 3/0/0/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 34 | 0 | 18.9 | 4/0/4/11 | 37 | 8 | 1/4/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 25 | 0 | 13.9 | 4/0/2/10 | 30 | 11 | 2/4/5/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 4/0/4/7 | 27 | 5 | 2/0/2/0/1 | 0 (0) | 1 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 4/0/6/8 | 33 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 27 | 0 | 15.0 | 4/0/0/10 | 26 | 5 | 2/1/0/0/2 | 0 (0) | 0 | 0 |
| 6 | 39 | 31 | 0 | 17.2 | 4/0/5/9 | 35 | 7 | 3/0/2/0/2 | 0 (0) | 0 | 0 |
| 7 | 49 | 38 | 0 | 21.1 | 4/0/7/12 | 41 | 7 | 3/0/3/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 29 | 0 | 16.1 | 4/0/4/8 | 27 | 8 | 2/0/6/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 33 | 0 | 18.3 | 4/0/5/11 | 37 | 9 | 1/5/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 25 | 0 | 13.9 | 4/0/4/8 | 30 | 11 | 3/4/4/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 4/5/4/7 | 28 | 5 | 1/1/2/0/1 | 0 (0) | 1 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 4/0/6/8 | 33 | 6 | 3/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 27 | 0 | 15.0 | 4/0/0/10 | 26 | 5 | 2/1/0/0/2 | 0 (0) | 0 | 0 |
| 6 | 39 | 33 | 0 | 18.3 | 4/0/6/9 | 36 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 42 | 0 | 23.3 | 4/0/6/11 | 40 | 5 | 3/0/2/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 33 | 0 | 18.3 | 4/0/7/6 | 27 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 34 | 0 | 18.9 | 4/0/3/11 | 37 | 8 | 1/3/3/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 25 | 0 | 13.9 | 4/0/4/8 | 30 | 11 | 3/4/3/0/1 | 0 (0) | 0 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 4/0/4/7 | 27 | 6 | 1/0/3/0/2 | 0 (0) | 1 | 0 |
| 4 | 35 | 27 | 0 | 15.0 | 4/0/4/9 | 33 | 8 | 2/0/5/0/1 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 4/0/2/8 | 26 | 6 | 2/1/1/0/2 | 0 (0) | 0 | 0 |
| 6 | 39 | 25 | 0 | 13.9 | 4/0/3/11 | 35 | 12 | 2/5/4/0/1 | 0 (0) | 3 | 0 |
| 7 | 49 | 43 | 0 | 23.9 | 4/0/4/13 | 40 | 6 | 2/2/2/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 30 | 0 | 16.7 | 4/0/6/6 | 27 | 7 | 3/0/4/0/0 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 35 | 0 | 19.4 | 4/0/5/10 | 37 | 8 | 2/3/2/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 27 | 0 | 15.0 | 4/0/5/7 | 30 | 9 | 2/4/3/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 4/0/5/6 | 27 | 5 | 1/1/1/0/2 | 0 (0) | 1 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 4/0/4/9 | 33 | 6 | 2/0/4/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 26 | 0 | 14.4 | 4/0/2/8 | 26 | 5 | 1/1/1/0/2 | 0 (0) | 1 | 0 |
| 6 | 39 | 26 | 0 | 14.4 | 4/0/5/9 | 35 | 11 | 2/5/3/0/1 | 0 (0) | 3 | 0 |
| 7 | 49 | 43 | 0 | 23.9 | 4/0/5/12 | 40 | 6 | 2/2/2/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 33 | 0 | 18.3 | 4/0/6/6 | 27 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 35 | 0 | 19.4 | 4/0/5/10 | 37 | 8 | 2/4/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 26 | 0 | 14.4 | 4/0/4/8 | 30 | 10 | 3/5/2/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 4/0/6/6 | 27 | 5 | 1/1/1/0/2 | 0 (0) | 1 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 4/0/5/8 | 33 | 6 | 2/0/4/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 26 | 0 | 14.4 | 4/0/2/8 | 26 | 5 | 1/1/1/0/2 | 0 (0) | 1 | 0 |
| 6 | 39 | 31 | 0 | 17.2 | 4/0/5/10 | 34 | 6 | 2/0/4/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 42 | 0 | 23.3 | 4/0/4/13 | 40 | 7 | 4/1/2/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 32 | 0 | 17.8 | 4/0/4/7 | 27 | 5 | 3/0/2/0/0 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 36 | 0 | 20.0 | 4/5/4/10 | 37 | 7 | 1/4/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 28 | 0 | 15.6 | 4/0/5/7 | 30 | 8 | 2/4/2/0/0 | 0 (0) | 1 | 0 |
| 3 | 30 | 27 | 0 | 15.0 | 4/0/5/6 | 27 | 3 | 1/0/1/0/1 | 0 (0) | 1 | 0 |
| 4 | 35 | 28 | 0 | 15.6 | 4/0/8/7 | 32 | 7 | 2/0/5/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 26 | 0 | 14.4 | 4/0/3/8 | 26 | 5 | 1/1/1/0/2 | 0 (0) | 1 | 0 |
| 6 | 39 | 33 | 0 | 18.3 | 13/0/4/9 | 34 | 5 | 2/0/3/0/0 | 1 (1) | 0 | 0 |
| 7 | 49 | 45 | 0 | 25.0 | 4/0/5/12 | 40 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |
| 8 | 38 | 32 | 0 | 17.8 | 4/0/7/6 | 27 | 5 | 3/0/2/0/0 | 0 (0) | 0 | 0 |

## Control: a steady good path, no step

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 58 | 0 | 21.5 | 4/0/0/22 | 59 | 6 | 4/1/0/0/1 | 0 (0) | 0 | 0 |
| 2 | 72 | 67 | 0 | 24.8 | 4/0/0/21 | 56 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 66 | 59 | 0 | 21.9 | 4/0/1/21 | 56 | 6 | 1/4/0/0/1 | 0 (0) | 1 | 0 |
| 4 | 59 | 54 | 0 | 20.0 | 4/0/1/19 | 52 | 4 | 2/1/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 56 | 44 | 0 | 16.3 | 4/0/0/18 | 46 | 8 | 4/4/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 61 | 54 | 0 | 20.0 | 4/0/0/21 | 55 | 7 | 3/3/0/0/1 | 0 (0) | 0 | 0 |
| 7 | 78 | 70 | 0 | 25.9 | 4/0/0/25 | 66 | 8 | 4/4/0/0/0 | 0 (0) | 0 | 0 |
| 8 | 60 | 54 | 0 | 20.0 | 4/0/0/18 | 47 | 6 | 4/1/0/0/1 | 0 (0) | 0 | 0 |

## The path loses 12 dB at 90 s and gets it back at 150 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 57 | 0 | 21.1 | 4/0/17/14 | 61 | 7 | 6/0/0/0/1 | 0 (0) | 0 | 0 |
| 2 | 72 | 63 | 0 | 23.3 | 4/0/16/13 | 56 | 7 | 5/2/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 66 | 57 | 0 | 21.1 | 4/0/18/12 | 57 | 8 | 3/4/0/0/1 | 0 (0) | 1 | 0 |
| 4 | 59 | 53 | 0 | 19.6 | 4/0/15/12 | 52 | 5 | 3/1/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 56 | 44 | 0 | 16.3 | 4/0/13/12 | 48 | 9 | 5/4/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 61 | 54 | 0 | 20.0 | 4/0/14/13 | 56 | 7 | 5/1/0/0/1 | 0 (0) | 0 | 0 |
| 7 | 78 | 66 | 0 | 24.4 | 4/0/13/18 | 65 | 12 | 6/6/0/0/0 | 0 (0) | 0 | 0 |
| 8 | 60 | 49 | 0 | 18.1 | 4/0/8/14 | 46 | 8 | 6/1/0/0/1 | 0 (0) | 0 | 0 |

## Control: three stations that all hear each other, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 68 | 0 | 18.9 | 13/0/0/28 | 74 | 8 | 0/8/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 89 | 78 | 0 | 21.7 | 9/0/0/30 | 78 | 10 | 0/10/0/0/0 | 0 (0) | 1 | 0 |
| 3 | 77 | 71 | 0 | 19.7 | 9/0/0/27 | 71 | 6 | 0/6/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 75 | 67 | 0 | 18.6 | 13/0/0/25 | 68 | 8 | 0/8/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 61 | 0 | 16.9 | 4/0/0/24 | 61 | 6 | 0/6/0/0/0 | 0 (0) | 2 | 0 |
| 6 | 72 | 70 | 0 | 19.4 | 9/0/0/26 | 70 | 2 | 0/2/0/0/0 | 0 (0) | 1 | 0 |
| 7 | 91 | 76 | 0 | 21.1 | 22/0/0/30 | 84 | 12 | 0/12/0/0/0 | 0 (0) | 3 | 0 |
| 8 | 77 | 66 | 0 | 18.3 | 9/0/0/27 | 70 | 9 | 0/9/0/0/0 | 0 (0) | 1 | 0 |

## Three stations that all hear each other, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 48 | 0 | 13.3 | 27/26/23/13 | 74 | 28 | 0/14/0/14/0 | 1 (1) | 7 | 0 |
| 2 | 89 | 49 | 0 | 13.6 | 27/26/29/9 | 77 | 34 | 2/15/0/17/0 | 1 (1) | 8 | 0 |
| 3 | 77 | 41 | 0 | 11.4 | 18/112/14/9 | 72 | 34 | 0/15/0/19/0 | 1 (1) | 12 | 1 |
| 4 | 75 | 41 | 0 | 11.4 | 35/9/26/12 | 67 | 32 | 0/14/0/18/0 | 1 (1) | 5 | 0 |
| 5 | 67 | 41 | 0 | 11.4 | 9/6/15/16 | 61 | 25 | 0/5/0/20/0 | 1 (1) | 8 | 1 |
| 6 | 72 | 46 | 0 | 12.8 | 9/18/16/17 | 70 | 26 | 0/6/0/20/0 | 0 (0) | 6 | 0 |
| 7 | 91 | 59 | 0 | 16.4 | 26/60/26/11 | 83 | 31 | 1/12/0/18/0 | 1 (1) | 5 | 1 |
| 8 | 77 | 43 | 0 | 11.9 | 18/0/8/24 | 70 | 31 | 0/9/0/22/0 | 1 (1) | 11 | 2 |

## Control: a hidden station, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 83 | 0 | 23.1 | 9/0/0/34 | 91 | 13 | 0/13/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 110 | 102 | 0 | 28.3 | 9/0/0/34 | 92 | 7 | 0/6/0/0/1 | 0 (0) | 1 | 0 |
| 3 | 100 | 94 | 0 | 26.1 | 9/0/0/34 | 89 | 6 | 0/5/0/0/1 | 0 (0) | 0 | 0 |
| 4 | 106 | 99 | 0 | 27.5 | 9/0/0/35 | 96 | 5 | 0/5/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 89 | 82 | 0 | 22.8 | 9/0/0/29 | 79 | 6 | 0/6/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 96 | 94 | 0 | 26.1 | 9/0/0/31 | 86 | 2 | 0/0/0/0/2 | 0 (0) | 1 | 0 |
| 7 | 113 | 94 | 0 | 26.1 | 9/0/0/38 | 101 | 14 | 0/13/0/0/1 | 0 (0) | 2 | 0 |
| 8 | 94 | 84 | 0 | 23.3 | 30/0/0/28 | 81 | 8 | 0/8/0/0/0 | 0 (0) | 3 | 0 |

## A hidden station, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 60 | 0 | 16.7 | 9/0/17/25 | 91 | 37 | 0/19/0/18/0 | 0 (0) | 1 | 0 |
| 2 | 110 | 80 | 0 | 22.2 | 9/0/15/29 | 94 | 27 | 0/8/0/18/1 | 0 (0) | 1 | 0 |
| 3 | 100 | 68 | 0 | 18.9 | 9/0/20/26 | 90 | 29 | 0/7/0/22/0 | 0 (0) | 1 | 0 |
| 4 | 106 | 76 | 0 | 21.1 | 9/0/16/28 | 96 | 26 | 0/9/0/17/0 | 0 (0) | 0 | 0 |
| 5 | 89 | 54 | 0 | 15.0 | 9/0/8/26 | 76 | 30 | 0/12/0/18/0 | 0 (0) | 1 | 0 |
| 6 | 96 | 64 | 0 | 17.8 | 13/0/22/17 | 85 | 27 | 0/11/0/16/0 | 0 (0) | 1 | 0 |
| 7 | 113 | 68 | 0 | 18.9 | 9/6/23/24 | 101 | 40 | 0/18/0/20/2 | 0 (0) | 2 | 0 |
| 8 | 94 | 61 | 0 | 16.9 | 30/0/20/19 | 81 | 28 | 0/11/0/17/0 | 0 (0) | 5 | 0 |

