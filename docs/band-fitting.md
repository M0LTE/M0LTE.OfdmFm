# Fitting the formats to the band a path carries

The trial's two radios do not pass the same audio. Reading (FT-450D, data jack) is flat to 2 kHz and then falls 25 dB in 500 Hz to a brick wall at 2.6 kHz, with a low cut near 300 Hz; Winchester (Alinco) slopes down about 6 dB an octave and is 38 dB down at 8 kHz. Until 0.3.12 the modem measured all of that, reported it in its estimate, and then recommended a rate that only a format above the edge could carry. This page records the band fitting that changes it, what it did to the unlike-radio cases of packet-net/pdn-soundmodem#978, and what it did to the trial's own measured curves.

It generalises packet-net/pdn-soundmodem#886. Packet-net/pdn-soundmodem#887 is now built too, as an occupied-bandwidth cap rather than a channel width: see [`occupied-bandwidth.md`](occupied-bandwidth.md). The band here is what a receiver has learned the path carries; the cap is what the operator says the station may radiate.

## What is learned

Each direction is learned separately, because each is a different path: A's transmit filter then B's receive filter one way, B's then A's the other. The band narrows on a step and may widen by one standard band on proof (see "Widening" below); a later burst that decodes cannot undo a step by itself.

The test is a step, not a tilt. The receiver already holds an estimate for every carrier. The top of each standard band is the median of the upper half of that band's carriers in the burst just measured, and the passband level is the median over 0.5 to 2.5 kHz. The band is the widest standard band whose own top is within 14 dB of the passband, provided the band above it was measured, is at least 3 dB below the passband, and falls away from it by at least 6 dB. The standard bands are less than an octave apart, so a receiver's FM noise tilt of about 6 dB an octave steps 2 or 3 dB a band and never qualifies; a filter's corner does. A weak path is low across every band alike, and the level it is judged against is its own, so a weak signal moves the rate and not the band. A burst that does not reach above a band says nothing about it, so a narrow burst never narrows the band; only one that reaches past the edge can.

The shape comes from the burst just measured, not from the running estimate. The estimate mixes decoded payloads with the coarse openings of failed bursts, and a step between the two is not a property of the path. The failed burst's opening still measures the carriers above the band, and those figures now reach the estimate even on carriers never measured before (#886 used to throw them away), so a wide burst that fails at the top is how the receiver first learns where the band ends.

Formats wider than the learned band are then left out of the recommendation altogether, however good the level, because no format above the band can be heard. Formats narrower than it are still compared by rate and margin: the band is a ceiling, not a choice. The rate still rises and falls with the signal within the band, and a path 12 dB weaker keeps the same band (both are pinned in `BandLearningTests`).

A low cut is found the same way at the bottom: the lowest carrier measured, if it is 15 dB below the passband, and the first carrier above it within 12 dB, say where the band starts. On the trial's curves the 129-tap simulator smears Reading's low cut over the bottom 100 Hz, so this fires rarely there; the unit test uses a clean cut.

## Widening

A band that has been narrowed can widen by one standard band, so that a radio swapped or reconnected mid-session is found in a few bursts rather than after ten minutes of silence. The rule is the design's section 4:

- The carriers above the learned top, **measured from openings that already reach there**, must come within **8 dB** of the passband on **three decoded bursts running**. A 2 kHz format opens up to 3 kHz and a 4 kHz or wider format opens on the full band, so those openings are the only part of a decoded burst that says anything above its payload.
- A decoded burst whose opening does not reach the next band up says nothing either way: it neither counts nor breaks the run. A failed burst breaks it, because the run is of decoded bursts.
- The band widens by one standard band and the run starts again. A burst that reaches the next band and finds it beyond 8 dB clears the run.
- Narrowing keeps its 14 dB rule with the 3 dB and 6 dB checks. Since 8 is well below 14, a path that sits between them is neither widened nor narrowed, so the band cannot chase it.

