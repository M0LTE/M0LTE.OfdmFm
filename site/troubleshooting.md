---
title: Troubleshooting
description: Common problems with an OFDM-FM station and what to do about them.
---

Start with the first thing that matches. If nothing does, run again with `--detail --log run.txt` and [send us the log](report.html).

## It will not start

**`cannot open the cm108 PTT device "/dev/hidraw0": Access to the path '/dev/hidraw0' is denied`**
Your user cannot reach the PTT. The tool prints what to do on the next line: usually add yourself to the `audio` group ([Install](install.html)), log in again and replug the interface. Check you are on 0.123.0 or later, which installs the permission rule.

**`cannot open the sound device ...`**
The name is wrong or another program has the card. The next line says which. List the names with `aplay -L | grep plughw`, and stop anything else that uses the card, including a `pdn-soundmodem` service.

**`--call must be 1 to 16 characters of A-Z, 0-9, / and -`**
As it says. `call` and `answer` are stricter: a callsign with an optional suffix from 0 to 15.

## No answer to a ping

Work out which half of the path is failing. Watch the listening station while the other pings.

**The listener shows nothing at all.** It is not hearing you.

- Is your radio actually transmitting? Watch its TX light or listen on another receiver. You should hear a burst of rushing noise.
- Is the listener's squelch open? You should hear hiss on its radio.
- Is the transmit deviation set? See [Set up your radio](radio-setup.html).

**The listener shows `Heard ... but could not decode it`.** It hears you but cannot read you. Usual causes: transmit deviation far too high or too low, a channel too narrow for the signal (set `--occupied-bandwidth-khz 11` on a 12.5 kHz channel), or a weak path.

**The listener shows `Ping 1 from G4ABC-1 ...: answering` but you see no reply.** The fault is in the other direction: its transmit or your receive. Check the same things the other way round.

**The listener shows `not answered, receive only`.** It was started without `--ptt`.

**The listener shows `not for this station`.** Your `--to` does not match its `--call`.

**With `--detail`, a line says `a version this station does not know`.** The two ends run different versions. Update both. 0.9.0 and 0.8.x cannot talk to each other.

## It works but it is slow

- **Give it time.** A link starts at 0.25 kbit/s and climbs. Judge it after a minute or two of `traffic`, not after five pings.
- **Look at each direction.** The status line shows `out` and `back` separately. A slow direction points at one transmitter or one receiver.
- **Speaker and microphone connections** limit the audio band, and the rate with it. A data port is faster.
- **Transmit deviation.** Both too high and too low cost speed. Set it with `pdn-ofdm tone` (see [Set up your radio](radio-setup.html)).
- **A radio that is slow to key up** can lose the start of its bursts. The receiver notices a clipped start and the sender lengthens its lead-in by itself, except when less than about 100 ms is missing. If one direction stays slow, tell us.

## The channel looks busy when it is quiet

With `--detail`, `No hiss floor: the top of the band is too quiet` means the modem cannot hear receiver noise. The squelch is closed, or the receive audio is too quiet or stops too low. The link still works, but the modem is slower to notice other stations. Open the squelch; use the data port if you have one.

`Hiss floor -69 dBFS between 4 and 5 kHz` is normal on a handheld. Its audio stops below 10 kHz, so the modem listens for the noise lower down.

A channel line with a high `unreadable` figure means something else is on the frequency.

## The receive level is not set

- **`No receiver noise heard: open the squelch, or check the audio lead`**: do that and start again.
- **`Receive level not set: ...`**: something other than steady hiss was coming in. Start again on a clear channel.
- **`Receive level: hiss is too quiet ...`** or **`too loud`**: the sound card's capture control could not make up the difference. Turn the radio's receive audio up or down.

## The transmitter stays keyed

Press Ctrl-C, twice if you are running `call` or `answer`. If the radio is still keyed, unplug the interface's USB lead, and switch the radio off if you need to.

`transmit: keyed for 30 s and the audio output is not taking samples; PTT released` means the sound card stopped accepting audio and the tool let go of the PTT by itself. Replug the interface and start again. If it happens more than once, tell us what interface you use.

Then check your radio's transmit timer is set. See [Set up your radio](radio-setup.html).

## Something else

`Dropped a datagram for M0XYZ-1: no longer fits one burst at 3.2 kbit/s` means a test datagram was too big for a rate that has just fallen. Use a smaller `--size`.

Anything you cannot explain is worth a report. That is what the trial is for.
