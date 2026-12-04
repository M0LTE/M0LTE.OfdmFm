# Adaptive drive

Status: mechanism built in 0.5.8, off by default. The Tune item, trials, clamps and clip-filter rendering are in the code, but `Station.AdaptiveDriveOnByDefault` is false, so a station sends no Tune item, advertises no tuning flag and every burst is rendered exactly as 0.5.7. The drive proofs (step, ladder, hidden limiter and the unit tests) pass with the switch on in their own tests. The proof with it on is a DECIDE: the named unlike cases (deafness, the receive cut and the shaped sensitivity) still fall. The negative results are in "Why it is off"; a separate investigation of those cases comes later.

## The switch

`Station.AdaptiveDriveOnByDefault` is an internal constant, false in this release, and `Station.DriveEnabled` is the per-station flag it initialises. Off, `ShowsTuning` is false: no Tune item is written or applied, no trial is built, the capability word carries only the soundings flag (exactly the 0.5.7 word), and every burst is at its format's own drive. On, the mechanism in the rest of this page applies. Only the drive tests set `DriveEnabled`; a host cannot turn it on.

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

The exchange starts with the lower station number: it sends the first Tune item, and the higher one answers. A station whose neighbour has not advised it sends no trial. The advice travels in the high nibble of the Tune item; 4 to 7 are the same advice 0 to 3 with "no trials", for a neighbour whose failures are at the opening or whose learned band is narrow. It is sent whenever the burst uses extra drive, and whenever the advice differs from the last one sent to that neighbour; an unchanged no-drive burst carries no item and its three bytes stay free. An announcement or calibration burst carries it when the advice differs, so the advice travels when no host data goes that way. A report is a header with no extension block, so it never carries one.

## The sender's pace

Drive is tried only after the format has held for ten bursts, one thing moving at a time. The sender tries one burst in four for the first twenty after the link settles, then one in twenty. A trial is a data burst with no datagrams: an announcement-like block naming the address, the Tune item, and nothing for the host to lose. A failed trial costs airtime, never a datagram. A format change starts the ten-burst hold again. Its own count of trials at a drive, with no rise in the advice, bars that drive for the same ten minutes and doubling after sixteen trials, because a trial lost to a collision is not a trial that did not gain. It sends no trial at all to a neighbour that has not advised it, or whose failures are at the opening, or whose learned band is narrower than the full band.

The sender knows which of its bursts were trials. A failed trial is not retried at the same drive, and the failure classes are not needed to decide that.

## On air

- **Tune item, tag 6, one byte.** Low nibble: the offset this burst used, 0 to 3. High nibble: the offset advised for the other direction, 0 to 3, 4 to 7 for the same advice with no trials, or 15 for none. Sent only while the switch is on: in the extension block of a data burst to one station that has shown the tuning flag when it carries news, and in an announcement or calibration burst to that station.
- **Capability bit 1, "tuning".** Sent only while the switch is on, with the switch's station. Off, the capability word is identical to the 0.5.7 word and no station has the flag to show.
- **No version change and no new burst type.** A station that does not know the tag skips it from version 0, as it skips any tag. With the switch off, no Tune item and no tuning bit ever go on air, so every station sees exactly the 0.5.7 bytes. With it on, an older station shows no tuning flag, is sent offset 0, and sees every burst rendered as before. The one difference it meets is an announced cap's clamped robust formats, which slice 1 already described: it reads the path as worse by up to the reduction, the safe side.

## What was measured

The proof runs on the sample clock in the library's simulator, seeds 1 to 8, every seed reported. The figures are in `docs/adaptive-drive-by-seed.md` and the gated classes named below. The drive evidence is with the switch on in the proof tests. With the switch off, the 17-scenario baseline, the unlike-radio cases and the real-radio corpus are identical to 0.5.7: 6837 delivered and 603 overlapped on the 17 scenarios, and every unlike row and corpus verdict unchanged.

The 17-scenario loss baseline and the unlike-radio cases are the same seeds and scenarios as `docs/channel-sharing.md` and `docs/unlike-radios.md`. Delivered is application bytes at the host boundary divided by elapsed seconds, including acquisition, headers, items, reports, retransmissions and queueing; the rate is the payload rate of the settled format and is reported only to explain the delivered figure.

