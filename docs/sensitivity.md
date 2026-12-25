# Modelled sensitivity

> In simulation of a 25 kHz FM link, the modem's slowest formats still decoded nine bursts in ten with about 7 to 9 dB less signal than ordinary 1200 baud AX.25 packet, and about 4.5 to 6.5 dB less than 1200 baud packet with modern error correction (IL2P). At that limit it is slow, under 400 bit/s (under 200 at first contact), so what it buys is reach, not speed. This has not yet been measured side by side on real radios, and fading and interference were not modelled.

Everything here is modelled. No radio was used to make these figures. They come from the library's own format rule, and from a simulation of an FM link. The bench figures near the end are older measurements, used only as a plausibility check.

Re-measured on 25 December 2026 on 0.9.0, in which the receiver's timing on BPSK and QPSK formats changed (PR #178) and the opening and header changed (PR #182).

**Format numbers.** Formats were renumbered on 23 December 2026. The tables give today's number, with the old number (32 x band + rung) in brackets where it differs. The formats themselves are the same:

| Band, kHz | 8 | 6.5 | 5 | 4 | 3 | 2 | 1.5 | 1 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Old number of its slowest format | 0 | 32 | 64 | 96 | 128 | 160 | 192 | 224 |
| Today's number | 0 | 32 | 96 | 160 | 224 | 352 | 416 | 480 |

The squelch must be open. These levels are near or below where a squelch may close, and a closed squelch would lose the burst whatever the modem can do.

Levels from the simulation are rounded to 0.5 dB and are uncertain by about 0.5 dB. A difference under 0.5 dB is shown as "level".

## Headline

Advantage at the level where 90 percent of bursts decode, on the same link (data port, 5 kHz peak deviation). A positive figure means OFDM-FM needs less signal. "Plain" is `afsk1200`, ordinary AX.25 packet. "IL2P" is `afsk1200-il2p`, the same tones with error correction.

| Format | Rate, kbit/s | vs plain AX.25 AFSK, 128 / 256 bytes, dB | vs AFSK with IL2P, 128 / 256 bytes, dB |
|---:|---:|---:|---:|
| 416 (192) | 0.25 | +8.5 / +9.0 | +6.5 / +6.5 |
| 224 (128) | 0.55 | +7.0 / +7.0 | +4.5 / +5.0 |
| 237 (141) | 2.73 | +4.5 / +4.5 | +2.0 / +2.5 |
| 174 (110) | 4.17 | +3.0 / +3.0 | +0.5 / +1.0 |
| 114 (82) | 8.66 | level / level | -2.5 / -2.0 |
| 51 | 12.9 | -1.5 / -1.5 | -4.0 / -3.5 |
| 22 | 23.1 | -10.5 / -10.5 | -13.0 / -12.5 |
| 30 | 62.2 | -32.0 / -32.0 | -34.5 / -34.0 |

- Against plain AFSK the two break even near 9 kbit/s. Against AFSK with IL2P they break even near 5 kbit/s.
- Above that the modem needs more signal than AFSK, and repays it with speed.
- IL2P on the data port was the best AFSK result of every mode and radio path tried.

## Method

**Part A** is the library's own figure for ranking formats. It is a calculation. No bursts are sent.

**Part B** sends real bursts through a model. The library's `BurstRenderer` makes the audio. `M0LTE.FmChannel` 0.7.0 frequency-modulates it, adds noise at a stated carrier-to-noise ratio, filters and discriminates it. The library's `BurstFinder`, `HeaderReader` and `TrackedReceiver` then receive it. A burst counts only if it is found, its header is read and the payload comes back exactly. The receiver is not told where the burst is or what format it has, except which of the three openings to look for.

AFSK goes through the same channel. It is the 1200 baud Bell 202 modem of the pdn-soundmodem 0.124.0 package:

| Mode | What it is |
|---|---|
| `afsk1200` | AX.25 with HDLC framing, one decoder |
| `afsk1200-multi` | the same with several decoders side by side |
| `afsk1200-il2p` | IL2P framing with Reed-Solomon error correction and CRC |
| `afsk1200-fx25` | AX.25 wrapped in an FX.25 error-correcting block. It cannot carry the 256 byte frame |

Each frame is a 16 byte AX.25 UI header and 128 or 256 bytes of random information. OFDM-FM carries the same bytes as one datagram.

Every point is 200 bursts: seeds 1 to 8, 25 bursts each, all pooled. No seed was chosen or dropped. Points are 0.5 dB apart. A rising curve is fitted to the points (isotonic regression), and the 50 and 90 percent levels are read by straight line between the two points either side. Single seeds, of only 25 bursts each, mostly fell within 0.6 dB of the pooled 90 percent level, and all within 1 dB.

### The link model

| Setting | Value |
|---|---|
| Channel | 25 kHz |
| Data port path | flat, no emphasis, audio 20 Hz to 8 kHz at both ends. 5 kHz peak deviation (3 kHz where stated), hard limit at the same figure. Fixed gain: full scale audio is the peak deviation, and both modems peak at 0.95 of full scale |
| Mic and speaker path | 750 us pre-emphasis and de-emphasis, audio 300 to 3000 Hz. Each burst's drive is set so that its peak after pre-emphasis is 5 kHz, or 3.5 kHz (a normal AFSK setting) |
| Receiver IF | 16 kHz total width at -6 dB |
| Noise | white Gaussian noise added to the carrier, before the discriminator |
| Level axis | carrier-to-noise ratio in the 16 kHz IF, dB |
| Around the burst | 0.5 s of unmodulated carrier before and after |
| Clock offset, deviation error, fading | none |

