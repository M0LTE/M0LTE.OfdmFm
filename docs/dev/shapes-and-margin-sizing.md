# Loading shapes and the safety margin: sizing before building (#113, #158)

Status: measurement, 23 December 2026. Nothing here changes the modem. It is arithmetic on the library's own tables, so every rate is an upper bound on a real receiver, and existing run records for the margin. No simulation was run.

## Summary

**Shapes: no header field in this release.** A family of loading shapes that only step the constellation down across the band gains 1 to 4% on average, 2 to 8% on a sloping radio, and a uniform scheme with the same header bits spent on finer rate steps gains the same. That gain is rate granularity, not loading.

**What the "20 to 35 points on a sloping radio" really is.** About 85% of it is reachable with one constellation on every tone, if that constellation may be bigger than today's rule allows and the code correspondingly stronger. One code across all tones already does the averaging that loading by tone would do; what today's formats lack is a big enough constellation on the good tones. Loading by tone itself adds 2 to 4% on top of the best single constellation.

**That larger prize rests on an assumption the arithmetic makes and a receiver may not honour:** that 6 dB of drive is 6 dB of signal to noise for nothing. With the peak limit's distortion counted as the lab measured it, the sloping-radio prize falls from about 25% to about 15%; with the figure the Tait bench showed, to about 9%, and every scheme here is then within 2 points of finer rate steps. So it is a thing to measure in the simulator before anything is built, and it needs no shape: it is a change to which constellation each rate step uses, or a one or two bit "constellation size" field.

**Power shaping does not do as well.** Tilting transmit power across the tones with one constellation gains 0 to 3% at equal total power before any cost. The tilt lab found it costs occupied bandwidth and peak headroom worth more than that. The two agree.

**Margin.** Each decibel of margin costs 6 to 24% of rate at weak signal, 5 to 16% at medium and 3 to 6% at strong. The margin is already steered per link by failures, towards one lost burst in fifty. Under a stated cost model that target is within a few percent of the throughput optimum for any plausible spread, so retargeting it is not worth doing. The possible gain is elsewhere: the margin comes down by 0.01 dB a decoded burst, so it needs 100 clean bursts to shed a decibel and a neighbour is forgotten after ten minutes; in practice it sits near its 3 dB start. Whether 3 dB is too much is not answered by any record that exists: the simulator runs do not separate the climb from steady running, and the one bench record that does shows a working rate failing 2.5% of the time with the next rate up failing 85%, which says the margin there was not excessive. A simulator measurement that would settle it is specified below; it is small.

## Method

