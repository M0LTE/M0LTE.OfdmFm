# Unlike radios: what the simulator says

The modem has only run between two identical wide-band radios. The trial's radios are not identical: their audio is narrower and less flat, and each end is different. This page records what the simulator does when one end is unlike the other, before anything is tried on the air. It answers packet-net/pdn-soundmodem#885 and is the evidence #886 (a receiver learns which carriers it cannot hear) and #887 (a station declares the widest band it may transmit) will be designed from.

Nothing in the library was changed for these figures: they are what the rules did before the band fitting of 0.3.12, and they are the *before* side of [`band-fitting.md`](band-fitting.md).

## What the channel can now do

`SimChannel` in the test project already gave each station a receive gain, a key-up that removes the start of a transmission, a spell of deafness after transmitting, and a fourth-order Butterworth low-pass on each of its receiver and transmitter. Two things were missing and are added, each off by default and on the sample clock:

- a fourth-order Butterworth high-pass on each of the receiver and the transmitter (`ReceiveHighPassHz`, `TransmitHighPassHz`);
- a measured response, `AudioCurve`, for a radio whose passband was swept on the bench rather than guessed as a corner. Points are in Hz and dB, joined straight in log frequency; the filter is a 1025-tap minimum-phase FIR designed from them (129 taps and linear phase until 23 December 2026), applied to the whole of a transmission (each direction of the path) and, at a receiver, to the audio it is given, block by block with its state carried, so the output does not depend on how the audio was cut up.

The receive chain is high-pass, then low-pass, then the measured curve, then the gain. `SimChannelTests` checks each filter's response at its points and checks that the receiver's and the transmitter's settings really shape the audio that reaches the other station. The narrow channel swept on the bench is 3 dB down at 3.9 kHz and 20 dB down at 6.3 kHz, still flat below 3 kHz; that is the curve used below.

