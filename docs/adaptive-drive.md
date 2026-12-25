# Adaptive drive

Status: mechanism built in 0.5.8, the three impaired cases fixed in 0.5.9, and the review fixes and owned-turn trials in 0.6.1, still off by default. The Tune item, trials, clamps and clip-filter rendering are in the code, but `Station.AdaptiveDriveOnByDefault` is false, so a station sends no Tune item, advertises no tuning flag and every burst is rendered exactly as 0.5.7. The three cases that fell are restored to their off figures with the switch on in the proofs: over the eight seeds the control and deaf cases are 312 of 312 each way, the receive cut 304 against 312, and the shaped sensitivity 225 and 185 against the same two figures with it off, all inside the 3 percent rule. The 17-scenario baseline now sends its trials in the station's own turn and delivers 6936 against 6837 (+1.45 percent); its total overlap falls from 603 to 593, but three of its overlap bases still rise by more than 10 percent over eight seeds. Over 32 seeds the three settle as impulses-off +0.47 percent delivered with overlap 109 to 107, step-off -0.29 percent with overlap 77 to 90 (+16.9 percent) and the 26 dB flutter case 0 percent with overlap 46 to 51 (+10.9 percent), so two still break the rule and the switch stays off; "Why it is still off" has the figures and what remains.

## The switch

`Station.AdaptiveDriveOnByDefault` is an internal constant, false in this release, and `Station.DriveEnabled` is the per-station flag it initialises. Off, `CanTune` is false: no Tune item is written or applied, no trial is built, the capability word carries only the soundings flag (exactly the 0.5.7 word), and every burst is at its format's own drive. On, the mechanism in the rest of this page applies. Only the drive tests set `DriveEnabled`; a host cannot turn it on.

The station learns, per direction between each pair, how much extra drive over a format's own level the transmitter can use before the radio compresses or the occupied band runs out. The receiver decides; the sender obeys; nothing is negotiated and nothing has to survive a restart.

## What moves

The receiver knows the path from every decoded burst. It advises a drive offset of 0 to +3 dB, one decibel at a time. The sender puts the format's own drive plus the advice through the cap and the measured onset of limiting, and renders the result:

- **Offset 0** is the rendering every earlier version sent, byte for byte.
- **Above 0** is the peak lab's per-symbol clip and filter, on the opening and the payload alike: each symbol is clipped at 0.95, transformed, held to the carriers the opening already uses, transformed back, and the cyclic prefix copied from the filtered tail, four passes, then the burst is scaled to the peak limit. The average level rises and the occupied band stays the one the opening uses.

The cap is the hard ceiling: a format's band limit is a total drive, so the advice is clamped to what the band leaves. The measured onset of limiting is the other: a calibration that reports limiting below full scale leaves no extra drive, so the offset is 0.

## The receiver's advice

For each neighbour, on a data burst addressed to this station, the receiver:

1. reads the Tune item's low nibble: the offset that burst used over its format's own drive;
2. measures the opening's mean quality, which is comparable between bursts of a format and survives a failed payload;
3. if that offset is one decibel over the current advice, treats it as a trial and remembers its quality and the quality of the decoded burst before it;
4. on the next decoded burst at the advised offset, compares the trial with the mean of the bursts either side, so a steady drift in the path cancels;
5. counts a gain of at least 0.5 dB, or a miss.

Two gains raise the advice by one; two misses in a row bar that drive in that band for ten minutes, doubling each time it is barred again. A gain between misses clears the run, so one noisy comparison does not stop the loop; a measured run showed this is needed because the mean of a few symbols moves by about a decibel. A failure held as too ambitious within five bursts of a rise takes one decibel of advice back; a weaker path, or a level step later, leaves the drive alone, as the design says. The thresholds and times are starting values in `LinkAdaptation` and have not been tuned seed by seed.

The exchange starts with the lower station number: once it has decoded a burst from the other and it has learned no edge of the path it offers the first Tune item, and the higher one answers. The item is self-announcing, so no capability flag in a data prelude is needed; an older station skips the unknown tag. If a few items go unanswered the lower station backs off, one minute doubling, so an older or drive-off neighbour sees only a handful of skipped items, not one every eight bursts. If a station has offered the exchange and then stops tuning before it hears an item back, it sends one last no-trials item so the other side stops probing it. A station whose neighbour has not advised it sends no trial.

