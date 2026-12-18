# Adaptation over the air: the protocol

Status: a design record, agreed 2026-11-24, brought into line with the prototype later that day, and again on 2026-11-26 after the first runs over weak and changing paths. For packet-net/pdn-soundmodem#830 (part of packet-net/pdn-soundmodem#829): Tom read it, commented (a version number and feature flags, the FM capture effect, a check against the flows of AX.25 2.3) and agreed the nine choices listed under "Decided". A prototype was then built to it, run in simulation and run on two real radios (packet-net/pdn-soundmodem#833), and the rules changed in a number of places: "Changed since it was agreed" lists every one. It was run on the bench from about -78 to -124 dBm, and over a path that drops, is cut and comes back (packet-net/pdn-soundmodem#834); not yet with more than two stations (packet-net/pdn-soundmodem#835). The burst's remaining details (the opening, the two codes, the interleaver) were written down on 2026-11-26, and the document moved to this repository with the code the same day. The code is here under `src/M0LTE.OfdmFm/`: the transmit side, the receive arithmetic and the adaptation rules, pinned to the prototype by the test vectors. The live station receives from a continuous audio stream and judges the channel busy or clear (docs/station-design.md, steps 1 to 4) and sends what a host gives it, the lone reports of this document and its own identification (steps 1 to 7), and no mode in pdn-soundmodem uses the modem yet. Step 8 of the station put three stations, the capture effect (an assumed model, not a measurement), a hidden station, interference part-way through a burst and a path cut among three through the station in simulation: the findings are in docs/station-design.md, "Step 8 as built". Issues are tracked in packet-net/pdn-soundmodem (packet-net/pdn-soundmodem#837 to packet-net/pdn-soundmodem#840 cover the rest).

This says how two stations with the adaptive OFDM-FM modem find and keep the best rate for the link between them, with nothing passing between them but the radio. The sections down to "Who measures, who decides" give the design in a few minutes; the rest is what to build from.

## What is already true

Measured on the bench (two Tait TM8110s with internal sound card boards, through attenuators):

