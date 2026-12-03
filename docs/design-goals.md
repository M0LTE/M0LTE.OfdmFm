# Design goals

Agreed between Tom (M0LTE) and Claude on 2026-12-02. These are the goals the modem's design and every change to it are judged against.

## What it is for

1. **Fast, reliable data over ordinary FM radios.** Each pair of stations, and each direction between them, uses the fastest rate that gives reliable communication. An adaptive OFDM modem that sits in a radio's audio path (mic or data input, speaker or discriminator output), so existing amateur FM equipment carries data far faster than 1200 or 9600 baud AFSK, with no change to the radio.
2. **Real use by real people, not a lab result.** It is meant to run on real nodes (pdn-soundmodem, a packet.net node in one process) and talk to other operators' stations.
3. **The hard case is the point.** It must work on a poor, narrow, sloping path (the FT-450D data port, a weak 6 m path), not only between two good radios on a bench.

## How it behaves

4. **It fits itself to whatever it is given.** It uses the hardware and path available as well as possible, learned, never hand-tuned. Rate, band edges, drive and deviation, lead-in, opening: all learned.
5. **Separately in each direction between each pair of stations.** A's transmitter into B's receiver is a different path from B's into A's, and neither is assumed from the other.
6. **The audio band is learned, not chosen from steps.** Fixed bands (2, 3, 5 kHz and so on) are a stage on the way, not the goal. Ultimately the modem learns the audio bandwidth each direction actually passes, its low and high edges, and uses all of it, wherever those edges fall. Like the rest of the radios' characteristics it changes rarely for a given link partner and direction, so it can be learned deliberately and kept.
7. **Settings are few** (see 23). The occupied-bandwidth cap exists because licences and band plans limit emissions, which the modem cannot learn; everything about the radios and path is measured.
8. **Radios and settings change rarely.** So learning can be slow and deliberate (calibration, sounding) and done outside the host's traffic; it does not need to chase second-by-second changes. Signal level and interference do change quickly; the radios' audio does not.
9. **Get data flowing as soon as the transmitter is stable.** Lead-in at or under 20 ms, set by measurement, not a guessed TXDELAY.
10. **Mostly on its own channel, but polite and tolerant.** It is expected to run mostly on a channel of its own, while being reasonably polite to other traffic and reasonably tolerant of it. Share fairly and lose little: Carrier sense (from the radio where it can tell us, from the audio where it cannot, from burst detection as the last resort), a random wait, turns for the station just spoken to, cheap queries before assuming the worst, and never slowing down because of somebody else's interference.
11. **Receiver arrangements:** unsquelched audio is required (squelched audio is not supported: it adds complexity in a tricky area for no gain); filtered or flat (discriminator) audio; with or without a carrier indication; and an SDR tap at RF or IF, which gives unprocessed IQ.

## On air

12. **Compatibility later, not now.** It is in development and change is cheap, so the on-air format may be broken freely for now. When others start to use it, the header features already designed for versions and capabilities are used to keep stations interoperating.
13. **It identifies, sparingly.** In-band identification, not excessive: about once per 15 minutes of active operation. Morse identification present but very sparse: at most once an hour. No Morse tail.
14. **It stays within its occupied bandwidth and does not splatter.** Peak handling, drive and band choices are judged against the cap.

## How it is built

15. **A library first, hosts second.** The modem components ship as NuGet packages with no coupling to any one host: someone should be able to plug them into a sound modem of their own design without re-implementing the waveform or the link layer. pdn-soundmodem is the home for sound-card modems; packet.net is an AX.25 and application stack that may run pdn-soundmodem's core in process (NuGet) or call it out of process, perhaps across a network. The library itself: M0LTE.OfdmFm is a single-threaded state machine on a sample clock with no I/O, so every behaviour is deterministic and testable, and so another language can implement it later from the docs.
16. **Proven by construction, measured over seeds, never by luck.** Tests build the failing case, use the sample clock, never pick seeds; behaviour changes are judged on eight seeds, before and after.
17. **Cheap enough for a Raspberry Pi.** No allocation on the receive path, real-time on a Pi 4.
18. **Safe to leave transmitting.** PTT always released, no stuck key-ups, bounded transmissions.
19. **Not only AX.25.** AX.25 is one protocol it carries; IP is another already discussed, and others should be anticipated.
20. **Do not re-implement what AX.25 already does.** Although not coupled to AX.25, the modem does not duplicate concepts AX.25 already provides (connections, retransmission, sequencing, flow control); it provides what the link layer cannot know, and leaves the rest to it.
21. **The modem drives the link layer's tuneables.** It gives accurate signalling for timer starts and ends and sets window size, response time and everything a bpq32.cfg port section or the KISS parameters would normally fix, automatically and dynamically to suit conditions.
22. **Optional link-layer compression,** worth considering.
23. **Settings:** the occupied-bandwidth cap, the callsign, and a fixed rate for testing. Nothing else.
24. **A full public specification, eventually:** a protocol specification, papers and test vectors, for a later second implementation whose details do not matter yet.
25. **KISS last.** Native integration (packet.net in process) first; a KISS adapter only as a compatibility shim.
26. **Open source, AGPL.**

## Not a goal

- **HF and ionospheric paths.** That is the MS110D modem and its STANAG link layer.
