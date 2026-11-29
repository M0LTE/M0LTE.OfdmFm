# Carrier sense from the receiver's audio, every seed

The figures behind [docs/station-design.md](station-design.md), "Carrier sense from the receiver's audio (packet-net/pdn-soundmodem#966)". All are the gated tests' own output, `CarrierSenseComparisonTests`, over seeds 1 to 8, on the open receiver at the bench's levels (about -21 dBFS rms hiss, quieting to about -51 dBFS under a bare carrier).

"Detection alone" is the combined code with the carrier sense turned off, which is main (0.3.6, with the per-request random wait and the answer-first rule of packet-net/pdn-soundmodem#899 and the reserved reply turn of #986) as it behaves. The carrier-sense figures are from 0.3.7, where a station that started under a carrier or a burst can read its floor later. "Carrier sense" is the same code with it on. The scenarios and their lengths are in `docs/station-design.md` step 8; the soak is 240 s of traffic and 90 s to drain.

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
| 1 | 18/18, 11 | 8 of 27 | 194 ms | 18/18, 18 | 0 of 20 | 10 ms |
| 2 | 18/18, 12 | 7 of 32 | 93 ms | 18/18, 16 | 2 of 24 | 10 ms |
| 3 | 18/18, 14 | 8 of 24 | 53 ms | 18/18, 16 | 0 of 22 | 10 ms |
| 4 | 18/18, 11 | 10 of 31 | 261 ms | 18/18, 14 | 8 of 26 | 10 ms |
| 5 | 18/18, 16 | 4 of 20 | 196 ms | 18/18, 15 | 3 of 24 | 10 ms |
| 6 | 18/18, 16 | 2 of 22 | 311 ms | 18/18, 15 | 4 of 24 | 10 ms |
| 7 | 18/18, 14 | 6 of 23 | 220 ms | 18/18, 17 | 0 of 21 | 10 ms |
| 8 | 18/18, 15 | 6 of 22 | 222 ms | 18/18, 13 | 4 of 25 | 10 ms |
| **all** | **144/144, 109** | **51 of 201** | | **144/144, 124** | **21 of 186** | |

Every datagram is delivered in both modes on every seed. Collided bursts fall on seven seeds and rise on one, seed 6 (2 to 4); the totals fall by 30 of 51. First-try delivery rises on five seeds and falls on three, seeds 5 (16 to 15), 6 (16 to 15) and 8 (15 to 13); the total rises from 109 to 124.

## The soak

240 s of mixed traffic among three stations (to one station or to everyone, 10 to 400 bytes, a seventh expedited, a twelfth cancelled by the host after 1 to 20 s), the A to B path fading 0, -20, -40, -20, 0 dB and then cut for 20 s, then 90 s to drain. The hosts resend nothing.

| seed | detection alone: delivered | lost (overlapped) | bursts | collided | notice | carrier sense: delivered | lost (overlapped) | bursts | collided | notice |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 60 | 24 (21) | 93 | 19 | 252 ms | 81 | 3 (0) | 94 | 2 | 9 ms |
| 2 | 58 | 15 (11) | 90 | 13 | 243 ms | 69 | 4 (2) | 88 | 4 | 9 ms |
| 3 | 64 | 12 (6) | 92 | 13 | 253 ms | 69 | 6 (0) | 87 | 0 | 9 ms |
| 4 | 65 | 6 (2) | 85 | 6 | 282 ms | 67 | 7 (3) | 85 | 6 | 9 ms |
| 5 | 64 | 16 (12) | 93 | 15 | 272 ms | 73 | 6 (2) | 91 | 5 | 9 ms |
| 6 | 58 | 19 (17) | 84 | 16 | 214 ms | 68 | 9 (5) | 83 | 5 | 9 ms |
| 7 | 67 | 13 (9) | 95 | 10 | 256 ms | 76 | 4 (0) | 93 | 0 | 9 ms |
| 8 | 68 | 12 (8) | 92 | 13 | 242 ms | 73 | 7 (4) | 92 | 4 | 9 ms |
| **all** | **504** | **117 (86)** | **724** | **105** | | **576** | **46 (16)** | **713** | **26** | |

Delivered rises on every seed, by 72 in all. Lost falls on seven seeds and rises on one (seed 4, 6 to 7; its overlapped losses rise from 2 to 3). Collided bursts fall on seven seeds and hold on one (seed 4, 6 each). There are 11 fewer bursts because a burst that is not lost does not have to be sent again. The notice time falls from 214 to 282 ms to 9 ms, which is the quieting's five-millisecond confirmation and the edge.
