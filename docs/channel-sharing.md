# Losing bursts, and what to do about it: a design

Status: agreed by Tom on 2026-11-27, including the query burst and its one-bit change to the protocol. Not yet built. This is the second form: the first treated another station transmitting as the only alternative to a weaker path, and Tom sent it back as too simple. It answers packet-net/pdn-soundmodem#914 and the access-rule faults #899, #901 and #902, with #892 folded in. Prompted in part by Perry M0PYL's observations that slowing down is the wrong answer to interference, that speeding up can be the right one, and that trying a faster rate now and then is worth doing.

## What the reading found

Two pieces of background reading were done for this, on what a VHF FM channel does to a signal and on rate control when losses have several causes. Most of what came back is textbook and standards material, and some is informed estimate. **No published measurement was found of how real amateur VHF packet losses divide between collisions, noise and weak signal.** So the figures below set the shape of the design, and the design includes measuring (see "Measure before tuning").

**The channel.**

| Cause | One event lasts | Hits | Shows up as | Same both ways? |
|---|---|---|---|---|
| Path weaker: weather, a lift ending, an antenna | minutes to hours | every burst | signal down across the band, burst after burst | mostly |
| Flutter: aircraft, vehicles, trees | seconds, up to a minute for an aircraft; fades at about 1 to 50 Hz | part of a long burst, or all of a short one | quality rising and falling inside the burst and between bursts | yes |
| Impulsive noise: ignition, power lines, switching supplies | milliseconds each; a source may run for hours | a few symbols | isolated bad symbols in a clean burst | no, it is local to one receiver |
| Raised noise floor: broadband hash, a strong signal nearby | as long as the source runs | every burst | noise up on some or all carriers | no |
| Another station on the frequency, heard or hidden | its transmission: 0.2 s to tens of seconds | part or all | signal unchanged, then errors together from some point on; or the burst never found | no |
| Something else holding the channel: voice, another mode, a distant station during a lift | seconds to hours | everything while it lasts | the channel busy with nothing readable | no |
| The radios themselves: key-up or squelch clipping the front | every burst | the opening | openings damaged the same way each time | per radio |

Man-made noise in a town is put at roughly 13 to 17 dB above thermal at 144 MHz and 25 to 30 dB at 50 MHz (ITU-R P.372), so on 6 m the receiver's own noise is rarely what limits it. An FM receiver is captured by the stronger of two signals once it leads by a few dB (figures of 2 to 10 dB are quoted for real radios), so an interferer does not add noise, it replaces the signal. The Reading to Winchester path of the field trial (#917) lies under busy airspace, so aircraft flutter should be expected there.

**Rate control elsewhere.** What was found, and how far each point was checked:

- **Treating every loss as a weak channel collapses under load**, because a lower rate is on the air longer and collides more. Stated outright in a survey of Wi-Fi rate control (arXiv 1807.02827) and the starting point of every scheme below.
- **A failed burst can be read at the receiver.** COLLIE (Rayanchu and others, INFOCOM 2008) looks at where the symbol errors fall in a failed frame: a collision gives long unbroken runs. On real hardware it told collisions from weak signal about 60 percent of the time at a 2 percent false-alarm rate with one receiver. SoftRate (Vutukuru, Balakrishnan and Jamieson, SIGCOMM 2009) marks interference by an abrupt jump in estimated error rate part-way through a frame and lowers the rate only for losses that look like fading; it was tested on real hardware. That jump is this modem's existing "sudden" judgement. The lesson from COLLIE's figures: the judgement will sometimes be wrong, so a wrong call must be cheap.
- **A short probe settles what a lost burst could not.** CARA (Kim, Kim, Choi and Qiao, INFOCOM 2006) sends a short request before a retry: if the short one gets through, the long one failed to the channel; if not, to a collision; and it does not lower the rate for collisions. Shown in simulation only, with hidden stations left out. The "query" below is the same idea.
- **The nearest relative is the cellular arrangement**: the receiver reports channel quality and an outer loop trims an offset by results, stepping down on a failure and up a little on each success, the ratio of the steps setting the failure rate it settles at. This modem's margin is that loop (half a decibel wider on a failure, a hundredth narrower on a success, so it settles near one failure in fifty). That unpredicted interference drags such a loop down is described in patents and assumed in papers proposing fixes; no measured account was found.
- **Counting successes at each rate needs traffic a packet channel does not have.** Minstrel, in Linux, samples other rates on about one packet in ten and recomputes ten times a second. Where rates are probed at all, only the neighbours of the current best need trying, because throughput has a single peak across the ordered rates (Combes, Proutiere and others, INFOCOM 2014; simulation and recorded traces).
- **How busy the channel is can set the random wait directly.** Idle Sense (Heusse and others, SIGCOMM 2005) holds the idle time between transmissions at a target and does not use losses as its signal. A later paper reports that its target does not hold where there are hidden stations.
- **That a faster rate loses fewer bursts under contention** is argued widely and supported by two test-bed reports that were found but not read in full. No deliberate "speed up on a collision" rule was found proven on real hardware. It is the least tested idea here.

## Two kinds of loss

Every cause in the table harms a burst in one of two ways, and they call for opposite responses.

- **Too little signal for the format.** Weaker path, raised noise, the bottom of a fade. The answer is a more robust format, which is slower. The modem already does this, from what it measures.
- **Something landed on it.** An impulse, another station, the bad second of a flutter. These arrive at random in time, so the chance of being hit grows with how long the burst is on the air. The answer is to be on the air for less time: shorter bursts, and a faster format if the signal allows it. Slowing down makes it worse.

So for each neighbour a station keeps two things, where today it keeps one:

1. **How much signal there is, and how steady it is.** The estimate it has now, plus a measure of how much successive bursts differ. A path that flutters gets a wider margin because it moves, not because bursts failed.
2. **How often something lands on a burst**, as hits per second of airtime, from the evidence below. It fades with time, so an old bad spell is forgotten.

The format and the burst length are then chosen together, to carry the most on balance: the first number says which formats will decode, the second says how long a burst can be before it is likely to be hit.

## Telling them apart

The receiver has more to go on than a pass or a fail, because it measures every symbol of every burst.

| What the receiver sees | Read as | What changes |
|---|---|---|
| Signal down across the band, at the opening and throughout | weaker path | the estimate follows it and the margin rises, as now |
| Quality rising and falling within the burst, or burst to burst with no trend | flutter | the steadiness measure, and so the margin |
| A few isolated bad symbols in an otherwise clean burst | impulse | a hit; nothing else |
| Clean, then bad from some point to the end (the existing "sudden" judgement) | something landed on it | a hit; nothing else |
| Opening as good as ever, payload failed, at a format that worked in the last 30 s | something landed on it at the start | a hit; nothing else |
| Opening as good as ever, payload failed, at a format not shown to work | the format was too ambitious | the estimate and the margin, as now |

The sender has its own evidence when nothing comes back:

| What the sender sees | Read as | What it does |
|---|---|---|
| No answer, but the station is still heard as strongly as before | lost at the far end under something | a hit; ask cheaply (below) |
| No answer and nothing heard since | cannot tell | ask cheaply (below) |

Only "too ambitious" and "weaker path" move the margin and the estimate. That is the cure for the outer loop being dragged down by losses it did not cause.

## Ask cheaply before assuming the worst

Today three unanswered bursts send a station to the slowest format, where one frame takes eleven seconds. If the path has gone, those bursts are wasted; if it has not, they are the longest target on the channel.

Proposed: when a burst goes unanswered, the next thing sent to that station is a **query**: a header with no payload, a fifth of a second long, that asks for a report. It is the hardest burst to hit and the easiest to decode.

- **Answered:** the path is there, and the answer carries a fresh measurement. The lost burst is counted as a hit and traffic carries on at what the answer supports.
- **Not answered:** asked again after a wait that doubles each time. Nothing long is sent into silence. Datagrams wait in the queue and expire as they do now, and the host is told.

This needs one spare bit in the report burst's header to mean "report wanted". It replaces the three-silences rule.

**Built 30 November 2026:** the query is a report header with the query bit set. It replaces the three-silences rule: a burst that goes unanswered no longer steps the format down or forgets where the neighbour's addresses live. The query, the bit and the older-peer behaviour are in `docs/adaptation-protocol.md`; the station's own account is "The query burst, as fixed" in `docs/station-design.md`; and the figures are under "After the query burst (#975)" below.

## Speeding up

Three ways, all bounded by what the receiver says the signal supports.

1. **Never slow down for a hit.** Follows from the above.
2. **Use the margin when hits are frequent.** The safety margin trades a little rate for fewer failures from too little signal. When bursts are being lost to hits anyway, a faster burst that is on the air for less time loses fewer, so part of the margin is given back: one rung faster while the hit rate is high.
3. **Try the next rung up now and then.** On a path that has been steady and successful, about one burst in twenty goes one rung faster than recommended, chosen at random, and only when the burst is short. If it decodes, the receiver has direct evidence its margin is too wide and narrows it faster than the slow creep it uses now. If it fails, nothing is held against the path: the existing rules already ignore the failure of a format faster than the one recommended. This is the receiver's measurement being checked by experiment, not a search across rates.

## Sharing the channel

Kept from the first form:

