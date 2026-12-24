namespace M0LTE.OfdmFm;

// The lead-in, learned per neighbour: this modem's TXDELAY (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123).
//
// Every burst starts with silence, the lead-in, so that the transmitter is up before the opening. A radio that keys up slower than the lead-in loses the start of the opening, and a burst whose opening is cut
// short is usually not read at all: the receiver sees nothing it can name, so no report says what went wrong. A lead-in longer than the key-up costs airtime on every burst. The key-up is a property of the sending
// radio, so the lead-in is learned for each neighbour and kept.
//
// Too short is learned by the sender, from the neighbour asking again. The neighbour asked for a report (a data burst that asked, or a query), this station heard it and sent the neighbour a burst after it,
// and the neighbour then queried: it heard nothing addressed to it in its wait, so this station's burst did not reach it. Three such in a row, each within 75 s of the last, on a path this station hears well, with no sign between that the neighbour heard
// this station, grow the lead-in for it by one symbol; the first sign after that it was heard adds one more, as a margin. An ordinary loss on a clean path does not come three times running, and one that might be this station missing the neighbour's
// burst rather than the neighbour missing this one is not counted.
//
// Too long is seen only by a receiver that knows when the carrier came up, by the radio's indication or by its own audio going quiet (Station.KeyUp.cs). It sends the smallest lead it measured on the sender's
// last few bursts to it back in the Lead item, and the sender sets its lead-in to what it used less that, plus a margin. A lead measured below the margin, or below nothing, lengthens it the same way.
//
// First contact, bursts to everyone, identifications and soundings keep the default (Tom, 18 December 2026: no extra airtime for an ordinary radio).

public sealed partial class Station
{
    /// <summary>The Lead item's tag: one signed byte, the smallest key-up lead the sender of the item measured on the addressee's latest bursts, in units of <see cref="LeadUnitSamples"/>.</summary>
    internal const byte LeadTag = 7;

    /// <summary>The Lead item's bytes in the extension block: tag, length and the value.</summary>
    internal const int LeadItemBytes = 3;

    /// <summary>The Lead item's unit, samples (4 ms).</summary>
    internal const int LeadUnitSamples = 192;

    /// <summary>
    /// What a sender keeps over the key-up it has worked out, samples (20 ms): the receiver's notice of the carrier and the key-up's own spread from one key-up to the next, about 10 ms each (#842).
    /// </summary>
    internal const int LeadMarginSamples = 960;

    /// <summary>
    /// The shortest lead-in, samples (72 ms, a whole number of the Lead item's units). A reply in the first slot has its first training sample the first slot's clear time plus the lead-in after the burst it answers, and the far end ignores what comes
    /// within <see cref="MuteAfterOwnTransmission"/> (100 ms) of its own burst: 50 + 72 leaves 22 ms.
    /// </summary>
    internal const int LeadFloorSamples = 3456;

    /// <summary>
    /// The longest lead-in, samples (300 ms). What it adds over the default, at most 212 ms, counts against the 300 ms a host may put in front of a burst (<see cref="ChannelAccess.MaxHostLead"/>), which the notice and
    /// reply-wait arithmetic already allows for: a host using the learned lead-in puts no lead of its own in front.
    /// </summary>
    internal const int LeadMaxSamples = 14400;

    /// <summary>What a growth adds to the lead-in, samples: one symbol (44 ms).</summary>
    internal const int LeadStepSamples = BurstRenderer.SymbolSamples;

    /// <summary>
    /// The least rate this station must recommend for the neighbour, kbit/s, for lost answers to count against the lead-in: 10. Below it the path from the neighbour is weak or hit often, and the path in the other
    /// direction can be expected to lose answers for the same reasons. Two hours of heavy impulses grew a lead-in on three runs of eight without it, each time at 3.6 or 0.22 kbit/s; a slow key-up on a good path
    /// is heard at the top rates. A starting value.
    /// </summary>
    internal const double LeadCleanPathKbit = 10.0;

    /// <summary>Lost answers in a row, with no sign between that the neighbour heard this station, before the lead-in grows: three. Five learned a slow key-up twice as slowly and still grew a lead-in under heavy impulses without <see cref="LeadCleanPathKbit"/>.</summary>
    internal const int LeadMissesToGrow = 3;