The OFDM-FM figures use the data port only. The modem is made for a flat audio path, and most of its formats are wider than a microphone path.

### What the model includes, and what it does not

Included: the FM threshold and click noise, the discriminator noise that rises with audio frequency, emphasis, the audio and IF filters, and the deviation limit.

Not included: multipath, fading or flutter, adjacent channel or co-channel interference, frequency error between the radios, sound card clock offset, transmitter key-up time, receiver AGC and squelch, open-squelch hiss before a burst, hum, and any distortion or tilt of a real radio's audio. The filters are generic and are not a particular radio's. The top of the 8 kHz formats sits at the edge of the modelled 8 kHz audio path.

A real link will differ. Treat differences between two lines in these tables as more reliable than any single figure.

## Part A: the figure the modem ranks formats by

**This is not the signal to noise ratio a format needs.** It is the recommender's ranking figure, an information limit, and in simulation a real decode needs 2 to 11 dB more.

`StandardFormats.MarginDb` takes a quality for each of the 333 carriers and says how many dB it could fall before the carriers no longer hold the information the format asks of them. The figure given is the least flat quality at which that margin is zero. The modem keeps a further margin in hand when it chooses (3 dB at first, then adjusted).

The gap has two parts. The rule is an information limit that the real error-correcting code and header do not reach: a separate review check in plain white noise, not part of this tool, put this at about 2 to 4 dB. The rest is the FM channel near its threshold, where clicks and an uneven noise spectrum are not what the rule assumes.

### The scales

**Quality** is the library's own scale: the signal to noise ratio on each carrier as a full-band burst (333 carriers) at full drive would show it, the same on every carrier.

**SNR on own carriers** is what is on the carriers the format uses. A narrow format puts the same power on fewer carriers, and slower formats are also driven harder:

SNR on own carriers = quality + 10 log10(333 / carriers in the band) + drive

The drive is +6 dB, +3 dB or 0 dB depending on the rung. The figure depends only on the rung, not the band.

**The "signal N dB" that `pdn-ofdm` prints** is the mean, in dB, of the measured signal to noise ratio on the format's own carriers in the last decoded burst. Compare it with "SNR on own carriers", not with "quality".

### Ranking figure beside the simulation

The formats swept in Part B. "Signal shown" is what `pdn-ofdm` would print at about the 90 percent level, averaged over the bursts that decoded. Pairs are 128 / 256 bytes.

| Format | Band, kHz | Rate, kbit/s | Ranking figure, SNR on own carriers, dB | Simulated 90% level, carrier-to-noise, 128 / 256 | Simulated signal shown at 90%, 128 / 256 | Gap, shown minus ranking, dB |
|---:|---:|---:|---:|---:|---:|---:|
| 480 (224) | 1 | 0.16 | -8.0 | -1.5 / n/a | -1 / n/a | 7 / n/a |
| 416 (192) | 1.5 | 0.25 | -8.0 | -2.0 / -1.5 | -4 / -3 | 4 / 5 |
| 352 (160) | 2 | 0.35 | -8.0 | 0.0 / 0.0 | -1 / -1 | 7 / 7 |
| 224 (128) | 3 | 0.55 | -8.0 | 0.0 / 0.0 | -3 / -3 | 5 / 5 |
| 160 (96) | 4 | 0.74 | -8.0 | 3.0 / 3.5 | 2 / 3 | 10 / 11 |
| 96 (64) | 5 | 0.93 | -8.0 | 3.0 / 3.0 | 0 / 0 | 8 / 8 |
| 428 (204) | 1.5 | 1.13 | -0.5 | 0.5 / 0.5 | 1 / 1 | 2 / 2 |
| 32 | 6.5 | 1.22 | -8.0 | 3.0 / 3.5 | -1 / -1 | 7 / 7 |
| 0 | 8 | 1.51 | -8.0 | 3.0 / 3.0 | -3 / -3 | 5 / 5 |
| 364 (172) | 2 | 1.55 | -0.5 | 1.5 / 1.5 | 2 / 2 | 3 / 3 |
| 237 (141) | 3 | 2.73 | 0.2 | 2.5 / 2.5 | 3 / 3 | 3 / 2 |
| 174 (110) | 4 | 4.17 | 1.0 | 4.0 / 4.0 | 5 / 5 | 4 / 4 |
| 114 (82) | 5 | 8.66 | 4.7 | 7.0 / 7.0 | 11 / 10 | 6 / 5 |
| 51 | 6.5 | 12.9 | 5.7 | 8.5 / 8.5 | 11 / 11 | 5 / 6 |
| 22 | 8 | 23.1 | 9.5 | 17.5 / 17.5 | 15 / 15 | 6 / 6 |
| 30 | 8 | 62.2 | 26.2 | 39.0 / 39.0 | 32 / 32 | 6 / 6 |