**Since 23 December 2026 (M0LTE.OfdmFm#151, #153).** The curve filter holds its level at 1 kHz rather than at zero frequency (Reading's curve was about 30 dB low), and a transmit filter's delay and ringing are radiated rather than cut off the end of each burst. Two more things can be set, both off by default:

- band-limited receive audio (`bandLimitedReceiveAudio` on the rig): a fourth-order low-pass at 8 kHz on each receiver, because the simulator's noise otherwise rises to 24 kHz, which no radio's audio does;
- a sound card noise floor (`SoundCardFloorDbBelowFullScale`), white noise added after the receive filters and gain. Without it a filter at the receiver lowers signal and noise together and, on a strong path, a gentle one costs nothing (a steep edge costs its ringing either way). The figure used is 72 dB below full scale, 65 dB under a full-drive burst as it arrives; it is an assumption, not a measurement. The unlike cases with a filtered receiver set it.

The levels on this page are signal to noise ratios only. They are not physical levels: at a low one the simulator's noise is above full scale before filtering, which real FM hiss never is.

## How the cases were run

Each case is two stations in one process on one sample clock, with the host's addresses already located on both sides (this measures the radios, not address discovery). Station 1 offers one 30 byte datagram to station 2 every 6 s from 6 s (6, 12, 18 ...); station 2 offers one to station 1 every 6 s from 9 s (9, 15, 21 ...). That is 39 datagrams each way over four minutes of simulated time, then forty seconds to drain what is left. Reports go back when the rules ask for one, as on the bench, and ordinary traffic waits for the channel with the usual 0.8 s and a drawn slot.

Every case ran over the same eight seeds (1 to 8). A direction's rate **settled** when the final run of bursts, eight or more, all went at one format; it **stayed settled** when none of those bursts was lost. Where the final run is shorter than eight, or the formats are still moving, the table says `never` and gives the range of rates over the last twenty bursts. `before settling` counts the bursts lost before that final run began, and for a direction that never settles it is every loss.

`heard` is the clock at which the far station first delivered a datagram, in seconds; `-1.00` means it never heard anything from that station. The estimates are the receiving station's own measurement of the path from the sender, at 2 kHz and 6.3 kHz, in dB; `0/0` means it never measured that station at all.

The path itself is the control: two wide radios on the same eight seeds carry all 39 datagrams each way, lose none, and settle at 70.4 kbit/s (format 31) from the second data burst onwards. That is what the path could carry, so every lower figure below is the cost of the radio at the end named.

## A receiver that passes nothing above 3 kHz, at one end

The wide end keeps sending at 33.5 to 54.9 kbit/s, in formats whose carriers run to 6.5 or 8 kHz, and the narrow receiver loses 5 to 7 bursts of 39 (13 to 18 percent), spread through the whole four minutes rather than only at first contact. The rate never settles: the last twenty bursts move between 37.9 and 50.2 kbit/s, cycling down after a failure and back up after the next report. The other direction is untouched: 39 of 39, settled at 70.4 kbit/s on every seed.

The narrow station does measure the roll-off: its estimate is 41 or 42 dB at 2 kHz and 17 dB at 6.3 kHz. It knows. What it cannot do is say so: its recommendation is a rate, 48.5 kbit/s, and there is a format of that rate in the 8 kHz band, so the sender uses it and fails again. The trace at seed 1:

```
   30.41  Heard S1 but could not decode it
   30.41  Told S1 its burst was not decoded: it can send at 48.5 kbit/s
   36.00  Chose 48.5 kbit/s for S2 [format 28]: report said 48.5 kbit/s, 2.65 s ago
   ...
   75.00  Told S1 it can send at 44.4 kbit/s
   78.00  Chose 44.4 kbit/s for S2 [format 61]: report said 44.4 kbit/s, 2.65 s ago
```

Format 61 is in the 6.5 kHz band. The failed burst teaches the receiver about the carriers it could hear and, by the rule in #886, most of the rest is thrown away: the known carriers did not read more than 2 dB worse, so the news about the top of the band does not reach the estimate. The link works, and it pays for the same discovery over and over.


## A receiver that passes nothing above 3 kHz, at both ends

Both directions now lose bursts, 5 to 7 of 39 each, and neither rate settles. The last twenty bursts run between 29.9 and 50.2 kbit/s. Each receiver measures the other at 15 to 17 dB down at 6.3 kHz against 38 to 42 dB at 2 kHz, and each keeps recommending formats above its own cut.

Two narrow receivers are not much worse than one in this traffic: the losses do not add, because each direction is limited by the receiver at its far end rather than by the channel. The one difference from the single-ended case is that the wide reference is gone from both ends, so both rates wander over a slightly lower range. The trace is the single-ended one at both ends: `S1 27.48 Heard S2 but could not decode it`, `S1 27.48 Told S2 its burst was not decoded: it can send at 48.5 kbit/s`, and the same two lines from S2 towards S1 at 30.41.


## The narrow channel as it was swept on the bench

The gentler, measured curve costs less than the hard 3 kHz corner: 2 bursts of 39 are lost (37 delivered) against 5 to 7, and the rate moves between 48.5 and 54.9 kbit/s in the last twenty bursts. It still never settles, for the same reason. The receiver's estimate falls to 22 dB at 6.3 kHz against 39 dB at 2 kHz, and the recommendation is still 54.9 kbit/s, carried by a format in the 8 kHz band.

This is the case closest to the trial's radio, and it is the one to quote for the cost: about one burst in twenty, permanently, with the rate hunting between the top two formats. At seed 1 the second failure is at 174.86 s, well over half way through the four minutes: `Heard S1 but could not decode it` then `Told S1 its burst was not decoded: it can send at 48.5 kbit/s`, which is the rate it had already climbed back to. The curve is reproduced by 129 taps, so treat the exact decibels at 6.3 kHz as within about a decibel.


## A station whose first 150 ms of every transmission is lost

This still costs the first bursts, but it no longer silences the affected end. Its rate falls after three unanswered bursts to the slowest format, 0.25 kbit/s (format 192); that opening survives the 150 ms, so the next burst is found and decoded, and the station then settles at 5.1 kbit/s (format 146). From then on 34 to 36 of the 39 datagrams arrive on every seed. The other direction is unharmed but for at most one burst: 38 or 39 of 39, at 70.4 kbit/s.

The figures differ from those recorded for packet-net/pdn-soundmodem#978 because of the answer-first rule of #972. After three silences the station falls to first contact; the station it is answering has just sent a burst, so it now keys that first-contact answer in the first slot instead of waiting its ordinary draw. Before #972 it waited, and by the time it keyed it had processed the other station's report recommending 54.9 kbit/s, chosen that instead, and lost the burst again. The trace at seed 1, from the key-up end:

```
   25.08  No answer from S1 (3 of 3): back to the slowest rate
   27.90  Going straight on to S1 after its datagram: no random wait
   27.90  Chose 0.25 kbit/s for S1 [format 192]: three silences running, first contact format, asking for a report
   29.99  Heard S2: 1 datagram, signal 16 dB        (at the other station)
   33.80  Chose 5.74 kbit/s for S1 [format 147]: report said 5.74 kbit/s
```

The delivered bursts are each decoded once and none arrives twice, so this is the slower formats really getting through, not a lost assertion. The 150 ms still removes the waveform's 88 ms lead-in and 62 ms of the opening; at the slowest formats enough of the opening remains after that to find the burst, and at the faster ones it does not, which is why the first bursts are still lost.


**Since the lead-in is learned (M0LTE.OfdmFm#123, 18 December 2026).** The key-up end now learns a longer lead-in for its neighbour (docs/adaptation-protocol.md, "The Lead item and the lead-in"). Its first full-band bursts are still lost; once the neighbour has queried three times running after its answers, the lead-in grows by one symbol, and a step more once it is heard, to 176 ms, and from then on the full band's opening survives and it settles at 70.4 kbit/s (format 31). On seeds 3 and 5 the link never leaves format 146's longer opening and nothing needs learning. Over seeds 1 to 8 the key-up end delivers 265 of 312 and the other end 312; with the receive cut at the same end, 262 and 306. Main before this delivered 113 and 273, and 83 and 268, because #976's flutter term had moved the recommendation from format 146's longer opening to format 111's short one, whose bursts were never read. With a carrier indication at both ends the receivers measure the lead and send it back: the key-up end's lead-in settles at 180 ms and the other end's comes down to 72 ms, and the key-up end delivers 300 of 312.

## A station deaf for 300 ms after it transmits

Nothing. On every seed this is the control: 39 of 39 each way, 70.4 kbit/s settled, no burst lost. Ordinary traffic does not arrive inside the 300 ms, because it waits 0.8 s plus a slot after the channel clears, and a slot is 0.9 s without a carrier indication. The deaf spell would matter where a reply comes in the first slot, a failed report or an expedited answer; this traffic has neither on a good path. It remains an untested fault at this traffic until #891 measures how long a radio really takes to hear again, and nothing should be tuned for it yet.


**Since a cut opening is read for what it is (M0LTE.OfdmFm#133, 24 December 2026).** The far end now works out how much of the opening arrived, measures the path from the training that did, tells the key-up end how much was missing in the Lead item, and until a burst arrives whole recommends only formats whose opening survives the cut (docs/adaptation-protocol.md, "Only what arrived" and "Too short, measured from the opening"). The lead-in goes from 88 to 168 ms in one step after three bursts, and the only bursts lost are those sent before the far end had heard the station at all: over twenty-four seeds the key-up end delivers 905 of 936 where it delivered 767, and every seed ends at 70.4 kbit/s. Format 146 as an end state, which the paragraphs above record, was the fault this cures. With the first 100, 200 or 300 ms lost the figures are 936, 908 and 908 of 936 (they were 912 at 26 kbit/s, 537 and 278), with lead-ins of 120, 220 and 300 ms. The tables are in the pull request for #133.

## The narrow receiver and the lost 150 ms at the same end

The key-up end is heard once its rate has fallen, as above: 34 to 36 of 39 arrive from it, settling at 5.1 kbit/s. The other direction is no longer at first contact: the reports that now come back from the key-up end tell the wide station the path is good, so it raises its rate and the narrow receiver loses 6 or 7 of the 39 bursts. It never settles, moving between 34.6 and 54.9 kbit/s in the last twenty bursts.

This is worth stating for the two slices that follow: a band limit (#887) at the cut end is no longer hidden by the key-up fault, because the key-up end is heard. The two faults are now independent and both are visible in the same run.


## A transmitter cut above 3 kHz, with a wide receiver

*These figures, like every transmit-filter figure before 23 December 2026, were taken with the simulator cutting the end off each burst (M0LTE.OfdmFm#151), and are too pessimistic. See [`band-fitting.md`, "After the harness fix"](band-fitting.md#after-the-harness-fix-151).*

The cut transmitter is not heard until 27.5 s on every seed: its first formats reach 8, 6.5 and 5 kHz, all above the cut, and it has to fall a long way before anything decodes. It then loses 9 or 10 bursts of 39 and never settles, moving between 27 and 39.2 kbit/s in the last twenty. The wide receiver measures it at 6 to 10 dB at 6.3 kHz against 32 to 36 dB at 2 kHz and recommends 29.9 to 30.6 kbit/s; the transmitter keeps choosing formats in the 5, 6.5 and 8 kHz bands because a recommendation is a rate and that rate exists in all of them. The trace at seed 1:

```
    9.48  Heard S2 but could not decode it
    9.48  Told S2 its burst was not decoded: it can send at 48.5 kbit/s
   16.59  Heard S2 but could not decode it
   16.59  Told S2 its burst was not decoded: it can send at 42.9 kbit/s
```

The failed bursts are reported, and each report recommends a rate the cut cannot carry: 48.5 kbit/s after a burst that did not decode is the same rule as above, the failed burst's figures being discarded because the carriers that were heard did not read worse. The direction that is not cut is perfect, 70.4 kbit/s from the first data burst.

This is the case #887 is for. The receiver cannot express "do not put carriers above 3 kHz"; it can only say "this rate", and the sender has no reason to stay in the 3 kHz band until a station declares the band it may transmit.


## What this says for the next two slices

These are what the figures said before the band fitting; [`band-fitting.md`](band-fitting.md) records what changed.

- **#886 is confirmed, and not only at first contact.** A narrow receiver loses bursts through the whole run, not just the first full band one. It measures the roll-off correctly and still recommends a rate that only exists above its cut, because the recommendation is a number and the band is chosen by the sender. The failed burst's figures are mostly discarded when the carriers it could hear are no worse, which is exactly the rule #886 proposes to change.
- **#887 is needed separately.** *(Partly superseded by 0.3.12: the receiver's learned band stops the 5, 6.5 and 8 kHz formats, and what is left is the opening. See [`band-fitting.md`](band-fitting.md).)* A transmitter whose own audio is cut above 3 kHz keeps choosing 5, 6.5 and 8 kHz formats and loses a quarter of its bursts. Nothing in the protocol makes it prefer the band its own radio passes; a declared widest band would.
- **Key-up loss is all or nothing at this size.** 150 ms is past the lead-in and opening, so the end is never heard, and no amount of adaptation helps. The design's lead-in is 88 ms, so the figure to watch is the one #826 and #842 are already about.
- **300 ms of deafness is invisible in steady traffic.** Do not read this as "it is safe": it is untested where a first slot reply arrives. #891 has the measurement that would give it a real test.

## Receive audio width, at three signal levels

The same traffic with the cut at station 1's transmitter, the sound card floor on, seeds 1 to 8 (23 December 2026). The level is the signal to noise ratio on a carrier at 1 kHz for a full-band burst at full drive. Delivered is out of 312, station 1 to station 2; the rate is the mean of each run's last twenty bursts.

| Transmitter | Level | Band-limited: delivered | rate, kbit/s | Wide: delivered | rate, kbit/s |
|---|---:|---:|---:|---:|---:|
| flat | -8 dB | 299 | 2.0 | 0 | - |
| flat | 5 dB | 291 | 7.5 | 283 | 7.6 |
| flat | 35 dB | 310 | 48.5 | 311 | 48.5 |
| high-pass 300 Hz | -8 dB | 296 | 1.7 | 0 | - |
| high-pass 300 Hz | 5 dB | 273 | 7.2 | 286 | 7.2 |
| high-pass 300 Hz | 35 dB | 278 | 45.4 | 271 | 45.9 |
| Reading curve | -8 dB | 300 | 1.4 | 0 | - |
| Reading curve | 5 dB | 307 | 5.3 | 183 | 5.3 |
| Reading curve | 35 dB | 304 | 14.4 | 303 | 14.4 |

With linear phase the Reading rows are much the same band-limited (301, 309, 304 delivered), and 0, 234 and 302 with wide audio.

With wide audio nothing is heard at all at the weak level; with band-limited audio nearly everything is. The Reading curve at 5 dB with wide audio is a stuck link, 19 to 26 of 39 a seed (1 to 22 before the window fix of #152). The first-contact burst (format 192) decodes; station 2 has measured nothing above 1.5 kHz but recommends a format in the 8 kHz band; through Reading's transmit curve that burst is not even detected, so station 2 counts no failure; and each of station 2's queries repeats the advice, which station 1 takes as fresh and clears its silence. See M0LTE.OfdmFm#139 (the optimistic first estimate) and #166 (rule 4). These are `ReceiveAudio*Tests`.

## A filter at the receiver, against the noise floor

Station 2's receiver filtered, band-limited audio, seeds 1 to 8, at 35 dB (the level as above), with the floor at 65 dB under a full-drive burst. Delivered of 312 and the mean rate.

| Receiver filter | delivered | rate, kbit/s |
|---|---:|---:|
| none | 310 | 48.5 |
| low-pass at 3 kHz, fourth order | 311 | 48.5 |
| Reading receive curve | 292 | 21.7 |
| high-pass at 300 Hz, fourth order | 272 | 45.5 |

At this level the channel's own noise is well above any floor from 50 to 70 dB, so the floor hardly matters; the unlike cases above, at 60 dB, are where it does. This is a lab (`ReceiveFilterFloor*Lab`): it prints figures and asserts none.

## Where the figures come from

The cases are gated tests: `UnlikeRadioReceiverCutTests`, `UnlikeRadioNarrowChannelTests`, `UnlikeRadioKeyUpTests` and `UnlikeRadioDeafnessTests`, each running its cases over seeds 1 to 8 and printing the table above. `SM_MASK_GATE=1` turns them on; each case is about four minutes of simulated traffic and the four classes can run side by side in about three minutes each on a sixteen core machine, under 700 MB each. In one process at four threads the whole gated tier peaked at about 7.2 GB rather than the 5 GB it needed before these cases; a smaller machine wants `-maxThreads 2`, or the four classes one at a time. The channel's own knobs are pinned by `SimChannelTests`, which is not gated.

The channel is an adder with FM-shaped noise: there is no capture effect here, no impulses and no clock offset unless a case sets one, and the measured curve is a filter fitted to a level sweep, its phase assumed. These figures are for comparing radios and rules, not for predicting an absolute throughput on air.

## Results, every seed

The tables below are the tests' own output. `1->2` is station 1 sending to station 2, and `2->1` the other way. Station 2 is the one with the impairment, so `1->2` crosses its receiver and `2->1` its transmitter; the table says which way each loss lies. In a loss column, `32/39 (7, 7)` means 32 of the 39 datagrams delivered, 7 lost, and 7 of those before the final run at one rate began. A rate cell reads `settled 70.4 fmt 31 burst 1 stayed True` when the final run began at burst 1 and none of it was lost, or `never, 37.9 to 50.2` when the rate was still moving through the last twenty bursts.

### control
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.48 | 56/46 | 56/47 |
| 2 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 57/47 | 56/46 |
| 3 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 53/46 | 57/46 |
| 4 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 57/45 | 56/44 |
| 5 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 54/47 | 57/46 |
| 6 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/46 | 55/45 |
| 7 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/47 | 55/45 |
| 8 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/47 | 56/48 |

### deaf 300 ms after transmitting
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.48 | 56/46 | 56/47 |
| 2 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 57/47 | 56/46 |
| 3 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 53/46 | 57/46 |
| 4 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 57/45 | 56/44 |
| 5 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 54/47 | 57/46 |
| 6 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/46 | 55/45 |
| 7 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/47 | 55/45 |
| 8 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 56/47 | 56/48 |

### receive cut at 3 kHz, one end
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 32/39 (7, 7) | never, 37.9-50.2 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.48 | 42/17 | 56/47 |
| 2 | 33/39 (6, 6) | never, 37.9-50.2 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 42/17 | 56/46 |
| 3 | 33/39 (6, 6) | never, 37.9-50.2 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 41/17 | 57/46 |
| 4 | 32/39 (7, 7) | never, 37.9-50.2 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 41/17 | 56/43 |
| 5 | 32/39 (7, 7) | never, 37.9-50.2 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 42/17 | 57/46 |
| 6 | 32/39 (7, 7) | never, 37.9-50.2 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 41/17 | 55/45 |
| 7 | 32/39 (7, 7) | never, 37.9-50.2 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 42/17 | 55/45 |
| 8 | 32/39 (7, 7) | never, 37.9-50.2 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 42/17 | 56/47 |

### receive cut at 3 kHz, both ends
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 32/39 (7, 7) | never, 37.9-48.5 | 8.22 | 34/39 (5, 5) | never, 29.9-50.2 | 9.48 | 42/17 | 39/15 |
| 2 | 32/39 (7, 7) | never, 37.9-48.5 | 9.06 | 34/39 (5, 5) | never, 29.9-50.2 | 10.31 | 41/17 | 41/15 |
| 3 | 33/39 (6, 6) | never, 37.9-48.5 | 8.22 | 32/39 (7, 7) | never, 30.6-48.5 | 9.48 | 39/16 | 39/17 |
| 4 | 33/39 (6, 6) | never, 37.9-48.5 | 8.22 | 32/39 (7, 7) | never, 30.6-48.5 | 10.31 | 40/16 | 38/16 |
| 5 | 32/39 (7, 7) | never, 37.9-48.5 | 8.22 | 34/39 (5, 5) | never, 29.9-50.2 | 10.31 | 42/17 | 40/15 |
| 6 | 33/39 (6, 6) | never, 37.9-48.5 | 8.64 | 32/39 (7, 7) | never, 30.6-48.5 | 9.89 | 40/16 | 39/16 |
| 7 | 33/39 (6, 6) | never, 37.9-48.5 | 9.06 | 32/39 (7, 7) | never, 30.6-48.5 | 10.31 | 39/16 | 39/17 |
| 8 | 32/39 (7, 7) | never, 37.9-48.5 | 8.22 | 34/39 (5, 5) | never, 29.9-50.2 | 10.31 | 42/17 | 40/15 |

### narrow measured curve, one end
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 37/39 (2, 2) | never, 48.5-54.9 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 9.48 | 39/22 | 55/47 |
| 2 | 37/39 (2, 2) | never, 48.5-54.9 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 56/46 |
| 3 | 37/39 (2, 2) | never, 48.5-54.9 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 57/46 |
| 4 | 37/39 (2, 2) | never, 48.5-54.9 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 56/43 |
| 5 | 37/39 (2, 2) | never, 48.5-54.9 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 57/46 |
| 6 | 37/39 (2, 2) | never, 48.5-54.9 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 55/45 |
| 7 | 37/39 (2, 2) | never, 48.5-54.9 | 9.06 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 55/45 |
| 8 | 37/39 (2, 2) | never, 48.5-54.9 | 8.22 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 10.31 | 39/22 | 56/47 |

### first 150 ms lost, one end
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 4 stayed True | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 57/45 | -3/0 |
| 2 | 38/39 (1, 0) | settled 70.4 fmt 31 burst 5 stayed False | 9.89 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.97 | 58/46 | -3/0 |
| 3 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 5 stayed True | 9.89 | 35/39 (4, 4) | settled 5.1 fmt 146 burst 6 stayed True | 37.11 | 53/47 | -3/0 |
| 4 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 4 stayed True | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.15 | 57/44 | -3/0 |
| 5 | 38/39 (1, 0) | settled 70.4 fmt 31 burst 5 stayed False | 9.06 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.13 | 57/48 | -3/0 |
| 6 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 6 stayed True | 9.89 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.97 | 56/46 | -3/0 |
| 7 | 38/39 (1, 1) | settled 70.4 fmt 31 burst 4 stayed True | 9.89 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 59/46 | -3/0 |
| 8 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 4 stayed True | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 57/45 | -3/0 |

### receive cut and first 150 ms lost
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 33/39 (6, 6) | never settled stayed False; last 20 37.9-54.9 | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 40/16 | -3/0 |
| 2 | 32/39 (7, 7) | never settled stayed False; last 20 37.9-54.9 | 9.89 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.97 | 40/16 | -3/0 |
| 3 | 33/39 (6, 6) | never settled stayed False; last 20 34.6-50.2 | 9.89 | 35/39 (4, 4) | settled 5.1 fmt 146 burst 6 stayed True | 37.11 | 40/15 | -3/0 |
| 4 | 33/39 (6, 6) | never settled stayed False; last 20 37.9-54.9 | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.15 | 39/16 | -3/0 |
| 5 | 32/39 (7, 7) | never settled stayed False; last 20 37.9-54.9 | 9.06 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.13 | 39/16 | -3/0 |
| 6 | 33/39 (6, 6) | never settled stayed False; last 20 37.9-54.9 | 9.89 | 34/39 (5, 5) | settled 5.1 fmt 146 burst 7 stayed True | 42.97 | 40/16 | -3/0 |
| 7 | 32/39 (7, 7) | never settled stayed False; last 20 37.9-54.9 | 9.89 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 40/16 | -3/0 |
| 8 | 33/39 (6, 6) | never settled stayed False; last 20 37.9-54.9 | 9.06 | 36/39 (3, 3) | settled 5.1 fmt 146 burst 5 stayed True | 29.99 | 40/16 | -3/0 |

### transmit cut at 3 kHz, far end wide
| seed | 1->2 delivered/lost (before settling) | 1->2 settled rate | heard | 2->1 delivered/lost (before settling) | 2->1 settled rate | heard | 1->2 estimate 2k/6.3k | 2->1 estimate 2k/6.3k |
|---|---|---|---|---|---|---|---|---|
| 1 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 2 stayed True | 8.22 | 29/39 (10, 10) | never, 27.0-39.2 | 27.48 | 55/46 | 32/6 |
| 2 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 2 stayed True | 9.06 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 57/47 | 36/9 |
| 3 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 2 stayed True | 9.06 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 53/46 | 36/10 |
| 4 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 30/39 (9, 9) | never, 29.9-34.6 | 27.48 | 57/44 | 35/7 |
| 5 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 54/47 | 36/8 |
| 6 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 2 stayed True | 9.06 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 56/46 | 36/9 |
| 7 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 2 stayed True | 9.06 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 56/47 | 36/8 |
| 8 | 39/39 (0, 0) | settled 70.4 fmt 31 burst 1 stayed True | 8.22 | 29/39 (10, 10) | never, 29.9-39.2 | 27.48 | 55/47 | 36/9 |

