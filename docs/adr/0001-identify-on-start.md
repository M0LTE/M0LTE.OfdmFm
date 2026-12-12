# ADR 0001: Identify once on start

Status: proposed, 12 December 2026. Awaiting Tom's decision.

## Context

Today a station transmits nothing until its host asks it to. `SetIdentity` gives it a callsign, but the first identification burst goes only ahead of the first transmission of its own accord (docs/station-design.md, "Step 7 as built": "an idle station never keys to identify").

So a node that starts and has nothing to send is invisible. Its neighbours do not know its callsign, its station number and id, or its capability word, and in particular not its "measures soundings" flag. That costs:

- **Calibration waits for traffic.** A neighbour sounds a station only after hearing its flag, and only when the channel has been clear for 30 s with nothing queued. A silent station is never sounded, so its first real exchange runs cold, and the sounding then competes with that traffic instead of using the idle time before it. Goal 4 counts acquisition and calibration against delivered performance; goal 14 wants acquisition to need nothing in advance.
- **Number clashes surface late.** A restarted station has a new station id. If it takes the number it had before, the Clash that moves it comes only after its first identification, which today is in front of its first traffic.
- **Hosts cannot see the network.** `Identified` is the only way a host learns who is on the channel. A quiet node is not in anyone's heard list.

The pieces needed for "not recently" already exist. The host keeps the time of the last identification (it writes it down at `ModemSent` with kind `Identification`) and gives it back after a restart with `SetLastIdentification`. pdn-soundmodem does this already (`OfdmFmStationHost`). The library does no I/O and has no wall clock, and that stays true.

## Decision

A station identifies once, shortly after it is given its identity, unless it has identified within the identification interval.

1. **When.** The start-up identification falls due 30 s after `SetIdentity` is accepted, plus a random 0 to 30 s drawn from the station's seeded source, on the sample clock. The hold-off lets the receive estimate settle and lets the station hear the channel before it keys. The jitter spreads stations that start together, for example after a power cut. A station that is given no audio never keys, because the sample clock does not move.
2. **Not recently.** At that moment the ordinary rule decides: if an identification started within the identification interval (from `SetLastIdentification` or from one sent since), nothing is owed and nothing is sent. "Recently" is the existing interval, not a new setting.
3. **How it goes.** As ordinary traffic: the ordinary clear time and a drawn number of slots, not the first slot that an owed identification takes today. It is not urgent, and it must not crowd traffic already on the channel. It raises `IdentificationDue` and `ModemSent` with kind `Identification` as any identification does, so the host records it and may add its Morse by its own policy.
4. **Satisfied by any identification.** If the station identifies for any other reason first (it sends data, a report is followed by one), the start-up identification is not sent.
5. **Once per start.** It is a single event per `Station` instance. The "idle station never keys" rule still holds for the periodic identification: no timer repeats it.
6. **Persistence stays with the host.** The callsign is the host's configuration and is given at every start. The time of the last identification is the host's record, given with `SetLastIdentification` before the start-up one falls due. No store interface is added to the library.
7. **No setting.** Every station does this. A host that must not transmit on start does not give an identity until it may.

## Considered and not chosen

- **A host-supplied store interface in the library.** It would let the library read and write its own memory (last identification, and later its own deviation figure or station id). It breaks the rule that the library does no I/O, and the only value needed today already has a working contract. Revisit if more state needs to survive a restart.
- **Answering a newcomer's identification with one's own.** It would let the newcomer learn its neighbours' flags as fast as they learn its. On a busy channel every station answers at once: a burst of identifications for each start. Not now.
- **Sounding on start.** A sounding is addressed to one flagged neighbour. The start-up identification is what lets neighbours decide to sound; the station itself sounds by the existing rules.
- **A switch to turn it off.** Few settings is a goal. Withholding `SetIdentity` already keeps a station silent.

## Consequences

- One extra burst (about a second) per start, after at least 30 s, and none if the station identified within the interval.
- A host that does not persist the last identification sends one burst per restart. A crash loop shorter than 30 s sends nothing. pdn-soundmodem persists already.
- Neighbours learn a new station's callsign, number, id and flags before any traffic, so soundings, Calibration and any Clash happen in idle time.
- The station already keys unattended (reports, soundings, calibration bursts), so this adds no new class of unattended transmission. The host answers for its licence as it does today.
- It changes when a station transmits with no change to the API, so it goes out in its own release with a clear note to operators.
- docs/station-design.md "Step 7 as built" and the README's identification paragraph change to say so.