    /// <summary>Bursts measured before a Lead item is sent, and sent at one lead-in before an item is acted on: three, so that the smallest is a fair figure and is of bursts at the lead-in now in use.</summary>
    internal const int LeadWindow = 3;

    /// <summary>The least shortening worth making, samples (10 ms): less is left alone, so the lead-in does not hunt.</summary>
    internal const int LeadHysteresisSamples = 480;

    /// <summary>
    /// How long before a query this station's burst must have ended, beyond a detection latency, to have been read before the neighbour decided to ask again, samples (1 s): the query waits for the channel after it is
    /// decided, so a burst that ended just before the query began may have come too late, held back by a busy channel, and is not taken for a lost one.
    /// </summary>
    internal const int LeadAccessAllowanceSamples = SampleRate;

    /// <summary>How long after hearing a neighbour's request its query still says the answer was lost, samples (75 s): the longest query wait, a minute, and its spread, with room.</summary>
    internal const long LeadAskWindowSamples = 75L * 48000;

    private readonly byte[] _leadItemValue = new byte[1];
    private readonly long[] _askHeardAt = NewSampleMarks();
    private readonly long[] _sentToAt = NewSampleMarks();
    private readonly int[] _lastBurstNumber = NewNumberMarks();

    private static long[] NewSampleMarks()
    {
        var marks = new long[64];
        Array.Fill(marks, -1L);
        return marks;
    }

    private static int[] NewNumberMarks()
    {
        var marks = new int[64];
        Array.Fill(marks, -1);
        return marks;
    }

    /// <summary>The lead-ins changed since the station started: the times one was lengthened and shortened. For tests.</summary>
    internal int LeadsLengthened { get; private set; }

    internal int LeadsShortened { get; private set; }

    /// <summary>Lead items written and read since the station started. For tests.</summary>
    internal int LeadItemsSent { get; private set; }

    /// <summary>Lead items that went in a burst of their own, in place of a report, since the station started. For tests.</summary>
    internal int LeadNoticesSent { get; private set; }

    internal int LeadItemsRead { get; private set; }

    /// <summary>The lead-in this station uses for bursts to <paramref name="dest"/>, samples: the default for everyone and for a station it holds nothing about.</summary>
    internal int LeadFor(int dest) =>
        dest != 0 && _link.TryGetNeighbour(dest, out LinkNeighbour? nb) && nb is not null ? nb.LeadSamples : BurstRenderer.DefaultLeadSamples;

    /// <summary>
    /// A query came from <paramref name="sender"/>, read from sample <paramref name="start"/>. If this station heard the neighbour's previous request for a report within <see cref="LeadAskWindowSamples"/>, sent the
    /// neighbour a burst after it that ended at least a detection latency and <see cref="LeadAccessAllowanceSamples"/> before the query began (so the neighbour had read it, if it could, before it decided to ask again), the burst did not reach the neighbour. Three such in a row, each within
    /// <see cref="LeadAskWindowSamples"/> of the one before and with no sign between that the neighbour heard this station, grow the lead-in for it by a step.
    /// </summary>
    private void NoteQueryForLead(int sender, long start, long end)
    {
        long asked = _askHeardAt[sender];
        long sent = _sentToAt[sender];
        _askHeardAt[sender] = end;
        if (asked < 0 || sent <= asked || start - sent < ChannelAccess.DetectionLatency + LeadAccessAllowanceSamples || start - asked > LeadAskWindowSamples)
        {
            return;
        }

        LinkNeighbour nb = _link.NeighbourAt(sender, ClockSeconds(end));
        if (nb.Recommended is not int heard || StandardFormats.Rate(heard) < LeadCleanPathKbit)
        {
            // This station hears the neighbour only at a low rate: the path, or what lands on it, explains a lost answer, and a longer lead-in would not help. A slow key-up shows as answers lost on a path
            // this station hears well.
            nb.LeadMisses = 0;
            return;
        }

        if (nb.LeadMisses > 0 && start - nb.LeadMissAt > LeadAskWindowSamples)
        {
            // In a row means one run of the neighbour's queries: a loss long after the last is a new run.
            nb.LeadMisses = 0;
        }

        nb.LeadMissAt = start;
        if (++nb.LeadMisses < LeadMissesToGrow || nb.LeadSamples >= LeadMaxSamples)
        {
            return;
        }

        nb.LeadMisses = 0;
        nb.LeadMarginOwed = true;
        SetLead(sender, nb, Math.Min(LeadMaxSamples, nb.LeadSamples + LeadStepSamples), null, margin: false);
    }

