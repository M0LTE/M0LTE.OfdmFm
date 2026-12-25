# Fitting the formats to the band a path carries

The trial's two radios do not pass the same audio. Reading (FT-450D, data jack) is flat to 2 kHz and then falls 25 dB in 500 Hz to a brick wall at 2.6 kHz, with a low cut near 300 Hz; Winchester (Alinco) slopes down about 6 dB an octave and is 38 dB down at 8 kHz. Until 0.3.12 the modem measured all of that, reported it in its estimate, and then recommended a rate that only a format above the edge could carry. This page records the band fitting that changes it, what it did to the unlike-radio cases of packet-net/pdn-soundmodem#978, and what it did to the trial's own measured curves.

It generalises packet-net/pdn-soundmodem#886. Packet-net/pdn-soundmodem#887 is now built too, as an occupied-bandwidth cap rather than a channel width: see [`occupied-bandwidth.md`](occupied-bandwidth.md). The band here is what a receiver has learned the path carries; the cap is what the operator says the station may radiate.

**24 December 2026: this is how the rule was built and measured on the eight bands of the first format list.** The rule as it is now, on sixteen top edges and four low ones that both let go again, and with a probe at first contact, is in [`adaptation-protocol.md`](adaptation-protocol.md) under "The edges of the path" and "The probe" (M0LTE.OfdmFm#158).

## What is learned

Each direction is learned separately, because each is a different path: A's transmit filter then B's receive filter one way, B's then A's the other. The band narrows on a step confirmed by two measured bursts and may widen by one standard band on proof (see "Narrowing" and "Widening" below); a later burst that decodes cannot undo a step by itself.

The test is a step, not a tilt. The receiver already holds an estimate for every carrier. The top of each standard band is the median of the upper half of that band's carriers in the burst just measured, and the passband level is the median over 0.5 to 2.5 kHz. The band is the widest standard band whose own top is within 14 dB of the passband, provided the band above it was measured, is at least 3 dB below the passband, and falls away from it by at least 6 dB. The standard bands are less than an octave apart, so a receiver's FM noise tilt of about 6 dB an octave steps 2 or 3 dB a band and never qualifies; a filter's corner does. A weak path is low across every band alike, and the level it is judged against is its own, so a weak signal moves the rate and not the band. A burst that does not reach above a band says nothing about it, so a narrow burst never narrows the band; only one that reaches past the edge can.

The shape comes from the burst just measured, not from the running estimate. The estimate mixes decoded payloads with the coarse openings of failed bursts, and a step between the two is not a property of the path. The failed burst's opening still measures the carriers above the band, and those figures now reach the estimate even on carriers never measured before (#886 used to throw them away), so a wide burst that fails at the top is how the receiver first measures where the band ends. It proposes the edge; a second measured burst has to agree before the band moves (see "Narrowing").

Formats wider than the learned band are then left out of the recommendation altogether, however good the level, because no format above the band can be heard. Formats narrower than it are still compared by rate and margin: the band is a ceiling, not a choice. The rate still rises and falls with the signal within the band, and a path 12 dB weaker keeps the same band (both are pinned in `BandLearningTests`).

A low cut is found the same way at the bottom: the lowest carrier measured, if it is 15 dB below the passband, and the first carrier above it within 12 dB, say where the band starts. It is a candidate like the top edge and needs a second burst within 100 Hz, about four carriers. On the trial's curves the 129-tap simulator smears Reading's low cut over the bottom 100 Hz, so this fires rarely there; the unit test uses a clean cut.

## Narrowing

A band narrower than the learned one, or a low edge above the learned one, is a candidate when one measured burst shows it. It is taken only when a second measured burst, at least 2 s later and no more than a minute later, agrees:

- The two bursts must name bands within one standard band of each other, or low edges within 100 Hz (about four carriers). More than one band away is a different edge and starts the evidence again.
- Two seconds is the least separation. One fade or one interferer can straddle two bursts that follow each other closely; a second measurement that soon is not independent evidence. In the simulator's traffic the same station is usually heard every 6 s, so this costs one burst, not a wait.
- A minute is the age. A candidate older than that is stale, because the path has had time to change, so a later burst starts again rather than confirming something from a minute ago.
- A burst that fits the learned band or a wider one contradicts the candidate and drops it. One bad burst between two good ones therefore cannot add up with a second bad one.

The narrower of two agreeing band proposals is taken, and the lower of two agreeing low edges. In both cases that is the direction the station can still correct: a band learned too wide cannot be recovered in the session, because a format at that band says nothing about the carriers above it, while one learned too narrow can widen by one band on proof; the low edge has no widening rule, so one raised too far would last the session, while one left a carrier or two low can still be raised by a later pair. Committing the wider of a pair of measurements, or the higher low edge, is what let a single bad burst (or a burst pair a second apart) take a session's learning before this change (packet-net/pdn-soundmodem#998, suspicion a).

The second burst is not always soon. A receiver that has just measured a cut tells the sender, and the sender backs off to formats whose payload does not reach above the cut, so nothing measures the edge again until a wide burst goes out. On the trial's Reading curve that gap is about 90 s: the first wide burst proposes 2 kHz, the proposal ages out, and the next wide burst measures 3 kHz, which is what the band becomes on some seeds. The eight-seed delivered total moves by less than a percent (see below), and the rule's own 14 dB test calls 3 kHz the widest band on that later burst. The 2 kHz case is pinned directly in `BandLearningTests` with two bursts 10 s apart.

## Widening

A band that has been narrowed can widen by one standard band, so that a radio swapped or reconnected mid-session is found in a few bursts rather than after ten minutes of silence. The rule is the design's section 4:

- The carriers above the learned top, **measured from openings that already reach there**, must come within **8 dB** of the passband on **three decoded bursts running**. A 2 kHz format opens up to 3 kHz and a 4 kHz or wider format opens on the full band, so those openings are the only part of a decoded burst that says anything above its payload.
- A decoded burst whose opening does not reach the next band up says nothing either way: it neither counts nor breaks the run. A failed burst breaks it, because the run is of decoded bursts.
- The band widens by one standard band and the run starts again. A burst that reaches the next band and finds it beyond 8 dB clears the run.
- Narrowing keeps its 14 dB rule with the 3 dB and 6 dB checks, and now needs two measured bursts. Since 8 is well below 14, a path that sits between them is neither widened nor narrowed, so the band cannot chase it; the second-burst guard only makes narrowing slower, never wider.

The passband and the band above are measured the same way the narrowing rule measures them (the median of the upper half of each band's carriers, and the passband from 0.5 to 2.5 kHz), and both are put on the same per-carrier footing: a format's opening uses fewer carriers than its payload, so each opening carrier is individually stronger at the same drive. `ConsiderWidening` in `LinkAdaptation` is the rule; `Station.Receive` passes it the opening's quality, which the payload-only estimate throws away.

The present openings limit how far the rule can climb. A 2 kHz path's opening reaches 3 kHz, but a 3 kHz format's opening also stops at 3 kHz, so a path at 3 kHz has nothing that measures 4 kHz and the rule stops there. That is one band of recovery, not a return to 8 kHz. Going further needs a probe that reaches the whole band: the calibration sounding's multitone of design section 3, or the opening work of #991. Until one of those exists, the rule is what the design asks for and no more.

### The simulator proof

`WideningSwitchTests` (gated, `SM_MASK_GATE=1`) runs two stations with steady traffic both ways for 240 s over seeds 1 to 8. Station 2's receiver starts behind a brick wall just above 2.5 kHz, which the band rule learns as 2 kHz; at 90 s it is replaced by a path level to 2 kHz and 10 dB down at 8 kHz. A second case keeps the wall all run, and a third is two wide radios.

Until the receive window fix (M0LTE.OfdmFm#152) the switched case started behind a fourth-order low-pass at 1.5 kHz, learned as 2 kHz. Such a gentle cut now carries 3 kHz on this path, so there was nothing to widen from. The wall still makes a 2 kHz path, through its ringing. No noise floor is set here: the wall costs the same with and without it.

| Case, 8 seeds | Band before 90 s | Band at the end | Rate before to after | Changes recorded |
|---|---|---|---|---|
| switched, wall to flat | 2000 Hz | 3000 Hz | 14.4 to 25.4 kbit/s | 0 to 8000 Hz at 9 s, 8000 to 2000 Hz at 18 to 25 s, **2000 to 3000 Hz at 102 to 104 s** |
| wall all run | 2000 Hz | 2000 Hz | 14.4 to 16.3 kbit/s | 0 to 8000 Hz at 9 s, 8000 to 2000 Hz at 18 to 25 s |
| wide control | 8000 Hz | 8000 Hz | 70.4 kbit/s, unchanged | 0 to 8000 Hz at 9 s |

Every seed did the same. The early 0 to 8000 is the first burst being measured before any narrow one has taught the band. After the switch the widening comes 12 to 14 s later, once three decoded bursts at the 2 kHz format have shown the 3 kHz opening within reach, and the band stays at 3 kHz for the rest of the run. The wall never widens.

At the time of the widening change the 17-scenario loss baseline (no measured curves, so the learned band stays at 8 kHz throughout) was unchanged: every scenario's delivered and overlapped totals were the same as before, 6855 delivered and 591 lost to another station over the 17, and the wide control still delivered 39/39 each way from the first burst. The unlike-radio cases were unchanged too, except one: a transmitter cut at 3 kHz improved by 6.4 percent in the direction towards the cut, from 202 to 215 delivered of 312 over eight seeds. No case fell. The narrowing guard's current figures against main are in "The narrowing guard's proof" below; the numbers here are the 0.4.2 record.

## The unit proof

`BandLearningTests` (twenty-six tests, no seeds, no time) pins each part of the rule:

| Test | What it pins |
|---|---|
| a steep drop at the top | the Reading shape, in miniature: flat to 2 kHz, dead above 2.6 kHz, proposes the 2 kHz band on one burst and learns it on the second, recommending no wider |
| a clean top keeps its band | flat to 3 kHz and dead above: the 3 kHz band is learned, and its own top is the one that counts |
| a slope is not an edge | 6 dB an octave, with no knee: the band is not narrowed |
| a weak signal is not an edge | flat at 25 dB down: the band and the low edge are unchanged |
| a weaker signal lowers the rate but not the band | the same edge 12 dB weaker: the rate falls, the band stays |
| a narrow burst says nothing about the bands above it | first contact at 1.5 kHz: the band is not learned from it, so a link cannot lock itself to its first burst |
| one bad burst on a good path does not narrow the top | a good burst, one bad one, a good one, a bad one: the band stays at 8 kHz |
| one failed burst on a good path does not narrow the top | the coarse-opening path the suspicion named: a failed burst proposes, and the next good burst drops it |
| a real cut narrows on the second measured burst | the first burst proposes, the second confirms, and the recommendation stops leaving the band |
| two bursts closer than two seconds are not independent | a cut measured half a second later does not confirm; the burst two seconds after the first does |
| a candidate older than a minute is relearned | a burst at 61 s starts again rather than confirming the burst at 0 s |
| two bursts a band apart take the narrower band | 2 kHz then 1.5 kHz agree within one band, and 1.5 kHz is taken because a band learned too wide cannot recover |
| a band once narrowed widens by one after three decoded bursts | a narrow path then a flat one: 2 kHz becomes 3 kHz on the third burst, and only on the third |
| a band above beyond 8 dB does not widen | 10 dB down at 3 kHz leaves the band at 2 kHz |
| an opening that does not reach the next band says nothing | a 1.5 kHz burst between 2 kHz ones neither counts nor breaks the run |
| a failed burst breaks the run | two decoded bursts, one failed, then decoded bursts: the first three do not widen |
| between 8 and 14 dB the band does not flap | a 10 dB step above a 3 kHz band leaves it at 3 kHz over six bursts |
| a payload alone does not widen | the payload never reaches above its format's band, so without the opening the band stays |
| each direction learns its own band | one neighbour narrow and one wide: the bands do not mix |
| a failed wide burst still teaches the top | the #886 change, with the failed burst's figures 3 dB down, on two failed bursts |
| a failed and a decoded burst agree | the usual shape of a cut: the wide burst fails and proposes, the next burst confirms |
| a low cut is found at the bottom | a clean 300 Hz cut proposed once and taken on the second burst; the passband still has a format |
| two low edges within a carrier group take the lower | 350 Hz then 300 Hz agree within 100 Hz, and 300 Hz is taken |
| a widening clears a narrowing candidate | a 1.5 kHz candidate from before a widening is dropped, and needs two fresh bursts after it |
| a narrowing clears the widening run | two decoded openings are not carried through a confirmed narrowing; three after it widen by one |
| one bad burst on a good path does not raise the low edge | a hum under 600 Hz on one burst, then a flat burst, leaves the low edge at 0 |

The vector replay in `LinkAdaptationTests` is unchanged: the prototype's calls, including `twostations_sim`, still give the same reports and estimates, with the one documented exception for the failed burst on unseen carriers. The band rule does not fire on that scenario's path, which is a 12 dB tilt with no step.

## What it did to the unlike-radio cases

*The figures for cases with a filter on this page were taken with faults in the simulator; see [After the harness fix](#after-the-harness-fix-151) for current ones. They are kept as the record of each change.*

The four cases of packet-net/pdn-soundmodem#978 were rerun over seeds 1 to 8 and compared with the same seeds before the change, which are the tables in [`unlike-radios.md`](unlike-radios.md). Delivered is out of 39 each way.

| Case | Before (0.3.11) | After (0.3.12) |
|---|---|---|
| wide control | 39/39 each way, 70.4 from burst 1, none lost | unchanged |
| receive cut at 3 kHz, one end | narrow 32 to 34 of 39, 5 to 7 lost, never settles, 37.9 to 50.2 kbit/s | narrow 39/39, 34.2 (format 127) from burst 3, none lost; wide 39/39 at 70.4 |
| receive cut at 3 kHz, both ends | 32 to 34 of 39 each way, 5 to 7 lost, neither settles | 38/39 and 39/39, one burst lost before settling, both 34.2 from bursts 24 and 1 |
| narrow measured curve, one end | 37/39, 2 lost, never settles, 48.5 to 54.9 | 37/39, 2 lost, never settles, 38.3 to 43.3, band 5 kHz |
| transmitter cut at 3 kHz | 29 to 30 of 39, 9 or 10 lost, first heard at 27.5 s, never settles | 30 or 31 of 39, 8 or 9 lost, first heard at 16.6 to 17.4 s, never settles, band 4 kHz |

The receiver cut is the case the rule is for. Before, the narrow station measured the roll-off and recommended 48.5 kbit/s, which only a format above its cut could carry; the sender had no reason to stay below it, and the last twenty bursts moved between 37.9 and 50.2 kbit/s. Now the band is 3 kHz from the first wide burst that fails, the sender stays in it, and the rate is 34.2 kbit/s from the third burst with nothing lost. With both ends cut, one direction still loses a single burst before it settles; every other seed and direction is clean.

The measured curve, 3 dB down at 3.9 kHz, is capped at 5 kHz and is otherwise as it was: the same two bursts lost and the rate still moving between 38.3 and 43.3 kbit/s. Its 6.5 and 8 kHz formats were the ones carrying the 2 losses before; the cap takes them out of reach but the margin finds no better than the same rate inside 5 kHz.

The transmitter cut is not fixed. Its band is learned (4 kHz), and it is heard at 16.6 to 17.4 s instead of 27.5 s, but it still loses 8 or 9 bursts and does not settle. A transmit filter removes the signal above the cut before the noise is added, so the carriers at the top of the band carry less signal to noise than the same edge from a receiver filter, while the estimate at 2 kHz, and so the margin, looks the same. That is a separate piece of work.

## The trial's measured curves

The trial's two receiver sweeps are cases in the same harness: each curve at one end against a wide radio, and the pair with Reading at one end and Winchester at the other. The transmit paths are not measured, so the pair is run twice, once with the transmitters flat and once with each end's transmit curve the same shape as its receiver curve. Both pairs are in the gated tier; the shaped one is a sensitivity, recorded because the transmit paths will be measured before the 6 m trial.

| Case, 8 seeds | Before, delivered of 624 | After, delivered of 624 |
|---|---|---|
| Reading at one end | 520 | 583 |
| Winchester at one end | 576 | 576 |
| trial pair, flat transmitters | 538 | 543 |
| trial pair, shaped transmitters | 436 | 476 |

Reading is the case the item is for. Its cliff at 2.6 kHz is learned from the first wide bursts that fail above it, and the band is 2 kHz. The direction's deliveries go from 26 or 27 of 39 to 33 or 34, and the rate moves between 12.7 and 14.4 kbit/s inside the 2 kHz band instead of sitting at 15.5 kbit/s in the 8 kHz band. Five or six bursts are still lost: a 2 kHz format opens on the carriers up to 3 kHz, and that opening meets the cliff. The band is right; the opening is not.

Winchester is a slope, not an edge: about 6 dB an octave, with no step of 6 dB across any band boundary once the estimate is smoothed. The band stays at 8 kHz and the margin keeps choosing the rate, which is what it is for. Its delivered count does not move, and the rate still moves with the signal inside the band.

The flat pair is one burst better on the seeds where Reading's 3 kHz opening survives a burst more often, 538 to 543. The shaped pair, where each direction is filtered twice, gains 40: the bands are learned as 2 kHz at both ends, and the wider formats the old code kept choosing were the ones the second filter killed. These are the 0.3.12 figures; the narrowing guard's current comparison against main is in the next section.

## The narrowing guard's proof

The 20-scenario loss baseline (`LossBaselineTests`, seeds 1 to 8) moves by 10 datagrams out of 10448 against main `2ff0ab2`: 8328 delivered and 813 bursts lost to another station on main, 8318 and 813 here. The 17 without the measured-channel cases are 6840 and 6837, with overlap the same. Two scenarios move and the other eighteen are identical: `busy-off-carrier` 558 to 551 (-1.25 percent, the only control that moves) and `impulses-moderate` 487 to 484 (-0.62 percent); neither's overlap changes, and neither falls by 3 percent. The small falls are the guard declining to narrow on one bad burst on a flat path, which costs a burst or two of rate adaptation when the burst was not a bad measurement but a real, brief dip.

The unlike-radio cases over the same seeds, delivered of 624 (both directions):

| Case | Main `2ff0ab2` | This change | Change |
|---|---:|---:|---:|
| Reading receive curve, one end | 586 | 583 | -0.5% |
| Winchester receive curve, one end | 578 | 591 | +2.2% |
| receive cut at 3 kHz, one end | 624 | 624 | 0 |
| receive cut at 3 kHz, both ends | 616 | 616 | 0 |
| narrow measured curve, one end | 608 | 608 | 0 |
| transmit cut at 3 kHz, far end wide | 505 | 564 | +11.7% |
| trial pair, receive curves, flat transmitters | 556 | 544 | -2.2% |
| trial pair, receive and transmit curves | 402 | 410 | +2.0% |

No scenario's eight-seed total falls by more than 3 percent; the worst is the flat trial pair at -2.2 percent, and one of its directions is -7.2 percent while the other gains 3.4 percent. That is the cost of learning Reading's 3 kHz band one burst later: while the band is not yet learned, the other direction cannot read its reports and sends formats the Reading end cannot hear. The other direction catches up after the band is learned.

The transmitter cut gains the most: 193 to 252 delivered in the direction towards the cut (+30.6 percent) and 505 to 564 for the case. The guard waits one confirming burst, so the first datagram is at 27 to 29 s instead of 16 or 17 s, but the band it then learns is 4 or 5 kHz rather than 4 kHz on every seed, and the higher rate more than pays for the wait (14 to 17 lost bursts become 5 to 12). Winchester is the other gain: main's single-burst narrowing to 5 kHz, which its slope did not justify, is declined, the band stays 8 kHz on every seed, and the case goes from 578 to 591.

The widening proof still runs: `WideningSwitchTests` learns the filtered path as 2 kHz at 18 to 20 s (one confirming burst later than before), widens to 3 kHz at 102 to 104 s on every seed with one change and no flap, and the rate goes from 14.4 to 25.4 kbit/s. The brick wall stays at 2 kHz and the wide control at 8 kHz.

## After the harness fix (#151)

23 December 2026. Three faults in the simulator skewed the cases with a filter. The measured-curve filter set its level at zero frequency, so Reading's curve was about 30 dB low across its whole passband. A transmit filter ran in place, so its delay and ringing pushed the end of every burst off the buffer. And the filter had 129 taps, too few for Reading's cliff and most of its ringing. It now has 1025 taps, held to the curve at 1 kHz. A level sweep says nothing about phase; minimum phase is the default, as usual for an analogue filter, with linear phase quoted as a sensitivity. A receiver that filters now also has the sound card's noise after the filter (65 dB under a full-drive burst, an assumption), without which a gentle receive filter costs nothing (a steep edge costs its ringing either way). The modem is unchanged.

Seeds 1 to 8, delivered of 624 both ways, then the mean rate of the last twenty bursts in kbit/s, station 1 to 2 / station 2 to 1. "Before" is the same library, with the receive window of #152, on the old harness.

| Case | Before (main) | After | Linear phase | After, no noise floor |
|---|---|---|---|---|
| transmit cut at 3 kHz, far end wide | 624, 70.4 / 25.4 | 624, 70.4 / 25.4 | 624, 70.4 / 25.4 | 624, 70.4 / 25.4 |
| trial pair, receive and transmit curves | 457, 10.0 / 10.7 | 566, 14.2 / 14.2 | 583, 14.4 / 14.4 | 567, 14.3 / 14.1 |
| trial pair, receive curves, flat transmitters | 616, 70.4 / 25.4 | 600, 68.4 / 14.2 | 596, 61.5 / 14.4 | 600, 70.4 / 14.2 |
| Reading receive curve, one end | 614, 25.4 / 70.4 | 611, 14.4 / 70.4 | 609, 14.4 / 70.4 | 606, 14.4 / 70.4 |
| Winchester receive curve, one end | 624, 70.4 / 70.4 | 623, 65.7 / 70.4 | 600, 56.9 / 70.4 | 624, 70.4 / 70.4 |
| narrow measured curve, one end | 624, 70.4 / 70.4 | 624, 56.9 / 70.4 | 624, 56.9 / 70.4 | 624, 70.4 / 70.4 |
| receive cut at 3 kHz, one end | 624, 70.4 / 70.4 | 624, 43.3 / 70.4 | 624, 43.3 / 70.4 | 624, 70.4 / 70.4 |
| receive cut at 3 kHz, both ends | 624, 70.4 / 70.4 | 624, 43.3 / 43.3 | 624, 43.3 / 43.3 | 624, 70.4 / 70.4 |
| receive cut and first 150 ms lost | 563, 70.4 / 70.4 | 573, 43.3 / 70.4 | 573, 43.3 / 70.4 | 563, 70.4 / 70.4 |
| first 150 ms lost, one end | 571, 70.4 / 70.4 | 571, 70.4 / 70.4 | 571, 70.4 / 70.4 | 571, 70.4 / 70.4 |
| control | 624, 70.4 / 70.4 | 624, 70.4 / 70.4 | 624, 70.4 / 70.4 | 624, 70.4 / 70.4 |

**The figures for gentle receive filters rest on the assumed floor.** The same cases with the floor 10 dB worse and 10 dB better (62 and 82 dB below full scale, against the 72 used), delivered of 624 and the mean rate as above. 72 dB is an assumption, not a measurement.

| Case | Floor 62 dB | Floor 72 dB | Floor 82 dB |
|---|---|---|---|
| trial pair, receive and transmit curves | 568, 14.2 / 14.1 | 566, 14.2 / 14.2 | 565, 14.3 / 14.1 |
| trial pair, receive curves, flat transmitters | 592, 49.0 / 14.4 | 600, 68.4 / 14.2 | 600, 70.4 / 14.2 |
| Reading receive curve, one end | 614, 14.4 / 70.4 | 611, 14.4 / 70.4 | 606, 14.4 / 70.4 |
| Winchester receive curve, one end | 624, 43.8 / 70.4 | 623, 65.7 / 70.4 | 624, 70.4 / 70.4 |
| narrow measured curve, one end | 624, 43.3 / 70.4 | 624, 56.9 / 70.4 | 624, 65.4 / 70.4 |
| receive cut at 3 kHz, one end | 614, 34.2 / 70.4 | 624, 43.3 / 70.4 | 624, 66.0 / 70.4 |
| receive cut at 3 kHz, both ends | 610, 34.2 / 34.2 | 624, 43.3 / 43.3 | 624, 68.7 / 64.8 |
| receive cut and first 150 ms lost | 561, 34.2 / 70.4 | 573, 43.3 / 70.4 | 564, 65.7 / 70.4 |

Reading's steep edge costs the same whatever the floor. The gentle cuts and Winchester's tilt cost what the floor says they cost.

Delivered hides most of it; look at the rates. A receiver that stops at Reading's cliff runs at 14 kbit/s, not 25. A 3 kHz receive cut runs at 43 kbit/s, not 70, on the assumed floor. The shaped pair delivers far more than the old harness allowed (566 against 457), from both the restored tail and the restored transmit level.

## What it does not fix

The opening. A 2 kHz or 4 kHz format opens on the carriers up to 3 kHz; a 5 kHz format opens on the full band. Where the path is cut inside the opening, the header loses the carriers above the cut, and the occasional burst is lost even though the payload's band is fine. That is the four to six left on Reading, the two on the bench curve, and the five to twelve on the transmitter cut. A narrower opening for the 2, 3 and 4 kHz bands would fix all three, and would let the Reading end use 2 kHz rather than 1.5 kHz worth of payload. That is an on-air format change and is not in this pull request.

One part of the leftover is measured separately: a receiver that ramps the first symbols of a burst made a failed burst's opening read low, so one failure could collapse the rate on a sloping path. That is packet-net/pdn-soundmodem#995, fixed in [`opening-attack.md`](opening-attack.md).

## Does this make #887 less needed?

For the payload band, yes. A receiver that has learned the band tells the sender what rate it may use, and the sender's formats are then no wider than the band; the far end does not have to declare its transmit width for the data to fit. What is still missing is the opening, which no rate in the report can constrain. A declared width, or a narrower opening chosen from the learned band, would cover it. The first-contact and identification bursts are already format 192, the 1.5 kHz band at 0.25 kbit/s, so they occupy 0 to 1.5 kHz and about 0.4 s for the opening: as narrow as anything the modem has.

## Where the figures come from

The four #978 cases are `UnlikeRadioReceiverCutTests` and `UnlikeRadioNarrowChannelTests`, seeds 1 to 8, four minutes of simulated traffic each. The trial curves are `UnlikeRadioReadingOneEndTests`, `UnlikeRadioWinchesterOneEndTests`, `UnlikeRadioTrialPairTests` and `UnlikeRadioTrialShapedTests`, the same seeds. `SM_MASK_GATE=1` turns them on; the eight classes run side by side in one process in about eight minutes on the build machine.

The "before" for the trial cases was run on main (`284eacf`) with the same harness and seeds; the "before" for the #978 cases is the per-seed tables in [`unlike-radios.md`](unlike-radios.md), which are 0.3.11. The per-seed after tables are below.

The channel is an adder with FM-shaped noise: no capture, no impulses and no clock offset unless a case sets one, and the measured curves are filters fitted to level sweeps (129 taps in the older tables, 1025 since 23 December 2026), their phase assumed. These figures compare rules, not absolute throughput on air.
## Results, every seed

The #978 cases, after the change (the before per-seed tables are in [`unlike-radios.md`](unlike-radios.md)):

### receive cut at 3 kHz, both ends

| seed | 1->2 delivered/lost | 1->2 settled | 1->2 band | 2->1 delivered/lost | 2->1 settled | 2->1 band |
|---|---|---|---|---|---|---|
| 1 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 2 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 3 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 4 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 5 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 6 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 7 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |
| 8 | 38/39 | 34.2 fmt 127 burst 24 | 4000 | 39/39 | 34.2 fmt 127 burst 1 | 4000 |

### receive cut at 3 kHz, one end

| seed | 1->2 delivered/lost | 1->2 settled | 1->2 band | 2->1 delivered/lost | 2->1 settled | 2->1 band |
|---|---|---|---|---|---|---|
| 1 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 2 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 3 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 4 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 5 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 6 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 7 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 8 | 39/39 | 34.2 fmt 127 burst 3 | 4000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |

### transmit cut at 3 kHz, far end wide

| seed | 1->2 delivered/lost | 1->2 settled | 1->2 band | 2->1 delivered/lost | 2->1 settled | 2->1 band |
|---|---|---|---|---|---|---|
| 1 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 30/39 | never | 4000 |
| 2 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 31/39 | never | 4000 |
| 3 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 31/39 | never | 4000 |
| 4 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 31/39 | never | 4000 |
| 5 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 30/39 | never | 4000 |
| 6 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 31/39 | never | 4000 |
| 7 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 31/39 | never | 4000 |
| 8 | 39/39 | 70.4 fmt 31 burst 1 | 8000 | 30/39 | never | 4000 |

### narrow measured curve, one end

| seed | 1->2 delivered/lost | 1->2 settled | 1->2 band | 2->1 delivered/lost | 2->1 settled | 2->1 band |
|---|---|---|---|---|---|---|
| 1 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 2 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 3 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 4 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 5 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 6 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 7 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |
| 8 | 37/39 | never | 5000 | 39/39 | 70.4 fmt 31 burst 1 | 8000 |

The trial's curves, before and after:

### Reading receive curve, one end

| seed | before 1->2 | before 2->1 | before total | after 1->2 | after 2->1 | after total | after bands |
|---|---|---|---|---|---|---|---|
| 1 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 2 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 3 | 27/39 | 38/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 4 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 5 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 6 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 7 | 26/39 | 39/39 | 65/78 | 34/39 | 39/39 | 73/78 | 2000/8000 |
| 8 | 26/39 | 39/39 | 65/78 | 33/39 | 39/39 | 72/78 | 2000/8000 |

### Winchester receive curve, one end

| seed | before 1->2 | before 2->1 | before total | after 1->2 | after 2->1 | after total | after bands |
|---|---|---|---|---|---|---|---|
| 1 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 2 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 3 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 4 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 5 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 6 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 7 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |
| 8 | 33/39 | 39/39 | 72/78 | 33/39 | 39/39 | 72/78 | 8000/8000 |

### trial pair, receive curves, flat transmitters

| seed | before 1->2 | before 2->1 | before total | after 1->2 | after 2->1 | after total | after bands |
|---|---|---|---|---|---|---|---|
| 1 | 34/39 | 34/39 | 68/78 | 34/39 | 34/39 | 68/78 | 5000/3000 |
| 2 | 34/39 | 34/39 | 68/78 | 35/39 | 34/39 | 69/78 | 8000/3000 |
| 3 | 34/39 | 33/39 | 67/78 | 32/39 | 35/39 | 67/78 | 5000/3000 |
| 4 | 34/39 | 33/39 | 67/78 | 33/39 | 35/39 | 68/78 | 5000/3000 |
| 5 | 33/39 | 34/39 | 67/78 | 33/39 | 35/39 | 68/78 | 5000/3000 |
| 6 | 33/39 | 34/39 | 67/78 | 32/39 | 35/39 | 67/78 | 5000/3000 |
| 7 | 33/39 | 34/39 | 67/78 | 32/39 | 35/39 | 67/78 | 5000/3000 |
| 8 | 34/39 | 33/39 | 67/78 | 35/39 | 34/39 | 69/78 | 8000/3000 |

### trial pair, receive and transmit curves

| seed | before 1->2 | before 2->1 | before total | after 1->2 | after 2->1 | after total | after bands |
|---|---|---|---|---|---|---|---|
| 1 | 27/39 | 27/39 | 54/78 | 31/39 | 28/39 | 59/78 | 2000/2000 |
| 2 | 27/39 | 27/39 | 54/78 | 30/39 | 28/39 | 58/78 | 2000/2000 |
| 3 | 28/39 | 28/39 | 56/78 | 30/39 | 29/39 | 59/78 | 2000/2000 |
| 4 | 27/39 | 29/39 | 56/78 | 31/39 | 31/39 | 62/78 | 2000/2000 |
| 5 | 28/39 | 26/39 | 54/78 | 30/39 | 28/39 | 58/78 | 2000/2000 |
| 6 | 25/39 | 28/39 | 53/78 | 30/39 | 30/39 | 60/78 | 2000/2000 |
| 7 | 27/39 | 27/39 | 54/78 | 29/39 | 31/39 | 60/78 | 2000/2000 |
| 8 | 28/39 | 27/39 | 55/78 | 29/39 | 31/39 | 60/78 | 2000/2000 |

## The transmit side

Pre-emphasis is the only way to flatten a sloping path without changing the receiver, and it is measured in [`tilt.md`](tilt.md): full inversion loses more to peak headroom than it returns, and half inversion gains a rung at full drive but not under the cap. The station's rendering is unchanged.
