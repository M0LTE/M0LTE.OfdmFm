---
title: First contact
description: Exchange a ping between two OFDM-FM stations with pdn-ofdm.
next: longer-tests.html
nexttitle: Longer tests
---

One station listens and the other pings it. The examples use `G4ABC-1` and `M0XYZ-1`: use your own callsigns, and your own device names from [Install](install.html).

## Station one: listen

```sh
pdn-ofdm listen --device plughw:CARD=Device,DEV=0 --ptt cm108:/dev/hidraw0 --call M0XYZ-1
```

It prints its version and the PTT it is using, then `Listening as M0XYZ-1, answering pings`. Leave it running. Without `--ptt` it says `receive only` and cannot answer.

To fit a 12.5 kHz channel, add `--occupied-bandwidth-khz 11` to every command on this page, at both ends.

## Station two: ping

```sh
pdn-ofdm ping --device plughw:CARD=Device,DEV=0 --ptt cm108:/dev/hidraw0 --call G4ABC-1 --to M0XYZ-1
```

`--to` must match the other station's `--call` exactly, suffix included.

## What you should see

The listener shows each ping as it arrives:

```
12:00:15.70  Ping 1 from G4ABC-1, 32 bytes: answering
```

The pinging station shows something like this, with your own times and figures:

```
12:00:05.80  Sent identification as G4ABC-1, 1.5 s on air
12:00:13.25  Identified in Morse as G4ABC-1
12:00:13.39  Sent 1 datagram to everyone for M0XYZ-1 at 0.25 kbit/s, 2.29 s on air
12:00:24.98  Heard M0XYZ-1: 1 datagram, signal 24 dB
12:00:24.98  ping 1 of 5: 32 bytes, 24.98 s round trip, out 3.6 kbit/s, back not known yet
12:00:27.90  ping 2 of 5: 32 bytes, 2.92 s round trip, out 5.1 kbit/s, back 5.1 kbit/s
...
12:00:35.86  5 sent, 5 answered, 5.1 kbit/s both ways
```

What is happening:

- **The first ping is slow, about 25 seconds.** Both stations identify first, and the first exchange goes at 0.25 kbit/s so that it gets through on any path. A short probe follows the first burst, so the far station measures the audio band straight away; the receiver prints what it found in the `Probe` line with `--detail`. This is normal. If you ran the tool in the last fifteen minutes it does not identify again, so the identification lines are missing and the first ping is quicker.
- **Then it speeds up.** Each station tells the other what rate it can receive. `out` is the rate the other station has asked you to send at; `back` is the rate you have asked of it. The two directions are learned separately and often differ.
- **The last line** gives the rate the link supports both ways.

Five pings are not enough for the rates to settle. They keep climbing over the first minute or two of traffic, which is what the [longer tests](longer-tests.html) are for.

## If nothing comes back

`ping 1 of 5: no answer in 60 s` means the other station did not hear you, or you did not hear its reply. Check, in this order:

1. The listener shows `Ping 1 from ...: answering`. If it shows nothing, the problem is your transmit side or its receive side.
2. If it shows `not for this station`, your `--to` does not match its `--call`. If it shows `not answered, receive only`, it was started without `--ptt`.
3. Both squelches are open.
4. Both ends print the same version line.

[Troubleshooting](troubleshooting.html) has more.

## Stopping

Press Ctrl-C. The tool releases the PTT first, then prints a summary. Press Ctrl-C again and it stops at once.

If you run it over ssh and the connection drops, it releases the PTT and stops. To keep a long run going, start it inside `tmux` or `screen`.
