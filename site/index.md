---
title: Fast data over ordinary FM radios
home: true
description: OFDM-FM is an adaptive data modem for the audio path of an FM radio. This guide gets two stations talking.
next: what-you-need.html
nexttitle: What you need
---

OFDM-FM is a data modem that runs through the audio connections of an ordinary FM radio. Two stations work out for themselves how fast the path between them can go, separately in each direction, and keep adjusting as conditions change. You set your callsign. Everything else is learned, including the audio band your radios pass. One optional setting limits the signal's width so that it fits a 12.5 kHz channel.

On a good path between good radios it runs at tens of kbit/s, far faster than 1200 baud packet. On a poor path it slows down and keeps going: on the bench it has delivered data at 1.1 kbit/s on a -124 dBm signal. [Weak signals](weak-signals.html) has the figures.

> **This is a trial.** The modem works on real radios and we want to know how it does on yours. Things will change between releases, so both ends of a link must run the same version. Version 0.9.0 has a new on-air format and does not work with 0.8.x, so upgrade both ends together. [What's new in 0.9.0](whats-new.html) has the details. Please [tell us what you see](report.html).

## What this guide covers

You will install a small command-line tool, `pdn-ofdm`, on a Linux computer at each end, connect each to a radio, and exchange pings and test traffic. Allow an evening for the first time.

1. [What you need](what-you-need.html): the radio, the interface and the computer.
2. [Install](install.html): one package.
3. [Set up your radio](radio-setup.html): squelch, transmit deviation, bandwidth and the transmit timer.
4. [First contact](first-contact.html): a ping between two stations.
5. [Longer tests](longer-tests.html): throughput runs, a connected session and recordings.

## What it is for

- Direct links between fixed stations on VHF and UHF FM.
- Stations that share a channel politely: it listens before sending and takes turns.
- Carrying AX.25 today, and other protocols later.

It is not for HF, not for links through a voice repeater, and not yet for mobile use.
