# The trace

A station can say what it does and why, one short line at a time. It is for diagnosing a flow on the bench or on air: what was heard, what the path was judged good for, what was sent and told, what went unanswered, what was found and lost, and when the station may transmit.

The library writes the words, so every host prints the same ones. The host adds only where they go.

## Using it

```csharp
station.TraceLevel = TraceLevel.Detail;          // Flow until set
station.Trace += e => Console.WriteLine(e);      // "  12.34  Heard GB7RDG-1: 2 datagrams, signal 31 dB"
```

`e.Seconds` is the station's clock, `e.Level` says which level the line belongs to and `e.Text` is the sentence. `e.ToString()` writes the clock in a column seven wide, two spaces, and the text. The handler is called on the audio thread, as the other events are, and must not call the station.

Attach the handler before the host's first `AddOwnAddress` or `Send`. An address the host declared or sent from earlier is shown by its key until it is used again.

With no handler nothing is built or allocated for a line. With a handler at Flow, no Detail text is built. A handler that throws is ignored, so a faulty one cannot leave the station half-way through a change.

## Levels

- **Flow**: a line or two a burst. Enough to follow a conversation.
- **Detail**: Flow, and each measurement, each choice of rate and every decision about when to transmit. The format numbers appear here, in brackets.

## Names

An address the host has sent to or from is shown as its bytes when they are printable ASCII (`G4ABC-1`). Otherwise, and for an address known only from the air, it is `address 3fa2c1d0`, the four-byte key in hex.

A station is named by an address it is known by. When it has several, the one the host used most recently is used, and an address the host has used ranks above one it has not. A station with no address known is `station 17`, its on-air number. Station numbers are hidden from the host interface; this view is the modem's own, so they may appear.

Lines about the host's own act (a datagram refused, queued or dropped) name the address the host used. Lines about a station (heard, told, sent to) name the station.

## Reading a trace

The first station of a two-station run: two datagrams sent to S2 (the burst at first contact carries one, so two bursts go), the path reported good for 70.4 kbit/s, S2's own datagram heard, and the next datagram sent at the new rate.

```
   5.80  Sent 1 datagram to S2 at 0.25 kbit/s, 2.07 s on air, report asked for
   7.97  Channel clear: waiting to send 1 datagram to S2
   8.77  Sent 1 datagram to S2 at 0.25 kbit/s, 2.07 s on air, report asked for
  11.57  Told by S2: we can send at 70.4 kbit/s
  12.82  Told by S2: we can send at 70.4 kbit/s
  20.78  Heard S2: 1 datagram, signal 52 dB
  20.78  Path from S2 is good for 70.4 kbit/s
  21.85  Told S2 it can send at 70.4 kbit/s
  40.00  Sent 1 datagram to S2 at 70.4 kbit/s, 0.35 s on air
```

## The lines

Each line is a sentence fragment that starts with a capital and has no full stop. The clock is the station's: seconds on its sample clock. A line says what happened, and after a colon why. The same words mean the same thing every time, so a line can be searched for. The examples use GB7RDG-1 and G4ABC-1 for addresses; a line names a station or an address as described above.

### Receiving

