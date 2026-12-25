---
title: How it works
description: A short account of what the OFDM-FM modem does.
---

## Many carriers through the audio path

The modem sends data on many narrow audio tones at once, up to 333 of them from 211 Hz to 8 kHz, in short bursts. An FM radio carries those tones as it would carry speech. How many tones a radio passes cleanly, and how much data each can hold, depends on the radio and the path, so the modem has 2048 formats to choose from: four low edges, sixteen top edges and thirty-two rate steps, up to about 70 kbit/s. A first contact uses a slow, sturdy one at 0.25 kbit/s.

## Every burst describes itself

Each burst starts with a short header that says which format the rest is in, and whether a short probe follows it. A receiver needs no settings to decode it, and two stations never have to agree on a rate beforehand.

## The receiver decides

When your station hears another, it measures the quality on every tone and works out the fastest format it could have decoded with a margin to spare. It tells the sender, in a few bytes on its next transmission. The sender uses that rate.

At first contact, and now and then afterwards, a burst is followed by a short probe on the tones the sender may use. The probe lets the receiver measure the audio band the path passes from the first exchange.

This runs separately in each direction, because your transmitter into their receiver is a different path from theirs into yours. It also runs separately for every station you talk to.

When a burst fails, the receiver steps the rate down and says so. When bursts keep arriving cleanly, it steps back up. The margin is tuned to lose about one burst in fifty: fewer than that and the link is going slower than it could.

## It learns your radio

- **The audio band.** The top edge is one of sixteen tops from 1 to 8 kHz, and the low edge one of four from 211 to 492 Hz. A radio that passes nothing above 3 kHz, or cuts off around 300 Hz, is found out, and the modem uses only the tones it passes. At first contact the probe measures both edges.
- **Key-up time.** Radios take different times to come up to power. Each burst starts with a short lead-in of silence. If a radio clips the start of a burst, the receiver detects it and the sender lengthens its lead-in by itself.
- **Bandwidth.** It uses the band each radio passes. It cannot tell how wide a signal your channel allows, so an optional occupied-bandwidth cap fits it to 12.5 kHz spacing. The cap holds every transmission at the transmit deviation the station knows of, and the Morse identification is held to it too.

What it learns about a station is kept while the two are in touch and forgotten after ten minutes of silence. Link rates are not saved between runs: a station that restarts begins from cold and climbs again. The time of your last identification is saved, so a quick restart does not identify again.

## Sharing the channel

Before sending, a station checks the channel is clear and waits a short random time, so that two stations with something to send do not collide every time. A station that has just been sent to gets the first turn to answer. With the squelch open the modem hears a carrier arrive within a tenth of a second, from the drop in receiver noise. The hiss floor is read from the receiver itself and follows its level, so no squelch or carrier wiring is needed.

## Identification

Your callsign goes out in a burst of its own with the station's first transmission, then every fifteen minutes while it is active. `pdn-ofdm` and the daemon also send it in Morse, at most once an hour.

## More

The full design is in the repository: the [design goals](https://github.com/M0LTE/M0LTE.OfdmFm/blob/main/docs/design-goals.md), the [on-air protocol](https://github.com/M0LTE/M0LTE.OfdmFm/blob/main/docs/adaptation-protocol.md) and the [station design](https://github.com/M0LTE/M0LTE.OfdmFm/blob/main/docs/station-design.md).
