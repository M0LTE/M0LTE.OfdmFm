# Carrier sense from the receiver's audio, every seed

The figures behind [docs/station-design.md](station-design.md), "Carrier sense from the receiver's audio (packet-net/pdn-soundmodem#966)". All are the gated tests' own output, `CarrierSenseComparisonTests`, over seeds 1 to 8, on the open receiver at the bench's levels (about -21 dBFS rms hiss, quieting to about -51 dBFS under a bare carrier).

"Detection alone" is the combined code with the carrier sense turned off, which is main (0.3.5, with the per-request random wait and the answer-first rule of packet-net/pdn-soundmodem#899) as it behaves. "Carrier sense" is the same code with it on. The scenarios and their lengths are in `docs/station-design.md` step 8; the soak is 240 s of traffic and 90 s to drain.

`notice` is the time from a transmission's first sample to the first moment another station read the channel busy for it, median over the transmissions whose receiver was clear when they began. A receiver already busy with another station's burst, or transmitting itself, is not counted, which is why the counts differ between the two modes. It is not the same as a burst being decoded.

## Two stations, the second ready 0.2 s after the first keys

A expedited at 6 s, B expedited 0.2 s later, each with one datagram, both on open receivers. Without the sense B keys at 6.2 s, inside the time detection takes; with it B hears the carrier at 6.0 s and waits.

| seed | detection alone: delivered | overlap | notice | carrier sense: delivered | overlap | notice |
|---|---|---|---|---|---|---|
| 1 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 2 | 0/2 | yes | 126 ms | 2/2 | no | 10 ms |
| 3 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 4 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 5 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 6 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 7 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |
| 8 | 0/2 | yes | 200 ms | 2/2 | no | 10 ms |

## Three stations that hear each other

18 datagrams, 120 s, paths 0, -10 and -20 dB, the host resending what a station says it could not decode and anything undelivered after 30 to 40 s.

| seed | detection alone: delivered/first try | collided bursts | notice | carrier sense: delivered/first try | collided bursts | notice |
|---|---|---|---|---|---|---|
| 1 | 18/18, 6 | 22 of 43 | 185 ms | 18/18, 16 | 0 of 22 | 9 ms |
| 2 | 18/18, 12 | 6 of 30 | 100 ms | 18/18, 15 | 9 of 29 | 9 ms |
| 3 | 18/18, 14 | 7 of 26 | 303 ms | 18/18, 16 | 0 of 22 | 10 ms |
| 4 | 18/18, 12 | 13 of 36 | 160 ms | 18/18, 13 | 4 of 27 | 10 ms |
| 5 | 18/18, 5 | 20 of 43 | 196 ms | 18/18, 11 | 5 of 28 | 9 ms |
| 6 | 18/18, 16 | 3 of 20 | 304 ms | 18/18, 14 | 2 of 22 | 10 ms |
| 7 | 18/18, 6 | 14 of 38 | 226 ms | 18/18, 17 | 0 of 23 | 9 ms |
| 8 | 18/18, 15 | 9 of 26 | 233 ms | 18/18, 14 | 4 of 23 | 9 ms |
| **all** | **144/144, 86** | **94 of 262** | | **144/144, 116** | **24 of 196** | |

Every datagram is delivered in both modes on every seed. Collided bursts fall on seven seeds and rise on one, seed 2 (6 to 9); the totals fall by 70 of 94. First-try delivery rises on six seeds and falls on two, seeds 6 and 8 (16 to 14, and 15 to 14), and the total rises from 86 to 116.

## The soak

240 s of mixed traffic among three stations (to one station or to everyone, 10 to 400 bytes, a seventh expedited, a twelfth cancelled by the host after 1 to 20 s), the A to B path fading 0, -20, -40, -20, 0 dB and then cut for 20 s, then 90 s to drain. The hosts resend nothing.

| seed | detection alone: delivered | lost (overlapped) | bursts | collided | notice | carrier sense: delivered | lost (overlapped) | bursts | collided | notice |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 63 | 20 (17) | 98 | 22 | 237 ms | 76 | 8 (5) | 93 | 6 | 9 ms |
| 2 | 55 | 18 (15) | 89 | 17 | 239 ms | 68 | 5 (2) | 85 | 2 | 9 ms |
| 3 | 65 | 10 (4) | 89 | 6 | 260 ms | 69 | 6 (0) | 87 | 0 | 9 ms |
| 4 | 56 | 16 (14) | 89 | 21 | 253 ms | 65 | 8 (4) | 85 | 6 | 9 ms |
| 5 | 73 | 6 (2) | 93 | 2 | 295 ms | 74 | 6 (2) | 95 | 3 | 9 ms |
| 6 | 61 | 15 (9) | 94 | 15 | 214 ms | 65 | 11 (7) | 85 | 7 | 9 ms |
| 7 | 69 | 10 (6) | 95 | 9 | 242 ms | 74 | 6 (2) | 91 | 4 | 9 ms |
| 8 | 63 | 17 (13) | 91 | 18 | 241 ms | 72 | 8 (5) | 92 | 6 | 9 ms |
| **all** | **505** | **112 (80)** | **738** | **110** | | **563** | **58 (27)** | **713** | **34** | |

Delivered rises on every seed, by 58 in all. Lost falls on seven seeds and holds on one (seed 5, 6 each). Collided bursts fall on seven seeds and rise on one (seed 5, 2 to 3, with two more bursts). There are 25 fewer bursts because a burst that is not lost does not have to be sent again. The notice time falls from 214 to 295 ms to 9 ms, which is the quieting's five-millisecond confirmation and the edge.