### The ranking figure for every format

In the next two tables "ranking quality" is the figure from the rule, not what a real receiver needs.

The first table is the ladder for a flat path: the formats that no other format beats in both rate and ranking quality. On a path that is not flat, the modem can pick any of the 256.

### Flat-path ladder

| Format | Band, kHz | Rate, kbit/s | Drive, dB | Ranking quality, dB | SNR on own carriers, dB |
|---:|---:|---:|---:|---:|---:|
| 480 (224) | 1 | 0.15 | 6 | -23.9 | -8.0 |
| 481 (225) | 1 | 0.17 | 6 | -23.4 | -7.5 |
| 482 (226) | 1 | 0.20 | 6 | -22.9 | -7.0 |
| 483 (227) | 1 | 0.22 | 6 | -21.8 | -5.9 |
| 416 (192) | 1.5 | 0.25 | 6 | -21.8 | -8.0 |
| 417 (193) | 1.5 | 0.29 | 6 | -21.3 | -7.5 |
| 418 (194) | 1.5 | 0.33 | 6 | -20.7 | -7.0 |
| 352 (160) | 2 | 0.35 | 6 | -20.4 | -8.0 |
| 487 (231) | 1 | 0.37 | 6 | -20.1 | -4.2 |
| 353 (161) | 2 | 0.40 | 6 | -19.9 | -7.5 |
| 354 (162) | 2 | 0.45 | 6 | -19.3 | -7.0 |
| 489 (233) | 1 | 0.47 | 6 | -18.6 | -2.7 |
| 422 (198) | 1.5 | 0.54 | 6 | -18.5 | -4.8 |
| 224 (128) | 3 | 0.55 | 6 | -18.5 | -8.0 |
| 225 (129) | 3 | 0.62 | 6 | -18.0 | -7.5 |
| 226 (130) | 3 | 0.70 | 6 | -17.4 | -7.0 |
| 160 (96) | 4 | 0.74 | 6 | -17.2 | -8.0 |
| 161 (97) | 4 | 0.83 | 6 | -16.7 | -7.5 |
| 96 (64) | 5 | 0.93 | 6 | -16.1 | -8.0 |
| 162 (98) | 4 | 0.94 | 6 | -16.1 | -7.0 |
| 97 (65) | 5 | 1.05 | 6 | -15.6 | -7.5 |
| 230 (134) | 3 | 1.15 | 6 | -15.2 | -4.8 |
| 98 (66) | 5 | 1.19 | 6 | -15.1 | -7.0 |
| 32 | 6.5 | 1.22 | 6 | -15.0 | -8.0 |
| 231 (135) | 3 | 1.30 | 6 | -14.6 | -4.2 |
| 33 | 6.5 | 1.38 | 6 | -14.5 | -7.5 |
| 0 | 8 | 1.51 | 6 | -14.0 | -8.0 |
| 34 | 6.5 | 1.57 | 6 | -13.9 | -7.0 |
| 1 | 8 | 1.71 | 6 | -13.5 | -7.5 |
| 167 (103) | 4 | 1.75 | 6 | -13.3 | -4.2 |
| 2 | 8 | 1.94 | 6 | -13.0 | -7.0 |
| 102 (70) | 5 | 1.96 | 6 | -12.9 | -4.8 |
| 168 (104) | 4 | 1.98 | 6 | -12.5 | -3.4 |
| 103 (71) | 5 | 2.22 | 6 | -12.3 | -4.2 |
| 169 (105) | 4 | 2.24 | 6 | -11.8 | -2.7 |
| 38 | 6.5 | 2.57 | 6 | -11.7 | -4.8 |
| 39 | 6.5 | 2.91 | 6 | -11.1 | -4.2 |
| 6 | 8 | 3.18 | 6 | -10.8 | -4.8 |
| 40 | 6.5 | 3.29 | 6 | -10.3 | -3.4 |
| 7 | 8 | 3.60 | 6 | -10.2 | -4.2 |
| 41 | 6.5 | 3.73 | 6 | -9.6 | -2.7 |
| 8 | 8 | 4.08 | 6 | -9.4 | -3.4 |
| 42 | 6.5 | 4.22 | 6 | -9.0 | -2.1 |
| 9 | 8 | 4.61 | 6 | -8.7 | -2.7 |
| 43 | 6.5 | 4.78 | 6 | -8.2 | -1.3 |
| 10 | 8 | 5.22 | 6 | -8.1 | -2.1 |
| 44 | 6.5 | 5.40 | 6 | -7.5 | -0.5 |
| 11 | 8 | 5.91 | 6 | -7.3 | -1.3 |
| 45 | 6.5 | 6.12 | 6 | -6.7 | 0.2 |
| 12 | 8 | 6.69 | 6 | -6.5 | -0.5 |
| 46 | 6.5 | 6.92 | 6 | -5.9 | 1.0 |
| 13 | 8 | 7.57 | 6 | -5.8 | 0.2 |
| 47 | 6.5 | 7.84 | 6 | -5.0 | 1.9 |
| 14 | 8 | 8.57 | 6 | -5.0 | 1.0 |
| 15 | 8 | 9.70 | 6 | -4.1 | 1.9 |
| 49 | 6.5 | 10.04 | 6 | -3.1 | 3.8 |
| 16 | 8 | 10.98 | 6 | -2.9 | 3.1 |
| 50 | 6.5 | 11.36 | 6 | -2.2 | 4.7 |
| 17 | 8 | 12.43 | 6 | -2.2 | 3.8 |
| 18 | 8 | 14.07 | 6 | -1.3 | 4.7 |
| 19 | 8 | 15.92 | 6 | -0.3 | 5.7 |
| 20 | 8 | 18.02 | 6 | 0.8 | 6.8 |
| 21 | 8 | 20.40 | 3 | 5.1 | 8.1 |
| 22 | 8 | 23.09 | 3 | 6.5 | 9.5 |
| 23 | 8 | 26.13 | 3 | 8.0 | 11.0 |
| 24 | 8 | 29.58 | 3 | 9.4 | 12.4 |
| 25 | 8 | 33.48 | 3 | 11.1 | 14.1 |
| 26 | 8 | 37.89 | 0 | 16.3 | 16.3 |
| 27 | 8 | 42.89 | 0 | 18.2 | 18.2 |
| 28 | 8 | 48.54 | 0 | 21.0 | 21.0 |
| 29 | 8 | 54.94 | 0 | 23.3 | 23.3 |
| 30 | 8 | 62.19 | 0 | 26.2 | 26.2 |
| 31 | 8 | 70.38 | 0 | 29.7 | 29.7 |

