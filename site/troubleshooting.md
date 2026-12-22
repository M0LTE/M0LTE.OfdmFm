---
title: Troubleshooting
description: Common problems with an OFDM-FM station and what to do about them.
---

Start with the first thing that matches. If nothing does, run again with `--detail --log run.txt` and [send us the log](report.html).

## It will not start

**`cannot open the cm108 PTT device "/dev/hidraw0": Access to the path '/dev/hidraw0' is denied`**
Your user cannot reach the PTT. Add yourself to the `audio` group and add the udev rule, both on the [Install](install.html) page, then replug the interface and log in again.

**`cannot open the sound device ...`**
The name is wrong or another program has the card. List the names with `aplay -L | grep plughw`, and stop anything else that uses the card, including a `pdn-soundmodem` service.

**`the modem refused the callsign`**
`--call` takes 1 to 16 characters: letters, digits, `/` and `-`.

## No answer to a ping

Work out which half of the path is failing. Watch the listening station while the other pings.

**The listener shows nothing at all.** It is not hearing you.

- Is your radio actually transmitting? Watch its TX light or listen on another receiver. You should hear a burst of rushing noise.
- Is the listener's squelch open? You should hear hiss on its radio.
- Are the audio levels reasonable at both ends? See [Set up your radio](radio-setup.html).

**The listener shows `Heard ... but could not decode it`.** It hears you but cannot read you. Usual causes: transmit level far too high or too low, a channel too narrow for the signal (set `--occupied-bandwidth-khz 11` on a 12.5 kHz channel), or a weak path.

**The listener shows `Heard G4ABC-1: 1 datagram` but you see no reply.** The fault is in the other direction: its transmit or your receive. Check the same things the other way round. Was the listener started with `--ptt`?

**With `--detail`, a line says `a version this station does not know`.** The two ends run different versions. Update both.

## It works but it is slow

- **Give it time.** A link starts at 0.25 kbit/s and climbs. Judge it after a minute or two of `traffic`, not after five pings.
- **Look at each direction.** The status line shows `out` and `back` separately. A slow direction points at one transmitter or one receiver.
- **Speaker and microphone connections** limit the audio band, and the rate with it. A data port is faster.
- **Transmit level.** Both too high and too low cost speed. Try a step either way.
- **Stuck around 5 kbit/s with a handheld or a slow-keying radio?** That is a known gap when the other station cannot see your carrier arrive. Make sure the other station's squelch is open, and tell us.

## The channel looks busy when it is quiet

With `--detail`, `No hiss floor: the top of the band is too quiet` means the modem cannot hear receiver noise. The squelch is closed, or the audio path filters out everything above 10 kHz. The link still works, but the modem is slower to notice other stations. Open the squelch; use the data port if you have one.

A channel line with a high `unreadable` figure means something else is on the frequency.

## The transmitter stays keyed

Press Ctrl-C. If the radio is still keyed, unplug the interface's USB lead, and switch the radio off if you need to.

`transmit: keyed for 30 s and the audio output is not taking samples; PTT released` means the sound card stopped accepting audio and the tool let go of the PTT by itself. Replug the interface and start again. If it happens more than once, tell us what interface you use.

Then check your radio's transmit timer is set. See [Set up your radio](radio-setup.html).

## Something else

Lines such as `Dropped ...: no longer fits one burst at the new rate` are the modem telling you a test datagram was too big for a rate that has just fallen. Use a smaller `--size`.

Anything you cannot explain is worth a report. That is what the trial is for.
