# Modelled sensitivity

Everything here is modelled. No radio was used to make these figures. They come from the library's own format rule, and from a simulation of an FM link. The bench figures quoted at the end are older measurements, used only as a check.

## Short answer

- On one modelled link, the slow formats (0.25 to 0.55 kbit/s) decode 90 percent of bursts with about 7 dB less carrier than 1200 baud AFSK on the same link. Against the best AFSK figure found on any decoder and radio path, the margin is about 5.5 to 6 dB.
- 2.73 kbit/s (format 141) needs about 4 dB less than AFSK on the same link and delivers more bits per second than AFSK. 4.17 kbit/s (format 110) needs about 3 dB less.
- Around 9 kbit/s the two need about the same signal. Faster formats need more signal than AFSK.
- The first-contact format is slower than AFSK. At its 90 percent point it delivers about 180 to 200 bit/s of information. AFSK delivers about 700 to 850 bit/s, where it works at all.

## Method

Two separate things are reported.

**Part A** is the library's own rule for when a format holds. `StandardFormats.MarginDb` takes a quality for each of the 333 carriers and says how many dB it could fall before a format no longer holds. The figure given is the least flat quality at which that margin is zero. It is a calculation from the library's bits-per-carrier table. No bursts are sent.

**Part B** sends real bursts through a model. The library's `BurstRenderer` makes the audio. `M0LTE.FmChannel` 0.7.0 frequency-modulates it, adds noise at a stated carrier-to-noise ratio, filters and discriminates it. The library's `BurstFinder`, `HeaderReader` and `TrackedReceiver` then receive it. A burst counts only if it is found, its header is read and the payload comes back exactly. The receiver is not told where the burst is or what format it has, except which of the three openings to look for.

AFSK goes through the same channel. It is the 1200 baud Bell 202 modem of the pdn-soundmodem 0.124.0 package, with AX.25 HDLC framing and 300 ms of TXDELAY. `afsk1200` is the single decoder. `afsk1200-multi` is the version with several decoders side by side.

Each frame is a 16 byte AX.25 UI header and 128 or 256 bytes of random information. OFDM-FM carries the same bytes as one datagram. A live station adds a few bytes of its own to a burst, which are left out here.

Every point is 200 bursts: seeds 1 to 8, 25 bursts each, all pooled. No seed was chosen or dropped. Points are 0.5 dB apart. The 50 and 90 percent levels are read by straight line between points. "90% by seed" is the lowest and highest 90 percent level of the eight seeds taken one at a time, from only 25 bursts each.

### The link model

| Setting | Value |
|---|---|
| Channel | 25 kHz |
| Peak deviation | 5 kHz (3 kHz where stated), hard limit at the same figure |
| Drive | fixed gain: full scale audio is the peak deviation. Both modems peak at 0.95 of full scale |
| Data port path | flat, no emphasis, audio 20 Hz to 8 kHz at both ends |
| Mic and speaker path | 750 us pre-emphasis and de-emphasis, audio 300 to 3000 Hz |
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

## Part A: what each format needs

### The scales

**Quality needed** is in the library's own scale: the signal to noise ratio on each carrier as a full-band burst (333 carriers) at full drive would show it, the same on every carrier.

**SNR on own carriers** is what is actually on the carriers the format uses. A narrow format puts the same power on fewer carriers, and slower formats are also driven harder. So:

SNR on own carriers = quality + 10 log10(333 / carriers in the band) + drive

The drive is +6 dB, +3 dB or 0 dB depending on the rung. The figure depends only on the rung, not the band.

**The "signal N dB" that `pdn-ofdm` prints** is the mean, in dB, of the measured signal to noise ratio on the format's own carriers in the last decoded burst. Compare it with the "own carriers" column, not the "quality needed" column.

**These are not decode thresholds.** They are what the modem uses to rank formats, and it keeps a further margin in hand (3 dB at first, then adjusted). In the Part B simulation, the "signal" figure at the 90 percent point was 3 to 11 dB above the "own carriers" figure here. A real path is also not flat, and then the sum is done carrier by carrier.

The first table is the ladder for a flat path: the formats that no other format beats in both rate and quality needed. On a path that is not flat, the modem can pick any of the 256.