73 formats.

### All 256 formats by band

The format number is the figure in brackets after the band, plus the rung. "was" gives the number before 23 December 2026. Each cell is "rate in kbit/s @ ranking quality in dB". The second column applies to every band in that row.

| Rung | SNR on own carriers, dB | 8 kHz (0+) | 6.5 kHz (32+) | 5 kHz (96+, was 64+) | 4 kHz (160+, was 96+) | 3 kHz (224+, was 128+) | 2 kHz (352+, was 160+) | 1.5 kHz (416+, was 192+) | 1 kHz (480+, was 224+) |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 0 | -8.0 | 1.51 @ -14.0 | 1.22 @ -15.0 | 0.93 @ -16.1 | 0.74 @ -17.2 | 0.55 @ -18.5 | 0.35 @ -20.4 | 0.25 @ -21.8 | 0.15 @ -23.9 |
| 1 | -7.5 | 1.71 @ -13.5 | 1.38 @ -14.5 | 1.05 @ -15.6 | 0.83 @ -16.7 | 0.62 @ -18.0 | 0.40 @ -19.9 | 0.29 @ -21.3 | 0.17 @ -23.4 |
| 2 | -7.0 | 1.94 @ -13.0 | 1.57 @ -13.9 | 1.19 @ -15.1 | 0.94 @ -16.1 | 0.70 @ -17.4 | 0.45 @ -19.3 | 0.33 @ -20.7 | 0.20 @ -22.9 |
| 3 | -5.9 | 2.19 @ -11.9 | 1.77 @ -12.8 | 1.35 @ -14.0 | 1.07 @ -15.0 | 0.79 @ -16.4 | 0.51 @ -18.3 | 0.37 @ -19.7 | 0.22 @ -21.8 |
| 4 | -5.3 | 2.48 @ -11.3 | 2.01 @ -12.2 | 1.53 @ -13.4 | 1.21 @ -14.4 | 0.90 @ -15.7 | 0.57 @ -17.6 | 0.42 @ -19.0 | 0.25 @ -21.2 |
| 5 | -4.6 | 2.81 @ -10.6 | 2.27 @ -11.6 | 1.73 @ -12.7 | 1.37 @ -13.8 | 1.01 @ -15.1 | 0.65 @ -17.0 | 0.47 @ -18.4 | 0.29 @ -20.5 |
| 6 | -4.8 | 3.18 @ -10.8 | 2.57 @ -11.7 | 1.96 @ -12.9 | 1.55 @ -13.9 | 1.15 @ -15.2 | 0.74 @ -17.2 | 0.54 @ -18.5 | 0.32 @ -20.7 |
| 7 | -4.2 | 3.60 @ -10.2 | 2.91 @ -11.1 | 2.22 @ -12.3 | 1.75 @ -13.3 | 1.30 @ -14.6 | 0.83 @ -16.6 | 0.61 @ -18.0 | 0.37 @ -20.1 |
| 8 | -3.4 | 4.08 @ -9.4 | 3.29 @ -10.3 | 2.51 @ -11.5 | 1.98 @ -12.5 | 1.47 @ -13.8 | 0.94 @ -15.7 | 0.69 @ -17.1 | 0.42 @ -19.3 |
| 9 | -2.7 | 4.61 @ -8.7 | 3.73 @ -9.6 | 2.84 @ -10.8 | 2.24 @ -11.8 | 1.66 @ -13.1 | 1.07 @ -15.0 | 0.78 @ -16.4 | 0.47 @ -18.6 |
| 10 | -2.1 | 5.22 @ -8.1 | 4.22 @ -9.0 | 3.22 @ -10.2 | 2.54 @ -11.2 | 1.88 @ -12.5 | 1.21 @ -14.5 | 0.88 @ -15.8 | 0.53 @ -18.0 |
| 11 | -1.3 | 5.91 @ -7.3 | 4.78 @ -8.2 | 3.64 @ -9.4 | 2.88 @ -10.4 | 2.13 @ -11.7 | 1.37 @ -13.7 | 0.99 @ -15.0 | 0.60 @ -17.2 |
| 12 | -0.5 | 6.69 @ -6.5 | 5.40 @ -7.5 | 4.12 @ -8.6 | 3.26 @ -9.7 | 2.41 @ -11.0 | 1.55 @ -12.9 | 1.13 @ -14.3 | 0.68 @ -16.4 |
| 13 | 0.2 | 7.57 @ -5.8 | 6.12 @ -6.7 | 4.66 @ -7.9 | 3.68 @ -8.9 | 2.73 @ -10.2 | 1.75 @ -12.1 | 1.27 @ -13.5 | 0.77 @ -15.7 |
| 14 | 1.0 | 8.57 @ -5.0 | 6.92 @ -5.9 | 5.28 @ -7.1 | 4.17 @ -8.1 | 3.09 @ -9.4 | 1.98 @ -11.3 | 1.44 @ -12.7 | 0.88 @ -14.9 |
| 15 | 1.9 | 9.70 @ -4.1 | 7.84 @ -5.0 | 5.97 @ -6.2 | 4.72 @ -7.2 | 3.50 @ -8.5 | 2.24 @ -10.4 | 1.63 @ -11.8 | 0.99 @ -14.0 |
| 16 | 3.1 | 10.98 @ -2.9 | 8.87 @ -3.8 | 6.76 @ -5.0 | 5.34 @ -6.0 | 3.96 @ -7.3 | 2.54 @ -9.3 | 1.85 @ -10.7 | 1.12 @ -12.8 |
| 17 | 3.8 | 12.43 @ -2.2 | 10.04 @ -3.1 | 7.65 @ -4.3 | 6.05 @ -5.3 | 4.48 @ -6.7 | 2.87 @ -8.6 | 2.09 @ -10.0 | 1.27 @ -12.1 |
| 18 | 4.7 | 14.07 @ -1.3 | 11.36 @ -2.2 | 8.66 @ -3.4 | 6.84 @ -4.4 | 5.07 @ -5.7 | 3.25 @ -7.7 | 2.37 @ -9.1 | 1.44 @ -11.2 |
| 19 | 5.7 | 15.92 @ -0.3 | 12.86 @ -1.2 | 9.80 @ -2.4 | 7.75 @ -3.4 | 5.74 @ -4.7 | 3.68 @ -6.6 | 2.68 @ -8.0 | 1.63 @ -10.2 |
| 20 | 6.8 | 18.02 @ 0.8 | 14.56 @ -0.1 | 11.09 @ -1.3 | 8.77 @ -2.3 | 6.49 @ -3.6 | 4.17 @ -5.5 | 3.03 @ -6.9 | 1.84 @ -9.1 |
| 21 | 8.1 | 20.40 @ 5.1 | 16.48 @ 4.1 | 12.56 @ 2.9 | 9.92 @ 1.9 | 7.35 @ 0.6 | 4.72 @ -1.3 | 3.43 @ -2.7 | 2.08 @ -4.9 |
| 22 | 9.5 | 23.09 @ 6.5 | 18.65 @ 5.6 | 14.21 @ 4.4 | 11.23 @ 3.4 | 8.32 @ 2.1 | 5.34 @ 0.2 | 3.88 @ -1.2 | 2.36 @ -3.4 |
| 23 | 11.0 | 26.13 @ 8.0 | 21.11 @ 7.1 | 16.09 @ 5.9 | 12.71 @ 4.9 | 9.42 @ 3.6 | 6.04 @ 1.6 | 4.39 @ 0.3 | 2.67 @ -1.9 |
| 24 | 12.4 | 29.58 @ 9.4 | 23.89 @ 8.5 | 18.21 @ 7.3 | 14.39 @ 6.3 | 10.66 @ 5.0 | 6.84 @ 3.0 | 4.97 @ 1.7 | 3.02 @ -0.5 |
| 25 | 14.1 | 33.48 @ 11.1 | 27.04 @ 10.2 | 20.61 @ 9.0 | 16.29 @ 8.0 | 12.06 @ 6.7 | 7.74 @ 4.8 | 5.63 @ 3.4 | 3.42 @ 1.2 |
| 26 | 16.3 | 37.89 @ 16.3 | 30.61 @ 15.4 | 23.33 @ 14.2 | 18.43 @ 13.2 | 13.65 @ 11.9 | 8.76 @ 10.0 | 6.37 @ 8.6 | 3.87 @ 6.4 |
| 27 | 18.2 | 42.89 @ 18.2 | 34.64 @ 17.3 | 26.40 @ 16.1 | 20.86 @ 15.1 | 15.45 @ 13.8 | 9.92 @ 11.9 | 7.21 @ 10.5 | 4.38 @ 8.3 |
| 28 | 21.0 | 48.54 @ 21.0 | 39.21 @ 20.1 | 29.88 @ 18.9 | 23.61 @ 17.9 | 17.49 @ 16.6 | 11.22 @ 14.6 | 8.16 @ 13.3 | 4.96 @ 11.1 |
| 29 | 23.3 | 54.94 @ 23.3 | 44.38 @ 22.4 | 33.82 @ 21.2 | 26.73 @ 20.2 | 19.80 @ 18.9 | 12.70 @ 17.0 | 9.24 @ 15.6 | 5.61 @ 13.4 |
| 30 | 26.2 | 62.19 @ 26.2 | 50.23 @ 25.2 | 38.28 @ 24.1 | 30.25 @ 23.0 | 22.41 @ 21.7 | 14.38 @ 19.8 | 10.46 @ 18.4 | 6.35 @ 16.2 |
| 31 | 29.7 | 70.38 @ 29.7 | 56.86 @ 28.8 | 43.33 @ 27.6 | 34.24 @ 26.6 | 25.36 @ 25.3 | 16.28 @ 23.4 | 11.84 @ 22.0 | 7.19 @ 19.8 |