The advice travels in the high nibble of the Tune item; 4 to 7 are the same advice 0 to 3 with "no trials". The receiver says no trials when its failures are at the opening, when it has learned an edge of the path, top or low (drive cannot widen a band it cannot hear), or when it has barred that offset in that band for ten minutes or more. The sender stops at once; a lost item is repeated within eight bursts. It is sent whenever the burst uses extra drive, the advice differs from the last one sent, or the no-trials state differs; an unchanged no-drive burst carries no item and its three bytes stay free. An announcement or calibration burst carries it when the advice differs, so the advice travels when no host data goes that way. A report is a header with no extension block, so it never carries one.

## The sender's pace

Drive is tried only after ten bursts at formats that open the same way at the same drive, one thing moving at a time. The sender tries one burst in four for the first twenty after the link settles, then one in twenty, and sends the trial only in a turn it already owns: the first slot after a burst or report to it, not a random draw, so the trial cannot land on another station's burst. It never tries the top rung of the band in use while no burst to that neighbour has failed: there is no faster rung in that band to reach, the link is already clean, and every such trial measured a loss and cost a collision. A trial is a data burst with no datagrams: an announcement-like block naming the address, the Tune item, and nothing for the host to lose. A failed trial costs airtime, never a datagram. A format change starts the ten-burst hold again. Its own count of trials at a drive, with no rise in the advice, bars that drive for the same ten minutes and doubling after sixteen trials, because a trial lost to a collision is not a trial that did not gain. It sends no trial at all to a neighbour that has not advised it, whose failures are at the opening, or whose learned band is narrower than the full band, and it stops the moment a Tune item says no trials.

The sender knows which of its bursts were trials. A failed trial is not retried at the same drive, and the failure classes are not needed to decide that.

## On air

- **Tune item, tag 6, one byte.** Low nibble: the offset this burst used, 0 to 3. High nibble: the offset advised for the other direction, 0 to 3, 4 to 7 for the same advice with no trials (failures at the opening, a learned narrow band, or a bar), or 15 for none. Sent only while the switch is on: in the extension block of a data burst to one station once the exchange for that pair has started and the item carries news, and in an announcement or calibration burst to that station. The lower station number starts the exchange with one item; the item itself announces the feature, so it can go before any flag has been seen.
- **Capability bit 1, "tuning".** Sent only while the switch is on, in identification and calibration. It is deliberately not in a data burst's prelude: a prelude whose bit differed from a station without tuning changed the codeword of every report-requesting burst, and on a marginal path that cost delivered data for no gain. A path that cannot use the drive now sees the same prelude bits as one talking to a station without it.
- **No version change and no new burst type.** A station that does not know the tag skips it from version 0, as it skips any tag. With the switch off, no Tune item and no tuning bit ever go on air, so every station sees exactly the 0.5.7 bytes. With it on, an older station shows no tuning flag, may be sent a few Tune items by a lower-numbered station before it backs off, skips them, is sent offset 0, and sees every burst rendered as before. The one difference it meets is an announced cap's clamped robust formats, which slice 1 already described: it reads the path as worse by up to the reduction, the safe side.

## What was measured

The proof runs on the sample clock in the library's simulator, seeds 1 to 8, every seed reported. The figures are in `docs/adaptive-drive-by-seed.md` and the gated classes named below. The drive evidence is with the switch on in the proof tests. With the switch off, the 17-scenario baseline, the unlike-radio cases and the real-radio corpus are identical to 0.5.7: 6837 delivered and 603 overlapped on the 17 scenarios, and every unlike row and corpus verdict unchanged.

The 17-scenario loss baseline and the unlike-radio cases are the same seeds and scenarios as `docs/channel-sharing.md` and `docs/unlike-radios.md`. Delivered is application bytes at the host boundary divided by elapsed seconds, including acquisition, headers, items, reports, retransmissions and queueing; the rate is the payload rate of the settled format and is reported only to explain the delivered figure.

