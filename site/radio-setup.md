---
title: Set up your radio
description: Squelch, transmit timer, transmit deviation and the optional bandwidth limit for an OFDM-FM station.
next: first-contact.html
nexttitle: First contact
---

Three things to set before you transmit, and one that is optional. The modem sets the receive level for you.

## 1. Open the squelch

Turn the squelch fully open, so you hear constant hiss when nobody is transmitting. Leave it there.

The modem listens to that hiss. When it drops, a carrier has arrived, and the modem knows the channel is in use well before it could decode anything. You do not need to wire a squelch or carrier signal to your interface. With the squelch closed the modem cannot hear the hiss, and it misses the start of every burst.

If your radio has a tone squelch (CTCSS or DCS) on receive, turn that off too.

## 2. Set the transmit timer

Set your radio's time-out timer to 30 seconds or the nearest setting above it.

No single transmission from the modem lasts that long, so the timer never gets in the way. It is there for the day something goes wrong: a crash or a power cut while the radio is keyed.

## 3. On a 12.5 kHz channel, limit the bandwidth

This one is optional. With no limit the modem uses the full width of a 25 kHz channel, so on 25 kHz spacing skip this step. To fit a 12.5 kHz channel, add this to every station command (everything except `pdn-ofdm tone`, which has no bandwidth limit):

```
--occupied-bandwidth-khz 11
```

The figure is the width of your transmitted signal, not the channel spacing: 11 fits a 12.5 kHz channel. The modem then keeps every transmission inside it, at the transmit deviation it knows of, and tells the other station, so both ends choose rates that fit. The Morse identification is held to the limit too.

When you set a limit the tool says it is "unverified". That is expected: the modem assumes a typical transmitter, 5.85 kHz peak deviation at full scale, until another station has measured yours. Until then the limit only holds if your transmit deviation is right, so set your deviation (below).

## 4. Set the transmit deviation

Deviation is how far your audio swings the transmitter's frequency: how loud you are on the air. The aim is the radio's normal peak deviation on the modem's loudest bursts, and no more. Too little costs you speed. Too much drives the radio's limiter, which distorts the signal and also costs you speed.

`pdn-ofdm tone` sends a steady tone so you can find the right level by the carrier null:

```sh
pdn-ofdm tone --device plughw:CARD=Device,DEV=0 --ptt cm108:/dev/hidraw0 --call G4ABC-1 --channel 25
```

Use `--channel 25` for a 25 kHz channel or `--channel 12.5` for a 12.5 kHz channel, or `--deviation KHZ` for another rated deviation. The tone runs for 20 seconds by default (`--seconds` takes 1 to 25). Watch the carrier on an SDR waterfall or through a narrow CW filter. Raise the radio or sound card level from low until the carrier first vanishes: the modem's bursts then peak at 5.0 kHz for a 25 kHz channel or 2.5 kHz for a 12.5 kHz channel. It sends your callsign in Morse first when one is due. It takes no `--occupied-bandwidth-khz`.

Set the level with the mixer first. The `--level` option trims the modem's bursts and the Morse identification together in decibels if the mixer's steps are too coarse (from -30 to +0.4 dB). It is not a substitute for the mixer.

Write down the mixer settings that work. Different radios need very different levels.

## Receive level

You do not set the receive level. When `pdn-ofdm` starts, it sets the sound card's capture level from the receiver's hiss and prints what it set. It waits a few seconds first while it listens. The daemon does the same unless you have set a capture level yourself.

## What you do not set

You do not set the receive level, a TXDELAY, a rate, a band or a mode. [What adjusts itself](what-adjusts-itself.html) has the full list.