- **Every burst says what it is.** It opens with silence, training and a short header that names its sender, its format and its length, behind a 16-bit check (the header's fields are set out below). A receiver that has been told nothing finds the burst, reads the header and decodes the payload.
- **There is a ladder of standard formats.** Measured, it runs from about 65 kbit/s at a strong signal to 0.25 kbit/s at about -125 dBm; the list itself (packet-net/pdn-soundmodem#831, provisional) goes a little past both ends. The header reads further down than any payload.
- **A receiver measures the channel from every data burst it hears**, carrier by carrier, and from that can say which standard format the link would carry with a given margin.
- **Two stations have found their rate by these rules** with nothing between them but the radios, from cold, in three or four bursts ("What the bench has shown", near the end).

Two things follow that shape the whole protocol.

1. **There is nothing to keep in step.** A sender may change format on any burst and the receiver decodes it, because the header names it. No handshake, no session, no agreed state that can go wrong.
2. **Every transmission sounds the channel for everyone who hears it.** A station learns the quality of the path from each neighbour from every data burst that neighbour sends, to anyone.

## The idea in one paragraph

The receiver decides. Each station keeps, for every neighbour it hears, the fastest standard format it could currently receive from them. It tells the neighbour that format whenever it transmits to them, and in a very short burst of its own when it has nothing else to send and the neighbour needs to know. A sender uses the format it was last told, grows cautious as that goes stale, and falls back to an estimate from its own listening when it has been told nothing.

## Who measures, who decides

- **The receiver measures and recommends.** It has the picture carrier by carrier; sending that picture back would cost far more than sending its conclusion. The recommendation is one format number (8 bits).
- **The sender obeys, and may go slower.** It never goes faster than it was told. It may go slower for its own reasons: a small payload that fits a short robust burst, traffic for several stations at once, or a recommendation it no longer trusts.

## How the receiver arrives at a recommendation

For each neighbour, from every data burst of theirs whose header it reads, whoever the burst was for. Three things are kept: an estimate of the path, a margin, and the recommendation. They are brought up to date in that order after each burst.

### The estimate of the path

One figure of quality for each carrier, in decibels, held as a full-band burst at full drive would show it.

1. **What is measured.** A burst whose payload decoded is measured on the carriers its payload used, with every symbol now known: an accurate figure. A burst whose payload failed is measured on the carriers of its opening, from the training and the header: a coarse one. A burst that something else came on top of (see Loss, below) is not measured at all. The prototype measures data bursts only; a lone report is read and not measured.
2. **Through the peak limit.** The robust formats are driven into the sender's peak limit: the drive is part of the format (see the format number, below). The limit's own distortion is no part of the path, and it is known exactly, because the limit did the same arithmetic to the same samples at the sender. So the receiver of a decoded burst rebuilds every symbol as it left the limit and measures the burst against that. Measured against the burst as built, the limit's distortion reads as noise on the path, and a robust burst undersells the path by many decibels (the figures are under "What the bench has shown"). This makes the limit part of the burst format: the whole burst after its opening silence is scaled so that its root mean square level is 12.8 dB under full scale at full drive, and higher by the format's drive, and is then clipped at 0.95 of full scale (packet-net/pdn-soundmodem#837 is where the exact arithmetic belongs). The opening of a failed burst is measured the same way, against what the limit left of it. The limit's scale is set by the whole burst, which the receiver does not have when the payload failed, so it works the limit on the opening alone, which is built to the same level as the payload.
3. **A common footing.** A format on fewer carriers puts more power on each, and one driven harder has that much more. From every figure take off 10 log10(all carriers / carriers the measured part used) plus the format's drive, in decibels. The measured part is the payload for a decoded burst and the opening for a failed one.
4. **Folding it in.** A failed burst's figures first have 3 dB taken off them: one or a few symbols of opening, read at a level that failed, are coarse and tend to flatter. Then compare the new figures with the estimate, each averaged over the carriers that have an estimate and were measured.
   - **more than 2 dB under the estimate:** the path has got worse, and that is believed at once. The new figures replace the estimate on every carrier measured, including any that had none, and the estimate on every other carrier comes down by the same average amount, since what was known of those is from before. This holds for a failed burst too.
   - **Otherwise, from a decoded burst:** on each carrier measured, the estimate becomes half the old figure and half the new, in decibels. A neighbour's first three measurements count in full, since there is no history worth averaging with, and so do the first three after a gap of more than 30 s without a measurement of that neighbour. A carrier with no figure yet takes the new one. The carriers the burst did not measure then move by the same average amount as the ones it did, up as well as down: a station brought down to a narrow format is sent nothing that measures the rest of the band, and would otherwise never learn that it had come back.
   - **Otherwise, from a failed burst:** nothing. A failed burst's own measurement is believed only where it says the path is worse; one that measures well is the margin's business. The one exception is a failed burst none of whose carriers has an estimate, as with a new neighbour's first: its figures (less the 3 dB) are taken as they are.
5. **Carriers never measured.** A narrow burst says nothing about the carriers above its band. For the recommendation they are filled in from the top of what was measured: the median of the seven carrier positions ending at the highest one measured (fewer near the bottom of the band), which are always measured ones because every format measures an unbroken run of carriers from the bottom of the band, falling 20 dB for each decade of frequency above the highest (as FM noise does), less 3 dB of caution.

### The band the path carries

The receiver also learns, separately for each direction, the widest standard band the path carries. The band narrows on a step confirmed by two measured bursts and may widen by one standard band on proof: the carriers above it, measured from openings that already reach there, within 8 dB of the passband on three decoded bursts running. A later burst that decodes cannot undo a step by itself, and a burst that does not reach the band above says nothing either way. The 8 dB reach sits below the 14 dB narrowing rule, so a path between the two is left alone and the band cannot chase it. [`band-fitting.md`](band-fitting.md) has the rule and its measurements.

The test is a step, not a tilt. The top of each standard band is the median of the upper half of its carriers in the burst just measured, and the passband level is the median over 0.5 to 2.5 kHz. The band is the widest one whose own top is within 14 dB of the passband, provided the band above it was measured, is at least 3 dB below the passband, and falls away from it by at least 6 dB. The standard bands are less than an octave apart, so a receiver's FM noise tilt of about 6 dB an octave steps 2 or 3 dB a band and never qualifies; a filter's corner does. A weak signal is low across every band alike and leaves the band where it was, because the level it is measured against is its own. A burst that does not reach above a band says nothing about it, so a narrow burst never narrows the band; only one that reaches past the edge can. The proposal is held as a candidate until a second measured burst, at least 2 s and no more than a minute later, agrees within one standard band; the narrower band is taken. A burst that fits the learned band or a wider one drops the candidate. A low cut is found the same way at the bottom: a lowest carrier 15 dB below the passband, followed by one within 12 dB of it, says where the band starts, and it too takes two agreeing bursts, within 100 Hz, with the lower edge taken.

The shape is taken from the burst just measured, not from the running estimate: the estimate mixes decoded payloads with the coarse openings of failed ones, and a step between the two is not a property of the path. A burst that fails still measures the carriers of its opening, and those figures now reach the estimate even on carriers never measured before (#886), so a wide burst that fails at the top is how the receiver first measures where the band ends; a second burst that agrees takes it.

Formats wider than the learned band are left out of the recommendation altogether, however good the level, because no format above the band can be heard. Formats narrower than it are still compared by rate and margin: the band is a ceiling, not a choice.

### The margin

M, per neighbour, steered by results. It starts at 3 dB.

- A payload that decodes lowers M by 0.01 dB, to no less than 0.
- A payload that fails at a format no faster than the current recommendation (or before there is one) raises M by 0.5 dB, to no more than 12, unless the failure is put down to something else on the channel (see Loss).

That settles where about one burst in fifty fails.

### The classification of a failed burst

A failed burst is not all the same. The receiver measures every symbol of the burst, and the pattern of the misses says what happened. It puts the failure in one row of the design's table (`docs/channel-sharing.md`, "Telling them apart"):

- **Sudden:** the quality collapsed at some point and did not come back. Nothing is held against the path.
- **Isolated symbols:** one to three symbols in the payload are far worse than the rest. Nothing is held against the path.
- **Flutter:** the payload's misses rise or fall across the burst by more than a factor of two between its first and last third, or the path's steadiness term is over 3 dB with the opening not weak. Nothing is held against the path; the flutter term, learned from decoded bursts, already widens the margin the format is chosen with.
- **Hit at start:** the opening is not weak, the format failed at no faster than one that decoded within the last 30 s, the five bursts before it decoded running, and no hit at the start has been let off since two last decoded running. Nothing is held against the path. A format that fails behind a good opening more often than that is too ambitious (M0LTE.OfdmFm#123).
- **Weaker path:** the opening's median carrier, measured across the band, is more than 2 dB under the estimate. The estimate follows it at once and the margin rises, as for a failed burst today.
- **Too ambitious:** the opening is not weak and the format has not been shown to work. The estimate moves and the margin rises, as they do today.

The list is the order. The hit rows are tried before the weaker path, so a burst with a few bad symbols is not put down to the path, and flutter is tried before the path rows. The weaker path and too ambitious rows move the estimate and the margin; the flutter and hit rows leave both alone, and the report carries the "not held" bit so the sender does not hold the failure against the path either. The flutter term is an exponential average of how far the smoothed estimate's mean moved between decoded bursts, in decibels. It is part of the margin the format choice uses, not of the public margin figure. The thresholds are starting values and are stated with the code in `LinkAdaptation.Classify`.

Two failures in a row put down to flutter or isolated symbols, with nothing decoded from the neighbour between them, are let off; the third is not. It skips the flutter and hit rows and falls to the weaker path or too ambitious row, so the margin rises and the cap steps down a rung. Without this a format that keeps failing so would keep being recommended, because neither row changes anything (packet-net/pdn-soundmodem#998, 2 December 2026). A decoded burst, or a failure held against the path, starts the count again.

The row is also what the Detail trace says: "Put the failed burst from GB7RDG-1 down to flutter: the margin widens by 4 dB" (`docs/trace.md`).

### The recommendation

1. For each standard format, work out the margin the estimate leaves it: how far the estimate could fall, on every carrier alike, before the format's carriers between them no longer carry what the format asks of them. The format is credited with its own power on each carrier (the footing above, the other way round). How many bits a carrier carries at a given quality belongs with the format list (packet-net/pdn-soundmodem#831).
2. Take the fastest format whose margin is at least M, which is no faster than the cap (below) if there is one, and no wider than the band the path carries (above). Formats are compared by their rate, across bands; of two with the same rate, the one with more margin. If no format has M, take the most robust.
3. **Step down at once.** If that format is no faster than the current recommendation, or there is none yet, it becomes the recommendation, and anything waiting (next) is dropped.
4. **Step up only on two bursts running.** A faster format waits. If the next burst also supports something faster than the recommendation, the slower of the two becomes the recommendation: it is the one both bursts supported. (If the two have the same rate, the newer one is taken.)
5. **A new neighbour's first three measurements may raise the recommendation at once**, and so may the first three after a gap of more than 30 s without one. Without this, and with the estimate moving by halves, a link from cold climbs a staircase.

### After a failure: the cap

When a payload fails, and the failure is not put down to something else on the channel, the receiver recommends nothing faster than the format one rung slower than the one that failed (as "One rung slower" is defined under "The format number": in the 1 kHz band's lowest rungs that can be the band's bottom rung itself), in whatever band and whatever it measures, until two bursts running from that neighbour have decoded. A further failure can lower the cap and never raises it. This is separate from the margin: the margin moves half a decibel at a time, and a measurement that still looks good after a failure would otherwise send the sender straight back to the format that had just failed.

## How the recommendation gets back: the report

Two ways, the same content: the recommended format (8 bits), and one bit saying "your last burst reached me and I could not decode it".

- **Riding on traffic.** Every burst addressed to one station begins its payload with a two-byte prelude that carries the sender's recommendation for the destination (laid out under "The payload, the scrambler and the check", below). A station with nothing to recommend yet, as at first contact, marks the prelude as giving none. So wherever traffic flows both ways, as it does under AX.25 with its acknowledgements, reports cost nothing extra. The prototype never sets "failed" in a prelude: a failure is always reported alone and at once.
- **By itself, as a header with no payload.** The burst type says "report", and the header's format and burst-number fields carry the recommended format and the failed bit. It is the shortest burst the modem can make (silence, training, header: under 0.2 s on the full band) and the most robust, since a header reads below any payload. A burst opens in one of three ways: on the full band, or, for the formats that keep to the low carriers, on the carriers up to 3 kHz or up to 1.5 kHz only, with a longer opening. A receiver looks for all three. A lone report opens the way the reporting station's own data to that neighbour would, and at the same drive (by the sender's rules below), so it reaches as far as that data does: about 0.3 s on the carriers up to 3 kHz and half a second on those up to 1.5 kHz.

**When a station sends a report by itself:**

- at once, when a payload addressed to it failed to decode, whatever the cause, provided it has a recommendation to give. A station that has none, because nothing has yet been measured from that neighbour, gets from the rules a report with no format, and the modem sends nothing;
- when the sender asked ("report wanted") and the burst decoded. The rules never read that flag; acting on it is for whatever drives the station: anything the host sends in the first slot carries the report in its prelude, and the modem sends it alone once that slot has passed with nothing going back;
- at once, when a burst addressed to it decodes and its recommendation for the sender drops, on that burst, to below what the sender was last told (in a prelude or a lone report);
- otherwise not: a recommendation that has only risen waits for traffic to ride on, or for the sender to ask;
- never for a burst addressed to everyone, or to another station. Those are measured all the same.

A report waits for the addressee's turn after a data burst addressed to one station. That bounded turn covers the verdict's application (up to a frame step, 77 ms), so a report owed for a burst addressed to the station is usually built after the verdict and says what the verdict says. The edge the report's wire form cannot settle remains: a report built before a newer burst's verdict is applied still says "failed" about the older burst, and the sender's hint names the newer burst. The turn makes this rare; it can still happen if the report is delayed past the addressee's turn. If it is ever seen, the fix is to keep the previous burst's tags and attribute the report to the latest burst whose verdict is applied, option C in the #984 comment.

"The first slot" is the one AX.25 already reserves for acknowledgements after a frame (its priority acknowledge, section 6.4.3). When a burst fails there is no acknowledgement to come, so the slot is free for the report. When it decodes, the slot carries the report on a drop if one is due, and otherwise belongs to the layer above. Lone reports are the only thing the modem itself puts in that slot.

**After a lone report**, the turn belongs to the station it was for, as after a data burst to that station: it may answer or send its own data in the first slot, and the reporter and every station that read the report hold their traffic for the answer window and the time to notice the answer (packet-net/pdn-soundmodem#986, #826, 29 November 2026). In the prototype the reporter went straight on with its own data and the station that heard the report left the channel clear for about a second first; at a short lead the two could key together when that second ran out. In the prototype no data burst goes out until the channel has been clear for 0.8 to 1.2 s, drawn afresh each time so that the two stations do not wait alike. It is a rule for two stations with a made-up host, and it sits outside AX.25's priority rule, which keeps ordinary frames out of the first slot. What a shared channel needs after the first slot is not designed yet.

## How the sender chooses a format

For each neighbour the sender holds the last report received and when, how many queries it has sent since anything was heard from them, and how many data bursts it has sent them since it last heard anything at all from them. A burst that asked for a report and went unanswered does not change the format it sends at: the next thing sent to that neighbour is a query, and until it is answered nothing long goes to that neighbour.

| What it has | What it sends at | "Report wanted" |
|---|---|---|
| A report less than 30 s old | the recommended format | clear |
| A report 30 s old or more | the recommended format, one rung slower for each whole 30 s of the report's age (one at 30 s, two at 60 s). Ageing stops at the estimate in the next row (or at the first-contact format if there is none), and does not start at all if that estimate is faster than the report: the sender is never faster than it was told | set |
| No report, but it has heard the neighbour | its own recommendation for the opposite direction if it has one, otherwise the fastest format its estimate supports with the margin (the cap after a failure does not enter), then two rungs slower | set |
| Nothing at all | the first-contact format (packet-net/pdn-soundmodem#835) | set |

**"Report wanted" is also set:**

- when two data bursts have gone to the neighbour since anything at all was heard from them: a data burst of theirs to anyone, decoded or not, or a report to this station. A path that dies outright is then noticed in two bursts, without waiting 30 s for the report to go stale. In traffic that goes one way it makes the sender ask on every third burst, which is the only way the rate rises there;
- on a datagram the host asked it for through the host interface (packet-net/pdn-soundmodem#822), for a host with no acknowledgements of its own. Not in the prototype.

Asking costs the far end a burst of a fifth of a second on the full band, and up to half a second on the narrow openings.

### The query, when a burst goes unanswered

A burst with "report wanted" set asks the far station for a report. If no header at all is heard from that station within the answer wait (3 s plus twice the burst's airtime), the burst may never have been heard, or its report may have been lost. The sender does not assume the worst and does not step down a rung or more. It sends a **query**: a report header with the "report wanted" bit set and no payload, the same kind of burst as a lone report and the shortest the modem makes. It asks the far station for a report, and the answer is an ordinary report.

- **Answered.** The path is there. The answer carries a fresh measurement, the sender uses it, and the lost burst is not counted against the path. Traffic carries on at what the answer supports.
- **Not answered.** The query is repeated after a wait that doubles each time: 2 s, 4 s, 8 s, 16 s, 32 s and then a minute, each retry with a spread of up to a second, different for each station and each retry, so that two stations that fall silent together do not keep asking in step and colliding. Nothing long is sent to that station while a query is owed. Datagrams wait in the queue and expire as they always do, and the host is told as it always is. The first wait is longer than a header's round trip and shorter than the 30 s a datagram may wait in the queue, so a live path is found again before its traffic expires; the ceiling is the same minute after which a neighbour's report is stale, so a dead path is not queried for ever.
- **Given up.** The query whose wait reached the minute, the sixth, is the last. If it too goes unanswered the station stops asking and the datagrams held for that station go again, at the format the rules choose, asking for a report as the rules say. A dead path costs six queries over about two minutes and then nothing until the host sends again; an older station that ignores the query bit, and answers the next data burst's request, has its traffic held for those two minutes and not until its address is forgotten (packet-net/pdn-soundmodem#998, 2 December 2026).

A query carries the sender's recommendation for the destination in its format field, as any report does. A station that has nothing to recommend yet, because it has never decoded a burst from the neighbour, carries the first-contact format instead: the receiver cannot tell it from a measurement, and the format the station would send at describes the other direction (packet-net/pdn-soundmodem#998). The same goes for the answer to a query. A station running an older version of the library ignores the "report wanted" bit (the header's spare bits are ignored on receipt) and so does not answer; the sender tolerates that by asking again and, after the sixth query, by sending its traffic again, which is why the bit is safe to add without a version negotiation. A station that receives a query answers with a report in the first slot, as it does for any burst that asks for one.

This replaces the earlier three-silences rule. There is no step down to the slowest format on repeated silence, and no forgetting of addresses after three silences. Addresses are still forgotten after ten minutes unheard and when a station number changes hands. The pure rules class (`LinkAdaptation`) still carries the three-silences model and its recorded prototype vectors; the station no longer calls it, and the rule it describes is not used on the air.

The modem now sends queries by its own decision. Apart from those, it never sends anything again by itself: the rules choose the format for the next thing the host hands it, which after a loss is whatever the layer above sends to recover.

## Loss, collisions and the capture effect

An FM receiver takes the stronger of two signals and suppresses the weaker. So two stations transmitting at once do not look like a collision at the receiver:

- **The other station is stronger.** The receiver is captured by it. If that happens part-way through, the wanted burst's header was read and then its payload turns into something else. If it happens from the start, the wanted burst is never seen at all.
- **The other station is weaker.** The wanted burst is still the one received, with the weaker signal as added noise. A dense format needs 30 dB or more and can be spoiled by an interferer too weak to notice; a robust format rides over it.

What the receiver can tell, and what it does:

| What it sees | What it concludes | What it does |
|---|---|---|
| A header, a payload that fails, and no sudden change part-way | the path cannot carry this format | reports "failed", with its new recommendation; takes the burst's measurement, raises M and sets the cap, each by its rule above |
| A header, a payload that fails, and quality good at the start and falling suddenly part-way | something else came on the channel | reports "failed" with the recommendation unchanged; takes no measurement; M, the cap and the count of bursts decoded running do not move |
| Nothing | nothing | nothing: it cannot report what it did not hear |

"Suddenly" has a test. Each symbol has a mean squared miss from its constellation points, in units of the noise expected (the noise measured on the opening; the opening's own symbols are measured against the known symbols). The failure is sudden when some point splits the payload's symbols into an earlier part of at least two symbols and a later part of at least three, and the later part's median miss is over three times the largest of: the earlier part's worst symbol, the opening's median miss, and 0.5. A payload of fewer than six symbols is never judged sudden. A clean burst's symbols scatter, more so on a quiet path, where the sender's own peak limit and not the noise sets each symbol's miss; another burst coming on makes every later symbol worse than anything the burst showed before. The same test is applied to a burst that decoded: one judged sudden is not measured.

A burst whose header read always gives a measurement from its opening, so a failure is either sudden or it is not: there is no third case. The prototype does not look for another burst's training inside the one it is receiving; the sudden fall is the only sign it uses.

And the sender:

- **"Failed", with a slower format:** use it. The sender's rules never read "failed" in a report.
- **"Failed", format unchanged:** the same format again for whatever comes next. Going slower would make the burst longer and the next overlap more likely.
- Both come to one rule, which is all the prototype's sender has: use the format the report gives. It does not look at the failed bit.
- **No report at all** when one was due, which is when the burst had "report wanted" set: the burst may never have been heard (captured from the start, or the station gone), or the report was lost. Another burst from the neighbour that is not for this station extends the wait by its airtime, up to twice the original wait, because the neighbour is busy and cannot answer yet; after that the query is owed. The sender sends a query to that station and asks again, doubling the wait each time, up to a minute, and stops after the sixth. The format it sends data at is not changed by the loss: when the query is answered, the answer carries a fresh measurement and the sender carries on at what it supports. A query never moves M, which is the receiver's alone.
- **A query answered** is a report that gives a recommendation, so it clears the count of queries outstanding. A prelude that gives no recommendation is word from the neighbour but not a report, so it does not clear it, and nor does a data burst whose payload did not decode. (Until packet-net/pdn-soundmodem#998 the station cleared it on any header addressed to it.)

A report is a header, the most robust thing the modem sends, so it gets through over a weaker overlapping signal that would spoil data. How much weaker an interferer must be for each format to survive has not been measured on these radios; packet-net/pdn-soundmodem#835 needs a third station and should measure it.

## What each end remembers, and for how long

- **As a receiver, per neighbour:** the estimate, how many measurements have gone into it and when the last one did, M, the current recommendation and any faster one waiting, the cap and the count of bursts decoded running, what the neighbour was last told, and the transmit limits it last announced.
- **As a sender, per neighbour:** the last report and its age; how many queries have been sent and whether one is outstanding; the count of bursts sent since anything was heard; the neighbour's capability word; the lead-in for it, which, alone of all this, outlasts the ten-minute silence below and goes only when the number changes hands ("The Lead item and the lead-in").
- **All of it is dropped, both roles together, once the neighbour has gone unheard for more than ten minutes**, hearing being a data burst of theirs to anyone, or a report to this station. It is dropped the next time the rules are given the time for that neighbour: on hearing a burst or a report from them, or on choosing a format for them. Notes that carry no time (that a recommendation went in a prelude, that a burst was sent, that an asked-for answer did not come) drop nothing.
- **Nothing is negotiated**, so nothing has to survive a restart. A station that restarts knows nothing, uses the cold rules, and is told what it needs within one exchange. The other end notices nothing.
- The two directions of a link are entirely separate. Each has its own estimate, margin and format.

## What a burst carries, in full

### Version, burst types and feature flags

Three separate ways for the protocol to grow, so that the expensive one is rarely needed.

- **Version: 2 bits at the front of every header, in the same place for good.** It changes only when something every station must parse changes: the header's layout, the training, the meaning of the base formats. This document is version 0. Value 3 is kept as an escape meaning "a longer version field follows", so the field cannot run out. A station that reads a version it does not know decodes nothing more of that burst and treats the channel as busy for as long as it hears signal.
- **Burst type: 3 bits, widened from 2.** New kinds of burst are the likeliest additions (parity for a repeat, a private table, a sounding burst). A station that meets a type it does not know can still read who sent it and whom it is for, and stays off the channel while it lasts. Types so far: data, report, identification and sounding.
- **Feature flags: a 16-bit capability word that each station advertises, outside the header.** The top four bits give the revision of the standard format list the station knows; the low twelve are one flag per optional feature. Two are defined: bit 0 is "measures soundings" (this version sets it in every capability word it sends) and bit 1 is "tuning" (this version ships the item and the flag in the code but leaves the drive off; only a station with `Station.AdaptiveDriveOnByDefault` on sets it and may use an advised drive offset). A flag a station does not know is ignored. It travels in the payload prelude of a data burst when a prelude flag says so, which is whenever "report wanted" is set (so at first contact, on the first burst to a neighbour that had been forgotten, and wherever else the sender's rules above set it), and in every identification burst. A data burst's prelude does not carry the tuning bit: the Tune item announces that feature itself when the exchange starts, so a path that cannot use the drive sees the same prelude bits as one talking to a station without it. The rules:
  - an optional feature is used towards a neighbour only after that neighbour has shown the flag for it, except that the Tune item starts the tuning exchange by itself, because an older station skips it and a data prelude does not have to change to announce it;
  - a flag a station does not know is ignored;
  - a neighbour whose capability word has not been heard is assumed to have none, which is always safe;
  - traffic for everyone uses nothing optional;
  - a receiver recommends only formats from a list revision the sender has shown it knows, and from revision 0 until it has shown anything. Revision 0 gives all 256 numbers a meaning, so in this version there is no such thing as a number a station does not know.

### The header, field by field

In the order sent:

| Field | Bits | What it holds |
|---|---|---|
| Version | 2 | 0. Value 3 is the escape. |
| Burst type | 3 | 0 data, 1 report, 2 identification, 3 sounding. The rest are spare. |
| Sender | 6 | the sending station's number, 1 to 63 |
| Destination | 6 | the station it is for, or 0 for everyone |
| Format | 8 | the standard format of the payload (packet-net/pdn-soundmodem#831). In a report: the format recommended to the destination. |
| Length | 6 | payload symbols, in fours (so 0 to 252). In a report: 0. |
| Burst number | 4 | on data, a count that goes up by one with each data burst a station sends, round and round. The receiver needs it: it is part of the seed of the payload's scrambler (below). In a report: the top bit is "failed"; the next bit down (bit 2) is "report wanted", set in a query; the other two are spare, sent as 0 and ignored on receipt. |
| Check | 16 | over the 35 bits before it: a CRC with polynomial 0x1021, started at all ones, most significant bit first, nothing reflected and nothing inverted at the end |

That is 51 bits, from 42 in the prototype before this. Measured in simulation, the nine added bits (version, a wider burst type, destination) cost half to three quarters of a decibel of header reach (on the full band, 172 headers read of 200 against 192 with each carrier 4 dB under the noise).

A station picks its own number, 1 to 63, when the host gives it its identity: at random among the numbers it has not heard as the sender of a burst in the last ten minutes of its own clock, or, if it has heard all 63, the one unheard longest. It does not listen first. A station with no identity has no number and is never addressed. Two stations that end up with one number are found and moved by the modems themselves, with the station id and the Clash item of the identification burst ("The identification payload", below; docs/station-numbers.md has the reasoning). The host never sees a number: it deals in link addresses (see "Link addresses").

| Burst type | Header | Payload |
|---|---|---|
| Data to one station | every field | the prelude (with its extension block, which carries From), then one or more whole datagrams, or none: an announcement (a From run of count 0) carries no datagram |
| Data to everyone | the same, with destination 0 | a block of items (From, and For when the sender has not located the address), then datagrams. No prelude, no report. |
| Report | every field, with the recommended format and the failed bit in the format and burst-number fields, and length 0. A query is a report with the "report wanted" bit set in the burst-number field | none |
| Identification | as data to everyone: burst type 2, destination 0, the length in payload symbols, a burst number for the scrambler | the station's callsign, its capability word and any items (see "The identification payload"), in the first-contact format, padded, scrambled and checked as a data burst to everyone is |
| Sounding | burst type 3, destination one station, format the first-contact format, payload symbols the tone length rounded up to a whole number of four, burst number the number of ladder steps (1 to 7) | an ordinary first-contact opening and header at its drive, then the stepped tone and multitone described under "The sounding burst"; no OFDM payload |

### The sounding burst

A sounding is a transmission on its own, addressed to one neighbour that has said it measures them, and its purpose is to let that neighbour measure the transmitter's deviation:

- **The header** is a version 0 burst of type 3. Its destination is the one station that is to measure it, its format is the first-contact format (192), and its payload-symbol field is the tone's length rounded up to a whole number of four, so a station that does not know type 3 holds the channel at least as long as the tone. Its burst-number field is the number of ladder steps: 5 for the first sounding, which stops at -6 dBFS, and 7 for the full ladder, which is sent only once a result shows full scale fits the station's cap. The header is rendered at the first-contact format's own drive. A station that does not know type 3 reads the header, holds the channel while it hears signal, and measures nothing, as it does for any unknown type.
- **The tone** follows the header without silence: 1 kHz, stepped through -24, -18, -12, -9, -6, -3 and -1 dBFS, 80 ms each, in that order. The levels are the transmitter's audio levels in dBFS, peak amplitude against full scale. Each step starts at a zero crossing, so phase is continuous.
- **The multitone** follows the tone: 200 ms of equal-amplitude tones at 1, 3 and 8 kHz, 8 kHz being the top of the widest standard band, at -12 dBFS peak (the three peaks add to it). The response is the level at 3 kHz and at 8 kHz against the level at 1 kHz.
- **The measurement** takes the middle 60 ms of each step, skipping 10 ms at either end, so that the step's edges and the receiver's filters do not enter it. It measures the fundamental, the second and third harmonics, the level of each multitone component, and from the ladder the line through its low steps, the first step 1 dB short of that line (the onset of limiting), and the peak deviation at full scale. Without an anchor it measures the same ratios but not kHz.

- **The destination is in the header** (6 bits, with 0 meaning everyone). In the payload it would not survive more than two stations: when a payload fails, nobody could tell whom it was for, so either every station that heard it reports at once in the same slot, or nobody does. In the header, exactly one station knows the failure is its to report.
- A burst carries whole datagrams, several if they fit. The modem never splits a datagram across bursts. AX.25 sizes its own frames (N1) and has its own segmenter (section 2.4), and the host is told how much one burst can carry to each neighbour now (packet-net/pdn-soundmodem#822) so that it can size its frames to suit.

### The format number

The list of formats is packet-net/pdn-soundmodem#831's and is provisional. The protocol needs only this much of it.

- **A format number is a band (the top 3 bits) and a rung (the low 5 bits):** number = 32 x band + rung. The band says how much of the audio the payload uses, band 0 the most; in the first list the eight bands reach up to 8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz. The rung says how many information bits each carrier carries in each symbol, 32 steps of about 13% each, rung 0 the fewest.
- **Everything else follows from those two:** the constellation, the code rate, which of the three openings the burst has, and its drive. So every one of the 256 numbers means something and any station can decode any of them cold.
- **The drive is part of the format.** A format's bursts are driven a fixed number of decibels over full drive, into the peak limit: more for the low rungs, where noise and not distortion is what limits them (6 dB over at most in the first list), none for the high ones. A sender does not choose it. The receiver relies on it twice: to put a measurement on the common footing, and to rebuild a burst as it left the limit.
- **"One rung slower"** is the same band, one rung down. When the band runs out it is the most robust format, unless the format is already slower than that (the 1 kHz band's lowest rungs are), and then it is its own band's bottom rung. So a step slower never lands on something faster.
- **"Faster" and "slower" between formats in different bands** go by rate.
- **The most robust format** is the bottom rung of the 1.5 kHz band (number 192 in the first list, 0.25 kbit/s): the bottom of the ladder that has been measured. The first-contact format is the same one until packet-net/pdn-soundmodem#835 says otherwise. The 1 kHz band has slower formats still; they are below anything measured so far.

### The opening, the two codes and the interleaver

A burst opens with silence, then training symbols, then the header, then the payload. There are three openings, and the format number says which.

| Opening | Carriers | Training symbols | Header symbols | Header coded bits |
|---|---|---|---|---|
| Full band | all 333 | 1 | 1 | 666 |
| Up to 3 kHz | the 120 carriers up to 3000 Hz | 3 | 2 | 480 |
| Up to 1.5 kHz | the 56 carriers up to 1500 Hz | 6 | 3 | 336 |

- **The training symbols are a fixed table:** six rows of 333 values, each a QPSK quadrant from 0 to 3, in `src/M0LTE.OfdmFm/Tables/link-training.txt`. Quadrant q is the point exp(j(pi/4 + q pi/2)). An opening uses the first rows, one, three or six, on its own carriers.
- **The opening is levelled to the payload.** A payload on fewer carriers than its opening puts more power on each, so the opening's symbols are scaled by the square root of (carriers the payload uses / carriers the opening uses), and every symbol of a data burst has the same power. A lone report has no payload and is not scaled.
- **The header goes through one block of the 5G NR base graph 2 LDPC code at lifting size 9.** The 51 header bits go in, and 666, 480 or 336 coded bits come out, sent as QPSK on the opening's carriers. It is not the payload's code because it did worse: measured in simulation, the payload's family needed 1.7 dB more signal on the full band for the header to read nine times in ten (1.1 and 0.5 dB on the two narrow openings), and showed an error floor near 1%.
- **The payload has the link's own LDPC family,** its tables in the same folder. A payload is split into the fewest blocks that fit, with the information bits and the coded bits shared as evenly as they will go between them.
- **The interleaver** puts a payload's coded bits in a fixed shuffled order. For E coded bits it is built like this.
  - It uses the scrambler's generator, seeded with 2^30 + E. The seed's own bits are not used: the first bit taken is `b[31]`.
  - Start with the list 0 to E-1. For i from E-1 down to 1: let n be the number of bits in i, take the next n generator bits, first bit most significant, as j; while j is more than i, take the next n bits instead; then swap entries i and j of the list.
  - The list that results is p. Coded bit k goes to position p[k].
  - To check an implementation: for E = 16, p is 9, 3, 10, 4, 5, 6, 7, 15, 11, 2, 1, 12, 13, 14, 0, 8.

Test vectors for all of these, made with the prototype, pin the code and are in `tests/M0LTE.OfdmFm.Tests/Vectors/`.

### The payload, the scrambler and the check

A format and a length give a payload of a fixed number of bits. This is the payload of a data burst; an identification burst's holds other things (see "The identification payload", below), and is padded, scrambled and checked in the same way. From the front:

1. **The prelude**, in a burst to one station: two bytes. First byte, from the top bit: "report wanted", "a capability word follows", "a recommendation is given", "failed", "an extension block follows", and three spare bits. The spare bits are sent as 0 and ignored on receipt. Second byte: the recommended format (0 when none is given).
2. **The capability word**, when flagged: two bytes, the more significant first.
3. **The extension block**, when flagged: one length byte N (0 to 255), then N bytes of items. An item is a tag byte, a length byte L and L bytes of value, so a value is at most 253 bytes. The rules:
   - A station skips any item whose tag it does not know. Tag 0 is reserved and never sent. Tags are assigned in this document as features are added: 1 is From (see "Link addresses", below), and 4 is Transmit (see "The occupied-bandwidth cap", below).
   - **Tag 4, Transmit**, four bytes: a nibble for each of the eight standard bands, band 0 in the top nibble of the first byte and band 7 in the bottom nibble of the fourth. A nibble is the highest total drive in decibels the station will use in that band, 0 to 9, or 15 for "band not used". It is sent beside the capability word, whenever "report wanted" is set, and in every identification burst, by a station that has a cap; a station with no cap sends none. A receiver keeps it against the sender, leaves out a band marked not used, and judges every other format at the drive the limit leaves it, which is what the sender renders it at. A station that does not know the tag skips it and is treated as having announced no limits, which is always safe.
   - A block that ends part-way through an item, because the lengths do not add up, is ignored from that point.
   - The datagrams begin N bytes after the length byte whatever the items say, so a malformed block cannot make a receiver misread them.
   - A block that runs past the end of the payload leaves no datagrams.
   - A burst that does not set the flag is exactly what it was before the block existed.
   - Every station understands the block from version 0, so nothing added inside it needs a capability flag.
   - Every data burst to one station that carries datagrams has the block, with a From item in it. A burst to everyone has no prelude; it begins with a block of its own, in the same form (see "Link addresses").
4. **Datagrams**, each behind its length in two bytes, the more significant first. A length of 0, a length that runs past the room left, or too little room for another length, ends them.
5. **Padding** of zero bits, up to the check.
6. **The check**: the payload's last 32 bits.

A worked example, to check an implementation against: the flags 0x28 (a recommendation is given, an extension block follows), the recommended format 0x28, a block of 5 bytes holding one item with the unassigned tag 0x7F and the three-byte value AA BB CC, then the datagram "Hi!". The payload before padding is `28 28 05 7F 03 AA BB CC 00 03 48 69 21`. A receiver skips the item and reads "Hi!".

#### Link addresses

The modem is a link layer with addresses of its own, as a LAN is (docs/station-numbers.md has the reasons). Each datagram the host gives the modem has a **link address** it is going to and one it comes from: 1 to 32 bytes the host chooses and the modem never interprets (for AX.25, the bytes of a callsign and SSID). "Everyone" is a value of its own, not a string of bytes.

**The key.** On the air an address travels as its key: four bytes, the payload's own CRC-32 (the check above: polynomial 0x04C11DB7, started at all ones, most significant bit first, nothing reflected, nothing inverted) run over the address's bytes, each byte most significant bit first, and sent most significant byte first. A worked example: the address `M0LTE-1` is the bytes `4D 30 4C 54 45 2D 31` and its key is 0x6EEC7110, sent as `6E EC 71 10`. The address `G9XYZ` (`47 39 58 59 5A`) has the key 0xB97C7FB1. Two addresses with the same key would be confused; with three hundred addresses in hearing the chance that any two share a key is about one in a hundred thousand, and the cost is datagrams that a host discards.

**The items.** These tags are assigned, in the extension block of a burst to one station and in the leading block of a burst to everyone:

| Tag | Item | Value |
|---|---|---|
| 1 | From | one or more runs of 6 bytes each: a key (4 bytes), a protocol byte (1) and a count (1, from 0 to 255). The next count datagrams in the burst were sent from that address and are of that protocol. The runs are in the datagrams' order and their counts add up to the number of datagrams. A new run starts when the address or the protocol changes, or a count would pass 255. A run with a count of 0 announces that the address lives at the sender and belongs to no datagram; its protocol byte is sent as 0 and ignored. Always present in a data burst that carries datagrams. |
| 2 | For | one key: the link address the burst is really for. Only in a burst to everyone, and only when the sender has not located that address. Absent in a burst that is for everyone. |
| 4 | Transmit | two bytes at the end of the item: the sender's calibrated peak deviation at full scale in 0.05 kHz units (0 when unknown), then the anchor: the high nibble is the anchor class (0 none, 1 its own FM demodulator on IQ with a scale the host gave, 2 a transmitter whose own figure it was told, 3 its own receiver noise), and the low nibble is the hops from the original figure. Slice 1's four band-limit bytes will come before them; a reader takes the last two bytes and ignores what comes before. Sent in every data burst to one station once the station has a figure, and in every identification burst then too. A station without a figure sends none. |
| 5 | Calibration | four bytes: the peak deviation at full scale the sender's sounding produced, in 0.05 kHz units (0 when the measurer has no anchor), the measurer's anchor class and hops as in the Transmit item, the onset of limiting in tenths of a decibel below full scale (0 for none), and the response at 3 kHz and at 8 kHz against 1 kHz as two signed nibbles, most significant first, each a whole number of decibels: -8 means -8 or less (often a tone the radio does not pass), 7 means 7 or more, and 0 in the response nibbles means not measured. A reader takes the first four bytes and ignores any after. Only in a burst to the station it is about. |
| 6 | Tune | one byte: the low nibble is the drive offset this burst used over its format's own drive, 0 to 3 dB; the high nibble is the offset advised for the other direction, 0 to 3 dB, 4 to 7 for the same advice with no trials (the receiver's failures are at the opening, its learned band is narrow, or it has barred that drive in the band for a while), or 15 for none. Sent only while the adaptive drive is on, in the extension block of a data burst to one station once the exchange for that pair has started, when the burst uses extra drive, the advice differs from the last one sent, or the no-trials state differs; an unchanged no-drive burst carries no item and its three bytes stay free. The lower station number starts the exchange with one item after it has decoded a burst from the other and the path has no learned edge; the higher one answers. An announcement or calibration burst carries it when the advice differs, so the advice travels even when no host data does. A reader takes the byte it knows and ignores any after. See "The Tune item and the drive offset". |
| 7 | Lead | one signed byte: the smallest key-up lead the sender of the item measured on the addressee's latest three bursts, in 4 ms units, -512 to 508 ms: the time from the carrier's edge, as the radio's indication or the audio going quiet showed it, to the first training sample. Below nothing means the opening began before the carrier was seen. Sent in a data burst to one station once three of that station's bursts have been measured since the last item, and only when the figure is under 20 ms or over 30 ms; a station that never sees a carrier edge sends none. A reader takes the byte it knows and ignores any after. See "The Lead item and the lead-in". |

A burst to everyone carries datagrams for one For, or for none. The From item of a burst holds at most 40 runs (an item's value is at most 253 bytes); the sender ends the burst there.

**The protocol byte** says what a datagram is, so that hosts of different protocols can share a channel, as AX.25's PID byte does and an EtherType on a LAN. Its values are borrowed from AX.25's PID field, which already has numbers for what is likely to be carried, with one added:

| Value | Meaning |
|---|---|
| 0x00 | a whole AX.25 frame (added: AX.25's PID field has no value for this) |
| 0xCC | Internet Protocol |
| 0xCD | Address Resolution Protocol |
| 0xCF | NET/ROM |
| 0xF0 | no layer 3 protocol |

For protocol 0x00 a station's link address is its AX.25 address as ASCII text, upper case, `CALL-SSID`, with SSID 0 written without a suffix (`G4ABC`, `G4ABC-1`). Every AX.25 host must spell addresses the same way, because the key on the air is made from the bytes.

The values are borrowed from AX.25's PID field, with 0x00 added. The modem does nothing with the byte but carry it: no filtering, and no registry beyond these names. A host ignores datagrams of a protocol it does not speak; any other value is the host's to use.

**A data burst to everyone begins with its own block**, before the datagrams, in the form of the extension block: one length byte N, then N bytes of items. It is always there (N is 0 when there are no items, which only a test sends). The datagrams begin N bytes after the length byte whatever the items say, and the rest of the rules for the extension block hold: an item with a tag a station does not know is skipped, a block that ends part-way through an item is ignored from that point, and a block that runs past the end of the payload leaves no datagrams. An identification burst is laid out like a data burst to everyone and does **not** have this block: its payload begins with the callsign's length (see "The identification payload").

**A burst whose runs are not whole is malformed**: no From item, one whose length is not a whole number of runs, counts that do not add up to the number of datagrams. A receiver learns nothing from such a burst and delivers nothing from it (the burst is still measured, as any burst is). Only the first From item counts.

Worked examples, to check an implementation against. The datagram is "Hi!" (`00 03 48 69 21` with its length), sent from `M0LTE-1` (key `6E EC 71 10`) with the protocol 0xF0, so that its run is `6E EC 71 10 F0 01`. The payload before padding:

- To one station, with the recommendation 0x28 given (flags 0x28): `28 28 08 01 06 6E EC 71 10 F0 01 00 03 48 69 21`. The block holds eight bytes, one From item of one run.
- To everyone, for `G9XYZ` (key `B9 7C 7F B1`), which the sender has not located: `0E 01 06 6E EC 71 10 F0 01 02 04 B9 7C 7F B1 00 03 48 69 21`. The block holds fourteen bytes: From, then For.
- To everyone with no For, a broadcast: `08 01 06 6E EC 71 10 F0 01 00 03 48 69 21`.
- An announcement of `G9XYZ`'s address, to one station, with the recommendation 0x28 and no datagrams (flags 0x28): `28 28 08 01 06 B9 7C 7F B1 00 00`. The block holds eight bytes, one run with the protocol byte 0 and a count of 0, and nothing follows it.
- To everyone, two datagrams, "Hi!" from `M0LTE-1` as IP and "OK" from `G9XYZ` with no layer 3: `0E 01 0C 6E EC 71 10 CC 01 B9 7C 7F B1 F0 01 00 03 48 69 21 00 02 4F 4B`. Two runs.

**What a station does with them.**

- *Learning.* Every station learns from the From of every well-formed data burst it decodes, whoever the burst is for (a burst for another station is read just far enough to see its block): each key in a run now lives at the burst's sender, and the latest burst heard wins. An identification burst teaches nothing.
- *Forgetting.* What a station knows about an address is forgotten when the station it lives at is forgotten (unheard for ten minutes), and when the station number changes hands. After either, the next datagram for the address goes to everyone again. Repeated silence no longer forgets an address: the query asks whether the path is there, and the address stays where it was until the station has been unheard for ten minutes.
- *Sending.* Where the sender has located the address, the datagram goes in a burst to that station as before, with From in the extension block. Where it has not, it goes in a burst to everyone, at the first-contact format, with For set: there is no prelude, so no report is asked for. A datagram for everyone goes in a burst to everyone with no For.
- *Answering for its own addresses.* A station keeps the keys of the addresses its own host has sent from. When it decodes a burst to everyone whose For is one of them, it owes the sender an announcement: a data burst to the sender's station with no datagrams, its prelude (carrying the station's recommendation for the sender if it has one, and "report wanted" not set) and a From run for that address with a count of 0. The announcement rides on data if it can: if within the requested-report wait (1.5 s from the end of the burst that asked) a data burst goes to that station whose From runs include that key, the announcement is not sent. Otherwise it goes alone when the wait runs out, in the first slot, at the format the rules choose for that station. Every station that decodes it learns the address from it, as from any From run; nothing is delivered to a host. It is not sent for a burst with no For, nor for a For that is not one of the station's own. So one-way traffic to an address whose host has sent from it at least once is addressed after one burst; an address its host has never sent from cannot be located this way, and traffic for it stays at the first-contact format. (A first form of this answered with a lone report and had the sender bind the address from it; it was withdrawn because a report cannot say what it answers.)
- *Receiving.* A burst addressed to this station is delivered to the host. A burst to everyone is delivered to the host whether or not it has a For. With each datagram the host is given the key of the address it was sent from and its protocol byte (from its run), which of the three ways its burst was addressed (to this station, to everyone, for an address not yet located) and, when there is one, the For key. The modem does not filter on For: a host that can tell from its own frame whether a datagram is for it (AX.25) ignores the key; one that cannot compares it with the key of its own address. A host that knows the sender only by key answers to it: a key stands in for an address wherever the host gives one.

Size: the block takes 1 + 2 + 6 bytes with one run, and 6 more for each further run, and 2 + 4 more for a For. At the first-contact format the longest burst carries 348 bytes of payload; a datagram then fits if it is no larger than 333 bytes to a located address (the prelude's four bytes, the block's nine and the datagram's length of two come off), 331 to an address not located (a prelude is not sent, the block is fifteen bytes) and 337 to everyone. From is sent in every data burst for now; at the slowest format a run costs about a fifth of a second. It is agreed that this becomes occasional, as a later step (docs/station-numbers.md).

**Everything before the check is scrambled.** Without that, padding, or data with long runs in it, puts the same point on every carrier, and that makes a symbol that is nearly all peak. The scrambler is additive: each bit is added (exclusive or) to the next bit of a sequence that both ends make the same way.

- **The seed** is 31 bits, taken from the burst's own header. Most significant bit first: a 1, the sender (6 bits), the destination (6 bits), the burst number (4 bits), then the fourteen bits 10 1010 0101 1011. As a number: 2^30 + 2^24 x sender + 2^18 x destination + 2^14 x burst number + 0x2A5B. It is never zero.
- **The generator** is a 31-stage shift register, x^31 + x^28 + 1. Call the seed's bits `b[0]` to `b[30]`, most significant first. Every later bit is `b[i] = b[i-28] xor b[i-31]`. The sequence repeats only after 2^31 - 1 bits, far longer than any burst.
- **The seed's own bits are not used.** The payload's first bit is added to `b[31]`, its second to `b[32]`, and so on up to the check.
- **The check is over the scrambled bits** and is sent as it is: a 32-bit CRC with polynomial 0x04C11DB7, started at all ones, most significant bit first, nothing reflected and nothing inverted at the end. A receiver checks first and unscrambles after.
- **To test an implementation:** sender 1, destination 2 and burst number 1 give the seed 0x41086A5B, and the sequence then begins, in hexadecimal with the first bit at the top of the first byte, 92 96 71 0E 0C 4B F2 FC.

Why it is this scrambler:

- **Additive, not self-synchronising.** The self-synchronising kind exists for links with no frame timing, and it multiplies errors. A burst has frame timing.
- **Seeded afresh for every burst.** A payload that happens to render badly, with high peaks into the limit, would with a fixed sequence render badly every time it was sent: before this, one fixed waveform lost 39 of 240 on the bench where its neighbours lost 1%. With the seed taken from the header, a repeat of the same data in a later burst is a different waveform. The fields used are ones the receiver has read before it needs the sequence, so the seed costs no bits. This is why the burst number now matters to the receiver.
- **One sequence for each burst, not the best of several.** Choosing the best of 16 sequences for each burst was measured and not adopted: it takes 0.4 to 2.4 dB off distortion that is already 20 to 47 dB under the signal, which is not worth the header bits it would take to say which sequence was used.

### The identification payload

An identification burst is laid out as a data burst to everyone, but without its leading block of link addresses: the header's destination is 0, its length counts payload symbols, and the burst number seeds the scrambler (a station takes it from its own count, so that each identification is a different waveform). The payload is padded, scrambled and checked exactly as above, and the burst goes at the first-contact format. Only what the payload holds differs. From the front:

1. **The callsign**: one length byte N, 1 to 16, then N bytes of ASCII. The characters are the upper-case letters A to Z, the digits, "/" and "-": enough for a prefix, a base call and a suffix or SSID (`M0LTE-1`, `F/M0LTE/P`, `VK2/M0LTE/QRP-15`). Lower case, spaces and every other byte are refused, so a callsign is checked when the host gives it to the station.
2. **The capability word**: two bytes, the more significant first, the same word as in a prelude.
3. **Items**, to the end of the payload: each a tag byte, a length byte L and L bytes of value (0 to 255), in the same form as the extension block's. A station skips any item whose tag it does not know. Tag 0 is never sent, so a tag byte of 0 ends the items: it is the padding. An item whose length runs past the end of the payload ends them too, and what follows is ignored. Four tags are assigned:

    | Tag | Item | Value |
    |---|---|---|
    | 1 | Station id | 4 bytes, the most significant first: 32 random bits the station made up when it took its number. In every identification burst, straight after the capability word. |
    | 2 | Clash | 5 bytes: a number (1 byte), then a station id (4 bytes, the most significant first). Says that the station with that number and that id is to take another number. Sent only by a station that has seen two ids on one number (see below), after the station id. |
    | 3 | Tail | **Retired 4 December 2026.** A station no longer sends one. An older station's item is 1 byte: how long it goes on sending after this burst, inside the same transmission (its callsign in Morse), in tenths of a second rounded up, 1 to 255 (0.1 to 25.5 s). Still honoured when heard. |
    | 4 | Transmit | 6 bytes: a nibble for each standard band, band 0 in the top nibble of the first byte, giving the highest total drive the station will use in that band, or 15 for "band not used"; then the station's calibrated peak deviation at full scale (0.05 kHz units, 0 for unknown) and how it is anchored. In every identification burst and in the extension block of a data burst to one station, by a station with a cap or a calibrated figure, after the station id and any Tail item. A station that does not know the tag skips it; a reader takes the bytes it knows and skips the rest. See "The occupied-bandwidth cap". |
4. **Padding** and **the check**, as for any payload.

Nine characters or fewer, with the station id, is 16 payload symbols, 1.10 s from the first training symbol to the last; the longest callsign takes 24 symbols, 1.46 s. A Clash adds 7 bytes, a Tail 3.

Worked examples, to check an implementation against, all for the callsign `M0LTE-1` (`07 4D 30 4C 54 45 2D 31`):

- The capability word 0x0123 and one item with the unassigned tag 0x7F and the three-byte value AA BB CC. The payload before padding is `07 4D 30 4C 54 45 2D 31 01 23 7F 03 AA BB CC`. Without the item, and with the word 0, it is `07 4D 30 4C 54 45 2D 31 00 00`.
- The station id DE AD BE EF, as a station sends it, with the word 0x0123: `07 4D 30 4C 54 45 2D 31 01 23 01 04 DE AD BE EF`. The item is tag 01, length 04, then the id.
- An older station's tail of 5.3 s, for reading: the same station id, then tag 03, length 01 and 35 (53 tenths): `07 4D 30 4C 54 45 2D 31 01 23 01 04 DE AD BE EF 03 01 35`. A current station sends no item 3, and its payload is exactly what version 0.2.0 of the library sent.
- A Clash: the same, then tag 02, length 05, number 5 and the id 01 02 03 04: `07 4D 30 4C 54 45 2D 31 01 23 01 04 DE AD BE EF 02 05 05 01 02 03 04`. The first id is the sender's own, as in every identification burst; the Clash names another station's.

What a receiver does with it:

- It decodes it as it decodes any burst to everyone, and measures it like one, so nothing is owed for it: no report, whatever the verdict.
- If the payload is not a callsign and a capability word (too short, or a callsign that breaks the rules above), that is all it does.
- Otherwise it keeps the capability word against that station and tells the host the callsign and the word. The callsign names nothing: link addresses are the host's, and are learned from data bursts.
- It remembers, for the sender's number, the station id it carried and when it was heard. **A different id on a number it has an id for is one case, whatever the reason** (a second station with the number, hidden from this one; or the number has changed hands): the station forgets what it measured for that number and the link addresses it had there, as it does when a station is forgotten after ten minutes unheard (the host is told the addresses have gone; datagrams waiting for them stay queued and go to everyone), and, if the earlier id was heard inside ten minutes, it owes a Clash for the id it has just heard.
- A Clash it owes is an identification burst of its own (callsign, capability word, its own station id, then the Clash item), sent at the first-contact format after a random wait of 0 to 10 s on the station's clock, by the ordinary rules for ordinary traffic (the channel clear for 0.8 s and a random slot). It does not count as the station's identification: it does not move the ten-minute clock and does not make an identification, or a Morse ident, due. A station that is about to send a Clash for a number and decodes one for that number, from anyone, does not send its own. A station that sends a Clash for a number, or decodes one, forgets the id it had on record for that number; if a Clash was lost, the later identifications of the two stations differ again and a new one is owed.
- **The retired tail.** No current station sends a Tail item: there is no Morse tail, and the identification burst is the whole identification. A station that decodes an identification burst from an older station with a Tail item of one byte (not 0) still treats the channel as busy from the end of that burst for that many tenths of a second: nothing of its own goes in that time, a lone report included. It holds for that and not longer, and a station that did not decode the burst has read nothing and holds only for the burst itself. A receiver honours a tail only from an identification burst proper (not from a Clash, which is the same kind of burst but a notice about a station number) and from one station number at most once in 60 s, a second within that time being treated as carrying no tail, so that a station that keeps sending the item, by fault or by intent, cannot keep the channel closed.
- A station that decodes a Clash with its own number and its own id takes a new number and a new id at once. A Clash with its number and another id, or another number, is for someone else and changes nothing.
- A station that reads the header of a burst whose sender is its own number, when it is not transmitting and not inside the mute tail of its own transmission, takes a new number and a new id at once. If both stations of a pair notice, both move. Nothing is announced: to the others the old number goes quiet and a stranger appears. A burst the station had built and not yet put on the air carries the old number, so it is built again.

When a station sends one, in plain words (the rule of 28 November 2026, "identify first", with the interval changed on 4 December 2026): an identification is due when the station is about to make a transmission of its own accord (a data burst, an announcement of an address, a notice about a station number: everything but a lone report and the identification itself) and either it has never identified or fifteen minutes of its own sample clock have passed since its last identification burst began on the air (not since it fell due). A host whose licence requires another interval supplies it before the station's first transmission. No Morse tail follows the burst: a host that needs audible Morse sends it as a transmission of its own, at most once an hour. When it is due, the identification burst goes first, in the first slot once the channel is clear, and the transmission that made it due goes straight after it, without a fresh random wait: the answer to a first burst then arrives into a quiet channel and not while the station is keyed for its identification and its Morse. A lone report is the exception: the other station is waiting for exactly that, so a report goes first and the identification follows it at once, in the first slot, ahead of anybody's ordinary traffic. A station that never transmits never identifies; one that has been quiet and then transmits identifies first; one that keeps transmitting identifies before the first transmission that is about to go past the fifteen minutes; and what it sends within the fifteen minutes after an identification is covered by that identification and owes nothing. An idle station never keys to identify, and there is no timer: an identification owed (one that has fallen due, and has not yet gone on the air) waits for the channel as long as it must, and nothing expires it. The identification burst does not make another owed. The station that keys a Morse ident under its licence policy sends it as a transmission of its own, at most once an hour, and never as a tail of the burst.

### The occupied-bandwidth cap

One optional setting, `occupied-bandwidth-khz`: the widest 99 percent power bandwidth the station's radio signal may have (ITU Radio Regulations 1.153), or absent for no cap. It is an occupied bandwidth, not a channel spacing: 11 kHz (11K0) is the usual emission in a 12.5 kHz channel and 16 kHz (16K0) in a 25 kHz one.

The library holds the occupied bandwidth against band and root mean square deviation, measured from an FM model over the whole burst with the opening included, plus a 0.7 kHz bench guard and 0.35 kHz for the spread between formats at one band and drive. The cap must hold over every window of a burst, and the opening is the widest: it is sent on a wider band than the payload for every band but the 8 and 1.5 kHz ones, so a band's limit is the lower of what its payload band and its opening band fit. A station with a calibration uses its measured peak deviation at full scale, and the cap is then true in measured kHz and its trace says the cap is verified; a station without one assumes 5.85 and says in its trace that the cap is unverified. The limits are worked out again when a calibration arrives or ages out and are re-announced in the next Transmit item; a station with a figure but no cap announces every band at the highest drive. A band that does not fit at drive 0 is not used. A format whose own drive is above its band's limit is rendered at the limit, and the transmitter never exceeds the cap. `docs/occupied-bandwidth.md` has the table and the figures.

The station announces its limits in the Transmit item of every identification burst and, beside the capability word, in the extension block of a burst to one station. A receiver keeps them against the sender, leaves out bands marked not used, and judges every other format at the drive the limit leaves it, which is what the sender renders it at. A station built before the item shows none, is assumed to have no limits, and still interoperates: it may recommend a format the capped station renders at a lower drive, which it decodes and measures as a worse path, the safe side. Nothing is negotiated and nothing has to survive a restart.

### The Tune item and the drive offset

The Tune item is one byte in the extension block of a data burst to one station, sent only while the adaptive drive is on (`Station.AdaptiveDriveOnByDefault`, off in this release). Its low nibble is the offset this burst used over its format's own drive; its high nibble is the offset this station advises the addressee's transmitter to use, or 15 for none. The lower station number starts the exchange with one item once it has decoded a burst from the other and its learned band is full; the higher one answers. The item is self-announcing, so no capability flag in a data prelude is needed, and an older station skips it as it skips any tag. Once the exchange has started, an item is sent whenever the burst uses extra drive, the advice differs from the last one sent, or the no-trials state differs; an unchanged no-drive burst carries no item and its three bytes stay free. The high nibble's 4 to 7 forms say that trials cannot pay: the receiver's failures are at the opening, its learned band is narrower than the full band, or it has barred that drive in the band for ten minutes or more. An announcement or calibration burst carries it when the advice differs.

**The sender's rule.** Total drive is the format's own drive plus the advised offset, held to the highest whole drive the band's cap limit leaves and to the onset of limiting the neighbour measured on this station's sounding. The offset is 0 to +3 dB in steps of one. A burst above its format's drive is rendered with the peak lab's per-symbol clip and filter, on opening and payload alike, so its average level rises while its occupied band stays the one the opening uses; offset 0 is the rendering every earlier version sent, byte for byte. Lone reports, queries, identifications, announcement bursts and calibration bursts stay at offset 0. A neighbour never heard is sent the first-contact format at offset 0, clamped by the cap.

**What the receiver advises.** The receiver of a data burst to itself compares the burst with the decoded bursts either side, on the opening's mean quality, so a steady drift in the path cancels. It starts with no advice. A burst one decibel over the advice is a trial. Two trials that each gain at least 0.5 dB raise the advice by one; two that do not bar that drive in that band for ten minutes, doubling on each repeat, and the Tune item's no-trials form tells the sender so at once. A path whose learned band is narrower than the full band never raises the advice and says no trials, because drive cannot widen a band the receiver cannot hear. A failure held as too ambitious within five bursts of a rise takes one decibel of advice back; a weaker path, or a level step later, leaves the drive alone. A trial is a data burst with no datagrams, so a failed one costs airtime but no data. The advice is only ever used by the station it is for; a listener to a burst for someone else measures the burst but takes no advice from it.

**The pace.** A sender tries drive only after the format has held for ten bursts, one thing moving at a time. It tries one burst in four for the first twenty after a link settles, then one in twenty, and sends the trial only in a turn it already owns, the first slot after a burst or report to it rather than a random draw, so the trial cannot land on another station's burst. It stops at once when the receiver says no trials. It does not try the top rung of the band in use while no burst to that neighbour has failed, because there is no faster rung in that band to reach and every such trial measured a loss. Its own count of trials at a drive, with no rise in the advice, bars that drive for the same ten minutes and doubling, so a compressed transmitter is not probed for ever, and a lost no-trials item is repeated within eight bursts. The thresholds are starting values and are the ones in `LinkAdaptation`.

**The onset of limiting.** The Calibration item's onset is measured on the station's sounding ladder, in tenths of a decibel below full scale. Any measured onset below full scale means the transmitter is already limiting the burst's peaks, so the sender uses no extra drive and the receiver does not advise any. A lane with no calibration has no onset and may use the whole 3 dB, which the cap still holds to its emission limit.

**What an older station does.** It shows no tuning flag, sends no Tune item, is assumed to use no offset, and gets every burst rendered as today. It skips the items a newer lower-numbered station offers, and continues to measure and recommend the path as before. After a few unanswered items the newer station backs off, one minute doubling, so the older station sees only a handful of skipped items rather than one every eight bursts. The newer station sends no trial to it because it has given no advice, so a mixed pair behaves as it did before this slice apart from those few skipped items.

### The Lead item and the lead-in

Every burst begins with silence, the lead-in, so that the sending radio is up before the opening. A radio that keys up slower than the lead-in cuts off the start of the opening, and a burst whose opening is cut short is usually not read at all, so no report can say what went wrong. A lead-in longer than the key-up costs airtime on every burst. The key-up is a property of the sending radio, so the sender learns a lead-in for each neighbour and keeps it (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123). Nothing is configured: no setting, and no key-up figure for any radio.

**The default.** 88 ms, two symbols. First contact, bursts to everyone, identifications and soundings always use it, as does every burst to a neighbour until something is learned.

**Too short, learned by the sender.** The neighbour asked for a report, in a data burst that asked or in a query, this station heard the request and sent the neighbour a burst after it, and the neighbour then queried. A query means it read nothing addressed to it in its wait, so the burst this station sent never reached it, while this station hears the neighbour well enough to read its requests. That is the mark of the start of this station's bursts being lost at the far end. Each time it happens, within 75 s of the request, the lead-in for that neighbour grows by one symbol, 44 ms, to at most 300 ms. Over eight seeds with the first 150 ms of every transmission lost at one end, it grows once, to 132 ms, within 20 s; the key-up end then loses one or two bursts in 39 where it lost 26 to 33.

**Too long, and too short, measured by the receiver.** Only a receiver that knows when the carrier came up can see the lead it was given (docs/station-design.md, "The lead-in, measured and fed back"). It measures every burst it reads (`Station.KeyUpLeads`) and, once three bursts from a sender have been measured since its last item, sends the smallest back in the Lead item, if it is under 20 ms or over 30 ms. The sender takes its lead-in less that figure as its key-up, as the receiver saw it, and sets the lead-in to that and a 20 ms margin, rounded up to 4 ms, between 72 ms and 300 ms. The margin covers the receiver's notice of the carrier and the key-up's spread from one key-up to the next, about 10 ms each (#842). It shortens only by 10 ms or more, and acts on an item only once three bursts have gone at the lead-in in use, so a figure from before a change is not taken twice. A figure below nothing (the opening began before the carrier was seen) lengthens it the same way.

**The floor.** A reply in the first slot has its first training sample the first slot's clear time, 50 ms, plus the lead-in after the burst it answers, and the far end ignores what comes within 100 ms of its own burst (`MuteAfterOwnTransmission`). 72 ms leaves 22 ms.

**Kept for the neighbour.** The lead-in outlasts the ten-minute silence that resets the rest of what is held about a neighbour, so a radio heard again after a break does not have to be learned again. It goes when the station number changes hands, so a different station on that number starts from the default. A different radio behind the same station is learned again on evidence: a slower one by its queries, and with a receiver that sees carrier edges a faster one by the Lead item. Nothing re-tests the lead-in on a timer, so no bursts are spent probing for a key-up that does not change.

**An older station.** It skips the Lead item as it skips any tag, sends none, and keeps the default lead-in. A newer station still learns a longer lead-in for an older one from its queries.

## Under a link layer such as AX.25: what the modem must not do

**The modem is not built around AX.25, and nothing in it depends on AX.25.** AX.25 should work well over it, as one client among others. So the rule is general: the modem moves datagrams and chooses the rate; acknowledging, repeating, ordering, pacing and splitting belong to whatever sits above, and a host with none of those of its own gets none from the modem either.

AX.25 2.3 was read against this design as the client that matters most today, so that the modem does not grow a second copy of what a link layer already does. AX.25 connected mode already has:

| AX.25 has | So the modem does not |
|---|---|
| Acknowledgement of every I frame, by N(R) on any I or S frame coming back (6.4.6) | acknowledge bursts. A report is about the path, not about a frame. |
| Recovery: REJ and SREJ for gaps (4.4.3, 4.4.4, 6.4.4), and on a timeout a poll and a checkpoint (4.4.5, 6.4.11) | send anything again by its own decision, or keep sequence numbers of its own |
| The poll and final bits, for "where are you up to?" | ask for delivery status. "Report wanted" asks only about the path, and an AX.25 poll already brings a burst back that carries the report. |
| The idle poll, T3 | keep links alive |
| RNR and the window k, for flow | hold traffic back for the far end's sake. It tells the host what a link carries and leaves the pacing to it. |
| Its own frame size (N1) and a segmenter (2.4) | split datagrams |
| A slot reserved for acknowledgements (6.4.3, T101) | invent a second priority scheme. Its lone reports use that slot. |

**What the modem adds that AX.25 cannot do:**

- **The rate.** T1 "cannot be expressed in absolute time; the time required to send frames varies greatly with the signaling rate used at Layer 1" (6.7.1.1). With a rate that varies several hundredfold the link layer needs to be told what the link carries now, and when a frame has actually gone out, to set T1, the frame size and the window sensibly (packet-net/pdn-soundmodem#822, packet-net/pdn-soundmodem#841).
- **One fast signal.** A frame that fails its check is discarded by AX.25 "with no further action taken" (4.4.6). If it was the last frame outstanding, which a lost burst carrying several frames often makes it, the sender finds out only when T1 runs out (4.4.5.1), seconds later, and then does not know why. The receiving modem does know: it heard the burst and can say at once "that did not decode; use this format". That is the report on failure, and it is the only thing here that overlaps AX.25's recovery in time. It carries no sequence number and triggers no resend; AX.25 still recovers in its own way, just sooner and at a rate that works.

## A worked exchange under AX.25

A connects to B, having never heard it. The format numbers and rates are the ones the bench path gave from cold (about -78 dBm).

1. A's SABM goes in the first-contact format (192) with "report wanted" and A's capability word. B decodes it and recommends format 24 (30 kbit/s), which is as much as one narrow burst lets it say about the whole band. B's UA comes back in the priority slot. B has no report from A yet but has now heard it, so the UA goes at B's own recommendation two rungs slower (format 22, 23 kbit/s) with "report wanted" set, and its prelude carries B's report: "to me, use format 24". The connection's own handshake has trained one direction, and A's reading of the UA lets it tell B the other.
2. A's I frames go at format 24, several to a burst, with A's recommendation for B in the prelude. This is the first full-band burst B has heard from A. It is B's second measurement of A, so it counts in full and may raise the recommendation at once: B's RR, delayed a little by its T2 so as to acknowledge the frames together, rides in a short burst whose prelude says "use format 29" (55 kbit/s). A burst or two more and both directions are at format 30 (62 kbit/s).
3. The path worsens by 10 dB. A's next burst reaches B and does not decode. AX.25 at B sees nothing. B's modem measures the burst's opening, takes 3 dB off, finds the result more than 2 dB under its estimate and takes the new figures in place of the old; raises M by half a decibel; and will recommend nothing faster than format 29 until two bursts running decode. It sends a lone report in the priority slot: "failed; use format 25" (say; 33 kbit/s). No acknowledgement arrives, so A's T1 runs out and AX.25 polls (RR, P set); the poll and everything after it go at format 25; B answers with its N(R) and A resends what was lost, as AX.25 always would.
4. A station C that B cannot hear transmits over one of A's bursts. B's modem sees good quality that collapses part-way and reports "failed", format unchanged. Its estimate, M and cap are as they were. A's recovery goes at the same format.
5. Both fall silent for five minutes. A's report from B is ten rungs stale, which takes it down to A's own estimate of the path, two rungs slow, and no further. Its next frame, perhaps the T3 idle poll, goes at that with "report wanted" set, and the answer puts it right. After ten minutes of silence A would have forgotten B altogether and started from the first-contact format.

## What is left to the layer above

- **Who stations are.** The modem deals in 6-bit numbers on the air, and the host in link addresses of its own: the modem learns where each address lives from the From of the bursts it hears and sends to everyone while it does not know (docs/station-numbers.md; a station picks its own number, and the modems settle a number held twice, as the identification payload says). Identifying the station as the licence requires is the modem's own job and does not depend on the layer above: the host gives the station its callsign and the station does not transmit until it has one, and while it is transmitting the modem sends an identification burst on its own clock (see "The identification payload"), and a Morse ident beside it that anyone can read ([the host interface](https://github.com/packet-net/pdn-soundmodem/blob/main/docs/dev/ofdm-fm/host-interface.md) has the decision).
- **Getting a datagram there in the end.** Acknowledging, repeating and ordering belong to the layer above, as set out under AX.25 above. The modem tells the host when each frame has gone out, and what it knows about the path. packet-net/pdn-soundmodem#836 decides whether the modem should ever do more.
- **Routing, connections, flow.** Unchanged, but better informed: the host interface (packet-net/pdn-soundmodem#822) says what each neighbour can carry now, and packet-net/pdn-soundmodem#841 considers the AX.25 engine using it directly.

## Decided (Tom, 24 November 2026)

1. **The receiver recommends a format.** It does not send back raw quality. The recommendation is 8 bits and puts the decision where the knowledge is.
2. **A report is a header with no payload.** Shorter and more robust than a small ordinary burst, at the price of giving two header fields a second meaning and of resting on the header's check alone.
3. **The destination is in the header.** It is most of the half to three quarters of a decibel the longer header costs, and it means one station knows a failed burst was its to report.
4. **Reports go only on failure, on request and on a drop**, never after every burst. The modem sets "report wanted" by the sender's rules above; a host with no acknowledgements of its own can also ask for it on a datagram, through the host interface (packet-net/pdn-soundmodem#822).
5. **Cold start from the sender's own listening, two rungs slow**, not always the first-contact format. The bench is to show whether two rungs is the right caution, especially between unlike radios (packet-net/pdn-soundmodem#825).
6. **The modem never splits a datagram.**
7. **A target of about one burst in fifty lost** to start from. The bench tries 1%, 2%, 5% and 10% and keeps what gives the best real throughput. A fixed value, not a setting.
8. **Version of 2 bits with an escape, burst type of 3 bits, feature flags in a 16-bit capability word outside the header.**
9. **The numbers** (30 s for a report to stay fresh, ten minutes to forget a neighbour, two rungs on repeated silence, 3 dB starting margin) are first guesses for packet-net/pdn-soundmodem#833 and packet-net/pdn-soundmodem#834 to settle on the bench, and end up as fixed values, not settings.

## Changed since it was agreed

Nothing here reverses any of the nine choices above. Each line is a rule that the agreed version did not have, or had differently, with why and where it came from: simulation (the real modem in a loop with a made-up channel), the bench (packet-net/pdn-soundmodem#833), simply building it, or writing the rules down here against the prototype, which found four faults that were then put right in it.

| What changed | Why, in brief | From |
|---|---|---|
| The payload is scrambled, with a sequence seeded from the burst's own header. The burst number now matters to the receiver; the agreed version said nothing depended on it. | Padding made symbols that were nearly all peak, and a fixed sequence repeats a bad waveform. | Simulation; the per-burst seed from a bench soak |
| After a failure the receiver recommends nothing faster than one rung below what failed, until two bursts running decode (the cap). | A measurement that still looked good sent the sender straight back. | Simulation |
| A failed burst's own measurement is believed only where it says the path is worse. | It is coarse. | Simulation |
| A measurement more than 2 dB under the estimate replaces it outright, and the carriers it did not measure come down by as much. | A worse path is believed at once. | Simulation |
| Every measurement is put on a common footing, and the carriers above a narrow burst's band are filled in. | A narrow first-contact burst has to be enough to recommend a full-band format. | Simulation |
| A new neighbour's first three measurements count in full and may raise the recommendation at once. | The climb from cold was a staircase. | Bench |
| The carriers a burst does not measure follow the ones it does up as well as down, and a neighbour not measured for more than 30 s is measured as a new one. | A link found again after a cut stayed on narrow formats, because nothing it was then sent measured the rest of the band. | Bench (packet-net/pdn-soundmodem#834) |
| Quality is measured through the peak limit; the opening of a failed burst too, with 3 dB taken off. | The limit's distortion was being read as the path's. | Bench; the failed burst's half from writing the rules down |
| "Report wanted" is also set when two bursts have gone to a neighbour with nothing at all heard back. | A dead path is noticed in two bursts, and the rate can rise in one-way traffic. | Simulation; bench |
| "Report wanted" is set whenever the report in hand is 30 s old or more, and after a query goes unanswered until a report arrives. | The agreed version set it only where the sender had no report. | Building it |
| A prelude that gives no recommendation does not clear the count of queries outstanding, and counts as one when a report was asked for. | A station that heard a neighbour it could not reach never slowed down. | Simulation |
| The query replaces the three-silences rule: a burst that goes unanswered sends a query and leaves the format alone, and the query is repeated after 2, 4, 8 seconds and so on, up to a minute. | Three slow bursts into a dead path are wasted, and into a live one are the longest target on the channel. | Simulation; building it |
| A stale report ages no further than the sender's own estimate two rungs slow, and not at all if that is faster than the report. | "Never faster than it was told" holds while a report ages. | Building it |
| A lone report on a drop goes only when the recommendation falls below what the sender was last told, on a burst addressed to this station. | A drop the sender already knows of needs no report. | Building it |
| After a lone report the station it was for has the reply turn, as after a data burst to it, and the reporter holds its traffic for the turn. | Both transmitted together; then, at a short lead, the reporter's data and the station's held traffic keyed together when the one-second hold ran out (packet-net/pdn-soundmodem#826). | Simulation; used on the bench |
| Noted, not changed: a lone report on a drop is redundant when that station has data about to go back, whose prelude says the same. | Seen only in simulation, on a poor made-up path. | Simulation |
| Two kinds of failure, not three: "cannot say" is gone, and another burst's training inside a burst is not looked for. | Any burst whose header read gives a measurement. | Building it |
| The sender does not look at the failed bit, and a prelude never carries it set. | Obeying the recommendation covers both cases. | Building it |
| M is held between 0 and 12 dB. | Limits it did not have. | Building it |
| Stepping up takes the slower of the two formats that two bursts running supported. | The agreed version did not say which. | Writing the rules down |
| A neighbour's state in both roles is dropped together after ten minutes, whichever way the station next comes to it. | The agreed version forgot only the receiver's half. | Building it; writing the rules down |
| A format number is a band and a rung, the drive is part of the format, and a lone report goes at the drive of the station's own data. | The first format list (packet-net/pdn-soundmodem#831). | Building it |
| "One rung slower" never lands on something faster. | The 1 kHz band's lowest rungs are slower than the most robust format. | Writing the rules down |
| Three openings, not two. | The lowest carriers need a longer opening. | Building it |
| The identification burst is not optional: the modem sends it by itself on a clock while it is transmitting, with a Morse ident beside it, and the host gives it the callsign (it does not transmit before). The agreed version left identification to the layer above. | A compliance fallback that does not depend on the host. | Tom, 26 November 2026 |
| The payload prelude gains a flag for a general extension block, a length and then tagged items that a station skips if it does not know them. | So that later fields cost nothing to add: no capability flag, no change to the datagrams. | Tom, 26 November 2026 |
| The identification burst carries the callsign behind a length byte, the capability word and tagged items, and a station sends it by itself: when ten minutes of its sample clock have passed since its last identification (or it has never identified) and it has transmitted since, queued ahead of the host's traffic. | The modem identifies by itself, whatever the host has or has not sent. | Tom, 26 November 2026 |
| An identification is due when a transmission of the station's ends and either it has never identified or ten minutes have passed since its last identification began; there is no closing identification, and an idle station never keys to identify. The Morse ident follows the same rule. | The first form had a timer that keyed an idle station once to cover what it had sent. | Tom, 27 November 2026 |
| Identify first: an identification is due when the station is about to make a transmission of its own accord (not a lone report), goes ahead of it, and the transmission follows it without a fresh wait; a lone report goes first and the identification follows it. The identification burst announces the length of the Morse that follows it in an optional item (tag 3), and every station that decodes it stays off the channel for that long. The host can tell the station when it last identified. | After the 27 November rule a cold station's first burst was followed at once by its identification and its Morse, and the other station's answer arrived while it was keyed and was lost, every time. | Tom, 28 November 2026 (packet-net/pdn-soundmodem#943) |
| The document was made exact in these places against the implemented rules. | Porting the rules line by line showed where the wording was looser than the behaviour. | The port |
| The interleaver and the training symbols are defined in this document's own terms (a shuffle driven by the scrambler's generator; a fixed table), where the prototype drew both from a software library's random generator. The training values did not change; the interleaver's permutation did. | A wire format has to be reproducible from its description. | The port |
| The modem is a link layer with addresses of its own: each datagram has a link address it is for and one it is from, carried as 4-byte keys in the runs of a From item (every data burst; each run also has a protocol byte and a count) and a For item (a burst to everyone for an address not yet located), and a burst to everyone now begins with a block of items; every datagram has a protocol byte, carried with its address in the From runs. Stations learn where an address lives from every From they decode, and send to everyone while they do not know. See docs/station-numbers.md. | A host's protocol needs addresses of its own (AX.25 callsigns, IP next hops) and a way to say what a datagram is, and the modem needs to know which station a datagram is for to choose a rate. | Tom, 27 November 2026, link addresses |
| The station has one setting, the occupied-bandwidth cap (#887). It announces the limits the cap leaves and, when it has one, its calibrated peak deviation in a Transmit item, in every identification burst and beside the capability word in a prelude, and judges every format at the drive the limit leaves it; an older station skips the item and is assumed to have no limits. A band that does not fit at drive 0 is not used, and a format whose drive is above its band's limit is rendered at the limit. A station with a calibration uses measured kHz; without one it assumes 5.85 kHz peak at full scale and the trace says the cap is unverified. | The one configuration the maintainer allowed: everything else is learned per direction between each pair. | Tom, 2 December 2026 (packet-net/pdn-soundmodem#887) |
| A station takes its own number when the host gives it its identity: at random among those it has not heard as a sender in the last ten minutes. Every identification burst carries a station id (item 1, 32 random bits made up with the number), and a burst with another id on a known number resets what was known of the number. A station that hears its own number as a sender moves; a station that has heard two ids on one number inside ten minutes sends a Clash (item 2) that names the later id, and the station named moves. A Clash waits a random 0 to 10 s, and does not move the identification clock. The numbers were set by the host (the bench) before. | Station numbers are the modem's own, random and settled among the modems; no host sees one. See docs/station-numbers.md. | Tom, 27 November 2026, station numbers |
| The identification cadence is about once per 15 minutes of active operation, and there is no Morse tail: the burst is the whole identification. A host whose licence requires another interval supplies it before the first transmission; a host that needs audible Morse sends it as a transmission of its own, at most once an hour. The Tail item (tag 3) is retired, though one heard from an older station is still honoured. | The design goals agreed on 2 December 2026: identify lawfully and sparingly, Morse at most hourly, no Morse tail. | Tom, 4 December 2026 (packet-net/pdn-soundmodem#1001) |
| The sudden test compares the later part of the payload with the earlier part's worst symbol and with the opening, where it compared the earlier part's median with the opening's and the later part's median with the earlier part's; the later part is at least three symbols, not two. | On a path quieter than the sender's own peak limit a symbol's miss is set by how hard the limit hit it, which depends on its bits and, at the robust formats (+6 dB drive), runs from 0.5 to 10 in one clean burst. The old test judged up to 1 in 7 clean first-contact bursts sudden on the simulations' quiet link (so they went unmeasured), and at format 124 missed most collisions half-way or later on a clean path, because the collision dragged the early symbols' miss up too. The new test judged none of about 27 000 clean bursts sudden and caught every collision with a stronger burst; it catches fewer interferers 20 dB under a dense burst near its threshold, which then read as the path failing. Measured over 500 bursts a signal level at three formats: docs/station-design.md, "The sudden judgement, as fixed". | Building it; packet-net/pdn-soundmodem#898, 27 November 2026 |
| Adaptive drive: a Tune item (tag 6, one byte) carries the offset this burst used and the offset advised for the other direction; the receiver raises its advice on two trials that each gain, bars a drive for ten minutes on two that do not, doubling, and takes one decibel back on any failure held against the path. Drive is tried only after the format has held ten bursts, one in four for twenty bursts then one in twenty. The sender clamps to the cap and to the measured onset, and renders above 0 with the peak lab's clip and filter. | Slice 3 of the self-tuning design: the drive headroom the peak lab measured is worth a rung in some bands, and the receiver is where the evidence is. | Tom, 2 December 2026 (packet-net/pdn-soundmodem#887, docs/adaptive-drive.md) |
| A lead-in learned per neighbour, this modem's TXDELAY: it grows by a symbol when the neighbour queries after this station answered its request, and is set from the key-up lead the neighbour measured and sent back in a Lead item (tag 7, one signed byte), keeping a 20 ms margin, between 72 and 300 ms. Kept for the neighbour; first contact and bursts to everyone keep 88 ms. | A slow key-up cut off every opening at one end and nearly silenced it (M0LTE.OfdmFm#123); a fixed 88 ms is too short for some radios and longer than others need. The key-up is a property of each radio, so it is learned once and kept. | Tom, 18 December 2026 (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123) |

## What the bench has shown

Two stations of the prototype, one process each, with nothing between them but the two Tait radios through attenuators (about -78 dBm), each started cold (packet-net/pdn-soundmodem#833).

| Run | Direction | Bursts sent | Delivered | Settled at | From cold to within one rung of that |
|---|---|---|---|---|---|
| 4 min, traffic both ways | 1 to 2 | 21 | 21 | 62 kbit/s | burst 8 |
| | 2 to 1 | 21 | 21 | 62 kbit/s | burst 12 |
| 25 min, traffic both ways | 1 to 2 | 130 | 130 | 62 kbit/s | burst 12 |
| | 2 to 1 | 130 | 129 | 62 kbit/s | burst 10 |
| 20 min, traffic one way | 1 to 2 | 96 | 96 | 62 kbit/s | burst 14 |
| 6 min, traffic both ways, measuring through the peak limit | 1 to 2 | 31 | 31 | 62 kbit/s | burst 4 |
| | 2 to 1 | 31 | 31 | 62 kbit/s | burst 3 |
| 5 min, traffic both ways, after the four faults were put right | 1 to 2 | 26 | 26 | 62 kbit/s | burst 4 |
| | 2 to 1 | 25 | 24 | 62 kbit/s | burst 3 |

- **509 of 511 bursts delivered.** The stations never keyed at once, and nothing was decoded that was not sent.
- **The two failures** (both at format 30, the top rung but one, in different runs) were each reported at once and the report was read. Each time the next four bursts went at formats 28, 28, 29 and 29, and the fifth was back at 30.
- **The slow climb was the peak limit.** Measured against the burst as built, the same path read 14 dB from a burst 6 dB over full drive and 31 dB from one at full drive, so a recommendation made from a robust burst reached only as far as the next drive class. Measured through the limit the first figure is 26 to 27 dB. The last two runs are the same path with the receiver measuring that way.
- **In traffic that goes one way the rate rose only when the sender asked**, on every third burst: 32 requests in 96 bursts, 32 lone reports, all read.
- **The margin** came down from 3 dB to 1.7 and 2.2 dB over the 130 bursts of the long run. The top rung was never recommended.
- **Two failures in 511 say nothing yet about the target of one burst in fifty**, and the trial of 1%, 2%, 5% and 10% has not been run. The numbers (30 s, ten minutes, two rungs, 3 dB) are still the first guesses, and the 30 s after which a neighbour is measured as new is the same figure.
- **With the interleaver redefined,** a further run at the same level delivered 48 of 48 bursts and settled at 62 kbit/s both ways by the third and fourth burst, as before.

What in those runs was the prototype and not the protocol:

- Its receiver takes two to three seconds to decode a burst, and eight when one fails. So after a data burst a station waited 2 s plus 0.16 s for each payload symbol for the far end, unless it heard from them sooner: the first slot, stretched. That is also how long it waited for a report it had asked for before counting a silence. Throughput by the clock was 10 to 12 kbit/s for the same reason, against 43 to 56 kbit/s over the time the bursts were on the air.
- There was no AX.25. A made-up host always had datagrams to send, in bursts of up to 2.5 s. A report that had been asked for waited up to 1.5 s for a data burst to ride on, and went alone at once from a station with no traffic.
- After a wait that ended in silence, a station held off up to 4 s more, at random, so that the two would not move together.
- Carrier sense came from the open receiver's noise above the modem's band, which a carrier quiets. That is simple and has 28 to 45 dB of contrast at this signal strength. It will not work at weak signal, where a carrier does not quiet the receiver.

### Weak paths and a changing one

The same two stations with the attenuator turned by hand (packet-net/pdn-soundmodem#834). First, each level from cold:

| Level | Traffic | Bursts delivered | Settled at |
|---|---|---|---|
| -108 dBm | both ways | 44 of 44 | 21 kbit/s each way |
| -118 dBm | both ways | 53 of 55 | 11 and 10 kbit/s |
| -120 dBm | both ways | 46 of 71 | 4 and 5 kbit/s |
| -124 dBm | one way | 31 of 35 | 1.1 kbit/s |

- **From cold, each station was within a rung of its settled rate by its second to fourth burst** at every level.
- **At -120 dBm the stations transmitted over each other** 10 times in six minutes, and that was 20 of the 25 losses. The prototype's carrier sense had run out, as expected. The modem's busy test at weak signal has to come from its own detection of a burst (packet-net/pdn-soundmodem#838).
- **At -124 dBm** the formats on the carriers up to 1.5 kHz, with their long opening, carried the traffic, and all 13 lone reports were read.

Then the path changed during a run:

- **A 10 dB drop cost one burst in each direction**, twice running (62 kbit/s, then about 50, then about 35). The report of the failed burst named a format that worked. One more burst was lost in each direction a minute or two after each drop, probing back up.
- **A path cut altogether** had both stations at the first-contact format in 65 to 80 s, and they found each other on the first burst after it came back.
- **The climb back was stuck, and is fixed.** In the first such run, the first burst heard after the cut arrived with the attenuator still part-way and measured very low, which took the whole estimate down. Every burst after it was on a narrow format, so nothing measured the rest of the band, and three and a half minutes later the two directions were at 16 and 33 kbit/s on a path that carries 62. That is where the rule that unmeasured carriers follow the measured ones up, and the rule for a neighbour not measured for 30 s, came from. With them, and the path brought back in two steps so that the stations met on a weak path first (about -120 dBm, 5 to 8 kbit/s), both climbed to 55 and 62 kbit/s in about 90 s and nine bursts after the path was restored, with nothing lost on the way. It was the first rule that brought the rest of the band back. The second applied when the stations found each other on the weak path and not at the return to full strength, since by then each had measured the other within 30 s.
- **That climb is still a staircase**, two bursts at each step, because the estimate rises by halves and each step up waits for two bursts running. Believing a large rise sooner would shorten it and has not been tried.

**Not yet tried on air:**

- more than two stations, broadcasts, and stations listening in (packet-net/pdn-soundmodem#835): run in simulation only (docs/station-design.md, "Step 8 as built"), with an assumed capture model;
- unlike radios (packet-net/pdn-soundmodem#825);
- a real link layer above it.

## Not in this version

- Tables private to a link (packet-net/pdn-soundmodem#820): a refinement once the standard formats are proven.
- Repeats and combining inside the modem (packet-net/pdn-soundmodem#836): the burst number and a spare burst type are reserved for it.
- Anything that needs more than two stations to test, beyond what packet-net/pdn-soundmodem#835 covers.

### Calibration: how a sounding's result travels

The sounding burst measures a transmitter's deviation. The result goes back in the Calibration item, and a station announces its own figure so that other receivers can anchor to it.

- **Who measures.** A station measures a sounding addressed to it, whichever station sent it. It uses its own receiver scale when it has one: a host may give it with `SetReceiveScale` when the audio layer is the station's own FM demodulator on IQ (anchor class 1), or the station derives it from the known level of a transmitter whose deviation it has been told (class 2). Without either it measures the ladder's ratios, harmonics and response, and sends 0 for the absolute figure. A figure's guard grows by 0.5 dB for each hop from the receiver that first measured an absolute one. The item says which class measured it and how many hops that is.
- **What is measured.** The middle 60 ms of each ladder step, skipping 10 ms at either end: the 1 kHz tone's level, its second and third harmonics, and the multitone's 1, 3 and 8 kHz levels. The line through the two lowest steps gives the ladder's reference; the first step more than 1 dB below it is the onset of limiting, and the line's value at full scale is the peak deviation. A ladder that departs from its line by more than 0.5 dB before that onset has something else on top of it or is not a sounding, and the station sends no Calibration for it.
- **How the figure returns.** A Calibration item is put on the next data burst to the sounding's sender. If no data goes that way, a calibration burst goes on its own after 1.5 s of the channel being clear, as a requested report waits for data: a data burst to that station with a prelude, a Transmit item when the station has one, the Calibration item, and no datagrams.
- **What the sender does with it.** A station keeps at most two measurers' figures for its own deviation, and the highest wins. It then sends its own figure in the Transmit item. With no figure it sends no Transmit item, so a reader cannot mistake unknown for zero; the item's deviation byte of 0 also means unknown.
- **When a station sounds.** A station sounds a neighbour that has shown the "measures soundings" flag, first when it first hears that flag and then once a day, when the channel has been clear for 30 s and the host has nothing queued. It sounds at most one neighbour at a time, and it asks at most two neighbours while two fresh figures are held. The first sounding carries five ladder steps, to -6 dBFS; the full seven wait for the cap join, which is what says full scale fits. A station with no figure of its own sounds the first flagged neighbour it hears even if it has been told that neighbour's figure; a figure from that neighbour does not excuse it.
- **A check between soundings.** Every decoded data or identification burst from a station whose deviation is known and whose receiver this station is anchored to, at the same format and drive as the reference, is a level check. A change of more than 1 dB against the level the calibration expects drops that station's figure, at most once an hour; it does not make this station sound anyone, because the level of their bursts says nothing about this station's transmitter. Their next sounding replaces the figure.
- **A sounding lost to a collision.** The Calibration item is simply not sent when the measurement fails its linearity check, and none of the figures are used. A sounding that gets no Calibration back is tried again after 5, 20 and 60 minutes, then daily, so a first contact is not left unverified for a day after one collision.
- **An older station.** It reads the sounding's header, does not know burst type 3, and holds the channel while it hears signal. The header's payload-symbol field carries the tone's length rounded up to a whole number of four symbols, so a station that holds for the header's length holds long enough. It skips the Transmit and Calibration items as unknown tags, as it does every tag it does not know, and reads every other burst as before.
