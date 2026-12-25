---
title: What's new in 0.9.0
description: The on-air changes in OFDM-FM 0.9.0, what they mean for your link, and the known limits.
---

Version 0.9.0 brings a new on-air format. It is not compatible with 0.8.x, so both ends of a link must be upgraded to 0.9.0 before they will talk to each other.

## What changed

- **The modem fits the radio.** Formats are now a low edge (4 choices), a top edge (16 choices) and a rate step (32), 2048 in all. The modem finds the audio band each radio really passes, at the bottom as well as the top. There is no band setting.
- **A probe at first contact.** A short probe follows each identification, and other bursts now and then. The station that hears it measures the whole audio band at once.
- **Weak signals.** In simulation, the slow formats are read a few dB further down than in 0.8.x.
- **Slow key-up.** If a radio clips the start of a transmission, the receiver detects it and tells the sender how much was missing. The sender lengthens its lead-in by itself.
- **Steadier carrier sense.** The modem still hears a carrier arrive from the drop in receiver hiss, with no wiring. It now follows a change in receive level, and learns the hiss even when it starts on a busy channel.
- **The occupied-bandwidth cap holds.** When you set the limit, the modem holds every transmission to it whatever your transmitter's measured deviation. In `pdn-ofdm` and the daemon that includes the Morse identification.
- **Fewer levels to set.** The receive level sets itself at start in `pdn-ofdm` and the daemon. You set transmit deviation with `pdn-ofdm tone`: see [Set up your radio](radio-setup.html).

## One bench check

One bench check on two Tait TM8110 radios through attenuators at about -100 dBm gave 33.5 kbit/s both ways on an open 8 kHz audio path, and 19.8 kbit/s under an 11 kHz cap. Everything else is simulation so far.

## Known limits

- A start clipped by less than about 100 ms is not cured.
- Three stations sharing a channel under heavy impulse noise deliver a few percent less than 0.8.x ([#193](https://github.com/M0LTE/M0LTE.OfdmFm/issues/193)).
- Two stations that start at the same instant can collide for some seconds ([#185](https://github.com/M0LTE/M0LTE.OfdmFm/issues/185)).
- Occupied bandwidth has not been measured at RF.