- **Always draw a random wait before ordinary traffic** (#899). Before this slice, two stations given traffic at the same moment on a quiet channel collided every time. **Built 28 November 2026:** the draw is made for each request when it becomes ready to go and counted from then, so a station on an idle channel waits 0.8 s plus its drawn slots. Over seeds 1 to 8, two stations given a datagram at the same sample collided on 8 of 8 seeds before and 1 of 8 after, with detection alone and with a carrier indication; the two-station exchange of 5 datagrams each way took 18.94 s before and 9.99 s after from first datagram to last reply (detection alone), and 18.26 s before and 15.43 s after (carrier indication). The mechanism and the full figures are in docs/station-design.md, "Sharing the channel: a random wait before all ordinary traffic, as fixed".
- **The station just spoken to answers first**, with no random wait, so a two-way exchange is not slowed. **Built 28 November 2026 with #899:** a station that has just received a data burst addressed to it, or a report for it (29 November 2026, packet-net/pdn-soundmodem#826), and has its answer ready within a second sends it in the first slot, by the same "going straight on" the identification uses. Before, the answer went first on 5 of 8 seeds with detection alone and 4 of 8 with a carrier indication; after, the station just spoken to went first on all 8, either way.
- **Do not start over an answer that was asked for** (#902). **Built 29 November 2026 by the reserved reply turn of #986:** after a data burst addressed to one station the turn belongs to that station, so the sender holds its next burst until the report has gone or the turn ends. The requested report also makes the ordinary first-slot clear check. A test pins a one-way 300-byte flood: the report goes at its 1.5 s due (18.82 s in the run) and the next burst from the sender follows at 19.99 s, with no overlap.
- **Only a report or a burst for this station answers the question** (#901). **Built 29 November 2026:** a report for this station or a burst addressed to it ends the answer wait; any other burst from the neighbour extends it by that burst's airtime, up to twice the original wait, and then the silence stands. The hidden-station figures move as intended and are under "After the answer rule" below.

Changed:

- **The random wait widens with how busy the channel is seen to be**, from the share of time it is occupied (#910), and not from losses, since a loss to an impulse says nothing about contention.
- **Bursts shorten with the hit rate**, as the two-number choice above gives, in place of a fixed one-second rule.

## What this does not cover

- **A carrier the modem cannot decode**, such as voice on the frequency, is invisible to a station with no carrier indication from its radio. pdn-soundmodem has a detector that judges this from the audio; whether it is quick and sure enough to feed in is a bench question.
- **A stronger burst that begins inside one already being received** (#900).
- **A receiver that cannot hear some carriers at all** (#886): that is about which formats exist for a pair of radios, not about losses.
- **Key-up and squelch clipping** belong to setting up the radios (#826).
- **What the layer above knows** (a resend, an acknowledgement), and **a host naming the format** (#915): not needed by this design.

## Measure before tuning

Every threshold here is a starting value, and the reading could not supply better ones. Three sources of real figures:

1. **The trace** (#925) should say, for every lost burst, which row of the tables it was put in. A day on the air then gives the split nobody has published.
2. **Listening.** A receiver left on a busy 2 m packet frequency gives how often and for how long others hold the channel, how many bursts on it cannot be decoded, and how that moves through a day, with no transmitting at all. Tom's suggestion: a public web receiver, through the OpenWebRX client pdn-soundmodem already has. In England the 2 m packet frequencies are 144.925, 144.9375 and 144.950 MHz, with APRS on 144.800. A web receiver's audio has been through its own demodulator and compression, so it will say little about impulsive noise; that needs a receiver of our own. **1 December 2026:** a listening station has been doing this since 27 November, and its figures are in "What a real 2 m channel looks like" below.
3. **The field trial** (#917), with its aircraft.

In simulation the design is judged as before: eight seeds each, three stations and a hidden station, now with impulses and a fluttering path added to the simulated channel. The claims to test: a busy or noisy channel no longer drags links to the slowest format; a quiet two-station link is no slower than today; and a fluttering path settles at a rate it can hold.

## Choices made here

Settled without being put to Tom, because each is internal or a starting value. Each is fixed in the design, not a setting.

1. "Shown to work" means a decode at that format or faster from the same station within the 30 s the rules already use for freshness.
2. "As strongly as before" means within the 2 dB the rules already use for a drop.
3. A hit is forgotten with a half-life of five minutes.
4. One burst in twenty tries the next rung, only on a burst of under a second, only after ten successes in a row.
5. A query is repeated after 2, 4, 8 seconds and so on, up to a minute.

## Sources

Checked against the source or its abstract on 27 November 2026 unless marked.

- Rayanchu, Mishra, Agrawal, Saha, Banerjee, "Diagnosing wireless packet losses in 802.11: separating collision from weak signal", INFOCOM 2008.
- Vutukuru, Balakrishnan, Jamieson, "Cross-layer wireless bit rate adaptation", SIGCOMM 2009.
- Kim, Kim, Choi, Qiao, "CARA: collision-aware rate adaptation for IEEE 802.11 WLANs", INFOCOM 2006 (read from a summary, not the paper).
- Holland, Vaidya, Bahl, "A rate-adaptive MAC protocol for multi-hop wireless networks", MobiCom 2001.
- Combes, Proutiere, Yun, Ok, Yi, "Optimal rate sampling in 802.11 systems", INFOCOM 2014.
- Heusse, Rousseau, Guillier, Duda, "Idle Sense: an optimal access method for high throughput and fairness in rate diverse wireless LANs", SIGCOMM 2005.
- The Linux kernel's documentation of the Minstrel rate control algorithm.
- "Lessons learned and looking forward", a survey of Wi-Fi rate adaptation, arXiv 1807.02827.
- ITU-R P.372 (radio noise). The figures quoted were computed from its formula as remembered, not read from the current edition.
- IK2PIH, "APRS performance and limits", TAPR Digital Communications Conference 2020, which notes that measured collision data for real amateur channels is missing.
- Not checked, and so not relied on: the outer-loop step formula beyond patents; the twice-the-frame-time exposure to a hidden station (Tobagi and Kleinrock 1975); fade rates and depths for aircraft flutter, which are from amateur accounts and two-ray theory; capture ratios of real radios.

## What a real 2 m channel looks like

1 December 2026. A listening station, receive only, has recorded the two-metre packet channels through the Reading club's public web receiver (sdr.radarc.org) since 27 November 2026. It runs pdn-soundmodem on 144.800 MHz (AX.25 1200 AFSK, which is APRS) and on one of 144.925, 144.9375 and 144.950 MHz at a time (AX.25 and IL2P together), and works out busy time and bursts from the raw audio. These are its figures at 2026-12-01 18:17 UTC. Nothing was transmitted; the receiver is the club's and the analysis is the listening station's.

### What it can and cannot say

One receiver at one place (Binfield, near Reading), hearing the channels through a public web receiver's audio, which has been through that receiver's own demodulator, AGC and 4-bit ADPCM. A burst is a carrier that quiets the receiver's hiss in the 100-800 Hz and 4500-5800 Hz noise bands for at least 0.15 s. So:

- **A weak carrier is not seen.** The figures are a floor: a station with a better antenna hears more, and every share below is for that receiver's position, not for any one station.
- **Levels mean nothing.** Strong and weak are not told apart; only whether the hiss was quieted.
- **Two transmissions starting within about 0.1 s of each other are not told apart.** Gaps under about 0.1 s are not resolved, so back-to-back frames count as one burst. That makes `joined%` a lower bound.
- **The audio runs about 1% short of the wall clock**, and the chunk timelines are stretched to fit. Burst lengths and gaps carry that error, about 10 ms in a second.
- **`decoded%`** is the share of bursts in which at least one AX.25 frame was read. **`joined%`** is the share holding two or more frames or a 12 dB level step inside one burst: two transmissions back to back, or run together. **`notone%`** is a real carrier with no packet-like tone energy, which is not packet shaped.
- **Hours are UTC**, and only hours with audio are counted: 5 days for 144.800, 2 for 144.925, 3 for 144.9375, 2 for 144.950. One day of the week, in November and December, at one place.
- **The detector checks against what it decodes.** On 144.800, 74% of decoded frames fall inside a burst and 94% within a second of one; 1,170 of 20,299 are further out than a second. The burst edges are therefore loose, but not arbitrary.

### The four channels

| | 144.800 | 144.925 | 144.9375 | 144.950 |
|---|---:|---:|---:|---:|
| What it carries | APRS | connected packet | connected packet | connected packet |
| Hours (days) | 89.4 (5) | 24.0 (2) | 42.2 (3) | 23.1 (2) |
| Busy, all hours | 13.3% | 3.1% | 1.4% | 0.9% |
| Busiest hour | 18.5% at 10 | 4.6% at 22 | 5.4% at 07 | 1.5% at 10 and 18 |
| Quietest hour | 10.3% at 22 | 2.1% at 02, 03 and 05 | 0.5% at 19 | 0.4% at 12 |
| Bursts an hour | 344 | 214 | 59 | 56 |
| Burst median / p90 / longest, s | 1.01 / 2.92 / 9.63 | 0.28 / 0.81 / 4.54 | 0.56 / 1.69 / 5.89 | 0.52 / 1.07 / 6.00 |
| Mean burst, s | 1.39 | 0.52 | 0.86 | 0.58 |
| Gap median, s | 3.45 | 3.31 | 4.32 | 6.56 |
| Gaps under 0.5 s | 22% | 17% | 36% | 19% |
| Decoded | 37% | 7% | 10% | 13% |
| Joined | 35% | 8% | 10% | 10% |
| No tone | 18% | 97% | 21% | 25% |
| Stations heard | 114 | 2 | 4 | 6 |

Busy share by hour of day, same channels:

| Hour (UTC) | 00 | 01 | 02 | 03 | 04 | 05 | 06 | 07 | 08 | 09 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 | 18 | 19 | 20 | 21 | 22 | 23 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 144.800 | 10.6 | 10.8 | 10.7 | 10.9 | 11.4 | 11.3 | 12.0 | 13.9 | 13.9 | 17.7 | 18.5 | 17.0 | 16.2 | 15.7 | 15.5 | 13.0 | 13.2 | 14.1 | 13.1 | 11.9 | 11.3 | 11.8 | 10.3 | 10.9 |
| 144.925 | 2.9 | 2.2 | 2.1 | 2.1 | 2.6 | 2.1 | 2.2 | 2.4 | 2.4 | 2.6 | 2.8 | 3.6 | 4.0 | 3.9 | 4.4 | 3.4 | 3.3 | 3.7 | 3.4 | 4.4 | 4.0 | 3.5 | 4.6 | 2.6 |
| 144.9375 | 0.6 | 0.5 | 0.6 | 0.6 | 0.6 | 0.6 | 0.6 | 5.4 | 1.7 | 1.0 | 5.3 | 1.4 | 1.1 | 1.1 | 1.1 | 1.3 | 1.2 | 0.8 | 0.6 | 0.5 | 0.7 | 2.0 | 1.1 | 1.5 |
| 144.950 | 0.5 | 0.6 | 0.5 | 0.6 | 0.6 | 0.9 | 1.1 | 1.0 | 0.8 | 1.4 | 1.5 | 1.2 | 0.4 | 0.8 | 0.6 | 1.1 | 0.7 | 0.8 | 1.5 | 1.3 | 1.3 | 1.3 | 1.3 | 0.8 |

Gaps between bursts, as a share of the gaps on that channel. Bins of 0.1 s from 0.0 to 1.9 s, then as shown; the `60+` bin is 60 s and over.

| Gap, s | 0-0.5 | 0.5-1.0 | 1.0-2.0 | 2-5 | 5-10 | 10-30 | 30-60 | 60+ |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 144.800 | 22 | 11 | 10 | 14 | 15 | 22 | 6 | 1 |
| 144.925 | 17 | 12 | 14 | 12 | 25 | 11 | 5 | 4 |
| 144.9375 | 36 | 7 | 3 | 5 | 11 | 14 | 6 | 19 |
| 144.950 | 19 | 3 | 3 | 6 | 29 | 8 | 6 | 26 |

### 144.800 MHz: APRS, and the busiest channel by far

The day has a working-hours shape: about 11% held overnight, rising through the morning to 18.5% at 10:00, then falling back after 16:00. A burst is 1.01 s at the median and 2.92 s at the 90th percentile, so the channel is held for the length of a whole APRS frame or two: 344 bursts an hour, one every ten and a half seconds, but not evenly spaced. A fifth of the gaps are under half a second (frames sent back to back, or a second sender keying as soon as the first stops) and a third of the bursts hold more than one frame or a level step. At the other end, 7% of gaps are over half a minute and 1% over a minute. 114 distinct callsigns were heard in 89 hours, and 37% of bursts carried a frame the station could read: many one-shot senders, some digipeated pairs, not a conversation. The 18% with no tone are carriers with nothing packet shaped in them at all: voice or another mode, not packet.

This is the channel the loss design should be judged against: it is the only one of the four with enough traffic to see the gaps and the run-together that the design's "another station" row describes.

### 144.925 MHz: quiet, and almost nothing packet shaped

3.1% held, and the shape of the day is the opposite of APRS: lowest at 02, 03 and 05 UTC (2.1%) and highest in the evening (4.6% at 22:00, 4.4% at 14:00 and 19:00). The bursts are short, 0.28 s at the median, and only 7% decode. 97% of carriers have no packet-like tone, and two callsigns were heard in 24 hours. Whatever holds this channel is not AX.25 packet as this modem reads it: the report says what it saw, not what it was.

### 144.9375 MHz: quiet, with two busy hours

1.4% held over three days, but 07:00 and 10:00 UTC stand at 5.4% and 5.3%, with 176 bursts in each hour against 23 to 88 in the rest: two to eight times the traffic, at hours that look like a scheduled net rather than a random rise. The bursts then are 0.6 to 0.7 s at the median, twice the length of the quiet hours'. Ten percent decode, four callsigns were heard, and 36% of gaps are under half a second: a small number of stations sending short runs, then long silence (19% of gaps over a minute). This is the shape of connected packet: quiet, and busy when one station has something to send.

### 144.950 MHz: quieter still

0.9% held, 56 bursts an hour, 0.52 s at the median, 13% decoded and six callsigns. The same picture as 144.9375, with less traffic. A quarter of its gaps are over a minute.

### What this says about the channels and the design

- **The busiest channel is APRS, not connected packet.** 144.800 is held about four times as long as 144.925 and nine to fifteen times as long as the other two, and carried about twenty times as many decoded frames (20,303 against 964 over the three connected-packet channels). Connected packet, as this receiver hears it, is quiet; the design's busy-channel case is the APRS channel.
- **The traffic is not Poisson.** The gaps are bunched at both ends: 17% to 36% of them under half a second, and 7% to 32% over half a minute. A model that draws gaps from one exponential matches the mean and neither end.
- **Bursts last about a second**, three times the 0.45 s a 100-byte datagram takes in the simulator's good-path control, because an APRS burst is one or two whole frames plus the transmitter's key-up, not a short data burst.
- **Run-together is common but mostly not a collision.** 35% of 144.800's bursts held two or more frames or a level step; most of that is one station's frames sent back to back (the gaps tell the same story), and a level step is more likely two senders than one. The design's "another station's burst" is the smaller part of it.

## Baseline: how the station behaves today

28 November 2026: the tables in this section were recorded again as the code stands on main, after identification moved to the front of a station's first transmission (library 0.3.0) and after noise no longer holds the channel (library 0.3.2). This is the before for the access-rule slice (packet-net/pdn-soundmodem#899); the same scenarios after that slice are in "After the first access rule (#899)" below. The sentences between the tables describe the run before these changes where they quote figures; the tables are the record.

Recorded on 28 November 2026, with both of those changes in place. Nothing here is tuned: the scenarios were fixed before the results were seen, and every figure is a total or a range over the same eight seeds (1 to 8) the earlier comparisons use. The figures describe a simulated channel (see "What the simulated channel does and does not do"); they are not predictions for a real one. One row for each seed of every scenario is in `docs/channel-sharing-baseline-by-seed.md`.

### How it was measured

- **Traffic.** Datagrams of 100 bytes, at random moments, both ways between each pair of stations that talk: one every 8 s on average each way for two stations, one every 24 s each way for each pair of three stations, one every 12 s each way for each pair in the hidden-station arrangement. Traffic runs for 5 minutes (2.5 for flutter, 4 for the step), then the stations are given 30 to 60 s to empty their queues. The hosts do not resend anything, so a lost burst shows as datagrams not delivered. The station's own carrier detection only (no carrier indication from a radio).
- **The paths.** Two stations: a good path of -48 dB (a gain of 0.004 against the simulator's usual receiver noise). The simulator's usual path, at 0 dB, is far stronger than any format needs; in a probe on one seed of the control the station used its fastest formats down to about -46 dB, was in the middle of its formats around -54 dB and had no working path at -66 dB, so -48 dB is a good path from which a 12 dB loss still leaves a usable one. Three stations: paths of 0, -10 and -20 dB between the pairs, as in the earlier three-station run. Hidden station: two stations that cannot hear each other, each 0 dB from a third.
- **Impulses.** No published figures were found for rates and levels, so three grades were chosen to span from "most bursts untouched" to "every burst hit several times". Light: 0.5 a second, 6 dB over the wanted signal. Moderate: 2 a second, 10 dB over. Heavy: 8 a second, 16 dB over. One event in ten is a train (50 to 200 impulses a second for 0.1 to 1 s). A burst of a second or two sees about 1, 4 and 16 impulses at the three grades, and a single impulse of a few milliseconds spoils one or two symbols of about 44 ms. In the three-station and hidden-station runs the level is 10 dB over the signal on the strongest path, at every receiver. Those two arrangements use the paths of the earlier short runs with steady traffic in place of their eighteen datagrams.
- **Flutter.** An episode of 30 s starting 60 s in, on the path between the first two stations, both ways, each way with its own starting phase. Fade rates of 3 Hz and 20 Hz, and a crossing that starts at 20 Hz, falls through zero half way and climbs back. Reflected strengths of 0.5 (fades 9.5 dB deep) and 0.9 (about 26 dB).
- **The step.** 12 dB more loss both ways from 90 s, and the 12 dB back from 150 s. It takes effect from the next burst on the air.
- **Bands of airtime.** By the rate of the format each burst is sent at: the slowest format (the one first contact uses, 0.25 kbit/s), slow (under 1 kbit/s), middle (1 to under 10 kbit/s) and fast (10 kbit/s and over). The first burst each way between a pair is always at the slowest format, about 9 s of airtime in a two-station run, so that band has a floor.
- **What the simulator knows.** A burst counts as not decoded when the station it was for delivered none of its datagrams. Each such burst is given one cause, taking these in turn: the path's steady gain was below what the burst's format needs (found by asking the receiver: the lowest gain at which that format decodes in five of six tries over the simulator's usual noise); another station's burst, or the receiver's own transmission, overlapped it; the flutter took the gain below what the format needs; an impulse overlapped it; none of these. "Bursts an impulse overlapped" counts every burst an impulse touched, decoded or not, so it can exceed the bursts lost to impulses.
- **Falls to the slowest format.** A burst at the slowest format to an address after one at another format to the same address. It counts as caused by weak signal when the path's steady gain was then below what the format the station fell from needs; the others are the falls the design wants to drive to zero.
- **Silences and addresses lost.** Silences are the times a burst asked for a report and no answer came and it was counted. An address lost is the station forgetting where an address lives, after three silences.
- **Run time.** 136 runs (17 scenarios, 8 seeds) took 19 minutes on the build box with three at a time. No simulated durations were cut.

### What the simulated channel does and does not do

- **Impulses** are bursts of white noise of 0.2 to 5 ms on one receiver's input, arriving at random at a given mean rate, as ignition or switching noise would. They are per receiver, so two stations hear different ones. Not modelled: the shape of a real FM click, and any link between the impulse and the signal level.
- **Flutter** is the sum of a direct path and one reflected path whose phase rotates, applied as a gain on the signal against the receiver's fixed noise. The mean power is kept the same, so the fades are the only difference. Not modelled: capture and the threshold effects of an FM receiver below its threshold, and more than one reflection.
- **A step** changes the path's loss at a given moment, from the next burst.
- **Ground truth** is exact for what the simulator did and approximate for what a burst needed: the need of each format is measured once over one path's noise, with a steady signal. A burst that needed a little more than that on a path with two inbound noise sources is counted with the noise scaled to match.

All three are off unless a scenario turns them on, are drawn from the simulator's sample clock and seeds, and give the same samples whatever the block size.


### The results

Each table gives the total over the eight seeds and, beside it, the lowest and highest value any one seed gave. Where a figure is a percentage the total is of the pooled runs.

### Impulses on a steady good path between two stations

#### Control: a steady good path, no impulses

The reference for the four below: two stations a good path apart, steady traffic both ways for five minutes, nothing added to the channel. About one datagram in five is not delivered even so. Most of those are bursts that overlapped the other station's (the two stations key at the same moment, or one starts while the other is on the air), and the rest are bursts sent at a format the path could not hold, which looks like the station trying a faster format than the path allows.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 630 | 67 to 94 |
| Datagrams delivered | 507 | 45 to 82 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 123 | 9 to 22 |
| Useful throughput, bytes a second | 17.6 | 12.5 to 22.8 |
| Airtime at the slowest format, % | 29.9 | 11.3 to 58.6 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 1.9 | 0.5 to 6.8 |
| Airtime at the fast, 10 kbit/s and over, % | 68.2 | 40.6 to 87.4 |
| Data bursts sent | 602 | 65 to 90 |
| Bursts not decoded | 117 | 9 to 21 |
| not decoded: path too weak for the format | 33 | 2 to 8 |
| not decoded: another station's burst (or its own transmission) overlapped | 82 | 5 to 17 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 2 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 2 | 0 to 1 |
| of those, with no weak-signal cause | 2 | 0 to 1 |
| Silences counted | 16 | 0 to 8 |
| Addresses lost | 1 | 0 to 1 |

#### Light impulses: 0.5 a second, 6 dB over the wanted signal

Impulses at half a second, 6 dB over the wanted signal, one in ten a train. About one burst in five has an impulse on it. Delivery is about the same as the control, but the station has already slowed: fast formats carry 59 percent of airtime against 74, and the middle band 15 against 3.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 630 | 67 to 94 |
| Datagrams delivered | 492 | 48 to 79 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 138 | 12 to 20 |
| Useful throughput, bytes a second | 17.1 | 13.3 to 21.9 |
| Airtime at the slowest format, % | 31.8 | 10.9 to 57.6 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 13.7 | 4.5 to 24.4 |
| Airtime at the fast, 10 kbit/s and over, % | 54.6 | 30.6 to 81.5 |
| Data bursts sent | 598 | 60 to 90 |
| Bursts not decoded | 134 | 12 to 20 |
| not decoded: path too weak for the format | 26 | 1 to 6 |
| not decoded: another station's burst (or its own transmission) overlapped | 71 | 4 to 14 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 36 | 1 to 8 |
| not decoded: none of these | 1 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 120 | 6 to 20 |
| Times the station fell to the slowest format | 1 | 0 to 1 |
| of those, with no weak-signal cause | 1 | 0 to 1 |
| Silences counted | 10 | 0 to 5 |
| Addresses lost | 0 | 0 to 0 |

#### Moderate impulses: 2 a second, 10 dB over the wanted signal

Impulses at two a second, 10 dB over the wanted signal. More than half of all bursts have an impulse on them, and an impulse alone costs about one burst in seven. Throughput is 87 percent of the control's. The station keeps off the fastest formats (28 percent of airtime) and spends half its airtime in the middle band, where the bursts are longer and so more exposed.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 630 | 67 to 94 |
| Datagrams delivered | 439 | 43 to 68 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 191 | 21 to 30 |
| Useful throughput, bytes a second | 15.2 | 11.9 to 18.9 |
| Airtime at the slowest format, % | 25.0 | 9.1 to 48.7 |
| Airtime at the slow, under 1 kbit/s, % | 2.2 | 0.0 to 12.2 |
| Airtime at the middle, 1 to 10 kbit/s, % | 47.2 | 25.1 to 62.9 |
| Airtime at the fast, 10 kbit/s and over, % | 25.7 | 14.0 to 52.9 |
| Data bursts sent | 596 | 65 to 89 |
| Bursts not decoded | 184 | 20 to 28 |
| not decoded: path too weak for the format | 9 | 0 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 80 | 5 to 22 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 92 | 6 to 15 |
| not decoded: none of these | 3 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 342 | 35 to 47 |
| Times the station fell to the slowest format | 2 | 0 to 1 |
| of those, with no weak-signal cause | 2 | 0 to 1 |
| Silences counted | 17 | 0 to 8 |
| Addresses lost | 1 | 0 to 1 |

#### Heavy impulses: 8 a second, 16 dB over the wanted signal

Impulses at eight a second, 16 dB over the wanted signal. Every burst has an impulse on it. The station never reaches the fast formats and spends over half its airtime below 1 kbit/s. Throughput is 69 percent of the control's. Bursts lost to another station's burst nearly double (138 against 77): slower formats make longer bursts, and longer bursts overlap more. Five datagrams were dropped, and the station fell to the slowest format seven times with the path nowhere near too weak.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 630 | 67 to 94 |
| Datagrams delivered | 306 | 30 to 46 |
| Datagrams dropped by the station | 5 | 0 to 3 |
| Datagrams lost on the air or still queued at the end | 319 | 26 to 64 |
| Useful throughput, bytes a second | 10.6 | 8.3 to 12.8 |
| Airtime at the slowest format, % | 32.4 | 5.1 to 55.8 |
| Airtime at the slow, under 1 kbit/s, % | 49.9 | 33.3 to 76.6 |
| Airtime at the middle, 1 to 10 kbit/s, % | 17.6 | 3.4 to 40.7 |
| Airtime at the fast, 10 kbit/s and over, % | 0.0 | 0.0 to 0.0 |
| Data bursts sent | 578 | 61 to 79 |
| Bursts not decoded | 288 | 26 to 49 |
| not decoded: path too weak for the format | 0 | 0 to 0 |
| not decoded: another station's burst (or its own transmission) overlapped | 200 | 12 to 37 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 88 | 6 to 19 |
| not decoded: none of these | 0 | 0 to 0 |
| Bursts an impulse overlapped, decoded or not | 578 | 61 to 79 |
| Times the station fell to the slowest format | 7 | 0 to 2 |
| of those, with no weak-signal cause | 7 | 0 to 2 |
| Silences counted | 56 | 2 to 11 |
| Addresses lost | 10 | 0 to 3 |

### A flutter episode on a good path between two stations

#### Control: a steady good path, no flutter

The reference for the flutter runs: the same two stations and steady good path, a run of 3 minutes with the episode window (60 s to 90 s) marked. Nothing is added. In the window 48 of 61 datagrams were delivered.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 243 | 24 to 35 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 63 | 3 to 20 |
| Useful throughput, bytes a second | 16.9 | 13.3 to 19.4 |
| Airtime at the slowest format, % | 54.1 | 21.3 to 86.8 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 1.7 | 0.0 to 4.3 |
| Airtime at the fast, 10 kbit/s and over, % | 44.3 | 13.2 to 76.3 |
| Data bursts sent | 290 | 30 to 44 |
| Bursts not decoded | 60 | 3 to 19 |
| not decoded: path too weak for the format | 19 | 0 to 4 |
| not decoded: another station's burst (or its own transmission) overlapped | 39 | 0 to 18 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 2 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 6 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

A reflected path half the strength of the direct one, fading 9.5 dB peak to trough three times a second, for 30 s. Only 16 of the 61 datagrams offered in the episode were delivered, and 43 of its 59 bursts were not decoded; a fade accounts for 31 of the lost bursts over the run. The station reacts mostly by using the middle band (18 percent of airtime against 3).

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 217 | 21 to 31 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 89 | 4 to 24 |
| Useful throughput, bytes a second | 15.1 | 11.7 to 17.2 |
| Airtime at the slowest format, % | 49.6 | 20.9 to 74.3 |
| Airtime at the slow, under 1 kbit/s, % | 3.2 | 0.0 to 8.4 |
| Airtime at the middle, 1 to 10 kbit/s, % | 16.5 | 11.0 to 28.6 |
| Airtime at the fast, 10 kbit/s and over, % | 30.7 | 4.5 to 65.9 |
| Data bursts sent | 290 | 30 to 44 |
| Bursts not decoded | 84 | 4 to 21 |
| not decoded: path too weak for the format | 9 | 0 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 44 | 0 to 19 |
| not decoded: fell in a fade | 29 | 1 to 5 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 2 | 0 to 2 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 7 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s

As above with a reflected path at nine tenths, fading about 26 dB. Much the same damage: 14 of 61 datagrams delivered in the episode, 36 bursts lost to a fade. One seed went into the slow band for 22 percent of its airtime; the others did not, so the response to a deep fade varies a good deal from seed to seed.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 209 | 21 to 30 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 97 | 6 to 27 |
| Useful throughput, bytes a second | 14.5 | 11.7 to 16.7 |
| Airtime at the slowest format, % | 48.4 | 20.9 to 78.3 |
| Airtime at the slow, under 1 kbit/s, % | 4.2 | 0.0 to 22.4 |
| Airtime at the middle, 1 to 10 kbit/s, % | 18.0 | 7.1 to 38.5 |
| Airtime at the fast, 10 kbit/s and over, % | 29.4 | 5.5 to 65.9 |
| Data bursts sent | 290 | 30 to 44 |
| Bursts not decoded | 91 | 6 to 23 |
| not decoded: path too weak for the format | 10 | 0 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 45 | 0 to 18 |
| not decoded: fell in a fade | 36 | 1 to 7 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 0 | 0 to 0 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 8 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s

Fades at 20 Hz, 9.5 dB deep. Fades at this rate are less damaging than the slow ones above (probably because each lasts about one symbol, not several, but this was not tested): 26 of 61 datagrams delivered in the episode, 23 bursts lost to a fade.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 223 | 24 to 32 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 83 | 6 to 22 |
| Useful throughput, bytes a second | 15.5 | 13.3 to 17.8 |
| Airtime at the slowest format, % | 52.2 | 20.7 to 81.6 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 18.0 | 11.2 to 30.8 |
| Airtime at the fast, 10 kbit/s and over, % | 29.8 | 5.6 to 62.6 |
| Data bursts sent | 291 | 30 to 44 |
| Bursts not decoded | 80 | 6 to 21 |
| not decoded: path too weak for the format | 14 | 1 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 43 | 0 to 19 |
| not decoded: fell in a fade | 22 | 0 to 5 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 1 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 7 | 0 to 5 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s

Fades at 20 Hz, 26 dB deep. 32 of 61 datagrams delivered in the episode, 17 bursts lost to a fade. Deeper made little difference at this rate.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 234 | 24 to 34 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 72 | 5 to 19 |
| Useful throughput, bytes a second | 16.2 | 13.3 to 18.9 |
| Airtime at the slowest format, % | 52.1 | 21.1 to 81.9 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 19.7 | 12.1 to 31.2 |
| Airtime at the fast, 10 kbit/s and over, % | 28.2 | 5.4 to 55.5 |
| Data bursts sent | 290 | 30 to 44 |
| Bursts not decoded | 70 | 5 to 18 |
| not decoded: path too weak for the format | 11 | 0 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 42 | 0 to 17 |
| not decoded: fell in a fade | 17 | 0 to 4 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 0 | 0 to 0 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 7 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s

An aircraft crossing: the fade rate starts at 20 Hz, falls through zero half way and climbs back, 9.5 dB deep. 32 of 61 datagrams delivered in the episode, 16 bursts lost to a fade.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 236 | 24 to 33 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 70 | 4 to 20 |
| Useful throughput, bytes a second | 16.4 | 13.3 to 18.3 |
| Airtime at the slowest format, % | 52.2 | 20.9 to 81.2 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 16.2 | 11.2 to 24.2 |
| Airtime at the fast, 10 kbit/s and over, % | 31.6 | 5.6 to 55.9 |
| Data bursts sent | 290 | 30 to 44 |
| Bursts not decoded | 67 | 4 to 19 |
| not decoded: path too weak for the format | 13 | 0 to 3 |
| not decoded: another station's burst (or its own transmission) overlapped | 37 | 0 to 17 |
| not decoded: fell in a fade | 15 | 1 to 3 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 2 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 5 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

#### Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s

The same crossing with 26 dB fades. 33 of 61 datagrams delivered in the episode, 19 bursts lost to a fade. One seed spent a third of its airtime in the slow band.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 306 | 30 to 49 |
| Datagrams delivered | 228 | 23 to 34 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 78 | 5 to 21 |
| Useful throughput, bytes a second | 15.8 | 12.8 to 18.9 |
| Airtime at the slowest format, % | 47.0 | 19.2 to 79.5 |
| Airtime at the slow, under 1 kbit/s, % | 6.4 | 0.0 to 33.3 |
| Airtime at the middle, 1 to 10 kbit/s, % | 21.9 | 11.2 to 34.5 |
| Airtime at the fast, 10 kbit/s and over, % | 24.7 | 5.2 to 46.3 |
| Data bursts sent | 291 | 30 to 44 |
| Bursts not decoded | 75 | 5 to 19 |
| not decoded: path too weak for the format | 14 | 0 to 4 |
| not decoded: another station's burst (or its own transmission) overlapped | 42 | 0 to 17 |
| not decoded: fell in a fade | 19 | 0 to 4 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 0 | 0 to 0 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 5 | 0 to 4 |
| Addresses lost | 1 | 0 to 1 |

### A step in the path between two stations

#### Control: a steady good path, no step

The reference for the step: two stations, a good path, 4 minutes, the window (90 s to 150 s) marked. In the window 114 of 135 datagrams were delivered.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 517 | 56 to 78 |
| Datagrams delivered | 440 | 44 to 66 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 77 | 5 to 12 |
| Useful throughput, bytes a second | 20.4 | 16.3 to 24.4 |
| Airtime at the slowest format, % | 23.0 | 13.5 to 30.4 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 3.6 | 0.7 to 10.1 |
| Airtime at the fast, 10 kbit/s and over, % | 73.4 | 62.3 to 84.9 |
| Data bursts sent | 488 | 52 to 74 |
| Bursts not decoded | 75 | 5 to 12 |
| not decoded: path too weak for the format | 38 | 3 to 6 |
| not decoded: another station's burst (or its own transmission) overlapped | 34 | 0 to 7 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 3 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 5 | 0 to 1 |
| Addresses lost | 0 | 0 to 0 |

#### The path loses 12 dB at 90 s and gets it back at 150 s

The path loses 12 dB at 90 s and gets it back at 150 s. This is the loss the station is built for, and it copes: 97 of 135 datagrams delivered in the window against 114 in the control, the station moves down to the middle band (45 percent of airtime) and back, never falls to the slowest format, and throughput over the run is within 2 percent of the control's. Over the whole run it lost a few more bursts to the path being too weak for the format (41 against 36).

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 517 | 56 to 78 |
| Datagrams delivered | 427 | 45 to 66 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 90 | 4 to 17 |
| Useful throughput, bytes a second | 19.8 | 16.7 to 24.4 |
| Airtime at the slowest format, % | 18.4 | 10.6 to 24.4 |
| Airtime at the slow, under 1 kbit/s, % | 0.9 | 0.0 to 6.3 |
| Airtime at the middle, 1 to 10 kbit/s, % | 46.1 | 34.6 to 54.3 |
| Airtime at the fast, 10 kbit/s and over, % | 34.6 | 24.7 to 53.7 |
| Data bursts sent | 485 | 51 to 74 |
| Bursts not decoded | 88 | 4 to 16 |
| not decoded: path too weak for the format | 43 | 3 to 7 |
| not decoded: another station's burst (or its own transmission) overlapped | 43 | 0 to 11 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 2 | 0 to 1 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 7 | 0 to 2 |
| Addresses lost | 0 | 0 to 0 |

### Three stations and a hidden station, with and without impulses

#### Control: three stations that all hear each other, no impulses

Three stations that all hear each other (paths of 0, -10 and -20 dB), steady traffic between every pair, nothing added. Seven in eight datagrams get through. Nearly all of the bursts lost were overlapped by another station's burst (69 of 73).

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 624 | 67 to 91 |
| Datagrams delivered | 550 | 63 to 74 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 74 | 3 to 20 |
| Useful throughput, bytes a second | 19.1 | 17.5 to 20.6 |
| Airtime at the slowest format, % | 28.4 | 14.1 to 40.9 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 0.3 | 0.0 to 2.2 |
| Airtime at the fast, 10 kbit/s and over, % | 71.3 | 59.1 to 85.9 |
| Data bursts sent | 611 | 67 to 89 |
| Bursts not decoded | 71 | 3 to 19 |
| not decoded: path too weak for the format | 0 | 0 to 0 |
| not decoded: another station's burst (or its own transmission) overlapped | 64 | 3 to 18 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 7 | 0 to 3 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 9 | 0 to 4 |
| Addresses lost | 0 | 0 to 0 |

#### Three stations that all hear each other, moderate impulses

The same three stations with moderate impulses on every receiver, two a second, 10 dB over the signal on the strongest path. Delivery falls from 88 to 55 percent and throughput to 63 percent of the control's, a bigger fall than the two-station case, and the slower formats the stations drop to make longer bursts, which another station's burst overlaps more often. Silences counted go from 8 to 55, the station fell to the slowest format 3 times and lost 2 addresses, none with a weak path. The share of airtime in the slow band ranges from nothing to 70 percent across seeds.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 624 | 67 to 91 |
| Datagrams delivered | 349 | 35 to 53 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 275 | 27 to 39 |
| Useful throughput, bytes a second | 12.1 | 9.7 to 14.7 |
| Airtime at the slowest format, % | 25.6 | 11.8 to 36.5 |
| Airtime at the slow, under 1 kbit/s, % | 13.4 | 0.0 to 53.2 |
| Airtime at the middle, 1 to 10 kbit/s, % | 29.4 | 13.0 to 52.1 |
| Airtime at the fast, 10 kbit/s and over, % | 31.7 | 15.3 to 49.7 |
| Data bursts sent | 613 | 66 to 89 |
| Bursts not decoded | 273 | 27 to 38 |
| not decoded: path too weak for the format | 0 | 0 to 0 |
| not decoded: another station's burst (or its own transmission) overlapped | 80 | 2 to 17 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 190 | 18 to 29 |
| not decoded: none of these | 3 | 0 to 2 |
| Bursts an impulse overlapped, decoded or not | 363 | 40 to 50 |
| Times the station fell to the slowest format | 2 | 0 to 1 |
| of those, with no weak-signal cause | 2 | 0 to 1 |
| Silences counted | 37 | 1 to 8 |
| Addresses lost | 0 | 0 to 0 |

#### Control: a hidden station, no impulses

Two stations that cannot hear each other, both talking to a third that hears both, nothing added. Seven in eight datagrams get through; almost all the losses are overlaps (85 of 92 bursts not decoded), the hidden station's bursts landing on the others.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 807 | 89 to 113 |
| Datagrams delivered | 709 | 79 to 98 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 98 | 6 to 17 |
| Useful throughput, bytes a second | 24.6 | 21.9 to 27.2 |
| Airtime at the slowest format, % | 28.4 | 10.8 to 52.7 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the fast, 10 kbit/s and over, % | 71.6 | 47.3 to 89.2 |
| Data bursts sent | 776 | 86 to 108 |
| Bursts not decoded | 92 | 6 to 16 |
| not decoded: path too weak for the format | 0 | 0 to 0 |
| not decoded: another station's burst (or its own transmission) overlapped | 84 | 5 to 15 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 0 | 0 to 0 |
| not decoded: none of these | 8 | 0 to 3 |
| Bursts an impulse overlapped, decoded or not | 0 | 0 to 0 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 13 | 0 to 5 |
| Addresses lost | 0 | 0 to 0 |

#### A hidden station, moderate impulses

The hidden-station arrangement with moderate impulses. Delivery falls from 88 to 65 percent, throughput to 74 percent of the control's. 375 of 762 bursts had an impulse on them and 175 were lost to it alone. Silences counted rise from 15 to 23.

| Measure | Total, 8 seeds | Range across seeds |
|---|---|---|
| Datagrams offered | 807 | 89 to 113 |
| Datagrams delivered | 518 | 59 to 71 |
| Datagrams dropped by the station | 0 | 0 to 0 |
| Datagrams lost on the air or still queued at the end | 289 | 27 to 49 |
| Useful throughput, bytes a second | 18.0 | 16.4 to 19.7 |
| Airtime at the slowest format, % | 23.9 | 16.0 to 32.5 |
| Airtime at the slow, under 1 kbit/s, % | 0.0 | 0.0 to 0.0 |
| Airtime at the middle, 1 to 10 kbit/s, % | 26.6 | 17.2 to 36.1 |
| Airtime at the fast, 10 kbit/s and over, % | 49.5 | 31.4 to 61.0 |
| Data bursts sent | 776 | 85 to 108 |
| Bursts not decoded | 277 | 25 to 47 |
| not decoded: path too weak for the format | 0 | 0 to 0 |
| not decoded: another station's burst (or its own transmission) overlapped | 99 | 7 to 19 |
| not decoded: fell in a fade | 0 | 0 to 0 |
| not decoded: an impulse overlapped (nothing else) | 175 | 16 to 28 |
| not decoded: none of these | 3 | 0 to 2 |
| Bursts an impulse overlapped, decoded or not | 410 | 37 to 60 |
| Times the station fell to the slowest format | 0 | 0 to 0 |
| of those, with no weak-signal cause | 0 | 0 to 0 |
| Silences counted | 21 | 0 to 6 |
| Addresses lost | 0 | 0 to 0 |

### What stands out

- **A good path is not loss free.** With nothing added, 12 to 19 percent of datagrams were not delivered (two stations 15 to 19 depending on the run, three stations 12, hidden 12). Nearly all of it is the stations' own bursts landing on each other, which is what the access faults already listed (#899 and the others) describe, plus a smaller share of bursts sent at a format the path could not hold (35 of 600 bursts in the two-station control). This is the floor every other figure sits on.
- **A steady loss of signal is handled well.** In the 12 dB step's window 28 percent of datagrams offered were not delivered against 16 percent in the control's, the station moved to the middle band and back, never fell to the slowest format, and throughput over the run was within 2 percent of the control's.
- **Impulses make the station slow down, and slowing down costs.** At moderate impulses the fast formats fall from 74 to 28 percent of airtime and throughput to 87 percent of the control's; at heavy, the fast formats are never used and throughput is 69 percent. The station falls to the slowest format rarely (1 time at moderate, 7 at heavy, 3 with three stations at moderate), but every one of those falls had a path that could have held the format it fell from. Those 11 falls are the count to drive to zero; they understate the effect, which is mostly a slide down through the middle band. Slower bursts are longer and are overlapped more: bursts lost to another station's burst go from 77 to 138 between the control and heavy impulses.
- **Impulses and sharing the channel together are the worst case.** Three stations with moderate impulses deliver 55 percent of datagrams and 63 percent of the control's throughput; silences counted rise from 8 to 55.
- **Slow flutter is the most damaging thing tried.** At 3 Hz, 43 of 59 bursts in the episode were lost and 16 of 61 datagrams offered then arrived (14 of 61 at the deeper fade). At 20 Hz and in the crossing about half arrived. The station did not fall to the slowest format in any flutter run; it moved some airtime to the middle band.
- **Results vary a good deal between seeds.** The share of airtime in the slow band at three stations with moderate impulses runs from 0 to 70 percent across seeds; at heavy impulses the share at the slowest format runs from 2 to 40. A comparison on one seed would have said almost anything.
- **A few bursts have no cause the simulator can name.** 0 to 7 a scenario, 37 across all 17; small, and not investigated here.

## After the first access rule (#899)

28 November 2026. The baseline above is the before. The same 17 scenarios were run again with the random wait counted from when each request became ready and with the station just spoken to answering first. Every figure below is the total over seeds 1 to 8, as in the tables above; every seed of every scenario is in `docs/channel-sharing-baseline-by-seed-after-899.md`. The two-station and hidden-station scenarios are the same runs as the controls above; the three-station and hidden-station arrangements are also in the eight-seed comparisons, and the soak and the two-way exchange are separate runs.

| Scenario | Offered before/after | Delivered before/after | Lost before/after | B/s before/after | Not decoded before/after | Overlapped before/after |
|---|---|---|---|---|---|---|
| Control: a steady good path, no flutter | 306 / 306 | 243 / 260 | 63 / 46 | 16.9 / 18.1 | 60 / 42 | 39 / 17 |
| Control: a steady good path, no step | 517 / 517 | 440 / 464 | 77 / 53 | 20.4 / 21.5 | 75 / 48 | 34 / 17 |
| Control: a steady good path, no impulses | 630 / 630 | 507 / 559 | 123 / 71 | 17.6 / 19.4 | 117 / 59 | 82 / 26 |
| Flutter at 3 Hz, reflected path at 0.5 (9.5 dB fades), 30 s | 306 / 306 | 217 / 232 | 89 / 74 | 15.1 / 16.1 | 84 / 61 | 44 / 21 |
| The path loses 12 dB at 90 s and gets it back at 150 s | 517 / 517 | 427 / 441 | 90 / 76 | 19.8 / 20.4 | 88 / 67 | 43 / 19 |
| Light impulses: 0.5 a second, 6 dB over the wanted signal | 630 / 630 | 492 / 543 | 138 / 87 | 17.1 / 18.9 | 134 / 75 | 71 / 26 |
| Flutter at 3 Hz, reflected path at 0.9 (26 dB fades), 30 s | 306 / 306 | 209 / 239 | 97 / 67 | 14.5 / 16.6 | 91 / 59 | 45 / 21 |
| Control: three stations that all hear each other, no impulses | 624 / 624 | 550 / 560 | 74 / 64 | 19.1 / 19.4 | 71 / 60 | 64 / 56 |
| Moderate impulses: 2 a second, 10 dB over the wanted signal | 630 / 630 | 439 / 479 | 191 / 151 | 15.2 / 16.6 | 184 / 129 | 80 / 29 |
| Flutter at 20 Hz, reflected path at 0.5 (9.5 dB fades), 30 s | 306 / 306 | 223 / 229 | 83 / 77 | 15.5 / 15.9 | 80 / 68 | 43 / 22 |
| Flutter at 20 Hz, reflected path at 0.9 (26 dB fades), 30 s | 306 / 306 | 234 / 248 | 72 / 58 | 16.2 / 17.2 | 70 / 52 | 42 / 22 |
| Flutter sweeping from 20 Hz through zero and back, reflected path at 0.5 (9.5 dB fades), 30 s | 306 / 306 | 236 / 236 | 70 / 70 | 16.4 / 16.4 | 67 / 60 | 37 / 20 |
| Three stations that all hear each other, moderate impulses | 624 / 624 | 349 / 348 | 275 / 276 | 12.1 / 12.1 | 273 / 255 | 80 / 82 |
| Flutter sweeping from 20 Hz through zero and back, reflected path at 0.9 (26 dB fades), 30 s | 306 / 306 | 228 / 235 | 78 / 71 | 15.8 / 16.3 | 75 / 61 | 42 / 22 |
| Heavy impulses: 8 a second, 16 dB over the wanted signal | 630 / 630 | 306 / 394 | 319 / 236 | 10.6 / 13.7 | 288 / 198 | 200 / 50 |
| Control: a hidden station, no impulses | 807 / 807 | 709 / 713 | 98 / 94 | 24.6 / 24.8 | 92 / 84 | 84 / 77 |
| A hidden station, moderate impulses | 807 / 807 | 518 / 554 | 289 / 253 | 18.0 / 19.2 | 277 / 225 | 99 / 77 |

### Every seed, where the two runs differ most

The controls and the two shared-channel controls, one row each seed. The same rows for every other scenario are in the two by-seed files.

| Seed | Two-station control, delivered before/after | Two-station control, overlapped before/after | Three stations, delivered before/after | Three stations, overlapped before/after | Hidden station, delivered before/after | Hidden station, overlapped before/after |
|---|---|---|---|---|---|---|
| 1 | 64 / 74 | 11 / 2 | 72 / 70 | 4 / 5 | 89 / 84 | 9 / 13 |
| 2 | 77 / 81 | 5 / 0 | 74 / 68 | 11 / 18 | 94 / 101 | 13 / 7 |
| 3 | 62 / 68 | 8 / 4 | 73 / 72 | 4 / 4 | 84 / 89 | 15 / 8 |
| 4 | 56 / 66 | 11 / 3 | 63 / 67 | 11 / 8 | 98 / 98 | 8 / 6 |
| 5 | 45 / 54 | 16 / 5 | 64 / 64 | 3 / 3 | 83 / 81 | 5 / 7 |
| 6 | 67 / 72 | 7 / 0 | 68 / 72 | 4 / 0 | 86 / 92 | 7 / 2 |
| 7 | 82 / 81 | 7 / 6 | 71 / 82 | 18 / 8 | 96 / 89 | 15 / 20 |
| 8 | 54 / 63 | 17 / 6 | 65 / 65 | 9 / 10 | 79 / 79 | 12 / 14 |
| Total | 507 / 559 | 82 / 26 | 550 / 560 | 64 / 56 | 709 / 713 | 84 / 77 |

Three stations that all hear each other, the eight-seed comparison of collisions (scenario 1 of step 8, 18 datagrams in 150 s): collided bursts, before and after, with a carrier indication and with detection alone. Totals 84 and 86 before, 44 and 70 after.

| Seed | With a carrier indication, before/after | Detection alone, before/after |
|---|---|---|
| 1 | 9 / 14 | 18 / 6 |
| 2 | 6 / 0 | 7 / 5 |
| 3 | 11 / 4 | 17 / 6 |
| 4 | 13 / 4 | 6 / 9 |
| 5 | 14 / 12 | 4 / 14 |
| 6 | 4 / 4 | 4 / 12 |
| 7 | 15 / 2 | 17 / 15 |
| 8 | 12 / 4 | 13 / 3 |

The soak, one run for each seed, mean gap and mode, 240 s of traffic and 90 s to drain. The runs are different seeds in the two modes, so a difference between the two columns is not evidence about either; the nine runs are paired before and after by seed and mode.

| Seed | Mean gap s | Mode | Delivered before/after | Lost before/after | Collided before/after | Bytes delivered before/after |
|---|---|---|---|---|---|---|
| 1 | 9 | detection alone | 69 / 58 | 16 / 24 | 19 / 25 | 4734 / 4205 |
| 2 | 9 | carrier indication | 65 / 68 | 8 / 5 | 6 / 4 | 3474 / 3578 |
| 3 | 4 | detection alone | 83 / 97 | 94 / 82 | 107 / 84 | 5908 / 5969 |
| 4 | 4 | carrier indication | 109 / 123 | 60 / 46 | 58 / 48 | 7773 / 9249 |
| 5 | 2 | detection alone | 134 / 173 | 195 / 141 | 175 / 137 | 8040 / 9686 |
| 6 | 3 | detection alone | 113 / 130 | 112 / 96 | 124 / 102 | 6107 / 8168 |
| 7 | 3 | carrier indication | 122 / 137 | 99 / 90 | 90 / 78 | 8447 / 9655 |
| 8 | 6 | detection alone | 84 / 79 | 30 / 35 | 43 / 47 | 5696 / 4732 |
| 9 | 6 | carrier indication | 84 / 73 | 26 / 32 | 26 / 39 | 6369 / 4716 |
| Total, detection alone | | | 483 / 537 | 447 / 378 | 468 / 395 | 30485 / 32760 |
| Total, carrier indication | | | 380 / 401 | 193 / 173 | 180 / 169 | 26063 / 27198 |

The idle-channel start, the answer and the two-station exchange, each over seeds 1 to 8:

- **Two stations handed a datagram at the same sample on an idle channel.** Before, both keyed at the sample the datagrams were offered on every seed, with or without an indication (8 of 8 collided, and neither datagram arrived). After, neither keys at that sample: each waits 0.8 s plus its draw, and they collide only when they draw the same slot, 1 of 8 seeds with detection alone and 1 of 8 with a carrier indication.
- **A station just sent a datagram answers ahead of a third station ready at the same moment.** Before, the answer went first on 5 of 8 seeds with detection alone and 4 of 8 with a carrier indication; after, the station just spoken to went first on 8 of 8, either way, in the first slot; the third station waited its draw.
- **A two-station exchange, 5 datagrams each way, first datagram to last reply.** Before and after, mean over the eight seeds: 18.94 and 9.99 s with detection alone; 18.26 and 15.43 s with a carrier indication. Every seed is in the table below.

| Seed | Detection alone before/after, s | Carrier indication before/after, s |
|---|---|---|
| 1 | 16.69 / 9.57 | 17.95 / 15.43 |
| 2 | 18.78 / 10.41 | 18.36 / 15.85 |
| 3 | 17.95 / 10.41 | 17.95 / 15.85 |
| 4 | 18.78 / 9.57 | 18.36 / 14.60 |
| 5 | 20.88 / 9.57 | 18.78 / 15.85 |
| 6 | 18.78 / 10.41 | 17.95 / 15.02 |
| 7 | 18.78 / 10.41 | 18.36 / 15.85 |
| 8 | 20.88 / 9.57 | 18.36 / 15.02 |

### What got worse

- **Three stations with moderate impulses** delivered 349 before and 348 after (one datagram), and overlapped 80 against 82; throughput was 12.1 either way. **Three stations, no impulses** gained 10 datagrams overall but lost 6 on seed 2 (74 to 68) and 1 on seed 1. **The hidden station, no impulses** gained 4 overall but lost 5 on seed 1 and 7 on seed 7, and overlapped more on seeds 1 and 7. **The soak** gained on six of nine runs and lost on three: seed 1 (69 to 58 delivered, 19 to 25 collided), seed 8 (84 to 79, 43 to 47) and seed 9 (84 to 73, 26 to 39). The gains are larger than the losses, and no seed was chosen for any of this.
- **The path cut.** With A and B hidden from each other in the cut, the new timing moved their bursts at C: on seeds 1 and 2 six and two of the sixteen datagrams to C sent in the cut were lost to a collision there, which counted the silences that sent A's last burst to C back to first contact (it was not at first contact before). After the restoration the climb took 4 and 5 bursts on seeds 3 and 4, against 1 to 3 before. Recorded, not tuned.
- **Interference at 10 dB weaker.** The warm-up settles on format 27 now, where a burst 10 dB weaker leaves noise 17 dB under it and is not ridden over; at format 26 before, it was. The burst is lost and read as the path failing. This is a dependency of the capture model on the format, not a change to the capture model; recorded in `HostileInterferenceTests`.
- **A known hint edge.** A failed report about an older burst that arrives before a newer burst's verdict has been applied names the newer one; the report's wire form cannot say which burst it is about (the edge recorded in `docs/station-design.md`, "Bugs"). On #38's code the random-number soak at seed 5 (2 s, detection alone) gave 8 hints that named a burst which arrived. The #966 carrier-sense change and the #986 reply turn moved the timing, and on 0.3.6 the same soak gives 0 wrong hints on all eight seeds. The reply turn makes it rare: a failed report owed after a burst addressed to the station waits for the addressee's turn, and the turn covers the verdict's application. The path remains if a report is delayed past the addressee's turn. If it is ever seen, the fix is option C: keep the previous burst's tags and attribute the report to the latest burst whose verdict is applied. The fixed-number soak still gives none.
- **One soak check needed widening.** Seed 1 (9 s, detection alone) raised a path report from an announcement, which is a data burst with no datagrams and so has no `Transmitted` event; the soak's "a path report needs a burst or a report" count did not allow for it. The station did nothing wrong: the check now counts announcements (and still passes on all nine runs). No figure changed.

## After the answer rule (#901, #902)

29 November 2026. The same 17 scenarios over seeds 1 to 8, before (0.3.7) and after (0.3.8). #902 was already built by the reply turn of #986, so this run measures #901. Every seed is in `docs/channel-sharing-baseline-by-seed-after-901.md`.

| Scenario | Offered | Delivered before / after | Bursts lost to another station before / after | Silences before / after | Addresses lost before / after | Falls before / after |
|---|---:|---:|---:|---:|---:|---:|
| flutter-20hz-0.5 | 306 | 233 / 233 | 15 / 15 | 4 / 4 | 0 / 0 | 0 / 0 |
| flutter-20hz-0.9 | 306 | 244 / 244 | 16 / 16 | 5 / 5 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.5 | 306 | 240 / 240 | 9 / 9 | 1 / 1 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.9 | 306 | 247 / 247 | 11 / 11 | 1 / 1 | 0 / 0 | 0 / 0 |
| flutter-off | 306 | 267 / 267 | 7 / 7 | 4 / 4 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.5 | 306 | 246 / 246 | 12 / 12 | 2 / 2 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.9 | 306 | 255 / 255 | 9 / 9 | 3 / 3 | 0 / 0 | 1 / 1 |
| hidden-impulses | 807 | 529 / 531 | 93 / 95 | 6 / 12 | 0 / 0 | 0 / 0 |
| hidden-off | 807 | 732 / 732 | 56 / 56 | 4 / 7 | 0 / 0 | 0 / 0 |
| impulses-heavy | 630 | 405 / 405 | 51 / 51 | 10 / 10 | 0 / 0 | 8 / 8 |
| impulses-light | 630 | 523 / 523 | 36 / 36 | 5 / 5 | 0 / 0 | 0 / 0 |
| impulses-moderate | 630 | 472 / 472 | 45 / 45 | 4 / 4 | 0 / 0 | 0 / 0 |
| impulses-off | 630 | 565 / 565 | 27 / 27 | 5 / 5 | 0 / 0 | 0 / 0 |
| step-12db | 517 | 443 / 443 | 19 / 19 | 1 / 1 | 0 / 0 | 0 / 0 |
| step-off | 517 | 460 / 460 | 18 / 18 | 1 / 1 | 0 / 0 | 0 / 0 |
| three-impulses | 624 | 371 / 368 | 94 / 90 | 45 / 62 | 2 / 5 | 7 / 7 |
| three-off | 624 | 557 / 557 | 61 / 61 | 3 / 8 | 0 / 0 | 0 / 0 |

The hidden-station rows are the ones that move: the control's silences rise from 4 to 7 with its delivered total unchanged at 732, and with moderate impulses silences rise from 6 to 12 and delivered from 529 to 531. Three stations with impulses lose 3 datagrams in all (371 to 368, -0.81%) while their overlaps fall from 94 to 90; their addresses lost rise from 2 to 5 and their falls stay at 7. No scenario's delivered total falls by more than 3 percent and no scenario's overlaps rise by more than 10 percent.

The hidden station's per-seed silences, before and after, are in the by-seed file; the control moves only on seeds 6, 7 and 8 (0 to 1, 1 to 2, 2 to 3), and the impulses case on seeds 2, 5, 6, 7 and 8 (0 to 1, 0 to 1, 0 to 1, 0 to 2, 4 to 5). That is the intended change: a report the neighbour sent to someone else no longer counts as this station's answer.

## After the report turn (#826)

29 November 2026. The same 17 scenarios over seeds 1 to 8, before (library 0.3.10) and after (0.3.11). A lone report now reserves the reply turn for the station it is for, exactly as a data burst to that station does (#986): the reporter and every station that reads the report hold their traffic, reports and identifications included, for the answer window and the notice time, and the station it is for answers in the first slot. The report's sender no longer goes straight on after it, and the one-second ordinary hold-off after a report is gone. The collision this removes: at the 0 ms host lead the report's sender and the station it was for could key at the same sample when the one-second hold expired, which the AX.25 worsening-path runs did on three seeds (packet-net/pdn-soundmodem#826). Every seed of both runs is in `docs/channel-sharing-baseline-by-seed-before-report-turn.md` and `docs/channel-sharing-baseline-by-seed-after-report-turn.md`.

| Scenario | Offered | Delivered before / after | Bursts lost to another station before / after | Silences before / after | Addresses lost before / after | Falls before / after |
|---|---:|---:|---:|---:|---:|---:|
| flutter-20hz-0.5 | 306 | 233 / 244 | 15 / 17 | 4 / 1 | 0 / 0 | 0 / 0 |
| flutter-20hz-0.9 | 306 | 244 / 249 | 16 / 17 | 5 / 1 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.5 | 306 | 240 / 240 | 9 / 14 | 1 / 1 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.9 | 306 | 247 / 246 | 11 / 15 | 1 / 2 | 0 / 0 | 0 / 0 |
| flutter-off | 306 | 267 / 264 | 7 / 15 | 4 / 2 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.5 | 306 | 246 / 248 | 12 / 14 | 2 / 2 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.9 | 306 | 255 / 249 | 9 / 16 | 3 / 1 | 0 / 0 | 1 / 0 |
| hidden-impulses | 807 | 531 / 539 | 95 / 72 | 12 / 11 | 0 / 0 | 0 / 0 |
| hidden-off | 807 | 732 / 724 | 56 / 66 | 7 / 10 | 0 / 0 | 0 / 0 |
| impulses-heavy | 630 | 405 / 382 | 51 / 43 | 10 / 13 | 0 / 2 | 8 / 9 |
| impulses-light | 630 | 523 / 519 | 36 / 28 | 5 / 5 | 0 / 0 | 0 / 0 |
| impulses-moderate | 630 | 472 / 472 | 45 / 31 | 4 / 2 | 0 / 0 | 0 / 0 |
| impulses-off | 630 | 565 / 560 | 27 / 28 | 5 / 4 | 0 / 0 | 0 / 0 |
| step-12db | 517 | 443 / 446 | 19 / 27 | 1 / 4 | 0 / 0 | 0 / 0 |
| step-off | 517 | 460 / 466 | 18 / 15 | 1 / 3 | 0 / 0 | 0 / 0 |
| three-impulses | 624 | 368 / 354 | 90 / 62 | 62 / 52 | 5 / 2 | 7 / 2 |
| three-off | 624 | 557 / 559 | 61 / 56 | 8 / 10 | 0 / 0 | 0 / 0 |

Over all 17 scenarios the totals are delivered 6788 to 6761 (-0.40 percent) and bursts lost to another station 577 to 536 (-7.11 percent). Two scenarios' delivered totals fall by more than 3 percent: `impulses-heavy` 405 to 382 (-5.68) and `three-impulses` 368 to 354 (-3.80). Eight scenarios' overlaps rise by more than 10 percent: `flutter-20hz-0.5` 15 to 17 (+13.3), `flutter-3hz-0.5` 9 to 14 (+55.6), `flutter-3hz-0.9` 11 to 15 (+36.4), `flutter-off` 7 to 15 (+114.3), `flutter-sweep-0.5` 12 to 14 (+16.7), `flutter-sweep-0.9` 9 to 16 (+77.8), `hidden-off` 56 to 66 (+17.9) and `step-12db` 19 to 27 (+42.1). The bases are small for most of those: the rule lengthens the hold after every report, so in traffic with many reports the stations key at different moments and some that did not overlap now do. The 17-scenario totals are the other way.

The brief's stop thresholds are per scenario, and this run crosses them in ten scenario rows. The supervisor accepted that movement on 29 November 2026 (packet-net/pdn-soundmodem#826), and the rule ships as 0.3.11: the crossings above are known movement, not an oversight.

## After the query burst (#975)

30 November 2026. The same 17 scenarios over seeds 1 to 8, before (0.3.12, `ec6efab`) and after (0.3.13). A burst that asks for a report and goes unanswered no longer steps the format down or forgets where the neighbour's addresses live: the next thing sent to that station is a query, a header-only report with the query bit set, repeated after 2, 4, 8 seconds and so on up to a minute, with a spread of up to a second on each retry so that two stations that fall silent together do not keep asking in step. Nothing long is sent to that station while the query is owed. Every seed of both runs is in `docs/channel-sharing-baseline-by-seed-before-query.md` and `docs/channel-sharing-baseline-by-seed-after-query.md`.

| Scenario | Offered | Delivered before / after | Bursts lost to another station before / after | Airtime not decoded before / after (s) | Queries after | Addresses lost before / after | Falls before / after |
|---|---:|---:|---:|---:|---:|---:|---:|
| flutter-20hz-0.5 | 306 | 244 / 244 | 17 / 16 | 20.1 / 20.1 | 3 | 0 / 0 | 0 / 0 |
| flutter-20hz-0.9 | 306 | 249 / 250 | 17 / 17 | 18.9 / 18.5 | 3 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.5 | 306 | 239 / 240 | 14 / 15 | 21.2 / 21.2 | 3 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.9 | 306 | 245 / 248 | 15 / 14 | 21.0 / 19.9 | 3 | 0 / 0 | 0 / 0 |
| flutter-off | 306 | 265 / 262 | 15 / 16 | 12.4 / 13.5 | 4 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.5 | 306 | 248 / 246 | 14 / 15 | 19.3 / 20.0 | 4 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.9 | 306 | 249 / 251 | 16 / 15 | 19.2 / 18.5 | 3 | 0 / 0 | 0 / 0 |
| hidden-impulses | 807 | 540 / 546 | 71 / 76 | 101.2 / 96.1 | 14 | 0 / 0 | 0 / 0 |
| hidden-off | 807 | 724 / 731 | 66 / 60 | 44.0 / 37.9 | 10 | 0 / 0 | 0 / 0 |
| impulses-heavy | 630 | 379 / 372 | 40 / 42 | 272.1 / 236.2 | 25 | 0 / 0 | 9 / 9 |
| impulses-light | 630 | 526 / 520 | 24 / 28 | 29.0 / 30.7 | 7 | 0 / 0 | 0 / 0 |
| impulses-moderate | 630 | 472 / 469 | 31 / 32 | 51.3 / 52.9 | 4 | 0 / 0 | 0 / 0 |
| impulses-off | 630 | 557 / 557 | 30 / 30 | 22.5 / 22.5 | 5 | 0 / 0 | 0 / 0 |
| step-12db | 517 | 446 / 450 | 27 / 26 | 27.7 / 27.7 | 3 | 0 / 0 | 0 / 0 |
| step-off | 517 | 465 / 468 | 15 / 13 | 16.3 / 15.6 | 2 | 0 / 0 | 0 / 0 |
| three-impulses | 624 | 328 / 343 | 99 / 90 | 240.2 / 191.1 | 72 | 3 / 0 | 2 / 0 |
| three-off | 624 | 559 / 556 | 56 / 60 | 36.1 / 29.1 | 13 | 0 / 0 | 0 / 0 |
| **All 17** | **8558** | **6735 / 6753** | **567 / 565** | **972.5 / 871.5** | **178** | **3 / 0** | **11 / 9** |

Over all 17 scenarios the totals are delivered 6735 to 6753 (+0.27 percent), bursts lost to another station 567 to 565 (-0.35 percent), airtime on bursts that were never heard 972.5 to 871.5 seconds (-10.4 percent), addresses lost 3 to 0, and falls to the slowest format 11 to 9. No scenario's delivered total falls by more than 3 percent; the largest fall is `impulses-heavy` 379 to 372 (-1.85 percent). `three-impulses` gains the most, 328 to 343 (+4.57 percent), and its addresses lost fall from 3 to 0 and its falls from 2 to 0. The airtime on bursts that were never heard falls most where the impulses are heaviest: `impulses-heavy` 272.1 to 236.2 seconds (-13.2 percent), `three-impulses` 240.2 to 191.1 (-20.4 percent), `hidden-impulses` 101.2 to 96.1 (-5.0 percent).

The query holds traffic while it is owed, and in its first version two stations that fell silent together asked at the same sample: every query collided and both queues stalled for the rest of the run. On seed 8 that took `impulses-off` from 63 delivered to 5 and `impulses-light` from 55 to 5, with 67 datagrams still queued at the end of the former. The spread separates the retries: on the same seed `impulses-off` delivers 63 with 3 queries and `impulses-light` 55 with 4, and neither queue is left full. `impulses-heavy` seed 8 still falls from 46 to 32 delivered, the one large per-seed movement left; its scenario total is 379 to 372, and the loss is on the air, not in the queue (nothing dropped or queued at the end). Its after run sends 54 bursts and 39.3 seconds of airtime against 65 bursts and 136.1 seconds before, and spends 14.7 seconds on bursts that were never heard against 46.9: under heavy impulses the query holds datagrams back and spends far less airtime, so fewer of them get a chance to be heard. Recorded, not tuned.

The brief's stop thresholds are per scenario, and no scenario's delivered total crosses them. The addresses lost and the falls to the slowest format both fall overall (3 to 0 and 11 to 9), which is the intended effect of replacing the three-silences rule. The other query tests are by construction on the simulator: a path that is cut and stays cut (queries only, datagrams wait and expire), a burst lost to an impulse (one query, answered, the same rate), a path cut and restored (found again at the first answered query), two stations that query at once (the spread separates them and the queues move), and an older peer that ignores the bit (it reads the query as a report, answers nothing, and the sender asks again).

## The measured channel in the simulator (#914)

1 December 2026. The evidence above is from a real channel; the 17 scenarios are of a simulated one. **None of the 17 was changed**: their traffic, paths and impairments are as they were, so every table above still stands. What was missing was outside traffic. The 17 scenarios are a quiet channel shared only by the stations in the scenario, which is the right control for the access and rate rules and the wrong model of a channel that is 13 percent held by a hundred other senders.

### Where the assumptions and the measurements disagree

| | Measured, 144.800 | Simulated control (two stations) | What it means |
|---|---:|---:|---|
| Channel held | 13.3% by others | 8.6% by the two stations | The control has nothing else on it. A pair sharing 144.800 adds its own 9% to the 13.3%, so the channel would be held about a fifth of the time. |
| Bursts an hour | 344 | 684 | The measured channel has half the bursts, each three times as long. |
| Burst length, mean | 1.39 s | 0.45 s | A 100-byte datagram against one or two whole AX.25 frames plus the transmitter's key-up. |
| Gap between bursts, median | 3.45 s | 2.8 s by the draw (mean 4 s), one burst every 5.3 s as it goes on the air | Closer, but the shapes differ below. |
| Gaps under 0.5 s | 22% | about 12% of the draws | The control's datagrams are drawn independently; the measured channel's are bunched. |
| Bursts that ran together | 35% joined | 30 of 547 bursts lost to another station (5.5%) | Not like for like: `joined%` counts a property of the burst heard (two frames or a level step), while the simulator counts our bursts lost to another. Most measured run-together is one sender's own frames. |
| Senders | 114 callsigns in 89 h | 2 | APRS is many one-shot senders; the scenarios are a conversation. |

So the simulator's two loudest assumptions are about the traffic it does not have: no outside senders at all, and its own bursts are short. The first is corrected here. The second is what the control's traffic is (100-byte datagrams at the pair's rate) and is left alone: changing it would move every figure in this document, and the measured channel's burst length belongs to the outside traffic, which the new scenario carries.

### What was added

An impairment, `ForeignTrafficModel`, and three scenarios in a `busy` group:

- **The impairment.** Carriers from outside the scenario at a receiver: 1200-baud Bell 202 AFSK (1200 Hz mark, 2200 Hz space), the sound a 2 m packet channel makes, in bursts whose lengths are exponential with the measured mean of 1.39 s above the report's 0.15 s floor (so median 1.01 s and p90 3.00 s against 2.92 measured), and whose gaps are drawn from the measured histogram of 29,531 gaps (325 bursts an hour, against the 344 measured: the gaps that cross an hour boundary are in neither the histogram nor the mean). Each receiver has its own stream, since two stations in different places need not hear the same outside stations. The carrier is at 0 dB against the reference burst, 48 dB above the control's path: the report has no levels, and it counts only carriers that quiet its receiver's hiss, so the outside stations are strong. The carrier goes through the simulator's capture model like any other signal; being AFSK, it is not this modem's own signal and does not decode as one.
- **`busy-144800`.** The control's two stations, path and traffic, with the outside carriers at both receivers.
- **`busy-off-carrier`.** The same control with the host's carrier indication on, as pdn-soundmodem's audio carrier sense gives it, with 100 ms notice.
- **`busy-144800-carrier`.** Both together: the measured channel, heard by a station with a carrier indication.

### What they show

Seeds 1 to 8. The group is a two by two: the host's carrier indication off and on, and the measured outside traffic off and on. Datagrams delivered of 630:

| | No outside traffic | The measured 144.800 traffic | What the outside traffic costs |
|---|---:|---:|---:|
| Detector only | 557 (88.4%) | 473 (75.1%) | 84 (13.3 points) |
| Host carrier indication | 573 (91.0%) | 470 (74.6%) | 103 (16.3 points) |

And the detail, the same measurement as the tables above:

| Scenario | Offered | Delivered | Bytes a second | Own airtime | Bursts | Not decoded | of which another station's | of those, an outside carrier | Silences |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `impulses-off` (the control) | 630 | 557 (88.4%) | 19.3 | 8.55% | 547 | 64 | 30 | 0 | 5 |
| `busy-144800` | 630 | 473 (75.1%) | 16.4 | 9.20% | 539 | 134 | 102 | 84 | 26 |
| `busy-off-carrier` | 630 | 573 (91.0%) | 19.9 | 8.67% | 562 | 53 | 20 | 0 | 3 |
| `busy-144800-carrier` | 630 | 470 (74.6%) | 16.3 | 12.40% | 529 | 137 | 107 | 94 | 32 |

Every seed is in `docs/channel-sharing-busy-by-seed.md`.

Without a carrier indication the outside channel costs 84 of the 630 datagrams, 13.3 points of delivery. In the same runs 84 of the 539 bursts (15.6%) ran into an outside carrier, and every one of those bursts failed. The path-too-weak losses do not move (31 in the control and in the busy run), so the whole difference is contention. This is the design's "a carrier the modem cannot decode is invisible without a carrier indication from the radio" measured, and the 15.6 percent is its size: the station's own detector found some of the outside carriers and keyed into the rest.

With the host's carrier indication the outside channel costs **more**, not less: 103 datagrams against 84. The indication is worth 16 datagrams when nobody else is on the channel (573 against 557), so on this channel it gives its gain away again, and the two busy totals, 470 and 473, are within seed noise of each other. The detail table shows the mechanism in the airtime: the carrier-and-outside run's mean burst is 0.68 s against 0.49, its own airtime 12.4% against 9.2, and 44% of its airtime is at the slowest format against 20% (the pooled 12.4% is pulled up by seed 6's 35.4%; the other seven seeds are 7.8 to 10.4%). One seed carries much of that: on seed 6 the link never rose above first contact, spent 113.5 s of the 360 at the slowest format (bursts of up to 9 s), 79.5 s of its airtime on bursts that were never heard, held the channel 35.4% of the time itself, and delivered 48 of 76 with 26 of 62 bursts lost. No fall is counted there, because it never got above first contact to fall from.

That is the circle #914 describes, made rather than assumed: a station that hears the channel waits for it, its reports are late, the rate stays down, its bursts are long, and the outside traffic hits them more. The first-contact burst is the worst of it: on this channel a burst of 4 to 9 s meets an outside carrier two times in five to three times in five. The indication also narrows the ordinary wait to 0.8 to 1.1 s, and about a tenth of the measured gaps end between 0.8 and 1.6 s, so a station that has just heard the channel clear keys into the next burst as it starts. A carrier that begins after the station has keyed cannot be avoided by any indication; that part is the hit rule's work, and the hit rule is not built. The design's two answers, a wait that widens with how busy the channel is seen to be (#910) and bursts that shorten under hits, are not built either, and seed 6 is the case for both.

The channel in the new scenario is held about a fifth of the time, 12.5% by the outside traffic by construction and 9.2% (detector) or 12.4% (indication) by our two stations: the measured channel plus a pair like the control's. The outside bursts are the measured lengths and gaps; our own are the control's. That is the measured channel as near as a measured histogram, a mean burst length and one level can make it.

### What is still not modelled

- **Levels.** The report has none, so every outside carrier is at one strong level. On a real channel the stations near the listening point are strong and the distant ones weak, and the weak ones would be heard by the detector less often.
- **One pattern for every receiver.** Each receiver's outside stream is drawn from the same distributions but is otherwise independent: the two ends do not share one set of senders, and there is no hidden-station arrangement behind it.
- **No quieting.** An FM receiver's noise falls while a carrier is present; the simulator's path noise does not, so the outside carrier is heard only as audio, not as a quieter receiver. The open-receiver model exists but is not used by these scenarios.
- **Only one kind of outside carrier.** All of it is Bell 202 AFSK. Voice, other data modes and the 18% of measured carriers with no packet tone are not modelled; the station's detector sees AFSK only.
- **One average day part.** The measured 10.3% to 18.5% by hour is represented by a single 12.5% pattern (the report's 13.3 less the gaps that cross an hour boundary). The busiest hour is not a separate case.

None of this changes the station: the item was docs and simulator only, and the library's version is unchanged. The new scenarios are part of the gated tier and are run with the rest of it.
## After the classification (#976)

1 December 2026. The same 20 scenarios over seeds 1 to 8, before (0.3.15, main `b7f6b91` without this change) and after (0.4.0 on `b7f6b91` with it), both on the same machine. The 17 baseline scenarios are as before; the three measured-channel scenarios are #51's busy group. A failed burst is now put in one row of the design's table from its per-symbol miss: weaker path, flutter, isolated symbols, sudden, a hit at the start, or too ambitious. The weaker path and too ambitious rows move the estimate and the margin; a hit leaves both alone and the report carries the "not held" bit; the flutter row widens the margin by the flutter term. Every seed of both runs is in `docs/channel-sharing-baseline-by-seed-before-classification.md` and `docs/channel-sharing-baseline-by-seed-after-classification.md`.

| Scenario | Offered | Delivered before / after | Fast airtime % before / after | Bursts lost to another station before / after | Airtime not decoded before / after | Falls before / after | Addresses lost before / after |
|---|---:|---:|---:|---:|---:|---:|---:|
| busy-144800 | 630 | 473 / 467 | 79 / 78 | 102 / 95 | 59.4 / 60.6 | 0 / 0 | 0 / 0 |
| busy-144800-carrier | 630 | 466 / 465 | 64 / 64 | 110 / 99 | 95.8 / 95.5 | 0 / 0 | 0 / 0 |
| busy-off-carrier | 630 | 573 / 552 | 85 / 85 | 20 / 17 | 18.7 / 26.1 | 0 / 0 | 0 / 0 |
| flutter-20hz-0.5 | 306 | 244 / 259 | 50 / 49 | 16 / 14 | 20.1 / 15.4 | 0 / 0 | 0 / 0 |
| flutter-20hz-0.9 | 306 | 250 / 265 | 48 / 45 | 17 / 13 | 18.5 / 13.3 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.5 | 306 | 234 / 236 | 55 / 55 | 15 / 14 | 22.4 / 21.3 | 0 / 0 | 0 / 0 |
| flutter-3hz-0.9 | 306 | 246 / 261 | 57 / 53 | 16 / 10 | 20.5 / 15.7 | 0 / 0 | 0 / 0 |
| flutter-off | 306 | 262 / 264 | 72 / 71 | 16 / 16 | 13.5 / 13.4 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.5 | 306 | 246 / 257 | 53 / 50 | 16 / 10 | 19.9 / 15.4 | 0 / 0 | 0 / 0 |
| flutter-sweep-0.9 | 306 | 249 / 261 | 48 / 45 | 15 / 10 | 19.3 / 15.4 | 0 / 0 | 0 / 0 |
| hidden-impulses | 807 | 539 / 565 | 49 / 15 | 82 / 115 | 97.6 / 213.2 | 0 / 12 | 0 / 0 |
| hidden-off | 807 | 731 / 731 | 74 / 74 | 60 / 60 | 37.9 / 37.9 | 0 / 0 | 0 / 0 |
| impulses-heavy | 630 | 369 / 343 | 1 / 0 | 55 / 60 | 252.4 / 251.4 | 7 / 3 | 0 / 0 |
| impulses-light | 630 | 520 / 533 | 71 / 70 | 28 / 29 | 30.7 / 29.4 | 0 / 0 | 0 / 0 |
| impulses-moderate | 630 | 471 / 488 | 38 / 32 | 32 / 25 | 52.2 / 49.9 | 0 / 0 | 0 / 0 |
| impulses-off | 630 | 557 / 553 | 84 / 84 | 30 / 15 | 22.5 / 24.3 | 0 / 0 | 0 / 0 |
| step-12db | 517 | 450 / 449 | 39 / 36 | 26 / 31 | 27.7 / 27.7 | 0 / 0 | 0 / 0 |
| step-off | 517 | 468 / 462 | 81 / 81 | 13 / 18 | 15.6 / 16.3 | 0 / 0 | 0 / 0 |
| three-impulses | 624 | 345 / 372 | 25 / 13 | 89 / 91 | 184.7 / 238.7 | 0 / 12 | 0 / 0 |
| three-off | 624 | 556 / 556 | 71 / 71 | 60 / 60 | 29.1 / 29.1 | 0 / 0 | 0 / 0 |
| **All 20** | **10448** | **8249 / 8339** | **49 / 41** | **818 / 802** | **1058.5 / 1210.0** | **7 / 27** | **0 / 0** |

Over all 20 scenarios the 10448 offered datagrams delivered 8249 before and 8339 after, a rise of 90 (1.1 percent); the fast-format share of airtime fell from 49 to 41 percent; the airtime on bursts not decoded rose from 1058.5 to 1210.0 seconds; the falls to the slowest format rose from 7 to 27; no addresses were lost on either side. The 17 baseline scenarios alone delivered 6737 to 6855 (1.8 percent), with the fast share 44 to 36 percent and the airtime 884.6 to 1027.8 seconds. The three measured-channel scenarios delivered 1512 to 1484 (1.9 percent) with the fast share unchanged at 75 percent: the measured channel itself is held (473 to 467 and 466 to 465), and the carrier-indication control fell 573 to 552 (3.7 percent).

### The truth against the verdict

Every failed burst in the after runs has a ground truth cause from the simulator and, where the receiver's verdict was applied, a row from the classification. The table counts them over the 160 after runs. "Not heard" is a burst whose header did not reach a verdict; "decoded" is a burst the receiver's own row called decoded, which a failed burst should not be.

| Ground truth | not heard | decoded | weaker path | flutter | isolated symbols | sudden | hit at start | too ambitious | Total |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| path too weak for the format | 34 | 0 | 67 | 0 | 0 | 0 | 94 | 117 | 312 |
| another station's burst | 628 | 0 | 39 | 13 | 1 | 12 | 79 | 30 | 802 |
| a fade | 10 | 0 | 82 | 4 | 0 | 0 | 30 | 22 | 148 |
| an impulse | 121 | 0 | 154 | 105 | 16 | 37 | 58 | 38 | 529 |
| none of these | 25 | 0 | 0 | 1 | 0 | 0 | 3 | 1 | 30 |
| **Total** | **818** | **0** | **342** | **123** | **17** | **49** | **264** | **208** | **1821** |

Of the 1821 failed bursts, 818 were not heard and 1003 were classified (55.1 percent). Under the mapping used here, a path-too-weak burst is consistent with a weaker-path row, another station's burst or an impulse with isolated symbols, sudden or hit at start, and a fade with flutter; "none of these" has no expected row and is left out. On that mapping 274 of 1791 (15.3 percent) were consistent with the truth. The reorder moved the impulse row: 154 of the 529 impulses are still called a weaker path (29 percent, against 38 percent before the reorder), and 111 are a hit row. The path-too-weak row is the poorest: only 67 of the 278 classified are called a weaker path, 94 are a hit at the start and 117 too ambitious, because the opening is not 2 dB down even when the path is too weak for the format. A fade is still mostly a weaker path (82 of 148) and only 4 are flutter. Another station's burst is mostly not heard (628 of 802); of the 174 heard, 92 are a hit row, 79 of them at the start. The thresholds are still first cuts.

### What the comparison shows

The claims the brief asked to test. Under impulses the group delivered 1917 before and 1917 after: light 520 to 533 and moderate 471 to 488 gained, heavy 369 to 343 lost 7 percent. The group's fast share held (28 to 29 percent), its airtime on lost bursts fell slightly (357.8 to 355.0 seconds), and its falls fell from 7 to 3. So the impulse claim is now met at the group level, but the heavy scenario is a real regression. The steady 12 dB step is held: 450 delivered before and 449 after, 39 to 36 percent fast, the same 27.7 seconds on lost bursts, and no falls. The fluttering path is held and improved: all six flutter scenarios delivered more (1731 to 1803 over the group), the fast share moved 55 to 53 percent, the airtime on lost bursts fell from 134.2 to 109.9 seconds, and there were no falls.

The costs are in the shared channel and the control. The three-station and hidden-station scenarios delivered more (901 to 928 and 1270 to 1296) but their fast share fell (42 to 28 and 61 to 31 percent) and their airtime on lost bursts rose (213.8 to 267.8 and 135.5 to 251.1 seconds), with 12 falls each. The `busy-off-carrier` control, a quiet channel with the host's carrier indication on, fell from 573 to 552 delivered (3.7 percent) and spent 18.7 to 26.1 seconds on lost bursts; that is the clearest regression. The heavy impulse scenario lost 26 datagrams (7 percent). The fall count rose from 7 to 27, all in the shared-channel scenarios.

The truth table shows where the classification still fails. The reorder did what it was asked to do for impulses: 154 of the 529 impulse-caused failures are still called a weaker path (29 percent, against 38 percent before the reorder), and 111 are a hit row. But the overall consistency is 15.3 percent, below the first cut's 17.2 percent, because the path-too-weak row is worse: only 67 of the 278 classified are a weaker path, 94 are a hit at the start and 117 too ambitious. A fade is still mostly a weaker path (82 of 148) and only 4 are flutter. The hit-at-start test is too loose on a real weak path, and the median-carrier test does not separate it from a hit.

The thresholds are still first cuts. The next change should tighten the hit-at-start test and add the same-direction-over-more-than-one-burst test for a weaker path, and should look at the busy control's 3.7 percent.

The "not held" bit is a failed report's header bit 1. The receiver sets it when the failure is a hit and the estimate, margin and cap were left alone. The sender reads it and records it, but the format choice does not depend on it: a hit's report recommends the same format the receiver would have recommended anyway. An older receiver ignores the bit and holds the failure as it did before. The public API additions are `LinkReport.NotHeld`, `BurstHeader.Report`'s `notHeld` argument and `HeardReport`'s `notHeld` argument; the new figures are `LinkNeighbour.SteadinessDb`, `HitRate` and `ReportNotHeld`. The version is 0.4.0.