| Level | Line | When |
|---|---|---|
| Flow | `Heard GB7RDG-1: 2 datagrams, signal 31 dB` | A burst for this station decoded. The signal is the mean quality of the burst across its carriers; it is left out when none was measured. |
| Flow | `Heard GB7RDG-1: 1 datagram to everyone, signal 28 dB` | A burst for everyone decoded. |
| Flow | `Heard GB7RDG-1: 1 datagram to everyone for G4ABC-1, signal 28 dB` | A burst for everyone decoded that asks for one address: the sender had not located it. |
| Flow | `Heard GB7RDG-1: 3 datagrams for station 17, signal 40 dB` | A burst for another station decoded. Nothing goes to the host; what it says of where addresses live is learned. |
| Flow | `Heard GB7RDG-1: no datagrams, signal 31 dB` | A burst that carried only news (where an address lives, what the path supports). |
| Flow | `Heard station 9 but could not decode it` | A burst was found and its payload did not decode, whoever it was for. When it was for this station, a report goes back (see Telling). |
| Flow | `Heard station 9: could not read what was in it` | A burst decoded and what it held makes no sense. Nothing is delivered and nothing learned. |
| Flow | `Heard GB7RDG-1: identified as GB7RDG, signal 33 dB` | Another station's identification decoded. |
| Flow | `Something else landed on the burst from GB7RDG-1: not used to judge the path` | The signal collapsed part-way or another burst began inside it. It follows the line for the burst. |
| Flow | `Dropped a burst from GB7RDG-1: decoding could not keep up` | More than four bursts were waiting to be decoded and the oldest was thrown away. The computer is too slow for the traffic. |
| Flow | `Lost a burst from GB7RDG-1: its start had left the buffer` | A burst was known of too late to be copied. A defence; real audio does not reach it. |
| Detail | `Header read but not used: a version this station does not know` | A header read and nothing was done with it. The reasons are listed under Reasons and kinds. |

### Measuring

| Level | Line | When |
|---|---|---|
| Flow | `Path from GB7RDG-1 is good for 70.4 kbit/s (was 54.9)` | What the path from a station supports changed. The first time, there is no "was". |
| Detail | `Probe from GB7RDG-1: 116 of 333 tones found, open to 3000 Hz` | A probe came behind the burst and was measured: how many of its tones were found, and the widest top edge they show the path passing. Nothing wider is recommended until a burst or a later probe shows more. |
| Detail | `Measured GB7RDG-1: signal 31 dB, estimate now 29.8 dB, margin 3 dB, path good for 70.4 kbit/s [format 31, measurement 5]` | A burst went into the estimate for the path. The brackets hold the format number, how many bursts have gone in, and, when they apply, "faster format 24 waits for a second burst" and "held to format 18 after a failure". "From the opening only" follows the name when the burst did not decode and only its opening was measured. |
| Detail | `Put the failed burst from GB7RDG-1 down to flutter: the margin widens by 4 dB` | A failed burst's row in the design's table: the receiver's classification, at Detail. The flutter row gives the margin term it widens by; the hit rows say nothing is held against the path. |
| Detail | `The burst from GB7RDG-1 arrived without its first 62 ms` | The start of the burst's opening was missing, by about this much: the sender's transmitter was not up when its lead-in ran out. The training symbols that did not arrive are left out of everything measured from the burst. |
| Detail | `Key-up lead from GB7RDG-1: 88 ms` | A decoded burst was timed against the carrier's edge: the carrier was up this long before the burst's first training symbol, as this receiver saw it. The edge is the radio's indication, or the receiver's audio going quiet. |
| Detail | `Key-up lead from GB7RDG-1: not measured` | The burst could not be timed: the station did not see the carrier arrive (it was already busy when the station started listening) or the edge was too far from the burst to be its own. |
| Flow | `Lead-in for GB7RDG-1 now 132 ms: it asked again after three answers` | Three times running the station asked for a report, this station sent it a burst, and the station then queried, on a path this station hears well and with no sign between that it heard this station: the start of this station's bursts is being lost there. The lead-in for that station grows by one symbol, 44 ms, to at most 300 ms, and is kept (docs/adaptation-protocol.md, "The Lead item and the lead-in"). |
| Flow | `Lead-in for GB7RDG-1 now 176 ms: heard again, with a step in hand` | After a growth, the first sign that the station heard this one (a report to it, or a reply to one of its bursts) adds one more step, so the lead-in is the first that worked and a margin. |
| Flow | `Lead-in for GB7RDG-1 now 72 ms: it measured 40 ms of lead` | The station sent back the lead it measured on this station's bursts (the Lead item). The lead-in becomes the key-up that shows and a 20 ms margin, from 72 to 300 ms. |

### Telling

