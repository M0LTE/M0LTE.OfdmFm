# Baseline by seed

28 November 2026: recorded again as the code stands on main, after identification moved to the front of a station's first transmission and after noise no longer holds the channel. This is the before for packet-net/pdn-soundmodem#899 and the slices after it.

The runs behind the tables in the baseline section of channel-sharing.md, one row for each of the eight seeds (1 to 8) of each scenario. Columns: datagrams offered, delivered, dropped; useful throughput in bytes a second; airtime at the slowest, slow, middle and fast formats in percent; data bursts sent; bursts not decoded; of those by cause (path too weak / another station / fade / impulse / none); falls to the slowest format and how many had no weak-signal cause; silences counted; addresses lost.

## Control: a steady good path, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 64 | 0 | 17.8 | 23/0/1/75 | 76 | 14 | 3/11/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 77 | 0 | 21.4 | 12/0/1/87 | 82 | 10 | 5/5/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 62 | 0 | 17.2 | 32/0/1/67 | 75 | 16 | 8/8/0/0/0 | 0 (0) | 2 | 0 |
| 4 | 72 | 56 | 0 | 15.6 | 14/0/2/84 | 69 | 16 | 5/11/0/0/0 | 0 (0) | 2 | 0 |
| 5 | 67 | 45 | 0 | 12.5 | 42/0/7/51 | 65 | 21 | 4/16/0/0/1 | 1 (1) | 8 | 1 |
| 6 | 76 | 67 | 0 | 18.6 | 59/0/1/41 | 75 | 9 | 2/7/0/0/0 | 1 (1) | 2 | 0 |
| 7 | 94 | 82 | 0 | 22.8 | 11/0/2/87 | 90 | 12 | 4/7/0/0/1 | 0 (0) | 0 | 0 |
| 8 | 75 | 54 | 0 | 15.0 | 24/0/1/75 | 70 | 19 | 2/17/0/0/0 | 0 (0) | 2 | 0 |

## Light impulses: 0.5 a second, 6 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 60 | 0 | 16.7 | 22/0/12/66 | 76 | 18 | 4/8/0/6/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 71 | 0 | 19.7 | 12/0/15/73 | 81 | 15 | 3/4/0/8/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 60 | 0 | 16.7 | 31/0/24/45 | 75 | 19 | 3/12/0/4/0 | 0 (0) | 0 | 0 |
| 4 | 72 | 55 | 0 | 15.3 | 14/0/4/81 | 69 | 17 | 6/10/0/1/0 | 0 (0) | 2 | 0 |
| 5 | 67 | 48 | 0 | 13.3 | 56/0/13/31 | 60 | 18 | 5/9/0/4/0 | 0 (0) | 5 | 0 |
| 6 | 76 | 64 | 0 | 17.8 | 58/0/5/37 | 76 | 12 | 1/7/0/4/0 | 1 (1) | 2 | 0 |
| 7 | 94 | 79 | 0 | 21.9 | 11/0/16/73 | 90 | 15 | 2/7/0/5/1 | 0 (0) | 0 | 0 |
| 8 | 75 | 55 | 0 | 15.3 | 23/0/22/55 | 71 | 20 | 2/14/0/4/0 | 0 (0) | 1 | 0 |

## Moderate impulses: 2 a second, 10 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 57 | 0 | 15.8 | 19/0/57/24 | 77 | 20 | 1/7/0/12/0 | 0 (0) | 0 | 0 |
| 2 | 87 | 64 | 0 | 17.8 | 9/0/61/30 | 80 | 22 | 2/5/0/15/0 | 0 (0) | 0 | 0 |
| 3 | 79 | 56 | 0 | 15.6 | 33/0/44/23 | 74 | 23 | 0/11/0/11/1 | 0 (0) | 2 | 0 |
| 4 | 72 | 51 | 0 | 14.2 | 11/8/54/28 | 68 | 21 | 3/6/0/12/0 | 0 (0) | 1 | 0 |
| 5 | 67 | 43 | 0 | 11.9 | 36/0/41/24 | 65 | 24 | 2/13/0/8/1 | 1 (1) | 8 | 1 |
| 6 | 76 | 55 | 0 | 15.3 | 49/0/37/14 | 73 | 20 | 0/7/0/13/0 | 1 (1) | 2 | 0 |
| 7 | 94 | 68 | 0 | 18.9 | 10/12/25/53 | 89 | 26 | 1/9/0/15/1 | 0 (0) | 0 | 0 |
| 8 | 75 | 45 | 0 | 12.5 | 18/0/63/19 | 70 | 28 | 0/22/0/6/0 | 0 (0) | 4 | 0 |

