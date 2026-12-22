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

It prints its version, the PTT and mixer it is using, and then waits. Leave it running. With `--ptt` it answers pings; without, it only receives.

On a 12.5 kHz channel add `--occupied-bandwidth-khz 11` to every command on this page, at both ends.

## Station two: ping

```sh
pdn-ofdm ping --device plughw:CARD=Device,DEV=0 --ptt cm108:/dev/hidraw0 --call G4ABC-1 --to M0XYZ-1
```

`--to` must match the other station's `--call` exactly, suffix included.

## What you should see

Something like this, with your own times and figures:

```
12:00:05.80  Sent identification as G4ABC-1, 1.36 s on air
12:00:13.25  Identified in Morse as G4ABC-1
12:00:13.39  Sent 1 datagram to everyone for M0XYZ-1 at 0.25 kbit/s, 2.24 s on air
12:00:24.98  Heard M0XYZ-1: 1 datagram, signal 24 dB
12:00:24.98  ping 1 of 5: 32 bytes, 24.98 s round trip, out 9.8 kbit/s, back not known yet
12:00:27.90  ping 2 of 5: 32 bytes, 2.92 s round trip, out 9.8 kbit/s, back 8.8 kbit/s
...
12:00:35.86  5 sent, 5 answered, 8.8 kbit/s both ways
```

What is happening:

- **The first ping is slow, about 25 seconds.** Both stations identify first, and the first exchange goes at the slowest rate so that it gets through on any path. This is normal.
- **Then it speeds up.** Each station tells the other what rate it can receive. `out` is the rate the other station has asked you to send at; `back` is the rate you have asked of it. The two directions are learned separately and often differ.
- **The last line** gives the rate the link supports both ways.

Five pings are not enough for the rates to settle. They keep climbing as the stations exchange more traffic, which is what the [longer tests](longer-tests.html) are for.

## If nothing comes back

`ping 1 of 5: no answer in 60 s` means the other station did not hear you, or you did not hear its reply. Check, in this order:

1. The listening station shows a "Heard" line. If not, the problem is your transmit side or its receive side.
2. Both squelches are open.
3. `--to` matches the other station's `--call`.
4. Both ends print the same version line.

[Troubleshooting](troubleshooting.html) has more.

## Stopping

Press Ctrl-C. The tool releases the PTT first, then prints a summary. If it seems stuck, press Ctrl-C again and it stops at once.

If you run it over ssh and the connection drops, it releases the PTT and stops. To keep a long run going, start it inside `tmux` or `screen`.