| Level | Line | When |
|---|---|---|
| Flow | `Told GB7RDG-1 it can send at 70.4 kbit/s` | A report, or the prelude of a data burst, gave a station the rate its path supports. Said when the burst goes on air, the same moment as "Sent", and not before: a burst built and then taken back has told nobody. A burst that carries it says it only when it changed what the station was last told; a lone report is always said. |
| Flow | `Told GB7RDG-1 its burst was not decoded: it can send at 12.5 kbit/s` | A report that a burst from that station did not decode went on air (said as it goes on air). |
| Flow | `Told GB7RDG-1 that G4ABC-1 is here` | A station asked for one of the host's addresses and the answer went on air. |
| Flow | `Told by GB7RDG-1: we can send at 70.4 kbit/s` | A station told this one what it can send at. A lone report is always said; the prelude of a data burst only when it differs from what that station last told this one. |
| Flow | `Told by GB7RDG-1: our burst was not decoded, we can send at 12.5 kbit/s` | A station said it could not decode a burst of ours. The host is told too, and a Detail line says which datagrams. |
| Detail | `Owing GB7RDG-1 a report: its burst was not decoded` | A report is owed and will go when the channel allows. The reasons are listed under Reasons and kinds. Later lines about the same report keep the name it was owed under. |
| Detail | `Dropped the report owed to GB7RDG-1: the datagrams going to it carry the news` | A report was owed and data for the same station took the recommendation instead. |
| Detail | `No separate announcement of G4ABC-1 to GB7RDG-1: the datagrams going to it carry it` | The same for an announcement of an address. |
| Detail | `Told the host that its burst to G4ABC-1 was not decoded: 2 datagrams` | The host was given the hint that a burst was not decoded. |
| Detail | `Going straight on to GB7RDG-1 after the report: no random wait` | A report for this station was applied and it has traffic for the station that sent it. Its answer goes in the first slot, with no random wait. |
| Detail | `Going straight on to GB7RDG-1 after its datagram: no random wait` | This station was just sent a datagram and has an answer for the same station ready within a second: it goes in the first slot. |
| Detail | `Holding the answer to GB7RDG-1 0.15 s for the host's datagrams` | The answer to a station that just spoke goes straight on, but is not built yet: the host is given this long to hand over the rest of what it wants to send, so that it goes in one burst. Said once per turn, and again if a later hold is longer. After `Owing ... the path from it got worse` it is the report that is held: it rides on what the host sends, or goes alone when the time is up. |
| Detail | `Going straight on after the identification: no random wait` | This station's identification went first and the transmission that made it due, or the data that follows an announcement, goes straight after it. |
| Detail | `Holding all traffic until 14.62: GB7RDG-1 announced it goes on sending after its identification` | An older station's identification burst said it goes on sending for a while after the burst. Nothing goes until then, a lone report included. No current station sends the item. |

### Sending

| Level | Line | When |
|---|---|---|
| Flow | `Sent 3 datagrams to GB7RDG-1 at 70.4 kbit/s, 0.35 s on air, report asked for` | A burst went on air. The time on air counts the lead-in (the answer wait below does not). "Report asked for" is added when the burst asked for one. |
| Flow | `Sent 1 datagram to everyone for G4ABC-1 at 0.25 kbit/s, 1.4 s on air` | A burst for an address not yet located: it goes to everyone, at the slowest rate, with no answer waited for. |
| Flow | `Sent 2 datagrams to everyone at 0.25 kbit/s, 2.07 s on air` | A burst for everyone. |
| Flow | `Refused a 400 byte datagram for G4ABC-1: one burst carries 333 bytes at 0.25 kbit/s` | The host sent a datagram bigger than one burst carries now. The station never splits a datagram. |
| Flow | `Refused a datagram for G4ABC-1: queue full, 30.4 s on air waiting` | The queue for the address holds 30 s of traffic. |
| Flow | `Refused a datagram for G4ABC-1: no callsign set` | The host sent before giving the station its callsign. |
| Flow | `Dropped 2 datagrams for G4ABC-1: cancelled by the host` | The host cancelled queued datagrams. |
| Flow | `Dropped a datagram for G4ABC-1: no longer fits one burst at 0.25 kbit/s` | The rate fell after the datagram was accepted and one burst no longer carries it. |
| Flow | `Dropped a datagram for G4ABC-1: format 3 no longer fits the 11 kHz cap` | The host named the format for this datagram, and the cap was lowered, or a higher deviation measured, while it waited. A format that does not fit when the datagram is sent is refused then, with an exception. |
| Detail | `Queued a 30 byte datagram for G4ABC-1: 2 waiting` | The host handed over a datagram. The number is how many are waiting for that address. |
| Detail | `Chose 54.9 kbit/s for G4ABC-1 [format 29]: report said 70.4 kbit/s, 11.5 s ago` | The rate chosen for a burst, and why (the reasons are listed under Reasons and kinds). ", asking for a report" is added when the burst asks for one. |
| Detail | `Queue for G4ABC-1 is full: 30.2 s on air waiting` | The queue reached its limit. |
| Detail | `Queue for G4ABC-1 can take datagrams again` | A full queue drained below half. |