    /// <summary>
    /// A sign that <paramref name="sender"/> heard this station: a report to it (not a query), or a reply to one of its bursts. The run of lost answers starts again; after a growth from them, the first such sign adds
    /// one more step, so the lead-in is the first that worked and a margin.
    /// </summary>
    private void NoteHeardByForLead(int sender)
    {
        if (sender is < 1 or > 63 || !_link.TryGetNeighbour(sender, out LinkNeighbour? nb) || nb is null)
        {
            return;
        }

        nb.LeadMisses = 0;
        if (nb.LeadMarginOwed)
        {
            nb.LeadMarginOwed = false;
            if (nb.LeadSamples < LeadMaxSamples)
            {
                SetLead(sender, nb, Math.Min(LeadMaxSamples, nb.LeadSamples + LeadStepSamples), null, margin: true);
            }
        }
    }

    /// <summary>
    /// A header that carries a burst number (a data or identification burst) was read from <paramref name="sender"/>. A number that skips one means this station missed a burst of the neighbour's, which may have been
    /// a request it did not answer: the request last heard and the run of lost answers no longer say anything about this station's bursts.
    /// </summary>
    private void NoteBurstNumberForLead(int sender, int number)
    {
        if (sender is < 1 or > 63)
        {
            return;
        }

        int last = _lastBurstNumber[sender];
        _lastBurstNumber[sender] = number;
        if (last < 0 || number == ((last + 1) & 15))
        {
            return;
        }

        _askHeardAt[sender] = -1;
        if (_link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null)
        {
            nb.LeadMisses = 0;
        }
    }

    /// <summary>The neighbour asked this station for a report in a data burst, read to its end at <paramref name="end"/>.</summary>
    private void NoteAskForLead(int sender, long end) => _askHeardAt[sender] = end;

    /// <summary>A burst addressed to <paramref name="dest"/> ended on air at <paramref name="end"/>.</summary>
    private void NoteSentForLead(int dest, long end)
    {
        if (dest is >= 1 and <= 63)
        {
            _sentToAt[dest] = end;
        }
    }

    /// <summary>What this station knew of a number's lead-in bookkeeping goes with the number.</summary>
    private void ForgetLead(int who)
    {
        _askHeardAt[who] = -1;
        _sentToAt[who] = -1;
        _lastBurstNumber[who] = -1;
    }

    /// <summary>A data burst went to <paramref name="dest"/> at the lead-in in use.</summary>
    private void NoteLeadBurstSent(int dest)
    {
        if (_link.TryGetNeighbour(dest, out LinkNeighbour? nb) && nb is not null)
        {
            nb.LeadBurstsSent++;
        }

        ConsiderLeadTrial(dest, ClockSeconds(SampleCount));
    }

    /// <summary>
    /// A key-up lead was measured on a burst from <paramref name="sender"/> to this station, samples: kept for the next Lead item to it. A lead more than the margin away from the last one measured means the sender
    /// changed its lead-in, so the figures from before it are dropped.
    /// </summary>
    private void NoteLeadSeen(int sender, int lead)
    {
        if (sender is < 1 or > 63)
        {
            return;
        }

        LinkNeighbour nb = _link.NeighbourAt(sender, ClockSeconds(SampleCount));
        if (nb.LeadSeenCount > 0 && Math.Abs(lead - nb.LeadSeenLast) > LeadMarginSamples && !(lead < 0 && nb.LeadSeenLast < 0))
        {
            // Not for two leads below nothing: a key-up that varies from one transmission to the next leaves starts short by different amounts, and the longest of them is what
            // the lead-in has to cover.
            nb.LeadSeenMin = int.MaxValue;
            nb.LeadSeenCount = 0;
        }

        nb.LeadSeenLast = lead;
        nb.LeadSeenMin = Math.Min(nb.LeadSeenMin, lead);
        nb.LeadSeenCount++;
        nb.LeadWholeRun = 0;
    }

