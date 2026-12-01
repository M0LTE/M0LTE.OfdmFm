# The measured 144.800 MHz channel by seed

1 December 2026: the busy group over seeds 1 to 8, with the simulator's outside carriers in the measured pattern of the 144.800 MHz channel (main at 0.3.15, unchanged; packet-net/pdn-soundmodem#914). The totals are side by side in `docs/channel-sharing.md`, "The measured channel in the simulator (#914)". The 17 scenarios are unchanged.

Columns: datagrams offered, delivered, dropped; useful throughput in bytes a second; the share of the channel's time the pair's own bursts held (all their airtime over the run); airtime at the slowest, slow, middle and fast formats as a share of the total transmitted airtime in percent; data bursts sent; bursts not decoded; the airtime of those bursts in seconds; of those by cause (path too weak / another station / fade / impulse / none); bursts an outside carrier overlapped, decoded or not, and of those how many were not decoded; falls to the slowest format and how many had no weak-signal cause; silences counted; addresses lost. The outside carriers' own airtime is not in these columns; it is 12.5 percent of the run in the two measured-channel scenarios and nothing in the control.


## busy-144800: the measured 144.800 MHz channel, detector only

| Seed | Offered | Delivered | Dropped | Bytes/s | Own airtime % | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Airtime not decoded (s) | Causes (weak/other/fade/impulse/none) | Outside carrier (not decoded) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 64 | 0 | 17.8 | 8.9 | 14/0/1/86 | 70 | 12 | 4.4 | 4/8/0/0/0 | 6 (6) | 0 (0) | 3 | 0 |
| 2 | 87 | 74 | 0 | 20.6 | 8.7 | 14/0/1/85 | 69 | 10 | 3.5 | 4/6/0/0/0 | 6 (6) | 0 (0) | 2 | 0 |
| 3 | 79 | 58 | 0 | 16.1 | 8.5 | 14/0/1/84 | 66 | 18 | 6.3 | 2/16/0/0/0 | 9 (9) | 0 (0) | 3 | 0 |
| 4 | 72 | 55 | 0 | 15.3 | 9.3 | 26/0/3/71 | 65 | 17 | 10.0 | 3/14/0/0/0 | 13 (13) | 0 (0) | 1 | 0 |
| 5 | 67 | 44 | 0 | 12.2 | 7.3 | 17/0/2/81 | 55 | 17 | 6.0 | 6/11/0/0/0 | 11 (11) | 0 (0) | 3 | 0 |
| 6 | 76 | 56 | 0 | 15.6 | 10.1 | 24/0/1/75 | 67 | 18 | 10.3 | 4/14/0/0/0 | 13 (13) | 0 (0) | 8 | 0 |
| 7 | 94 | 69 | 0 | 19.2 | 11.5 | 21/0/3/76 | 85 | 22 | 7.7 | 4/17/0/0/1 | 15 (15) | 0 (0) | 4 | 0 |
| 8 | 75 | 53 | 0 | 14.7 | 9.4 | 26/0/1/74 | 62 | 20 | 11.2 | 4/16/0/0/0 | 11 (11) | 0 (0) | 2 | 0 |

## busy-off-carrier: the control with the carrier indication on

| Seed | Offered | Delivered | Dropped | Bytes/s | Own airtime % | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Airtime not decoded (s) | Causes (weak/other/fade/impulse/none) | Outside carrier (not decoded) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 71 | 0 | 19.7 | 9.0 | 14/0/1/86 | 74 | 9 | 3.2 | 5/4/0/0/0 | 0 (0) | 0 (0) | 0 | 0 |
| 2 | 87 | 82 | 0 | 22.8 | 9.5 | 13/0/1/87 | 77 | 5 | 1.8 | 4/1/0/0/0 | 0 (0) | 0 (0) | 1 | 0 |
| 3 | 79 | 73 | 0 | 20.3 | 8.5 | 14/0/1/84 | 69 | 4 | 1.4 | 3/1/0/0/0 | 0 (0) | 0 (0) | 0 | 0 |
| 4 | 72 | 65 | 0 | 18.1 | 8.2 | 15/0/1/84 | 66 | 6 | 2.1 | 5/1/0/0/0 | 0 (0) | 0 (0) | 1 | 0 |
| 5 | 67 | 60 | 0 | 16.7 | 7.6 | 16/0/1/82 | 59 | 6 | 2.1 | 4/2/0/0/0 | 0 (0) | 0 (0) | 0 | 0 |
| 6 | 76 | 72 | 0 | 20.0 | 8.5 | 14/0/1/84 | 71 | 4 | 1.4 | 4/0/0/0/0 | 0 (0) | 0 (0) | 0 | 0 |
| 7 | 94 | 83 | 0 | 23.1 | 10.2 | 12/0/1/87 | 84 | 11 | 3.9 | 4/7/0/0/0 | 0 (0) | 0 (0) | 1 | 0 |
| 8 | 75 | 67 | 0 | 18.6 | 7.9 | 15/0/1/84 | 62 | 8 | 2.8 | 4/4/0/0/0 | 0 (0) | 0 (0) | 0 | 0 |

## busy-144800-carrier: the measured channel with the carrier indication on

| Seed | Offered | Delivered | Dropped | Bytes/s | Own airtime % | Airtime % (slowest/slow/middle/fast) | Bursts | Not decoded | Airtime not decoded (s) | Causes (weak/other/fade/impulse/none) | Outside carrier (not decoded) | Falls (no weak cause) | Silences | Addresses lost |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 80 | 69 | 0 | 19.2 | 8.9 | 14/0/1/86 | 70 | 11 | 3.9 | 4/7/0/0/0 | 8 (8) | 0 (0) | 4 | 0 |
| 2 | 87 | 71 | 0 | 19.7 | 9.3 | 13/0/1/86 | 72 | 13 | 4.6 | 5/8/0/0/0 | 7 (7) | 0 (0) | 4 | 0 |
| 3 | 79 | 58 | 0 | 16.1 | 8.5 | 14/0/2/84 | 66 | 18 | 6.3 | 7/11/0/0/0 | 13 (13) | 0 (0) | 2 | 0 |
| 4 | 72 | 57 | 0 | 15.8 | 8.8 | 27/0/3/69 | 60 | 13 | 8.8 | 4/9/0/0/0 | 8 (8) | 0 (0) | 2 | 0 |
| 5 | 67 | 43 | 0 | 11.9 | 7.8 | 16/0/2/82 | 57 | 18 | 6.3 | 4/14/0/0/0 | 13 (13) | 0 (0) | 9 | 0 |
| 6 | 76 | 48 | 0 | 13.3 | 35.4 | 89/0/1/10 | 62 | 26 | 79.5 | 0/25/0/0/1 | 18 (18) | 0 (0) | 1 | 0 |
| 7 | 94 | 67 | 0 | 18.6 | 10.1 | 12/0/4/84 | 80 | 21 | 7.9 | 3/18/0/0/0 | 14 (14) | 0 (0) | 8 | 0 |
| 8 | 75 | 57 | 0 | 15.8 | 10.4 | 35/0/1/64 | 62 | 17 | 10.0 | 2/15/0/0/0 | 13 (13) | 0 (0) | 2 | 0 |