### Flat-path ladder

| Format | Band, kHz | Rate, kbit/s | Drive, dB | Quality needed, dB | SNR on own carriers, dB |
|---:|---:|---:|---:|---:|---:|
| 224 | 1 | 0.15 | 6 | -23.9 | -8.0 |
| 225 | 1 | 0.17 | 6 | -23.4 | -7.5 |
| 226 | 1 | 0.20 | 6 | -22.9 | -7.0 |
| 227 | 1 | 0.22 | 6 | -21.8 | -5.9 |
| 192 | 1.5 | 0.25 | 6 | -21.8 | -8.0 |
| 193 | 1.5 | 0.29 | 6 | -21.3 | -7.5 |
| 194 | 1.5 | 0.33 | 6 | -20.7 | -7.0 |
| 160 | 2 | 0.35 | 6 | -20.4 | -8.0 |
| 231 | 1 | 0.37 | 6 | -20.1 | -4.2 |
| 161 | 2 | 0.40 | 6 | -19.9 | -7.5 |
| 162 | 2 | 0.45 | 6 | -19.3 | -7.0 |
| 233 | 1 | 0.47 | 6 | -18.6 | -2.7 |
| 198 | 1.5 | 0.54 | 6 | -18.5 | -4.8 |
| 128 | 3 | 0.55 | 6 | -18.5 | -8.0 |
| 129 | 3 | 0.62 | 6 | -18.0 | -7.5 |
| 130 | 3 | 0.70 | 6 | -17.4 | -7.0 |
| 96 | 4 | 0.74 | 6 | -17.2 | -8.0 |
| 97 | 4 | 0.83 | 6 | -16.7 | -7.5 |
| 64 | 5 | 0.93 | 6 | -16.1 | -8.0 |
| 98 | 4 | 0.94 | 6 | -16.1 | -7.0 |
| 65 | 5 | 1.05 | 6 | -15.6 | -7.5 |
| 134 | 3 | 1.15 | 6 | -15.2 | -4.8 |
| 66 | 5 | 1.19 | 6 | -15.1 | -7.0 |
| 32 | 6.5 | 1.22 | 6 | -15.0 | -8.0 |
| 135 | 3 | 1.30 | 6 | -14.6 | -4.2 |
| 33 | 6.5 | 1.38 | 6 | -14.5 | -7.5 |
| 0 | 8 | 1.51 | 6 | -14.0 | -8.0 |
| 34 | 6.5 | 1.57 | 6 | -13.9 | -7.0 |
| 1 | 8 | 1.71 | 6 | -13.5 | -7.5 |
| 103 | 4 | 1.75 | 6 | -13.3 | -4.2 |
| 2 | 8 | 1.94 | 6 | -13.0 | -7.0 |
| 70 | 5 | 1.96 | 6 | -12.9 | -4.8 |
| 104 | 4 | 1.98 | 6 | -12.5 | -3.4 |
| 71 | 5 | 2.22 | 6 | -12.3 | -4.2 |
| 105 | 4 | 2.24 | 6 | -11.8 | -2.7 |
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

The format number is the figure in brackets after the band, plus the rung. Each cell is "rate in kbit/s @ quality needed in dB". The second column applies to every band in that row.

| Rung | SNR on own carriers, dB | 8 kHz (0+) | 6.5 kHz (32+) | 5 kHz (64+) | 4 kHz (96+) | 3 kHz (128+) | 2 kHz (160+) | 1.5 kHz (192+) | 1 kHz (224+) |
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

### 1200 baud AFSK

Carrier-to-noise in dB, 16 kHz. Goodput is information bits delivered per second of air time at the 90 percent point.