## Part B: reach against 1200 baud AFSK

Levels are carrier-to-noise in dB in 16 kHz. Pairs are 128 / 256 information bytes.

### 1200 baud AFSK, 300 ms TXDELAY

| Mode | Radio path, peak deviation | 50%, 128 / 256 | 90%, 128 / 256 |
|---|---|---:|---:|
| afsk1200 | data port, 5 kHz | 6.0 / 6.0 | 7.0 / 7.0 |
| afsk1200 | data port, 3 kHz | 8.0 / 8.5 | 9.0 / 9.5 |
| afsk1200 | mic and speaker, 5 kHz | 7.0 / 7.5 | 8.5 / 9.0 |
| afsk1200 | mic and speaker, 3.5 kHz | 8.0 / 8.5 | 9.0 / 9.5 |
| afsk1200-multi | data port, 5 kHz | 5.5 / 6.0 | 6.5 / 7.0 |
| afsk1200-multi | data port, 3 kHz | 7.5 / 8.0 | 8.5 / 9.0 |
| afsk1200-multi | mic and speaker, 5 kHz | 6.5 / 7.5 | 7.5 / 8.0 |
| afsk1200-multi | mic and speaker, 3.5 kHz | 7.5 / 8.0 | 8.5 / 9.0 |
| afsk1200-il2p | data port, 5 kHz | 4.0 / 4.0 | 4.5 / 5.0 |
| afsk1200-il2p | data port, 3 kHz | 6.0 / 6.0 | 6.5 / 6.5 |
| afsk1200-il2p | mic and speaker, 5 kHz | 5.0 / 5.5 | 6.0 / 6.0 |
| afsk1200-il2p | mic and speaker, 3.5 kHz | 6.5 / 6.5 | 7.0 / 7.0 |
| afsk1200-fx25 | data port, 5 kHz | 4.5 / n/a | 5.0 / n/a |
| afsk1200-fx25 | data port, 3 kHz | 6.5 / n/a | 7.0 / n/a |
| afsk1200-fx25 | mic and speaker, 5 kHz | 6.0 / n/a | 6.5 / n/a |
| afsk1200-fx25 | mic and speaker, 3.5 kHz | 7.0 / n/a | 7.5 / n/a |

