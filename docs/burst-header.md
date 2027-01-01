# Burst header

Every burst starts with a 55-bit header that names the format of the rest: which tones, which modulation and code, and how many symbols. A receiver needs no configuration, and the two stations hold no agreed state. This page describes header version 1, released in 0.9.0 and unchanged in 0.10.x; while the library is 0.x the on-air format may still change.

Bit ranges and number ranges are inclusive. A tone's "bin" is its index in a 2048-point transform at 48 kHz.

## Purpose

- **Nothing to keep in step.** A sender may change format on any burst, and the receiver follows because the header says so. There is no handshake to lose and no session to restart.
- **Every transmission measures the channel.** Any station that reads the header knows who sent the burst and how it was sent, so it can measure the path from that sender whoever the burst was for.
- **The destination is in the header.** If the payload fails, exactly one station knows the failure is its to report.
- **A header alone is a complete burst.** Reports and queries are an opening and a header with no payload.

The header has the same fields and the same code on every burst, but it is not one fixed waveform. It is sent in one of three openings, on the full band, up to 3 kHz or up to 1.5 kHz, so that it stays on tones the path carries. A receiver does not know in advance which one is coming and looks for all three.

## Burst structure

In time order: silence (the lead-in), training symbols, header symbols, payload symbols, then a probe if the header says one follows. The training and header symbols together are the opening.

