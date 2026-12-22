---
title: Reading the output
description: What the lines pdn-ofdm prints mean.
---

Every line starts with the time in UTC. Most are the modem saying what it just did.

## The start-up lines

| Line | Meaning |
| --- | --- |
| `pdn-ofdm 0.122.0, M0LTE.OfdmFm 0.8.4` | The versions. Compare with the other station |
| `ptt: cm108 /dev/hidraw0 (gpio 3)` | The PTT it opened |
| `Mixer on ...: AGC off, mic boost off, capture ..., playback ...` | What it found and changed on the sound card |
| `Occupied bandwidth cap 11 kHz, unverified: ...` | Your limit is in force. "Unverified" is normal until another station has measured your transmitter |

## Sending and hearing

| Line | Meaning |
| --- | --- |
| `Sent identification as G4ABC-1` | Your callsign went out in a data burst |
| `Identified in Morse as G4ABC-1` | And in Morse, at most once an hour |
| `Sent 1 datagram to everyone for M0XYZ-1 at 0.25 kbit/s` | A first contact. The modem does not yet know where M0XYZ-1 is, so it calls at the slowest rate |
| `Heard M0XYZ-1: 1 datagram, signal 24 dB` | A burst arrived and decoded. Signal is the quality of what was received: higher is better |

## The status line

Every ten seconds, `listen`, `ping` and `traffic` print one line for each station they know:

```
Neighbour M0XYZ-1: out 9.8 kbit/s (format 83), back 8.8 kbit/s (format 116), signal 24 dB, key-up lead 85 ms, 6 decoded, 0 failed in the last 10 s
```

| Part | Meaning |
| --- | --- |
| `out` | The rate you send to them at. They chose it, from how well they hear you |
| `back` | The rate you have asked them to send at, from how well you hear them |
| `format` | The modem's number for that combination of bandwidth and rate. `pdn-ofdm formats` lists them all |
| `signal` | The quality of their latest burst |
| `key-up lead` | How long their transmitter was up before their data started. The modem trims this by itself |
| `held to format` | A faster rate failed and is being held back for a while. Shown with `--detail` or `--runlog` |
| `decoded`, `failed` | Their bursts in the last ten seconds. An occasional failure is normal: the modem aims to lose about one burst in fifty |

## The channel line

Once a minute, and at the end:

```
Channel over 2 min: 41% busy, 22% own, 17% others, 2% unreadable
```

`own` is your transmissions, `others` is bursts you decoded, and `unreadable` is signal the modem could not read: another mode, interference or a burst too weak to decode. A high unreadable figure on a channel you thought was clear is worth reporting.

## At the end

- **`5 sent, 5 answered, 8.8 kbit/s both ways`**: the ping summary. The rate is the lower of the two directions.
- **`Traffic sent ...` and `Traffic from ...`**: see [Longer tests](longer-tests.html).
- **`Key-up leads from ...`**: how quickly each station's transmitter came up, as your receiver saw it. "Not measured" means your receiver could not see the carrier arrive, which happens with a closed squelch or heavily filtered audio.