The "vs plain" and "vs IL2P" columns below compare with the data port, 5 kHz lines for `afsk1200` and `afsk1200-il2p`.

### OFDM-FM, 128 information bytes, data port, 5 kHz

| Format | Band, kHz | Rate, kbit/s | 50% | 90% | vs plain, dB | vs IL2P, dB | Signal shown, dB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 480 (224) | 1 | 0.16 | -2.5 | -1.5 | +8.5 | +6.0 | -1 |
| 416 (192) | 1.5 | 0.25 | -2.5 | -2.0 | +8.5 | +6.5 | -4 |
| 352 (160) | 2 | 0.35 | -0.5 | 0.0 | +7.0 | +4.5 | -1 |
| 224 (128) | 3 | 0.55 | -1.0 | 0.0 | +7.0 | +4.5 | -3 |
| 160 (96) | 4 | 0.74 | 2.5 | 3.0 | +3.5 | +1.5 | 2 |
| 96 (64) | 5 | 0.93 | 2.5 | 3.0 | +4.0 | +1.5 | 0 |
| 428 (204) | 1.5 | 1.13 | 0.5 | 0.5 | +6.5 | +4.0 | 1 |
| 32 | 6.5 | 1.22 | 2.5 | 3.0 | +3.5 | +1.5 | -1 |
| 0 | 8 | 1.51 | 2.5 | 3.0 | +4.0 | +1.5 | -3 |
| 364 (172) | 2 | 1.55 | 1.0 | 1.5 | +5.5 | +3.0 | 2 |
| 237 (141) | 3 | 2.73 | 2.5 | 2.5 | +4.5 | +2.0 | 3 |
| 174 (110) | 4 | 4.17 | 3.5 | 4.0 | +3.0 | +0.5 | 5 |
| 114 (82) | 5 | 8.66 | 6.0 | 7.0 | level | -2.5 | 11 |
| 51 | 6.5 | 12.9 | 7.5 | 8.5 | -1.5 | -4.0 | 11 |
| 22 | 8 | 23.1 | 17.0 | 17.5 | -10.5 | -13.0 | 15 |
| 30 | 8 | 62.2 | 38.5 | 39.0 | -32.0 | -34.5 | 32 |