| Decoder | Radio path, peak deviation | Info bytes | 50% | 90% | 90% by seed | Air time, s | Goodput, bit/s |
|---|---|---:|---:|---:|---:|---:|---:|
| afsk1200 | data port, 5 kHz | 128 | 5.8 | 6.9 | 6.5 to 7.2 | 1.30 | 709 |
| afsk1200 | data port, 5 kHz | 256 | 6.1 | 7.1 | 6.6 to 7.6 | 2.17 | 851 |
| afsk1200 | data port, 3 kHz | 128 | 7.9 | 9.1 | 8.5 to 9.4 | 1.30 | 709 |
| afsk1200 | data port, 3 kHz | 256 | 8.3 | 9.3 | 9.2 to 9.8 | 2.17 | 851 |
| afsk1200 | mic and speaker, 5 kHz | 128 | 7.6 | 8.9 | 8.2 to 9.6 | 1.30 | 709 |
| afsk1200 | mic and speaker, 5 kHz | 256 | 8.1 | 9.4 | 8.8 to 9.8 | 2.17 | 851 |
| afsk1200 | mic and speaker, 3 kHz | 128 | 8.2 | 9.1 | 8.8 to 9.4 | 1.30 | 709 |
| afsk1200 | mic and speaker, 3 kHz | 256 | 8.4 | 9.4 | 9.2 to 9.6 | 2.17 | 851 |
| afsk1200-multi | data port, 5 kHz | 128 | 5.7 | 6.5 | 6.4 to 6.9 | 1.30 | 709 |
| afsk1200-multi | data port, 5 kHz | 256 | 6.1 | 6.9 | 6.6 to 7.3 | 2.17 | 851 |
| afsk1200-multi | data port, 3 kHz | 128 | 7.5 | 8.4 | 8.0 to 8.6 | 1.30 | 709 |
| afsk1200-multi | data port, 3 kHz | 256 | 7.9 | 8.8 | 8.4 to 8.9 | 2.17 | 851 |
| afsk1200-multi | mic and speaker, 5 kHz | 128 | 4.8 | 5.7 | 5.4 to 6.1 | 1.30 | 709 |
| afsk1200-multi | mic and speaker, 5 kHz | 256 | 5.2 | 6.0 | 5.8 to 6.4 | 2.17 | 851 |
| afsk1200-multi | mic and speaker, 3 kHz | 128 | 6.1 | 7.2 | 6.8 to 7.6 | 1.30 | 709 |
| afsk1200-multi | mic and speaker, 3 kHz | 256 | 6.7 | 7.6 | 7.3 to 7.8 | 2.17 | 851 |

### OFDM-FM, 128 information bytes, data port, 5 kHz

"Same path" is dB of advantage at 90 percent over `afsk1200` on the same link (6.9 dB). "Best AFSK" is the advantage over the lowest AFSK figure of any decoder and path above (5.7 dB). A negative figure means OFDM-FM needs more signal.

| Format | Band, kHz | Rate, kbit/s | 50% | 90% | 90% by seed | Same path, dB | Best AFSK, dB | Air time, s | Goodput, bit/s | Signal shown, dB |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 224 | 1 | 0.16 | -0.8 | 0.7 | 0.0 to 0.9 | +6.2 | +5.0 | 8.40 | 110 | 3 |
| 192 | 1.5 | 0.25 | -1.3 | -0.3 | -0.9 to 0.2 | +7.2 | +6.0 | 5.24 | 176 | -1 |
| 160 | 2 | 0.35 | -0.7 | 0.3 | -0.1 to 0.6 | +6.6 | +5.4 | 3.83 | 241 | -1 |
| 128 | 3 | 0.55 | -0.7 | -0.1 | -0.3 to 0.2 | +7.0 | +5.9 | 2.60 | 355 | -3 |
| 96 | 4 | 0.74 | 2.2 | 3.0 | 2.8 to 3.2 | +3.8 | +2.7 | 1.94 | 476 | 2 |
| 64 | 5 | 0.93 | 2.4 | 3.0 | 2.8 to 3.3 | +3.8 | +2.7 | 1.58 | 582 | 0 |
| 204 | 1.5 | 1.13 | 0.8 | 1.9 | 1.6 to 2.0 | +5.0 | +3.9 | 1.72 | 537 | 5 |
| 32 | 6.5 | 1.22 | 2.3 | 2.9 | 2.8 to 3.2 | +3.9 | +2.8 | 1.23 | 748 | -2 |
| 0 | 8 | 1.51 | 2.7 | 3.3 | 3.0 to 3.4 | +3.6 | +2.4 | 1.06 | 873 | -3 |
| 172 | 2 | 1.55 | 1.7 | 2.4 | 2.3 to 2.5 | +4.5 | +3.4 | 1.19 | 776 | 4 |
| 141 | 3 | 2.73 | 2.6 | 3.0 | 3.0 to 3.2 | +3.9 | +2.7 | 0.84 | 1102 | 4 |
| 110 | 4 | 4.17 | 3.8 | 4.2 | 4.0 to 4.3 | +2.7 | +1.5 | 0.53 | 1745 | 5 |
| 82 | 5 | 8.66 | 6.1 | 6.8 | 6.6 to 6.9 | +0.1 | -1.1 | 0.35 | 2618 | 11 |
| 51 | 6.5 | 12.9 | 7.7 | 8.4 | 8.0 to 8.6 | -1.6 | -2.7 | 0.35 | 2618 | 11 |
| 22 | 8 | 23.1 | 17.0 | 17.4 | 17.3 to 17.4 | -10.5 | -11.7 | 0.35 | 2618 | 15 |
| 30 | 8 | 62.2 | 38.6 | 39.8 | 39.0 to 40.4 | -32.9 | -34.0 | 0.35 | 2618 | 32 |

