# What sets reach (#153)

An investigation, not a fix. Simulator only. Nothing here changes what the receiver does: the two switches added to the detector are for the measurements and nothing in the library turns them on.

## In short

**This document was corrected after an adversarial review (the review is a comment on PR #162; its experiments are on the branch `review/162-experiments`). The measurements stand: the reviewer reran them and every row matched. Three of the conclusions first drawn from them were wrong, and are corrected here and marked where they appear below.**

What holds:

- **In the simulator, today's cliff is the detector.** On a flat path with 8 kHz receive audio, half of first-contact bursts raise a candidate at level -12.5 and none do at -14, on all eight seeds, while the header given the true start still reads at -19. This is true for the 1.5 kHz opening in the simulator's FM-shaped noise. It is not true for format 0 or in white noise (this document's own runs).
- **The cause is one constant.** The detector divides its correlation by the energy of the whole audio band, then refuses anything under a fixed floor of 0.1. The other half of the rule (seven times the correlation's own median) moves with the noise; the floor does not.
- **On a realistic FM link the detector is not the limit**, at normal deviation, with 8 kHz audio or wide audio. The 12 dB penalty for wide audio is mostly the simulator's: its noise rises unfiltered to 24 kHz, where a receiver's IF filter would have limited it. The detector does cost about 2 dB on a link with very low deviation (26 dB under).
- **A late start does not set reach.** Headers read as well from 64 samples early to 16 late as from the true start.

What was wrong, and what is right:

- **Wrong: "after the detector, the payload of format 192 is the limit".** The payload's shallow, uneven curve is a receiver fault, not a limit. The payload receiver follows each symbol's timing by its own decisions, takes the whole measured step every symbol, and on weak bursts wanders off by hundreds of microseconds to over a millisecond (`PayloadPass.FollowSymbol`). With timing held, 200 of 200 bursts decode where the present code decodes 77. With that fixed the payload runs 1 to 1.6 dB further than the header. "Timing is not part of the failure" was right about the start and wrong about timing within the burst, which is the largest payload loss.
- **Wrong: "no on-air change is needed for reach".** Once the detector and the payload timing are fixed, **the header is what stops first contact**, in the simulator (both noises) and on the realistic link. A 400 Hz low cut then costs 2.3 dB of reach, nearly all of it in the header. So the opening does matter, and whether to change it has to be measured with the timing fix in. The "2 dB in hand" quoted for the header was its distance from a theoretical bound, not spare margin.
- **Wrong: the proposed fix (take only the energy in the opening's band).** That leaves the correlation seeing signals the energy no longer counts. It gave "correlations" of 21, where 1 is the most a correlation can be, and held the channel busy 22 to 32% of the time on tone bursts outside the opening's band. The correlation and the energy must both be filtered to the band. The -16.8 and -16.0 quoted for the fix were also capped by the timing fault, not by the detector.

Levels throughout: the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive, as in #153. (Measured here as 59.9 dB for the simulator's default noise, where the probe's formula says 60.4; every level below uses the probe's formula, so they line up with #153.)

## What the review measured

From the review, 200 bursts a point, seeds 1 to 8. Quoted here so the corrections can be checked against numbers; the raw output is on the review's branch under `tools/reach/review/`.

Payload at the true start, FM-shaped noise, 8 kHz audio. "Timing held" switches the follower off; "smoothed" is a crude loop (0.15 of each symbol's error, 0.01 into the drift):

| Burst, level | Present | Timing held | Smoothed |
|---|---|---|---|
| 20 bytes, -20 | 103 | 199 | 196 |
| 20 bytes, -18 | 170 | 200 | 200 |
| 128 bytes, -19 | 77 | 200 | 198 |
| 128 bytes, -16 | 112 | 200 | 200 |
| 128 bytes, -20, 100 ppm clock offset | 33 | 0 | 189 |

Nine-in-ten level with the correlation and the energy both band-limited and smoothed timing:

| Path | Header at true start | Payload at true start | Whole chain | This document's `band` figure |
|---|---|---|---|---|
| Flat, 8 kHz | -19.3 | -20.9 | -19.2 | -16.8 |
| Flat, wide | -18.6 | -20.1 | -18.7 | -16.0 |
| 300 Hz cut, transmitter | -18.2 | -20.0 | -18.1 | -16.7 |
| 400 Hz cut, transmitter | -17.1 | -19.0 | -16.9 | -16.0 |
| Flat, 128 bytes | -19.4 | -20.3 | -19.3 | -14.6 |
| White noise, flat | -16.3 | -18.7 | -16.3 | -15.6 |
| White noise, 400 Hz cut | -15.4 | -17.7 | -15.4 | not run |

The chain follows the header everywhere.

Strong false candidates a minute (twice the threshold) and share of time the channel reads busy, carrier sense off:

| Signal | Present | Energy only (this document's `band`) | Both filtered |
|---|---|---|---|
| 1750 Hz tone bursts | 0, 0.1% busy | 65, 21.8% busy, peak value 21.1 | 0, 0.1% busy |
| 6 and 6.8 kHz tone bursts | 0, 0.1% busy | 298, 32% busy, peak value 2.4 | 0, 0.1% busy |

On the realistic link (the sensitivity tool's model) every burst was found by the present detector at every point run, with 8 kHz or 23 kHz audio; format 192 with 144 bytes at -1 dB carrier-to-noise reads 196 headers of 200 and decodes 143 payloads as the code stands, 200 with smoothed timing.

Weaknesses the review asks to be stated:

- **Precision.** Steep curves here are good to about 0.2 dB. The payload's -16.6 is not good to half a dB: resampling gives -17.3 to -16.1.
- **Independence.** The same noise and burst positions are reused at every level and variant, so points along a curve are not independent of each other.
- **"True start"** hides nothing about the start, but the payload and whole-chain columns both contain the timing follower.
- **Coverage.** One listening station, always warm, steady noise, no clock offset.
- **Noise that changes shape** is a gain for a detector filtered to its band, not only a risk: today's threshold gives 184 candidates a minute on the 3 kHz opening under AFSK packets; both filtered gave under 1.
- **In-band tones** still stop detection in every version (a 250 Hz tone 10 dB over the burst).

## How it was measured

`ReachBench` in the test project (`SM_REACH_BENCH=1`). First-contact bursts (format 192, a 20-byte datagram to one station, about 1.5 s on air) are laid in a long stream of the simulator's FM-shaped noise: six seconds of noise first so the running threshold is warm, then 25 bursts two seconds or more apart, at starts that fall anywhere in the detector's frame. The stream goes through the same filters in the same order as `SimChannel`: the transmitter's high-pass on the burst, then noise, then the receiver's high-pass and 8 kHz low-pass. Seeds 1 to 8, so **200 bursts a point**, in 1 dB steps. The 50% and 90% points are read working down from strong signal, straight-line between steps. With 200 bursts a share near 50% is good to about plus or minus 7 points, so a crossing is good to about half a dB.

Each burst is scored five ways:

| Stage | What is run |
|---|---|
| Candidate | The station's own `StreamingBurstDetector` with its running threshold, fed the stream in 4800-sample blocks. A hit is a candidate of the 1.5 kHz opening within a symbol of the true start. |
| Start in tolerance | That candidate is from 24 samples early to 3 late (the range #152 found free at strong signal). |
| Header from the candidate | `HeaderReader.TryRead` at the candidate's index, as the station does, and the header is the one sent. |
| Header at the true start | The same read at the true start: the header on its own. |
| Payload at the true start | `TrackedReceiver.Receive` with the true header at the true start: the payload on its own. |
| Whole chain | Candidate, header read from it, payload decoded from the candidate's start. |

**The station's path against `BurstFinder.Find`.** The station does not call `Find`. It runs `StreamingBurstDetector`, which computes the same correlation and the same peak rule but takes its threshold from `RunningThreshold`: the larger of 0.1 and seven times the median of the last 30 s of correlation values, with only the 0.1 for the first 5 s, and the estimate paused over bursts it has read and over its own transmissions. `Find` takes the median over the one capture it is given. Both have the 0.1 floor, and at the edge of reach the floor is what decides in both. The station then reads the header at exactly the candidate's index (no search around it) from its ring buffer, ignores candidates inside a burst it already knows, and hands the payload to `TrackedReceiver` with two symbols of audio before the start.

**The bench is the station.** The same streams were pushed through a whole listening `Station` (the `station` part) and its own counts agree: at level -12 on the flat path it raised 180 candidates of 200, read 180 headers and decoded 180 bursts, where the bench's stages give 90%, 90% and 90%. With the band switch on, at -20 it read 143 headers and decoded 67, against the bench's 72% and 34%.

## 1. Which stage is the cliff

Present code. Level at which each stage holds half, and nine in ten, of 200 bursts:

| Path | Candidate, 50% / 90% | Header from the candidate | Header at the true start | Payload at the true start | Whole chain |
|---|---|---|---|---|---|
| Flat, 8 kHz audio | -12.5 / -12.0 | -12.5 / -12.0 | -20.5 / -19.3 | -20.0 / -16.6 | -12.5 / -12.0 |
| Flat, wide audio | -0.5 / -0.1 | -0.5 / -0.1 | -20.0 / -18.6 | -19.2 / -15.8 | -0.5 / -0.1 |
| Wide audio, 300 Hz high-pass at the transmitter | 0.5 / 0.9 | 0.5 / 0.9 | not run this low | not run this low | 0.5 / 0.9 |
| 300 Hz high-pass at the transmitter | -11.3 / -10.3 | -11.3 / -10.3 | -19.5 / -18.2 | -19.1 / -16.5 | -11.3 / -10.3 |
| 300 Hz high-pass at the receiver | -11.2 / -10.3 | -11.2 / -10.3 | -19.8 / -18.5 | -19.4 / -17.0 | -11.2 / -10.3 |
| 400 Hz high-pass at the transmitter | -10.6 / -10.1 | -10.6 / -10.1 | -18.5 / -17.1 | -18.4 / -15.5 | -10.6 / -10.1 |
| 400 Hz high-pass at the receiver | -10.6 / -10.1 | -10.6 / -10.1 | -19.2 / -17.8 | -19.1 / -16.4 | -10.6 / -10.1 |

Every burst that raised a candidate had its header read from it and its payload decoded, at every level, in every case: once found, nothing else fails. The candidate column and the whole-chain column are the same numbers. The cliff is steep (2% at -13, 90% at -12, 100% at -11 on the flat path) and the same on every seed: at -12 the eight seeds found 22, 21, 22, 22, 25, 23, 22 and 23 of 25, and at -13 they found 0, 0, 1, 0, 2, 0, 0 and 0.

The flat path, share of 200 bursts (%):

| Level | Candidate | Header at the true start | Payload at the true start | Whole chain |
|---|---|---|---|---|
| -22 | 0 | 6 | 1 | 0 |
| -21 | 0 | 28 | 16 | 0 |
| -20 | 0 | 74 | 52 | 0 |
| -19 | 0 | 96 | 75 | 0 |
| -18 | 0 | 100 | 85 | 0 |
| -17 | 0 | 100 | 88 | 0 |
| -16 | 0 | 100 | 94 | 0 |
| -15 | 0 | 100 | 98 | 0 |
| -14 | 0 | 100 | 98 | 0 |
| -13 | 2 | 100 | 100 | 2 |
| -12 | 90 | 100 | 100 | 90 |
| -11 | 100 | 100 | 100 | 100 |

**Placement.** Where a candidate is raised, its start is 2 to 3 samples late on a flat path (the 8 kHz low-pass's own delay) and 16 to 19 samples late with a high-pass, at every level. So with a low cut no start is "in tolerance" by the strong-signal measure. At the edge of reach that does not matter: every header read from those late starts was read. The `offset` part moved the true start on purpose, at levels where the header is marginal:

| Path, level | Header read of 200, start moved by -64, -32, -16, -8, 0, +8, +16, +32, +64 samples |
|---|---|
| Flat, -20 | 141, 145, 139, 142, 149, 141, 137, 117, 87 |
| Flat, -18 | 199, 199, 200, 200, 200, 199, 199, 200, 193 |
| 400 Hz at the transmitter, -18 | 111, 130, 136, 131, 140, 135, 129, 123, 108 |

A start anywhere from 64 samples early to 16 late reads the header as well as the true start does, within the noise of 200 bursts. So **a late start is not part of what sets reach**; the late start #152 found is a strong-signal cost only. (Corrected: this says nothing about timing within the burst, which the review found to be the payload's largest loss.)

## 2. Why wide audio costs about 10 dB

The computation is the energy sum in `StreamingBurstDetector.Channel.Consume` (and the same line in `BurstFinder.Find`):

```
energy = cumulative[m + length] - cumulative[m]      // sum of squares of the raw audio under the window
value  = |correlation| * scale / sqrt(energy)
```

The audio is not filtered first, so `energy` is everything the sound card passes. The value is then compared with `max(0.1, 7 x median)`. For a weak burst the value is about the square root of (burst energy over all noise energy under the window), so the floor of 0.1 asks for the burst to carry 1% of the energy of the whole audio band, whatever is in that band.

Measured share of the noise the energy sum sees that lies in the first-contact opening's band (the `calib` part):

| Receive audio | In the opening's band |
|---|---|
| 8 kHz low-pass, FM-shaped noise | -21.5 dB |
| Wide (to 24 kHz), FM-shaped noise | -33.3 dB |
| 8 kHz low-pass, white noise | -7.9 dB |

The difference between the first two is 11.8 dB, which is the shift in the cliff. And the mean value at the true start crosses 0.1 exactly where the cliff is: 0.083 at -14, 0.093 at -13, 0.104 at -12, 0.117 at -11.

**Proof by switch.** `ReachExperiment` on the detector (a record that nothing in the library sets) has two switches, tried separately:

- `band`: the energy is taken in the opening's own band (the frame's spectrum times a mask over the opening's tones, transformed back, squared and summed), and the floor is 0.18, which is where seven times the median settles by itself in band-limited noise.
- `nofloor`: the energy is left as it is and only the floor is lowered, to 0.01, so seven times the median is the whole rule once it is warm.

Candidate raised, 50% / 90%:

| Path | Present | `band` | `nofloor` |
|---|---|---|---|
| Flat, 8 kHz audio | -12.5 / -12.0 | -29.0 / -26.7 | -29.3 / -27.1 |
| Flat, wide audio | -0.5 / -0.1 | -29.3 / -27.0 | -20.7 / -19.6 (its 0.01 floor binds here) |
| 300 Hz at the transmitter | -11.3 / -10.3 | -27.7 / -25.3 | -28.2 / -25.6 |
| 400 Hz at the transmitter | -10.6 / -10.1 | -27.2 / -24.6 | -27.6 / -24.8 |

Through a whole `Station`, in 2 dB steps, candidates raised of 200:

| Level | 8 kHz audio, present | Wide audio, present | 8 kHz audio, `band` | Wide audio, `band` |
|---|---|---|---|---|
| -30 | 0 | 0 | 63 | 73 |
| -28 | 0 | 0 | 132 | 150 |
| -26 | 0 | 0 | 192 | 194 |
| -24 | 0 | 0 | 200 | 200 |
| -14 | 0 | 0 | 200 | 200 |
| -12 | 180 | 0 | 200 | 200 |
| -2 | 200 | 0 | 200 | 200 |
| 0 | 200 | 200 | 200 | 200 |

With the energy taken in band, wide audio and 8 kHz audio find bursts at the same level, and the whole chain's nine-in-ten point with wide audio is -16.0 against -16.8 (the tones themselves read about 0.5 dB worse in wide audio). Both switches move the cliff by the same 16 to 17 dB on 8 kHz audio, which shows it is the floor, not the normalisation as such, that sets it: the "seven times the median" half of the rule already tracks whatever the energy sum sees. The two switches are not equally safe; see the proposals. (Corrected: the `band` switch is itself unsafe. It filters only the energy; see "What the review measured".)

## 3. Why a low cut costs about 2 dB more than its tones

It is in detection, and it is the correlation needing the tones in step. The reference is the training waveform as transmitted, and the correlation is a plain sum against it, so tones whose phase the path has turned do not add fully at any one lag.

Noise-free correlation peak against the flat path's (the `calib` part), and the same filter applied to each symbol's tones with its phase removed:

| Filter | Peak, real filter | Peak, same magnitude and no phase | Where the peak lands |
|---|---|---|---|
| 300 Hz high-pass, either side | -1.23 dB | -0.49 dB | 19 samples late |
| 400 Hz high-pass, either side | -1.69 dB | -1.07 dB | 16 samples late |

So of 1.2 dB at 300 Hz, 0.5 is the tones the filter removes and 0.7 is their phase. Applying the filter with its phase but with no ringing from one symbol into the next gives the same peak as the real filter (-1.26 and -1.70 dB): ringing is not part of it.

The cliff moves by the same amounts. Candidate 50% point, present detector: flat -12.5; 300 Hz real filter -11.3, magnitude only -11.7; 400 Hz real filter -10.6, magnitude only -11.4. On #153's 2 dB grid a 1.2 to 1.9 dB shift across a grid line reads as "2 dB".

A cut at the receiver costs the detector the same as one at the transmitter, although it leaves the tones' own signal to noise ratio nearly alone (the bottom tone reads 16.9 dB at level 0 against 22.0 flat and 9.8 with the cut at the transmitter). The correlation peak falls by the same amount either way, and the energy it is divided by does not fall with it, because that energy is almost all above the opening's band.

The header and payload lose only the tones' share, and less for a cut at the receiver. Header at the true start, 90%: flat -19.3; 300 Hz at the transmitter -18.2, at the receiver -18.5; 400 Hz at the transmitter -17.1, at the receiver -17.8. The mean tone signal to noise ratio falls 1.2 dB (300 Hz) and 2.4 dB (400 Hz) for a transmit-side cut, so this is the arithmetic share: the bottom tones are the best ones.

**Corrected: the paragraph below is wrong.** The whole-chain figures in it are capped by the payload timing fault, which hides the header's loss. With that fixed the chain follows the header, and the header's loss is in the table just above: 1.1 dB at 300 Hz and 2.2 dB at 400 Hz for a cut at the transmitter. As first written: **With the detector fixed the low cut nearly stops mattering.** Whole chain with the `band` switch, 50% / 90%: flat -19.6 / -16.8; 300 Hz at the transmitter -18.8 / -16.7; 300 Hz at the receiver -19.1 / -16.3; 400 Hz at the transmitter -17.7 / -16.0; 400 Hz at the receiver -18.5 / -16.2. At the nine-in-ten point that is 0.1 to 0.8 dB, against 1.7 to 1.9 dB today.

## 4. How far each stage is from what is achievable

Two simple bounds, computed by `tools/reach/bounds.py` from the tone signal to noise ratios the `calib` part measures (mean over the opening's 56 tones is level + 16.6 dB on the flat path; the bottom tone is level + 22, the top level + 10).

- **Detection:** a matched filter over the opening's six known training symbols, each tone weighted by its own signal to noise ratio, at the false-alarm setting the present rule has (seven times the median is 4.7 standard deviations).
- **Header:** 51 bits in 336 coded bits, each tone at its own signal to noise ratio, channel known, by the normal approximation to the finite-length limit.

| Stage, flat path, 8 kHz audio | Bound, 50% / 90% | Present code | Left unused | With `band` | Left unused |
|---|---|---|---|---|---|
| Detection | -31.5 / -29.4 | -12.5 / -12.0 | 19 / 17 dB | -29.0 / -26.7 | 2.5 / 2.7 dB |
| Header (true start) | -22.5 / -21.2 | -20.5 / -19.3 | 2.0 / 1.9 dB | the same | 2.0 / 1.9 dB |

With wide audio the present detector leaves about 30 dB. The 2.5 dB the `band` detector still leaves is the price of not weighting tones by their noise and of the reference's fixed phase; it is not worth chasing while the header stops 7 to 10 dB sooner. The header is within 2 dB of a bound that assumes a perfectly known channel. (Corrected: that 2 dB is distance from a bound, not margin in hand. The header is what stops first contact once the receiver is fixed.)

Confidence: the detection bound is exact for its assumptions (known waveform, known noise spectrum). The header bound is an approximation good to perhaps half a dB at this length.

## 5. Between the cliff and the slow formats

Yes: with the present detector, no format slower than about 1 kbit/s is ever what limits the link. The link is lost at -12.5 (flat) while format 192's own header and payload go on to about -17 to -20. The formats between 0.25 and 1.15 kbit/s cover that stretch and are never needed, because by the time the margin rule would choose them nothing is heard at all.

If detection were perfect, format 192 with a 20-byte datagram would stop here (flat path, 8 kHz audio):

| | 50% | 90% | 98% |
|---|---|---|---|
| Header | -20.5 | -19.3 | -18.5 |
| Payload, true header | -20.0 | -16.6 | about -15 |
| Whole chain with the `band` detector | -19.6 | -16.8 | about -14.5 |

**Corrected:** the payload rows of this table measure a receiver fault. The review found the cause of the shallow curve I did not look for: the payload's timing follower wanders on weak bursts. With it smoothed the payload's nine-in-ten level is -20.9, beyond the header's -19.3, so reach with both fixes is set by the header at about -19.2, 7 dB beyond today's -12. As first written: reach would be set by the payload, at about -17 for nine bursts in ten.

**A longer burst stops sooner.** With a 128-byte datagram (about 5 s on air) the header is unchanged and the payload needs more: payload at the true start 50% / 90% at -17.9 / -14.5, whole chain with the `band` detector -17.9 / -14.6. Its curve is not even steady: 49%, 62%, 56%, 83% at -18, -17, -16, -15. (Corrected: the unsteady curve is the follower losing its place, as the review showed: with timing smoothed a 128-byte burst decodes nine in ten at -20.3.)

## Set beside the modelled sensitivity study (docs/sensitivity.md)

That study sends bursts through a model of a real FM link (noise added before the discriminator, 8 kHz audio) and finds: format 192 decodes nine in ten at about -0.5 dB carrier-to-noise; the slowest formats of the 4 to 8 kHz bands all stop near 3 dB with "headers not read"; and, in a separate check in plain white noise, format 192 decoded 12 of 104 bursts where its header was read on 61.

The two agree, with one correction to how that study's column should be read.

- **"Headers read" there means "found and header read".** `tools/Sensitivity` calls `BurstFinder.Find` and then `HeaderReader.TryRead` on each candidate, and counts the two together. It cannot tell a burst that was not found from a header that was not read. This bench can.
- **In white noise the detector is not the limit, and I measure the same thing.** White noise through an 8 kHz receiver puts 1/6 of its energy in the first-contact opening's band, not 1/140, so the 0.1 floor sits well under the header. Format 192 in white noise (`SM_REACH_NOISE=white`): candidate 50% / 90% at -25.7 / -24.2 with the present detector, header -17.7 / -16.3, payload -18.4 / -16.2, whole chain -17.3 / -15.6. The switches change nothing there. So the white-noise check's result (header read, payload lost) is the payload failing first as the code stands. (Corrected: that is the timing fault, not the payload's own limit.) With 128 bytes the gap opens further, as that check saw: header 50% / 90% at -17.7 / -16.4, payload -16.7 / -13.0.
- **The wide slow formats do stop on their headers, not on detection.** Format 0 (8 kHz, the full-band opening with one training symbol and one header symbol) in white noise: candidate 50% / 90% at -20.5 / -18.2, header at the true start -10.3 / -9.1, payload -10.2 / -9.2, the same with either switch. The detector has 9 dB in hand; header and payload fail together. In the simulator's FM-shaped noise the same format's payload stops first (payload 90% at -1.2, header -4.6, candidate -6.2), because the top tones of an 8 kHz format sit in the worst of that noise.
- **Where they differ is the noise, not the receiver.** The simulator's noise here rises 6 dB an octave from 300 Hz all the way up and is added after the discriminator. That is how an FM link behaves well above threshold. Near and below threshold, where reach is, a real discriminator's noise is clicks and is much flatter, which is what the study's model has. So the size of the detector's shortfall on a radio is somewhere between this document's FM-shaped figures (5 dB at 8 kHz audio, 15 dB and more with wide audio) and nothing (white noise at 8 kHz audio). Neither is wrong; the simulator's two-station tables in #153 are simply the favourable end.

**The check that matters most: the detector is not the limit on that study's link.** `tools/Sensitivity` was rerun here with the burst finder's floor lowered from 0.1 to 0.01 (`SENS_LEAST=0.01`, an experiment option added on this branch), 128 bytes, data port, 5 kHz deviation, 200 bursts a point:

| Format | Floor 0.1 (standing): 50% / 90%, carrier-to-noise | Floor 0.01 |
|---|---|---|
| 192 | -1.32 / -0.33 | identical, burst for burst |
| 96 | 2.22 / 3.05 | identical |
| 0 | 2.70 / 3.27 | identical |

At -1.0 dB format 192 had 194 of 200 bursts found with their header read and 143 decoded; at -0.5, 200 and 176. So on a model of a real FM link below its threshold, with 8 kHz audio, lowering the detector's floor recovers nothing. (Corrected: I wrote that format 192 stops on its payload there. As the code stands it does, but that is the timing fault; with it fixed the header stops first.) (For formats 96 and 0 the floor does not bind in the first place, so this run cannot say whether their "headers not read" are bursts not found or headers not read; the white-noise runs above say headers.)

## Proposals

Ranked by gain for the risk. Estimates are for the nine-in-ten point of the whole chain, format 192, simulator.

### 1. Take the detector's energy in the opening's band, and move the floor to match (receiver only): WRONG AS SPECIFIED

**Corrected:** filtering only the energy is unsafe (correlations far over 1, the channel held busy on out-of-band tones). The fix must apply the same band-pass to the correlation and to the energy. The reach figures below are also capped by the payload timing fault. The false-candidate counts below are for the unsafe version on steady noise and should not be relied on. What the fix must do and be tested against is section (b) of the review.

What the `band` switch does, built properly: a streaming band-pass per opening feeding the running energy sum (the experiment filters each frame circularly, which steady noise cannot tell from the real thing but a production detector should not rely on), and the floor at the value the noise rule gives in band.

- **Recovers, in the simulator's FM-shaped noise:** flat path, 8 kHz audio: -12.0 to -16.8 for a short first contact (4.8 dB; 7 dB at the half-way point), -12.0 to -14.6 for a 128-byte burst. Wide audio: -0.1 to -16.0, so 16 dB. With a low cut: -10.1 or -10.3 to between -16.0 and -16.7 (about 6 dB).
- **Recovers nothing** for format 192 in white noise at 8 kHz audio, or on the sensitivity study's FM link model at 8 kHz audio: the payload stops first there. Where I expected it to matter on a real radio: receive audio wider than 8 kHz, and a link with little deviation. (Corrected by the review's runs: wide audio does not show it on the realistic link, because the IF filter limits the noise; very low deviation does, by about 2 dB at 26 dB under.)
- **On air:** no change.
- **False candidates** (noise alone, 8 seeds of 2 minutes, per minute after the first 5 s, summed over the three openings):

| Noise | Present | `band` | `nofloor` |
|---|---|---|---|
| FM-shaped, 8 kHz audio | 4.8 | 7.0 | 10.7 |
| FM-shaped, wide audio | 0.0 | 7.4 | 11.9 |
| FM-shaped, 300 Hz cut, 8 kHz audio | 4.3 | 6.3 | 9.7 |
| FM-shaped, 3 kHz audio | 5.5 | 4.8 | 7.6 |
| Open-squelch hiss, white to 9 kHz (`OpenReceiverModel`) | 5.8 | 6.3 | 9.5 |
| Hiss, white to 3 kHz | 5.5 | 3.0 | 5.5 |

  The first five seconds after start, over 8 seeds: present 600 to 1150 candidates on every noise but the wide one (the known start-up storm, mostly the full-band opening), `band` 1 to 7, `nofloor` 700 to 2050. No false candidate passed the header's check in any run (0 of about 16,000 reads).

  So the cost is about two more false candidates a minute on an 8 kHz receiver, each one header read, and the start-up storm goes away because the in-band value's noise level is known before anything has been measured. With wide audio the rate goes from none to about 7 a minute, the same as any other receiver.
- **Risks to check when it is built:** the carrier sense calls a candidate "clear of the noise" at twice the threshold (`ClearOfNoise`), and both the threshold and the value change meaning, so that rule needs re-judging against the open-squelch and carrier-sense tests. A detector that hears 5 dB further will hand the adaptation rules bursts whose payload fails one time in ten or more, where today they hear nothing: which learned inputs those failed bursts feed, on a fresh record especially, needs the usual review. Processor cost is two more inverse transforms a frame, or three short streaming filters.
- **Confidence:** high that this is the cause of the simulator's cliff and that the switch moves it as shown (two independent switches, the bench and a whole `Station` agree, all eight seeds, and a separate bench-only detector with an exact filter gives the same counts). Low on the size of the gain on a real radio: the one realistic-link check made shows none at 8 kHz audio.

### 2. Lower the floor only (receiver only, one constant)

The `nofloor` switch. The same reach as proposal 1 in steady noise. Not recommended alone: until the estimate is warm there is no threshold at all (up to about 250 candidates in the first five seconds of each start), it gives half as many false candidates again, and its threshold depends on the colour of the noise outside the band, so a receiver whose noise changes shape (squelch opening, a carrier quieting the hiss) is deaf or stormy until the 30 s median catches up. Proposal 1 does not have that dependence.

### 3. Find out why the payload's curve at format 192 is shallow (investigation, then probably receiver only): ANSWERED BY THE REVIEW

It is the timing follower (`PayloadPass.FollowSymbol`). Fixing it is worth more than the detector on a real link, and is its own piece of work.

Half the bursts at -20, nine in ten at -16.6. If it can be made as steep as the header's that is about 2 dB at the nine-in-ten point, on top of proposal 1. Not investigated here. No risk in looking.

### 4. A detector that does not need the tones in step (receiver only): not recommended now

Summing the correlation of several slices of the band by magnitude would win back the 0.7 dB a high-pass's phase costs the detector (more on a real radio's audio response, which this did not measure). After proposal 1 the detector has 8 to 10 dB in hand over the payload, so this buys nothing at the edge of reach. Worth revisiting only if bench recordings show real radios' phase response costing the correlation far more than these filters do. A bench-only sketch (the `subband` part, same false-candidate rate for each) says more: it is worse everywhere it was tried. Bursts found of 200 at level -26: flat path, one slice (the present correlation with in-band energy) 194, two slices 132, four 96, eight 43; 300 Hz at the transmitter 167, 81, 50, 21; 400 Hz at the receiver 150, 68, 40, 14. Summing by magnitude costs 1.5 to 3 dB and these filters' phase costs under 1.

### 5. On-air changes: none needed for reach: NOT ESTABLISHED

**Corrected:** with the detector and the timing fixed the header stops first contact, and most on radios with a low cut. Whether the 1.5 kHz opening should change (a fourth header symbol, or header tones kept off the low edge) is being measured separately with the timing fix standing in; the points below were written before that was known and the first two do not stand.

- **A first contact that does not lean on the bottom tones:** not needed. With proposal 1 a 300 or 400 Hz cut costs 0.1 to 0.8 dB.
- **More training symbols or a different opening for the 1.5 kHz opening:** not needed. Detection has margin once fixed and the header is within 2 dB of its bound.
- **The full-band opening** (one training symbol, one header symbol) is what stops the slowest wide formats, level with their payload. A longer one would help those formats, but they are not the reach formats, so it is not a reach question. If the opening is changed for other reasons it is worth another header symbol.
- **A slower first-contact payload** is the only thing that would move reach past about -17, by on-air change. No evidence here that it is wanted yet.

## Limits, and what was not done

- **The payload and whole-chain figures contain a receiver fault** (the timing follower), found by the review and not by this investigation.
- **Simulator only, and the simulator's noise is not a radio's below threshold.** See the comparison with the sensitivity study. The FM-shaped figures are the favourable case for the fix. On the sensitivity study's link model, with 8 kHz audio, the fix recovers nothing for format 192; it was not possible in the time to rerun that model with wide audio or with a low transmit level, which are the two cases where I expect the detector to be the limit on a real radio.
- **Two burst lengths.** A 20-byte first contact throughout, and 128 bytes on the flat path only.
- **Steady noise.** No fading, impulses, clock offset or other stations. The false-candidate counts are on steady noise; noise that changes shape under the `band` detector was reasoned about, not measured.
- **The `band` switch is an experiment**, filtering each frame circularly. It is good enough to show where the cliff goes; it is not the implementation.
- **The two-station runs of #153 were not rerun with the switches.** The bench and the single listening `Station` agree with #153's present-code cliffs (flat: delivers at -12, nothing at -14; wide: 0 and -2; low cut: -10 and -12), so I expect the two-station cliff to move the same way, but a link also needs the adaptation rules to behave at the new edge and that is not measured here.
- **Not seen or tested:** the carrier-sense question raised alongside this (a skip before the first hiss floor is taken). These runs never transmit.

## Run it again

On a build box, from the repository root:

```sh
dotnet build tests/M0LTE.OfdmFm.Tests -c Release
T=tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests
run() { SM_REACH_BENCH=1 SM_HOSTILE_OUT=$PWD/$1.txt env "${@:2}" $T -class M0LTE.OfdmFm.Tests.ReachBench; }

run calib   SM_REACH_PARTS=calib
run stagesA SM_REACH_PARTS=stages SM_REACH_CASES=flat-lp8,txhp300-lp8,rxhp300-lp8,txhp400-lp8,rxhp400-lp8 SM_REACH_LEVELS=-32:-4:1
run stagesC SM_REACH_PARTS=stages SM_REACH_VARIANTS=current SM_REACH_CASES=txhp300circ-lp8,txhp300mag-lp8,txhp400circ-lp8,txhp400mag-lp8 SM_REACH_LEVELS=-18:-6:1
run false   SM_REACH_PARTS=false
run offset  SM_REACH_PARTS=offset SM_REACH_CASES=flat-lp8,txhp400-lp8
run station SM_REACH_PARTS=station SM_REACH_CASES=flat-lp8,flat-wide,txhp300-lp8 SM_REACH_LEVELS=-30:4:2
run w192    SM_REACH_PARTS=calib,stages SM_REACH_NOISE=white SM_REACH_CASES=flat-lp8 SM_REACH_LEVELS=-30:-6:1
run w0      SM_REACH_PARTS=calib,stages SM_REACH_NOISE=white SM_REACH_FORMAT=0 SM_REACH_CASES=flat-lp8 SM_REACH_LEVELS=-30:-6:1
run f0      SM_REACH_PARTS=calib,stages SM_REACH_FORMAT=0 SM_REACH_CASES=flat-lp8 SM_REACH_LEVELS=-14:10:1
run w192b128 SM_REACH_PARTS=stages SM_REACH_NOISE=white SM_REACH_BYTES=128 SM_REACH_VARIANTS=current SM_REACH_CASES=flat-lp8 SM_REACH_LEVELS=-22:-8:1
run f192b128 SM_REACH_PARTS=stages SM_REACH_BYTES=128 SM_REACH_VARIANTS=band SM_REACH_CASES=flat-lp8 SM_REACH_LEVELS=-24:-8:1
run subband SM_REACH_PARTS=subband SM_REACH_CASES=flat-lp8,txhp300-lp8,txhp400-lp8,rxhp400-lp8 SM_REACH_LEVELS=-34:-20:1
run stagesB1 SM_REACH_PARTS=stages SM_REACH_VARIANTS=current SM_REACH_CASES=flat-wide,txhp300-wide SM_REACH_LEVELS=-6:4:1
run stagesB2 SM_REACH_PARTS=stages SM_REACH_VARIANTS=band,nofloor SM_REACH_CASES=flat-wide SM_REACH_LEVELS=-32:-12:1

# the sensitivity study's link model, standing floor and lowered floor
dotnet build tools/Sensitivity -c Release
S=tools/Sensitivity/bin/Release/net10.0/Sensitivity
$S reach --threads 16 --only "ofdm-192|data-5k|128,ofdm-0|data-5k|128,ofdm-96|data-5k|128"
SENS_LEAST=0.01 $S reach --threads 16 --only "ofdm-192|data-5k|128,ofdm-0|data-5k|128,ofdm-96|data-5k|128"

python3 tools/reach/summ.py stagesA.txt stagesB1.txt stagesB2.txt stagesC.txt     # the 50% / 90% tables
python3 tools/reach/summ.py stagesA.txt --rows=flat-lp8,current                  # one case, every level
python3 tools/reach/bounds.py calib.txt                                           # the bounds
```

`SM_REACH_THREADS` sets how many streams run side by side (default 20). The stage tables take about 7 thread-seconds a stream; `stagesA` is 3480 streams. The raw output of the runs behind this document is in `tools/reach/runs/`.