### OFDM-FM, 256 information bytes, data port, 5 kHz

| Format | Band, kHz | Rate, kbit/s | 50% | 90% | vs plain, dB | vs IL2P, dB | Signal shown, dB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 416 (192) | 1.5 | 0.25 | -2.5 | -1.5 | +9.0 | +6.5 | -3 |
| 352 (160) | 2 | 0.35 | -0.5 | 0.0 | +7.0 | +5.0 | -1 |
| 224 (128) | 3 | 0.55 | -0.5 | 0.0 | +7.0 | +5.0 | -3 |
| 160 (96) | 4 | 0.74 | 2.5 | 3.5 | +4.0 | +1.5 | 3 |
| 96 (64) | 5 | 0.93 | 2.5 | 3.0 | +4.0 | +1.5 | 0 |
| 428 (204) | 1.5 | 1.13 | 0.5 | 0.5 | +6.5 | +4.5 | 1 |
| 32 | 6.5 | 1.22 | 2.5 | 3.5 | +4.0 | +1.5 | -1 |
| 0 | 8 | 1.51 | 2.5 | 3.0 | +4.0 | +1.5 | -3 |
| 364 (172) | 2 | 1.55 | 1.0 | 1.5 | +5.5 | +3.5 | 2 |
| 237 (141) | 3 | 2.73 | 2.0 | 2.5 | +4.5 | +2.5 | 3 |
| 174 (110) | 4 | 4.17 | 3.5 | 4.0 | +3.0 | +1.0 | 5 |
| 114 (82) | 5 | 8.66 | 6.5 | 7.0 | level | -2.0 | 10 |
| 51 | 6.5 | 12.9 | 7.5 | 8.5 | -1.5 | -3.5 | 11 |
| 22 | 8 | 23.1 | 17.0 | 17.5 | -10.5 | -12.5 | 15 |
| 30 | 8 | 62.2 | 38.5 | 39.0 | -32.0 | -34.0 | 32 |

Format 480 (224, the 1 kHz band) cannot carry 256 bytes in one burst.

### Both at 3 kHz peak deviation (data port)

| Format | Info bytes | OFDM-FM 90% | Plain 90% | IL2P 90% | vs plain, dB | vs IL2P, dB |
|---:|---:|---:|---:|---:|---:|---:|
| 416 (192) | 128 | 0.0 | 9.0 | 6.5 | +9.0 | +6.5 |
| 416 (192) | 256 | 0.0 | 9.5 | 6.5 | +9.5 | +6.5 |
| 428 (204) | 128 | 2.0 | 9.0 | 6.5 | +7.0 | +4.5 |
| 428 (204) | 256 | 2.0 | 9.5 | 6.5 | +7.5 | +4.5 |

### Bit rates

Goodput is information bits delivered per second of air time, counting the 10 percent of bursts lost, each modem at its own 90 percent level. The rows are therefore not at the same signal level.

The like-for-like key-up allowance is 88 ms for both: it is the lead-in of an OFDM-FM burst, and AFSK is given the same as TXDELAY. AFSK is also shown with 300 ms, a typical TXDELAY. The 90 percent level for each AFSK line was simulated with that TXDELAY.

OFDM-FM air time is that of the burst a live station sends: the datagram plus up to 15 bytes of prelude, addresses and length, with the lead-in, opening and header. A first-contact burst with 128 bytes takes 5.81 s. The simulated bursts left those 15 bytes out.