### OFDM-FM, 256 information bytes, data port, 5 kHz

"Same path" is dB of advantage at 90 percent over `afsk1200` on the same link (7.1 dB). "Best AFSK" is the advantage over the lowest AFSK figure of any decoder and path above (6.0 dB). A negative figure means OFDM-FM needs more signal.

| Format | Band, kHz | Rate, kbit/s | 50% | 90% | 90% by seed | Same path, dB | Best AFSK, dB | Air time, s | Goodput, bit/s | Signal shown, dB |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 192 | 1.5 | 0.25 | -1.1 | 0.3 | -0.5 to 0.6 | +6.9 | +5.8 | 9.28 | 199 | 1 |
| 160 | 2 | 0.35 | -0.5 | 0.6 | -0.1 to 0.9 | +6.5 | +5.4 | 6.82 | 270 | -1 |
| 128 | 3 | 0.55 | -0.6 | 0.0 | -0.1 to 0.6 | +7.1 | +6.0 | 4.53 | 407 | -3 |
| 96 | 4 | 0.74 | 2.3 | 2.9 | 2.8 to 3.1 | +4.2 | +3.1 | 3.34 | 551 | 2 |
| 64 | 5 | 0.93 | 2.3 | 3.0 | 2.8 to 3.4 | +4.2 | +3.1 | 2.64 | 698 | 0 |
| 204 | 1.5 | 1.13 | 0.9 | 1.9 | 1.8 to 2.1 | +5.2 | +4.1 | 2.60 | 710 | 5 |
| 32 | 6.5 | 1.22 | 2.3 | 2.9 | 2.8 to 3.1 | +4.2 | +3.1 | 2.11 | 873 | -2 |
| 0 | 8 | 1.51 | 2.7 | 3.1 | 3.0 to 3.3 | +4.0 | +2.9 | 1.76 | 1047 | -4 |
| 172 | 2 | 1.55 | 1.9 | 2.4 | 2.4 to 2.5 | +4.7 | +3.6 | 1.89 | 974 | 4 |
| 141 | 3 | 2.73 | 2.6 | 3.1 | 3.0 to 3.3 | +4.0 | +2.9 | 1.19 | 1552 | 4 |
| 110 | 4 | 4.17 | 3.8 | 4.2 | 4.0 to 4.3 | +3.0 | +1.9 | 0.88 | 2095 | 4 |
| 82 | 5 | 8.66 | 6.2 | 6.8 | 6.6 to 6.9 | +0.3 | -0.8 | 0.53 | 3491 | 10 |
| 51 | 6.5 | 12.9 | 7.7 | 8.4 | 8.2 to 8.5 | -1.3 | -2.4 | 0.35 | 5236 | 11 |
| 22 | 8 | 23.1 | 17.0 | 17.4 | 17.3 to 17.4 | -10.3 | -11.4 | 0.35 | 5236 | 15 |
| 30 | 8 | 62.2 | 38.8 | 39.8 | 39.2 to 40.8 | -32.7 | -33.8 | 0.35 | 5236 | 32 |

### Both at 3 kHz peak deviation (data port)