| Measure | 0.5.7 | With the drive on |
|---|---|---|
| Released behaviour, switch off | every burst as 0.5.7 | not used: 6837 delivered, 603 overlapped, every unlike row and corpus verdict unchanged |
| The ladder, flat transmitter into a flat receiver at the ladder-calibrated noise, fastest rung all eight seeds decode | see the table below | four of six bands gain a rung, none loses one |
| A hidden limiter at 0.6 full scale | no advice | advice settles at 0 and stays on all eight seeds, with a bar on five |
| A 6 dB path step up at 240 s | drive holds, rate follows | the drive is unchanged at the step on all eight seeds and never falls; a later trial may raise it on proof, and the rate follows |
| Drive changes after settling | none | 3 of 8 seeds raised the advice to +1; the rest ended at 0 |
| The 17 scenarios | 6837 delivered, 603 overlapped | 6936 delivered (+1.45 percent), 593 overlapped (-1.66 percent); no scenario's delivered total falls by more than 0.41 percent |
| The three noisy overlap bases, 32 seeds | impulses-off 109, step-off 77, flutter 46 overlapped | impulses-off 107 (delivered +0.47 percent), step-off 90 (delivered -0.29 percent), flutter 51 (delivered 0 percent); two rise past 10 percent, so the drive stays off |
| The unlike cases | 312 each way except where the impairment says | control 312/312; deaf 312/312; receive cut 304/312; shaped 225/185; all within 3 percent, the receive cut's one lost datagram per seed being the only difference from the off bytes |
| The real-radio corpus (#65) | passes | passes |

*The shaped figures in this page's tables and text were taken with simulator faults (M0LTE.OfdmFm#151): each filtered burst was cut short, and the pair's Reading transmit curve was about 30 dB low. With them fixed, on the current library, the shaped pair delivers 284 and 282 of 312 with the drive off.*

The ladder is the measured transmit curve of the peak lab's transmitter, which is linear to full scale, into a flat receiver, at the noise the lab calibrated against the trial's per-carrier figures. The clip-filter drive that the loop can reach is applied to each burst; the table gives the fastest rung that all eight seeds decode, per band, at 0, +1, +2 and +3 dB, and says how many bands gain a rung and whether any loses one.

| band | 0 dB | +1 dB | +2 dB | +3 dB | best |
|---|---:|---:|---:|---:|---|
| 2 kHz | 29 (12.70) | **30 (14.38)** | 29 | 29 | +1, one rung |
| 3 kHz | 27 (15.45) | 27 | 27 | 27 | none |
| 4 kHz | 26 (18.43) | 26 | **27 (20.86)** | **27 (20.86)** | +2, one rung |
| 5 kHz | 25 (20.61) | 25 | 25 | 25 | none |
| 6.5 kHz | 24 (23.89) | 24 | **25 (27.04)** | 24 | +2, one rung |
| 8 kHz | 23 (26.13) | 23 | **24 (29.58)** | 23 | +2, one rung |

Four of the six bands gain one rung and none loses one. The 2 kHz band gains at +1 and returns to 29 at +2, which is why the loop stops when two trials no longer gain rather than climbing to 3 everywhere.

The drive takes one decibel back on a failure held as too ambitious within five bursts of a rise. A weaker path, or a level step later, leaves the drive alone; the step proof now checks that the drive never falls at the step, and on one seed it rises from 0 to 1 on two trial gains after the new rate settles, which the old equality check counted as a change. A trial is a data burst with no datagrams: a From run of count 0, the Tune item and a prelude, so a failed trial costs airtime and never host data. The exchange starts with the lower station number; a station with no advice from its neighbour sends no trial. A path whose learned band is narrower than the full band uses no drive, and the receiver says no trials so the sender stops probing it.

### Why it is still off

The 0.5.8 proof had three falls and no rise in the advice anywhere in those cases: no burst was ever sent at an advised offset above zero. Per-burst traces with the drive on and off on the same seeds found two unlike causes.

In the deaf and receive-cut cases the cost was the trials themselves. The receiver bars a drive after two misses, but the bar stayed local: the sender was never told, and its own bar needed sixteen trials, so it kept sending short no-data bursts. Those extra bursts moved the two stations' access timing and collided; with a receiver deaf for 300 ms after transmitting some of those collisions became lost bursts. On a path whose learned band was narrower than the full band the receiver pinned the advice at zero but the sender kept probing, so the trials could never pay.

In the shaped sensitivity there was no Tune item and no trial at all. The only difference on air was the tuning capability bit in the prelude of report-requesting bursts; on that marginal path the different codeword changed which bursts decoded, and it cost 21 datagrams over the eight seeds. The bit was not worth its place in a data prelude.

The fixes are in this release, with the switch still off. The Tune item's existing 4 to 7 high-nibble forms now carry the bar, a learned narrow band and opening failures, so the sender stops at once; a lost item is repeated within eight bursts. The sender does not probe the fastest format while no burst to that neighbour has failed, because there is no faster rung and every such trial measured a loss and cost a collision. The tuning flag is no longer in data preludes: it stays in identification and calibration, and the Tune item announces itself, with the lower station number starting the exchange once it has decoded the other and the path has no learned edge.

With those changes the three cases are inside the 3 percent rule (deaf and control exact, receive cut 304 of 312, shaped exact). A trial is now also sent only in a turn the station already owns, the first slot after a burst or report to it, so it cannot land on another station's burst; that is the measurement this branch was for. The 17-scenario baseline delivers 6936 against 6837 (+1.45 percent) and its total overlap falls from 603 to 593 (-1.66 percent), and no scenario's delivered total falls by more than 0.41 percent. Three overlap bases nevertheless rise past the 10 percent rule over the eight seeds: impulses-off 20 to 25, step-off 20 to 25 and the 26 dB flutter case at 3 Hz 12 to 14.

More seeds were the way to settle bases that small. Over seeds 1 to 32, impulses-off is 2111 to 2121 delivered (+0.47 percent) with overlap 109 to 107 (-1.8 percent), which passes; step-off is 1706 to 1701 (-0.29 percent) with overlap 77 to 90 (+16.9 percent), and the flutter case is 926 to 926 with overlap 46 to 51 (+10.9 percent), so two still break the rule and one is very slightly worse on delivered. The drive stays off.

What remains is the trial's collision cost even in a turn. A trial is a short data burst and still occupies the channel; giving it a lower access class than host data, or sending it only when the queue is empty, is the next measurement, not a threshold change.

The earlier negative result stands in the record: moving the Tune item out of ordinary data bursts into trials, announcements, calibration bursts and one startup burst per neighbour held the baseline at 6881 against 6837 but did not move the cases, and broke thirteen tests that pin burst sequences; carrying the first item in the first data burst kept the suite green but the step proof failed on one seed's rate. The item's place was not what drove them.

## What this slice does not do

- **Memory.** Band, drive ceiling and calibration are still forgotten after ten minutes unheard. The design recommends keeping them for 24 hours as a starting point; that is not in this slice.
- **Tilt and equalisation.** The receiver already equalises each carrier, which cannot change signal to noise; only transmit shaping can, and the design defers it to the simulator in slice 4.
- **The low band edge.** Deferred to #991, as the design says.
- **A host setting for drive.** There is none and there should not be: it is learned per direction between each pair.
- **A trial that cannot collide.** A trial takes an ordinary random slot like any data burst. The four overlap bases above are its cost; sending it in a turn the station already owns, or at a lower access class than host data, is the next measurement.

## Reproducing it

```
SM_MASK_GATE=1 dotnet run --project tests/M0LTE.OfdmFm.Tests -- -class "M0LTE.OfdmFm.Tests.AdaptiveDriveProof*" -class "M0LTE.OfdmFm.Tests.AdaptiveDriveUnlikeProofTests" -class "M0LTE.OfdmFm.Tests.AdaptiveDriveBaselineProofTests" -class "M0LTE.OfdmFm.Tests.LossBaselineImpulseTests" -class "M0LTE.OfdmFm.Tests.LossBaselineFlutterTests" -class "M0LTE.OfdmFm.Tests.LossBaselineStepAndSharedChannelTests" -class "M0LTE.OfdmFm.Tests.UnlikeRadio*"
```

prints every seed and every scenario. `SM_PEAK_LAB=1 SM_LADDER=...` runs the peak lab's ladder; the drive ladder class is the one that applies the adaptive rule to it. Nothing here transmits, keys or configures a radio.