| Modem | Key-up allowance | Air time, s, 128 / 256 | 90% level, dB, 128 / 256 | Goodput, bit/s, 128 / 256 |
|---|---|---:|---:|---:|
| Plain AX.25 AFSK | 88 ms | 1.09 / 1.95 | 7.0 / 7.5 | 848 / 943 |
| Plain AX.25 AFSK | 300 ms (typical) | 1.30 / 2.17 | 7.0 / 7.0 | 709 / 851 |
| AFSK with IL2P | 88 ms | 1.30 / 2.26 | 4.5 / 4.5 | 708 / 815 |
| AFSK with IL2P | 300 ms (typical) | 1.51 / 2.47 | 4.5 / 5.0 | 609 / 745 |
| AFSK with FX.25 | 88 ms | 1.84 / n/a | 5.0 / n/a | 501 / n/a |
| AFSK with FX.25 | 300 ms (typical) | 2.05 / n/a | 5.0 / n/a | 449 / n/a |
| OFDM-FM 480 (224), 0.16 kbit/s | 88 ms | 8.98 / n/a | -1.5 / n/a | 103 / n/a |
| OFDM-FM 416 (192), 0.25 kbit/s | 88 ms | 5.81 / 9.68 | -2.0 / -1.5 | 159 / 190 |
| OFDM-FM 352 (160), 0.35 kbit/s | 88 ms | 4.18 / 7.00 | 0.0 / 0.0 | 220 / 263 |
| OFDM-FM 224 (128), 0.55 kbit/s | 88 ms | 2.77 / 4.71 | 0.0 / 0.0 | 332 / 392 |
| OFDM-FM 160 (96), 0.74 kbit/s | 88 ms | 2.11 / 3.34 | 3.0 / 3.5 | 436 / 551 |
| OFDM-FM 96 (64), 0.93 kbit/s | 88 ms | 1.58 / 2.82 | 3.0 / 3.0 | 582 / 655 |
| OFDM-FM 428 (204), 1.13 kbit/s | 88 ms | 1.76 / 2.64 | 0.5 / 0.5 | 524 / 698 |
| OFDM-FM 32, 1.22 kbit/s | 88 ms | 1.41 / 2.11 | 3.0 / 3.5 | 655 / 873 |
| OFDM-FM 0, 1.51 kbit/s | 88 ms | 1.06 / 1.76 | 3.0 / 3.0 | 873 / 1047 |
| OFDM-FM 364 (172), 1.55 kbit/s | 88 ms | 1.19 / 1.89 | 1.5 / 1.5 | 776 / 974 |
| OFDM-FM 237 (141), 2.73 kbit/s | 88 ms | 0.84 / 1.19 | 2.5 / 2.5 | 1102 / 1552 |
| OFDM-FM 174 (110), 4.17 kbit/s | 88 ms | 0.53 / 0.88 | 4.0 / 4.0 | 1745 / 2095 |
| OFDM-FM 114 (82), 8.66 kbit/s | 88 ms | 0.35 / 0.53 | 7.0 / 7.0 | 2618 / 3491 |
| OFDM-FM 51, 12.9 kbit/s | 88 ms | 0.35 / 0.53 | 8.5 / 8.5 | 2618 / 3491 |
| OFDM-FM 22, 23.1 kbit/s | 88 ms | 0.35 / 0.35 | 17.5 / 17.5 | 2618 / 5236 |
| OFDM-FM 30, 62.2 kbit/s | 88 ms | 0.35 / 0.35 | 39.0 / 39.0 | 2618 / 5236 |

One frame goes in one burst. A burst is at least 4 symbols, so the fast formats cannot show their rate on one small frame. Turn-rounds, reports and channel access are not counted.

### What sets the floor of the wide slow formats

Formats 160, 96, 32 and 0 (old 96, 64, 32 and 0), the slowest of the 4, 5, 6.5 and 8 kHz bands, all need about the same signal. What stops them is the header not being read, so the opening sets the floor and not the payload rate. With 256 bytes, out of 200 bursts:

| Format | Level, dB | Headers read | Bursts decoded |
|---:|---:|---:|---:|
| 160 (96) | 2.5 | 101 | 101 |
| 96 (64) | 2.5 | 114 | 114 |
| 32 | 2.5 | 100 | 100 |
| 0 | 3.0 | 177 | 177 |

Their openings are on the full band. That is also why some faster narrow formats need less signal than they do.

## Plausibility check against the bench

The bench figures are in [adaptation-protocol.md](adaptation-protocol.md), "What the bench has shown". Two Tait mobile radios were joined through attenuators. They were run by the prototype, not this library version, with the modem choosing the rate.

To set the model beside dBm needs a noise floor. `M0LTE.FmChannel` derives a 7.0 dB noise figure for a Tait TM8100 from its published 12 dB SINAD sensitivity (-121 dBm), assuming that corresponds to 5 dB carrier-to-noise. That gives a floor of -125 dBm in 16 kHz. Nothing in the model was adjusted to fit the bench.

| Bench rate | Bench level | Bursts delivered | Model format, rate | Model 90% level, 256 bytes, in dBm |
|---|---:|---:|---|---:|
| 1.1 kbit/s | -124 dBm | 31 of 35 | 428 (204), 1.13 | about -124.5 |
| 4 to 5 kbit/s | -120 dBm | 46 of 71 (many collisions) | 174 (110), 4.17 | about -121 |
| 10 to 11 kbit/s | -118 dBm | 53 of 55 | 114 (82), 8.66 and 51, 12.9 | about -118 and -116.5 |
| 21 kbit/s | -108 dBm | 44 of 44 | 22, 23.1 | about -107.5 |

This is a plausibility check good to about 3 dB, on four rows only. The bench levels are approximate, the formats used there may not be the ones listed, and the noise floor rests on an assumption. It says the model is not badly wrong for OFDM-FM. **It tells us nothing about AFSK**, which the bench did not measure. The AFSK comparison rests on the model alone.

## Run it again

Needs the .NET 10 SDK. From the repository root:

```sh
dotnet run -c Release --project tools/Sensitivity -- table                 # Part A, a few seconds
dotnet run -c Release --project tools/Sensitivity -- floor                 # the noise floor
dotnet run -c Release --project tools/Sensitivity -- reach --threads 10    # Part B, CSV, about 100 minutes
dotnet run -c Release --project tools/Sensitivity -- reach --only "ofdm-416|data-5k|128,afsk1200-il2p|data-5k|128"    # one or two lines
```

The time is for a 12-core desktop processor. The CSV lists every point as level:decoded/sent. The same seeds give the same figures on the same machine. The tool is not in the solution, so ordinary builds and tests do not run it.
