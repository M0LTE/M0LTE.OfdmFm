# Carrier sense from the receiver's audio, every seed

The figures behind [docs/station-design.md](station-design.md), "Carrier sense from the receiver's audio (packet-net/pdn-soundmodem#966)". All are the gated tests' own output, `CarrierSenseComparisonTests`, over seeds 1 to 8, on the open receiver at the bench's levels (about -21 dBFS rms hiss, quieting to about -51 dBFS under a bare carrier). "Detection alone" is the station before the change; "carrier sense" is after. The scenarios and their lengths are in `docs/station-design.md` step 8; the soak is 240 s of traffic and 90 s to drain.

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
| 1 | 18/18, 8 | 13 of 34 | 217 ms | 18/18, 16 | 2 of 25 | 10 ms |
| 2 | 18/18, 10 | 11 of 33 | 197 ms | 18/18, 11 | 6 of 27 | 9 ms |
| 3 | 18/18, 10 | 17 of 34 | 205 ms | 18/18, 15 | 4 of 22 | 9 ms |
| 4 | 18/18, 15 | 4 of 28 | 230 ms | 18/18, 13 | 4 of 27 | 10 ms |
| 5 | 18/18, 8 | 17 of 40 | 188 ms | 18/18, 16 | 2 of 20 | 10 ms |
| 6 | 18/18, 13 | 7 of 28 | 228 ms | 18/18, 14 | 2 of 24 | 10 ms |
| 7 | 16/18, 3 | 25 of 49 | 284 ms | 18/18, 6 | 10 of 32 | 9 ms |
| 8 | 18/18, 7 | 13 of 32 | 180 ms | 18/18, 15 | 7 of 21 | 9 ms |
| **all** | **142/144, 74** | **107 of 278** | | **144/144, 106** | **37 of 198** | |

Seed 7 with detection alone loses two datagrams: the host's resend window is 120 s and both were still undelivered when it closed. Every datagram is delivered with the sense.

## The soak

240 s of mixed traffic among three stations (to one station or to everyone, 10 to 400 bytes, a seventh expedited, a twelfth cancelled by the host after 1 to 20 s), the A to B path fading 0, -20, -40, -20, 0 dB and then cut for 20 s, then 90 s to drain. The hosts resend nothing.

| seed | detection alone: delivered | lost (overlapped) | bursts | collided | notice | carrier sense: delivered | lost (overlapped) | bursts | collided | notice |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 68 | 17 (14) | 97 | 19 | 269 ms | 73 | 12 (9) | 97 | 8 | 9 ms |
| 2 | 64 | 9 (6) | 86 | 8 | 255 ms | 67 | 6 (2) | 86 | 2 | 9 ms |
| 3 | 60 | 13 (9) | 92 | 16 | 277 ms | 70 | 6 (2) | 86 | 2 | 9 ms |
| 4 | 51 | 20 (16) | 88 | 21 | 267 ms | 67 | 7 (3) | 86 | 6 | 9 ms |
| 5 | 60 | 19 (16) | 95 | 22 | 254 ms | 72 | 8 (4) | 92 | 4 | 9 ms |
| 6 | 60 | 15 (12) | 92 | 19 | 214 ms | 65 | 11 (7) | 87 | 8 | 9 ms |
| 7 | 64 | 15 (12) | 98 | 17 | 256 ms | 75 | 5 (1) | 93 | 2 | 9 ms |
| 8 | 56 | 24 (21) | 100 | 24 | 257 ms | 71 | 9 (6) | 94 | 6 | 9 ms |
| **all** | **483** | **132 (106)** | **748** | **146** | | **570** | **62 (34)** | **721** | **38** | |

Delivered rises on every seed, by 87 in all. Lost falls on every seed, by 70. Collided bursts fall on every seed, by 108, and there are 27 fewer bursts because a burst that is not lost does not have to be sent again. The notice time falls from 180 to 284 ms to 9 to 10 ms, which is the quieting's five-millisecond confirmation and the edge.