    /// <summary>
    /// A burst from <paramref name="sender"/> to this station arrived whole and there was no carrier edge to time it against. Three such running drop the figures kept for the next
    /// Lead item that say the start of its bursts was missing: whatever took those starts is no longer doing so. One or two do not, because a key-up that varies from one
    /// transmission to the next leaves some starts whole between the ones it cuts.
    /// </summary>
    private void NoteLeadWhole(int sender)
    {
        if (sender is < 1 or > 63 || !_link.TryGetNeighbour(sender, out LinkNeighbour? nb) || nb is null || nb.LeadSeenCount == 0 || nb.LeadSeenLast >= 0)
        {
            return;
        }

        if (++nb.LeadWholeRun < LeadWindow)
        {
            return;
        }

        nb.LeadWholeRun = 0;
        nb.LeadSeenMin = int.MaxValue;
        nb.LeadSeenCount = 0;
    }

    /// <summary>
    /// The Lead item's value for <paramref name="dest"/>, or null when none is due: <see cref="LeadWindow"/> of its bursts have been measured since the last item, their smallest lead says the sender should change
    /// (under the margin, or more than the margin and <see cref="LeadHysteresisSamples"/> over it), and the same value has not already gone twice. A station that never sees a carrier edge measures nothing and sends none.
    /// </summary>
    private byte? LeadDue(int dest)
    {
        if (!_link.TryGetNeighbour(dest, out LinkNeighbour? nb) || nb is null || nb.LeadSeenCount < LeadWindow)
        {
            return null;
        }

        int seen = nb.LeadSeenMin;
        if (seen >= LeadMarginSamples && seen <= LeadMarginSamples + LeadHysteresisSamples)
        {
            return null;
        }

        byte value = unchecked((byte)(sbyte)Math.Clamp((int)Math.Round(seen / (double)LeadUnitSamples), sbyte.MinValue, sbyte.MaxValue));
        return SameLeadValue(nb, value) && nb.LeadSentRepeats >= 2 ? null : value;
    }

    /// <summary>
    /// Whether <paramref name="value"/> is the figure last sent to this neighbour. A figure below nothing is the same within the margin: it is measured from an opening, a few milliseconds
    /// either way from burst to burst, and a sender that does not act on it must not be told again for every unit it wanders.
    /// </summary>
    private static bool SameLeadValue(LinkNeighbour nb, byte value)
    {
        if (nb.LeadSentValue == value)
        {
            return true;
        }

        int now = unchecked((sbyte)value);
        int last = nb.LeadSentValue is >= 0 and <= 255 ? unchecked((sbyte)(byte)nb.LeadSentValue) : int.MinValue;
        return now < 0 && last != int.MinValue && last < 0 && Math.Abs(now - last) * LeadUnitSamples <= LeadMarginSamples;
    }

    /// <summary>
    /// The figure to send <paramref name="dest"/> in a burst of its own, or null: a Lead item is due and says the start of that station's bursts is not arriving. Such a figure does not
    /// wait for traffic to ride on, because a station with nothing to send would never deliver it and the far end would stay on the slow formats whose opening survives its key-up. It
    /// goes in place of a report the far end asked for, so it adds no transmission; and since a figure goes twice and then not again, a far end that does not act on it hears it twice.
    /// </summary>
    private byte? LeadNoticeDue(int dest) => LeadDue(dest) is byte value && unchecked((sbyte)value) < 0 ? value : null;

    /// <summary>Writes the Lead item due for <paramref name="dest"/> into the burst being built, and starts the receiver's window again.</summary>
    private void WriteLead(int dest, byte value)
    {
        LinkNeighbour nb = _link.NeighbourAt(dest, ClockSeconds(SampleCount));
        _leadItemValue[0] = value;
        nb.LeadSentRepeats = SameLeadValue(nb, value) ? nb.LeadSentRepeats + 1 : 1;
        nb.LeadSentValue = value;
        nb.LeadSeenMin = int.MaxValue;
        nb.LeadSeenCount = 0;
        LeadItemsSent++;
    }