## Heavy impulses: 8 a second, 16 dB over the wanted signal

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 42 | 0 | 11.7 | 5/54/41/0 | 75 | 34 | 0/23/0/11/0 | 0 (0) | 2 | 0 |
| 2 | 87 | 46 | 3 | 12.8 | 25/51/24/0 | 73 | 32 | 0/13/0/19/0 | 1 (1) | 6 | 1 |
| 3 | 79 | 32 | 2 | 8.9 | 56/41/3/0 | 77 | 45 | 0/37/0/8/0 | 1 (1) | 7 | 1 |
| 4 | 72 | 38 | 0 | 10.6 | 14/77/9/0 | 71 | 33 | 0/24/0/9/0 | 2 (2) | 10 | 2 |
| 5 | 67 | 41 | 0 | 11.4 | 25/50/25/0 | 61 | 26 | 0/12/0/14/0 | 1 (1) | 4 | 0 |
| 6 | 76 | 38 | 0 | 10.6 | 50/33/16/0 | 72 | 35 | 0/29/0/6/0 | 1 (1) | 11 | 3 |
| 7 | 94 | 30 | 0 | 8.3 | 34/51/15/0 | 79 | 49 | 0/36/0/13/0 | 1 (1) | 9 | 2 |
| 8 | 75 | 39 | 0 | 10.8 | 37/47/16/0 | 70 | 34 | 0/26/0/8/0 | 0 (0) | 7 | 1 |

## Control: a steady good path, no flutter

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 35 | 0 | 19.4 | 21/0/2/76 | 44 | 10 | 3/6/0/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 33 | 0 | 18.3 | 40/0/2/58 | 35 | 4 | 3/1/0/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 43/0/2/55 | 30 | 6 | 4/2/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 32 | 0 | 17.8 | 26/0/2/72 | 33 | 3 | 3/0/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 26 | 0 | 14.4 | 42/0/4/54 | 31 | 6 | 1/5/0/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 31 | 0 | 17.2 | 38/0/2/60 | 39 | 8 | 2/6/0/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 29 | 0 | 16.1 | 87/0/0/13 | 43 | 19 | 0/18/0/0/1 | 0 (0) | 4 | 1 |
| 8 | 38 | 33 | 0 | 18.3 | 39/0/3/58 | 35 | 4 | 3/1/0/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 30 | 0 | 16.7 | 21/0/13/66 | 43 | 15 | 1/9/5/0/0 | 0 (0) | 1 | 0 |
| 2 | 38 | 27 | 0 | 15.0 | 38/0/18/43 | 35 | 10 | 0/4/4/0/2 | 0 (0) | 1 | 0 |
| 3 | 30 | 21 | 0 | 11.7 | 42/0/11/47 | 30 | 9 | 3/1/5/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 25/0/23/52 | 33 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 24 | 0 | 13.3 | 40/0/16/44 | 31 | 8 | 2/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 30 | 0 | 16.7 | 35/0/29/37 | 39 | 9 | 0/4/5/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 25 | 0 | 13.9 | 74/8/13/4 | 44 | 21 | 0/19/2/0/0 | 0 (0) | 4 | 1 |
| 8 | 38 | 29 | 0 | 16.1 | 38/0/20/42 | 35 | 8 | 1/2/5/0/0 | 0 (0) | 0 | 0 |

## Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 29 | 0 | 16.1 | 21/0/13/66 | 43 | 16 | 1/9/6/0/0 | 0 (0) | 1 | 0 |
| 2 | 38 | 27 | 0 | 15.0 | 36/0/19/44 | 35 | 10 | 1/4/5/0/0 | 0 (0) | 1 | 0 |
| 3 | 30 | 21 | 0 | 11.7 | 41/0/20/39 | 30 | 9 | 3/1/5/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 21/0/38/40 | 33 | 6 | 3/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 34/22/7/36 | 31 | 7 | 1/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 26 | 0 | 14.4 | 31/18/18/32 | 39 | 13 | 0/6/7/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 22 | 0 | 12.2 | 78/0/16/5 | 44 | 23 | 0/18/5/0/0 | 0 (0) | 4 | 1 |
| 8 | 38 | 30 | 0 | 16.7 | 38/0/19/43 | 35 | 7 | 1/2/4/0/0 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 32 | 0 | 17.8 | 21/0/23/56 | 44 | 13 | 2/7/3/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 27 | 0 | 15.0 | 38/0/23/39 | 35 | 10 | 1/4/5/0/0 | 0 (0) | 1 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 43/0/23/34 | 30 | 6 | 3/3/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 29 | 0 | 16.1 | 25/0/12/63 | 33 | 6 | 2/0/4/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 42/0/11/46 | 31 | 7 | 1/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 30 | 0 | 16.7 | 37/0/22/41 | 39 | 9 | 1/4/4/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 27 | 0 | 15.0 | 82/0/13/6 | 44 | 21 | 1/19/1/0/0 | 0 (0) | 5 | 1 |
| 8 | 38 | 29 | 0 | 16.1 | 38/0/31/31 | 35 | 8 | 3/1/4/0/0 | 0 (0) | 0 | 0 |

## Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 34 | 0 | 18.9 | 21/0/23/56 | 44 | 11 | 1/7/3/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 30 | 0 | 16.7 | 38/0/31/31 | 35 | 7 | 0/4/3/0/0 | 0 (0) | 1 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 42/0/27/31 | 30 | 6 | 3/3/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 30 | 0 | 16.7 | 25/0/23/52 | 33 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 42/0/12/46 | 31 | 7 | 1/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 29 | 0 | 16.1 | 38/0/25/37 | 39 | 10 | 2/6/2/0/0 | 0 (0) | 1 | 0 |
| 7 | 49 | 30 | 0 | 16.7 | 82/0/13/5 | 43 | 18 | 0/17/1/0/0 | 0 (0) | 4 | 1 |
| 8 | 38 | 32 | 0 | 17.8 | 38/0/23/39 | 35 | 6 | 2/0/4/0/0 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 33 | 0 | 18.3 | 21/0/23/56 | 44 | 12 | 2/7/2/0/1 | 0 (0) | 0 | 0 |
| 2 | 38 | 31 | 0 | 17.2 | 39/0/16/46 | 35 | 6 | 0/3/3/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 24 | 0 | 13.3 | 43/0/16/41 | 30 | 6 | 3/1/1/0/1 | 0 (0) | 0 | 0 |
| 4 | 35 | 31 | 0 | 17.2 | 26/0/20/54 | 33 | 4 | 2/0/2/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 42/0/11/46 | 31 | 7 | 1/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 32 | 0 | 17.8 | 37/0/15/48 | 39 | 7 | 3/2/2/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 29 | 0 | 16.1 | 81/0/13/6 | 43 | 19 | 1/17/1/0/0 | 0 (0) | 4 | 1 |
| 8 | 38 | 31 | 0 | 17.2 | 38/0/24/38 | 35 | 6 | 1/2/3/0/0 | 0 (0) | 0 | 0 |

## Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 45 | 34 | 0 | 18.9 | 19/0/34/46 | 44 | 11 | 1/8/2/0/0 | 0 (0) | 0 | 0 |
| 2 | 38 | 28 | 0 | 15.6 | 23/33/27/17 | 36 | 10 | 2/4/4/0/0 | 0 (0) | 0 | 0 |
| 3 | 30 | 23 | 0 | 12.8 | 43/0/23/34 | 30 | 7 | 4/3/0/0/0 | 0 (0) | 0 | 0 |
| 4 | 35 | 30 | 0 | 16.7 | 21/19/16/44 | 33 | 5 | 2/0/3/0/0 | 0 (0) | 0 | 0 |
| 5 | 32 | 25 | 0 | 13.9 | 42/0/11/46 | 31 | 7 | 1/5/1/0/0 | 0 (0) | 1 | 0 |
| 6 | 39 | 30 | 0 | 16.7 | 35/0/29/36 | 39 | 9 | 3/3/3/0/0 | 0 (0) | 0 | 0 |
| 7 | 49 | 28 | 0 | 15.6 | 80/0/15/5 | 43 | 19 | 0/17/2/0/0 | 0 (0) | 4 | 1 |
| 8 | 38 | 30 | 0 | 16.7 | 35/0/32/33 | 35 | 7 | 1/2/4/0/0 | 0 (0) | 0 | 0 |

