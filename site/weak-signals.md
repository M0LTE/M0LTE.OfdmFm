---
title: Weak signals
description: How the OFDM-FM modem behaves as a path gets weaker, with measured figures.
---

The modem does not stop when a path gets poor. It slows down, and keeps slowing down, until it is sending a few hundred bits a second on a signal you would struggle to hear a voice on. A path a little too weak for ordinary packet may still carry data this way.

## Measured on the bench

Two stations, each on a commercial FM mobile radio, joined through attenuators so the signal at the receiver could be set. Each row was started from cold, with no settings changed between them. These runs were made in November 2026 with the modem's prototype.

| Signal at the receiver | Rate the link settled at | Bursts delivered |
| --- | --- | --- |
| -78 dBm (strong) | 62 kbit/s each way | 509 of 511 |
| -108 dBm | 21 kbit/s each way | 44 of 44 |
| -118 dBm | 10 to 11 kbit/s | 53 of 55 |
| -120 dBm | 4 to 5 kbit/s | 46 of 71 |
| -124 dBm | 1.1 kbit/s, one way | 31 of 35 |

Things to notice:

- **The rate follows the path over a range of more than 45 dB**, with no setting touched.
- **From cold, each station was within one step of its settled rate by its second to fourth burst** at every level.
- **At -120 dBm most of the losses were the two stations transmitting at once.** The signal was too weak for either to hear the other's carrier arrive. The modem has since gained a second way to tell the channel is busy at weak signal.
- **At -124 dBm** the modem was using only the tones below 1.5 kHz, at its slowest rates, and still delivering.

The slowest format, used for a first contact, is 0.25 kbit/s. On this bench it reached to about -125 dBm.

## When the path changes

- **A 10 dB drop cost one burst in each direction.** The station that missed it said so at once, and named a rate that worked.
- **A path cut altogether** had both stations back at the first-contact rate within about 80 seconds, and they found each other on the first burst after it returned.
- **Recovery after a deep fade** took about 90 seconds and nine bursts to climb from 5 kbit/s back to 55 and 62 kbit/s, with nothing lost on the way.

## What these figures are not

They are one pair of radios with flat audio connections, on a bench, with a steady signal. Your radios, audio path and noise level will differ, and a real path fades.

## Against 1200 baud packet

This has not yet been measured side by side on real radios. In a simulation of a 25 kHz FM link, with both modems set to the same peak deviation:

- The modem's slowest formats still decoded nine bursts in ten with about 6 to 7 dB less signal than ordinary 1200 baud AX.25 packet.
- Against 1200 baud packet with modern error correction (IL2P), the gap was about 4 to 5 dB.
- At that limit the modem is slow, under 200 bit/s. What it buys there is reach, not speed.
- Where 1200 baud packet only just works, the modem should run at a few kbit/s.

Fading and interference were not modelled. The squelch must be open at these levels: they are near or below where a squelch closes.

That is what the trial is for. If you have a path that ordinary packet cannot use, try it and [tell us what happened](report.html).
