---
title: Set up your radio
description: Squelch, audio levels, bandwidth limit and transmit timer for an OFDM-FM station.
next: first-contact.html
nexttitle: First contact
---

Four things to set before you transmit. None of them is fiddly, and you only do them once.

## 1. Open the squelch

Turn the squelch fully open, so you hear constant hiss when nobody is transmitting. Leave it there.

The modem listens to that hiss. When it drops, a carrier has arrived, and the modem knows the channel is in use well before it could decode anything. With the squelch closed the start of every burst is clipped and the link is slower and less polite.

If your radio has a tone squelch (CTCSS or DCS) on receive, turn that off too.

## 2. Set the transmit timer

Set your radio's time-out timer to 30 seconds or the nearest setting above it.

No single transmission from the modem lasts that long, so the timer never gets in the way. It is there for the day something goes wrong: a crash or a power cut while the radio is keyed.

## 3. Set the bandwidth limit

On a 25 kHz channel you can leave this alone to begin with. On a **12.5 kHz channel, set the limit to 11** every time you run the tool:

```
--occupied-bandwidth-khz 11
```

The figure is the width of your transmitted signal, not the channel spacing: 11 for a 12.5 kHz channel, 16 for a 25 kHz one. Without a limit the modem uses all the audio bandwidth it finds, which is too wide for a narrow channel.

When you set a limit the tool says it is "unverified". That is expected: it means the modem is assuming a typical transmitter until another station has measured yours.

## 4. Set the audio levels

`pdn-ofdm` switches off the sound card's automatic gain and microphone boost when it starts, and prints what it found. The levels themselves are yours to set, with `alsamixer` (press F6 to pick the card, F4 for capture, F3 for playback).

### Receive

With the squelch open and nobody transmitting, watch the level:

```sh
arecord -D plughw:CARD=Device,DEV=0 -f S16_LE -r 48000 -c 1 -V mono /dev/null
```

Adjust the capture level until the hiss sits around a third of the way up the meter. It must never reach the top. Too quiet is harmless over a wide range; clipping is not.

### Transmit

The aim is the radio's normal peak deviation on the modem's loudest bursts, and no more. Too little costs you speed. Too much drives the radio's limiter, which distorts the signal and also costs you speed.

- **With a deviation meter or a second receiver that shows deviation:** run a ping (next page) and adjust the playback level until the bursts peak at your radio's rated deviation for the channel.
- **Without one:** start with the playback level low. Run `traffic` for a minute at a time (see [Longer tests](longer-tests.html)), raise the level a step between runs, and watch the rate the other station reports. Stop when it no longer improves, then go back one step.

The `--level` option trims the modem's output in decibels if your mixer's steps are too coarse. `--level -6` halves it.

Write down the mixer settings that work. Different radios need very different levels.

## What you do not set

There is no TXDELAY, no rate, no mode and no tuning. The modem measures how quickly your radio keys up, what audio band it passes and what rate each direction supports, and it does this for each station it talks to.
