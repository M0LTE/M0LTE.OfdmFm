---
title: What's new in 0.9.0
description: The on-air changes in OFDM-FM 0.9.0, what they mean for your link, and the known limits.
---

Version 0.9.0 brings a new on-air format. It is not compatible with 0.8.x, so both ends of a link must be upgraded to 0.9.0 before they will talk to each other.

## What changed

- **The modem fits the radio.** Formats are now a low edge (4 choices), a top edge (16 choices) and a rate step (32), 2048 in all. The modem finds the audio band each radio really passes, at the bottom as well as the top. There is no band setting.
- **A probe at first contact.** A short probe follows each identification, and other bursts now and then. The station that hears it measures the whole audio band at once.
- **Weak signals.** In simulation, the slow formats' payloads are read 4 dB or more further down than in 0.8.x. A whole burst gains less, because the header now gives out first: first contact works 1.5 to 2 dB weaker, and the next slowest format is unchanged. [Weak signals](weak-signals.html) has the figures against 1200 baud packet.
- **Slow key-up.** If a radio clips the start of a transmission, the receiver detects it and tells the sender how much was missing. The sender lengthens its lead-in by itself.
- **Steadier carrier sense.** The modem still hears a carrier arrive from the drop in receiver hiss, with no wiring. It now follows a change in receive level, and learns the hiss even when it starts on a busy channel.
- **The occupied-bandwidth cap holds.** When you set the limit, the modem holds every transmission to it whatever your transmitter's measured deviation. In `pdn-ofdm` and the daemon that includes the Morse identification.
- **Fewer levels to set.** The receive level sets itself at start in `pdn-ofdm` and the daemon. You set transmit deviation with `pdn-ofdm tone`: see [Set up your radio](radio-setup.html).

## Since 0.9.0

0.10.3 uses the same on-air format as 0.9.0. Update both ends anyway: they must agree on how long to wait for a reply.

- **Handhelds.** The modem hears other stations on receive audio that stops below 10 kHz, such as a handheld's speaker connector.
- **Stations that only listen.** `pdn-ofdm listen` announces its address, so one-way traffic to it speeds up as it should.
- **Fewer collisions after long bursts.** The wait for a reply now allows for the time a Raspberry Pi 4 takes to decode a long burst.
- **Transmit level with the arrow keys.** `pdn-ofdm tone` sets it and saves it: see [Set up your radio](radio-setup.html).

## Bench checks

Two short runs on two Tait TM8110 radios joined through attenuators, each end on a Raspberry Pi 4. The first was on the released 0.9.0; the second on a build two fixes before it:

- **About -78 dBm:** both directions settled at about 61 kbit/s within a minute, on the audio band from 300 or 400 Hz up to 8 kHz. 202 of 206 datagrams arrived.
- **About -100 dBm:** 33.5 kbit/s both ways, and 19.8 kbit/s under an 11 kHz cap.

The fastest format, 70 kbit/s, was not chosen in either run. Everything else is simulation so far. There is a longer write-up in [the release post](https://m0lte.uk/posts/ofdm-fm-0-9/).

## Known limits

- A start clipped by less than about 100 ms is not cured.
- Three stations sharing a channel under heavy impulse noise deliver a few percent less than 0.8.x ([#193](https://github.com/M0LTE/M0LTE.OfdmFm/issues/193)).
- Two stations that start at the same instant can collide for some seconds ([#185](https://github.com/M0LTE/M0LTE.OfdmFm/issues/185)).
- Occupied bandwidth has not been measured at RF.