The passband and the band above are measured the same way the narrowing rule measures them (the median of the upper half of each band's carriers, and the passband from 0.5 to 2.5 kHz), and both are put on the same per-carrier footing: a format's opening uses fewer carriers than its payload, so each opening carrier is individually stronger at the same drive. `ConsiderWidening` in `LinkAdaptation` is the rule; `Station.Receive` passes it the opening's quality, which the payload-only estimate throws away.

The present openings limit how far the rule can climb. A 2 kHz path's opening reaches 3 kHz, but a 3 kHz format's opening also stops at 3 kHz, so a path at 3 kHz has nothing that measures 4 kHz and the rule stops there. That is one band of recovery, not a return to 8 kHz. Going further needs a probe that reaches the whole band: the calibration sounding's multitone of design section 3, or the opening work of #991. Until one of those exists, the rule is what the design asks for and no more.

### The simulator proof

`WideningSwitchTests` (gated, `SM_MASK_GATE=1`) runs two stations with steady traffic both ways for 240 s over seeds 1 to 8. Station 2's receiver starts behind a fourth-order low-pass at 1.5 kHz, which the band rule learns as 2 kHz; at 90 s it is replaced by a path level to 2 kHz and 10 dB down at 8 kHz. A second case keeps a brick wall just above 2.5 kHz all run, and a third is two wide radios.

| Case, 8 seeds | Band before 90 s | Band at the end | Rate before to after | Changes recorded |
|---|---|---|---|---|
| switched, filtered to flat | 2000 Hz | 3000 Hz | 14.4 to 25.4 kbit/s | 0 to 8000 Hz at 9 s, 8000 to 2000 Hz at 12 s, **2000 to 3000 Hz at 102 or 103 s** |
| brick wall at 2.6 kHz | 2000 Hz | 2000 Hz | 16.3 kbit/s, unchanged | 0 to 8000 Hz at 9 s, 8000 to 2000 Hz at 12 s |
| wide control | 8000 Hz | 8000 Hz | 70.4 kbit/s, unchanged | 0 to 8000 Hz at 9 s |

Every seed did the same, and every seed widened on the same burst count:

| seed | switched at | widened at | rate before | rate after |
|---|---|---|---|---|
| 1 | 90 s | 103 s | 14.4 | 25.4 |
| 2 | 90 s | 103 s | 14.4 | 25.4 |
| 3 | 90 s | 103 s | 14.4 | 25.4 |
| 4 | 90 s | 103 s | 14.4 | 25.4 |
| 5 | 90 s | 102 s | 14.4 | 25.4 |
| 6 | 90 s | 103 s | 14.4 | 25.4 |
| 7 | 90 s | 102 s | 14.4 | 25.4 |
| 8 | 90 s | 103 s | 14.4 | 25.4 |

The early 0 to 8000 to 2000 is the first burst being measured before any narrow one has taught the band; it is present behaviour and not a flap. After the switch the widening comes 12 or 13 s later, once three decoded bursts at the 2 kHz format have shown the 3 kHz opening within reach, and the band stays at 3 kHz for the remaining 137 or 138 s. The recommendation follows the band as soon as a 3 kHz format holds. The cliff never widens because its 3 kHz carriers are more than 30 dB down, and its rate stays at 16.3 kbit/s.

The 17-scenario loss baseline (no measured curves, so the learned band stays at 8 kHz throughout) is unchanged: every scenario's delivered and overlapped totals are the same as before, 6855 delivered and 591 lost to another station over the 17, and the wide control still delivers 39/39 each way from the first burst. The unlike-radio cases are unchanged too, except one: a transmitter cut at 3 kHz improves by 6.4 percent in the direction towards the cut, from 202 to 215 delivered of 312 over eight seeds. No case falls.

## The unit proof

`BandLearningTests` (fifteen tests, no seeds, no time) pins each part of the rule:

| Test | What it pins |
|---|---|
| a steep drop at the top | the Reading shape, in miniature: flat to 2 kHz, dead above 2.6 kHz, learns the 2 kHz band and recommends no wider |
| a clean top keeps its band | flat to 3 kHz and dead above: the 3 kHz band is learned, and its own top is the one that counts |
| a slope is not an edge | 6 dB an octave, with no knee: the band is not narrowed |
| a weak signal is not an edge | flat at 25 dB down: the band and the low edge are unchanged |
| a weaker signal lowers the rate but not the band | the same edge 12 dB weaker: the rate falls, the band stays |
| a narrow burst says nothing about the bands above it | first contact at 1.5 kHz: the band is not learned from it, so a link cannot lock itself to its first burst |
| a band once narrowed widens by one after three decoded bursts | a narrow path then a flat one: 2 kHz becomes 3 kHz on the third burst, and only on the third |
| a band above beyond 8 dB does not widen | 10 dB down at 3 kHz leaves the band at 2 kHz |
| an opening that does not reach the next band says nothing | a 1.5 kHz burst between 2 kHz ones neither counts nor breaks the run |
| a failed burst breaks the run | two decoded bursts, one failed, then decoded bursts: the first three do not widen |
| between 8 and 14 dB the band does not flap | a 10 dB step above a 3 kHz band leaves it at 3 kHz over six bursts |
| a payload alone does not widen | the payload never reaches above its format's band, so without the opening the band stays |
| each direction learns its own band | one neighbour narrow and one wide: the bands do not mix |
| a failed wide burst still teaches the top | the #886 change, with the failed burst's figures 3 dB down |
| a low cut is found at the bottom | a clean 300 Hz cut: the low edge lands on it, and the passband still has a format |

The vector replay in `LinkAdaptationTests` is unchanged: the prototype's calls, including `twostations_sim`, still give the same reports and estimates, with the one documented exception for the failed burst on unseen carriers. The band rule does not fire on that scenario's path, which is a 12 dB tilt with no step.

## What it did to the unlike-radio cases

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

The flat pair is one burst better on the seeds where Reading's 3 kHz opening survives a burst more often, 538 to 543. The shaped pair, where each direction is filtered twice, gains 40: the bands are learned as 2 kHz at both ends, and the wider formats the old code kept choosing were the ones the second filter killed.

## What it does not fix

The opening. A 2 kHz or 4 kHz format opens on the carriers up to 3 kHz; a 5 kHz format opens on the full band. Where the path is cut inside the opening, the header loses the carriers above the cut, and the occasional burst is lost even though the payload's band is fine. That is the five or six left on Reading, the two on the bench curve, and the eight or nine on the transmitter cut. A narrower opening for the 2, 3 and 4 kHz bands would fix all three, and would let the Reading end use 2 kHz rather than 1.5 kHz worth of payload. That is an on-air format change and is not in this pull request.

One part of the leftover is measured separately: a receiver that ramps the first symbols of a burst made a failed burst's opening read low, so one failure could collapse the rate on a sloping path. That is packet-net/pdn-soundmodem#995, fixed in [`opening-attack.md`](opening-attack.md).

## Does this make #887 less needed?

For the payload band, yes. A receiver that has learned the band tells the sender what rate it may use, and the sender's formats are then no wider than the band; the far end does not have to declare its transmit width for the data to fit. What is still missing is the opening, which no rate in the report can constrain. A declared width, or a narrower opening chosen from the learned band, would cover it. The first-contact and identification bursts are already format 192, the 1.5 kHz band at 0.25 kbit/s, so they occupy 0 to 1.5 kHz and about 0.4 s for the opening: as narrow as anything the modem has.

## Where the figures come from

The four #978 cases are `UnlikeRadioReceiverCutTests` and `UnlikeRadioNarrowChannelTests`, seeds 1 to 8, four minutes of simulated traffic each. The trial curves are `UnlikeRadioReadingOneEndTests`, `UnlikeRadioWinchesterOneEndTests`, `UnlikeRadioTrialPairTests` and `UnlikeRadioTrialShapedTests`, the same seeds. `SM_MASK_GATE=1` turns them on; the eight classes run side by side in one process in about eight minutes on the build machine.

The "before" for the trial cases was run on main (`284eacf`) with the same harness and seeds; the "before" for the #978 cases is the per-seed tables in [`unlike-radios.md`](unlike-radios.md), which are 0.3.11. The per-seed after tables are below.

The channel is an adder with FM-shaped noise: no capture, no impulses and no clock offset unless a case sets one, and the measured curves are 129-tap approximations. These figures compare rules, not absolute throughput on air.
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
