---
title: Set up your radio
description: Squelch, transmit timer, transmit deviation and the optional bandwidth limit for an OFDM-FM station.
next: first-contact.html
nexttitle: First contact
---

Three things to set before you transmit, and one that is optional. The modem sets the receive level for you.

## 1. Open the squelch

Turn the squelch fully open, so you hear constant hiss when nobody is transmitting. Leave it there.

The modem listens to that hiss. When it drops, a carrier has arrived, and the modem knows the channel is in use well before it could decode anything. You do not need to wire a squelch or carrier signal to your interface. With the squelch closed the start of every burst is clipped and the link is slower and less polite.

If your radio has a tone squelch (CTCSS or DCS) on receive, turn that off too. On a handheld, also turn off squelch tail elimination (STE): it mutes the receiver after every burst.

## 2. Set the transmit timer

Set your radio's time-out timer to 90 seconds or the nearest setting above it.

No data transmission from the modem lasts 30 seconds, and the level-setting tone in step 4 lasts 60, so the timer never gets in the way. It is there for the day something goes wrong: a crash or a power cut while the radio is keyed.

## 3. On a 12.5 kHz channel, limit the bandwidth

This one is optional. With no limit the modem uses the full width of a 25 kHz channel, so on 25 kHz spacing skip this step. To fit a 12.5 kHz channel, add this to every command except `pdn-ofdm tone`:

```
--occupied-bandwidth-khz 11
```

The figure is the width of your transmitted signal, not the channel spacing: 11 fits a 12.5 kHz channel. The modem then holds every transmission to it, the Morse identification included, and tells the other station, so both ends choose rates that fit.

When you set a limit the tool says it is "unverified". That is expected: the modem assumes a typical transmitter, 5.85 kHz peak deviation at full scale, until another station has measured yours. Until then the limit only holds if your transmit deviation is right, so set it (below).

## 4. Set the transmit deviation

Deviation is how far your audio swings the transmitter's frequency: how loud you are on the air. The aim is the radio's normal peak deviation on the modem's loudest bursts, and no more. Too little costs you speed. Too much drives the radio's limiter, which distorts the signal and also costs you speed.

`pdn-ofdm tone` sends a steady tone so you can find the right level by the carrier null:

```sh
pdn-ofdm tone --device plughw:CARD=Device,DEV=0 --ptt cm108:/dev/hidraw0 --call G4ABC-1 --channel 25
```

Use `--channel 25` for a 25 kHz channel or `--channel 12.5` for a 12.5 kHz channel, or `--deviation KHZ` for another peak deviation. The tool does not listen first, so check the channel is clear. It sends your callsign in Morse when one is due, then the tone for 60 seconds (`--seconds` takes 1 to 60).

Watch the carrier on an SDR waterfall or through a narrow CW filter. While the tone is on the air, the arrow keys change the level: Up and Down by 1 dB, Left and Right by 0.1 dB. Start low and raise it until the carrier first vanishes: the modem's bursts then peak at 5.0 kHz for a 25 kHz channel or 2.5 kHz for a 12.5 kHz channel. If the tone ends first, run it again; it starts from where you left it.

The level is saved for that sound card when the tone ends. Every later `pdn-ofdm` command uses it, and so does the service. You do not set it anywhere else.

If the carrier never vanishes with the level at its highest, or has gone at its lowest, change the radio's own input gain and start again.

## Receive level

You do not set the receive level. When `pdn-ofdm` starts, it listens to the receiver's hiss for a few seconds, up to about 20, sets the sound card's capture level from it and prints what it set. Start it with the squelch open and the channel clear. The daemon does the same, unless you have set a capture level in its config or on its page.

## What you do not set

You do not set the receive level, a TXDELAY, a rate, a band or a mode. [What adjusts itself](what-adjusts-itself.html) has the full list.