### Waiting for an answer

| Level | Line | When |
|---|---|---|
| Flow | `Owing GB7RDG-1 a query: ask 1` | A burst that asked for a report went unanswered. The station owes a query: a header-only burst that asks for a report. The number is how many queries have been sent to the station. |
| Flow | `Sent GB7RDG-1 a query: asking for a report` | The query went on air. |
| Detail | `Waiting up to 2 s for a query's answer from GB7RDG-1` | The query ended. The wait doubles each time, from 2 s up to a minute. |
| Flow | `No answer from GB7RDG-1 to the query: asking again, 2` | The query went unanswered within its wait. The next one waits twice as long. |
| Flow | `Heard from GB7RDG-1: the query was answered` | A report was heard from the station after a query (a lone report, or a data burst whose prelude gave a recommendation), so the path is there. |
| Flow | `Nothing heard lately from GB7RDG-1 with the full-band opening: recommending 5.34 kbit/s with a narrower one` | Five queries in a row went unanswered, or a query came from the station that opens narrower than it was asked to, and nothing has been heard from it in the last 30 s with the opening this station asked it to use. The opening may never have arrived, or the station may have been out of reach altogether. An opening that has worked before is left alone only until the station is heard again; one that has not, for ten minutes at first. The recommendation is the fastest format that opens narrower. Also said of the 3 kHz opening. |
| Flow | `No answer from GB7RDG-1 to 6 queries: sending its traffic again` | The query whose wait reached a minute went unanswered too. The station stops asking, and the datagrams held for that station go again. |
| Detail | `Waiting up to 6.96 s for an answer from GB7RDG-1` | A burst that asked for a report ended. The wait is 3 s plus twice the burst's time on air without its lead-in, so it is shorter than "Sent" suggests. |
| Detail | `Heard from GB7RDG-1 within the wait: no query needed` | The wait ran out and something had been heard from the station in time. |

### Addresses

| Level | Line | When |
|---|---|---|
| Flow | `Found GB7RDG-1` | An address the host has sent to was heard from a station. For an address the host has not sent to, the same line is Detail. |
| Flow | `Found GB7RDG-1 again` | An address that had been lost was heard again. |
| Flow | `Found GB7RDG-1 at station 9, was at station 5` | An address was heard from a different station than the one it lived at. |
| Flow | `Lost track of GB7RDG-1: not heard for 10 minutes, sending to everyone until it is heard again` | Ten minutes without a word from the station it lived at. |
| Flow | `Lost track of GB7RDG-1: station number 17 is now someone else, sending to everyone until it is heard again` | The station number it lived at now belongs to another station. |
| Flow | `Lost track of GB7RDG-1: station number 17 is in use by two stations, sending to everyone until it is heard again` | Two stations hold the number it lived at. That is not the number changing hands, and the line says which. |
| Detail | `Forgot station 9: not heard for 10 minutes` | A station was forgotten and none of the host's addresses lived there. The reasons are listed under Reasons and kinds. |

### The channel