| Measure | 0.5.7 | With the drive on |
|---|---|---|
| Released behaviour, switch off | every burst as 0.5.7 | not used: 6837 delivered, 603 overlapped, every unlike row and corpus verdict unchanged |
| The ladder, flat transmitter into a flat receiver at the ladder-calibrated noise, fastest rung all eight seeds decode | see the table below | four of six bands gain a rung, none loses one |
| A hidden limiter at 0.6 full scale | no advice | advice settles at 0 and stays on all eight seeds |
| A 6 dB path step up at 240 s | drive holds, rate follows | drive holds on all eight seeds and the rate follows |
| Drive changes after settling | none | 7 of 8 seeds raised the advice to +1; the rest ended with an explicit 0 after a bar |
| The 17 scenarios | 6837 delivered, 603 overlapped | 6953 delivered (+1.70 percent), 615 overlapped (+1.99 percent), worst scenario impulses-moderate -1.45 percent |
| The unlike cases | 312 each way except where the impairment says | key-up and transmit cut exact; deaf -5.1 and -2.6; receive cut -3.8 and -2.9; shaped -9.3 and 0.0 |
| The real-radio corpus (#65) | passes | passes |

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

The drive takes one decibel back on a failure held as too ambitious within five bursts of a rise. A weaker path, or a level step later, leaves the drive alone, so the step proof passes with the rule. A trial is a data burst with no datagrams: a From run of count 0, the Tune item and a prelude, so a failed trial costs airtime and never host data. The exchange starts with the lower station number; a station with no advice from its neighbour sends no trial. A path whose learned band is narrower than the full band uses no drive and no Tune overhead.

### Why it is off

With the switch on, the 17-scenario baseline delivers 6953 against 6837 (+1.70 percent) and overlaps 615 against 603 (+1.99 percent); no scenario's delivered total falls by more than 3 percent, the worst being impulses-moderate at -1.45 percent. The named unlike cases still fall: deaf for 300 ms is -5.1 and -2.6 percent, the receive cut at one end is -3.8 and -2.9, and the shaped sensitivity is -9.3 and 0.0.

A follow-up moved the Tune item out of ordinary data bursts, into trials, announcements, calibration bursts and one startup burst per neighbour. The 17-scenario baseline held (6881 against 6837, worst scenario -2.31 percent), but the named cases did not improve (deaf -5.1 and -2.6, receive cut -3.8 and -2.9, shaped -9.3 and 0.0), and the startup burst broke thirteen tests that pin burst sequences and traces. Carrying the first item in the first data burst kept the suite green and the baseline at 6957, but the step proof then failed on one seed's rate. The item's place is not what drives those cases.

So this release merges the mechanism and leaves it off: 0.5.7's bytes, exactly, with the drive proofs kept green by turning the switch on in their own tests. The next step is a separate investigation of the drive's cost on the deaf, receive-cut and shaped cases.

## What this slice does not do

- **Memory.** Band, drive ceiling and calibration are still forgotten after ten minutes unheard. The design recommends keeping them for 24 hours as a starting point; that is not in this slice.
- **Tilt and equalisation.** The receiver already equalises each carrier, which cannot change signal to noise; only transmit shaping can, and the design defers it to the simulator in slice 4.
- **The low band edge.** Deferred to #991, as the design says.
- **A host setting for drive.** There is none and there should not be: it is learned per direction between each pair.

## Reproducing it

```
SM_MASK_GATE=1 dotnet run --project tests/M0LTE.OfdmFm.Tests -- -class "M0LTE.OfdmFm.Tests.AdaptiveDriveProof*" -class "M0LTE.OfdmFm.Tests.LossBaselineImpulseTests" -class "M0LTE.OfdmFm.Tests.LossBaselineFlutterTests" -class "M0LTE.OfdmFm.Tests.LossBaselineStepAndSharedChannelTests" -class "M0LTE.OfdmFm.Tests.UnlikeRadio*"
```

prints every seed and every scenario. `SM_PEAK_LAB=1 SM_LADDER=...` runs the peak lab's ladder; the drive ladder class is the one that applies the adaptive rule to it. Nothing here transmits, keys or configures a radio.
