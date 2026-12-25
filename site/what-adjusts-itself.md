---
title: What adjusts itself
description: Which link settings the OFDM-FM modem works out for itself, which you set, and which your software still sets.
---

Almost everything about a link is worked out by the modem, separately for each station you talk to and for each direction. This page says exactly what, and what is left to you.

## The modem sets these

| Setting | How |
| --- | --- |
| Data rate | The receiving station measures each burst and tells the sender what it can take. A failed burst steps the rate down at once; clean bursts step it back up. It aims to lose about one burst in fifty |
| Audio band, top edge | One of sixteen tops from 1 to 8 kHz, learned from the probe at first contact and from later bursts. A radio that passes nothing above 3 kHz is found out within a couple of bursts |
| Audio band, bottom edge | One of four low edges from 211 to 492 Hz. A low cut in the audio path is found the same way, and the modem keeps its data above it |
| Key-up allowance (TXDELAY) | The lead-in at the start of each burst. Starts at 88 ms; lengthened if the start of your bursts arrives clipped or replies to you go missing, trimmed when the other station can time your carrier. 72 to 300 ms |
| Burst length | Follows the rate. About 2.5 seconds at most, and 0.26 s more when a probe follows, unless a single datagram needs longer |
| When to transmit | It listens first, waits a short random time, and gives the station just spoken to the first turn |
| Carrier detection | Read from the receiver's own hiss, with the squelch open. No carrier wiring is needed |
| Receive audio level | Set at start from the receiver's hiss, by `pdn-ofdm` and the daemon |
| Sample-clock difference | Two sound cards never run at quite the same rate. The receiver follows the difference through each burst |
| The bandwidth limit, once you set it | Applied to every transmission, the Morse identification included, and told to the other station, so it only asks for rates that fit |
| Identification | With your first transmission, then every 15 minutes while active |

Nothing here is saved between runs. A station that restarts learns again within a few exchanges. What it knows about a station it has not heard for ten minutes is forgotten.

## You set these

| Setting | Where |
| --- | --- |
| Your callsign | `--call` |
| Transmit deviation | Your sound card's mixer, set with `pdn-ofdm tone`. See [Set up your radio](radio-setup.html) |
| Squelch | Open, on the radio |
| Bandwidth limit, if your channel needs one | `--occupied-bandwidth-khz` |
| Frequency and power | The radio |

## The link layer on top

Connected packet (AX.25) has its own settings: how many frames to send before waiting, and how long to wait for an acknowledgement. Whether these adjust themselves depends on what is running the modem.

| | packet.net node, and `pdn-ofdm call` / `answer` | pdn-soundmodem with BPQ or kernel AX.25 |
| --- | --- | --- |
| Frames per turn (window, MAXFRAME) | Set by the modem: one until the rates are known, then as many as one burst carries, up to 32 | Yours to set |
| Acknowledgement timer (T1, FRACK) | Set by the modem for each burst, and paused while the channel is busy | Yours to set |
| When to acknowledge (T2, RESPTIME) | As soon as the burst has been received | Yours to set |
| Recovery after a lost burst | Asks again at once, because the modem says the burst was lost | Waits for the timer |
| KISS TXDELAY, persistence, slot time | Not used | Ignored: the modem handles these itself |

So over KISS your software's own timers apply. Set them generously, because a first contact goes at 0.25 kbit/s. The daemon's [trial page](https://github.com/packet-net/pdn-soundmodem/blob/main/docs/17-trial-ofdm-fm.md) has working LinBPQ figures.

## Fixed, for now

- A first contact always goes at 0.25 kbit/s with an 88 ms key-up allowance.
- Every tone in use carries the same amount of data. The modem picks how many tones to use and how much each carries, but does not yet load them individually.
- There is no correction for a moving station, which is why mobile use is not supported yet.