| Level | Line | When |
|---|---|---|
| Flow | `Channel busy: waiting to send 2 datagrams to GB7RDG-1` | The channel turned busy with datagrams waiting for it (not when the station is itself sending). With several addresses waiting: "waiting to send 5 datagrams for 3 addresses". |
| Flow | `Channel clear: waiting to send 1 datagram to GB7RDG-1` | The channel turned clear and datagrams are still waiting out the clear time and the random wait. |
| Detail | `Channel busy: another station is sending` | The channel turned busy. The causes are listed under Reasons and kinds. With datagrams waiting, the Flow line above comes first. |
| Detail | `Channel busy: this station is sending` | The audio layer keyed a transmission. Said when it is keyed, not when it is granted: a request the audio layer refuses says nothing. |
| Detail | `Channel clear` | The channel turned clear with nothing waiting. |
| Detail | `Nothing came of the signal checked` | The channel turned clear after being busy only while candidates were checked, and none was a burst: noise, or a burst whose header would not read. Said in place of "Channel clear", after the Flow line if datagrams are waiting. |
| Detail | `Carrier from the radio: present` | The host's carrier indication changed. The three states are listed under Reasons and kinds. |
| Detail | `Hiss floor -33 dBFS at the top of the band` | The station has established a hiss floor from the top of the audio band and now hears carriers from the hiss going quiet. Said when the floor is first trusted, again when it has moved 3 dB or more (the receive level changed), and again if it becomes usable after it was not. |
| Detail | `Hiss floor -67 dBFS between 4 and 5 kHz` | The receiver's audio stops below 10 kHz (a handheld's speaker connector, a voice filter), and the station has found its hiss lower down and hears carriers there. Said when it is found, and again when it has moved 3 dB or more. |
| Detail | `No hiss floor: the top of the band is too quiet` | The top of the audio band is too quiet to establish a hiss floor and no band lower down will do (a squelched or quiet receiver), or the floor was given up because the receiver stopped giving the hiss it was read from: the station hears carriers by burst detection alone until it has one. |
| Detail | `Stopped holding for a carrier: quiet for 60 s` | A quieting lasted to its bound, and the station stopped holding the channel for it. At 60 s it gives the hiss floor up; it trusts the sense again after a second of the hiss back at the old level, or once it has read a floor afresh. On audio that stops below 10 kHz the bound is 20 s, then 5 s, until a burst has confirmed the floor; there the floor is kept, and the next carrier after the hiss is back is held for. |
| Detail | `Channel in the last minute: 12% busy, 4% us, 6% others, 2% unreadable; ten minutes: 8% busy, 3% us, 4% others, 1% unreadable` | The fixed interval for reporting how busy the channel has been. The shares are of the last minute and the last ten minutes, split into this station's own transmissions, other stations' bursts that were found and read, and the rest. |

### When to transmit

| Level | Line | When |
|---|---|---|
| Detail | `Asked to send datagrams: needs the channel clear for 0.8 s plus a random wait` | A request to transmit was made: ordinary traffic. What it is for is one of the kinds listed under Reasons and kinds. |
| Detail | `Asked to send a report: needs the channel clear for 0.05 s` | The same for a report, an announcement, an identification or an expedited datagram: the first slot. |
| Detail | `Drew a random wait of 0.9 s: slot 2 of 2, 0.9 s each` | A random wait for ordinary traffic was drawn for a request that just became ready: a whole number of slots, each the station's own time to notice a carrier. The wait is counted from the later of that moment and the channel being clear, so a station always waits its draw after deciding to send. |
| Detail | `Can send at 18.40 if the channel stays clear` | When the request at the head of the queue can go. |
| Detail | `Clear to send datagrams after waiting 1.2 s` | The request was handed to the audio layer to key. |
| Detail | `Held back datagrams: another station is sending` | A request handed over and not keyed was taken back. The causes are listed under Reasons and kinds. |

### Identity