| Format | Info bytes | OFDM-FM 90% | `afsk1200` 90% | Advantage, dB |
|---:|---:|---:|---:|---:|
| 192 | 128 | 1.3 | 9.1 | +7.8 |
| 192 | 256 | 1.8 | 9.3 | +7.6 |
| 204 | 128 | 3.1 | 9.1 | +5.9 |
| 204 | 256 | 3.3 | 9.3 | +6.1 |

### Reading Part B

- The advantage comes from the low bit rates and from the error-correcting code. Above about 9 kbit/s the modem needs a stronger signal than AFSK, and repays it with speed.
- In the model, formats 96, 64 and 32 failed only because the header was not read, and format 0 mostly so. Their openings are on the full band. That is why they all need about 3 dB, and why some faster narrow formats need less.
- Format 224 (the 1 kHz band) needs more than format 192 and is slower. It cannot carry 256 bytes in one burst.
- Goodput counts one frame in one burst, with the lead-in, opening and header. A burst is at least 4 symbols, so the fast formats cannot show their rate on a single small frame. It does not count turn-rounds, reports or channel access.
- AFSK with a shorter TXDELAY would deliver more bit/s. It would need the same signal.
- "Signal shown" is what `pdn-ofdm` would print at about the 90 percent level, averaged over the bursts that decoded.

## Check against the bench

The bench figures are in [adaptation-protocol.md](adaptation-protocol.md), "What the bench has shown". Two Tait mobile radios were joined through attenuators. They were run by the prototype, not this library version, with the modem choosing the rate.

The model works in carrier-to-noise. To set it beside dBm needs a noise floor. `M0LTE.FmChannel` derives a 7.0 dB noise figure for a Tait TM8100 from its published 12 dB SINAD sensitivity (-121 dBm), assuming that corresponds to 5 dB carrier-to-noise. That gives a floor of -125.0 dBm in 16 kHz. The assumption could be wrong by a few dB. Nothing in the model was adjusted to fit the bench.

| Bench rate | Bench level | Bursts delivered | Model format, rate | Model 90% level, 256 bytes | The same in dBm |
|---|---:|---:|---|---:|---:|
| first contact, 0.25 kbit/s | about -125 dBm | reach, not a count | 192, 0.25 | 0.3 dB | -125 |
| 1.1 kbit/s | -124 dBm | 31 of 35 | 204, 1.13 | 1.9 dB | -123 |
| 4 to 5 kbit/s | -120 dBm | 46 of 71 (many collisions) | 110, 4.17 | 4.2 dB | -121 |
| 10 to 11 kbit/s | -118 dBm | 53 of 55 | 82, 8.66 and 51, 12.9 | 6.8 and 8.4 dB | -118 and -117 |
| 21 kbit/s | -108 dBm | 44 of 44 | 22, 23.1 | 17.4 dB | -108 |
| 62 kbit/s | -78 dBm | 509 of 511 | 30, 62.2 | 39.8 dB | -85 |

The order is the same and the levels agree within about 2 dB. The -78 dBm row is a strong-signal run, not a limit, so the model needing only -85 dBm does not disagree with it. The spacing between 1.1 and 0.25 kbit/s is 1.6 dB in the model and about 1 dB on the bench.

This agreement supports the model as a rough guide. It does not prove it: the bench levels are approximate, the formats used there may not be the ones listed, and the noise floor rests on an assumption. The bench did not measure AFSK, so the AFSK comparison is from the model alone.

## Run it again

Needs the .NET 10 SDK. From the repository root:

```sh
dotnet run -c Release --project tools/Sensitivity -- table                 # Part A, a few seconds
dotnet run -c Release --project tools/Sensitivity -- floor                 # the noise floor
dotnet run -c Release --project tools/Sensitivity -- reach --threads 10    # Part B, CSV, about 80 minutes
dotnet run -c Release --project tools/Sensitivity -- reach --only "ofdm-192|data-5k|128,afsk1200|data-5k|128"    # one or two lines
```

The 80 minutes is on a 12-core desktop processor. The CSV lists every point as level:decoded/sent. The same seeds give the same figures on the same machine. The tool is not in the solution, so ordinary builds and tests do not run it.
