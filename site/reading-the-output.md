---
title: Reading the output
description: What the lines pdn-ofdm prints mean.
---

Every line starts with the time in UTC. Most are the modem saying what it just did.

## The start-up lines

| Line | Meaning |
| --- | --- |
| `pdn-ofdm X.Y.Z, M0LTE.OfdmFm 0.10.3` | The versions. Compare with the other station |
| `ptt: cm108 /dev/hidraw0 (gpio 3)` | The PTT it opened |
| `Listening as M0XYZ-1, answering pings` | `listen` is ready. `receive only` means no `--ptt` was given |
| `Mixer on hw:1: AGC off and mic boost off` | What it switched off on the sound card. No line means the card has neither |
| `Transmit level -12.6 dB, set by pdn-ofdm tone.` | The level you set with the arrow keys in `pdn-ofdm tone`, put back on the sound card |
| `Transmit level 0.0 dB ...` | No saved level. `--level`, if given, scales everything sent |
| `Receive level set: capture 14 dB (hiss at -24 dBFS)` | The capture level it set from the receiver's hiss at start. `Receive level good` means it was already right. Any other `Receive level` line says what stopped it: see [Troubleshooting](troubleshooting.html) |
| `Took station number 17` | The modem picked its own short on-air number. Nothing for you to do |
| `Occupied bandwidth cap 11 kHz, unverified: ...` | Your limit is in force. "Unverified" is normal until another station has measured your transmitter |

## Sending and hearing

| Line | Meaning |
| --- | --- |
| `Sent identification as G4ABC-1` | Your callsign went out in a data burst |
| `Identified in Morse as G4ABC-1` | And in Morse, at most once an hour |
| `Sent 1 datagram to everyone for M0XYZ-1 at 0.25 kbit/s` | A first contact. The modem does not yet know where M0XYZ-1 is, so it calls at the slowest rate |
| `Heard M0XYZ-1: 1 datagram, signal 24 dB` | A burst (one transmission) arrived and decoded. Signal is the quality of what was received: higher is better |
| `Heard M0XYZ-1 but could not decode it` | A burst arrived and could not be read |
| `Probe from M0XYZ-1: 333 of 333 tones found, open to 8000 Hz` | With `--detail`: what a probe, the short test signal behind some bursts, showed. The audio path is open up to that frequency |
| `Path from M0XYZ-1 is good for 8.8 kbit/s` | What you measured on their signal |
| `Told M0XYZ-1 it can send at 8.8 kbit/s` | You passed that on to them |
| `Told by M0XYZ-1: we can send at 9.8 kbit/s` | They told you what they can receive from you |
| `Ping 1 from G4ABC-1, 32 bytes: answering` | On the listener: a ping arrived and the reply is going out |

## The status line

Every ten seconds, `listen`, `ping` and `traffic` print one line for each station they know:

```
Neighbour M0XYZ-1: out 33.5 kbit/s (format 25), back 29.6 kbit/s (format 24), signal 24 dB, key-up lead 68 ms, 6 decoded, 0 failed in the last 10 s
```

| Part | Meaning |
| --- | --- |
| `out` | The rate you send to them at. They chose it, from how well they hear you |
| `back` | The rate you have asked them to send at, from how well you hear them |
| `format` | The modem's number for that combination of low edge, top edge and rate step, 0 to 2047. `pdn-ofdm formats` lists them all |
| `signal` | The quality of their latest burst |
| `key-up lead` | How long their transmitter was up before their data started. The modem lengthens or trims this by itself |
| `held to format` | A faster rate failed and is being held back for a while. Shown with `--detail` or `--runlog` |
| `decoded`, `failed` | Their bursts in the last ten seconds. An occasional failure is normal: the modem aims to lose about one burst in fifty |

## The channel line

Once a minute, and once more at the end for the whole run:

```
Channel in the last minute: 41% busy, 22% own, 17% others, 2% unreadable
Channel over 2 min: 38% busy, 20% own, 16% others, 2% unreadable
```

`own` is your transmissions, `others` is bursts you decoded, and `unreadable` is signal the modem could not read: another mode, interference or a burst too weak to decode. A high unreadable figure on a channel you thought was clear is worth reporting.

## At the end

- **`5 sent, 5 answered, 8.8 kbit/s both ways`**: the ping summary. The rate is the lower of the two directions.
- **`Traffic sent ...` and `Traffic from ...`**: see [Longer tests](longer-tests.html).
- **`Key-up leads from ...`**: how quickly each station's transmitter came up, as your receiver saw it. "Not measured" means your receiver could not see the carrier arrive, which happens with a closed squelch, heavily filtered audio or receive audio too quiet.