| Level | Line | When |
|---|---|---|
| Flow | `Callsign set to M0LTE` | The host gave the station its callsign. |
| Flow | `Took station number 23` | The station took its on-air number. |
| Flow | `Told by the host that the last identification was 180 s ago` | The host said, before the first transmission, how long ago the station last identified. |
| Flow | `Sent identification as M0LTE, 2.07 s on air` | An identification burst went on air. |
| Detail | `Identification due: none sent yet` | An identification fell due: the station is about to transmit of its own accord, or has sent a lone report, and has not identified, or last did 15 minutes ago (or the interval the host set). The reasons are listed under Reasons and kinds. |
| Detail | `Sending identification first, before datagrams` | The identification goes ahead of the transmission that made it due. What it goes before is named as in "Asked to send" (the kinds listed under Reasons and kinds). A lone report is not made to wait: the identification follows it, with no line of its own. |

### Station numbers

| Level | Line | When |
|---|---|---|
| Flow | `Changed station number from 23 to 41: 23 is in use by another station` | The station heard a burst from its own number that it did not send. |
| Flow | `Changed station number from 23 to 41: told to move by another station` | A notice named this station. |
| Flow | `Station number 23 is in use by two stations: will tell the later one to move` | Two identifications with different ids came from one number within ten minutes. |
| Flow | `Station number 23 is in use by two stations: not telling, no callsign set` | The same for a station that cannot transmit. |
| Flow | `Station number 23 changed hands: forgetting what was known of it` | An identification with a new id came from a number after more than ten minutes. |
| Flow | `Told the station using number 23 to move` | The notice went on air. |
| Flow | `Heard a notice that the station using number 23 must move` | A notice from any station was decoded. |
| Detail | `Not sending a notice for number 23: another station sent it first` | A notice that was owed was cancelled because one was heard. |
| Detail | `Built burst discarded: it carries the old station number, building it again` | The station moved, or its cap or deviation changed so that the cap allows less, with something built and not yet on air. What was built and why it is built again are listed under Reasons and kinds. A report built and discarded has told nobody anything, so no "Told" line is said for it. |

## Reasons and kinds

Some lines take a reason, a kind or a cause from a short fixed list. These are the words, as the library says them.

- **Chose**: Why a rate was chosen (the end of a "Chose" line; the last is added when the burst asks for a report).
- **Request**: What a request to transmit is for ("Asked to send", "Clear to send", "Held back").
- **Cause**: Why the channel is busy, or why a request was held back.
- **Owing**: Why a report is owed.
- **Header**: Why a header was read and not used.
- **Forgot**: Why a station was forgotten when none of the host's addresses lived there.
- **Built**: What was built and is built again.
- **Discarded**: Why it is built again.
- **Due**: Why an identification is due.
- **Carrier**: The host's carrier indication.

| Group | Wording |
|---|---|
| Chose | `nothing known of them yet` |
| Chose | `no report from them yet, going by our own estimate` |
| Chose | `report said {rate} kbit/s, {age} s ago` |
| Chose | `address not located, first contact format` |
| Chose | `to everyone, first contact format` |
| Chose | `format named by the host` |
| Chose | `, asking for a report` |
| Request | `datagrams` |
| Request | `a report` |
| Request | `an announcement` |
| Request | `identification` |
| Request | `a notice of a number in use by two stations` |
| Request | `audio` |
| Cause | `this station is sending` |
| Cause | `the radio reports a carrier` |
| Cause | `a carrier is present, nothing decoded yet` |
| Cause | `another station is sending` |
| Cause | `a signal is being checked` |
| Cause | `another station has the reply turn` |
| Cause | `the station number changed, so it is built again` |
| Cause | `the cap now allows it less, so it is built again` |
| Cause | `the audio layer would not key it` |
| Cause | `another station is identifying` |
| Owing | `its burst was not decoded` |
| Owing | `the path from it got worse` |
| Owing | `it asked for one` |
| Owing | `it sent a query` |
| Header | `a version this station does not know` |
| Header | `a kind of burst this station does not receive` |
| Header | `it describes no burst` |
| Forgot | `not heard for 10 minutes` |
| Forgot | `its number is now someone else` |
| Forgot | `its number is in use by two stations` |
| Built | `burst` |
| Built | `report` |
| Built | `announcement` |
| Built | `identification` |
| Built | `notice` |
| Discarded | `it carries the old station number` |
| Discarded | `the cap now allows it less` |
| Due | `none sent yet` |
| Due | `15 minutes since the last` |
| Carrier | `present` |
| Carrier | `gone` |
| Carrier | `not available` |

