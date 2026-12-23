# Loading shapes and the safety margin: sizing before building (#113, #158)

Status: measurement, 23 December 2026; corrected after review and extended with simulator measurements the same day. Nothing here changes the modem. Sections 1 and 2 are arithmetic on the library's own tables, so every rate there is an upper bound on a real receiver. Section 3 is the real renderer and receiver in the simulator.

## Corrected after review, 23 December 2026

The first issue of this page was reviewed adversarially the day it was written. Its sums reproduced exactly; two modelling choices and one misread of the code changed its conclusions. They are corrected in place below, and this note records what changed so the first issue's claims are not silently gone.

1. **Drive on a stepped-down shape.** The first issue held a shaped format to its rate step's own drive, so a shape stepped down from a 0 dB step stayed at 0 dB even when it carried under 5 bits a tone. The library's rule drives by information rate. With drive following the rate carried, four step-down shapes gain +5.0 / +8.6 / +10.9 (choosing / held-out / sloping paths, no distortion) where the first issue had +2.1 / +3.4. The first issue's headline, "shapes gain no more than finer rate steps", was wrong.
2. **The "bench" distortion ceiling.** The first issue put the peak limit's distortion at 14 dB at 6 dB of drive, from a sentence in `docs/adaptation-protocol.md`. That figure is on the common footing (a full-band burst at full drive), not on the tone. Measured on the renderer's own bursts it is 23 dB at 6 dB of drive, 35.5 at 3 and over 50 at 0 (section 3), which matches the lab figure the first issue also showed. The first issue also took the 3 dB margin off the distortion, which is known exactly. The "bench" column is removed; "shrinks by a factor of three" was wrong.
3. **Where the margin loop settles.** The first issue said one lost burst in fifty. Most random losses on a steady busy link are classed "hit at the start" and are not held against the path, so the balance by the code is nearer 6.5%. Section 3 measures it: 1.4 to 2.2% in four cases of six and 4.7 and 7.1% in the two where the let-off is used.
4. **Whether 3 dB is too much.** The first issue left this open and leaned towards "perhaps". The existing ladders in `docs/sensitivity.md` and `docs/tilt.md` already put the half-decode point near 1.6 dB of table margin, and section 3 measures 2.2 to 3 dB through the station's own receive path. There is nothing spare.
5. **"One rate step faster."** 9.80 kbit/s is not one step above 8.77; the two need the same level by the table. The pair one step apart is 8.66 and 9.80. The inference of a spread under 0.7 dB from that pair is withdrawn.

Also added from the review: the share of the loading bound stated against schemes with rate steps, not only the no-steps bound; the ladder finding by band and noise shape; the 3% change rule's effect on finer steps; and #113's 43 kbit/s, which is roughly reproduced once a real receiver's shortfall is added.

## Summary

**For this release: no constellation-rule change, no size field, no shapes.** The numbers:

- **By the table, with the peak limit's distortion counted,** four step-down shapes in 2 header bits gain +4.6 / +7.9 / +10.0% (choosing paths / held-out paths / sloping paths), a 2-bit constellation size field +4.4 / +7.1 / +8.8, and the same 2 bits spent on finer rate steps +3.0 / +4.1 / +4.2. Lowering the constellation rule's 0.8 to 0.55 costs no bits and gains +2.1 / +4.1.
- **The real decoder does not deliver the bigger-constellation part in full.** At the same information rate a constellation one size bigger, with the code rate lowered to match, needs 0.4 dB more than the table says on a flat path and 0.9 dB more through a sloping one; two sizes bigger 0.7 and 2.3 dB more. 256 points near rate 0.4 and 1024 near 0.5 are 3 to 8 dB short through the slope. Charged with that, the 2-bit size field is worth +2.2 / +4.0 / +5.2 (flat-path penalty) or +0.8 / +1.5 / +1.9 (slope penalty), no better than finer rate steps, for 0.16 dB of header reach and four times the formats. A changed rule would also cost a flat path about 0.8 dB at every step it moves.
- **Shapes are the one part still standing on the table alone.** Two-thirds of their gain is the extra drive a stepped-down format earns under the library's rule, and no decoder measurement of a shaped burst exists; it needs loading by tone in the renderer and the payload pass. Too large and too uncertain for this release; it is what #113 should keep.
- **A bigger finding than any of those: the real decoder is 1.3 to 7 dB short of the bits table, and the shortfall depends on the code rate** (1.5 to 2.3 dB at rates of 0.65 to 0.8, 2.1 to 3 dB near 0.5, 3 to 7 dB under 0.35), and is 1 to 1.5 dB more again through a sloping path. One margin therefore means different things for different formats. A table of that shortfall by rate step, folded into the margin arithmetic, would cost nothing on air.

**The margin has nothing spare.** Through the station's own receive path, half the bursts fail at 2.3 to 3.0 dB of arithmetic margin and 2% at 3.2 to 4.4 dB (spread 0.4 to 0.7 dB), on flat, wall and sloping paths, weak to strong. At exactly 3 dB about one burst in four fails at 6 dB of drive. The modem works because the fastest format with 3 dB in hand usually has more, and the loop adds the rest: on a steady link the formats in use have 3.6 to 4.5 dB. Faster descent of the margin (the first issue's "measurement B") is not worth running.

