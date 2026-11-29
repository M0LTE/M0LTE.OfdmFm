# Baseline by seed after the first access rule (#899)

28 November 2026: the same 17 scenarios over seeds 1 to 8, run again with the random wait before ordinary traffic counted from when each request became ready and with the station just spoken to answering first (packet-net/pdn-soundmodem#899), on library 0.3.5 (which includes the 0.3.4 moving-clock receiver fix). The before figures are in channel-sharing-baseline-by-seed.md and the totals are side by side in channel-sharing.md, "After the first access rule (#899)".

Columns: datagrams offered, delivered, dropped; useful throughput in bytes a second; airtime at the slowest, slow, middle and fast formats in percent; data bursts sent; bursts not decoded; of those by cause (path too weak / another station / fade / impulse / none); falls to the slowest format and how many had no weak-signal cause; silences counted; addresses lost.

## Control: a steady good path, no flutter

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 40 | 0 | 22.2 | 24/0/3/74 | 38 | 5 | 2/2/0/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 32 | 0 | 17.8 | 42/0/2/56 | 31 | 5 | 3/2/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 27 | 0 | 15.0 | 46/0/3/52 | 28 | 3 | 1/2/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 26/0/3/71 | 32 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 22 | 0 | 12.2 | 65/0/8/27 | 27 | 8 | 2/6/0/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 35 | 0 | 19.4 | 40/0/2/57 | 35 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 37 | 0 | 20.6 | 21/0/2/77 | 40 | 11 | 5/5/0/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 36 | 0 | 20.0 | 43/0/2/54 | 30 | 2 | 2/0/0/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 38 | 0 | 21.1 | 23/0/13/64 | 38 | 6 | 1/2/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 28 | 0 | 15.6 | 41/0/10/49 | 30 | 8 | 0/2/6/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 23 | 0 | 12.8 | 42/0/27/31 | 28 | 7 | 1/2/4/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 25/0/26/48 | 32 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 22 | 0 | 12.2 | 65/0/8/27 | 27 | 8 | 2/6/0/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 27 | 0 | 15.0 | 39/0/29/32 | 35 | 10 | 2/4/3/0/1 | 0 (0) | 0 | 0 |
| 7 | 49 | 31 | 0 | 17.2 | 20/0/29/51 | 40 | 13 | 3/5/3/0/2 | 0 (0) | 0 | 0 |
| 8 | 38 | 32 | 0 | 17.8 | 38/0/37/25 | 30 | 5 | 4/0/1/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 38 | 0 | 21.1 | 22/0/16/61 | 38 | 6 | 1/2/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 27 | 0 | 15.0 | 41/0/21/38 | 30 | 9 | 1/2/5/0/1 | 0 (0) | 2 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 34/25/14/27 | 29 | 6 | 0/2/3/0/1 | 0 (0) | 0 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 25/0/23/53 | 32 | 6 | 3/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 22 | 0 | 12.2 | 64/0/18/19 | 27 | 8 | 1/6/1/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 30 | 0 | 16.7 | 38/0/26/36 | 36 | 8 | 2/4/2/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 37 | 0 | 20.6 | 20/0/19/61 | 40 | 11 | 3/5/2/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 32 | 0 | 17.8 | 40/0/29/31 | 30 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 37 | 0 | 20.6 | 23/0/14/63 | 38 | 7 | 2/2/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 29 | 0 | 16.1 | 42/0/15/43 | 30 | 7 | 1/2/4/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 44/0/25/32 | 28 | 6 | 0/2/3/0/1 | 0 (0) | 0 | 0 |
| 4 | 35 | 27 | 0 | 15.0 | 25/0/24/51 | 32 | 8 | 2/0/5/0/1 | 0 (0) | 0 | 0 |
| 5 | 32 | 20 | 0 | 11.1 | 64/0/14/22 | 27 | 9 | 2/6/1/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 27 | 0 | 15.0 | 39/0/22/39 | 35 | 10 | 2/4/4/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 34 | 0 | 18.9 | 20/0/28/52 | 40 | 14 | 5/6/2/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 31 | 0 | 17.2 | 41/0/24/34 | 30 | 7 | 3/0/3/0/1 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 39 | 0 | 21.7 | 23/0/18/58 | 38 | 6 | 2/2/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 30 | 0 | 16.7 | 41/0/29/29 | 30 | 6 | 0/2/4/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 44/0/26/30 | 28 | 5 | 0/2/3/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 26/0/25/49 | 32 | 6 | 2/1/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 22 | 0 | 12.2 | 64/0/18/19 | 27 | 8 | 1/6/1/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 31 | 0 | 17.2 | 40/0/18/42 | 36 | 7 | 1/4/2/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 38 | 0 | 21.1 | 20/0/29/51 | 40 | 10 | 2/5/2/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 34 | 0 | 18.9 | 41/0/33/26 | 30 | 4 | 1/0/3/0/0 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 39 | 0 | 21.7 | 23/0/21/57 | 38 | 6 | 2/2/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 29 | 0 | 16.1 | 42/0/20/38 | 30 | 7 | 1/2/4/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 44/0/24/32 | 28 | 5 | 0/2/3/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 30 | 0 | 16.7 | 25/0/28/47 | 32 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 20 | 0 | 11.1 | 64/0/14/22 | 27 | 9 | 2/6/1/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 27 | 0 | 15.0 | 39/0/20/42 | 34 | 9 | 4/2/3/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 34 | 0 | 18.9 | 19/0/32/49 | 40 | 14 | 5/6/2/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 32 | 0 | 17.8 | 42/0/27/30 | 29 | 5 | 2/0/2/0/1 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 38 | 0 | 21.1 | 20/16/18/47 | 38 | 7 | 3/2/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 31 | 0 | 17.2 | 41/0/22/37 | 31 | 6 | 2/2/2/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 25 | 0 | 13.9 | 42/0/29/30 | 28 | 5 | 1/2/2/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 28 | 0 | 15.6 | 23/0/39/38 | 32 | 7 | 2/0/5/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 20 | 0 | 11.1 | 63/0/16/22 | 27 | 9 | 2/6/1/0/0 | 1 (1) | 5 | 1 |
| 6 | 39 | 25 | 0 | 13.9 | 58/0/15/27 | 34 | 10 | 2/4/4/0/0 | 1 (1) | 0 | 0 |
| 7 | 49 | 35 | 0 | 19.4 | 19/0/31/50 | 40 | 13 | 4/6/2/0/1 | 0 (0) | 0 | 0 |
| 8 | 38 | 33 | 0 | 18.3 | 42/0/30/29 | 29 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |

## Control: a steady good path, no step

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 58 | 0 | 21.5 | 27/0/2/70 | 62 | 6 | 4/2/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 72 | 65 | 0 | 24.1 | 16/0/1/83 | 58 | 6 | 4/2/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 66 | 59 | 0 | 21.9 | 16/0/3/81 | 58 | 7 | 2/4/0/0/1 | 0 (0) | 0 | 0 |
| 4 | 59 | 54 | 0 | 20.0 | 18/0/4/79 | 53 | 4 | 1/2/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 56 | 49 | 0 | 18.1 | 18/0/2/80 | 49 | 6 | 4/2/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 61 | 55 | 0 | 20.4 | 29/0/5/66 | 56 | 6 | 5/1/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 78 | 71 | 0 | 26.3 | 15/0/2/84 | 67 | 7 | 4/3/0/0/0 | 0 (0) | 0 | 0 |
| 8 | 60 | 53 | 0 | 19.6 | 31/0/2/68 | 51 | 6 | 4/1/0/0/1 | 0 (0) | 0 | 0 |

## Control: a steady good path, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 74 | 0 | 20.6 | 14/0/1/85 | 72 | 5 | 3/2/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 81 | 0 | 22.5 | 14/0/1/85 | 71 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 68 | 0 | 18.9 | 14/0/1/85 | 71 | 8 | 4/4/0/0/0 | 0 (0) | 1 | 0 |
| 4 | 72 | 66 | 0 | 18.3 | 15/0/1/84 | 67 | 6 | 2/3/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 67 | 54 | 0 | 15.0 | 17/0/2/82 | 55 | 10 | 4/5/0/0/1 | 0 (0) | 5 | 0 |
| 6 | 76 | 72 | 0 | 20.0 | 14/0/1/84 | 70 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 94 | 81 | 0 | 22.5 | 12/0/1/87 | 85 | 12 | 5/6/0/0/1 | 0 (0) | 1 | 0 |
| 8 | 75 | 63 | 0 | 17.5 | 27/0/1/72 | 60 | 10 | 4/6/0/0/0 | 0 (0) | 1 | 0 |

## The path loses 12 dB at 90 s and gets it back at 150 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 55 | 0 | 20.4 | 22/0/47/31 | 61 | 9 | 7/2/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 72 | 60 | 0 | 22.2 | 13/0/48/39 | 59 | 9 | 5/4/0/0/0 | 0 (0) | 1 | 0 |
| 3 | 66 | 55 | 0 | 20.4 | 13/0/50/37 | 57 | 11 | 3/5/0/0/3 | 0 (0) | 3 | 0 |
| 4 | 59 | 51 | 0 | 18.9 | 14/0/45/41 | 53 | 7 | 4/2/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 56 | 49 | 0 | 18.1 | 15/0/45/41 | 51 | 6 | 4/2/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 61 | 51 | 0 | 18.9 | 23/0/49/28 | 56 | 9 | 6/2/0/0/1 | 0 (0) | 0 | 0 |
| 7 | 78 | 70 | 0 | 25.9 | 12/0/36/51 | 66 | 8 | 6/2/0/0/0 | 0 (0) | 0 | 0 |
| 8 | 60 | 50 | 0 | 18.5 | 27/0/28/45 | 52 | 8 | 8/0/0/0/0 | 0 (0) | 0 | 0 |

## Light impulses: 0.5 a second, 6 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 71 | 0 | 19.7 | 13/0/8/79 | 72 | 8 | 3/2/0/3/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 77 | 0 | 21.4 | 13/0/10/77 | 72 | 7 | 3/0/0/4/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 72 | 0 | 20.0 | 14/0/11/75 | 71 | 6 | 3/0/0/3/0 | 0 (0) | 0 | 0 |
| 4 | 72 | 64 | 0 | 17.8 | 14/0/8/78 | 67 | 8 | 1/3/0/3/1 | 0 (0) | 0 | 0 |
| 5 | 67 | 54 | 0 | 15.0 | 16/0/26/58 | 54 | 10 | 3/2/0/5/0 | 0 (0) | 1 | 0 |
| 6 | 76 | 70 | 0 | 19.4 | 14/0/16/70 | 72 | 6 | 1/2/0/3/0 | 0 (0) | 0 | 0 |
| 7 | 94 | 80 | 0 | 22.2 | 12/0/6/82 | 85 | 13 | 2/7/0/3/1 | 0 (0) | 1 | 0 |
| 8 | 75 | 55 | 0 | 15.3 | 26/0/11/63 | 61 | 17 | 1/10/0/6/0 | 0 (0) | 2 | 0 |

## Control: three stations that all hear each other, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 70 | 0 | 19.4 | 38/0/2/60 | 75 | 6 | 0/5/0/0/1 | 0 (0) | 2 | 0 |
| 2 | 89 | 68 | 0 | 18.9 | 21/0/0/79 | 82 | 19 | 0/18/0/0/1 | 0 (0) | 2 | 0 |
| 3 | 77 | 72 | 0 | 20.0 | 24/0/0/76 | 72 | 5 | 0/4/0/0/1 | 0 (0) | 3 | 0 |
| 4 | 75 | 67 | 0 | 18.6 | 34/0/0/66 | 70 | 8 | 0/8/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 67 | 64 | 0 | 17.8 | 16/0/0/84 | 61 | 3 | 0/3/0/0/0 | 0 (0) | 1 | 0 |
| 6 | 72 | 72 | 0 | 20.0 | 25/0/0/75 | 69 | 0 | 0/0/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 91 | 82 | 0 | 22.8 | 46/0/0/54 | 88 | 8 | 0/8/0/0/0 | 0 (0) | 3 | 0 |
| 8 | 77 | 65 | 0 | 18.1 | 24/0/0/76 | 70 | 11 | 0/10/0/0/1 | 0 (0) | 0 | 0 |

## Moderate impulses: 2 a second, 10 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 61 | 0 | 16.9 | 11/0/45/44 | 72 | 16 | 0/2/0/14/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 69 | 0 | 19.2 | 11/0/38/51 | 72 | 15 | 1/0/0/14/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 64 | 0 | 17.8 | 11/0/64/25 | 70 | 12 | 1/1/0/10/0 | 0 (0) | 0 | 0 |
| 4 | 72 | 55 | 0 | 15.3 | 12/0/48/40 | 66 | 15 | 0/3/0/11/1 | 0 (0) | 0 | 0 |
| 5 | 67 | 52 | 0 | 14.4 | 13/0/63/24 | 56 | 12 | 2/1/0/9/0 | 0 (0) | 0 | 0 |
| 6 | 76 | 58 | 0 | 16.1 | 11/0/65/24 | 65 | 17 | 1/3/0/12/1 | 0 (0) | 1 | 0 |
| 7 | 94 | 73 | 0 | 20.3 | 9/0/53/37 | 83 | 20 | 1/7/0/12/0 | 0 (0) | 1 | 0 |
| 8 | 75 | 47 | 0 | 13.1 | 22/0/43/34 | 61 | 22 | 0/12/0/10/0 | 0 (0) | 2 | 0 |

## Three stations that all hear each other, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 46 | 0 | 12.8 | 45/4/41/10 | 74 | 28 | 0/9/0/19/0 | 0 (0) | 6 | 0 |
| 2 | 89 | 50 | 0 | 13.9 | 35/27/30/7 | 81 | 35 | 0/20/0/15/0 | 1 (1) | 8 | 1 |
| 3 | 77 | 39 | 0 | 10.8 | 11/27/46/16 | 70 | 32 | 0/8/0/24/0 | 0 (0) | 6 | 0 |
| 4 | 75 | 42 | 0 | 11.7 | 34/0/30/36 | 71 | 30 | 0/8/0/22/0 | 0 (0) | 5 | 0 |
| 5 | 67 | 38 | 0 | 10.6 | 15/44/30/11 | 61 | 26 | 0/4/0/22/0 | 2 (2) | 7 | 1 |
| 6 | 72 | 42 | 0 | 11.7 | 31/7/23/39 | 70 | 30 | 0/7/0/23/0 | 0 (0) | 5 | 0 |
| 7 | 91 | 52 | 0 | 14.4 | 53/3/27/18 | 88 | 38 | 0/20/0/18/0 | 1 (1) | 8 | 2 |
| 8 | 77 | 39 | 0 | 10.8 | 17/0/45/37 | 71 | 36 | 0/6/0/30/0 | 0 (0) | 9 | 0 |

## Heavy impulses: 8 a second, 16 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 48 | 0 | 13.3 | 43/35/22/0 | 72 | 27 | 0/8/0/19/0 | 3 (3) | 8 | 2 |
| 2 | 87 | 49 | 0 | 13.6 | 9/39/52/0 | 77 | 32 | 0/2/0/30/0 | 1 (1) | 2 | 0 |
| 3 | 79 | 49 | 0 | 13.6 | 20/64/16/0 | 67 | 24 | 0/13/0/11/0 | 1 (1) | 1 | 0 |
| 4 | 72 | 52 | 0 | 14.4 | 20/59/21/0 | 69 | 18 | 0/3/0/15/0 | 1 (1) | 1 | 0 |
| 5 | 67 | 38 | 0 | 10.6 | 23/20/57/0 | 57 | 24 | 0/5/0/19/0 | 1 (1) | 3 | 0 |
| 6 | 76 | 41 | 0 | 11.4 | 12/65/22/1 | 70 | 30 | 0/8/0/22/0 | 0 (0) | 7 | 0 |
| 7 | 94 | 70 | 0 | 19.4 | 8/80/13/0 | 85 | 20 | 0/6/0/14/0 | 1 (1) | 1 | 0 |
| 8 | 75 | 47 | 0 | 13.1 | 30/41/29/0 | 63 | 23 | 0/5/0/18/0 | 1 (1) | 5 | 1 |

## Control: a hidden station, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 84 | 0 | 23.3 | 11/0/0/89 | 95 | 14 | 0/13/0/0/1 | 0 (0) | 0 | 0 |
| 2 | 110 | 101 | 0 | 28.1 | 39/0/0/61 | 96 | 8 | 0/7/0/0/1 | 0 (0) | 1 | 0 |
| 3 | 100 | 89 | 0 | 24.7 | 11/0/0/89 | 92 | 9 | 0/8/0/0/1 | 0 (0) | 1 | 0 |
| 4 | 106 | 98 | 0 | 27.2 | 19/0/0/81 | 100 | 7 | 0/6/0/0/1 | 0 (0) | 2 | 0 |
| 5 | 89 | 81 | 0 | 22.5 | 22/0/0/78 | 80 | 8 | 0/7/0/0/1 | 0 (0) | 1 | 0 |
| 6 | 96 | 92 | 0 | 25.6 | 29/0/0/71 | 88 | 3 | 0/2/0/0/1 | 0 (0) | 0 | 0 |
| 7 | 113 | 89 | 0 | 24.7 | 25/0/0/75 | 107 | 21 | 0/20/0/0/1 | 0 (0) | 2 | 0 |
| 8 | 94 | 79 | 0 | 21.9 | 48/0/0/52 | 81 | 14 | 0/14/0/0/0 | 0 (0) | 3 | 0 |

## A hidden station, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 68 | 0 | 18.9 | 18/0/30/53 | 92 | 30 | 0/13/0/16/1 | 0 (0) | 0 | 0 |
| 2 | 110 | 70 | 0 | 19.4 | 26/9/27/38 | 98 | 33 | 0/10/0/23/0 | 0 (0) | 0 | 0 |
| 3 | 100 | 76 | 0 | 21.1 | 10/0/29/62 | 91 | 21 | 0/7/0/14/0 | 0 (0) | 1 | 0 |
| 4 | 106 | 80 | 0 | 22.2 | 17/0/21/62 | 98 | 23 | 0/5/0/18/0 | 0 (0) | 2 | 0 |
| 5 | 89 | 59 | 0 | 16.4 | 20/0/16/64 | 80 | 26 | 0/9/0/17/0 | 0 (0) | 2 | 0 |
| 6 | 96 | 66 | 0 | 18.3 | 31/0/30/39 | 89 | 28 | 0/7/0/21/0 | 0 (0) | 3 | 0 |
| 7 | 113 | 75 | 0 | 20.8 | 27/6/18/49 | 106 | 35 | 0/15/0/19/1 | 0 (0) | 4 | 0 |
| 8 | 94 | 60 | 0 | 16.7 | 42/0/23/36 | 83 | 29 | 0/11/0/18/0 | 0 (0) | 4 | 0 |