    /// <summary>
    /// Reads the Lead item of a data burst to this station: the smallest lead <paramref name="sender"/> measured on this station's latest bursts. The key-up is the lead-in in use less that figure, and the
    /// lead-in becomes the key-up and the margin, within the floor and the longest. Taken only once <see cref="LeadWindow"/> bursts have gone at the lead-in in use, so a figure from before a change is not taken twice.
    /// </summary>
    private void ReadLeadItem(ExtensionReader items, int sender, double now)
    {
        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag != LeadTag || value.Length < 1)
            {
                continue;
            }

            LeadItemsRead++;
            TakeLeadFigure(sender, unchecked((sbyte)value[0]) * LeadUnitSamples, now);
            return;
        }
    }

    /// <summary>
    /// Acts on the lead <paramref name="sender"/> measured on this station's latest bursts, <paramref name="seen"/> samples: see <see cref="ReadLeadItem"/>. A figure below nothing says the start
    /// of this station's bursts did not arrive, by that much. If the lead-in was already lengthened on such a figure and the next still shows half as much missing or more, the cause is not
    /// this station's key-up: the lengthening is undone and such figures from that station are not acted on again.
    /// </summary>
    internal void TakeLeadFigure(int sender, int seen, double now)
    {
        LinkNeighbour nb = _link.NeighbourAt(sender, now);
        if (nb.LeadBurstsSent < LeadWindow)
        {
            return;
        }

        if (seen < 0)
        {
            if (now < nb.LeadCutBarredUntil)
            {
                return;
            }

            if (nb.LeadBeforeCut != 0)
            {
                // The lead-in was lengthened on such a figure. If that was the cure, this figure shows less missing by about what was added; a lengthening that has not taken
                // away at least half of itself was not what the start needed (a receiver that mutes the start of everything, a fade taken for a key-up), and a longer lead-in
                // only costs airtime. It goes back, and such figures from them are left alone for ten minutes. This holds at the longest lead-in as anywhere, and however long
                // after the lengthening the figure comes.
                int added = nb.LeadSamples - nb.LeadBeforeCut;
                int gained = seen - nb.LeadCutSeen;
                int before = nb.LeadBeforeCut;
                nb.LeadBeforeCut = 0;
                if (gained * 2 < added)
                {
                    nb.LeadCutBarredUntil = now + LeadCutBarSeconds;
                    nb.LeadMarginOwed = false;
                    nb.LeadShort = 0;
                    SetLead(sender, nb, before, seen, margin: false);
                    return;
                }
            }
        }
        else
        {
            nb.LeadBeforeCut = 0;
        }

        int keyUp = nb.LeadSamples - seen;
        int lead = Math.Clamp(keyUp + LeadMarginSamples, LeadFloorSamples, LeadMaxSamples);
        lead = (lead + LeadUnitSamples - 1) / LeadUnitSamples * LeadUnitSamples;
        if (lead > nb.LeadSamples || nb.LeadSamples - lead >= LeadHysteresisSamples)
        {
            nb.LeadMarginOwed = false;
            if (seen < 0 && lead > nb.LeadSamples)
            {
                nb.LeadBeforeCut = nb.LeadSamples;
                nb.LeadCutSeen = seen;
                if (nb.LeadShort == 0)
                {
                    // What the lead-in was before the far end's figures lengthened it: tried again now and then (LeadTrialDue), so that it is never left long on belief alone.
                    nb.LeadShort = nb.LeadSamples;
                    nb.LeadTrialWait = LeadTrialFirstSeconds;
                }

                nb.LeadTrialAt = now + nb.LeadTrialWait;
            }
            else if (seen >= 0)
            {
                nb.LeadShort = 0;
            }

            SetLead(sender, nb, lead, seen, margin: false);
        }
    }

    /// <summary>How long figures below nothing from a neighbour are left alone after a lengthening on one did not help, seconds: ten minutes, as the other bars last.</summary>
    internal const double LeadCutBarSeconds = 600.0;

    /// <summary>How long after a lengthening on the far end's figure the shorter lead-in is first tried again, seconds: five minutes. Each trial that fails doubles the wait, to a day at most.</summary>
    internal const double LeadTrialFirstSeconds = 300.0;

    internal const double LeadTrialLongestSeconds = 86400.0;

    /// <summary>
    /// A data burst has gone to <paramref name="dest"/>. If the far end's figures lengthened the lead-in for it by a symbol or more and a trial is due, a query is owed that will go at
    /// the lead-in from before (<see cref="LeadForQuery"/>). A lengthening rests on what the far end measured, and nothing a receiver without a carrier edge sees says a lead-in is
    /// longer than it need be; so the shorter one is tried now and then, on the burst that can best afford to fail: a query is a header and no more, and one that goes unanswered is
    /// asked again two seconds later at the lead-in in use. Answered, the shorter lead-in works and is kept. Unanswered, the lead-in stays and the next trial waits twice as long.
    /// </summary>
    private void ConsiderLeadTrial(int dest, double now)
    {
        if (!LeadTrialDue(dest, now) || _queryAttempt[dest] != 0 || QueriesSuspended)
        {
            return;
        }

        _leadTrialQuery[dest] = true;
        OweQuery(dest, SampleCount, 1);
    }

    /// <summary>Whether the shorter lead-in for <paramref name="dest"/> is due a trial.</summary>
    internal bool LeadTrialDue(int dest, double now) =>
        dest is >= 1 and <= 63 && _link.TryGetNeighbour(dest, out LinkNeighbour? nb) && nb is not null && !nb.LeadTrialPending
        && nb.LeadShort != 0 && nb.LeadSamples - nb.LeadShort >= LeadStepSamples && now >= nb.LeadTrialAt;

    private readonly bool[] _leadTrialQuery = new bool[64];

    /// <summary>The lead-in for a query to <paramref name="dest"/>: the one kept for it, or the shorter one when this query is the trial of it.</summary>
    private int LeadForQuery(int dest, int attempt)
    {
        if (!_leadTrialQuery[dest] || attempt != 1 || !_link.TryGetNeighbour(dest, out LinkNeighbour? nb) || nb is null || nb.LeadShort == 0)
        {
            _leadTrialQuery[dest] = false;
            return LeadFor(dest);
        }

        _leadTrialQuery[dest] = false;
        nb.LeadTrialPending = true;
        LeadTrials++;
        return nb.LeadShort;
    }

    /// <summary>The query sent to <paramref name="who"/> at the shorter lead-in was answered: the shorter lead-in works, and is kept.</summary>
    internal void LeadTrialAnswered(int who)
    {
        if (who is < 1 or > 63 || !_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null || !nb.LeadTrialPending)
        {
            return;
        }

        nb.LeadTrialPending = false;
        int lead = nb.LeadShort;
        nb.LeadShort = 0;
        nb.LeadBeforeCut = 0;
        if (lead != 0 && lead < nb.LeadSamples)
        {
            SetLead(who, nb, lead, null, margin: false, trial: true);
        }
    }

    /// <summary>The query sent to <paramref name="who"/> at the shorter lead-in went unanswered: the lead-in stays, and the next trial waits twice as long.</summary>
    internal void LeadTrialUnanswered(int who, double now)
    {
        if (who is < 1 or > 63 || !_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null || !nb.LeadTrialPending)
        {
            return;
        }

        nb.LeadTrialPending = false;
        nb.LeadTrialWait = Math.Min(LeadTrialLongestSeconds, nb.LeadTrialWait * 2);
        nb.LeadTrialAt = now + nb.LeadTrialWait;
    }

    /// <summary>For a test: marks the trial of the shorter lead-in for <paramref name="dest"/> as sent, as a query at it does.</summary>
    internal void StartLeadTrialForTest(int dest)
    {
        _leadTrialQuery[dest] = true;
        LeadForQuery(dest, 1);
    }

    /// <summary>Queries sent at the shorter lead-in on trial since the station started. For tests.</summary>
    internal int LeadTrials { get; private set; }

    private void SetLead(int who, LinkNeighbour nb, int lead, int? seen, bool margin, bool trial = false)
    {
        if (lead > nb.LeadSamples)
        {
            LeadsLengthened++;
        }
        else
        {
            LeadsShortened++;
        }

        nb.LeadSamples = lead;
        nb.LeadBurstsSent = 0;
        if (WantsFlow())
        {
            string name = StationName(who);
            Flow(seen is int s ? TraceText.LeadMeasured(name, lead / 48.0, s / 48.0) : margin ? TraceText.LeadMargin(name, lead / 48.0) : trial ? TraceText.LeadTrialKept(name, lead / 48.0) : TraceText.LeadLengthened(name, lead / 48.0));
        }
    }
}
