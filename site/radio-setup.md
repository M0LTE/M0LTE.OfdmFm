---
title: Set up your radio
description: Squelch, transmit timer, audio levels and the optional bandwidth limit for an OFDM-FM station.
next: first-contact.html
nexttitle: First contact
---

Three things to set, and one that is optional. Do the first three before you transmit at all.

## 1. Open the squelch

Turn the squelch fully open, so you hear constant hiss when nobody is transmitting. Leave it there.

The modem listens to that hiss. When it drops, a carrier has arrived, and the modem knows the channel is in use well before it could decode anything. With the squelch closed the start of every burst is clipped and the link is slower and less polite.

If your radio has a tone squelch (CTCSS or DCS) on receive, turn that off too.

## 2. Set the transmit timer

Set your radio's time-out timer to 30 seconds or the nearest setting above it.

No single transmission from the modem lasts that long, so the timer never gets in the way. It is there for the day something goes wrong: a crash or a power cut while the radio is keyed.

## 3. On a 12.5 kHz channel, limit the bandwidth

This one is optional. With no limit the modem uses the full width of a 25 kHz channel, so on 25 kHz spacing skip this step. To fit a 12.5 kHz channel, add this to every command:

```
--occupied-bandwidth-khz 11
```

The figure is the width of your transmitted signal, not the channel spacing: 11 fits a 12.5 kHz channel. The modem then keeps every burst inside it and tells the other station, so both ends choose rates that fit.

When you set a limit the tool says it is "unverified". That is expected: the modem is assuming a typical transmitter until another station has measured yours. Until then the limit only holds if your transmit level is right, so set the level (below) with the limit on.

## 4. Set the audio levels

`pdn-ofdm` switches off the sound card's automatic gain and microphone boost when it starts, and says so. The levels themselves are yours to set, with `alsamixer` (press F6 to pick the card, F4 for capture, F3 for playback).

### Receive

With the squelch open and nobody transmitting, watch the level:

```sh
arecord -D plughw:CARD=Device,DEV=0 -f S16_LE -r 48000 -c 1 -V mono /dev/null
```

Adjust the capture level until the hiss sits around a third of the way up the meter. It must never reach the top. A little quiet is harmless; clipping is not.

### Transmit

Deviation is how far your audio swings the transmitter's frequency: how loud you are on the air. The aim is the radio's normal peak deviation on the modem's loudest bursts, and no more. Too little costs you speed. Too much drives the radio's limiter, which distorts the signal and also costs you speed.

- **With a deviation meter or a second receiver that shows deviation:** run a ping (next page) and adjust the playback level until the bursts peak at your radio's rated deviation for the channel.
- **Without one:** start with the playback level low. Run `traffic` for a minute at a time (see [Longer tests](longer-tests.html)), raise the level a step between runs, and watch the `out` rate in the status line. Stop when it no longer improves, then go back one step.

Set the level with the mixer first. The `--level` option trims the modem's data bursts in decibels if the mixer's steps are too coarse (`--level -6` halves them). It does not change the Morse identification, so do not use it in place of the mixer.

Write down the mixer settings that work. Different radios need very different levels.

## What you do not set

You do not set a TXDELAY, a rate or a mode. The modem measures how quickly your radio keys up, what audio band it passes and what rate each direction supports, and it does this for each station it talks to.