## Control: a steady good path, no step

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 53 | 0 | 19.6 | 27/0/5/68 | 62 | 11 | 4/7/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 72 | 61 | 0 | 22.6 | 14/0/1/85 | 67 | 10 | 6/4/0/0/0 | 0 (0) | 1 | 0 |
| 3 | 66 | 58 | 0 | 21.5 | 15/0/2/83 | 63 | 8 | 4/3/0/0/1 | 0 (0) | 1 | 0 |
| 4 | 59 | 54 | 0 | 20.0 | 28/0/10/62 | 55 | 5 | 4/0/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 56 | 44 | 0 | 16.3 | 30/0/2/68 | 52 | 12 | 6/6/0/0/0 | 0 (0) | 1 | 0 |
| 6 | 61 | 51 | 0 | 18.9 | 27/0/5/68 | 60 | 10 | 6/4/0/0/0 | 0 (0) | 1 | 0 |
| 7 | 78 | 66 | 0 | 24.4 | 13/0/2/84 | 74 | 12 | 5/7/0/0/0 | 0 (0) | 1 | 0 |
| 8 | 60 | 53 | 0 | 19.6 | 29/0/2/69 | 55 | 7 | 3/3/0/0/1 | 0 (0) | 0 | 0 |

## The path loses 12 dB at 90 s and gets it back at 150 s

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 65 | 48 | 0 | 17.8 | 20/6/49/25 | 61 | 16 | 7/9/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 72 | 56 | 0 | 20.7 | 11/0/54/35 | 67 | 16 | 5/11/0/0/0 | 0 (0) | 2 | 0 |
| 3 | 66 | 53 | 0 | 19.6 | 12/0/51/37 | 60 | 12 | 6/5/0/0/1 | 0 (0) | 2 | 0 |
| 4 | 59 | 55 | 0 | 20.4 | 23/0/46/31 | 56 | 4 | 4/0/0/0/0 | 0 (0) | 0 | 0 |
| 5 | 56 | 45 | 0 | 16.7 | 24/0/45/31 | 51 | 11 | 6/5/0/0/0 | 0 (0) | 1 | 0 |
| 6 | 61 | 51 | 0 | 18.9 | 22/0/47/31 | 61 | 10 | 5/4/0/0/1 | 0 (0) | 1 | 0 |
| 7 | 78 | 66 | 0 | 24.4 | 12/0/35/54 | 74 | 12 | 7/5/0/0/0 | 0 (0) | 1 | 0 |
| 8 | 60 | 53 | 0 | 19.6 | 24/0/41/35 | 55 | 7 | 3/4/0/0/0 | 0 (0) | 0 | 0 |

## Control: three stations that all hear each other, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 72 | 0 | 20.0 | 38/0/2/59 | 75 | 4 | 0/4/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 89 | 74 | 0 | 20.6 | 21/0/0/79 | 85 | 13 | 0/11/0/0/2 | 0 (0) | 1 | 0 |
| 3 | 77 | 73 | 0 | 20.3 | 23/0/0/77 | 73 | 4 | 0/4/0/0/0 | 0 (0) | 3 | 0 |
| 4 | 75 | 63 | 0 | 17.5 | 32/0/0/68 | 75 | 12 | 0/11/0/0/1 | 0 (0) | 0 | 0 |
| 5 | 67 | 64 | 0 | 17.8 | 14/0/0/86 | 67 | 3 | 0/3/0/0/0 | 0 (0) | 0 | 0 |
| 6 | 72 | 68 | 0 | 18.9 | 24/0/0/76 | 72 | 4 | 0/4/0/0/0 | 0 (0) | 0 | 0 |
| 7 | 91 | 71 | 0 | 19.7 | 41/0/0/59 | 89 | 19 | 0/18/0/0/1 | 0 (0) | 4 | 0 |
| 8 | 77 | 65 | 0 | 18.1 | 23/0/0/77 | 75 | 12 | 0/9/0/0/3 | 0 (0) | 1 | 0 |

