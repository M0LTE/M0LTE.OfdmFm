---
title: What you need
description: The radio, interface and computer an OFDM-FM station needs.
next: install.html
nexttitle: Install
---

You need the same three things at each end of the link.

## A computer

- A 64-bit Linux machine: Debian 11 or newer, Ubuntu 22.04 or newer, or 64-bit Raspberry Pi OS. Intel/AMD and ARM are both supported.
- A Raspberry Pi 4 is enough. 32-bit systems are not supported.

## An FM radio

Any FM transceiver with an audio input and output you can reach will do. The better the audio path, the faster the link.

- **Best:** a data or "9600" port, which gives flat audio straight from the receiver and into the modulator.
- **Works:** the speaker and microphone connections. The radio's voice filters narrow the audio, so expect lower rates.
- The radio must be able to run with its **squelch open**. The modem needs to hear the receiver all the time, noise included.
- Use a radio with a **transmit time-out timer** and set it. See [Set up your radio](radio-setup.html).

## A sound interface with PTT

The computer needs a sound card for the radio's audio and a way to key the transmitter.

- **Sound:** any USB sound interface that runs at 48 kHz. Radio interfaces built on the CM108 chip are common and work well.
- **PTT** (the line that keys your transmitter), one of:
  - a CM108 interface's own PTT output, which is one of the chip's general-purpose pins (GPIO; most radio interfaces use pin 3);
  - a serial port's RTS or DTR line.

Voice-operated keying (VOX) is not suitable.

> **Interfaces that latch.** On some interfaces, the AIOC cable among them, the PTT stays on if the program that keyed it is killed. `pdn-ofdm` releases the PTT when it stops, when you press Ctrl-C and when a terminal session drops, but nothing can release it after a power cut or a crash. Your radio's transmit timer is the backstop. Set it.

## A clear channel and a licence

- A frequency where wideband data is permitted, and a path to the other station that does not go through a repeater.
- The modem identifies your station by itself: in a data burst with its first transmission and then every fifteen minutes while it is active, and in Morse at most once an hour. You are responsible for checking that this meets your licence.
- Know your channel spacing. By default the modem uses the audio band your radio passes, up to the full width of a 25 kHz channel. On 12.5 kHz spacing, set the optional 11 kHz limit. See [Set up your radio](radio-setup.html).

## Someone at the other end

Both stations run the same software at the same version. Version 0.9.0 has a new on-air format and does not work with 0.8.x, so upgrade both ends together. If you are testing alone, two radios on a bench with dummy loads, or attenuators between them, work well.