A sounding has a stepped tone at its own fixed level in place of payload symbols. Its format is always 416 and its destination is one station ([The sounding burst](adaptation-protocol.md#the-sounding-burst)).

| Parameter | Value |
|---|---|
| Sample rate | 48000 Hz, real audio |
| Transform | 2048 points |
| Cyclic prefix | 64 samples, a copy of the symbol's last 64 |
| Symbol, with prefix | 2112 samples, 44 ms |
| Tone spacing | 23.4375 Hz |
| Carriers | 333: carrier 0 is bin 9 (211 Hz), carrier 332 is bin 341 (7992 Hz) |
| Lead-in | 4224 samples (88 ms) by default; a station learns 72 to 300 ms for each neighbour |
| Level | everything after the lead-in, up to any probe, is scaled together to an RMS of 12.8 dB under full scale plus the format's drive (extra level for the slower formats: 0, 3 or 6 dB), then clipped at 0.95 of full scale. Full scale is a sample value of 1.0, so 12.8 dB under it is an RMS of 0.229 |

The sender's occupied-bandwidth cap may hold the drive lower than the format's own.

### The three openings

A burst with a payload opens the way its format's top edge says ("Format number", below).

| Opening | Last payload bin | Carriers | Training symbols | Header symbols | Header time | Whole opening | Coded header bits |
|---|---|---|---|---|---|---|---|
| Full band | over 128 | 333 (bins 9 to 341) | 1 | 1 | 44 ms | 88 ms | 666 |
| Up to 3 kHz | 65 to 128 | 120 (bins 9 to 128) | 3 | 2 | 88 ms | 220 ms | 480 |
| Up to 1.5 kHz | 64 or lower | 56 (bins 9 to 64) | 6 | 4 | 176 ms | 440 ms | 448 |

An opening always starts at bin 9, even when the payload starts higher.

A report has no payload, and its format field is advice to the other station, so the field does not say how the report itself opens. It opens as the sender's data to that station would, and at that data's drive. The one exception is the last query before a station gives up asking, which may open one step narrower. A sounding opens as first contact does (format 416, below).

### Training symbols

The training is a table of six rows of 333 values, 0 to 3, in [`link-training.txt`](../src/M0LTE.OfdmFm/Tables/link-training.txt). Value q is the point exp(j(pi/4 + q pi/2)). An opening sends the first 1, 3 or 6 rows, one row a symbol, each cut to the opening's carriers.

The table can be generated. For each row, start x at the row's seed; for each carrier in turn, step x = 1664525 x + 1013904223 (modulo 2^32) and take the top two bits of the new x.

| Row | 0 | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|---|
| Seed | 101710 | 201498 | 300006 | 400043 | 500011 | 600014 |

To check a generator: row 0 begins 2 3 1 2 2 1 0 2 3 2 0 3 0 1 0 0.

The header symbols have no pilots. Every carrier of the opening carries header bits, and the training is the only reference.

### Level of the opening

In a burst with a payload, the training and header points are multiplied by the square root of (payload carriers / opening carriers), so every symbol of the burst has the same power. In a report they are not.

### The probe

When "probe follows" is set, six more known symbols (264 ms) come straight after the burst's last symbol, for the receiver to measure the audio band with. They run from bin 9 up to the highest bin the sender's cap permits a probe, bin 341 with no cap. Each tone has the power of a tone in a full-band symbol at 0 dB of drive, whatever the burst's own level. The phases are in [`link-probe.txt`](../src/M0LTE.OfdmFm/Tables/link-probe.txt). A receiver that does not use the probe must still count it in the burst's length.

## Header fields

Fields are sent in this order, each most significant bit first. Bit 0 is sent first.

| Bits | Field | Width | Meaning |
|---|---|---|---|
| 0 to 1 | Version | 2 | 1. Value 3 is an escape meaning "a longer version field follows"; 0 is the retired 51-bit header |
| 2 to 4 | Burst type | 3 | 0 data, 1 report, 2 identification, 3 sounding; 4 to 7 are spare |
| 5 to 10 | Sender | 6 | the sending station's number, 1 to 63; 0 is not valid |
| 11 to 16 | Destination | 6 | the station it is for, 1 to 63, or 0 for everyone |
| 17 to 27 | Format | 11 | the payload's format, 0 to 2047. In a report, the format recommended to the destination; a query, or the answer to one, from a station with nothing to recommend carries 416 |
| 28 | Probe follows | 1 | 1 when a probe comes after the last symbol. Never set on a sounding |
| 29 to 34 | Length | 6 | payload symbols divided by 4, so 0 to 252 symbols. In a report, 0 |
| 35 to 38 | Burst number | 4 | see below |
| 39 to 54 | Check | 16 | CRC-16 over bits 0 to 38 |

**The check** has polynomial 0x1021 and starts at 0xFFFF. It runs over the 39 bits one at a time in the order sent, with no padding to bytes, nothing reflected and nothing inverted at the end.

**The burst number** depends on the burst type:

- **Data and identification:** a 4-bit number, which also goes into the seed of the payload's scrambler with the sender and destination. It is one count over both types, up by one with each burst, and it wraps.
- **Report:** four flags.

  | Value | Flag |
  |---|---|
  | 8 | "failed": your last burst reached me and I could not decode it |
  | 4 | "report wanted": send me a report. A report with this set is a query |
  | 2 | "not held": the failure is not held against the path |
  | 1 | spare, sent as 0 and ignored |

- **Sounding:** the number of steps in the tone, 1 to 7. A sounding's length field is the tone's length rounded up to a whole number of four symbols.

**Station numbers** are not callsigns. Each modem picks its own number, and two that pick the same one sort it out over the air ([station numbers](station-numbers.md)). The callsign goes in the payload of an identification burst: type 2, destination 0, in the first-contact format.

### Worked example

A data burst from station 1 to everyone in format 416, no probe, 20 payload symbols, burst number 3:

| Field | Value | Bits |
|---|---|---|
| Version | 1 | 01 |
| Burst type | 0 | 000 |
| Sender | 1 | 000001 |
| Destination | 0 | 000000 |
| Format | 416 | 00110100000 |
| Probe follows | 0 | 0 |
| Length | 5 (20 symbols) | 000101 |
| Burst number | 3 | 0011 |
| Check | 0x3352 | 0011001101010010 |

Packed into bytes, first bit at the top of the first byte and one zero bit at the end, that is `40201a00a666a4`. It is one of the frozen vectors in [`headers_v1.json`](../tests/M0LTE.OfdmFm.Tests/Vectors/headers_v1.json), which has over 400 headers, and coded bits for 60 cases in each opening.

## Coding and modulation

1. **The code** is one block of the 5G NR LDPC base graph 2 (3GPP TS 38.212, clause 5.3.2, Table 5.3.2-3, set index 4) at lifting size 9. It has 42 rows and 52 columns. The entries are in [`header-ldpc-bg2-set4.txt`](../src/M0LTE.OfdmFm/Tables/header-ldpc-bg2-set4.txt) as row, column and V; the shift is V mod 9.
2. **The input** is 90 bits: the 55 header bits, then 35 filler zeros. They are bits x[0] to x[89] of the codeword.
3. **The parity** is x[90] to x[467]. For every row r of the base graph and every i from 0 to 8, the exclusive or of x[9c + ((i + s) mod 9)] over the row's entries (column c, shift s) is 0.
4. **The bits sent** are x[18] to x[54], then x[90] to x[467]: 415 bits. The first 18 bits and the fillers are never sent. Read them in order, and start again from x[18] when they run out, until the opening's 666, 480 or 448 coded bits are filled.
5. **The mapping** is QPSK, two bits a carrier, from the lowest carrier up, one header symbol after another. The first bit of a pair is the real part and the second the imaginary part: 0 is -1/sqrt(2) and 1 is +1/sqrt(2). This is the opposite sign to 5G's own QPSK.
6. **The waveform:** the point for bin k goes in bin k of the transform and its conjugate in bin 2048 - k. An inverse transform gives 2048 real samples, and the last 64 go in front as the prefix.

There is no interleaver and no scrambler on the header. Both belong to the payload.

For the example above the coded bits begin, in hexadecimal, `68 02 99 9a 96 47 7c dc`. They begin the same way in all three openings, which differ only in how far they read.

| Opening | Coded bits | Sent twice | Header bits per coded bit |
|---|---|---|---|
| Full band | 666 | 251 | 0.083 |
| Up to 3 kHz | 480 | 65 | 0.115 |
| Up to 1.5 kHz | 448 | 33 | 0.123 |

### How far it reads

The mean signal to noise ratio on the opening's tones at which nine headers in ten are read, in simulation with the burst's start known ([header reach](dev/header-reach.md)). The ranges cover drives of 0 to 6 dB. "Rising" is noise that rises with frequency, as an FM receiver's does.

| Opening | White noise | Rising noise |
|---|---|---|
| Full band | -3.8 to -3.4 dB | -8.7 to -8.3 dB |
| Up to 3 kHz | -4.3 to -3.9 dB | -6.3 to -6.0 dB |
| Up to 1.5 kHz | -4.2 to -4.0 dB | -4.8 to -4.4 dB |

The header reads well below what a fast payload needs, but not below every payload. For first contact and the slowest formats the header gives out first. In the wide bands that sets the floor: the slowest formats with tops of 4, 5, 6.5 and 8 kHz all need about the same signal, because what stops them is the header ([sensitivity](sensitivity.md)).

## Format number

A format number is three fields, and all 2048 numbers are defined:

number = 512 x low edge + 32 x top edge + rung

| Field | Bits | Values |
|---|---|---|
| Low edge | 2 | 0 to 3: first bin 9, 13, 17, 21 (211, 305, 398, 492 Hz) |
| Top edge | 4 | 0 to 15: last bin 341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42 (named 8, 6.5, 5.75, 5, 4.5, 4, 3.5, 3, 2.75, 2.5, 2.25, 2, 1.75, 1.5, 1.25 and 1 kHz) |
| Rung | 5 | 0 to 31: information bits a tone in each symbol, eta = 0.2 x 46.5^(rung/31), from 0.2 to 9.3 |

The edges are defined by bin. The frequencies are names.

Everything else follows:

- **Payload carriers:** last bin - first bin + 1, every bin between the edges, 22 to 333 of them.
- **Constellation:** 1 bit a tone when eta is under 0.4; otherwise the smallest of 2, 4, 6, 8 and 10 bits with eta / bits no more than 0.8, or 10 when none is.
- **Code rate:** eta / constellation bits. The payload has its own LDPC family, not the header's code.
- **Drive:** 6 dB when eta is 2.5 or less, 3 dB when it is 5 or less, otherwise 0.
- **Opening:** full band for tops 0 to 6, up to 3 kHz for 7 to 12, up to 1.5 kHz for 13 to 15.
- **Information bits in a burst:** eta x carriers x payload symbols, rounded down to a multiple of 8. The payload's 32-bit check is included.
- **Rate:** eta x carriers / 44 ms. This is the payload alone, without the lead-in and opening.

| Rungs | Modulation | Code rate | Drive |
|---|---|---|---|
| 0 to 5 | BPSK | 0.20 to 0.37 | 6 dB |
| 6 to 16 | QPSK | 0.21 to 0.73 | 6 dB |
| 17 to 20 | 16-QAM | 0.41 to 0.60 | 6 dB |
| 21 to 22 | 16-QAM | 0.67 to 0.76 | 3 dB |
| 23 to 25 | 64-QAM | 0.58 to 0.74 | 3 dB |
| 26 to 27 | 256-QAM | 0.63 to 0.71 | 0 dB |
| 28 to 31 | 1024-QAM | 0.64 to 0.93 | 0 dB |

An implementation should take the 32 values of eta from the table in [`StandardFormats.cs`](../src/M0LTE.OfdmFm/StandardFormats.cs), so that rounding cannot give a different number of bits.

**Format 416** is the first-contact format: low edge 0, top edge 13 (1.5 kHz), rung 0. It has 56 carriers from 211 to 1500 Hz, BPSK at code rate 0.2, 6 dB of drive and 0.25 kbit/s. Identification bursts use it too. 46 formats with fewer tones are slower still. The fastest, format 31, is 70.4 kbit/s.

There is no field for channel width. A station with an occupied-bandwidth cap keeps to formats that fit it and tells its neighbours its limits in the payload ([occupied bandwidth](occupied-bandwidth.md)).

## Receiver procedure

Only the transmitted signal is fixed. This is what the library's receiver does, and another may do it differently.

1. **Find the burst.** For each of the three openings, filter the audio to the opening's band and correlate it with the opening's training waveform, normalised by the energy under it. A peak counts when it is over the larger of 0.18 and 7 times the running median of the correlation, and stands highest within a symbol either side.
2. **Place the window.** Read from 20 samples before the start found. That is inside the prefix, and a late start costs far more than an early one. This is for the header. For a format at 3 dB of drive or less, the station then reads the payload from 0, 10, 20 or 30 samples early, whichever measures the opening best.
3. **Estimate the channel.** Average the training symbols, each multiplied by the conjugate of its known point, and smooth across 11 carriers. What is left over gives the noise on each carrier, as a median across 25.
4. **Correct the timing of each header symbol.** Try delays from -12 to +12 microseconds in quarter-microsecond steps, take the one that leaves the carriers nearest to QPSK points, refine it twice from the phase slope across the carriers, and carry it on to the next symbol.
5. **Decode.** Add the soft values of repeated bits, hold the fillers at a known zero, and run up to 30 iterations of normalised min-sum.
6. **Check.** The CRC alone decides. A header whose check passes is accepted even if the LDPC decoder did not converge.
7. **Use the fields.** The format and length give the tones, constellation, code and exact length of the burst. The sender, destination and burst number seed the payload's scrambler. A data or identification burst must have the opening its format names; if not, it is refused.

| What arrives | What the station does |
|---|---|
| The check fails | Drops the candidate. If its peak was at least twice the threshold, and the radio gives no carrier indication, it treats the channel as busy for the length of the opening and one second more |
| A version it does not know | Uses no other field. Holds the channel for one second, renewed by each such header. It does this only once its noise estimate has about 5 s of audio |
| A burst type it does not know, in version 1 | Holds the channel for the opening, the length the header names and any probe |
| A sender of 0, a data or identification burst whose opening is not its format's, or an identification burst to one station | Treats it as it treats a failed check |
| A sounding with a field it does not accept, such as a format other than 416 | Holds the channel for the opening and the length the header names |
| A good header and a payload that fails | If the burst was for this station, and it has a format to recommend, it sends a report with "failed" set |

There is no case for an unknown format number, since every number means something.

## Versioning and status

- **The version field stays at the front of every header, in the same place for good.** It changes only when something every station must parse changes: the header's layout, the training or the meaning of the base formats.
- **Most additions need no new version.** There are four spare burst types, and a 16-bit capability word in the payload for optional features.
- **The on-air format may still change while the library is 0.x.** Run the same release at both ends of a link. 0.9.0 and later cannot talk to 0.8.x, which had the 51-bit header.
- **Status:** the 55-bit layout dates from 23 December 2026 and the fourth header symbol of the 1.5 kHz opening from the day after. Both were released in 0.9.0. The modem is in trial on real radios.

## References

- [Adaptation over the air: the protocol](adaptation-protocol.md): the payload, scrambler, interleaver, reports and the rules that choose a format. "What a burst carries, in full" is the part to read next.
- [What an opening must carry for its header to be read](dev/header-reach.md) and [Modelled sensitivity](sensitivity.md): the measurements.
- Source: [`BurstHeader.cs`](../src/M0LTE.OfdmFm/BurstHeader.cs) and [`BurstHeaderCodec.cs`](../src/M0LTE.OfdmFm/BurstHeaderCodec.cs) (fields), [`BitCrc.cs`](../src/M0LTE.OfdmFm/BitCrc.cs) (check), [`HeaderCode.cs`](../src/M0LTE.OfdmFm/HeaderCode.cs) (code), [`BurstGrid.cs`](../src/M0LTE.OfdmFm/BurstGrid.cs) and [`BurstRenderer.cs`](../src/M0LTE.OfdmFm/BurstRenderer.cs) (waveform), [`StandardFormats.cs`](../src/M0LTE.OfdmFm/StandardFormats.cs) (formats), [`BurstFinder.cs`](../src/M0LTE.OfdmFm/BurstFinder.cs) and [`HeaderReader.cs`](../src/M0LTE.OfdmFm/HeaderReader.cs) (receiver).
- Tables: [`link-training.txt`](../src/M0LTE.OfdmFm/Tables/link-training.txt), [`link-probe.txt`](../src/M0LTE.OfdmFm/Tables/link-probe.txt), [`header-ldpc-bg2-set4.txt`](../src/M0LTE.OfdmFm/Tables/header-ldpc-bg2-set4.txt).
- Test vectors: [`headers_v1.json`](../tests/M0LTE.OfdmFm.Tests/Vectors/headers_v1.json). Each header's fields are version, type, sender, destination, format, payload symbols and burst number. The last 20 coded cases for each opening are random bits, not valid headers. Coded bits are padded with zeros to a whole byte. No vector's field list covers "probe follows". The other header files in that folder (`headers.json`, `header_code_vectors.json`, `header_read_vectors.json`) are for the retired 51-bit header.
