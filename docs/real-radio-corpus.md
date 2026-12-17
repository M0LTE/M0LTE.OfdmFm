# Real-radio captures for the tests

The design goals put replayable real-radio captures in acceptance (goal 22), and the eight fixed seeds are a regression gate, not proof of reliability. `RealRadioCorpusTests` replays a corpus of short captures, each cut around one burst from a recording made on real radios, and holds the library to what the sending station's log says went out: the burst found, its header read, the datagram decoded or not, and its length and a fragment of its text. The library at 0.5.5 is the baseline: a burst that decodes today must keep decoding, and a burst that fails today is recorded as failing so that a change which decodes it shows.

The corpus is 19 clips, 4.1 MB in all, at 48 kHz, 16-bit mono, in `tests/M0LTE.OfdmFm.Tests/Recordings/real-radio/`. Each clip has 0.5 s of lead-in before its burst and 0.9 s after it, so the detector has the frame it needs, and no more. The recordings come from a two-station field trial on 6 m and from a public web receiver's IQ tap in the same area. They are described here by their path and their radio behaviour, never by where they were or who was there.

## The recordings these were cut from

| Recording | Length | What it holds |
| --- | --- | --- |
| narrow data port, one ladder | 1500 s | one identification and sixteen datagram bursts, 160 to 180; about 4 to 5 dB signal and a receiver key-up attack |
| flat discriminator on IQ, one ladder | 520 s | one identification and eighteen datagram bursts, 160 to 191; about 18 to 23 dB signal |
| flat discriminator on IQ, three bands, reduced drive | 960 s | thirty-two datagram bursts, 180 and 184 to 126 and 84 to 93; two sends of each rung |
| flat discriminator on IQ, three bands, full drive | 960 s | the same three bands at full drive; the ceiling is format 122 and one of the two 189 sends |
| one-way run | 330 s | one identification with its Morse tail and ten datagrams at 192 |

The clips are cut by the burst's first sample as the library finds it in the whole recording, not by a time read off the sending station's clock, which runs on a different clock. The expected text and format come from the send log; the baseline comes from the whole recording's measured replay.

## What each clip is

| Clip | Path | Format | kbit/s | Baseline | What it pins |
| --- | --- | --- | --- | --- | --- |
| `unlike-160` | narrow data port, 2 kHz top, key-up attack, sloping path | 160 | 0.35 | decoded | the lowest rung, at 4 to 5 dB signal |
| `unlike-174` | the same | 174 | 1.98 | decoded | the measured ceiling of that path |
| `unlike-175-ok` | the same | 175 | 2.24 | decoded | the first of two marginal sends |
| `unlike-175-fail` | the same | 175 | 2.24 | failed | the second send of the same rung |
| `unlike-176-fail` | the same | 176 | 2.54 | failed | a rung above the ceiling |
| `unlike-180-fail` | the same | 180 | 4.17 | failed | two rungs above, plain SNR short |
| `flat-160` | flat discriminator on IQ, lower SNR | 160 | 0.35 | decoded | the lowest rung through a wide receiver |
| `flat-184` | the same | 184 | 6.84 | decoded | the measured ceiling on that path |
| `flat-188-fail` | the same | 188 | 11.22 | failed | above the ceiling |
| `flat-191-fail` | the same | 191 | 16.28 | failed | well above it |
| `full-188` | flat discriminator on IQ, transmitter at full drive | 188 | 11.22 | decoded | the 2 kHz band at full drive |
| `full-122` | the same | 122 | 18.43 | decoded | the best rate measured on the trial |
| `full-189-a` | the same | 189 | 12.70 | failed | the boundary, first send |
| `full-189-b` | the same | 189 | 12.70 | decoded | the boundary, second send |
| `full-190-fail` | the same | 190 | 14.38 | failed | one rung above the boundary |
| `full-90-fail` | the same | 90 | 23.33 | failed | the 5 kHz band, the wide failing case |
| `oneway-192` | one-way run, quiet path | 192 | 0.25 | decoded | a datagram at the first-contact format |
| `oneway-ident` | the same | 192 | 0.25 | identified | an identification burst, no datagram |
| `toprate-62-fail` | two Tait radios on the bench, 28 to 32 dB, 1024-QAM | 30 | 62.2 | failed | the top rung with a fast fade inside the burst: the opening measured 5.8 dB of GMI margin, and the last two payload symbols fell 5 to 7 dB below the first two while the audio level and the clock stayed put |

The expected text is a fragment of the sent datagram, enough to identify it, with the sender's own prefix and any callsign left out, and the byte count is the one the send log gives. That is so that the capture, the manifest and the test name no site and no callsign. `manifest.csv` in the same directory has the same fields for a reader adding a clip.

The reasoning behind the baselines is the trial's own measured replay: the narrow path's 174 at 1.98 kbit/s, the flat IQ path's 184 at 6.84, the full-drive 122 at 18.43, and the failing rungs just above each. These are not simulated seeds. Nothing was transmitted to make a clip; the recordings were replayed offline.

## The earlier bench fixtures

The captures the tests already carried remain part of the corpus and are replayed by `BenchRecordingTests` and `OpeningAttackTests`: two open-channel noise excerpts, a burst and identification in noise, an identification whose sender clock moved during the key-up, and the short ladder cut that pins a failed burst's opening. They are about 5.3 MB and are not repeated here.

## How to add a clip

1. Record at 48 kHz, 16-bit mono, one burst to a clip. Leave 0.5 s of lead-in and 0.9 s after the last sample; the detector's frame step is 77 ms, and the header read and payload need the samples after the burst.
2. Name it for its path and its format, not for a site, a station or a callsign. Put it in `Recordings/real-radio/`.
3. Take the format, the datagram's length and a text fragment from the send log. Take whether the header read from the receiver's log or from replaying the whole recording, not from a decoder run on the clip alone.
4. Add a `Capture` row to `RealRadioCorpusTests` and a line to `manifest.csv`. Run `dotnet test` and confirm the result. If the clip decodes where the baseline says it fails, the test fails on purpose: say what changed and move the baseline in the same commit.
5. Keep the total modest, a few megabytes. A clip of 2 to 4 s is normally enough.
