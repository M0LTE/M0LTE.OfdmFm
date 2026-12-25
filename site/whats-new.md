---
title: What's new in 0.9.0
description: The on-air changes in OFDM-FM 0.9.0, what they mean for your link, and the known limits.
---

Version 0.9.0 brings a new on-air format. It is not compatible with 0.8.x, so both ends of a link must be upgraded to 0.9.0 before they will talk to each other.

## What changed

- **The modem fits the radio.** Formats are now a low edge (4 choices), a top edge (16 choices) and a rate step (32), 2048 in all. The modem uses the audio band each radio really passes, including a low cut around 300 Hz.
- **A probe at first contact.** A short probe follows the first burst to a station and measures the path. The receiving station then picks its edges from that measurement. There is no band setting for you to choose.
- **Weak signals.** In simulation, the slow formats work several dB weaker than in 0.8.x.
- **Slow key-up.** If a radio clips the start of a transmission, the receiver detects it and tells the sender how much was missing. The sender lengthens its lead-in by itself.
- **Carrier sense from the receiver's own hiss.** There is no squelch or carrier wiring to your interface.
- **The occupied-bandwidth cap holds.** When set, every transmission stays inside it, at any transmit deviation the station knows of. The Morse identification is held to it too (in pdn-soundmodem).
- **Fewer levels to set.** The receive level sets itself at start in `pdn-ofdm` and the daemon. Setting transmit deviation uses `pdn-ofdm tone`; see [Set up your radio](radio-setup.html).

## One bench check

One bench check on two Tait TM8110 radios through attenuators at about -100 dBm gave 33.5 kbit/s both ways on an open 8 kHz audio path, and 19.8 kbit/s under an 11 kHz cap. Everything else in this list comes from simulation.

## Known limits

- A start clipped by less than about 100 ms is not cured.
- Three stations sharing a channel under heavy impulse noise deliver a few percent less than 0.8.x.
- Two stations that start at the same instant can collide for some seconds.
- Occupied bandwidth has not been measured at RF.