## Three stations that all hear each other, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 76 | 49 | 0 | 13.6 | 35/6/29/29 | 74 | 27 | 0/6/0/21/0 | 0 (0) | 4 | 0 |
| 2 | 89 | 50 | 0 | 13.9 | 24/0/35/42 | 87 | 38 | 0/10/0/28/0 | 0 (0) | 1 | 0 |
| 3 | 77 | 41 | 0 | 11.4 | 13/23/40/24 | 75 | 36 | 0/7/0/27/2 | 0 (0) | 5 | 0 |
| 4 | 75 | 42 | 0 | 11.7 | 32/10/19/39 | 75 | 33 | 0/14/0/19/0 | 0 (0) | 3 | 0 |
| 5 | 67 | 35 | 0 | 9.7 | 12/53/20/15 | 66 | 31 | 0/2/0/29/0 | 1 (1) | 5 | 0 |
| 6 | 72 | 38 | 0 | 10.6 | 35/2/13/50 | 72 | 34 | 0/9/0/25/0 | 0 (0) | 5 | 0 |
| 7 | 91 | 53 | 0 | 14.7 | 37/0/25/38 | 89 | 38 | 0/15/0/23/0 | 0 (0) | 8 | 0 |
| 8 | 77 | 41 | 0 | 11.4 | 22/0/52/26 | 75 | 36 | 0/17/0/18/1 | 1 (1) | 6 | 0 |

## Control: a hidden station, no impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 89 | 0 | 24.7 | 11/0/0/89 | 98 | 9 | 0/9/0/0/0 | 0 (0) | 0 | 0 |
| 2 | 110 | 94 | 0 | 26.1 | 31/0/0/69 | 103 | 16 | 0/13/0/0/3 | 0 (0) | 0 | 0 |
| 3 | 100 | 84 | 0 | 23.3 | 27/0/0/73 | 96 | 15 | 0/15/0/0/0 | 0 (0) | 5 | 0 |
| 4 | 106 | 98 | 0 | 27.2 | 19/0/0/81 | 100 | 8 | 0/8/0/0/0 | 0 (0) | 2 | 0 |
| 5 | 89 | 83 | 0 | 23.1 | 22/0/0/78 | 86 | 6 | 0/5/0/0/1 | 0 (0) | 0 | 0 |
| 6 | 96 | 86 | 0 | 23.9 | 27/0/0/73 | 94 | 10 | 0/7/0/0/3 | 0 (0) | 0 | 0 |
| 7 | 113 | 96 | 0 | 26.7 | 25/0/0/75 | 108 | 15 | 0/15/0/0/0 | 0 (0) | 2 | 0 |
| 8 | 94 | 79 | 0 | 21.9 | 53/0/0/47 | 91 | 13 | 0/12/0/0/1 | 0 (0) | 4 | 0 |

## A hidden station, moderate impulses

| Seed | Offered | Delivered | Dropped | Bytes/s | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Causes (weak/other/fade/impulse/none) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 99 | 64 | 0 | 17.8 | 24/0/28/48 | 98 | 35 | 0/15/0/20/0 | 0 (0) | 6 | 0 |
| 2 | 110 | 71 | 0 | 19.7 | 27/0/23/50 | 103 | 39 | 0/14/0/25/0 | 0 (0) | 0 | 0 |
| 3 | 100 | 62 | 0 | 17.2 | 24/0/30/47 | 96 | 37 | 0/11/0/25/1 | 0 (0) | 4 | 0 |
| 4 | 106 | 69 | 0 | 19.2 | 16/0/23/61 | 102 | 34 | 0/11/0/23/0 | 0 (0) | 4 | 0 |
| 5 | 89 | 62 | 0 | 17.2 | 19/0/21/60 | 85 | 25 | 0/7/0/18/0 | 0 (0) | 2 | 0 |
| 6 | 96 | 67 | 0 | 18.6 | 25/0/17/58 | 95 | 29 | 0/11/0/16/2 | 0 (0) | 0 | 0 |
| 7 | 113 | 64 | 0 | 17.8 | 21/0/30/48 | 108 | 47 | 0/19/0/28/0 | 0 (0) | 3 | 0 |
| 8 | 94 | 59 | 0 | 16.4 | 32/0/36/31 | 89 | 31 | 0/11/0/20/0 | 0 (0) | 2 | 0 |