**The "hit at the start" let-off should be narrowed.** A steady busy link settles at 1.4 to 2.2% payload loss in four cases of six, where the let-off is hardly used, and at 4.7 and 7.1% in the two where it is; with the let-off off those two are 2.2 and 3.8%. Delivered throughput is the same either way within the seed scatter (-1.4% and +3.7%). So it doubles the losses where it acts and buys nothing on a steady path. It exists for real hits (#123), which a steady simulated path does not have, so narrow it (for example, one let-off in fifty bursts, the loop's own target) and judge that on the loss baseline, not remove it on this evidence alone.

**The ladder and the drive steps can stay.** The 4 to 5 dB gaps where the drive falls are real by the table, but a five-drive ladder gains +0.5% on average (up to +2.5% at strong signal), because the design's sixteen tops already fill them. Which steps are "beaten" depends on band and noise shape by the table, and the decoder's shortfall by code rate reorders them again; that is the calibration above, not a ladder change.

**Other results that stand from the first issue:** power tilt across the tones gains 0 to 3% before its bandwidth cost and is not a substitute; a decibel of margin costs 6 to 24% of rate at weak signal, 5 to 16% at medium, 3 to 6% at strong; with receivers band-limited at 8 kHz no burst was lost to its header down to -8 dB, while with wide receive audio every burst at -8 dB and two-thirds at 0 dB were not found.

## Method

`tools/band-edges/shapes.py`, built on `prize.py` from the band-edges probe (the same bits-a-tone table `link-gmi.txt`, rate ladder, drive rule, margin lattice, path models and level classes as #154's table).

- **The design's scheme** (the baseline for every gain here): sixteen tops, four low edges, 32 rate steps, one constellation by the rule, as `docs/dev/on-air-change-158.md` on the design branch. It is `prize.py`'s "16 tops, 4 low edges" column; `shapes.py check` confirms the two agree to rounding on 80 points.
- **A shaped format** is (low edge, top edge, rate step, shape). The rate step gives a base constellation m and a code rate c = bits a tone / m, as now. The shape moves the constellation on some tones by whole sizes (1, 2, 4, 6, 8, 10 bits; never under 1 bit). The burst keeps one code rate: it carries c times the sum of the tones' constellation bits, and holds when the bits table, summed over the tones with each tone read from its own constellation's row, reaches that with the margin taken off. **Its drive follows the information bits a tone it really carries**, by the library's own rule (6 dB to 2.5, 3 dB to 5, then 0); the receiver knows step and shape, so that costs no header bits. (Corrected after review: the first issue held a shape to its rate step's own drive. `SHAPES_DRIVE=capped` gives those figures.)
- **Candidates**: 155 shapes. 51 only step down from the rule's constellation: one size down above a knee (seven knees from 500 Hz to 4 kHz), staircases down by a size every half octave, octave or two octaves above each knee, staircases every 500, 1000 or 2000 Hz, one to four steps at fractions of the format's own band, and a step down under 400 or 600 Hz. Each of those again with the whole band one size bigger than the rule, and two sizes bigger; plus three sizes bigger and one size smaller throughout.
- **Choosing a family honestly.** Seven paths are used to choose: flat data port, sharp 300 Hz cut, 500 Hz cut, voice 300 Hz to 3 kHz, brick wall, and synthetic slopes of 3 and 9 dB an octave. Seven are held out: the measured Winchester curve at the transmitter and at the receiver, slopes of 6 and 12 dB an octave, a 6 dB an octave slope that starts at 1.5 kHz, the tilt lab's measured sloping port, and the voice path cut at the receiver. Each with FM-shaped and flat noise. The score is the mean over (path, noise, level class) cells, each cell the mean over its 1 dB level steps of the gain over the design's scheme. A third score is over the seven paths that slope at the transmitter (two of them choosing paths). A family always contains the uniform shape. Every combination is tried for 2 and 4 members; 8 members are grown from the best 4 by adding the best one at a time and then swapping while any swap helps. The choice is also made the other way round (on the held-out paths) and on all paths at once, to show how much fitting there is.
- **Controls.** The flat path. A uniform scheme with 63, 125 or 249 rate steps on the same geometric ladder (1, 2 or 3 header bits). A uniform scheme with a choice of constellation size (the rule's, or one to three sizes bigger), alone and with finer steps. And bounds with no rate steps at all: one constellation by the rule, the best single constellation, and ideal loading by tone (each tone on whichever constellation carries most), on the design's bands and on any contiguous band.
- **The peak limit's distortion.** The library's margin arithmetic treats drive as free. Two cases are shown: none, and "limit", a ceiling on every tone's signal to noise of 23, 35.5 and 53 dB at 6, 3 and 0 dB of drive. Those are measured on the renderer's own bursts (`ConstellationThresholdProbe.ClipCeiling`, table in section 3). The distortion is known exactly, so the 3 dB margin is not taken off it. The baseline is recomputed under the same ceiling.
- **Level classes** as `prize.py`: 1 dB steps of level from -22 to 50 dB (signal to noise on a tone at 1 kHz for a full-band burst at full drive), grouped by what the flat path does with today's formats: weak 0.4 to 3 kbit/s, medium 3 to 15, strong over 15.
- **Header cost**: 10 log10 of the bit ratio from 55 bits. One bit is 0.08 dB of header reach, two 0.16 dB, three 0.23 dB.

### Limits of the model

- It assumes a code that reaches the table's figures at every code rate and constellation. Section 3 measures that it does not: the real decoder is 1.3 to 7 dB short of the table, further at low code rates and on a sloping path.
- No timing, channel estimation or equaliser loss.
- The design only changes format for a gain of 3% on two bursts running, so schemes whose gain is in many small rate steps (125 or 249 steps) would not deliver their full figure in use.
- The paths are models. A transmit-side response takes signal only; a receive-side one takes signal and noise alike.

## 1. Shapes (arithmetic)

### The families chosen (with the peak limit's distortion)

- steps down only, 2 members (1 header bit, 0.08 dB of header reach): uniform; one size down above 0.25, 0.50 of the band
- steps down only, 4 members (2 header bits, 0.16 dB of header reach): uniform; one size down above 700 Hz; one size down above 0.25, 0.50 of the band; one size down above 0.25, 0.50, 0.75 of the band
- steps down only, 8 members (3 header bits, 0.23 dB of header reach): uniform; one size down above 700 Hz; one size down above 0.25, 0.50 of the band; one size down above 0.25, 0.50, 0.75 of the band; one size down above 0.75 of the band; one size down above 0.20, 0.40, 0.60, 0.80 of the band; one size down above 0.50 of the band; down a size at 500 Hz and every octave above
- any candidate, 2 members (1 header bit, 0.08 dB of header reach): uniform; two sizes bigger than the rule, then down a size at 500 Hz and every octave above
- any candidate, 4 members (2 header bits, 0.16 dB of header reach): uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band
- any candidate, 8 members (3 header bits, 0.23 dB of header reach): uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band; one size bigger than the rule, then one size down above 0.25 of the band; one size bigger than the rule, then down a size at 2800 Hz and every octave above; one size bigger than the rule, then one size down above 0.20, 0.40, 0.60, 0.80 of the band; two sizes bigger than the rule, then one size down above 500 Hz

### Mean gain over the design's scheme, percent

Choosing paths / held-out paths / the seven paths that slope at the transmitter. The family is chosen afresh under each assumption.

| Scheme | Header bits | No distortion | With the peak limit's distortion |
|---|---|---|---|
| 2 shapes, steps down only | 1 | +3.5 / +6.6 / +8.5 | +3.3 / +5.9 / +7.7 |
| 4 shapes, steps down only | 2 | +5.0 / +8.6 / +10.9 | +4.6 / +7.9 / +10.0 |
| 8 shapes, steps down only | 3 | +5.9 / +10.0 / +12.3 | +5.5 / +9.2 / +11.1 |
| 2 shapes, any candidate | 1 | +4.5 / +7.8 / +10.3 | +3.9 / +6.7 / +8.7 |
| 4 shapes, any candidate | 2 | +5.9 / +10.1 / +12.7 | +5.4 / +9.2 / +11.4 |
| 8 shapes, any candidate | 3 | +6.9 / +11.4 / +14.1 | +6.2 / +10.0 / +12.2 |
| all 51 step-down candidates at once | n/a | +7.1 / +11.6 / +14.1 | +6.4 / +10.3 / +12.4 |
| all 155 candidates at once | n/a | +8.3 / +13.1 / +15.9 | +7.4 / +11.6 / +13.9 |
| one constellation throughout: the rule's or one size bigger | 1 | +2.8 / +4.5 / +5.6 | +2.7 / +4.2 / +5.1 |
| one constellation throughout: the rule's, one, two or three sizes bigger | 2 | +5.0 / +8.2 / +10.4 | +4.4 / +7.1 / +8.8 |
| finer rate steps, 63, rule's constellation | 1 | +1.7 / +2.2 / +2.1 | +1.8 / +2.2 / +2.1 |
| finer rate steps, 125, rule's constellation | 2 | +3.0 / +4.1 / +4.3 | +3.0 / +4.1 / +4.2 |
| finer rate steps, 249, rule's constellation | 3 | +3.6 / +4.9 / +5.1 | +3.6 / +4.9 / +5.0 |
| 63 rate steps and the rule's or one size bigger | 2 | +4.1 / +6.1 / +7.2 | +3.9 / +5.9 / +6.8 |
| 63 rate steps and the rule's to three sizes bigger | 3 | +6.1 / +9.7 / +12.0 | +5.5 / +8.6 / +10.3 |
| 125 rate steps and the rule's or one size bigger | 3 | +4.7 / +7.0 / +8.0 | +4.5 / +6.8 / +7.6 |
| 125 rate steps and the rule's to three sizes bigger | 4 | +6.8 / +10.6 / +12.9 | +6.1 / +9.4 / +11.2 |
| 249 rate steps and the rule's to three sizes bigger | 5 | +7.1 / +11.2 / +13.5 | +6.4 / +9.8 / +11.6 |
| uniform, no rate steps, constellation by the rule | n/a | +4.7 / +6.1 / +6.1 | +4.7 / +6.0 / +6.0 |
| uniform, no rate steps, best single constellation | n/a | +8.6 / +12.8 / +15.0 | +7.6 / +11.1 / +12.5 |
| ideal loading by tone, no rate steps, design's bands | n/a | +10.3 / +15.4 / +18.2 | +9.2 / +13.4 / +15.4 |
| ideal loading by tone, no rate steps, any band | n/a | +11.1 / +17.2 / +20.2 | +9.9 / +15.0 / +17.1 |

On the sloping paths, as a share of the loading bound's gain (+15.4): one constellation throughout: the rule's or one size bigger (1 bit): 33%; one constellation throughout: the rule's, one, two or three sizes bigger (2 bits): 57%; finer rate steps, 63 (1 bit), rule's constellation: 14%; finer rate steps, 125 (2 bits), rule's constellation: 27%; finer rate steps, 249 (3 bits), rule's constellation: 32%; 63 rate steps and the rule's or one size bigger (2 bits): 44%; 63 rate steps and the rule's to three sizes bigger (3 bits): 67%; 125 rate steps and the rule's or one size bigger (3 bits): 49%; 125 rate steps and the rule's to three sizes bigger (4 bits): 72%; 249 rate steps and the rule's to three sizes bigger (5 bits): 75%; uniform, no rate steps, constellation by the rule: 39%; uniform, no rate steps, best single constellation: 81%.

With the drive held to the rate step's own, as the first issue had it (no distortion), the step-down families read +1.2 / +2.2 / +2.3, +2.1 / +3.4 / +3.5 and +2.6 / +4.4 / +4.6 for 2, 4 and 8 shapes: under finer rate steps. That was the basis of the first issue's "no more than finer rate steps", and it was an artefact of that drive choice.

How much the choice was fitted (with distortion): chosen on the choosing paths, on the held-out paths, and on every path, each scored on all three sets.

| Scheme | Chosen on | Scored on choosing paths | Scored on held-out paths | Scored on the sloping paths |
|---|---|---|---|---|
| 2 shapes, steps down only | choosing paths | +3.3 | +5.9 | +7.7 |
| 2 shapes, steps down only | held-out paths (the other way round) | +3.3 | +5.9 | +7.7 |
| 2 shapes, steps down only | every path (fitted to its own test) | +3.3 | +5.9 | +7.7 |
| 4 shapes, steps down only | choosing paths | +4.6 | +7.9 | +10.0 |
| 4 shapes, steps down only | held-out paths (the other way round) | +4.4 | +8.0 | +10.1 |
| 4 shapes, steps down only | every path (fitted to its own test) | +4.6 | +7.9 | +10.0 |
| 8 shapes, steps down only | choosing paths | +5.5 | +9.2 | +11.1 |
| 8 shapes, steps down only | held-out paths (the other way round) | +5.5 | +9.3 | +11.2 |
| 8 shapes, steps down only | every path (fitted to its own test) | +5.4 | +9.2 | +11.2 |
| 2 shapes, any candidate | choosing paths | +3.9 | +6.7 | +8.7 |
| 2 shapes, any candidate | held-out paths (the other way round) | +3.9 | +6.7 | +8.7 |
| 2 shapes, any candidate | every path (fitted to its own test) | +3.9 | +6.7 | +8.7 |
| 4 shapes, any candidate | choosing paths | +5.4 | +9.2 | +11.4 |
| 4 shapes, any candidate | held-out paths (the other way round) | +5.4 | +9.2 | +11.4 |
| 4 shapes, any candidate | every path (fitted to its own test) | +5.4 | +9.2 | +11.4 |
| 8 shapes, any candidate | choosing paths | +6.2 | +10.0 | +12.2 |
| 8 shapes, any candidate | held-out paths (the other way round) | +6.1 | +10.2 | +12.5 |
| 8 shapes, any candidate | every path (fitted to its own test) | +6.2 | +10.2 | +12.4 |

Reading it (the "limit" column, which is the honest one):

- Four step-down shapes in 2 header bits: +4.6 / +7.9 / +10.0. A 2-bit constellation size with one constellation throughout: +4.4 / +7.1 / +8.8. 125 rate steps in the same 2 bits: +3.0 / +4.1 / +4.2. So on this arithmetic shapes and a size field are about level with each other and 3 to 6 points ahead of finer steps on paths that slope, and 1.5 points ahead on the rest.
- The best four shapes of any kind (bigger than the rule, then stepping down): +5.4 / +9.2 / +11.4.
- The best single constellation with no rate steps reaches 81% of the loading bound's gain on the sloping paths, but about a third of that is from having no rate steps. Real schemes reach 57% with four sizes in 2 bits, 67% with 63 steps as well, 75% at 5 bits.
- All of this is the table's view. Section 3 measures the decoder, and the decoder does not deliver the bigger-constellation part.

### By path, with distortion: gain over the design's scheme, percent, weak / medium / strong

| Noise | Path | Held out | 4 shapes, down only | 8 shapes, down only | 2 shapes, any | 4 shapes, any | 8 shapes, any | Rule's or one size bigger | Rule's to three sizes bigger | 125 rate steps | 63 steps and one size bigger | Uniform, no steps, best constellation | Loading bound | Loading bound, any band |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| FM | Flat data port | no | +4 / +7 / +5 | +5 / +7 / +6 | +3 / +6 / +4 | +4 / +8 / +6 | +5 / +8 / +7 | +2 / +4 / +2 | +3 / +6 / +5 | +5 / +3 / +4 | +5 / +4 / +5 | +7 / +7 / +8 | +8 / +11 / +10 | +10 / +12 / +10 |
| FM | Sharp 300 Hz cut | no | +2 / +6 / +4 | +3 / +6 / +6 | +2 / +4 / +4 | +2 / +6 / +6 | +3 / +7 / +7 | +2 / +3 / +2 | +2 / +4 / +4 | +3 / +3 / +4 | +3 / +3 / +4 | +5 / +6 / +7 | +6 / +9 / +9 | +8 / +10 / +9 |
| FM | 500 Hz cut | no | +0 / +2 / +4 | +1 / +3 / +5 | +0 / +2 / +4 | +1 / +4 / +6 | +2 / +4 / +6 | +1 / +1 / +2 | +1 / +2 / +4 | +2 / +2 / +4 | +2 / +2 / +5 | +4 / +3 / +6 | +4 / +6 / +8 | +5 / +6 / +8 |
| FM | Voice, 300 Hz to 3 kHz | no | +2 / +5 / +6 | +3 / +6 / +8 | +2 / +4 / +6 | +2 / +7 / +8 | +3 / +7 / +8 | +2 / +4 / +3 | +2 / +5 / +7 | +3 / +3 / +5 | +3 / +5 / +6 | +5 / +7 / +10 | +6 / +10 / +12 | +8 / +11 / +12 |
| FM | Brick wall at 2.6 kHz | no | +0 / +1 / +3 | +1 / +1 / +4 | +0 / +1 / +2 | +1 / +2 / +4 | +2 / +3 / +4 | +2 / +2 / +2 | +2 / +3 / +4 | +2 / +1 / +3 | +3 / +2 / +4 | +4 / +4 / +6 | +4 / +5 / +7 | +4 / +6 / +7 |
| FM | Slope, 3 dB an octave | no | +7 / +15 / +10 | +9 / +15 / +12 | +7 / +13 / +10 | +10 / +16 / +12 | +10 / +16 / +13 | +5 / +8 / +5 | +7 / +12 / +10 | +4 / +3 / +5 | +7 / +8 / +7 | +10 / +15 / +13 | +13 / +20 / +16 | +16 / +21 / +17 |
| FM | Slope, 9 dB an octave | no | +15 / +20 / +16 | +16 / +22 / +18 | +15 / +19 / +15 | +18 / +22 / +18 | +19 / +23 / +19 | +8 / +9 / +6 | +15 / +16 / +14 | +4 / +7 / +6 | +9 / +13 / +9 | +18 / +22 / +20 | +22 / +26 / +22 | +25 / +26 / +23 |
| FM | Sloping radio (Winchester) | yes | +7 / +14 / +14 | +9 / +14 / +15 | +6 / +13 / +12 | +9 / +15 / +15 | +10 / +16 / +15 | +5 / +8 / +6 | +7 / +12 / +12 | +4 / +5 / +5 | +7 / +9 / +8 | +10 / +15 / +17 | +13 / +19 / +19 | +16 / +20 / +20 |
| FM | Slope, 6 dB an octave | yes | +12 / +17 / +17 | +13 / +18 / +19 | +10 / +17 / +16 | +14 / +18 / +19 | +14 / +19 / +19 | +6 / +10 / +8 | +11 / +16 / +15 | +3 / +5 / +8 | +7 / +11 / +11 | +13 / +19 / +19 | +18 / +23 / +23 | +20 / +24 / +23 |
| FM | Slope, 12 dB an octave | yes | +19 / +20 / +14 | +20 / +23 / +16 | +18 / +16 / +11 | +22 / +22 / +16 | +23 / +22 / +16 | +12 / +6 / +4 | +19 / +17 / +12 | +6 / +6 / +4 | +13 / +10 / +5 | +24 / +23 / +18 | +28 / +26 / +20 | +30 / +27 / +21 |
| FM | Slope, 6 dB an octave above 1.5 kHz | yes | +4 / +9 / +13 | +5 / +9 / +14 | +3 / +8 / +12 | +4 / +10 / +15 | +5 / +11 / +16 | +2 / +6 / +7 | +3 / +8 / +12 | +5 / +3 / +6 | +5 / +6 / +10 | +7 / +10 / +16 | +8 / +14 / +19 | +10 / +15 / +19 |
| FM | Tilt lab's measured sloping port | yes | +9 / +11 / +14 | +13 / +12 / +16 | +5 / +10 / +13 | +13 / +13 / +15 | +14 / +13 / +16 | +6 / +6 / +7 | +6 / +10 / +12 | +5 / +3 / +6 | +9 / +6 / +9 | +14 / +12 / +17 | +18 / +17 / +20 | +42 / +18 / +20 |
| FM | Voice, cut at the receiver | yes | +4 / +7 / +5 | +5 / +7 / +7 | +3 / +6 / +4 | +4 / +8 / +7 | +5 / +8 / +8 | +2 / +4 / +2 | +3 / +6 / +6 | +5 / +3 / +5 | +5 / +4 / +5 | +7 / +7 / +9 | +8 / +11 / +11 | +10 / +12 / +11 |
| FM | Winchester curve at the receiver | yes | +4 / +7 / +5 | +5 / +7 / +7 | +3 / +6 / +4 | +4 / +8 / +7 | +5 / +8 / +8 | +2 / +4 / +2 | +3 / +6 / +4 | +5 / +3 / +5 | +5 / +4 / +5 | +7 / +7 / +8 | +8 / +11 / +11 | +10 / +12 / +11 |
| Flat | Flat data port | no | +1 / +2 / +2 | +1 / +2 / +2 | +0 / +0 / +1 | +0 / +1 / +2 | +2 / +2 / +3 | +0 / +1 / +2 | +0 / +1 / +3 | +1 / +3 / +3 | +1 / +2 / +3 | +10 / +4 / +4 | +10 / +4 / +4 | +10 / +4 / +4 |
| Flat | Sharp 300 Hz cut | no | +1 / +2 / +2 | +1 / +2 / +2 | +0 / +0 / +1 | +0 / +1 / +2 | +2 / +2 / +3 | +1 / +1 / +2 | +1 / +1 / +2 | +1 / +2 / +3 | +1 / +2 / +3 | +10 / +3 / +4 | +10 / +3 / +4 | +10 / +3 / +4 |
| Flat | 500 Hz cut | no | +1 / +2 / +1 | +2 / +2 / +2 | +1 / +0 / +1 | +0 / +1 / +2 | +2 / +1 / +2 | +1 / +1 / +1 | +1 / +1 / +2 | +2 / +2 / +3 | +2 / +2 / +3 | +13 / +3 / +3 | +13 / +3 / +3 | +14 / +3 / +3 |
| Flat | Voice, 300 Hz to 3 kHz | no | +0 / +0 / +3 | +0 / +0 / +5 | +0 / +0 / +2 | +0 / +0 / +5 | +0 / +1 / +6 | +0 / +0 / +3 | +0 / +0 / +5 | +1 / +1 / +4 | +1 / +1 / +5 | +4 / +3 / +8 | +4 / +3 / +9 | +4 / +3 / +10 |
| Flat | Brick wall at 2.6 kHz | no | +1 / +1 / +1 | +1 / +1 / +2 | +0 / +0 / +1 | +0 / +0 / +2 | +1 / +2 / +4 | +0 / +1 / +2 | +0 / +1 / +4 | +2 / +2 / +3 | +1 / +2 / +3 | +5 / +4 / +6 | +5 / +4 / +7 | +8 / +4 / +8 |
| Flat | Slope, 3 dB an octave | no | +2 / +2 / +2 | +2 / +4 / +4 | +1 / +1 / +2 | +2 / +3 / +4 | +3 / +4 / +4 | +1 / +2 / +2 | +1 / +2 / +3 | +1 / +2 / +4 | +1 / +3 / +4 | +3 / +4 / +5 | +5 / +6 / +6 | +5 / +6 / +6 |
| Flat | Slope, 9 dB an octave | no | +7 / +15 / +12 | +8 / +15 / +14 | +5 / +14 / +11 | +9 / +16 / +14 | +9 / +16 / +15 | +2 / +8 / +6 | +6 / +12 / +11 | +3 / +3 / +5 | +3 / +8 / +8 | +8 / +15 / +15 | +12 / +20 / +18 | +14 / +21 / +19 |
| Flat | Sloping radio (Winchester) | yes | +3 / +2 / +10 | +5 / +2 / +11 | +1 / +2 / +9 | +3 / +3 / +11 | +5 / +4 / +12 | +3 / +2 / +5 | +3 / +2 / +10 | +4 / +2 / +5 | +4 / +2 / +8 | +7 / +4 / +13 | +8 / +6 / +15 | +8 / +6 / +16 |
| Flat | Slope, 6 dB an octave | yes | +5 / +5 / +7 | +6 / +6 / +8 | +3 / +5 / +6 | +7 / +7 / +8 | +8 / +8 / +9 | +3 / +2 / +3 | +4 / +4 / +6 | +3 / +2 / +4 | +5 / +3 / +5 | +8 / +6 / +9 | +10 / +10 / +12 | +11 / +10 / +12 |
| Flat | Slope, 12 dB an octave | yes | +14 / +17 / +18 | +15 / +18 / +20 | +13 / +16 / +17 | +17 / +18 / +19 | +17 / +19 / +20 | +8 / +10 / +9 | +14 / +16 / +16 | +3 / +4 / +7 | +8 / +11 / +12 | +16 / +19 / +20 | +21 / +24 / +23 | +23 / +25 / +24 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | yes | +0 / +0 / +3 | +0 / +1 / +4 | +0 / +0 / +2 | +0 / +1 / +4 | +1 / +1 / +5 | +1 / +1 / +2 | +1 / +1 / +3 | +1 / +2 / +4 | +1 / +1 / +4 | +3 / +3 / +6 | +3 / +4 / +7 | +3 / +4 / +7 |
| Flat | Tilt lab's measured sloping port | yes | +4 / +3 / +9 | +6 / +3 / +10 | +0 / +1 / +8 | +4 / +4 / +11 | +7 / +5 / +11 | +2 / +2 / +5 | +2 / +3 / +8 | +5 / +3 / +5 | +3 / +4 / +7 | +12 / +6 / +12 | +12 / +8 / +14 | +26 / +8 / +15 |
| Flat | Voice, cut at the receiver | yes | +1 / +2 / +2 | +1 / +2 / +4 | +0 / +0 / +1 | +0 / +1 / +4 | +2 / +2 / +5 | +0 / +1 / +2 | +0 / +1 / +4 | +1 / +2 / +5 | +1 / +2 / +4 | +10 / +3 / +7 | +10 / +3 / +8 | +10 / +3 / +8 |
| Flat | Winchester curve at the receiver | yes | +1 / +2 / +2 | +1 / +2 / +5 | +0 / +0 / +1 | +0 / +1 / +5 | +2 / +2 / +6 | +0 / +1 / +2 | +0 / +1 / +3 | +1 / +3 / +6 | +1 / +2 / +5 | +10 / +4 / +8 | +10 / +4 / +9 | +10 / +4 / +9 |

### What a uniform constellation with one code already recovers by averaging

The first column is a modem with no averaging: every tone must carry the code rate by itself, so the worst tone in the band sets the rate. The second and third are one constellation on every tone with one code across them, with no rate steps. All as a share of ideal loading by tone (no distortion).

| Noise | Path | Every tone must hold the code rate alone | One constellation by the rule, one code across the tones | Best single constellation, one code across the tones |
|---|---|---|---|---|
| FM | Flat data port | 54 / 55 / 72 | 98 / 92 / 97 | 99 / 96 / 98 |
| FM | Sharp 300 Hz cut | 60 / 56 / 73 | 99 / 94 / 97 | 99 / 97 / 98 |
| FM | 500 Hz cut | 71 / 60 / 73 | 99 / 96 / 97 | 99 / 98 / 98 |
| FM | Voice, 300 Hz to 3 kHz | 60 / 58 / 65 | 99 / 94 / 95 | 99 / 97 / 99 |
| FM | Brick wall at 2.6 kHz | 78 / 72 / 74 | 100 / 97 / 97 | 100 / 99 / 99 |
| FM | Slope, 3 dB an octave | 40 / 48 / 57 | 92 / 84 / 91 | 97 / 95 / 98 |
| FM | Slope, 9 dB an octave | 28 / 45 / 50 | 82 / 82 / 87 | 96 / 97 / 98 |
| FM | Sloping radio (Winchester) | 39 / 51 / 53 | 93 / 85 / 90 | 97 / 97 / 98 |
| FM | Slope, 6 dB an octave | 33 / 46 / 52 | 87 / 80 / 88 | 96 / 96 / 97 |
| FM | Slope, 12 dB an octave | 25 / 45 / 51 | 79 / 83 / 87 | 96 / 97 / 98 |
| FM | Slope, 6 dB an octave above 1.5 kHz | 54 / 56 / 55 | 98 / 90 / 91 | 99 / 97 / 98 |
| FM | Tilt lab's measured sloping port | 20 / 47 / 53 | 91 / 88 / 88 | 97 / 97 / 97 |
| FM | Voice, cut at the receiver | 54 / 55 / 64 | 98 / 92 / 96 | 99 / 96 / 98 |
| FM | Winchester curve at the receiver | 54 / 55 / 67 | 98 / 92 / 96 | 99 / 96 / 98 |
| Flat | Flat data port | 100 / 100 / 100 | 96 / 100 / 100 | 100 / 100 / 100 |
| Flat | Sharp 300 Hz cut | 100 / 99 / 98 | 96 / 100 / 100 | 100 / 100 / 100 |
| Flat | 500 Hz cut | 47 / 57 / 87 | 96 / 100 / 100 | 100 / 100 / 100 |
| Flat | Voice, 300 Hz to 3 kHz | 95 / 86 / 69 | 99 / 100 / 97 | 100 / 100 / 99 |
| Flat | Brick wall at 2.6 kHz | 53 / 66 / 71 | 99 / 99 / 96 | 100 / 100 / 99 |
| Flat | Slope, 3 dB an octave | 66 / 64 / 83 | 98 / 98 / 99 | 98 / 98 / 99 |
| Flat | Slope, 9 dB an octave | 38 / 48 / 54 | 91 / 84 / 88 | 96 / 95 / 97 |
| Flat | Sloping radio (Winchester) | 65 / 64 / 56 | 99 / 98 / 92 | 99 / 98 / 98 |
| Flat | Slope, 6 dB an octave | 49 / 55 / 66 | 95 / 93 / 94 | 97 / 96 / 97 |
| Flat | Slope, 12 dB an octave | 32 / 44 / 51 | 83 / 79 / 86 | 96 / 96 / 97 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | 96 / 80 / 73 | 100 / 99 / 98 | 100 / 99 / 99 |
| Flat | Tilt lab's measured sloping port | 48 / 61 / 58 | 96 / 97 / 93 | 100 / 98 / 98 |
| Flat | Voice, cut at the receiver | 99 / 95 / 78 | 96 / 100 / 100 | 100 / 100 / 100 |
| Flat | Winchester curve at the receiver | 100 / 100 / 85 | 96 / 100 / 100 | 100 / 100 / 100 |

By the table, one code across the tones takes a sloping path from about half of what loading could carry to 80 to 93% with the rule's constellation and 96 to 98% with the best single constellation.

### No header bits at all: the constellation rule's 0.8 lowered

The rule picks the smallest constellation whose code rate is no more than 0.8. Lowering that brings the bigger constellation in sooner, on the same 32 steps and the same format number. With distortion:

| Noise | Path | 0.75 | 0.7 | 0.65 | 0.6 | 0.55 | 0.5 |
|---|---|---|---|---|---|---|---|
| FM | Flat data port | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +2 | +1 / +0 / +2 | +1 / +1 / +2 | +0 / +2 / +2 |
| FM | Sharp 300 Hz cut | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +2 | +1 / +0 / +2 | +1 / +1 / +2 | +0 / +2 / +2 |
| FM | 500 Hz cut | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +1 | +0 / +0 / +1 | -0 / +0 / +1 | -0 / -0 / +1 |
| FM | Voice, 300 Hz to 3 kHz | +0 / +0 / +0 | +1 / +0 / +2 | +1 / +0 / +2 | +1 / +0 / +2 | +1 / +2 / +4 | +0 / +2 / +4 |
| FM | Brick wall at 2.6 kHz | +0 / +0 / +0 | +0 / -0 / +1 | +0 / -0 / +1 | +0 / -0 / +1 | +0 / +0 / +2 | -0 / -0 / +2 |
| FM | Slope, 3 dB an octave | +0 / +0 / +0 | +2 / +0 / +3 | +2 / +0 / +4 | +3 / +0 / +4 | +4 / +8 / +6 | +5 / +9 / +6 |
| FM | Slope, 9 dB an octave | +1 / +0 / +0 | +2 / +7 / +5 | +4 / +10 / +6 | +4 / +10 / +6 | +8 / +16 / +11 | +11 / +16 / +11 |
| FM | Sloping radio (Winchester) | +0 / +0 / +0 | +1 / +3 / +4 | +1 / +5 / +4 | +2 / +5 / +5 | +2 / +9 / +9 | +3 / +10 / +9 |
| FM | Slope, 6 dB an octave | +0 / +1 / +1 | +2 / +5 / +7 | +2 / +7 / +8 | +2 / +7 / +9 | +5 / +12 / +13 | +7 / +12 / +13 |
| FM | Slope, 12 dB an octave | +2 / +0 / +0 | +4 / +7 / +3 | +7 / +10 / +4 | +7 / +10 / +4 | +13 / +14 / +9 | +14 / +14 / +9 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +0 / +0 / +0 | +1 / +0 / +5 | +1 / +0 / +6 | +1 / +0 / +7 | +1 / +4 / +8 | +0 / +4 / +8 |
| FM | Tilt lab's measured sloping port | +0 / +0 / +0 | +2 / +0 / +4 | +2 / +1 / +5 | +3 / +1 / +5 | +4 / +5 / +10 | +5 / +6 / +10 |
| FM | Voice, cut at the receiver | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +1 | +1 / +0 / +1 | +1 / +1 / +2 | +0 / +2 / +2 |
| FM | Winchester curve at the receiver | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +2 | +1 / +0 / +2 | +1 / +1 / +2 | +0 / +2 / +2 |
| Flat | Flat data port | +0 / +0 / +0 | +0 / +1 / +0 | +0 / +1 / -0 | +0 / -0 / -0 | +0 / -0 / -1 | +0 / -0 / -1 |
| Flat | Sharp 300 Hz cut | +0 / +0 / +0 | +0 / +1 / -0 | +0 / +1 / -0 | +0 / -0 / -0 | +0 / -0 / -1 | +0 / -0 / -1 |
| Flat | 500 Hz cut | +0 / +0 / +0 | +0 / +0 / -0 | +0 / +0 / -0 | +0 / -1 / -0 | +0 / -1 / -1 | +0 / -1 / -1 |
| Flat | Voice, 300 Hz to 3 kHz | +0 / +0 / +0 | +0 / +0 / +2 | +0 / +0 / +1 | +0 / -0 / +1 | +0 / -1 / +2 | -0 / -2 / +2 |
| Flat | Brick wall at 2.6 kHz | +0 / +0 / +0 | +0 / +1 / +1 | +0 / +1 / +1 | +0 / +1 / +1 | +0 / +1 / +1 | -0 / -0 / +1 |
| Flat | Slope, 3 dB an octave | +0 / +0 / +0 | +0 / +2 / +0 | +0 / +2 / +0 | +0 / +2 / +0 | +0 / +2 / +0 | -0 / +2 / -0 |
| Flat | Slope, 9 dB an octave | +0 / +0 / +0 | +0 / +0 / +2 | +0 / +0 / +3 | +0 / +0 / +4 | +2 / +9 / +7 | +2 / +11 / +8 |
| Flat | Sloping radio (Winchester) | +0 / +0 / +0 | +1 / +0 / +3 | +1 / +0 / +4 | +1 / +0 / +4 | +1 / +0 / +6 | +1 / -1 / +6 |
| Flat | Slope, 6 dB an octave | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +1 | +2 / +0 / +1 | +2 / +1 / +3 | +2 / +2 / +3 |
| Flat | Slope, 12 dB an octave | +0 / +1 / +0 | +0 / +3 / +8 | +0 / +7 / +9 | +0 / +7 / +10 | +7 / +10 / +13 | +9 / +11 / +13 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +0 | -0 / -0 / +0 | -0 / -0 / +0 |
| Flat | Tilt lab's measured sloping port | +0 / +0 / +0 | +0 / +1 / +3 | +0 / +1 / +4 | +0 / +2 / +4 | +0 / +2 / +5 | +0 / +2 / +6 |
| Flat | Voice, cut at the receiver | +0 / +0 / -0 | +0 / +0 / -0 | +0 / +0 / -0 | +0 / -1 / -0 | +0 / -1 / -1 | +0 / -1 / -1 |
| Flat | Winchester curve at the receiver | +0 / +0 / +0 | +0 / +1 / -0 | +0 / +1 / -0 | +0 / -0 / -1 | +0 / -0 / -1 | +0 / -0 / -2 |

Mean over cells, choosing paths then held-out paths: 0.75: +0.1, +0.1; 0.7: +0.9, +1.8; 0.65: +1.1, +2.3; 0.6: +1.1, +2.4; 0.55: +2.1, +4.1; 0.5: +2.2, +4.4

No distortion: Mean over cells, choosing paths then held-out paths: 0.75: +0.1, +0.1; 0.7: +0.9, +1.8; 0.65: +1.1, +2.3; 0.6: +1.1, +2.5; 0.55: +2.5, +4.8; 0.5: +2.7, +5.2

### The rate ladder: steps a faster one beats, and the gaps where the drive falls

The level at which each rate step first holds, by the table, for each band top and noise shape (`shapes.py ladder`, no distortion; with it the figures move by 0.1 dB).

| Noise | Top, Hz | Steps beaten by a faster one | Gap in level, dB: step 5 to 6 | 16 to 17 | 20 to 21 (drive 6 to 3 dB) | 25 to 26 (drive 3 to 0 dB) | Median gap of the other steps |
|---|---|---|---|---|---|---|---|
| FM-shaped | 8000 | 4, 5, 15, 16, 22 | -2.0 | -1.8 | +4.8 | +4.2 | +1.3 |
| FM-shaped | 5000 | 4, 5, 16 | -1.6 | -1.6 | +4.7 | +4.2 | +1.3 |
| FM-shaped | 4000 | 4, 5, 16 | -1.4 | -1.5 | +4.7 | +4.3 | +1.3 |
| FM-shaped | 3000 | 4, 5, 16 | -1.1 | -1.2 | +4.7 | +4.4 | +1.2 |
| FM-shaped | 2000 | 5, 16 | -0.7 | -0.7 | +4.6 | +4.6 | +1.1 |
| FM-shaped | 1500 | 5, 16 | -0.5 | -0.4 | +4.5 | +4.8 | +1.1 |
| FM-shaped | 1000 | 5 | -0.2 | +0.2 | +4.4 | +5.0 | +1.0 |
| even | 8000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 5000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 4000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 3000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 2000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 1500 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |
| even | 1000 | 5 | -0.2 | +0.7 | +4.2 | +5.2 | +0.9 |

Which steps are beaten depends on band and noise shape: with FM-shaped noise on the full band steps 4, 5, 15, 16 and 22; fewer in narrower bands; only step 5 with even noise. The steady defect is the 4 to 5 dB gap at steps 21 and 26, where the drive falls by 3 dB and its neighbours are about 1 dB apart. A ladder with a half-way drive on the two steps after each fall (4.5 dB on steps 21 and 22, 1.5 dB on 26 and 27; `shapes.py drives`) gains, with distortion, weak / medium / strong:

| Noise | Path | Five drives over three |
|---|---|---|
| FM | Flat data port | +0.0 / +0.0 / +1.2 |
| FM | Sharp 300 Hz cut | +0.0 / +0.0 / +1.2 |
| FM | 500 Hz cut | +0.0 / +0.0 / +1.9 |
| FM | Voice, 300 Hz to 3 kHz | +0.0 / +0.0 / +0.9 |
| FM | Brick wall at 2.6 kHz | +0.0 / +0.1 / +0.9 |
| FM | Slope, 3 dB an octave | +0.0 / +0.0 / +1.0 |
| FM | Slope, 9 dB an octave | +0.0 / +1.6 / +1.1 |
| FM | Sloping radio (Winchester) | +0.0 / +0.5 / +1.4 |
| FM | Slope, 6 dB an octave | +0.0 / +0.3 / +2.2 |
| FM | Slope, 12 dB an octave | +0.0 / +2.4 / +1.0 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +0.0 / +0.0 / +1.8 |
| FM | Tilt lab's measured sloping port | +0.0 / +0.0 / +0.9 |
| FM | Voice, cut at the receiver | +0.0 / +0.0 / +1.5 |
| FM | Winchester curve at the receiver | +0.0 / +0.0 / +1.2 |
| Flat | Flat data port | +0.0 / +0.0 / +1.9 |
| Flat | Sharp 300 Hz cut | +0.0 / +0.0 / +1.9 |
| Flat | 500 Hz cut | +0.0 / +0.0 / +1.8 |
| Flat | Voice, 300 Hz to 3 kHz | +0.0 / +0.0 / +0.8 |
| Flat | Brick wall at 2.6 kHz | +0.0 / +0.0 / +0.7 |
| Flat | Slope, 3 dB an octave | +0.0 / +0.0 / +1.3 |
| Flat | Slope, 9 dB an octave | +0.0 / +0.0 / +0.8 |
| Flat | Sloping radio (Winchester) | +0.0 / +0.0 / +0.8 |
| Flat | Slope, 6 dB an octave | +0.0 / +0.0 / +1.2 |
| Flat | Slope, 12 dB an octave | +0.0 / +0.0 / +2.5 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | +0.0 / +0.0 / +1.4 |
| Flat | Tilt lab's measured sloping port | +0.0 / +0.0 / +0.6 |
| Flat | Voice, cut at the receiver | +0.0 / +0.0 / +1.8 |
| Flat | Winchester curve at the receiver | +0.0 / +0.0 / +1.6 |

Mean over cells: +0.5

That is small because the design's sixteen tops already fill most of each gap with a format in a neighbouring band.

### Power shaping across the tones

One constellation, transmit power tilted upward by so many dB an octave across the band in use, total power kept, no cost charged for peaks or occupied bandwidth (no distortion).

| Noise | Path | 1.5 dB/oct | 3 dB/oct | 4.5 dB/oct | 6 dB/oct | 9 dB/oct | best of the six |
|---|---|---|---|---|---|---|---|
| FM | Flat data port | -2 / -1 / +0 | -7 / -4 / -1 | -13 / -12 / -4 | -19 / -18 / -9 | -30 / -30 / -19 | +0 / +0 / +0 |
| FM | Sharp 300 Hz cut | -3 / -1 / +0 | -6 / -4 / -1 | -10 / -10 / -4 | -15 / -16 / -9 | -23 / -28 / -18 | +0 / +1 / +0 |
| FM | 500 Hz cut | -1 / -1 / +1 | -4 / -4 / -1 | -5 / -9 / -4 | -8 / -15 / -8 | -12 / -25 / -18 | +0 / +0 / +1 |
| FM | Voice, 300 Hz to 3 kHz | -3 / -1 / +1 | -6 / -4 / +1 | -10 / -9 / -2 | -15 / -14 / -4 | -23 / -24 / -11 | +0 / +0 / +1 |
| FM | Brick wall at 2.6 kHz | -1 / -1 / +0 | -3 / -4 / -1 | -6 / -8 / -2 | -9 / -13 / -4 | -16 / -22 / -10 | +0 / +0 / +1 |
| FM | Slope, 3 dB an octave | +0 / +2 / +2 | -2 / -1 / +2 | -9 / -3 / -1 | -14 / -9 / -4 | -27 / -20 / -16 | +1 / +2 / +2 |
| FM | Slope, 9 dB an octave | +1 / +2 / +2 | +1 / +2 / +2 | -1 / +2 / +1 | -3 / +1 / -1 | -14 / -4 / -5 | +1 / +2 / +2 |
| FM | Sloping radio (Winchester) | -1 / +2 / +3 | -4 / +1 / +2 | -9 / -1 / +2 | -14 / -6 / -0 | -26 / -15 / -8 | +0 / +2 / +3 |
| FM | Slope, 6 dB an octave | +0 / +2 / +3 | -2 / +2 / +3 | -6 / -0 / +2 | -10 / -3 / -0 | -21 / -11 / -8 | +0 / +2 / +3 |
| FM | Slope, 12 dB an octave | +1 / +1 / +2 | +2 / +2 / +3 | +1 / +2 / +3 | -0 / +0 / +1 | -6 / -4 / -2 | +2 / +2 / +3 |
| FM | Slope, 6 dB an octave above 1.5 kHz | -2 / -0 / +3 | -7 / -2 / +2 | -13 / -8 / +1 | -19 / -13 / -3 | -30 / -23 / -13 | +0 / +0 / +3 |
| FM | Tilt lab's measured sloping port | -6 / +0 / +2 | -20 / -1 / +1 | -33 / -5 / -0 | -40 / -8 / -3 | -56 / -21 / -11 | +0 / +0 / +2 |
| FM | Voice, cut at the receiver | -2 / -1 / +2 | -7 / -4 / +0 | -13 / -12 / -3 | -19 / -18 / -8 | -30 / -30 / -18 | +0 / +0 / +2 |
| FM | Winchester curve at the receiver | -2 / -1 / +0 | -7 / -4 / -1 | -13 / -12 / -4 | -19 / -18 / -8 | -30 / -30 / -18 | +0 / +0 / +1 |
| Flat | Flat data port | -1 / -3 / -1 | -6 / -7 / -3 | -8 / -13 / -5 | -11 / -17 / -9 | -17 / -25 / -17 | +0 / +0 / +0 |
| Flat | Sharp 300 Hz cut | -1 / -3 / -1 | -6 / -7 / -3 | -8 / -13 / -5 | -11 / -16 / -9 | -16 / -25 / -17 | +0 / +0 / +0 |
| Flat | 500 Hz cut | +0 / -2 / -1 | -3 / -6 / -3 | -5 / -12 / -5 | -9 / -15 / -9 | -14 / -24 / -17 | +1 / +0 / +0 |
| Flat | Voice, 300 Hz to 3 kHz | -1 / -2 / -1 | -4 / -6 / -2 | -7 / -11 / -5 | -10 / -16 / -9 | -15 / -26 / -16 | +0 / +0 / +1 |
| Flat | Brick wall at 2.6 kHz | +1 / -1 / -1 | +2 / -2 / -2 | +1 / -6 / -4 | -1 / -8 / -7 | -5 / -17 / -12 | +2 / +0 / +0 |
| Flat | Slope, 3 dB an octave | -3 / -6 / -1 | -8 / -9 / -4 | -15 / -18 / -7 | -20 / -23 / -12 | -30 / -35 / -21 | +0 / +0 / +0 |
| Flat | Slope, 9 dB an octave | +0 / +2 / +2 | -3 / -1 / +2 | -5 / -4 / -1 | -12 / -9 / -4 | -22 / -19 / -16 | +0 / +2 / +2 |
| Flat | Sloping radio (Winchester) | -4 / -4 / +1 | -7 / -7 / +0 | -13 / -13 / -3 | -18 / -17 / -7 | -28 / -27 / -17 | +0 / +0 / +1 |
| Flat | Slope, 6 dB an octave | +0 / -1 / +1 | -7 / -4 / -0 | -9 / -10 / -4 | -19 / -17 / -10 | -27 / -28 / -21 | +0 / +0 / +1 |
| Flat | Slope, 12 dB an octave | +0 / +3 / +2 | -0 / +3 / +3 | -0 / +1 / +2 | -4 / -2 / -0 | -13 / -9 / -7 | +0 / +3 / +3 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | -2 / -2 / -1 | -5 / -7 / -3 | -8 / -13 / -6 | -12 / -18 / -11 | -18 / -27 / -20 | +0 / +0 / +0 |
| Flat | Tilt lab's measured sloping port | -8 / -3 / +0 | -14 / -8 / -2 | -22 / -12 / -6 | -28 / -18 / -11 | -45 / -31 / -21 | +0 / +0 / +1 |
| Flat | Voice, cut at the receiver | -1 / -3 / +1 | -6 / -7 / -1 | -8 / -13 / -4 | -11 / -17 / -8 | -17 / -25 / -17 | +0 / +0 / +2 |
| Flat | Winchester curve at the receiver | -1 / -3 / +2 | -6 / -7 / +0 | -8 / -13 / -3 | -11 / -17 / -7 | -17 / -25 / -15 | +0 / +0 / +3 |

The best of six tilts gains 0 to 3%, and only on paths that slope. `docs/tilt.md` measured the same thing in the receiver: half the inverse of the slope bought one or two rate steps in some bands at full drive on 5 to 11 dB slopes, and cost 0.35 to 5.2 kHz of occupied bandwidth, which under the cap is 0.5 to 5.5 dB of drive and more than the gain. Power shaping is not a cheaper substitute.

### The Tait bench profile in #113

#113 quotes a rough sum of 43 kbit/s for loading by tone against 30 for one constellation, from a bench profile of about 32 dB at 1.5 kHz falling to about 20 dB at 7.5 kHz. Taking that profile as level to 1.5 kHz and straight in log frequency above it:

- margin 3 dB: today's formats 48.5 kbit/s; design's scheme 48.5; best single candidate shape 52.2 (one size down above 0.75 of the band); uniform with no rate steps 52.0; ideal loading by tone 52.7
- margin 0 dB: today's formats 54.9 kbit/s; design's scheme 54.9; best single candidate shape 59.1 (one size down above 0.75 of the band); uniform with no rate steps 59.5; ideal loading by tone 59.8
- margin 7 dB: today's formats 37.9 kbit/s; design's scheme 37.9; best single candidate shape 43.1 (one size bigger than the rule, then down a size at 2800 Hz and every octave above); uniform with no rate steps 42.7; ideal loading by tone 43.5

At the recommender's 3 dB the table gives loading 9% over today's formats. With about 4 dB more for what a real receiver falls short of the table (7 dB in all), it gives 43.5 for loading against 37.9 for today's formats: #113's 43 is roughly reproduced, its 30 is not.

## 2. The safety margin (arithmetic and existing records)

### What a decibel of margin costs

The design's scheme at margins from 0 to 6 dB; change in rate from the 3 dB figure, and the cost of one decibel near 3 dB (half the difference between 2 and 4 dB), percent, weak / medium / strong.

| Noise | Path | 0 dB | 1 dB | 2 dB | 4 dB | 5 dB | 6 dB | Cost of one dB near 3 dB |
|---|---|---|---|---|---|---|---|---|
| FM | Flat data port | +49 / +30 / +12 | +30 / +19 / +8 | +16 / +10 / +4 | -11 / -8 / -4 | -21 / -16 / -8 | -34 / -23 / -12 | 14 / 9 / 4 |
| FM | Sharp 300 Hz cut | +51 / +31 / +13 | +31 / +20 / +8 | +17 / +11 / +5 | -13 / -8 / -4 | -24 / -16 / -8 | -36 / -24 / -12 | 15 / 9 / 4 |
| FM | 500 Hz cut | +54 / +35 / +13 | +34 / +22 / +8 | +16 / +12 / +5 | -14 / -9 / -4 | -27 / -17 / -8 | -38 / -26 / -12 | 15 / 10 / 4 |
| FM | Voice, 300 Hz to 3 kHz | +51 / +25 / +10 | +31 / +16 / +7 | +17 / +9 / +3 | -13 / -6 / -3 | -24 / -13 / -6 | -36 / -20 / -10 | 15 / 8 / 3 |
| FM | Brick wall at 2.6 kHz | +65 / +25 / +8 | +39 / +16 / +5 | +20 / +9 / +3 | -15 / -7 / -2 | -28 / -14 / -5 | -40 / -22 / -7 | 17 / 8 / 3 |
| FM | Slope, 3 dB an octave | +38 / +22 / +15 | +24 / +14 / +10 | +13 / +7 / +5 | -9 / -5 / -4 | -18 / -12 / -9 | -27 / -18 / -14 | 11 / 6 / 5 |
| FM | Slope, 9 dB an octave | +19 / +17 / +14 | +13 / +11 / +9 | +7 / +6 / +5 | -5 / -4 / -4 | -11 / -9 / -7 | -17 / -13 / -12 | 6 / 5 / 4 |
| FM | Sloping radio (Winchester) | +36 / +19 / +13 | +22 / +12 / +8 | +12 / +7 / +5 | -7 / -5 / -4 | -16 / -10 / -7 | -25 / -15 / -11 | 10 / 6 / 4 |
| FM | Slope, 6 dB an octave | +25 / +19 / +15 | +16 / +12 / +10 | +10 / +6 / +5 | -8 / -5 / -4 | -15 / -10 / -9 | -23 / -15 / -13 | 9 / 6 / 5 |
| FM | Slope, 12 dB an octave | +17 / +15 / +13 | +11 / +9 / +9 | +6 / +5 / +5 | -5 / -4 / -3 | -10 / -9 / -6 | -15 / -13 / -10 | 6 / 5 / 4 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +48 / +22 / +15 | +29 / +14 / +10 | +16 / +8 / +5 | -11 / -6 / -4 | -21 / -12 / -8 | -34 / -19 / -13 | 13 / 7 / 5 |
| FM | Tilt lab's measured sloping port | +54 / +23 / +15 | +36 / +14 / +9 | +19 / +7 / +5 | -12 / -6 / -4 | -30 / -12 / -8 | -45 / -19 / -13 | 15 / 7 / 5 |
| FM | Voice, cut at the receiver | +49 / +30 / +14 | +30 / +19 / +9 | +16 / +10 / +5 | -11 / -8 / -4 | -21 / -16 / -8 | -34 / -23 / -12 | 14 / 9 / 4 |
| FM | Winchester curve at the receiver | +49 / +30 / +14 | +30 / +19 / +9 | +16 / +10 / +4 | -11 / -8 / -4 | -21 / -16 / -7 | -34 / -23 / -12 | 14 / 9 / 4 |
| Flat | Flat data port | +97 / +56 / +10 | +57 / +36 / +7 | +27 / +19 / +4 | -19 / -13 / -3 | -35 / -26 / -6 | -49 / -38 / -10 | 23 / 16 / 3 |
| Flat | Sharp 300 Hz cut | +97 / +56 / +10 | +57 / +36 / +7 | +27 / +19 / +4 | -19 / -13 / -3 | -35 / -26 / -6 | -50 / -38 / -10 | 23 / 16 / 3 |
| Flat | 500 Hz cut | +101 / +56 / +10 | +59 / +35 / +6 | +29 / +19 / +4 | -19 / -13 / -3 | -35 / -26 / -6 | -49 / -39 / -10 | 24 / 16 / 3 |
| Flat | Voice, 300 Hz to 3 kHz | +76 / +42 / +12 | +46 / +26 / +8 | +23 / +14 / +4 | -17 / -11 / -3 | -31 / -22 / -7 | -46 / -33 / -11 | 20 / 13 / 4 |
| Flat | Brick wall at 2.6 kHz | +67 / +35 / +10 | +40 / +23 / +6 | +22 / +12 / +3 | -16 / -10 / -3 | -30 / -19 / -6 | -44 / -29 / -9 | 19 / 11 / 3 |
| Flat | Slope, 3 dB an octave | +53 / +50 / +14 | +33 / +31 / +9 | +16 / +16 / +5 | -13 / -11 / -4 | -24 / -22 / -8 | -36 / -32 / -13 | 15 / 13 / 5 |
| Flat | Slope, 9 dB an octave | +26 / +23 / +17 | +17 / +14 / +11 | +8 / +7 / +6 | -8 / -6 / -5 | -17 / -12 / -9 | -25 / -19 / -14 | 8 / 7 / 5 |
| Flat | Sloping radio (Winchester) | +53 / +31 / +15 | +31 / +20 / +10 | +16 / +10 / +5 | -12 / -9 / -5 | -23 / -17 / -9 | -35 / -27 / -14 | 14 / 10 / 5 |
| Flat | Slope, 6 dB an octave | +43 / +30 / +16 | +27 / +19 / +11 | +13 / +9 / +5 | -12 / -8 / -5 | -21 / -16 / -10 | -29 / -24 / -14 | 12 / 9 / 5 |
| Flat | Slope, 12 dB an octave | +19 / +21 / +16 | +12 / +13 / +10 | +6 / +8 / +5 | -5 / -5 / -4 | -11 / -10 / -9 | -17 / -16 / -14 | 6 / 6 / 5 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | +68 / +47 / +16 | +42 / +29 / +10 | +21 / +15 / +6 | -16 / -11 / -4 | -29 / -21 / -8 | -43 / -32 / -14 | 19 / 13 / 5 |
| Flat | Tilt lab's measured sloping port | +81 / +49 / +19 | +48 / +31 / +12 | +23 / +16 / +6 | -25 / -11 / -6 | -47 / -22 / -11 | -65 / -33 / -16 | 24 / 13 / 6 |
| Flat | Voice, cut at the receiver | +97 / +56 / +13 | +57 / +36 / +10 | +27 / +19 / +6 | -19 / -13 / -4 | -35 / -26 / -7 | -49 / -39 / -11 | 23 / 16 / 5 |
| Flat | Winchester curve at the receiver | +97 / +56 / +15 | +57 / +36 / +11 | +27 / +19 / +7 | -19 / -13 / -3 | -35 / -26 / -6 | -49 / -38 / -10 | 23 / 16 / 5 |

### How the margin is steered now

`LinkAdaptation.cs`: per neighbour, start 3 dB, down 0.01 dB for each decoded burst (to 0), up 0.5 dB for each failure held against the path at a format no faster than the recommendation (to 12). The recommendation is made with that plus a flutter term. After a held failure the rate is also capped one step down until two bursts decode, and a rate that has not worked is held back.

If every failure were held, that would settle at one burst in 51. It does not (corrected after review): `Classify` puts a payload that fails behind a good opening down to a "hit at the start" when the format is no faster than the last decoded one, that was within 30 s, and five or more bursts before it decoded running; such a failure neither raises the margin nor caps. On a steady busy link that is most random losses. The balance is then 0.01(1 - p) = 0.5 p (1 - (1 - p)^5), which is p of about 6.5%. Failures classed as flutter or isolated symbols are let off too. Section 3 measures it.

### How often bursts fail at the recommended format on a steady path: existing records

| Source | Path | Count | What is mixed in |
|---|---|---|---|
| Tait pair, about -78 dBm, five runs (`docs/adaptation-protocol.md`, "What the bench has shown") | steady, strong | 2 failed of 511; margin fell from 3 dB to 1.7 and 2.2 dB over 130 bursts | The top rate step but one was in use and the top one never recommended: the ladder, not the margin, set the rate. |
| The same pair, turned down (same section) | steady at each level | -108 dBm: 0 of 44; -118 dBm: 2 of 55; -120 dBm: 25 of 71, 20 of them the stations keying together; -124 dBm: 4 of 35 | From cold each time, so the climb is in the count. |
| Tait pair, weaker direction, 19 December 2026, twelve legs (`tools/band-edges/benchcount.py` on the test vector) | steady | 8.77 kbit/s: 9 failed of 321. 8.66 kbit/s: 1 of 84. 9.80 kbit/s: 26 of 31. Slower rates: 0 of 188. | Failures are not classified in the record. The first burst of every leg failed at 14 to 20 kbit/s (12 bursts). |
| Simulator, flat path, 39 bursts from cold, seeds 1 to 8 (`run1.txt` to `run7.txt`, `summ.py`) | steady | Lost of 312 by level: -12 dB 53; -10 dB 15; -8 dB 17; -4 dB 18; 0 dB 7 and 21; 2 dB 13; 5 dB 26 and 27; 8 dB 32; 12 dB 10; 16 dB 0; 20 dB 21; 35 dB 2 | The climb from cold is in every count and the lines do not give burst order. |
| Simulator, two stations, loss baseline after classification (`docs/channel-sharing-baseline-by-seed-after-classification.md`) | steady path with flutter, impulses or a step switched off | 99 of 1237 bursts lost as "weak" | Climb and collisions mixed in. |

Corrected after review: the first issue called 9.80 kbit/s "one rate step faster" than 8.77. It is not: 9.80 is step 19 of the 5 kHz band and 8.77 step 20 of the 4 kHz band, and by the table they need the same level within 0.1 dB. The pair one step apart in one band is 8.66 (5 kHz, step 18; 1 failed of 84) and 9.80 (26 of 31). The record therefore shows two formats the arithmetic rates the same, one working and one failing, which is the arithmetic being wrong about a format on that path, not a steep curve.

The half-decode point has also been measured before, nearly: `docs/sensitivity.md` and `docs/tilt.md` both ran the real receiver on seeds 1 to 8. The reviewer fitted those at a half-decode point of about 1.6 dB of table margin with a spread of about 0.7 dB, so about 2.3% lost at 3 dB (0.5 to 8%), and on the 19 December bench the margin was 2.7 to 4 dB whenever 9.80 kbit/s was sent. So the first issue's "3 dB may be too much" was unlikely on the records that existed, and section 3 measures that it is not.

### What loss rate would a throughput-optimal margin accept

The cost model, with its assumptions:

- Rate falls by a fraction g for each decibel of margin (the table above: about 4% strong, 9% medium, 15% weak with FM-shaped noise, 23% weak with flat noise).
- A burst fails with probability Q((M - M50) / s): what a burst gets differs from what the estimate promised by a normal spread of s dB, and M50 is the margin at which half fail.
- A lost burst costs its own time on air, and some more: the report that follows it at once and the turn (the modem reports a failure fast, and a link layer such as AX.25 then sends the same frames again in the next burst), plus the bursts sent slower while the cap and the raised margin recover. "Extra" is that further cost in burst times.
- Goodput = rate x (1 - p) / (1 + p x extra). No account of delay, of a window that stalls, or of frames lost twice.

| Rate lost per dB of margin | Spread, dB | Extra cost of a loss, bursts | Best loss rate | Margin over the 50% point, dB | Goodput against a 2% loss rate | Against 3 dB over the 50% point | A 6.5% loss rate against 2% |
|---|---|---|---|---|---|---|---|
| 4% | 0.3 | 0.5 | 0.3% | 0.84 | +1.8% | +8.6% | -6.1% |
| 4% | 0.3 | 2.0 | 0.1% | 0.91 | +4.5% | +8.3% | -11.6% |
| 4% | 0.7 | 0.5 | 0.7% | 1.73 | +0.8% | +4.2% | -5.3% |
| 4% | 0.7 | 2.0 | 0.3% | 1.92 | +3.1% | +3.5% | -10.9% |
| 4% | 1.5 | 0.5 | 1.6% | 3.22 | +0.1% | +0.2% | -3.6% |
| 4% | 1.5 | 2.0 | 0.7% | 3.66 | +1.4% | +1.9% | -9.3% |
| 9% | 0.3 | 0.5 | 0.7% | 0.74 | +0.9% | +21.3% | -5.3% |
| 9% | 0.3 | 2.0 | 0.3% | 0.82 | +3.2% | +20.5% | -10.9% |
| 9% | 0.7 | 0.5 | 1.7% | 1.49 | +0.0% | +11.7% | -3.4% |
| 9% | 0.7 | 2.0 | 0.8% | 1.69 | +1.3% | +9.9% | -9.2% |
| 9% | 1.5 | 0.5 | 4.1% | 2.60 | +1.1% | +0.7% | +0.4% |
| 9% | 1.5 | 2.0 | 1.9% | 3.12 | +0.0% | +0.1% | -5.6% |
| 15% | 0.3 | 0.5 | 1.1% | 0.68 | +0.3% | +39.2% | -4.4% |
| 15% | 0.3 | 2.0 | 0.5% | 0.77 | +2.1% | +37.6% | -10.0% |
| 15% | 0.7 | 0.5 | 3.1% | 1.31 | +0.3% | +23.0% | -1.2% |
| 15% | 0.7 | 2.0 | 1.4% | 1.54 | +0.3% | +19.4% | -7.1% |
| 15% | 1.5 | 0.5 | 7.6% | 2.14 | +5.5% | +4.7% | +5.4% |
| 15% | 1.5 | 2.0 | 3.5% | 2.71 | +1.1% | +0.7% | -0.9% |
| 23% | 0.3 | 0.5 | 1.9% | 0.62 | +0.0% | +67.9% | -3.1% |
| 23% | 0.3 | 2.0 | 0.9% | 0.71 | +1.1% | +64.9% | -8.9% |
| 23% | 0.7 | 0.5 | 5.1% | 1.14 | +2.0% | +41.8% | +1.8% |
| 23% | 0.7 | 2.0 | 2.3% | 1.39 | +0.1% | +35.1% | -4.2% |
| 23% | 1.5 | 0.5 | 13.1% | 1.68 | +15.9% | +14.3% | +12.4% |
| 23% | 1.5 | 2.0 | 6.1% | 2.31 | +5.8% | +4.7% | +5.8% |

For a spread of 0.7 dB the best loss rate is 0.3 to 5%, and 2% is within 3% of the best throughput in every row. At 6.5%, where the let-off would settle a busy link, the model puts goodput 3 to 12% under the 2% figure for spreads of 0.3 to 0.7 dB in every row but one (the last column): the curve is steep, so the last few tenths of a decibel of margin buy little rate and cost many bursts.

## 3. Simulator measurements, 23 December 2026

Added after the review. Three gated measurement classes in the test project, run on build boxes; the modem is unchanged apart from two probe-only switches read from the environment (`SM_PROBE_NO_START_HIT` in `LinkAdaptation.Classify`, `SM_PROBE_CONSTELLATION_UP` where the format table is built), neither a setting. The branch carries the test-harness fixes of #151 (curve filter level, transmit tail), merged from that pull request's branch; the receive-window change of #152 is not in.

### 3.1 The peak limit's distortion, from the renderer

`ConstellationThresholdProbe.ClipCeiling`: a 32-symbol burst of each format at its own level, before and after the 0.95 peak limit; the error left on the payload's tones after fitting each tone's gain, all tones together, in dB under the signal. 44 formats over four bands.

| Drive | Formats | Error under the signal, median (range), dB | Worst single tone, dB |
|---|---|---|---|
| 6 dB | 20 | 23.2 (22.8 to 26.2) | 19.8 |
| 3 dB | 12 | 35.6 (33.9 to 39.1) | 31.5 |
| 0 dB | 12 | 60.9 (43.3 to none) | 41.9 |

At 0 dB of drive some bursts are not touched by the limit at all, and the lowest figures (43 dB) are in the 1.5 kHz band. The arithmetic's "limit" case uses 23, 35.5 and 53 dB.

### 3.2 Where the margin loop takes a steady link

`MarginLoopProbe`: two whole stations, adaptation as shipped, receivers band-limited at 8 kHz, FM-shaped noise. Station 1 sends a 200-byte datagram every 3 s and station 2 a 30-byte one back, 300 cycles (15 minutes), seeds 1 to 8, on a flat path and with the Winchester curve at station 1's transmitter, at levels of -6, 8 and 24 dB. Figures are for station 1 to station 2 after the first 60 bursts. Each case was run as shipped and with the "hit at the start" let-off switched off.

| Path | Level, dB | Let-off | Seeds | Bursts | Lost, % | Header not read, % | Payload failed, % of read | Failures by class | Margin: mean, at the end | True margin of formats sent | Rate sent, kbit/s | Delivered per air time, kbit/s |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| flat | -6 | as shipped | 8 | 1886 | 6.3 | 4.2 | 2.2 | Flutter 3, HitAtStart 1, TooAmbitious 1, WeakerPath 34 | 3.13, 3.21 | 4.52 | 2.47 | 1.175 |
| flat | -6 | off | 8 | 1886 | 6.2 | 4.2 | 2.1 | Flutter 3, TooAmbitious 1, WeakerPath 34 | 3.13, 3.21 | 4.52 | 2.47 | 1.175 |
| flat | 8 | as shipped | 8 | 1902 | 7.0 | 1.1 | 4.7 | HitAtStart 47, TooAmbitious 35, WeakerPath 7 | 3.84, 3.89 | 3.84 | 9.55 | 3.067 |
| flat | 8 | off | 8 | 1903 | 4.2 | 1.1 | 2.2 | TooAmbitious 41, WeakerPath 1 | 3.92, 4.00 | 3.85 | 9.58 | 3.023 |
| flat | 24 | as shipped | 8 | 1903 | 1.6 | 0.2 | 1.4 | HitAtStart 2, TooAmbitious 25 | 2.45, 2.07 | 3.55 | 29.64 | 4.476 |
| flat | 24 | off | 8 | 1904 | 1.4 | 0.1 | 1.3 | TooAmbitious 25 | 2.45, 2.06 | 3.56 | 29.63 | 4.481 |
| slope | -6 | as shipped | 8 | 1888 | 5.5 | 3.6 | 1.9 | Flutter 1, WeakerPath 34 | 2.69, 2.61 | 4.07 | 2.77 | 1.226 |
| slope | -6 | off | 8 | 1888 | 5.5 | 3.6 | 1.9 | Flutter 1, WeakerPath 34 | 2.69, 2.61 | 4.07 | 2.77 | 1.226 |
| slope | 8 | as shipped | 8 | 1904 | 3.5 | 0.3 | 1.4 | Flutter 4, HitAtStart 4, IsolatedSymbols 1, TooAmbitious 14, WeakerPath 4 | 2.78, 2.27 | 3.81 | 6.58 | 2.335 |
| slope | 8 | off | 8 | 1904 | 4.0 | 0.3 | 1.9 | Flutter 1, TooAmbitious 26, WeakerPath 10 | 3.60, 3.47 | 4.84 | 6.19 | 2.316 |
| slope | 24 | as shipped | 8 | 1903 | 9.4 | 1.2 | 7.1 | HitAtStart 61, TooAmbitious 41, WeakerPath 32 | 4.26, 5.68 | 7.85 | 11.43 | 2.972 |
| slope | 24 | off | 8 | 1904 | 6.1 | 1.2 | 3.8 | TooAmbitious 55, WeakerPath 16 | 4.37, 5.66 | 7.59 | 11.55 | 3.081 |

Seed by seed, the let-off off against as shipped (same seeds only): change in delivered rate per air time, percent, and payload failures of bursts read, percent.

| Path | Level, dB | Seeds in both | Delivered: off over as shipped, mean (lowest, highest) | Payload failed: as shipped | off | Mean margin: as shipped | off |
|---|---|---|---|---|---|---|---|
| flat | -6 | 8 | +0.0 (+0.0, +0.2) | 2.2 | 2.1 | 3.13 | 3.13 |
| flat | 8 | 8 | -1.4 (-6.0, +2.2) | 4.7 | 2.2 | 3.84 | 3.92 |
| flat | 24 | 8 | +0.1 (+0.0, +0.9) | 1.4 | 1.3 | 2.45 | 2.45 |
| slope | -6 | 8 | +0.0 (+0.0, +0.0) | 1.9 | 1.9 | 2.69 | 2.69 |
| slope | 8 | 8 | -0.8 (-2.5, +0.5) | 1.4 | 1.9 | 2.78 | 3.60 |
| slope | 24 | 8 | +3.7 (+0.8, +6.2) | 7.1 | 3.8 | 4.26 | 4.37 |

- "Payload failed" is of bursts whose header was read. "True margin" is the arithmetic margin of each format sent on the true path, averaged over bursts. "Delivered per air time" is the 200-byte datagrams that arrived over the air time of station 1's data bursts; with one small datagram a burst it is dominated by the opening, so read it only as a comparison between the two rows of a case.
- **A steady link settles between 1.4 and 2.2% payload loss in four of the six cases, with or without the let-off.** In those the let-off is hardly used: at -6 dB failures are classed as a weaker path, and at 24 dB on the flat path as too ambitious.
- **In the other two (flat at 8 dB, slope at 24 dB) the let-off is used and the loss is 4.7 and 7.1%;** with it off, 2.2 and 3.8%. Those are the cases where a format sits on the steep part of its curve and loses about one burst in ten: each loss after five good bursts is let off, so the format is kept.
- **Throughput is the same either way within the scatter:** -1.4% (flat, 8 dB; seeds from -6.0 to +2.2), +3.7% (slope, 24 dB; +0.8 to +6.2), -0.8% (slope, 8 dB) and nothing elsewhere. What changes is the number of lost bursts, which halves where the let-off was in use.
- The margin does not sit at 3 dB waiting: within 300 bursts it is anywhere from 2.1 to 5.7 dB by case, and the formats actually sent have 3.6 to 4.5 dB of true margin (7.6 to 7.9 dB on the slope at 24 dB, where the arithmetic flatters the path most).
- Headers: at -6 dB about 4% of bursts are lost before the payload (3.6 to 4.2%), twice the payload loss. At 8 and 24 dB it is 0.1 to 1.2%.

### 3.3 The failure curve

`MarginCurveProbe`: two whole stations; station 1 sends every burst at one named format, so nothing adapts, and station 2 finds, times, reads and decodes each burst through the station's own receive path (the streaming detector, the header reader, the tracked receiver; no start is given to it). The formats at each point are the fastest that hold with 0, 1, ... 8 dB of margin on the true path by the arithmetic with dead tones counted as nothing. 15 bursts a seed. Short bursts carry one 30-byte datagram; long ones up to seven 200-byte datagrams, no more than fits 1.5 s of payload. The noise is the simulator's FM-shaped Gaussian noise; the simulator has no FM-click model (that is in `tools/Sensitivity`, a separate program), so the weak level here does not include clicks.

Two sets of runs are pooled: the first design (seed 1 complete and part of seed 2, levels -8, 0, 8, 16 and 28 dB, margins from -1 dB, wide and band-limited receivers on all three paths), stopped when the review came back, and the smaller one asked for after it (seeds 1 to 4, levels -8, 8 and 24 dB, band-limited on all three paths and wide on the flat path, with the estimated margin logged).

1025 runs, 15375 bursts sent, 0 sends that put nothing on the air.

#### Every run pooled

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| all | 100 | 100 | 99 | 88 | 24 | 8 | 2 | 4 | 0 | 1 | 15375 | 2.9 | 4.4 | 5.4 | 1.2 |

#### By the format's drive

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 6 dB drive | 100 | 100 | 98 | 90 | 23 | 2 | 1 | 0 | 0 | 0 | 10335 | 2.8 | 3.5 | 4.0 | 0.6 |
| 3 dB drive | 100 | 100 | 100 | 74 | 6 | 0 | 0 | 0 | 0 | 0 | 3540 | 2.4 | 2.9 | 3.2 | 0.4 |
| 0 dB drive | 100 | 100 | 100 | 96 | 100 | 25 | 16 | 88 | 0 | 7 | 1500 | 4.1 | 6.7 | 8.2 | 2 |

#### By constellation

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 2 bits a tone | - | 100 | 94 | 43 | 16 | - | 0 | 0 | - | 0 | 1560 | 2.3 | 3.2 | 3.7 | 0.7 |
| 4 bits a tone | 100 | 100 | 99 | 98 | 25 | 2 | 2 | 0 | 0 | 0 | 8775 | 2.9 | 3.6 | 4.1 | 0.6 |
| 6 bits a tone | 100 | 100 | 100 | 74 | 6 | 0 | 0 | 0 | 0 | 0 | 3540 | 2.4 | 2.9 | 3.2 | 0.4 |
| 8 bits a tone | - | - | 100 | 88 | - | 7 | 2 | - | 0 | 0 | 780 | 3.0 | 3.8 | 4.4 | 0.7 |
| 10 bits a tone | 100 | 100 | - | 100 | 100 | 98 | 30 | 88 | - | 13 | 720 | 6.3 | 8.2 | 9.4 | 1.5 |

#### By path and receiver width

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| flat, lp8 | 100 | 100 | 100 | 97 | 21 | 3 | 0 | 0 | 0 | 0 | 3420 | 2.8 | 3.4 | 3.8 | 0.5 |
| flat, wide | 100 | 100 | 100 | 99 | 24 | 0 | 0 | 0 | 0 | 0 | 3405 | 2.9 | 3.4 | 3.7 | 0.4 |
| slope, lp8 | - | 100 | 98 | 76 | 8 | 12 | 2 | 0 | 0 | 3 | 3000 | 2.7 | 4.6 | 5.8 | 1.5 |
| slope, wide | - | 100 | - | 80 | 0 | 100 | 9 | 0 | - | 0 | 1290 | 3.2 | 5.1 | 6.3 | 1.5 |
| wall, lp8 | 100 | 100 | 94 | 84 | 38 | 4 | 3 | 13 | 0 | 0 | 2910 | 3.0 | 4.5 | 5.4 | 1.2 |
| wall, wide | 100 | 100 | - | - | 63 | - | 0 | 87 | 0 | 0 | 1350 | 4.2 | 6.7 | 8.3 | 2 |

#### By burst length

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| short | 100 | 100 | 98 | 86 | 22 | 8 | 1 | 4 | 0 | 0 | 7695 | 2.9 | 4.1 | 4.9 | 1 |
| long | 100 | 100 | 100 | 89 | 27 | 8 | 2 | 5 | 0 | 1 | 7680 | 3.0 | 4.5 | 5.5 | 1.2 |

#### By path and level

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| flat, level -8 | - | 100 | 100 | - | 22 | 8 | 0 | 0 | - | 0 | 2040 | 2.6 | 3.5 | 4.1 | 0.7 |
| flat, level 0 | - | 100 | 100 | - | 4 | 1 | 0 | - | 0 | 0 | 960 | 2.5 | 3.1 | 3.5 | 0.5 |
| flat, level 8 | 100 | 100 | - | 98 | 32 | - | 0 | 0 | - | 0 | 2025 | 2.9 | 3.4 | 3.7 | 0.4 |
| flat, level 16 | - | 100 | 100 | - | - | 0 | - | 0 | 0 | - | 360 | 2.4 | 2.5 | 2.7 | 0.15 |
| flat, level 24 | - | - | 100 | - | - | 0 | 0 | 0 | - | 0 | 1200 | 1.6 | 1.8 | 2.0 | 0.15 |
| flat, level 28 | 100 | - | 100 | - | - | - | 0 | - | - | 0 | 240 | 2.0 | 2.2 | 2.3 | 0.15 |
| wall, level -8 | - | 100 | 94 | 43 | 16 | - | 0 | 0 | - | 0 | 1680 | 2.3 | 3.2 | 3.7 | 0.7 |
| wall, level 0 | - | 100 | - | 98 | 65 | 0 | - | 0 | 0 | 0 | 840 | 2.9 | 3.6 | 4.1 | 0.6 |
| wall, level 8 | 100 | - | - | 100 | - | - | 10 | - | 0 | 0 | 660 | 4.2 | 4.5 | 4.8 | 0.3 |
| wall, level 16 | - | 100 | - | - | 18 | - | 0 | - | 0 | - | 240 | 2.5 | 3.0 | 3.3 | 0.4 |
| wall, level 24 | - | - | - | 100 | - | 7 | - | - | 0 | 0 | 600 | 3.5 | 4.0 | 4.3 | 0.4 |
| wall, level 28 | 100 | - | - | - | 100 | - | - | 88 | - | 0 | 240 | 6.2 | 6.8 | 7.1 | 0.4 |
| slope, level -8 | - | 100 | 96 | - | 13 | 0 | 0 | - | - | 1 | 1140 | 2.2 | 3.0 | 3.4 | 0.6 |
| slope, level 0 | - | 100 | 100 | 25 | - | 3 | - | 0 | - | 0 | 840 | 2.2 | 3.0 | 3.4 | 0.6 |
| slope, level 8 | - | 100 | - | - | 1 | - | 0 | 0 | - | 0 | 870 | 2.5 | 2.8 | 3.1 | 0.3 |
| slope, level 16 | - | 100 | - | 80 | - | - | 15 | 0 | - | 0 | 420 | 3.4 | 5.3 | 6.5 | 1.5 |
| slope, level 24 | - | - | 100 | 99 | - | 7 | 0 | - | 0 | 13 | 720 | 3.5 | 6.0 | 7.6 | 2 |
| slope, level 28 | - | 100 | - | - | - | 98 | 2 | 0 | - | 0 | 300 | 4.2 | 4.5 | 4.8 | 0.3 |

#### By drive and burst length

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 6 dB drive, short | 100 | 100 | 97 | 91 | 19 | 2 | 1 | 0 | 0 | 0 | 5175 | 2.6 | 3.4 | 3.9 | 0.6 |
| 6 dB drive, long | 100 | 100 | 100 | 89 | 27 | 2 | 2 | 0 | 0 | 0 | 5160 | 2.8 | 3.6 | 4.0 | 0.6 |
| 3 dB drive, short | 100 | 100 | 99 | 69 | 7 | 0 | 0 | 0 | 0 | 0 | 1770 | 2.4 | 3.0 | 3.4 | 0.5 |
| 3 dB drive, long | 100 | 100 | 100 | 78 | 6 | 0 | 0 | 0 | 0 | 0 | 1770 | 2.5 | 2.8 | 3.1 | 0.3 |
| 0 dB drive, short | 100 | 100 | 100 | 92 | 100 | 25 | 8 | 83 | 0 | 5 | 750 | 4.0 | 6.5 | 8.1 | 2 |
| 0 dB drive, long | 100 | 100 | 100 | 100 | 100 | 25 | 23 | 93 | 0 | 8 | 750 | 4.2 | 6.8 | 8.4 | 2 |

#### By drive and receiver width

Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.

| | -1 dB | 0 dB | 1 dB | 2 dB | 3 dB | 4 dB | 5 dB | 6 dB | 7 dB | 8 dB | Bursts | 50% | 10% | 2% | Spread, dB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 6 dB drive, lp8 | 100 | 100 | 98 | 86 | 23 | 2 | 2 | 0 | 0 | 0 | 5910 | 2.7 | 3.6 | 4.1 | 0.7 |
| 6 dB drive, wide | 100 | 100 | 100 | 99 | 24 | 1 | 0 | 0 | 0 | 0 | 4425 | 2.9 | 3.4 | 3.7 | 0.4 |
| 3 dB drive, lp8 | 100 | 100 | 100 | 74 | 3 | 0 | 0 | 0 | 0 | 0 | 2310 | 2.4 | 2.8 | 3.0 | 0.3 |
| 3 dB drive, wide | 100 | 100 | 99 | 70 | 13 | 0 | 0 | 0 | 0 | 0 | 1230 | 2.3 | 2.9 | 3.3 | 0.5 |
| 0 dB drive, lp8 | 100 | 100 | 100 | 97 | 100 | 17 | 13 | 90 | 0 | 9 | 1110 | 3.8 | 6.3 | 7.9 | 2 |
| 0 dB drive, wide | 100 | 100 | 100 | 90 | 100 | 100 | 18 | 87 | - | 0 | 390 | 5.1 | 7.0 | 8.2 | 1.5 |

#### Where bursts are lost, by receiver width and level

| | Bursts sent | Not found, % | Found, header unreadable, % | Payload failed, % | Decoded, % |
|---|---|---|---|---|---|
| lp8, level -8 | 2940 | 0.0 | 0.1 | 30.3 | 69.6 |
| lp8, level 0 | 1320 | 0.0 | 0.0 | 40.5 | 59.5 |
| lp8, level 8 | 2250 | 0.0 | 0.0 | 32.7 | 67.3 |
| lp8, level 16 | 510 | 0.0 | 0.0 | 35.1 | 64.9 |
| lp8, level 24 | 1920 | 0.0 | 0.0 | 26.6 | 73.4 |
| lp8, level 28 | 390 | 0.0 | 0.0 | 52.8 | 47.2 |
| wide, level -8 | 1920 | 100.0 | 0.0 | 0.0 | 0.0 |
| wide, level 0 | 1320 | 65.8 | 0.0 | 12.1 | 22.1 |
| wide, level 8 | 1305 | 4.6 | 0.0 | 38.3 | 57.1 |
| wide, level 16 | 510 | 0.0 | 0.0 | 36.5 | 63.5 |
| wide, level 24 | 600 | 0.0 | 0.0 | 19.8 | 80.2 |
| wide, level 28 | 390 | 0.0 | 0.0 | 53.1 | 46.9 |

#### Where bursts are lost, by path, receiver width and level

| | Bursts sent | Not found, % | Found, header unreadable, % | Payload failed, % | Decoded, % |
|---|---|---|---|---|---|
| flat, lp8, level -8 | 1020 | 0.0 | 0.0 | 32.9 | 67.1 |
| flat, lp8, level 0 | 480 | 0.0 | 0.0 | 37.5 | 62.5 |
| flat, lp8, level 8 | 1020 | 0.0 | 0.0 | 44.2 | 55.8 |
| flat, lp8, level 16 | 180 | 0.0 | 0.0 | 33.3 | 66.7 |
| flat, lp8, level 24 | 600 | 0.0 | 0.0 | 20.0 | 80.0 |
| flat, lp8, level 28 | 120 | 0.0 | 0.0 | 50.0 | 50.0 |
| flat, wide, level -8 | 1020 | 100.0 | 0.0 | 0.0 | 0.0 |
| flat, wide, level 0 | 480 | 5.8 | 0.0 | 33.3 | 60.8 |
| flat, wide, level 8 | 1005 | 0.0 | 0.0 | 43.8 | 56.2 |
| flat, wide, level 16 | 180 | 0.0 | 0.0 | 33.3 | 66.7 |
| flat, wide, level 24 | 600 | 0.0 | 0.0 | 19.8 | 80.2 |
| flat, wide, level 28 | 120 | 0.0 | 0.0 | 50.0 | 50.0 |
| wall, lp8, level -8 | 1140 | 0.0 | 0.2 | 31.8 | 68.1 |
| wall, lp8, level 0 | 420 | 0.0 | 0.0 | 37.6 | 62.4 |
| wall, lp8, level 8 | 510 | 0.0 | 0.0 | 31.8 | 68.2 |
| wall, lp8, level 16 | 120 | 0.0 | 0.0 | 27.5 | 72.5 |
| wall, lp8, level 24 | 600 | 0.0 | 0.0 | 21.3 | 78.7 |
| wall, lp8, level 28 | 120 | 0.0 | 0.0 | 72.5 | 27.5 |
| wall, wide, level -8 | 540 | 100.0 | 0.0 | 0.0 | 0.0 |
| wall, wide, level 0 | 420 | 100.0 | 0.0 | 0.0 | 0.0 |
| wall, wide, level 8 | 150 | 40.0 | 0.0 | 20.0 | 40.0 |
| wall, wide, level 16 | 120 | 0.0 | 0.0 | 31.7 | 68.3 |
| wall, wide, level 28 | 120 | 0.0 | 0.0 | 71.7 | 28.3 |
| slope, lp8, level -8 | 780 | 0.0 | 0.0 | 24.7 | 75.3 |
| slope, lp8, level 0 | 420 | 0.0 | 0.0 | 46.9 | 53.1 |
| slope, lp8, level 8 | 720 | 0.0 | 0.0 | 16.9 | 83.1 |
| slope, lp8, level 16 | 210 | 0.0 | 0.0 | 41.0 | 59.0 |
| slope, lp8, level 24 | 720 | 0.0 | 0.0 | 36.5 | 63.5 |
| slope, lp8, level 28 | 150 | 0.0 | 0.0 | 39.3 | 60.7 |
| slope, wide, level -8 | 360 | 100.0 | 0.0 | 0.0 | 0.0 |
| slope, wide, level 0 | 420 | 100.0 | 0.0 | 0.0 | 0.0 |
| slope, wide, level 8 | 150 | 0.0 | 0.0 | 20.0 | 80.0 |
| slope, wide, level 16 | 210 | 0.0 | 0.0 | 41.9 | 58.1 |
| slope, wide, level 28 | 150 | 0.0 | 0.0 | 40.7 | 59.3 |

#### Where bursts are lost, by the format's opening

| | Bursts sent | Not found, % | Found, header unreadable, % | Payload failed, % | Decoded, % |
|---|---|---|---|---|---|
| opening to 1.5 kHz | 4110 | 36.5 | 0.0 | 9.3 | 54.2 |
| opening to 3 kHz | 6600 | 19.1 | 0.0 | 29.6 | 51.3 |
| full-band opening | 4665 | 1.8 | 0.0 | 40.6 | 57.5 |

#### What the receiver measured against the truth

Decoded bursts: the median quality the receiver measured on tones from 800 to 1200 Hz, put on the common footing, less the true figure at 1 kHz (the level), dB. Mean over runs.

| Path | Drive | Short bursts | Long bursts |
|---|---|---|---|
| flat | 6 dB | +0.7 (98 runs) | +0.0 (92 runs) |
| flat | 3 dB | +0.8 (37 runs) | +0.1 (36 runs) |
| flat | 0 dB | - | - |
| wall | 6 dB | +0.2 (57 runs) | -0.1 (53 runs) |
| wall | 3 dB | -1.3 (14 runs) | -1.8 (14 runs) |
| wall | 0 dB | -1.4 (12 runs) | -2.0 (11 runs) |
| slope | 6 dB | +0.6 (36 runs) | +0.2 (33 runs) |
| slope | 3 dB | -0.7 (38 runs) | -1.2 (36 runs) |
| slope | 0 dB | -1.7 (17 runs) | -3.2 (14 runs) |

#### The margin the receiver believed against the true one

Decoded bursts in runs that logged it: the margin the burst's own measurement gives its format, less the arithmetic margin on the true path, dB. Mean over runs (lowest, highest).

| Path | Drive | Short bursts | Long bursts |
|---|---|---|---|
| flat | 6 dB | +0.7 (-0.1, +1.4; 70 runs) | -0.1 (-0.5, +0.1; 64 runs) |
| flat | 3 dB | +1.2 (+1.1, +1.4; 33 runs) | +0.4 (+0.2, +0.5; 32 runs) |
| flat | 0 dB | - | - |
| wall | 6 dB | +0.4 (+0.0, +1.2; 44 runs) | -0.1 (-0.4, +0.0; 41 runs) |
| wall | 3 dB | -1.1 (-1.5, -0.7; 8 runs) | -1.7 (-2.0, -1.4; 8 runs) |
| wall | 0 dB | -0.5 (-0.6, -0.3; 8 runs) | -1.3 (-1.5, -1.1; 8 runs) |
| slope | 6 dB | +0.2 (-0.2, +0.7; 27 runs) | -0.1 (-0.3, -0.0; 24 runs) |
| slope | 3 dB | +0.4 (-0.0, +0.9; 25 runs) | -0.2 (-0.5, -0.1; 24 runs) |
| slope | 0 dB | -1.1 (-2.6, +0.3; 8 runs) | -2.3 (-4.3, -0.5; 8 runs) |

#### Every format tried

| Path | Level | Format | Rate, kbit/s | Top, kHz | Bits a tone | Drive, dB | Arithmetic margin, dB | lp8 short: read, payload lost % | lp8 long | wide short | wide long |
|---|---|---|---|---|---|---|---|---|---|---|---|
| flat | -8 | 178 | 3.25 | 2 | 4 | 6 | -0.16 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| flat | -8 | 212 | 3.03 | 1.5 | 4 | 6 | 0.62 | 60 of 60, 100 | 60 of 60, 100 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 177 | 2.87 | 2 | 4 | 6 | 1.09 | 60 of 60, 100 | 60 of 60, 100 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 210 | 2.37 | 1.5 | 4 | 6 | 2.97 | 60 of 60, 22 | 60 of 60, 22 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 209 | 2.09 | 1.5 | 4 | 6 | 4.06 | 60 of 60, 5 | 60 of 60, 10 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 244 | 1.84 | 1 | 4 | 6 | 5.16 | 60 of 60, 0 | 60 of 60, 0 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 243 | 1.63 | 1 | 4 | 6 | 6.41 | 60 of 60, 0 | 60 of 60, 0 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 242 | 1.44 | 1 | 4 | 6 | 7.50 | 60 of 60, 0 | 60 of 60, 0 | 0 of 60, - | 0 of 60, - |
| flat | -8 | 241 | 1.27 | 1 | 4 | 6 | 8.44 | 60 of 60, 0 | 60 of 60, 2 | 0 of 60, - | 0 of 60, - |
| flat | 0 | 114 | 6.84 | 4 | 4 | 6 | -0.16 | 30 of 30, 100 | 30 of 30, 100 | 23 of 30, 100 | 23 of 30, 100 |
| flat | 0 | 148 | 6.49 | 3 | 4 | 6 | 0.47 | 30 of 30, 100 | 30 of 30, 100 | 29 of 30, 100 | 30 of 30, 100 |
| flat | 0 | 113 | 6.05 | 4 | 4 | 6 | 1.09 | 30 of 30, 100 | 30 of 30, 100 | 24 of 30, 100 | 25 of 30, 100 |
| flat | 0 | 146 | 5.07 | 3 | 4 | 6 | 3.28 | 30 of 30, 0 | 30 of 30, 0 | 30 of 30, 7 | 30 of 30, 10 |
| flat | 0 | 145 | 4.48 | 3 | 4 | 6 | 4.38 | 30 of 30, 0 | 30 of 30, 0 | 30 of 30, 3 | 30 of 30, 0 |
| flat | 0 | 180 | 4.17 | 2 | 4 | 6 | 5.31 | 30 of 30, 0 | 30 of 30, 0 | 29 of 30, 0 | 30 of 30, 0 |
| flat | 0 | 179 | 3.68 | 2 | 4 | 6 | 6.72 | 30 of 30, 0 | 30 of 30, 0 | 30 of 30, 0 | 30 of 30, 0 |
| flat | 0 | 178 | 3.25 | 2 | 4 | 6 | 7.97 | 30 of 30, 0 | 30 of 30, 0 | 30 of 30, 0 | 29 of 30, 0 |
| flat | 8 | 18 | 14.07 | 8 | 4 | 6 | -0.78 | 30 of 30, 100 | 30 of 30, 100 | 30 of 30, 100 | 15 of 15, 100 |
| flat | 8 | 51 | 12.86 | 6.5 | 4 | 6 | 0.31 | 60 of 60, 100 | 60 of 60, 100 | 60 of 60, 100 | 60 of 60, 100 |
| flat | 8 | 50 | 11.36 | 6.5 | 4 | 6 | 1.88 | 60 of 60, 100 | 60 of 60, 100 | 60 of 60, 100 | 60 of 60, 100 |
| flat | 8 | 84 | 11.09 | 5 | 4 | 6 | 2.19 | 60 of 60, 88 | 60 of 60, 100 | 60 of 60, 95 | 60 of 60, 100 |
| flat | 8 | 49 | 10.04 | 6.5 | 4 | 6 | 3.12 | 60 of 60, 28 | 60 of 60, 35 | 60 of 60, 20 | 60 of 60, 43 |
| flat | 8 | 116 | 8.77 | 4 | 4 | 6 | 5.00 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 8 | 115 | 7.75 | 4 | 4 | 6 | 6.41 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 8 | 114 | 6.84 | 4 | 4 | 6 | 7.81 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 8 | 148 | 6.49 | 3 | 4 | 6 | 8.44 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 16 | 55 | 21.11 | 6.5 | 6 | 3 | 0.00 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| flat | 16 | 88 | 18.21 | 5 | 6 | 3 | 1.41 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| flat | 16 | 20 | 18.02 | 8 | 4 | 6 | 4.22 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| flat | 16 | 19 | 15.92 | 8 | 4 | 6 | 5.78 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| flat | 16 | 52 | 14.56 | 6.5 | 4 | 6 | 6.88 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| flat | 16 | 18 | 14.07 | 8 | 4 | 6 | 7.19 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| flat | 24 | 25 | 33.48 | 8 | 6 | 3 | 1.25 | 60 of 60, 100 | 60 of 60, 100 | 60 of 60, 98 | 60 of 60, 100 |
| flat | 24 | 24 | 29.58 | 8 | 6 | 3 | 3.59 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 24 | 23 | 26.13 | 8 | 6 | 3 | 5.47 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 24 | 56 | 23.89 | 6.5 | 6 | 3 | 6.09 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 24 | 55 | 21.11 | 6.5 | 6 | 3 | 8.12 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 | 60 of 60, 0 |
| flat | 28 | 60 | 39.21 | 6.5 | 10 | 0 | -0.78 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| flat | 28 | 26 | 37.89 | 8 | 8 | 0 | 1.09 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| flat | 28 | 25 | 33.48 | 8 | 6 | 3 | 5.31 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| flat | 28 | 24 | 29.58 | 8 | 6 | 3 | 7.50 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| wall | -8 | 177 | 2.87 | 2 | 4 | 6 | -0.47 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 176 | 2.54 | 2 | 2 | 6 | 0.16 | 60 of 60, 100 | 60 of 60, 100 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 175 | 2.24 | 2 | 2 | 6 | 1.25 | 60 of 60, 90 | 59 of 60, 98 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 174 | 1.98 | 2 | 2 | 6 | 2.34 | 60 of 60, 57 | 59 of 60, 29 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 173 | 1.75 | 2 | 2 | 6 | 3.12 | 60 of 60, 15 | 60 of 60, 17 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 206 | 1.44 | 1.5 | 2 | 6 | 4.53 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 205 | 1.27 | 1.5 | 2 | 6 | 5.31 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 204 | 1.13 | 1.5 | 2 | 6 | 6.09 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 202 | 0.88 | 1.5 | 2 | 6 | 7.66 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| wall | -8 | 201 | 0.78 | 1.5 | 2 | 6 | 8.44 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| wall | 0 | 147 | 5.74 | 3 | 4 | 6 | 0.16 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 146 | 5.07 | 3 | 4 | 6 | 1.56 | 30 of 30, 97 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 145 | 4.48 | 3 | 4 | 6 | 2.66 | 30 of 30, 50 | 30 of 30, 80 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 180 | 4.17 | 2 | 4 | 6 | 4.38 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 179 | 3.68 | 2 | 4 | 6 | 5.62 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 178 | 3.25 | 2 | 4 | 6 | 6.56 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| wall | 0 | 177 | 2.87 | 2 | 4 | 6 | 7.50 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| wall | 8 | 151 | 9.42 | 3 | 6 | 3 | -0.62 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| wall | 8 | 115 | 7.75 | 4 | 4 | 6 | 2.19 | 60 of 60, 100 | 60 of 60, 100 | 0 of 15, - | 0 of 15, - |
| wall | 8 | 114 | 6.84 | 4 | 4 | 6 | 4.53 | 60 of 60, 7 | 60 of 60, 13 | 0 of 15, - | 0 of 15, - |
| wall | 8 | 148 | 6.49 | 3 | 4 | 6 | 6.56 | 60 of 60, 0 | 60 of 60, 0 | 15 of 15, 0 | 15 of 15, 0 |
| wall | 8 | 147 | 5.74 | 3 | 4 | 6 | 8.12 | 60 of 60, 0 | 60 of 60, 0 | 15 of 15, 0 | 15 of 15, 0 |
| wall | 16 | 119 | 12.71 | 4 | 6 | 3 | 0.00 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| wall | 16 | 153 | 12.06 | 3 | 6 | 3 | 2.81 | 15 of 15, 13 | 15 of 15, 7 | 15 of 15, 27 | 15 of 15, 27 |
| wall | 16 | 152 | 10.66 | 3 | 6 | 3 | 5.47 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| wall | 16 | 151 | 9.42 | 3 | 6 | 3 | 7.34 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| wall | 24 | 156 | 17.49 | 3 | 10 | 0 | 1.72 | 60 of 60, 100 | 60 of 60, 100 | 0 of 0, - | 0 of 0, - |
| wall | 24 | 155 | 15.45 | 3 | 8 | 0 | 4.06 | 60 of 60, 7 | 60 of 60, 7 | 0 of 0, - | 0 of 0, - |
| wall | 24 | 154 | 13.65 | 3 | 8 | 0 | 6.56 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| wall | 24 | 119 | 12.71 | 4 | 6 | 3 | 7.97 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| wall | 24 | 153 | 12.06 | 3 | 6 | 3 | 10.78 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| wall | 28 | 158 | 22.41 | 3 | 10 | 0 | -0.94 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| wall | 28 | 157 | 19.80 | 3 | 10 | 0 | 2.97 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| wall | 28 | 156 | 17.49 | 3 | 10 | 0 | 5.78 | 15 of 15, 80 | 15 of 15, 100 | 15 of 15, 87 | 15 of 15, 87 |
| wall | 28 | 155 | 15.45 | 3 | 8 | 0 | 8.12 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | -8 | 178 | 3.25 | 2 | 4 | 6 | -0.47 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 212 | 3.03 | 1.5 | 4 | 6 | 1.25 | 60 of 60, 92 | 60 of 60, 100 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 211 | 2.68 | 1.5 | 4 | 6 | 2.81 | 60 of 60, 13 | 60 of 60, 13 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 210 | 2.37 | 1.5 | 4 | 6 | 4.22 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 209 | 2.09 | 1.5 | 4 | 6 | 5.47 | 60 of 60, 0 | 60 of 60, 0 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 244 | 1.84 | 1 | 4 | 6 | 7.66 | 60 of 60, 0 | 60 of 60, 2 | 0 of 30, - | 0 of 30, - |
| slope | -8 | 243 | 1.63 | 1 | 4 | 6 | 8.91 | 60 of 60, 0 | 60 of 60, 2 | 0 of 0, - | 0 of 0, - |
| slope | 0 | 146 | 5.07 | 3 | 4 | 6 | -0.47 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 216 | 4.97 | 1.5 | 6 | 3 | 0.47 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 145 | 4.48 | 3 | 4 | 6 | 1.41 | 30 of 30, 100 | 30 of 30, 100 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 215 | 4.39 | 1.5 | 6 | 3 | 2.34 | 30 of 30, 33 | 30 of 30, 17 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 180 | 4.17 | 2 | 4 | 6 | 3.91 | 30 of 30, 7 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 179 | 3.68 | 2 | 4 | 6 | 5.94 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| slope | 0 | 178 | 3.25 | 2 | 4 | 6 | 7.50 | 30 of 30, 0 | 30 of 30, 0 | 0 of 30, - | 0 of 30, - |
| slope | 8 | 185 | 7.74 | 2 | 6 | 3 | 0.47 | 60 of 60, 100 | 60 of 60, 100 | 15 of 15, 100 | 15 of 15, 100 |
| slope | 8 | 184 | 6.84 | 2 | 6 | 3 | 3.12 | 60 of 60, 2 | 60 of 60, 2 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 8 | 183 | 6.04 | 2 | 6 | 3 | 5.31 | 60 of 60, 0 | 60 of 60, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 8 | 217 | 5.63 | 1.5 | 6 | 3 | 6.09 | 60 of 60, 0 | 60 of 60, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 8 | 146 | 5.07 | 3 | 4 | 6 | 7.50 | 60 of 60, 0 | 60 of 60, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 8 | 216 | 4.97 | 1.5 | 6 | 3 | 8.44 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| slope | 16 | 188 | 11.22 | 2 | 10 | 0 | 0.47 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| slope | 16 | 152 | 10.66 | 3 | 6 | 3 | 1.88 | 15 of 15, 53 | 15 of 15, 93 | 15 of 15, 40 | 15 of 15, 100 |
| slope | 16 | 187 | 9.92 | 2 | 8 | 0 | 2.19 | 15 of 15, 73 | 15 of 15, 100 | 15 of 15, 80 | 15 of 15, 100 |
| slope | 16 | 151 | 9.42 | 3 | 6 | 3 | 4.53 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 16 | 220 | 8.16 | 1.5 | 10 | 0 | 5.47 | 15 of 15, 13 | 15 of 15, 40 | 15 of 15, 20 | 15 of 15, 47 |
| slope | 16 | 115 | 7.75 | 4 | 4 | 6 | 6.25 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 16 | 185 | 7.74 | 2 | 6 | 3 | 8.44 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 24 | 155 | 15.45 | 3 | 8 | 0 | 0.78 | 60 of 60, 100 | 60 of 60, 100 | 0 of 0, - | 0 of 0, - |
| slope | 24 | 120 | 14.39 | 4 | 6 | 3 | 2.19 | 60 of 60, 98 | 60 of 60, 100 | 0 of 0, - | 0 of 0, - |
| slope | 24 | 154 | 13.65 | 3 | 8 | 0 | 3.91 | 60 of 60, 7 | 60 of 60, 7 | 0 of 0, - | 0 of 0, - |
| slope | 24 | 119 | 12.71 | 4 | 6 | 3 | 5.31 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| slope | 24 | 153 | 12.06 | 3 | 6 | 3 | 6.72 | 60 of 60, 0 | 60 of 60, 0 | 0 of 0, - | 0 of 0, - |
| slope | 24 | 188 | 11.22 | 2 | 10 | 0 | 8.44 | 60 of 60, 10 | 60 of 60, 17 | 0 of 0, - | 0 of 0, - |
| slope | 28 | 157 | 19.80 | 3 | 10 | 0 | 0.00 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| slope | 28 | 156 | 17.49 | 3 | 10 | 0 | 3.59 | 15 of 15, 93 | 15 of 15, 100 | 15 of 15, 100 | 15 of 15, 100 |
| slope | 28 | 155 | 15.45 | 3 | 8 | 0 | 4.69 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 7 |
| slope | 28 | 120 | 14.39 | 4 | 6 | 3 | 6.25 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |
| slope | 28 | 154 | 13.65 | 3 | 8 | 0 | 7.97 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 | 15 of 15, 0 |

Reading it:

- **Half the bursts fail at 2.3 to 3.0 dB of arithmetic margin** for every class but one, and 2% fail at 3.2 to 4.4 dB: 4.0 dB for formats at 6 dB of drive (two-thirds of the bursts), 3.2 dB at 3 dB of drive. The spread is 0.4 to 0.7 dB. A burst sent at exactly 3.0 dB of margin is on the steep part of the curve: about one in four is lost at 6 dB of drive and one in twenty at 3 dB of drive.
- **So the 3 dB the recommender starts with has nothing spare; it is 0.2 to 1.4 dB short of the 2% point.** What makes the shipped modem work at a few percent loss is that it never sends at exactly 3 dB: the fastest format with at least 3 dB has on average half a rate step more, and the loop adds margin after failures (section 3.2: 3.6 to 4.5 dB of true margin in use).
- The exception is the 1024-point constellation (10 bits a tone, 0 dB of drive) in the 3, 2 and 1.5 kHz bands: it fails with 6 to 8 dB of margin on the wall and slope paths at 16 to 28 dB. That is a floor in the receiver for the narrow-band formats at strong signal, not noise, and is the effect #152 describes (its receive-window change is not in this branch). It is why the "0 dB drive" rows read 4 to 8 dB.
- Long bursts need 0.1 to 0.2 dB more than short ones. The 8 kHz band limit makes no difference to the payload once a burst is found.
- By path, the flat path is the tightest curve (spread 0.4 to 0.5 dB). The wall and the slope are wider (1.2 to 1.5 dB) because their strong-level formats include the 10-bit ones.
- **Headers.** With receivers band-limited at 8 kHz, of 9,330 bursts none was missed by the detector and 3 were found with an unreadable header, down to -8 dB. Every loss there is the payload. With wide receive audio, every burst at -8 dB is not found, 66% at 0 dB and 5% at 8 dB, on every path: the detector, not the header's code and not the payload, as #153 is investigating. (In the loop runs of 3.2 about 4% of bursts at -6 dB were lost before the payload; those are two stations taking turns, where a burst can also be missed because the receiver is busy with its own transmission or report.)
- **What the receiver believes.** On decoded bursts the margin from the burst's own measurement is within about 0.5 dB of the true one at 6 dB of drive on long bursts, and reads 0.4 to 1.2 dB high on short bursts (a 30-byte burst has few symbols to measure). On the wall and slope at 3 and 0 dB of drive it reads 1 to 2 dB low. Only decoded bursts are in this, so it flatters slightly.

### 3.4 Bigger constellations at the same information rate

`ConstellationThresholdProbe.Thresholds`: for a format, the level at which half of 32 seeded bursts decode, found to a quarter of a decibel, as `SuddenBench.Threshold` does it (white noise, 8 to 48 payload symbols, the start and the header given to the receiver, so this is the payload decoder alone). Beside it, the level at which the table says the format just holds. The whole format table is rebuilt with every constellation one, two or three sizes bigger at the same information rate (the code rate falls to match) by the probe switch. Flat path, and the Winchester curve at the transmitter; the full band, and the 5 and 3 kHz bands.

#### Flat path

Each cell: constellation bits and code rate; the level the table says it needs and the level at which half of 32 bursts decoded (dB, signal to noise at 1 kHz for a full-band burst at full drive); the gap between them.

| Top and step | Information bits a tone | Drive, dB | Rule's constellation | One size bigger | Two sizes bigger | Three sizes bigger | Best measured level | Gain in level over the rule's, dB |
|---|---|---|---|---|---|---|---|---|
| 8 kHz, 0 | 0.20 | 6 | 1 at 0.20: -14.0, -9.7, gap +4.3 | - | - | - | rule, -9.7 | +0.0 |
| 8 kHz, 2 | 0.26 | 6 | 1 at 0.26: -13.0, -9.3, gap +3.7 | - | - | - | rule, -9.3 | +0.0 |
| 8 kHz, 4 | 0.33 | 6 | 1 at 0.33: -11.3, -8.7, gap +2.6 | - | - | - | rule, -8.7 | +0.0 |
| 8 kHz, 5 | 0.37 | 6 | 1 at 0.37: -10.6, -8.2, gap +2.4 | - | - | - | rule, -8.2 | +0.0 |
| 8 kHz, 6 | 0.42 | 6 | 2 at 0.21: -10.8, -3.7, gap +7.1 | - | - | - | rule, -3.7 | +0.0 |
| 8 kHz, 7 | 0.48 | 6 | 2 at 0.24: -10.2, -4.0, gap +6.2 | - | - | - | rule, -4.0 | +0.0 |
| 8 kHz, 8 | 0.54 | 6 | 2 at 0.27: -9.4, -3.6, gap +5.7 | - | - | - | rule, -3.6 | +0.0 |
| 8 kHz, 10 | 0.69 | 6 | 2 at 0.34: -8.1, -3.6, gap +4.5 | 4 at 0.17: -7.5, -2.6, gap +4.9 | - | - | rule, -3.6 | +0.0 |
| 8 kHz, 13 | 1.00 | 6 | 2 at 0.50: -5.8, -3.3, gap +2.4 | 4 at 0.25: -5.4, -2.3, gap +3.1 | 6 at 0.17: -5.0, -1.6, gap +3.4 | - | rule, -3.3 | +0.0 |
| 8 kHz, 16 | 1.45 | 6 | 2 at 0.72: -2.9, -1.3, gap +1.7 | 4 at 0.36: -3.0, -0.6, gap +2.4 | 6 at 0.24: -2.6, 0.1, gap +2.8 | - | rule, -1.3 | +0.0 |
| 8 kHz, 18 | 1.86 | 6 | 4 at 0.47: -1.3, 2.9, gap +4.2 | 6 at 0.31: -0.7, 2.0, gap +2.8 | 8 at 0.23: -0.6, 2.3, gap +2.9 | - | 1 bigger, 2.0 | +0.8 |
| 8 kHz, 20 | 2.38 | 6 | 4 at 0.59: 0.9, 3.5, gap +2.6 | 6 at 0.40: 1.3, 4.2, gap +2.9 | 8 at 0.30: 1.5, 4.8, gap +3.2 | - | rule, 3.5 | +0.0 |
| 8 kHz, 21 | 2.69 | 3 | 4 at 0.67: 5.1, 6.7, gap +1.7 | 6 at 0.45: 5.5, 7.8, gap +2.3 | 8 at 0.34: 5.7, 8.5, gap +2.8 | - | rule, 6.7 | +0.0 |
| 8 kHz, 22 | 3.05 | 3 | 4 at 0.76: 6.5, 7.9, gap +1.3 | 6 at 0.51: 6.7, 8.8, gap +2.1 | 8 at 0.38: 7.1, 9.8, gap +2.8 | - | rule, 7.9 | +0.0 |
| 8 kHz, 23 | 3.45 | 3 | 6 at 0.57: 8.0, 10.0, gap +2.0 | 8 at 0.43: 8.4, 11.2, gap +2.8 | 10 at 0.34: 8.6, 11.6, gap +3.1 | - | rule, 10.0 | +0.0 |
| 8 kHz, 24 | 3.91 | 3 | 6 at 0.65: 9.4, 12.0, gap +2.6 | 8 at 0.49: 10.0, 12.6, gap +2.6 | 10 at 0.39: 10.2, 13.3, gap +3.1 | - | rule, 12.0 | +0.0 |
| 8 kHz, 25 | 4.42 | 3 | 6 at 0.74: 11.2, 13.1, gap +2.0 | 8 at 0.55: 11.6, 14.2, gap +2.6 | 10 at 0.44: 12.0, 15.2, gap +3.2 | - | rule, 13.1 | +0.0 |
| 8 kHz, 26 | 5.01 | 0 | 8 at 0.63: 16.3, 18.6, gap +2.3 | 10 at 0.50: 16.8, 19.8, gap +3.1 | - | - | rule, 18.6 | +0.0 |
| 8 kHz, 28 | 6.41 | 0 | 10 at 0.64: 21.0, 23.9, gap +2.9 | - | - | - | rule, 23.9 | +0.0 |
| 8 kHz, 30 | 8.22 | 0 | 10 at 0.82: 26.2, 28.3, gap +2.1 | - | - | - | rule, 28.3 | +0.0 |
| 5 kHz, 10 | 0.69 | 6 | 2 at 0.34: -10.2, -5.4, gap +4.8 | 4 at 0.17: -9.6, -4.7, gap +4.9 | - | - | rule, -5.4 | +0.0 |
| 5 kHz, 13 | 1.00 | 6 | 2 at 0.50: -7.9, -5.1, gap +2.8 | 4 at 0.25: -7.5, -3.7, gap +3.8 | 6 at 0.17: -7.1, -3.1, gap +4.0 | - | rule, -5.1 | +0.0 |
| 5 kHz, 16 | 1.45 | 6 | 2 at 0.72: -5.0, -3.2, gap +1.8 | 4 at 0.36: -5.1, -2.2, gap +2.9 | 6 at 0.24: -4.7, -1.5, gap +3.2 | - | rule, -3.2 | +0.0 |
| 5 kHz, 18 | 1.86 | 6 | 4 at 0.47: -3.4, 1.1, gap +4.5 | 6 at 0.31: -2.8, 0.4, gap +3.2 | 8 at 0.23: -2.7, 0.7, gap +3.4 | - | 1 bigger, 0.4 | +0.7 |
| 5 kHz, 20 | 2.38 | 6 | 4 at 0.59: -1.3, 1.5, gap +2.8 | 6 at 0.40: -0.8, 2.3, gap +3.1 | 8 at 0.30: -0.6, 3.0, gap +3.5 | - | rule, 1.5 | +0.0 |
| 5 kHz, 22 | 3.05 | 3 | 4 at 0.76: 4.4, 6.1, gap +1.7 | 6 at 0.51: 4.6, 7.0, gap +2.4 | 8 at 0.38: 5.0, 8.0, gap +3.1 | - | rule, 6.1 | +0.0 |
| 5 kHz, 23 | 3.45 | 3 | 6 at 0.57: 5.9, 8.3, gap +2.4 | 8 at 0.43: 6.3, 9.4, gap +3.1 | 10 at 0.34: 6.5, 10.0, gap +3.5 | - | rule, 8.3 | +0.0 |
| 5 kHz, 24 | 3.91 | 3 | 6 at 0.65: 7.3, 10.2, gap +2.9 | 8 at 0.49: 7.8, 10.9, gap +3.1 | 10 at 0.39: 8.1, 11.6, gap +3.5 | - | rule, 10.2 | +0.0 |
| 5 kHz, 26 | 5.01 | 0 | 8 at 0.63: 14.2, 17.0, gap +2.8 | 10 at 0.50: 14.7, 18.0, gap +3.4 | - | - | rule, 17.0 | +0.0 |
| 3 kHz, 10 | 0.69 | 6 | 2 at 0.34: -12.5, -9.8, gap +2.8 | 4 at 0.17: -12.0, -8.6, gap +3.4 | - | - | rule, -9.8 | +0.0 |
| 3 kHz, 13 | 1.00 | 6 | 2 at 0.50: -10.2, -7.5, gap +2.8 | 4 at 0.25: -9.8, -7.2, gap +2.6 | 6 at 0.17: -9.4, -6.7, gap +2.8 | - | rule, -7.5 | +0.0 |
| 3 kHz, 16 | 1.45 | 6 | 2 at 0.72: -7.3, -6.0, gap +1.3 | 4 at 0.36: -7.4, -5.3, gap +2.1 | 6 at 0.24: -7.0, -4.4, gap +2.6 | - | rule, -6.0 | +0.0 |
| 3 kHz, 18 | 1.86 | 6 | 4 at 0.47: -5.7, -3.6, gap +2.1 | 6 at 0.31: -5.2, -2.7, gap +2.4 | 8 at 0.23: -5.0, -2.3, gap +2.8 | - | rule, -3.6 | +0.0 |
| 3 kHz, 20 | 2.38 | 6 | 4 at 0.59: -3.6, -1.6, gap +2.0 | 6 at 0.40: -3.1, -0.5, gap +2.6 | 8 at 0.30: -2.9, 0.2, gap +3.1 | - | rule, -1.6 | +0.0 |
| 3 kHz, 22 | 3.05 | 3 | 4 at 0.76: 2.1, 3.3, gap +1.2 | 6 at 0.51: 2.2, 4.2, gap +2.0 | 8 at 0.38: 2.7, 5.1, gap +2.4 | - | rule, 3.3 | +0.0 |
| 3 kHz, 23 | 3.45 | 3 | 6 at 0.57: 3.6, 5.4, gap +1.8 | 8 at 0.43: 4.0, 6.6, gap +2.6 | 10 at 0.34: 4.2, 7.0, gap +2.9 | - | rule, 5.4 | +0.0 |
| 3 kHz, 24 | 3.91 | 3 | 6 at 0.65: 5.0, 6.8, gap +1.8 | 8 at 0.49: 5.5, 8.0, gap +2.4 | 10 at 0.39: 5.8, 8.7, gap +2.9 | - | rule, 6.8 | +0.0 |
| 3 kHz, 26 | 5.01 | 0 | 8 at 0.63: 11.9, 14.2, gap +2.3 | 10 at 0.50: 12.3, 15.2, gap +2.9 | - | - | rule, 14.2 | +0.0 |
| 1.5 kHz, 0 | 0.20 | 6 | 1 at 0.20: -21.8, -18.1, gap +3.7 | - | - | - | rule, -18.1 | +0.0 |
| 1.5 kHz, 2 | 0.26 | 6 | 1 at 0.26: -20.7, -17.7, gap +3.1 | - | - | - | rule, -17.7 | +0.0 |
| 1.5 kHz, 4 | 0.33 | 6 | 1 at 0.33: -19.0, -16.7, gap +2.3 | - | - | - | rule, -16.7 | +0.0 |
| 1.5 kHz, 5 | 0.37 | 6 | 1 at 0.37: -18.4, -16.1, gap +2.3 | - | - | - | rule, -16.1 | +0.0 |
| 1.5 kHz, 6 | 0.42 | 6 | 2 at 0.21: -18.5, -12.7, gap +5.9 | - | - | - | rule, -12.7 | +0.0 |
| 1.5 kHz, 8 | 0.54 | 6 | 2 at 0.27: -17.1, -12.6, gap +4.5 | - | - | - | rule, -12.6 | +0.0 |

Gap between the decoder and the table, by constellation and code rate (every format measured on this path):

| Constellation bits | Code rate under 0.35 | 0.35 to 0.5 | 0.5 to 0.65 | 0.65 to 0.8 | over 0.8 |
|---|---|---|---|---|---|
| 1 | +3.3 (6) | +2.4 (2) | - | - | - |
| 2 | +5.2 (8) | - | +2.6 (3) | +1.6 (3) | - |
| 4 | +3.8 (6) | +3.0 (6) | +2.4 (3) | +1.5 (4) | - |
| 6 | +3.0 (9) | +2.7 (4) | +2.1 (6) | +2.3 (4) | - |
| 8 | +3.1 (7) | +2.7 (9) | +2.5 (4) | - | - |
| 10 | +3.2 (3) | +3.2 (4) | +3.0 (9) | - | +2.1 (3) |

#### Winchester curve at the transmitter

Each cell: constellation bits and code rate; the level the table says it needs and the level at which half of 32 bursts decoded (dB, signal to noise at 1 kHz for a full-band burst at full drive); the gap between them.

| Top and step | Information bits a tone | Drive, dB | Rule's constellation | One size bigger | Two sizes bigger | Three sizes bigger | Best measured level | Gain in level over the rule's, dB |
|---|---|---|---|---|---|---|---|---|
| 8 kHz, 0 | 0.20 | 6 | 1 at 0.20: -4.7, 0.7, gap +5.4 | - | - | - | rule, 0.7 | +0.0 |
| 8 kHz, 2 | 0.26 | 6 | 1 at 0.26: -1.9, 3.5, gap +5.4 | - | - | - | rule, 3.5 | +0.0 |
| 8 kHz, 4 | 0.33 | 6 | 1 at 0.33: 1.7, 6.9, gap +5.2 | - | - | - | rule, 6.9 | +0.0 |
| 8 kHz, 5 | 0.37 | 6 | 1 at 0.37: 3.7, 8.9, gap +5.2 | - | - | - | rule, 8.9 | +0.0 |
| 8 kHz, 6 | 0.42 | 6 | 2 at 0.21: -1.2, 3.6, gap +4.8 | - | - | - | rule, 3.6 | +0.0 |
| 8 kHz, 7 | 0.48 | 6 | 2 at 0.24: 0.2, 4.7, gap +4.5 | - | - | - | rule, 4.7 | +0.0 |
| 8 kHz, 8 | 0.54 | 6 | 2 at 0.27: 1.8, 6.6, gap +4.8 | - | - | - | rule, 6.6 | +0.0 |
| 8 kHz, 10 | 0.69 | 6 | 2 at 0.34: 5.5, 10.3, gap +4.8 | 4 at 0.17: 2.0, 6.0, gap +4.0 | - | - | 1 bigger, 6.0 | +4.2 |
| 8 kHz, 13 | 1.00 | 6 | 2 at 0.50: 12.3, 16.5, gap +4.2 | 4 at 0.25: 6.0, 10.2, gap +4.2 | 6 at 0.17: 5.6, 10.5, gap +4.9 | - | 1 bigger, 10.2 | +6.4 |
| 8 kHz, 16 | 1.45 | 6 | 2 at 0.72: 21.3, 24.8, gap +3.5 | 4 at 0.36: 11.4, 15.7, gap +4.3 | 6 at 0.24: 9.6, 14.2, gap +4.6 | - | 2 bigger, 14.2 | +10.6 |
| 8 kHz, 18 | 1.86 | 6 | 4 at 0.47: 16.0, 20.1, gap +4.2 | 6 at 0.31: 12.9, 17.6, gap +4.8 | 8 at 0.23: 12.5, 21.6, gap +9.2 | - | 1 bigger, 17.6 | +2.5 |
| 8 kHz, 20 | 2.38 | 6 | 4 at 0.59: 21.4, 25.5, gap +4.2 | 6 at 0.40: 16.9, 22.2, gap +5.2 | 8 at 0.30: 15.8, 26.3, gap +10.6 | - | 1 bigger, 22.2 | +3.4 |
| 8 kHz, 21 | 2.69 | 3 | 4 at 0.67: 27.5, 31.3, gap +3.8 | 6 at 0.45: 22.2, 26.4, gap +4.2 | 8 at 0.34: 20.6, 25.4, gap +4.8 | - | 2 bigger, 25.4 | +5.9 |
| 8 kHz, 22 | 3.05 | 3 | 4 at 0.76: 31.1, 35.4, gap +4.3 | 6 at 0.51: 24.8, 28.9, gap +4.2 | 8 at 0.38: 22.7, 27.6, gap +4.9 | - | 2 bigger, 27.6 | +7.8 |
| 8 kHz, 23 | 3.45 | 3 | 6 at 0.57: 27.6, 32.1, gap +4.5 | 8 at 0.43: 24.9, 30.8, gap +5.9 | 10 at 0.34: 24.3, 32.5, gap +8.2 | - | 1 bigger, 30.8 | +1.3 |
| 8 kHz, 24 | 3.91 | 3 | 6 at 0.65: 30.7, 35.8, gap +5.1 | 8 at 0.49: 27.4, 34.1, gap +6.7 | 10 at 0.39: 26.4, 37.1, gap +10.7 | - | 1 bigger, 34.1 | +1.7 |
| 8 kHz, 25 | 4.42 | 3 | 6 at 0.74: table 34.4, not decoded 14 dB over it | 8 at 0.55: 30.2, 39.7, gap +9.5 | 10 at 0.44: table 28.7, not decoded 14 dB over it | - | 1 bigger, 39.7 | - |
| 8 kHz, 26 | 5.01 | 0 | 8 at 0.63: table 36.4, not decoded 14 dB over it | 10 at 0.50: table 34.3, not decoded 14 dB over it | - | - | - | - |
| 8 kHz, 28 | 6.41 | 0 | 10 at 0.64: table 40.7, not decoded 14 dB over it | - | - | - | - | - |
| 8 kHz, 30 | 8.22 | 0 | 10 at 0.82: table 49.8, not decoded 14 dB over it | - | - | - | - | - |
| 5 kHz, 10 | 0.69 | 6 | 2 at 0.34: -3.1, 1.2, gap +4.3 | 4 at 0.17: -4.0, 0.6, gap +4.6 | - | - | 1 bigger, 0.6 | +0.6 |
| 5 kHz, 13 | 1.00 | 6 | 2 at 0.50: 1.8, 5.5, gap +3.7 | 4 at 0.25: -1.1, 3.0, gap +4.0 | 6 at 0.17: -0.8, 3.4, gap +4.2 | - | 1 bigger, 3.0 | +2.5 |
| 5 kHz, 16 | 1.45 | 6 | 2 at 0.72: 8.7, 11.6, gap +2.9 | 4 at 0.36: 2.6, 6.3, gap +3.7 | 6 at 0.24: 2.4, 7.5, gap +5.1 | - | 1 bigger, 6.3 | +5.2 |
| 5 kHz, 18 | 1.86 | 6 | 4 at 0.47: 5.8, 9.5, gap +3.7 | 6 at 0.31: 4.9, 9.5, gap +4.6 | 8 at 0.23: 5.1, 9.6, gap +4.5 | - | 1 bigger, 9.5 | +0.0 |
| 5 kHz, 20 | 2.38 | 6 | 4 at 0.59: 9.9, 13.1, gap +3.2 | 6 at 0.40: 7.7, 12.2, gap +4.5 | 8 at 0.30: 7.8, 16.8, gap +9.0 | - | 1 bigger, 12.2 | +0.9 |
| 5 kHz, 22 | 3.05 | 3 | 4 at 0.76: 18.2, 21.0, gap +2.8 | 6 at 0.51: 14.3, 17.3, gap +3.1 | 8 at 0.38: 13.8, 18.1, gap +4.3 | - | 1 bigger, 17.3 | +3.6 |
| 5 kHz, 23 | 3.45 | 3 | 6 at 0.57: 16.4, 19.6, gap +3.2 | 8 at 0.43: 15.4, 19.4, gap +4.0 | 10 at 0.34: 15.6, 22.7, gap +7.1 | - | 1 bigger, 19.4 | +0.2 |
| 5 kHz, 24 | 3.91 | 3 | 6 at 0.65: 18.9, 21.9, gap +3.1 | 8 at 0.49: 17.3, 21.5, gap +4.2 | 10 at 0.39: 17.3, 25.6, gap +8.2 | - | 1 bigger, 21.5 | +0.4 |
| 5 kHz, 26 | 5.01 | 0 | 8 at 0.63: 24.9, 29.3, gap +4.5 | 10 at 0.50: 24.2, 32.3, gap +8.1 | - | - | rule, 29.3 | +0.0 |
| 3 kHz, 10 | 0.69 | 6 | 2 at 0.34: -9.9, -7.0, gap +2.9 | 4 at 0.17: -9.7, -6.3, gap +3.4 | - | - | rule, -7.0 | +0.0 |
| 3 kHz, 13 | 1.00 | 6 | 2 at 0.50: -6.7, -4.4, gap +2.3 | 4 at 0.25: -7.3, -4.4, gap +2.9 | 6 at 0.17: -6.9, -3.6, gap +3.2 | - | rule, -4.4 | +0.0 |
| 3 kHz, 16 | 1.45 | 6 | 2 at 0.72: -1.8, -0.0, gap +1.8 | 4 at 0.36: -4.5, -1.4, gap +3.1 | 6 at 0.24: -4.1, -1.0, gap +3.1 | - | 1 bigger, -1.4 | +1.4 |
| 3 kHz, 18 | 1.86 | 6 | 4 at 0.47: -2.2, 0.6, gap +2.8 | 6 at 0.31: -2.0, 1.0, gap +3.1 | 8 at 0.23: -1.8, 1.3, gap +3.1 | - | rule, 0.6 | +0.0 |
| 3 kHz, 20 | 2.38 | 6 | 4 at 0.59: 0.6, 2.9, gap +2.3 | 6 at 0.40: 0.3, 4.9, gap +4.6 | 8 at 0.30: 0.6, 4.0, gap +3.4 | - | rule, 2.9 | +0.0 |
| 3 kHz, 22 | 3.05 | 3 | 4 at 0.76: 7.6, 9.1, gap +1.5 | 6 at 0.51: 6.0, 8.4, gap +2.4 | 8 at 0.38: 6.2, 9.0, gap +2.8 | - | 1 bigger, 8.4 | +0.7 |
| 3 kHz, 23 | 3.45 | 3 | 6 at 0.57: 7.5, 9.8, gap +2.3 | 8 at 0.43: 7.7, 10.6, gap +2.9 | 10 at 0.34: 8.0, 11.0, gap +3.1 | - | rule, 9.8 | +0.0 |
| 3 kHz, 24 | 3.91 | 3 | 6 at 0.65: 9.4, 11.3, gap +2.0 | 8 at 0.49: 9.3, 13.6, gap +4.3 | 10 at 0.39: 9.6, 12.9, gap +3.4 | - | rule, 11.3 | +0.0 |
| 3 kHz, 26 | 5.01 | 0 | 8 at 0.63: 15.9, 18.7, gap +2.8 | 10 at 0.50: 16.2, 19.9, gap +3.7 | - | - | rule, 18.7 | +0.0 |
| 1.5 kHz, 0 | 0.20 | 6 | 1 at 0.20: -23.1, -19.2, gap +3.8 | - | - | - | rule, -19.2 | +0.0 |
| 1.5 kHz, 2 | 0.26 | 6 | 1 at 0.26: -21.8, -18.5, gap +3.2 | - | - | - | rule, -18.5 | +0.0 |
| 1.5 kHz, 4 | 0.33 | 6 | 1 at 0.33: -20.4, -17.8, gap +2.6 | - | - | - | rule, -17.8 | +0.0 |
| 1.5 kHz, 5 | 0.37 | 6 | 1 at 0.37: -19.6, -17.2, gap +2.4 | - | - | - | rule, -17.2 | +0.0 |
| 1.5 kHz, 6 | 0.42 | 6 | 2 at 0.21: -19.8, -14.5, gap +5.2 | - | - | - | rule, -14.5 | +0.0 |
| 1.5 kHz, 8 | 0.54 | 6 | 2 at 0.27: -18.4, -14.6, gap +3.8 | - | - | - | rule, -14.6 | +0.0 |

Gap between the decoder and the table, by constellation and code rate (every format measured on this path):

| Constellation bits | Code rate under 0.35 | 0.35 to 0.5 | 0.5 to 0.65 | 0.65 to 0.8 | over 0.8 |
|---|---|---|---|---|---|
| 1 | +4.3 (6) | +3.8 (2) | - | - | - |
| 2 | +4.4 (8) | - | +3.4 (3) | +2.8 (3) | - |
| 4 | +3.8 (6) | +3.6 (6) | +3.2 (3) | +3.1 (4) | - |
| 6 | +4.2 (9) | +4.6 (4) | +3.3 (6) | +3.4 (3) 1 not decoded | - |
| 8 | +6.3 (7) | +4.4 (9) | +5.6 (3) 1 not decoded | - | - |
| 10 | +6.1 (3) | +7.4 (3) 1 not decoded | +5.9 (4) 5 not decoded | - |  3 not decoded |

#### The extra the decoder needs with a bigger constellation, beyond the table

The gap with the bigger size less the gap with the rule's, dB, over every format measured both ways; and the plain difference in measured level.

| Path | Sizes bigger | Formats | Extra gap: mean (lowest, highest) | Measured level, bigger less rule's: mean (lowest, highest) |
|---|---|---|---|---|
| flat | 1 | 31 | +0.42 (-1.4, +1.1) | +0.79 (-0.8, +1.5) |
| flat | 2 | 28 | +0.74 (-1.2, +1.4) | +1.31 (-0.6, +2.1) |
| slope | 1 | 27 | +0.89 (-0.8, +3.6) | -1.67 (-9.1, +3.0) |
| slope | 2 | 24 | +2.32 (+0.3, +6.4) | -0.69 (-10.6, +3.7) |

#### Flat path: the fastest measured format that half-decodes at each level

Only formats measured with a bigger size as well are in the comparison.

| Level, dB | Rule's constellation only: kbit/s (top, step) | Any size: kbit/s (top, step, bits at code rate) | Gain, % |
|---|---|---|---|
| -8 | 1.88 (3 kHz, 10) | 1.88 (3 kHz, 10) | +0 |
| -6 | 3.96 (3 kHz, 16) | 3.96 (3 kHz, 16) | +0 |
| -4 | 4.66 (5 kHz, 13) | 4.66 (5 kHz, 13) | +0 |
| -2 | 7.57 (8 kHz, 13) | 7.57 (8 kHz, 13) | +0 |
| 0 | 10.98 (8 kHz, 16) | 10.98 (8 kHz, 16) | +0 |
| 2 | 11.09 (5 kHz, 20) | 11.09 (5 kHz, 20) | +0 |
| 4 | 18.02 (8 kHz, 20) | 18.02 (8 kHz, 20) | +0 |
| 6 | 18.02 (8 kHz, 20) | 18.02 (8 kHz, 20) | +0 |
| 8 | 23.09 (8 kHz, 22) | 23.09 (8 kHz, 22) | +0 |
| 10 | 26.13 (8 kHz, 23) | 26.13 (8 kHz, 23) | +0 |
| 12 | 29.58 (8 kHz, 24) | 29.58 (8 kHz, 24) | +0 |
| 14 | 33.48 (8 kHz, 25) | 33.48 (8 kHz, 25) | +0 |
| 16 | 33.48 (8 kHz, 25) | 33.48 (8 kHz, 25) | +0 |
| 18 | 33.48 (8 kHz, 25) | 33.48 (8 kHz, 25) | +0 |
| 20 | 37.89 (8 kHz, 26) | 37.89 (8 kHz, 26) | +0 |
| 22 | 37.89 (8 kHz, 26) | 37.89 (8 kHz, 26) | +0 |
| 24 | 48.54 (8 kHz, 28) | 48.54 (8 kHz, 28) | +0 |
| 26 | 48.54 (8 kHz, 28) | 48.54 (8 kHz, 28) | +0 |
| 28 | 48.54 (8 kHz, 28) | 48.54 (8 kHz, 28) | +0 |
| 30 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |
| 32 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |
| 34 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |
| 36 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |
| 38 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |
| 40 | 62.19 (8 kHz, 30) | 62.19 (8 kHz, 30) | +0 |

Mean gain over the levels where the rule's constellation decodes anything: +0.0%.

#### Winchester curve at the transmitter: the fastest measured format that half-decodes at each level

Only formats measured with a bigger size as well are in the comparison.

| Level, dB | Rule's constellation only: kbit/s (top, step) | Any size: kbit/s (top, step, bits at code rate) | Gain, % |
|---|---|---|---|
| -6 | 1.88 (3 kHz, 10) | 1.88 (3 kHz, 10) | +0 |
| -4 | 2.73 (3 kHz, 13) | 2.73 (3 kHz, 13) | +0 |
| -2 | 2.73 (3 kHz, 13) | 2.73 (3 kHz, 13) | +0 |
| 0 | 3.96 (3 kHz, 16) | 3.96 (3 kHz, 16) | +0 |
| 2 | 5.07 (3 kHz, 18) | 5.07 (3 kHz, 18) | +0 |
| 4 | 6.49 (3 kHz, 20) | 6.49 (3 kHz, 20) | +0 |
| 6 | 6.49 (3 kHz, 20) | 6.49 (3 kHz, 20) | +0 |
| 8 | 6.49 (3 kHz, 20) | 6.76 (5 kHz, 16, 4 at 0.36) | +4 |
| 10 | 9.42 (3 kHz, 23) | 9.42 (3 kHz, 23) | +0 |
| 12 | 10.66 (3 kHz, 24) | 10.66 (3 kHz, 24) | +0 |
| 14 | 11.09 (5 kHz, 20) | 11.09 (5 kHz, 20) | +0 |
| 16 | 11.09 (5 kHz, 20) | 11.09 (5 kHz, 20) | +0 |
| 18 | 11.09 (5 kHz, 20) | 14.21 (5 kHz, 22, 6 at 0.51) | +28 |
| 20 | 16.09 (5 kHz, 23) | 16.09 (5 kHz, 23) | +0 |
| 22 | 18.21 (5 kHz, 24) | 18.21 (5 kHz, 24) | +0 |
| 24 | 18.21 (5 kHz, 24) | 18.21 (5 kHz, 24) | +0 |
| 26 | 18.21 (5 kHz, 24) | 20.40 (8 kHz, 21, 8 at 0.34) | +12 |
| 28 | 18.21 (5 kHz, 24) | 23.09 (8 kHz, 22, 8 at 0.38) | +27 |
| 30 | 23.33 (5 kHz, 26) | 23.33 (5 kHz, 26) | +0 |
| 32 | 23.33 (5 kHz, 26) | 26.13 (8 kHz, 23, 8 at 0.43) | +12 |
| 34 | 26.13 (8 kHz, 23) | 26.13 (8 kHz, 23) | +0 |
| 36 | 29.58 (8 kHz, 24) | 29.58 (8 kHz, 24) | +0 |
| 38 | 29.58 (8 kHz, 24) | 29.58 (8 kHz, 24) | +0 |
| 40 | 29.58 (8 kHz, 24) | 33.48 (8 kHz, 25, 8 at 0.55) | +13 |

Mean gain over the levels where the rule's constellation decodes anything: +4.0%.

Reading it:

- **The decoder is 1.3 to 7 dB short of the table even with the rule's own constellation, and it depends on the code rate.** Flat path, by the table above: 1.5 to 2.3 dB at code rates of 0.65 to 0.8, 2.1 to 3.0 at 0.5 to 0.65, 2.4 to 3.2 at 0.35 to 0.5 and 3 to 5 below 0.35 (single formats up to 7), with little difference between constellations at the same rate. So the steps just after each change of constellation, where the code rate is lowest, are the ones the table flatters most.
- **A sloping path adds about 1 to 1.5 dB to that** at every code rate (2.8 to 4.4 dB for 2 and 4 bits), and far more for the big constellations: 8 bits a tone is 4.4 to 6.3 dB short on average and 10 bits is 6 dB short or does not decode. One code across unequal tones does not average as well as the table assumes.
- **At the same information rate a bigger constellation costs the decoder more than the table says.** Flat path, one size bigger: the decoder needs 0.8 dB more level than with the rule's choice on average (31 formats; from 0.8 better to 1.5 worse), of which the table accounts for 0.4; two sizes bigger 1.3 dB more, the table 0.6. Through the slope the extra beyond the table is 0.9 dB for one size and 2.3 dB for two.
- **Where the table says a bigger constellation wins by several decibels, it does win, by about 1 dB less.** Full band through the Winchester curve, 4 bits in place of 2: 4 to 9 dB better; 6 in place of 4: 2.5 to 6.5 dB better; 8 in place of 6: 1.3 to 1.7. But the full band is not what a recommender would choose on that path, and in the 5 and 3 kHz bands the gain is 0 to 5 dB at a few steps and nothing at most.
- **Put together as rate against level** (the last tables; only three of the sixteen tops and 9 to 14 of the 32 steps, so coarse): nothing on the flat path, and on the Winchester curve a faster format at about a quarter of the levels, a few percent on average. `shapes.py sizes` puts the measured extra into the arithmetic on every path: the 2-bit size field falls from +4.4 / +7.1 / +8.8 to +2.2 / +4.0 / +5.2 with the flat-path figures (0.4, 0.7 and an assumed 1.0 dB for three sizes) and to +0.8 / +1.5 / +1.9 with the slope's (0.9, 2.3 and an assumed 3.7 dB). One size alone: +2.7 / +4.2 / +5.1 by the table, +1.4 / +2.5 / +3.2 and +0.7 / +1.3 / +1.7. Finer rate steps for the same 2 bits are +3.0 / +4.1 / +4.2.
- 256 points near code rate 0.4 and 1024 near 0.5, the cases asked for: on the flat path they are 2.6 to 3.1 and 2.9 to 3.4 dB short of the table, against 1.8 to 2.4 and 2.3 to 2.8 for the rule's choice at the same rate, so 0.6 to 0.8 dB worse than the rule's. Through the slope, 256 points at 0.43 to 0.49 is 2.9 to 6.7 dB short and 1024 at 0.5 is 3.7 to 8.1 dB short or does not decode; the small figures are the 3 kHz band, where the path hardly slopes.
- **The slowest steps** (1.5 kHz band and full band, rule's constellation only): the one-bit steps 0 to 5 are 2.3 to 4.3 dB short of the table, and the first-contact format (1.5 kHz, step 0) 3.7 dB. The first two-bit steps, 6 to 8, at code rates of 0.21 to 0.27, are 4.5 to 7.1 dB short on the flat path. So the table has step 6 needing less level than step 5, and the decoder has it needing 3.4 dB more (4.5 on the full band) for 13% more rate: by the decoder it is steps 6 to 8 that are poor value, not steps 4 and 5.

## 4. Recommendations

**(i) The constellation rule, a size field, or shapes: none in this release's on-air change.**

| Option | Header bits | By the table, with distortion (choosing / held-out / sloping paths) | What the decoder measurement does to it |
|---|---|---|---|
| Lower the rule's 0.8 to 0.55 | 0 | +2.1 / +4.1 (no sloping figure) | Every step it moves needs about 0.8 dB more on a flat path, which is most of a rate step there; the gain is only on paths that slope inside the band. No. |
| Constellation size field, the rule's to three sizes bigger | 2 | +4.4 / +7.1 / +8.8 | +2.2 / +4.0 / +5.2 with the flat path's measured extra, +0.8 / +1.5 / +1.9 with the slope's. Finer rate steps give +3.0 / +4.1 / +4.2 for the same bits. No. |
| Four step-down shapes | 2 | +4.6 / +7.9 / +10.0 | Not measured: the renderer and payload pass put one constellation on every tone. Two-thirds of the figure is the extra drive a stepped-down format earns. Not this release; keep in #113 with a decoder probe as its first step. |
| Finer rate steps, 125 | 2 | +3.0 / +4.1 / +4.2 | Would not deliver in full under the design's 3% change rule. No. |

What is worth doing instead, with no on-air change: **calibrate the margin arithmetic to the decoder.** The shortfall of the real decoder against the bits table runs from 1.3 dB (code rate 0.76) to 7 dB (0.21) with the rule's own constellations, so one margin is too little for the low-rate steps just after each constellation change and at weak signal, and more than needed at the high-rate ones. `ConstellationThresholdProbe` measures it in minutes a band; a table of it by rate step (and its extra on a sloping estimate) folded into `MarginDb` would make 3 dB mean the same thing for every format. Size of the prize: in the failure curve the 2% point runs from 3.2 dB for the class the decoder handles best to 4.0 to 4.4 dB for the others, so a margin that is right for the worst leaves about 1 dB unused on the best (3 to 16% of rate by level); and the low-rate steps are recommended 1 to 3 dB too early, which costs failures at weak signal rather than rate.

**(ii) The "hit at the start" let-off: narrow it.** On a steady path it changes nothing in four cases of six, and in the other two it roughly doubles the payload loss (4.7 against 2.2%, 7.1 against 3.8%) with no gain in delivered rate (-1.4% and +3.7%, inside the seed scatter of -6 to +6%). The cause is as the review said: a format that loses about one burst in ten passes the "five decoded running" test most of the time. It should stay for real hits. A let-off of at most one failure in fifty bursts of that neighbour (the loop's own target) would keep it for a true one-off and stop it carrying a format that is too ambitious. That variant was not run here; it needs the loss baseline (the hidden-station and impulse cases), seeds 1 to 8, before and after, since a steady path has no real hits to protect.

**(iii) The ladder and the drive steps: leave them.** A five-drive ladder gains +0.5% on average and at most +2.5% (strong signal), because the sixteen tops fill the gaps. The beaten steps move with band and noise shape by the table, and the decoder's shortfall by code rate reorders them: the table has steps 4 and 5 beaten by step 6, while the decoder needs 3.4 dB more for step 6 than for step 5 (1.5 kHz band). The calibration in (i) is the fix for both; with it the recommender would simply pass over a step that needs more level than a faster one.

**The margin.** Nothing spare at 3 dB (the 2% point is 3.2 to 4.4 dB of arithmetic margin), so no lower start and no faster descent; measurement B of the first issue is not worth running.

### What was not done

- No shaped burst was decoded. The probe switch changes the constellation of every tone alike.
- The let-off variant recommended in (ii) was not run, only on and off.
- Three sizes bigger was not measured (two, on the full band on both paths, and on the 5 and 3 kHz bands as far as the run got); its penalty in `shapes.py sizes` is assumed.
- Thresholds are with white noise and the start and header given, 32 bursts a point, to a quarter of a decibel: a figure is good to about half a decibel.
- No FM-click model: the simulator has none. Weak-level figures here are for Gaussian FM-shaped noise.
- The receive-window change of #152 is not in the branch; the 10-bit narrow-band floor in 3.3 is expected to move with it.
- 15 bursts a seed and 1 to 4 seeds a point in the failure curve; fitted points are good to a few tenths of a decibel pooled, less by cell.

## Reproducing

Arithmetic, from `tools/band-edges/`, with numpy:

```
python3 shapes.py check                          # the uniform shape against prize.fit; a shaped format against a slow direct sum
python3 shapes.py compute; python3 shapes.py report            # no distortion (about 3 minutes, then a few more)
SHAPES_CLIP=limit python3 shapes.py compute; SHAPES_CLIP=limit python3 shapes.py report     # with the peak limit's distortion
SHAPES_DRIVE=capped python3 shapes.py compute; SHAPES_DRIVE=capped python3 shapes.py report # the first issue's drive rule
SHAPES_CLIP=limit python3 shapes.py rule         # the constellation rule's 0.8 lowered
SHAPES_CLIP=limit python3 shapes.py sizes        # the size field with the decoder's penalty (SHAPES_SIZE_PENALTY=flat or slope)
SHAPES_CLIP=limit python3 shapes.py drives       # five drives against three
python3 shapes.py ladder | margin | lossmodel | simcheck | tait
python3 benchcount.py                            # the 19 December bench counts
python3 prize.py variants                        # #154's table, for the baseline
```

Simulator, on a build box, after `dotnet build tests/M0LTE.OfdmFm.Tests -c Release` (each class is gated and writes a results file as it goes; a rerun skips what the file holds):

```
T=tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests
SM_CLIP_CEILING=1 $T -class M0LTE.OfdmFm.Tests.ConstellationThresholdProbe                                   # 3.1
SM_MARGIN_LOOP=1 SM_ML_OUT=loop.txt $T -class M0LTE.OfdmFm.Tests.MarginLoopProbe                              # 3.2, as shipped
SM_PROBE_NO_START_HIT=1 SM_MARGIN_LOOP=1 SM_ML_OUT=loop.txt $T -class M0LTE.OfdmFm.Tests.MarginLoopProbe      # 3.2, let-off off
SM_MARGIN_CURVE=1 SM_MC_OUT=curve2.txt SM_MC_SEEDS=1,2,3,4 SM_MC_LEVELS=-8,8,24 SM_MC_MARGINS=0,1,2,3,4,5,6,7,8 SM_MC_WIDTHS=lp8 $T -class M0LTE.OfdmFm.Tests.MarginCurveProbe   # 3.3; again with SM_MC_WIDTHS=wide SM_MC_PATHS=flat
for up in 0 1 2; do SM_PROBE_CONSTELLATION_UP=$up SM_CONSTELLATION_PROBE=1 SM_CT_OUT=thresholds.txt SM_CT_BANDS=0,2,4 $T -class M0LTE.OfdmFm.Tests.ConstellationThresholdProbe; done   # 3.4
```

The raw output of the runs behind this page is in `tools/band-edges/sim/` (`loop.txt`, `curve-first.txt`, `curve2.txt`, `thresholds.txt`, `clip.txt`), and the tables come from `python3 loopsum.py sim/loop.txt`, `python3 margincurve.py sim/curve-first.txt sim/curve2.txt` and `python3 thresholds.py sim/thresholds.txt`. `prize.py`, `summ.py` and the `run*.txt` files are copied unchanged from the band-edges probe branch.
