---
title: Weak signals
description: How the OFDM-FM modem behaves as a path gets weaker, with measured figures.
---

The modem does not stop when a path gets poor. It slows down, and keeps slowing down, until it is sending a few hundred bits a second on a signal you would struggle to hear a voice on. A path a little too weak for ordinary packet may still carry data this way.

In simulation, the slow formats in 0.9.0 work several dB weaker than in 0.8.x.

## Bench check of 0.9.0

One bench check on two Tait TM8110 radios through attenuators at about -100 dBm gave 33.5 kbit/s both ways on an open 8 kHz audio path, and 19.8 kbit/s under an 11 kHz cap. The weaker-signal gain above is from simulation.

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

This has not yet been measured side by side on real radios. The figures below are from a simulation of a 25 kHz FM link, with both modems set to the same peak deviation through a flat data port. Each row is the signal needed for nine bursts in ten to decode, compared with 1200 baud AFSK on the same link.

| Modem rate | Against ordinary AX.25 packet | Against packet with IL2P |
| --- | --- | --- |
| 0.25 kbit/s (first contact) | 7 dB less signal needed | about 5 dB less |
| 0.55 kbit/s | 7 dB less | about 5 dB less |
| 2.7 kbit/s | 4 dB less | 1.5 dB less |
| 4.2 kbit/s | about 3 dB less | about the same |
| 8.7 kbit/s | about the same | 2 dB more |
| 23 kbit/s | about 10 dB more | about 13 dB more |
| 62 kbit/s | about 33 dB more | about 35 dB more |

What that means:

- **Reach.** The slowest formats get through with about 7 dB less signal than ordinary packet, and about 5 dB less than packet with IL2P error correction.
- **At that limit it is slow:** under 400 bit/s, and under 200 for a first contact. What it buys there is reach, not speed.
- **Where ordinary packet only just works,** the modem runs at about 9 kbit/s.
- **The fast rates need a strong signal.** That is the trade the modem makes for you, burst by burst.

Through a speaker and microphone connection ordinary packet needs 1.5 to 2 dB more signal than through a data port.

Fading and interference were not modelled, and the figures are good to about half a decibel. The squelch must be open at these levels: they are near or below where a squelch closes. The method and the full tables are in [the sensitivity study](https://github.com/M0LTE/M0LTE.OfdmFm/blob/main/docs/sensitivity.md).

That is what the trial is for. If you have a path that ordinary packet cannot use, try it and [tell us what happened](report.html).