## Things to know

- A burst's lines are made when its result is applied, which is a little after it ended (decoding takes time), so a burst heard at 20.35 can be reported at 20.78. The clock in a line is the clock when the station knew.
- A "Told" line (a lone report, a report that a burst was not decoded, an announcement of an address, or a recommendation riding on a data burst) is said when the transmission goes on air, the same moment as "Sent", and not when the burst was built. A burst built and then held back, taken back or built again says nothing until it is really sent, and says it once. A recommendation riding on a data burst is said only when it differs from what the station was last told. "Told by" is the same on the other side: a lone report is always said, the prelude of a data burst only when it differs from what that station last told this one.
- "Channel busy: this station is sending" is said when the audio layer keys the transmission. A request it refuses says nothing, and shows as "Held back".
- "Sent" is stamped when the burst goes on air and its time on air is the burst's length, lead-in included, as the host's `Transmitted` event counts it. The answer wait is counted from the end of the burst and does not include the lead-in.
- Nothing is said twice. The reason a line has is in the line, or in the line directly before it. A query's count goes up by one each time it is asked again.
- A handler that throws is ignored: the station carries on as if it had returned, so a faulty handler cannot leave it half-way through a change. A handler that calls the station gets `InvalidOperationException`, as from any other event.

### Occupied bandwidth

| Level | Line | When |
|---|---|---|
| Flow | `Occupied bandwidth capped at 11 kHz` | The host set the occupied-bandwidth cap. |
| Flow | `Occupied bandwidth cap removed` | The host took the cap away. |
| Flow | `Occupied bandwidth cap of 11 kHz is unverified: assuming 5.85 kHz peak deviation at full scale until the transmitter is calibrated` | The first burst was built under a cap: the figure is worked out from an assumed deviation, not a fresh measurement: 5.85 kHz, or the last figure measured if that was higher and has grown old. Said once for each setting of the cap, and again when a figure grows old. |
| Flow | `No sounding to GB7RDG-1: it does not fit the 8.5 kHz cap at 12 kHz deviation` | A sounding was due and even one step of its tone is too wide. It is looked at again in a day, or when the cap or the deviation changes. |
| Flow | `Occupied bandwidth cap of 11 kHz is verified: 5.2 kHz peak deviation at full scale from calibration` | A calibration arrived: the cap's limits are worked out again in measured kHz and verified, and announced. Said once for each calibrated figure. |
| Flow | `Occupied bandwidth cap of 11 kHz may not hold: deviation is 12.75 kHz or more, turn the transmit audio down` | A calibration arrived with the highest figure it can carry, so the transmitter may deviate further than the cap allows for. |
| Detail | `Drive 6 dB clamped to 3 dB by the 11 kHz cap in the 1.5 kHz band` | A burst was rendered below its format's own drive because the cap leaves its band less room. |

### Adaptive drive

| Level | Line | When |
|---|---|---|
| Detail | `Drove the burst to GB7RDG-1 2 dB over its format as a trial` | A trial burst went out one decibel over the advice. |
| Detail | `Drove the burst to GB7RDG-1 1 dB over its format on the advice of its station` | A burst used the drive the far station advised. |
| Detail | `Drive trial from GB7RDG-1 at 1 dB: it measured 0.9 dB against the bursts either side` | A trial burst was compared with the decoded bursts before and after it. |
| Flow | `Told GB7RDG-1 to use 2 dB more drive: two trials gained at least 0.9 dB` | Two trials each gained, so the advice rose. |
| Flow | `Told GB7RDG-1 to use 0 dB more drive: a failure held against the path took one decibel back` | A failure held against the path took one decibel of advice back. |
| Detail | `Stopped asking GB7RDG-1 for 2 dB more drive: two trials gained only -0.1 dB` | Two trials did not gain, so that drive is barred for a while. |
| Detail | `Advise GB7RDG-1 to use 1 dB more drive` | The advice for a neighbour's drive changed. |
