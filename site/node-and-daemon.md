---
title: Nodes and other software
description: Running OFDM-FM under a packet.net node or the pdn-soundmodem daemon.
---

`pdn-ofdm` is for trying the modem. To put it to work you run it inside one of two programs. Get a link working with `pdn-ofdm` first: the radio setup is the same.

> **For now, stay with your station while it runs.** Both programs below are newer hosts for the modem than the tool, and their handling of hardware faults (a sound card that stops, a USB lead pulled out) is still being hardened. Until that work is released, do not leave a transmitter unattended on them, and set your radio's transmit timer.

## A packet.net node

[packet.net](https://github.com/packet-net/packet.net) is a packet radio node. It runs the modem inside the node, so the AX.25 link is tuned by what the modem knows about each path. This is the best way to run it.

Add a port to the node's configuration:

```yaml
ports:
  - id: ofdm
    enabled: true
    transport:
      kind: ofdm-fm
      device: plughw:CARD=Device,DEV=0
      ptt: cm108:/dev/hidraw0
      # occupiedBandwidthKhz: 11    # on a 12.5 kHz channel
```

- The station transmits as the node's callsign, without its SSID, and identifies every fifteen minutes of activity. A node does not send Morse.
- The port's usual AX.25 timing settings are ignored: the modem sets the window and timers for each link, and the log says so.
- The node's Ports screen shows each link's rate in both directions.

The node's own guide has the rest, under "An OFDM-FM port".

## The pdn-soundmodem daemon

[pdn-soundmodem](https://github.com/packet-net/pdn-soundmodem) is a sound modem with a KISS port, for software such as BPQ or the Linux kernel's AX.25. In the daemon's config file, give a `modems` entry `"mode": "ofdm-fm"`, and add `"occupiedBandwidthKhz": 11` to it on a 12.5 kHz channel. The daemon's own guide covers the rest of the file: the sound device and the PTT are set as for any other mode.

- The config holds no callsign. Your software gives it over KISS: a SETHW frame with the callsign as text, or, if it cannot send SETHW, a UI frame addressed to `PDNID` with the callsign as its text. Until then the station listens and never transmits. The daemon's reference page "Ports and endpoints" has the detail.
- The OFDM-FM station needs the radio to itself. It cannot share it with another mode.
- Over KISS your software cannot see what the modem knows about the link, so its own timers apply. Set them generously: a first contact goes at 0.25 kbit/s.

### Not the same as the `ofdm-fm-8k` modes

The daemon's mode list also has older, fixed modes whose names start `ofdm-fm-`, such as `ofdm-fm-8k`. They are a different modem. They do not adapt, and they cannot talk to the adaptive `ofdm-fm` described on this site. For this trial, use plain `ofdm-fm`.

## Which should you use?

| You want | Use |
| --- | --- |
| To try the modem and report results | `pdn-ofdm` |
| A node on the air | packet.net with an `ofdm-fm` port |
| To keep BPQ or kernel AX.25 | pdn-soundmodem with `"mode": "ofdm-fm"` |