`tools/band-edges/shapes.py`, built on `prize.py` from the band-edges probe (the same bits-a-tone table `link-gmi.txt`, rate ladder, drive rule, margin lattice, path models and level classes as #154's table).

- **The design's scheme** (the baseline for every gain here): sixteen tops, four low edges, 32 rate steps, one constellation by the rule, as `docs/dev/on-air-change-158.md` on the design branch. It is `prize.py`'s "16 tops, 4 low edges" column; `shapes.py check` confirms the two agree to rounding on 80 points.
- **A shaped format** is (low edge, top edge, rate step, shape). The rate step gives a base constellation m, a code rate c = bits a tone / m, and a drive, as now. The shape moves the constellation on some tones by whole sizes (1, 2, 4, 6, 8, 10 bits; never under 1 bit). The burst keeps one code rate: it carries c times the sum of the tones' constellation bits, and holds when the bits table, summed over the tones with each tone read from its own constellation's row, reaches that with the margin taken off. The drive is the rate step's own, or less if the shape carries more information bits a tone than the drive rule allows at that drive; never more.
- **Candidates**: 155 shapes. 51 only step down from the rule's constellation: one size down above a knee (seven knees from 500 Hz to 4 kHz), staircases down by a size every half octave, octave or two octaves above each knee, staircases every 500, 1000 or 2000 Hz, one to four steps at fractions of the format's own band, and a step down under 400 or 600 Hz. Each of those again with the whole band one size bigger than the rule, and two sizes bigger; plus three sizes bigger and one size smaller throughout.
- **Choosing a family honestly.** Seven paths are used to choose: flat data port, sharp 300 Hz cut, 500 Hz cut, voice 300 Hz to 3 kHz, brick wall, and synthetic slopes of 3 and 9 dB an octave. Seven are held out: the measured Winchester curve at the transmitter and at the receiver, slopes of 6 and 12 dB an octave, a 6 dB an octave slope that starts at 1.5 kHz, the tilt lab's measured sloping port, and the voice path cut at the receiver. Each with FM-shaped and flat noise. The score is the mean over (path, noise, level class) cells, each cell the mean over its 1 dB level steps of the gain over the design's scheme. A family always contains the uniform shape. Every combination is tried for 2 and 4 members; 8 members are grown from the best 4 by adding the best one at a time and then swapping while any swap helps. The choice is also made the other way round (on the held-out paths) and on all paths at once, to show how much fitting there is.
- **Controls.** The flat path. A uniform scheme with 63, 125 or 249 rate steps on the same geometric ladder (1, 2 or 3 header bits). A uniform scheme with a choice of constellation size (the rule's, or one to three sizes bigger). And bounds with no rate steps at all: one constellation by the rule, the best single constellation, and ideal loading by tone (each tone on whichever constellation carries most), on the design's bands and on any contiguous band.
- **Level classes** as `prize.py`: 1 dB steps of level from -22 to 50 dB (signal to noise on a tone at 1 kHz for a full-band burst at full drive), grouped by what the flat path does with today's formats: weak 0.4 to 3 kbit/s, medium 3 to 15, strong over 15.
- **Header cost**: 10 log10 of the bit ratio from 55 bits. One bit is 0.08 dB of header reach, two 0.16 dB, three 0.23 dB.

### Limits of the model

- It assumes a code that reaches the table's figures at every code rate and constellation, including pairs the modem has never run (a 256-point constellation at code rate 0.4, say).
- It assumes drive is free. The library's margin arithmetic does the same, but the peak limit's distortion is a ceiling on every tone's signal to noise, and a bigger constellation on the strong tones is exactly what meets that ceiling. Two sensitivity cases put a ceiling in: "lab", 22, 33 and 45 dB at 6, 3 and 0 dB of drive (the in-band error `docs/crest-factor.md` measured), and "bench", 14, 24 and 40 dB (14 dB is what a burst at 6 dB of drive read on the Tait pair measured against the burst as built, `docs/adaptation-protocol.md`; the 3 dB figure is a guess 10 dB better). The baseline is recomputed under the same ceiling each time.
- No timing, channel estimation or equaliser loss, all of which bite hardest on big constellations.
- The paths are models. A transmit-side response takes signal only; a receive-side one takes signal and noise alike.

## 1. Shapes

### The families chosen

- steps down only, 2 members (1 header bit, 0.08 dB of header reach): uniform; one size down above 0.67 of the band
- steps down only, 4 members (2 header bits, 0.16 dB of header reach): uniform; one size down above 700 Hz; one size down above 0.67 of the band; one size down above 0.75 of the band
- steps down only, 8 members (3 header bits, 0.23 dB of header reach): uniform; one size down above 700 Hz; one size down above 0.67 of the band; one size down above 0.75 of the band; one size down above 0.50 of the band; one size down above 0.25 of the band; one size down above 0.33 of the band; one size down above 0.20, 0.40, 0.60, 0.80 of the band
- any candidate, 2 members (1 header bit, 0.08 dB of header reach): uniform; two sizes bigger than the rule, then one size down above 0.33, 0.67 of the band
- any candidate, 4 members (2 header bits, 0.16 dB of header reach): uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band
- any candidate, 8 members (3 header bits, 0.23 dB of header reach): uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band; one size bigger than the rule, then one size down above 0.25 of the band; one size bigger than the rule, then down a size at 2800 Hz and every octave above; three sizes bigger than the rule; two sizes bigger than the rule, then one size down above 0.20, 0.40, 0.60, 0.80 of the band

Chosen the other way round, on the held-out paths only:

- steps down only, 2 members: uniform; one size down above 0.67 of the band
- steps down only, 4 members: uniform; one size down above 0.67 of the band; one size down above 0.75 of the band; one size down above 0.33, 0.67 of the band
- steps down only, 8 members: uniform; one size down above 0.67 of the band; one size down above 0.75 of the band; one size down above 0.25, 0.50, 0.75 of the band; one size down above 700 Hz; one size down above 0.50, 0.75 of the band; one size down above 0.50 of the band; one size down above 0.20, 0.40, 0.60, 0.80 of the band
- any candidate, 2 members: uniform; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band
- any candidate, 4 members: uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band
- any candidate, 8 members: uniform; one size bigger than the rule, then one size down above 0.33 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50 of the band; two sizes bigger than the rule, then one size down above 0.25, 0.50, 0.75 of the band; two sizes bigger than the rule, then one size down above 0.33, 0.67 of the band; two sizes bigger than the rule, then one size down above 0.20, 0.40, 0.60, 0.80 of the band; one size bigger than the rule, then one size down above 0.25 of the band; one size bigger than the rule, then down a size at 700 Hz and every two octaves above

### Mean gain over the design's scheme, percent

Choosing paths / held-out paths. The three columns are the three assumptions about the peak limit's distortion; the family is chosen afresh under each.

| Scheme | Header bits | No distortion: choosing / held-out paths | Lab distortion | Bench distortion |
|---|---|---|---|---|
| 2 shapes, steps down only | 1 | +1.2 / +2.2 | +1.5 / +2.2 | +1.7 / +2.7 |
| 4 shapes, steps down only | 2 | +2.1 / +3.4 | +2.3 / +3.4 | +2.8 / +4.6 |
| 8 shapes, steps down only | 3 | +2.6 / +4.4 | +2.9 / +4.4 | +3.5 / +5.7 |
| 2 shapes, any candidate | 1 | +4.4 / +7.6 | +3.3 / +5.1 | +2.0 / +3.2 |
| 4 shapes, any candidate | 2 | +5.9 / +10.2 | +4.7 / +7.3 | +3.3 / +5.2 |
| 8 shapes, any candidate | 3 | +6.8 / +11.2 | +5.5 / +8.5 | +4.0 / +6.1 |
| all 51 step-down candidates at once | n/a | +3.1 / +5.0 | +3.4 / +5.1 | +4.1 / +6.4 |
| all 155 candidates at once | n/a | +7.9 / +12.6 | +6.6 / +9.9 | +5.0 / +7.5 |
| one constellation throughout: the rule's or one size bigger | 1 | +2.8 / +4.5 | +2.3 / +3.5 | +1.8 / +2.6 |
| one constellation throughout: the rule's, one, two or three sizes bigger | 2 | +5.0 / +8.2 | +3.8 / +5.9 | +2.6 / +3.9 |
| finer rate steps, 63, rule's constellation | 1 | +1.7 / +2.2 | +1.8 / +2.2 | +1.6 / +2.3 |
| finer rate steps, 125, rule's constellation | 2 | +3.0 / +4.1 | +3.0 / +4.0 | +2.5 / +3.4 |
| finer rate steps, 249, rule's constellation | 3 | +3.6 / +4.9 | +3.6 / +4.8 | +3.2 / +4.1 |
| 63 rate steps and the rule's or one size bigger | 2 | +4.1 / +6.1 | +3.6 / +5.2 | +2.8 / +4.0 |
| 63 rate steps and the rule's to three sizes bigger | 3 | +6.1 / +9.7 | +4.8 / +7.1 | +3.3 / +4.9 |
| 125 rate steps and the rule's or one size bigger | 3 | +4.7 / +7.0 | +4.3 / +6.1 | +3.5 / +4.8 |
| uniform, no rate steps, constellation by the rule | n/a | +4.7 / +6.1 | +4.8 / +6.0 | +4.3 / +5.2 |
| uniform, no rate steps, best single constellation | n/a | +8.6 / +12.8 | +6.9 / +9.5 | +5.5 / +7.3 |
| ideal loading by tone, no rate steps, design's bands | n/a | +10.3 / +15.4 | +8.4 / +11.8 | +6.8 / +9.2 |
| ideal loading by tone, no rate steps, any band | n/a | +11.1 / +17.2 | +8.9 / +13.1 | +7.2 / +10.2 |

How much the choice was fitted (no distortion): the same family sizes chosen on the choosing paths, on the held-out paths, and on every path, each scored on both sets. The scores move by 0.2 points at most, and the held-out paths score higher than the choosing ones because five of the seven held-out paths slope and two of the seven choosing paths do. The figures are not inflated by fitting; they are a property of the candidates.

| Scheme | Chosen on | Scored on choosing paths | Scored on held-out paths |
|---|---|---|---|
| 2 shapes, steps down only | choosing paths | +1.2 | +2.2 |
| 2 shapes, steps down only | held-out paths (the other way round) | +1.2 | +2.2 |
| 2 shapes, steps down only | every path (fitted to its own test) | +1.2 | +2.2 |
| 4 shapes, steps down only | choosing paths | +2.1 | +3.4 |
| 4 shapes, steps down only | held-out paths (the other way round) | +1.9 | +3.5 |
| 4 shapes, steps down only | every path (fitted to its own test) | +2.1 | +3.4 |
| 8 shapes, steps down only | choosing paths | +2.6 | +4.4 |
| 8 shapes, steps down only | held-out paths (the other way round) | +2.6 | +4.4 |
| 8 shapes, steps down only | every path (fitted to its own test) | +2.6 | +4.4 |
| 2 shapes, any candidate | choosing paths | +4.4 | +7.6 |
| 2 shapes, any candidate | held-out paths (the other way round) | +4.3 | +7.7 |
| 2 shapes, any candidate | every path (fitted to its own test) | +4.3 | +7.7 |
| 4 shapes, any candidate | choosing paths | +5.9 | +10.2 |
| 4 shapes, any candidate | held-out paths (the other way round) | +5.9 | +10.2 |
| 4 shapes, any candidate | every path (fitted to its own test) | +5.9 | +10.2 |
| 8 shapes, any candidate | choosing paths | +6.8 | +11.2 |
| 8 shapes, any candidate | held-out paths (the other way round) | +6.6 | +11.3 |
| 8 shapes, any candidate | every path (fitted to its own test) | +6.8 | +11.3 |

Reading it:

- Shapes that only step down: +1.2 to +2.6 on the choosing paths, +2.2 to +4.4 held out. Finer rate steps with a uniform constellation: +1.7 to +3.6 and +2.2 to +4.9 for the same bits. All 51 step-down candidates at once would give +3.1 and +5.0. So this family's gain is rate granularity.
- Allowing a bigger constellation than the rule is where the rest is: +5.0 and +8.2 for a two-bit constellation size with no shape at all, against +5.9 and +10.2 for the best four shapes.
- Shape proper, over a uniform scheme with the same bits spent on 63 rate steps and a constellation size: 1 to 3 points (table "Shapes against plain options" below).
- With the peak limit's distortion in, the bigger-constellation gain shrinks and, on the bench figure, every option is worth 2 to 6 points and the plain ones do as well as the shaped.

### By path, no distortion: gain over the design's scheme, percent, weak / medium / strong

| Noise | Path | Held out | 4 shapes, down only | 8 shapes, down only | 2 shapes, any | 4 shapes, any | 8 shapes, any | Rule's or one size bigger | Rule's to three sizes bigger | 125 rate steps | 63 steps and one size bigger | Uniform, no steps, best constellation | Loading bound | Loading bound, any band |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| FM | Flat data port | no | +5 / +3 / +3 | +5 / +3 / +4 | +2 / +7 / +4 | +5 / +9 / +7 | +5 / +10 / +7 | +2 / +3 / +2 | +3 / +6 / +4 | +4 / +3 / +4 | +4 / +4 / +4 | +7 / +8 / +7 | +8 / +13 / +9 | +10 / +13 / +9 |
| FM | Sharp 300 Hz cut | no | +2 / +3 / +3 | +3 / +3 / +4 | +1 / +5 / +3 | +2 / +7 / +6 | +3 / +8 / +7 | +2 / +4 / +2 | +2 / +5 / +4 | +2 / +3 / +4 | +3 / +4 / +4 | +4 / +7 / +7 | +5 / +11 / +9 | +7 / +11 / +9 |
| FM | 500 Hz cut | no | +1 / +2 / +3 | +2 / +2 / +4 | +0 / +3 / +3 | +1 / +4 / +6 | +1 / +4 / +6 | +0 / +2 / +2 | +1 / +2 / +4 | +2 / +2 / +4 | +1 / +2 / +4 | +3 / +4 / +6 | +4 / +7 / +8 | +5 / +7 / +8 |
| FM | Voice, 300 Hz to 3 kHz | no | +2 / +2 / +3 | +3 / +2 / +4 | +1 / +6 / +7 | +1 / +8 / +8 | +3 / +8 / +9 | +2 / +4 / +4 | +2 / +6 / +8 | +2 / +3 / +5 | +3 / +4 / +6 | +4 / +8 / +11 | +5 / +11 / +13 | +7 / +12 / +14 |
| FM | Brick wall at 2.6 kHz | no | +1 / +1 / +2 | +1 / +1 / +2 | +0 / +3 / +3 | +1 / +4 / +4 | +2 / +4 / +5 | +2 / +2 / +2 | +2 / +3 / +4 | +2 / +2 / +3 | +3 / +3 / +4 | +4 / +6 / +7 | +4 / +6 / +8 | +5 / +8 / +8 |
| FM | Slope, 3 dB an octave | no | +6 / +2 / +3 | +7 / +2 / +5 | +6 / +16 / +10 | +11 / +18 / +13 | +12 / +19 / +14 | +5 / +9 / +5 | +8 / +15 / +11 | +4 / +3 / +5 | +7 / +9 / +8 | +11 / +19 / +15 | +15 / +25 / +18 | +18 / +26 / +18 |
| FM | Slope, 9 dB an octave | no | +4 / +4 / +4 | +5 / +6 / +6 | +19 / +20 / +15 | +22 / +23 / +19 | +24 / +25 / +20 | +10 / +11 / +6 | +20 / +20 / +15 | +4 / +8 / +6 | +10 / +13 / +9 | +25 / +30 / +22 | +30 / +34 / +25 | +33 / +36 / +26 |
| FM | Sloping radio (Winchester) | yes | +6 / +2 / +4 | +8 / +3 / +6 | +8 / +17 / +11 | +11 / +18 / +16 | +12 / +20 / +17 | +7 / +11 / +6 | +8 / +16 / +13 | +4 / +5 / +5 | +7 / +12 / +8 | +11 / +21 / +19 | +14 / +25 / +21 | +17 / +27 / +23 |
| FM | Slope, 6 dB an octave | yes | +5 / +3 / +4 | +5 / +3 / +7 | +14 / +20 / +15 | +16 / +22 / +20 | +18 / +24 / +21 | +7 / +11 / +9 | +14 / +20 / +16 | +4 / +4 / +8 | +8 / +12 / +11 | +17 / +27 / +23 | +22 / +32 / +26 | +25 / +34 / +26 |
| FM | Slope, 12 dB an octave | yes | +5 / +6 / +5 | +7 / +8 / +6 | +21 / +18 / +12 | +26 / +23 / +17 | +28 / +24 / +17 | +11 / +7 / +4 | +24 / +19 / +12 | +6 / +7 / +4 | +13 / +10 / +6 | +33 / +27 / +19 | +38 / +31 / +22 | +40 / +32 / +23 |
| FM | Slope, 6 dB an octave above 1.5 kHz | yes | +4 / +2 / +4 | +5 / +2 / +6 | +2 / +11 / +12 | +5 / +13 / +16 | +5 / +13 / +17 | +2 / +6 / +7 | +3 / +10 / +14 | +4 / +3 / +6 | +4 / +6 / +10 | +7 / +13 / +18 | +8 / +17 / +21 | +10 / +18 / +21 |
| FM | Tilt lab's measured sloping port | yes | +9 / +2 / +3 | +13 / +2 / +4 | +6 / +14 / +14 | +12 / +14 / +17 | +13 / +15 / +19 | +5 / +7 / +7 | +7 / +12 / +13 | +5 / +3 / +6 | +9 / +7 / +9 | +15 / +15 / +20 | +18 / +19 / +24 | +43 / +21 / +25 |
| FM | Voice, cut at the receiver | yes | +5 / +3 / +3 | +5 / +3 / +4 | +2 / +7 / +3 | +5 / +9 / +7 | +5 / +10 / +8 | +2 / +3 / +2 | +3 / +6 / +5 | +4 / +3 / +5 | +4 / +4 / +5 | +7 / +8 / +8 | +8 / +13 / +11 | +10 / +13 / +11 |
| FM | Winchester curve at the receiver | yes | +5 / +3 / +3 | +5 / +3 / +5 | +2 / +7 / +3 | +5 / +9 / +7 | +5 / +10 / +8 | +2 / +3 / +1 | +3 / +6 / +4 | +4 / +3 / +4 | +4 / +4 / +4 | +7 / +8 / +8 | +8 / +13 / +10 | +10 / +13 / +10 |
| Flat | Flat data port | no | +1 / +2 / +1 | +1 / +2 / +2 | +0 / +0 / +1 | +0 / +1 / +2 | +1 / +2 / +3 | +0 / +0 / +2 | +0 / +1 / +3 | +1 / +3 / +3 | +1 / +2 / +3 | +10 / +4 / +4 | +10 / +4 / +4 | +10 / +4 / +4 |
| Flat | Sharp 300 Hz cut | no | +1 / +2 / +1 | +1 / +2 / +2 | +0 / +1 / +1 | +0 / +1 / +2 | +1 / +2 / +3 | +1 / +1 / +2 | +1 / +1 / +2 | +1 / +2 / +3 | +1 / +2 / +3 | +10 / +3 / +4 | +10 / +3 / +4 | +10 / +3 / +4 |
| Flat | 500 Hz cut | no | +1 / +2 / +1 | +2 / +2 / +1 | +0 / +0 / +1 | +0 / +1 / +2 | +2 / +2 / +2 | +1 / +1 / +1 | +1 / +1 / +2 | +2 / +2 / +2 | +2 / +2 / +3 | +13 / +3 / +3 | +13 / +3 / +3 | +14 / +4 / +3 |
| Flat | Voice, 300 Hz to 3 kHz | no | +0 / +0 / +2 | +0 / +0 / +2 | +0 / +0 / +4 | +0 / +0 / +6 | +0 / +1 / +7 | +0 / +0 / +3 | +0 / +1 / +6 | +1 / +1 / +4 | +1 / +1 / +5 | +3 / +2 / +8 | +3 / +2 / +9 | +4 / +3 / +10 |
| Flat | Brick wall at 2.6 kHz | no | +1 / +1 / +1 | +1 / +1 / +1 | +0 / +0 / +3 | +0 / +1 / +3 | +1 / +2 / +5 | +0 / +2 / +2 | +1 / +2 / +4 | +2 / +2 / +3 | +1 / +2 / +4 | +5 / +4 / +8 | +5 / +4 / +9 | +8 / +5 / +9 |
| Flat | Slope, 3 dB an octave | no | +3 / +2 / +2 | +3 / +3 / +3 | +0 / +1 / +2 | +2 / +2 / +4 | +3 / +3 / +4 | +1 / +1 / +2 | +1 / +1 / +3 | +2 / +1 / +3 | +2 / +2 / +3 | +3 / +3 / +5 | +5 / +5 / +6 | +5 / +5 / +6 |
| Flat | Slope, 9 dB an octave | no | +2 / +2 / +3 | +3 / +2 / +4 | +8 / +16 / +12 | +11 / +17 / +15 | +11 / +17 / +16 | +4 / +8 / +6 | +8 / +14 / +13 | +3 / +2 / +4 | +5 / +8 / +8 | +11 / +18 / +18 | +15 / +23 / +21 | +17 / +24 / +22 |
| Flat | Sloping radio (Winchester) | yes | +2 / +2 / +3 | +3 / +2 / +4 | +1 / +3 / +10 | +2 / +3 / +13 | +3 / +4 / +14 | +1 / +2 / +6 | +1 / +2 / +11 | +3 / +3 / +5 | +3 / +3 / +8 | +4 / +5 / +14 | +6 / +6 / +17 | +6 / +7 / +18 |
| Flat | Slope, 6 dB an octave | yes | +7 / +2 / +3 | +8 / +2 / +4 | +4 / +6 / +6 | +7 / +8 / +9 | +7 / +9 / +9 | +3 / +2 / +3 | +4 / +5 / +6 | +3 / +2 / +4 | +5 / +3 / +6 | +8 / +7 / +10 | +11 / +11 / +13 | +11 / +12 / +13 |
| Flat | Slope, 12 dB an octave | yes | +3 / +3 / +4 | +3 / +4 / +6 | +17 / +22 / +17 | +20 / +23 / +20 | +22 / +26 / +22 | +10 / +11 / +9 | +17 / +21 / +18 | +4 / +4 / +8 | +10 / +12 / +12 | +22 / +28 / +25 | +27 / +34 / +28 | +30 / +35 / +29 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | yes | +0 / +3 / +3 | +0 / +3 / +4 | +0 / +1 / +3 | +0 / +1 / +4 | +1 / +2 / +5 | +1 / +2 / +2 | +1 / +2 / +3 | +1 / +2 / +4 | +1 / +3 / +4 | +3 / +4 / +6 | +3 / +4 / +7 | +3 / +4 / +7 |
| Flat | Tilt lab's measured sloping port | yes | +6 / +4 / +3 | +8 / +5 / +4 | +0 / +1 / +9 | +4 / +5 / +12 | +6 / +5 / +13 | +2 / +1 / +5 | +2 / +3 / +10 | +5 / +3 / +5 | +3 / +4 / +7 | +12 / +5 / +13 | +12 / +7 / +16 | +27 / +8 / +17 |
| Flat | Voice, cut at the receiver | yes | +1 / +2 / +3 | +1 / +2 / +3 | +0 / +0 / +1 | +0 / +1 / +4 | +1 / +2 / +4 | +0 / +0 / +1 | +0 / +1 / +3 | +1 / +2 / +5 | +1 / +2 / +4 | +10 / +3 / +7 | +10 / +3 / +7 | +10 / +3 / +7 |
| Flat | Winchester curve at the receiver | yes | +1 / +2 / +4 | +1 / +2 / +4 | +0 / +0 / +1 | +0 / +1 / +5 | +1 / +2 / +5 | +0 / +0 / +2 | +0 / +1 / +3 | +1 / +3 / +6 | +1 / +2 / +5 | +10 / +4 / +8 | +10 / +4 / +8 | +10 / +4 / +8 |

### The same with the bench figure for the peak limit's distortion

| Noise | Path | Held out | 4 shapes, down only | 8 shapes, down only | 2 shapes, any | 4 shapes, any | 8 shapes, any | Rule's or one size bigger | Rule's to three sizes bigger | 125 rate steps | 63 steps and one size bigger | Uniform, no steps, best constellation | Loading bound | Loading bound, any band |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| FM | Flat data port | no | +4 / +5 / +4 | +4 / +6 / +5 | +2 / +4 / +2 | +3 / +5 / +5 | +4 / +6 / +6 | +2 / +4 / +2 | +3 / +4 / +3 | +3 / +4 / +4 | +3 / +5 / +4 | +6 / +6 / +6 | +7 / +8 / +8 | +8 / +8 / +8 |
| FM | Sharp 300 Hz cut | no | +3 / +5 / +4 | +3 / +5 / +5 | +2 / +3 / +2 | +3 / +4 / +5 | +4 / +5 / +6 | +2 / +3 / +2 | +2 / +3 / +3 | +2 / +3 / +4 | +3 / +3 / +4 | +5 / +5 / +6 | +6 / +7 / +8 | +8 / +7 / +8 |
| FM | 500 Hz cut | no | +1 / +3 / +4 | +1 / +4 / +4 | +0 / +2 / +2 | +1 / +3 / +4 | +2 / +4 / +5 | +1 / +2 / +1 | +1 / +2 / +3 | +2 / +2 / +4 | +2 / +2 / +3 | +3 / +3 / +5 | +4 / +5 / +6 | +5 / +5 / +6 |
| FM | Voice, 300 Hz to 3 kHz | no | +3 / +3 / +3 | +3 / +4 / +4 | +2 / +2 / +3 | +3 / +3 / +4 | +4 / +4 / +5 | +2 / +2 / +2 | +3 / +2 / +4 | +2 / +2 / +4 | +3 / +3 / +4 | +5 / +4 / +5 | +6 / +6 / +7 | +8 / +6 / +7 |
| FM | Brick wall at 2.6 kHz | no | +0 / +2 / +1 | +1 / +2 / +2 | +0 / +1 / +1 | +1 / +1 / +2 | +1 / +2 / +2 | +1 / +1 / +1 | +1 / +1 / +2 | +2 / +2 / +2 | +1 / +2 / +2 | +4 / +3 / +3 | +4 / +3 / +4 | +4 / +4 / +4 |
| FM | Slope, 3 dB an octave | no | +6 / +5 / +5 | +7 / +6 / +6 | +5 / +4 / +4 | +6 / +7 / +7 | +8 / +8 / +7 | +4 / +3 / +2 | +5 / +4 / +4 | +4 / +3 / +4 | +6 / +4 / +4 | +8 / +6 / +7 | +10 / +10 / +10 | +11 / +10 / +10 |
| FM | Slope, 9 dB an octave | no | +11 / +6 / +6 | +13 / +9 / +8 | +9 / +4 / +4 | +12 / +8 / +7 | +14 / +9 / +8 | +7 / +2 / +2 | +9 / +5 / +5 | +5 / +3 / +3 | +9 / +4 / +3 | +15 / +9 / +8 | +19 / +12 / +11 | +22 / +13 / +11 |
| FM | Sloping radio (Winchester) | yes | +5 / +6 / +5 | +6 / +6 / +6 | +3 / +4 / +3 | +5 / +7 / +6 | +6 / +8 / +7 | +3 / +4 / +2 | +4 / +5 / +5 | +3 / +5 / +3 | +5 / +5 / +3 | +6 / +7 / +7 | +8 / +10 / +9 | +10 / +10 / +9 |
| FM | Slope, 6 dB an octave | yes | +10 / +6 / +6 | +11 / +7 / +9 | +7 / +5 / +5 | +9 / +7 / +8 | +10 / +8 / +9 | +7 / +3 / +2 | +8 / +6 / +6 | +5 / +4 / +3 | +9 / +5 / +3 | +11 / +7 / +10 | +14 / +11 / +13 | +15 / +11 / +13 |
| FM | Slope, 12 dB an octave | yes | +11 / +6 / +5 | +15 / +9 / +6 | +9 / +4 / +3 | +13 / +7 / +7 | +17 / +9 / +7 | +7 / +2 / +2 | +12 / +5 / +6 | +6 / +3 / +3 | +11 / +3 / +4 | +20 / +10 / +8 | +24 / +13 / +10 | +26 / +13 / +10 |
| FM | Slope, 6 dB an octave above 1.5 kHz | yes | +4 / +4 / +6 | +4 / +4 / +7 | +2 / +1 / +5 | +3 / +3 / +8 | +5 / +4 / +8 | +2 / +2 / +3 | +2 / +3 / +5 | +3 / +3 / +4 | +3 / +3 / +4 | +6 / +5 / +8 | +7 / +6 / +11 | +8 / +6 / +11 |
| FM | Tilt lab's measured sloping port | yes | +12 / +6 / +5 | +13 / +7 / +6 | +9 / +5 / +3 | +12 / +6 / +6 | +14 / +7 / +7 | +6 / +3 / +2 | +7 / +4 / +4 | +4 / +4 / +3 | +9 / +5 / +3 | +14 / +7 / +6 | +17 / +9 / +9 | +35 / +10 / +9 |
| FM | Voice, cut at the receiver | yes | +4 / +5 / +4 | +4 / +6 / +5 | +2 / +4 / +2 | +3 / +5 / +5 | +4 / +6 / +6 | +2 / +4 / +2 | +3 / +4 / +4 | +3 / +4 / +4 | +3 / +5 / +4 | +6 / +6 / +7 | +7 / +8 / +9 | +8 / +8 / +9 |
| FM | Winchester curve at the receiver | yes | +4 / +5 / +5 | +4 / +6 / +6 | +2 / +4 / +2 | +3 / +5 / +5 | +4 / +6 / +6 | +2 / +4 / +2 | +3 / +4 / +4 | +3 / +4 / +4 | +3 / +5 / +4 | +6 / +6 / +7 | +7 / +8 / +9 | +8 / +8 / +9 |
| Flat | Flat data port | no | +0 / +1 / +2 | +1 / +1 / +2 | +1 / +0 / +1 | +1 / +1 / +2 | +1 / +1 / +3 | +0 / +1 / +2 | +0 / +1 / +3 | +1 / +2 / +4 | +1 / +1 / +3 | +11 / +3 / +5 | +11 / +3 / +5 | +11 / +3 / +5 |
| Flat | Sharp 300 Hz cut | no | +0 / +0 / +2 | +1 / +0 / +2 | +1 / +0 / +1 | +1 / +1 / +2 | +1 / +1 / +3 | +0 / +1 / +2 | +0 / +1 / +3 | +1 / +1 / +3 | +1 / +1 / +3 | +11 / +2 / +4 | +11 / +3 / +4 | +11 / +3 / +4 |
| Flat | 500 Hz cut | no | +0 / +0 / +1 | +1 / +0 / +1 | +1 / +0 / +1 | +1 / +0 / +2 | +2 / +1 / +2 | +0 / +1 / +1 | +0 / +1 / +2 | +3 / +1 / +3 | +1 / +1 / +2 | +13 / +2 / +3 | +13 / +2 / +3 | +14 / +2 / +3 |
| Flat | Voice, 300 Hz to 3 kHz | no | +0 / +1 / +3 | +1 / +1 / +3 | +1 / +1 / +1 | +1 / +1 / +3 | +2 / +1 / +4 | +1 / +1 / +2 | +1 / +1 / +3 | +1 / +1 / +3 | +2 / +1 / +3 | +4 / +3 / +5 | +4 / +3 / +6 | +5 / +3 / +6 |
| Flat | Brick wall at 2.6 kHz | no | +1 / +1 / +1 | +1 / +1 / +1 | +0 / +1 / +1 | +2 / +1 / +1 | +3 / +2 / +2 | +2 / +1 / +1 | +2 / +1 / +2 | +3 / +2 / +2 | +2 / +2 / +2 | +7 / +3 / +3 | +7 / +4 / +4 | +9 / +4 / +4 |
| Flat | Slope, 3 dB an octave | no | +1 / +3 / +3 | +1 / +3 / +3 | +1 / +1 / +1 | +1 / +3 / +3 | +2 / +3 / +4 | +1 / +0 / +2 | +1 / +0 / +2 | +2 / +0 / +3 | +2 / +1 / +3 | +3 / +2 / +5 | +4 / +5 / +6 | +4 / +5 / +6 |
| Flat | Slope, 9 dB an octave | no | +5 / +5 / +5 | +5 / +7 / +7 | +4 / +4 / +4 | +5 / +6 / +7 | +5 / +7 / +8 | +4 / +3 / +2 | +4 / +5 / +5 | +2 / +2 / +4 | +4 / +5 / +4 | +6 / +7 / +7 | +8 / +10 / +11 | +8 / +10 / +11 |
| Flat | Sloping radio (Winchester) | yes | +2 / +3 / +5 | +2 / +4 / +5 | +1 / +1 / +3 | +2 / +3 / +5 | +3 / +4 / +6 | +1 / +3 / +2 | +1 / +3 / +4 | +1 / +3 / +3 | +2 / +3 / +4 | +3 / +5 / +6 | +4 / +6 / +8 | +5 / +6 / +8 |
| Flat | Slope, 6 dB an octave | yes | +7 / +5 / +5 | +7 / +5 / +6 | +5 / +3 / +3 | +5 / +4 / +5 | +7 / +5 / +6 | +3 / +2 / +2 | +5 / +3 / +4 | +3 / +3 / +4 | +5 / +4 / +4 | +7 / +5 / +7 | +10 / +7 / +9 | +10 / +7 / +9 |
| Flat | Slope, 12 dB an octave | yes | +10 / +5 / +6 | +13 / +7 / +8 | +8 / +6 / +5 | +11 / +8 / +8 | +13 / +9 / +8 | +8 / +5 / +2 | +10 / +6 / +5 | +6 / +5 / +3 | +11 / +6 / +3 | +14 / +8 / +9 | +18 / +12 / +12 | +20 / +12 / +12 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | yes | +0 / +3 / +4 | +0 / +3 / +5 | +0 / +1 / +2 | +1 / +3 / +4 | +1 / +3 / +4 | +1 / +1 / +2 | +1 / +2 / +3 | +2 / +2 / +4 | +1 / +2 / +4 | +3 / +4 / +6 | +3 / +5 / +7 | +3 / +5 / +7 |
| Flat | Tilt lab's measured sloping port | yes | +3 / +3 / +4 | +4 / +5 / +5 | +1 / +3 / +3 | +4 / +4 / +5 | +5 / +5 / +6 | +1 / +1 / +2 | +1 / +2 / +4 | +4 / +3 / +3 | +3 / +3 / +4 | +11 / +4 / +6 | +11 / +7 / +8 | +22 / +7 / +8 |
| Flat | Voice, cut at the receiver | yes | +0 / +1 / +3 | +1 / +1 / +4 | +1 / +0 / +0 | +1 / +0 / +3 | +1 / +1 / +4 | +0 / +1 / +2 | +0 / +1 / +4 | +1 / +2 / +5 | +1 / +1 / +4 | +11 / +3 / +7 | +11 / +3 / +7 | +11 / +3 / +7 |
| Flat | Winchester curve at the receiver | yes | +0 / +1 / +3 | +1 / +1 / +4 | +1 / +0 / +1 | +1 / +1 / +4 | +1 / +1 / +5 | +0 / +1 / +1 | +0 / +1 / +2 | +1 / +2 / +6 | +1 / +2 / +5 | +11 / +3 / +8 | +11 / +3 / +8 | +11 / +3 / +8 |

### Share of the loading bound's gain each scheme captures

| Noise | Path | Bound's gain | 4 shapes, down only | 4 shapes, any | 8 shapes, any | Rule's or one size bigger | 125 rate steps, uniform | 63 steps and one size bigger | Uniform, no steps, rule's constellation | Uniform, no steps, best constellation |
|---|---|---|---|---|---|---|---|---|---|---|
| FM | Flat data port | +10 | 32 | 69 | 75 | 23 | 36 | 41 | 51 | 74 |
| FM | Sharp 300 Hz cut | +9 | 30 | 63 | 73 | 28 | 38 | 45 | 55 | 75 |
| FM | 500 Hz cut | +7 | 34 | 62 | 69 | 26 | 44 | 47 | 59 | 74 |
| FM | Voice, 300 Hz to 3 kHz | +11 | 24 | 61 | 71 | 31 | 34 | 45 | 53 | 83 |
| FM | Brick wall at 2.6 kHz | +7 | 17 | 47 | 62 | 28 | 41 | 51 | 63 | 90 |
| FM | Slope, 3 dB an octave | +19 | 18 | 72 | 77 | 32 | 23 | 41 | 31 | 80 |
| FM | Slope, 9 dB an octave | +28 | 14 | 73 | 78 | 28 | 21 | 36 | 30 | 87 |
| FM | Sloping radio (Winchester) | +21 | 19 | 74 | 79 | 35 | 23 | 43 | 37 | 85 |
| FM | Slope, 6 dB an octave | +27 | 14 | 73 | 78 | 34 | 23 | 41 | 32 | 85 |
| FM | Slope, 12 dB an octave | +28 | 18 | 73 | 77 | 23 | 20 | 30 | 27 | 88 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +17 | 21 | 73 | 80 | 34 | 30 | 47 | 44 | 84 |
| FM | Tilt lab's measured sloping port | +21 | 18 | 73 | 78 | 31 | 24 | 40 | 32 | 83 |
| FM | Voice, cut at the receiver | +11 | 33 | 66 | 73 | 22 | 38 | 41 | 52 | 75 |
| FM | Winchester curve at the receiver | +11 | 34 | 68 | 73 | 20 | 38 | 40 | 53 | 75 |
| Flat | Flat data port | +5 | 28 | 38 | 50 | 25 | 58 | 54 | 87 | 100 |
| Flat | Sharp 300 Hz cut | +5 | 29 | 38 | 49 | 26 | 57 | 54 | 87 | 100 |
| Flat | 500 Hz cut | +5 | 27 | 31 | 43 | 24 | 52 | 49 | 86 | 100 |
| Flat | Voice, 300 Hz to 3 kHz | +8 | 22 | 55 | 64 | 34 | 43 | 53 | 64 | 90 |
| Flat | Brick wall at 2.6 kHz | +8 | 14 | 29 | 50 | 25 | 33 | 41 | 51 | 90 |
| Flat | Slope, 3 dB an octave | +6 | 39 | 55 | 66 | 27 | 49 | 51 | 73 | 76 |
| Flat | Slope, 9 dB an octave | +21 | 13 | 70 | 76 | 30 | 19 | 38 | 28 | 80 |
| Flat | Sloping radio (Winchester) | +14 | 20 | 71 | 77 | 33 | 33 | 48 | 46 | 83 |
| Flat | Slope, 6 dB an octave | +12 | 28 | 68 | 73 | 26 | 31 | 42 | 44 | 74 |
| Flat | Slope, 12 dB an octave | +29 | 12 | 72 | 77 | 32 | 22 | 40 | 31 | 86 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | +6 | 38 | 53 | 67 | 30 | 56 | 57 | 77 | 83 |
| Flat | Tilt lab's measured sloping port | +14 | 24 | 70 | 77 | 31 | 32 | 44 | 47 | 83 |
| Flat | Voice, cut at the receiver | +7 | 33 | 41 | 49 | 17 | 57 | 45 | 87 | 95 |
| Flat | Winchester curve at the receiver | +8 | 42 | 45 | 54 | 15 | 64 | 53 | 91 | 99 |

### What a uniform constellation with one code already recovers by averaging

The first column is a modem with no averaging: every tone must carry the code rate by itself, so the worst tone in the band sets the rate. The second and third are one constellation on every tone with one code across them, as the modem does, with no rate steps. All as a share of ideal loading by tone.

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

One code across the tones takes a sloping path from about half of what loading could carry to 80 to 93% with the rule's constellation and 96 to 98% with the best single constellation. That is why the loading bound is small on most paths: the bound over the design's scheme is mostly rate steps (flat and filtered paths) and the constellation rule (sloping paths), and only 2 to 4% is loading.

### Shapes against the same header bits spent on plain options

| Noise | Path | 4 shapes (any) over 125 rate steps | 4 shapes (any) over 63 steps and one size bigger | 8 shapes (any) over 63 steps and three sizes bigger |
|---|---|---|---|---|
| FM | Flat data port | +0 / +6 / +3 | +1 / +5 / +2 | +1 / +2 / +1 |
| FM | Sharp 300 Hz cut | -1 / +4 / +2 | -1 / +3 / +2 | -0 / +2 / +1 |
| FM | 500 Hz cut | -1 / +3 / +1 | -0 / +2 / +1 | -0 / +1 / +1 |
| FM | Voice, 300 Hz to 3 kHz | -1 / +5 / +3 | -1 / +3 / +2 | -0 / +1 / +0 |
| FM | Brick wall at 2.6 kHz | -2 / +2 / +1 | -2 / +1 / -0 | -1 / +0 / -1 |
| FM | Slope, 3 dB an octave | +7 / +14 / +7 | +4 / +8 / +5 | +3 / +2 / +2 |
| FM | Slope, 9 dB an octave | +17 / +15 / +12 | +11 / +9 / +9 | +2 / +2 / +2 |
| FM | Sloping radio (Winchester) | +7 / +13 / +10 | +4 / +5 / +7 | +2 / +2 / +1 |
| FM | Slope, 6 dB an octave | +12 / +17 / +11 | +8 / +9 / +7 | +2 / +2 / +2 |
| FM | Slope, 12 dB an octave | +19 / +15 / +12 | +12 / +12 / +10 | +2 / +2 / +1 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +0 / +9 / +9 | +1 / +6 / +5 | +1 / +2 / +1 |
| FM | Tilt lab's measured sloping port | +7 / +11 / +10 | +3 / +7 / +7 | +4 / +2 / +2 |
| FM | Voice, cut at the receiver | +0 / +6 / +2 | +1 / +5 / +2 | +1 / +2 / +1 |
| FM | Winchester curve at the receiver | +0 / +6 / +2 | +1 / +5 / +3 | +1 / +2 / +1 |
| Flat | Flat data port | -1 / -1 / -1 | -1 / -1 / -1 | +0 / -1 / -1 |
| Flat | Sharp 300 Hz cut | -1 / -1 / -1 | -1 / -1 / -1 | +0 / -0 / -1 |
| Flat | 500 Hz cut | -2 / -1 / -1 | -1 / -1 / -1 | +0 / -0 / -0 |
| Flat | Voice, 300 Hz to 3 kHz | -1 / -1 / +1 | -1 / -0 / +0 | -0 / -0 / -0 |
| Flat | Brick wall at 2.6 kHz | -1 / -1 / +0 | -1 / -2 / -1 | -0 / -0 / -1 |
| Flat | Slope, 3 dB an octave | +0 / +1 / +0 | +0 / -0 / +0 | +1 / +0 / +0 |
| Flat | Slope, 9 dB an octave | +7 / +14 / +10 | +6 / +8 / +6 | +2 / +2 / +2 |
| Flat | Sloping radio (Winchester) | -1 / +0 / +7 | -1 / +0 / +4 | -0 / +0 / +1 |
| Flat | Slope, 6 dB an octave | +4 / +6 / +4 | +2 / +5 / +3 | +2 / +3 / +1 |
| Flat | Slope, 12 dB an octave | +16 / +19 / +12 | +10 / +10 / +8 | +3 / +2 / +2 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | -1 / -1 / +0 | -1 / -2 / +0 | -0 / -0 / +0 |
| Flat | Tilt lab's measured sloping port | -1 / +2 / +7 | +0 / +1 / +4 | +3 / +1 / +1 |
| Flat | Voice, cut at the receiver | -1 / -1 / -1 | -1 / -1 / -0 | +0 / -1 / -1 |
| Flat | Winchester curve at the receiver | -1 / -1 / -2 | -1 / -1 / -1 | +0 / -1 / -0 |

### No header bits at all: the constellation rule's 0.8 lowered

The rule picks the smallest constellation whose code rate is no more than 0.8. Lowering that brings the bigger constellation in sooner, on the same 32 steps and the same format number.

| Noise | Path | 0.75 | 0.7 | 0.65 | 0.6 | 0.55 | 0.5 |
|---|---|---|---|---|---|---|---|
| FM | Flat data port | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +1 | +1 / +0 / +1 | +2 / +2 / +2 | +2 / +3 / +2 |
| FM | Sharp 300 Hz cut | +0 / +0 / +0 | +0 / +0 / +1 | +0 / +0 / +2 | +0 / +0 / +2 | +0 / +2 / +2 | +0 / +3 / +2 |
| FM | 500 Hz cut | +0 / +0 / +0 | +0 / +0 / +1 | +0 / +0 / +1 | +0 / +0 / +1 | +0 / +1 / +1 | -0 / +1 / +1 |
| FM | Voice, 300 Hz to 3 kHz | +0 / +0 / +0 | +0 / +0 / +2 | +0 / +0 / +3 | +0 / +0 / +3 | +0 / +4 / +4 | +0 / +4 / +4 |
| FM | Brick wall at 2.6 kHz | +0 / +0 / +0 | +0 / -0 / +1 | +0 / -0 / +1 | +0 / -0 / +1 | +0 / +1 / +2 | -0 / +2 / +2 |
| FM | Slope, 3 dB an octave | +0 / +0 / +0 | +2 / +0 / +3 | +2 / +1 / +4 | +3 / +1 / +4 | +4 / +10 / +7 | +6 / +11 / +7 |
| FM | Slope, 9 dB an octave | +1 / +0 / +0 | +3 / +7 / +5 | +4 / +11 / +6 | +4 / +11 / +7 | +9 / +15 / +12 | +12 / +16 / +12 |
| FM | Sloping radio (Winchester) | +0 / +0 / +0 | +1 / +3 / +4 | +1 / +5 / +5 | +2 / +5 / +5 | +4 / +10 / +10 | +5 / +10 / +10 |
| FM | Slope, 6 dB an octave | +0 / +0 / +1 | +2 / +5 / +8 | +2 / +6 / +9 | +2 / +6 / +9 | +6 / +13 / +13 | +10 / +13 / +13 |
| FM | Slope, 12 dB an octave | +2 / +0 / +0 | +4 / +7 / +4 | +7 / +10 / +4 | +7 / +10 / +4 | +14 / +15 / +10 | +16 / +15 / +10 |
| FM | Slope, 6 dB an octave above 1.5 kHz | +0 / +0 / +0 | +1 / +0 / +5 | +1 / +0 / +6 | +1 / +0 / +7 | +2 / +7 / +9 | +2 / +7 / +10 |
| FM | Tilt lab's measured sloping port | +0 / +0 / +0 | +2 / +0 / +5 | +2 / +1 / +6 | +3 / +1 / +6 | +4 / +7 / +10 | +4 / +8 / +10 |
| FM | Voice, cut at the receiver | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +2 | +1 / +0 / +2 | +2 / +2 / +2 | +2 / +3 / +2 |
| FM | Winchester curve at the receiver | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +1 | +1 / +0 / +1 | +2 / +2 / +2 | +2 / +3 / +2 |
| Flat | Flat data port | +0 / +0 / +0 | +0 / +1 / +0 | +0 / +1 / -0 | +0 / -1 / -0 | +0 / -1 / -1 | +0 / -1 / -1 |
| Flat | Sharp 300 Hz cut | +0 / +0 / +0 | +0 / +1 / -0 | +0 / +1 / -0 | +0 / -0 / -0 | +0 / -0 / -1 | +0 / -0 / -1 |
| Flat | 500 Hz cut | +0 / +0 / +0 | +0 / +1 / -0 | +0 / +1 / -0 | +0 / +0 / -0 | +0 / +0 / -1 | +0 / +0 / -1 |
| Flat | Voice, 300 Hz to 3 kHz | +0 / +0 / +0 | +0 / +0 / +2 | +0 / +0 / +2 | +0 / +0 / +2 | +0 / -1 / +2 | -0 / -2 / +2 |
| Flat | Brick wall at 2.6 kHz | +0 / +0 / +0 | +0 / +1 / +1 | +0 / +1 / +1 | +0 / +1 / +1 | +0 / -0 / +2 | -0 / -1 / +2 |
| Flat | Slope, 3 dB an octave | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +1 / +0 | +0 / +1 / +0 | +0 / +1 / -0 |
| Flat | Slope, 9 dB an octave | +0 / +0 / +0 | +0 / +0 / +2 | +0 / +0 / +3 | +0 / +0 / +3 | +2 / +8 / +8 | +4 / +9 / +9 |
| Flat | Sloping radio (Winchester) | +0 / +0 / +0 | +1 / +0 / +3 | +1 / +0 / +4 | +1 / +0 / +4 | +1 / +0 / +7 | -0 / -1 / +7 |
| Flat | Slope, 6 dB an octave | +0 / +0 / +0 | +1 / +0 / +1 | +1 / +0 / +1 | +2 / +0 / +1 | +2 / +2 / +3 | +2 / +3 / +4 |
| Flat | Slope, 12 dB an octave | +0 / +1 / +0 | +0 / +3 / +8 | +0 / +7 / +9 | +0 / +7 / +9 | +8 / +13 / +14 | +13 / +14 / +14 |
| Flat | Slope, 6 dB an octave above 1.5 kHz | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +0 | +0 / +0 / +0 | -1 / -0 / +0 | -1 / -0 / +0 |
| Flat | Tilt lab's measured sloping port | +0 / +0 / +0 | +0 / +1 / +3 | +0 / +1 / +4 | +0 / +2 / +4 | +0 / +2 / +6 | +0 / +2 / +6 |
| Flat | Voice, cut at the receiver | +0 / +0 / -0 | +0 / +1 / -0 | +0 / +1 / -1 | +0 / -0 / -1 | +0 / -0 / -1 | +0 / -0 / -1 |
| Flat | Winchester curve at the receiver | +0 / +0 / +0 | +0 / +1 / -0 | +0 / +1 / -0 | +0 / -0 / -1 | +0 / -0 / -1 | +0 / -0 / -2 |

Mean over cells, choosing paths then held-out paths: 0.75: +0.1, +0.1; 0.7: +0.9, +1.8; 0.65: +1.1, +2.3; 0.6: +1.1, +2.5; 0.55: +2.5, +4.8; 0.5: +2.7, +5.2

With the lab figure for the peak limit's distortion: Mean over cells, choosing paths then held-out paths: 0.75: +0.1, +0.2; 0.7: +0.7, +1.7; 0.65: +0.9, +2.1; 0.6: +0.9, +2.3; 0.55: +1.4, +3.3; 0.5: +1.4, +3.4

With the bench figure: Mean over cells, choosing paths then held-out paths: 0.75: +0.2, +0.4; 0.7: +0.6, +1.1; 0.65: +0.7, +1.4; 0.6: +0.9, +1.8; 0.55: +0.8, +1.8; 0.5: +0.5, +1.5

It helps sloping paths with FM-shaped noise, costs a point or two on flat-noise paths at 0.55 and under, and its size depends on the same drive assumption. A second observation from the same table of thresholds (`shapes.py margin`, last line): on a flat path the level at which each rate step first holds is not monotonic. Step 6 (the first two-bit step) holds 2.0 dB below step 5, and step 17 (the first four-bit step) 1.8 dB below step 16, so by the arithmetic steps 4, 5, 15 and 16 are never the best choice on such a path; and the steps where the drive falls (21 and 26) are 4 to 5 dB apart where their neighbours are 1 to 2.

### Power shaping across the tones

One constellation, transmit power tilted upward by so many dB an octave across the band in use, total power kept, no cost charged for peaks or occupied bandwidth.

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

The best of six tilts gains 0 to 3%, and only on paths that slope. `docs/tilt.md` measured the same thing in the receiver: half the inverse of the slope bought one or two rate steps in some bands at full drive on 5 to 11 dB slopes, and cost 0.35 to 5.2 kHz of occupied bandwidth, which under the cap is 0.5 to 5.5 dB of drive and more than the gain. The arithmetic agrees there is little to win before that cost, and the reason is the same averaging: with one code across the tones, moving power from good tones to bad ones gains only where the good tones were saturated. Moving bits (a bigger constellation) uses that saturation without changing the spectrum; moving power changes the spectrum and the peaks. Power shaping is not a cheaper substitute.

### The Tait bench profile in #113

#113 quotes a rough sum of 43 kbit/s for loading by tone against 30 for one constellation, from a bench profile of about 32 dB at 1.5 kHz falling to about 20 dB at 7.5 kHz. Taking that profile as level to 1.5 kHz and straight in log frequency above it:

- margin 3 dB: design's scheme 48.5 kbit/s; best single candidate shape 52.2 (one size down above 0.75 of the band); uniform with no rate steps 52.0; ideal loading by tone 52.7
- margin 0 dB: design's scheme 54.9 kbit/s; best single candidate shape 59.1 (one size down above 0.75 of the band); uniform with no rate steps 59.5; ideal loading by tone 59.8

On this arithmetic loading by tone is worth 9% over the design's scheme on that profile, and one constellation with no rate steps is within 1.5% of it. The 43 against 30 is not reproduced.

### Recommendation

No shape field in this release. Reasons, in order:

1. Step-down shapes do not beat the same bits spent on finer rate steps, on any path set, with or without distortion.
2. The part of the prize that is real loading is 2 to 4%.
3. The larger part (a bigger constellation with a stronger code on sloping paths) needs no shape, and its size is uncertain by a factor of three until the peak limit's distortion at 6 and 3 dB of drive is in the sum.

Worth a small simulator measurement before the format table is frozen, because it costs no header bits or one: a ladder on the tilt lab's sloping cases and the flat control (seeds 1 to 8, one burst a format, as `TiltLabTests` does), comparing the rule's constellation against one and two sizes bigger at the same information rate, at 6, 3 and 0 dB of drive. If the bigger constellation holds a rate the rule's does not on the sloping cases and loses nothing on the flat one, change the rule (or add a one-bit size field); if the peak limit caps it, close #113's stage 1.

## 2. The safety margin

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

The level at which each rate step first holds, flat path, FM-shaped noise, full band, 3 dB margin, with the gap to the step before:

0: -3.9, 1: -2.9 (+1.0), 2: -1.8 (+1.0), 3: -0.7 (+1.1), 4: 0.4 (+1.1), 5: 1.6 (+1.2), 6: -0.4 (+-2.0), 7: 0.6 (+1.0), 8: 1.7 (+1.1), 9: 2.8 (+1.1), 10: 3.9 (+1.1), 11: 5.1 (+1.2), 12: 6.3 (+1.2), 13: 7.7 (+1.3), 14: 9.1 (+1.4), 15: 10.6 (+1.5), 16: 12.3 (+1.7), 17: 10.5 (+-1.8), 18: 11.8 (+1.3), 19: 13.3 (+1.4), 20: 14.8 (+1.6), 21: 19.6 (+4.8), 22: 21.6 (+2.1), 23: 21.6 (+-0.1), 24: 23.5 (+1.9), 25: 25.7 (+2.2), 26: 29.9 (+4.2), 27: 32.3 (+2.5), 28: 34.4 (+2.0), 29: 37.3 (+2.9), 30: 40.7 (+3.5), 31: 45.7 (+4.9)

At strong signal a rate step is 2 to 5 dB, so on the 32-step ladder of one band a decibel of margin often changes nothing; the design's sixteen tops make the rates fine enough that it does.

### How the margin is steered now

`LinkAdaptation.cs`: per neighbour, start 3 dB, down 0.01 dB for each decoded burst (to 0), up 0.5 dB for each failure held against the path at a format no faster than the recommendation (to 12). That is the outer loop cellular systems use, and it settles where one burst in 51 fails. The recommendation is made with that plus a flutter term (how far the mean quality moves between decoded bursts). After a failure the rate is also capped one step down until two bursts decode, and a rate that has not worked is held back.

So the margin is already per link. Two things limit what the loop can do: it needs 100 decoded bursts to come down 1 dB, and a neighbour not heard for ten minutes starts again at 3 dB.

### How often bursts fail at the recommended format on a steady path

From existing records only.

| Source | Path | Count | What is mixed in |
|---|---|---|---|
| Tait pair, about -78 dBm, five runs (`docs/adaptation-protocol.md`, "What the bench has shown") | steady, strong | 2 failed of 511; margin fell from 3 dB to 1.7 and 2.2 dB over 130 bursts | The top rate step but one was in use and the top one never recommended: the ladder, not the margin, set the rate. |
| The same pair, turned down (same section) | steady at each level | -108 dBm: 0 of 44; -118 dBm: 2 of 55; -120 dBm: 25 of 71, 20 of them the stations keying together; -124 dBm: 4 of 35 | From cold each time, so the climb is in the count. |
| Tait pair, weaker direction, 19 December 2026, twelve legs (`tools/band-edges/benchcount.py` on the test vector) | steady | At the working rate (8.66 and 8.77 kbit/s): 10 failed of 405, 2.5%. One step faster (9.8 and 10 kbit/s) after settling: 22 failed of 26. Slower rates: 0 of 188. | Failures are not classified in the record. The first burst of every leg failed at 14 to 20 kbit/s (12 bursts). |
| Simulator, flat path, 39 bursts from cold, seeds 1 to 8 (`run1.txt` to `run7.txt`, `summ.py`) | steady | Lost of 312 by level: -12 dB 53; -10 dB 15; -8 dB 17; -4 dB 18; 0 dB 7 and 21; 2 dB 13; 5 dB 26 and 27; 8 dB 32; 12 dB 10; 16 dB 0; 20 dB 21; 35 dB 2 | The climb from cold is in every count and the lines do not give burst order, so steady losses cannot be separated. In 12 of the 14 rows some seed was still changing rate in its last 20 bursts. |
| Simulator, two stations, loss baseline after classification (`docs/channel-sharing-baseline-by-seed-after-classification.md`) | steady path with flutter, impulses or a step switched off | 99 of 1237 bursts lost as "weak" | Climb and collisions mixed in. |

The simulator's settled rate is the arithmetic's choice at 3 dB at 8 of the 12 working levels, a little under it at three (-12, -10 and 2 dB) and over it at one (12 dB, where it took the 2 dB choice); `shapes.py simcheck` beside `summ.py`.

What can honestly be said: on a real steady link the working rate lost 2.5%, close to the one in fifty the loop aims for, and the next rate (12% faster) lost 85%. The transition from working to failing is therefore steep, at most one rate step wide. Nothing recorded shows the margin's value on that run. The strong-signal bench lost 0.4% with the margin still above 1.7 dB, but the ladder's top was the limit there. No existing record measures the loss rate against the margin on a steady path.

### What loss rate would a throughput-optimal margin accept

The cost model, with its assumptions:

- Rate falls by a fraction g for each decibel of margin (the table above: about 4% strong, 9% medium, 15% weak with FM-shaped noise, 23% weak with flat noise).
- A burst fails with probability Q((M - M50) / s): what a burst gets differs from what the estimate promised by a normal spread of s dB, and M50 is the margin at which half fail. The bench record bounds s: 2.5% to 85% failing in one 12% rate step, which is 1 to 2 dB at the costs above, is a span of three standard deviations, so s is no more than about 0.7 dB there. 0.3 and 1.5 dB are shown as well.
- A lost burst costs its own time on air, and some more: the report that follows it at once and the turn (the modem reports a failure fast, and a link layer such as AX.25 then sends the same frames again in the next burst, so nothing waits for a link-layer timer), plus the bursts sent slower while the cap and the raised margin recover. "Extra" is that further cost in burst times: 0.5 for the report alone, 2 with the cap and margin recovery.
- Goodput = rate x (1 - p) / (1 + p x extra). No account of delay, of a window that stalls, or of frames lost twice.

| Rate lost per dB of margin | Spread, dB | Extra cost of a loss, bursts | Best loss rate | Margin over the 50% point, dB | Goodput against a 2% loss rate | Against 3 dB over the 50% point |
|---|---|---|---|---|---|---|
| 4% | 0.3 | 0.5 | 0.3% | 0.84 | +1.8% | +8.6% |
| 4% | 0.3 | 2.0 | 0.1% | 0.91 | +4.5% | +8.3% |
| 4% | 0.7 | 0.5 | 0.7% | 1.73 | +0.8% | +4.2% |
| 4% | 0.7 | 2.0 | 0.3% | 1.92 | +3.1% | +3.5% |
| 4% | 1.5 | 0.5 | 1.6% | 3.22 | +0.1% | +0.2% |
| 4% | 1.5 | 2.0 | 0.7% | 3.66 | +1.4% | +1.9% |
| 9% | 0.3 | 0.5 | 0.7% | 0.74 | +0.9% | +21.3% |
| 9% | 0.3 | 2.0 | 0.3% | 0.82 | +3.2% | +20.5% |
| 9% | 0.7 | 0.5 | 1.7% | 1.49 | +0.0% | +11.7% |
| 9% | 0.7 | 2.0 | 0.8% | 1.69 | +1.3% | +9.9% |
| 9% | 1.5 | 0.5 | 4.1% | 2.60 | +1.1% | +0.7% |
| 9% | 1.5 | 2.0 | 1.9% | 3.12 | +0.0% | +0.1% |
| 15% | 0.3 | 0.5 | 1.1% | 0.68 | +0.3% | +39.2% |
| 15% | 0.3 | 2.0 | 0.5% | 0.77 | +2.1% | +37.6% |
| 15% | 0.7 | 0.5 | 3.1% | 1.31 | +0.3% | +23.0% |
| 15% | 0.7 | 2.0 | 1.4% | 1.54 | +0.3% | +19.4% |
| 15% | 1.5 | 0.5 | 7.6% | 2.14 | +5.5% | +4.7% |
| 15% | 1.5 | 2.0 | 3.5% | 2.71 | +1.1% | +0.7% |
| 23% | 0.3 | 0.5 | 1.9% | 0.62 | +0.0% | +67.9% |
| 23% | 0.3 | 2.0 | 0.9% | 0.71 | +1.1% | +64.9% |
| 23% | 0.7 | 0.5 | 5.1% | 1.14 | +2.0% | +41.8% |
| 23% | 0.7 | 2.0 | 2.3% | 1.39 | +0.1% | +35.1% |
| 23% | 1.5 | 0.5 | 13.1% | 1.68 | +15.9% | +14.3% |
| 23% | 1.5 | 2.0 | 6.1% | 2.31 | +5.8% | +4.7% |

The best loss rate runs from under 1% (strong signal, steep transition, costly losses) to 13% (weak signal, flat noise, wide spread, cheap losses). Against the present 2% target the gain from retargeting is 0 to 6% in every row but one (weak signal, flat noise, the widest spread and cheap losses). One burst in fifty is a sound single target, and a target that varies with level is not worth a mechanism.

The last column is the other question: what if the margin in use sits 3 dB above the 50% point when the spread is small. Then, for a spread of 0.7 dB or less, the loss is 4 to 68%, largest at weak signal and with the steepest transition. Whether that is the case depends on where the 50% point lies against the table's zero, which no record measures.

### Is there a gain from steering the margin per link, and how would it be confirmed

The steering exists. The plausible gain is from getting to the right margin sooner on a clean link, and it is bounded by (3 dB less the margin the loop would settle at) times the cost of a decibel: nothing if the loop settles near 3 dB, 8 to 35% at weak and medium signal if it settles near 1.5 dB (1.5 dB at 5 to 24% a decibel). The bench hints both ways (2.5% lost at the working rate on the weak direction, with no sign of excess; 0.4% on the strong link with the margin still falling), so it is a per-link quantity and worth measuring. Two measurements, both small, both needing only probe switches on the two constants and no change to the modem:

**A. The failure curve (settles whether 3 dB is too much).** One burst at a time at a fixed format (the single-burst bench on the probe branch), no adaptation. Paths: flat with an 8 kHz receive low-pass, the brick-wall curve at the transmitter, the Winchester curve at the transmitter. Levels -8, 0, 8, 16 and 28 dB. At each, the formats whose arithmetic margin is nearest -1, 0, 1, 2, 3 and 4 dB on the true response. Seeds 1 to 8, 25 bursts a seed: 200 bursts a point, 90 points, 18,000 single bursts. It gives the loss rate against the arithmetic margin, so M50, the spread, and through the cost model the best margin for each level class. About the size of two of the probe's runs (each `run*.txt` here is 160 to 320 two-station runs of 39 bursts); an hour or two on one build box.

**B. The loop (only if A shows more than 1 dB to spare).** The two-station probe, 200 bursts instead of 39 so the loop has time to move, the same three paths at -8, 0, 8, 16 and 28 dB, seeds 1 to 8, comparing: the loop as it is; a start at the margin A recommends; and a faster descent (0.05 dB a decoded burst until the first failure held against the path, then 0.01, which keeps the one-in-fifty balance once it has found the edge). Compared on delivered bytes per second of air time and bursts lost, before and after, per seed. 360 runs of 200 bursts, about six of the probe's runs. The adaptation checks in the lane rules apply: a fresh record, after the ten-minute forget, after a restart, and an estimate built only from a first-contact burst.

Not recommended without A: lowering the 3 dB start on the present evidence. The one steady real-radio record that separates the working rate shows it failing at about the target rate already.

## Reproducing

From `tools/band-edges/`, with numpy:

```
python3 shapes.py check                         # the uniform shape against prize.fit; a shaped format against a slow direct sum
python3 shapes.py compute                       # about 3 minutes on 4 processes; writes shapes-cache.npz
python3 shapes.py report                        # the family, mean, by-path, share, averaging, versus and power tables
SHAPES_CLIP=lab python3 shapes.py compute       # then report: the lab distortion columns
SHAPES_CLIP=bench python3 shapes.py compute     # then report: the bench distortion columns and the second by-path table
python3 shapes.py rule                          # the constellation rule table (also with SHAPES_CLIP=lab and bench)
python3 shapes.py margin                        # the margin table and the rate-step thresholds
python3 shapes.py lossmodel                     # the throughput-optimal loss rate table
python3 shapes.py simcheck                      # the arithmetic's choice at the simulator runs' levels
python3 shapes.py tait                          # the #113 bench profile
python3 benchcount.py                           # the 19 December bench counts
python3 summ.py run6.txt                        # the simulator loss counts, one run file at a time
python3 prize.py variants                       # #154's table, for the baseline
```

`report` tries every family of four from 155 candidates and takes a few minutes. `prize.py`, `summ.py` and the `run*.txt` files are copied unchanged from the band-edges probe branch so the figures reproduce from this branch alone.
