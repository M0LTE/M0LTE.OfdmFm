namespace M0LTE.OfdmFm;

// The lead-in, learned per neighbour: this modem's TXDELAY (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123).
//
// Every burst starts with silence, the lead-in, so that the transmitter is up before the opening. A radio that keys up slower than the lead-in loses the start of the opening, and a burst whose opening is cut
// short is usually not read at all: the receiver sees nothing it can name, so no report says what went wrong. A lead-in longer than the key-up costs airtime on every burst. The key-up is a property of the sending
// radio, so the lead-in is learned for each neighbour and kept.
//
// Too short is learned by the sender, from the neighbour asking again. The neighbour asked for a report (a data burst that asked, or a query), this station heard it and sent the neighbour a burst after it,
// and the neighbour then queried: it heard nothing addressed to it in its wait, so this station's burst did not reach it. Three such in a row, each within 75 s of the last, with no sign between that the neighbour heard
// this station and none of the neighbour's own bursts lost or failed here over the same stretch, grow the lead-in for it by one symbol; the first sign after that it was heard adds one more, as a margin. What counts is the
// asymmetry (M0LTE.OfdmFm#133): this station's bursts go missing while the neighbour's come through, which a path that loses bursts for its own reasons does not do, whatever its rate.
//
// A key-up a little longer than the lead-in can hide behind a long opening: a burst on the 3 kHz or 1.5 kHz bands has three or six training symbols and is still read with the first cut off, but the cut
// spoils the receiver's measurement of it, so it recommends that band and never a full-band one, whose single training symbol the cut would take. Nothing is lost, so nothing above counts. When the neighbour keeps
// recommending a long opening, and has never recommended a full one at this lead-in, while this station hears the neighbour on a full one, this station tries a lead-in two symbols longer for a few bursts, once from each lead-in, and keeps it only if the neighbour then
// recommends, three times running, a format with a full opening faster than any it recommended at the lead-in before.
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
    /// Lost answers in a row, with no sign between that the neighbour heard this station and none of the neighbour's bursts lost or failed here, before the lead-in grows, on a path that loses no more than
    /// <see cref="LeadSettledLoss"/>: three. On a path that loses more, more are needed (<see cref="LeadMissesNeeded"/>).
    /// </summary>
    internal const int LeadMissesToGrow = 3;

    /// <summary>
    /// The share of bursts the rate adaptation lets a path lose, about one in fifty: the margin falls by <see cref="LinkAdaptation.MarginDown"/> on each burst that decodes and rises by
    /// <see cref="LinkAdaptation.MarginUp"/> on each that fails, so it settles where they balance (docs/adaptation-protocol.md, "The margin"). No path is taken to lose less.
    /// </summary>
    internal const double LeadSettledLoss = LinkAdaptation.MarginDown / (LinkAdaptation.MarginUp + LinkAdaptation.MarginDown);

    /// <summary>What a lead-in trial adds, samples: two symbols (88 ms), a step to cover the cut and one in hand, as a growth and its margin do.</summary>
    internal const int LeadProbeSamples = 2 * LeadStepSamples;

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
    private readonly int[] _askFailures = new int[64];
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

    /// <summary>Lead-in trials started since the station started, and those kept. For tests.</summary>
    internal int LeadTrials { get; private set; }

    internal int LeadTrialsKept { get; private set; }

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
        int askFailures = _askFailures[sender];
        LinkNeighbour nb = _link.NeighbourAt(sender, ClockSeconds(end));
        _askHeardAt[sender] = end;
        _askFailures[sender] = nb.FailedFromThem;
        if (asked < 0 || sent <= asked || start - sent < ChannelAccess.DetectionLatency + LeadAccessAllowanceSamples || start - asked > LeadAskWindowSamples)
        {
            return;
        }

        if (nb.FailedFromThem != askFailures)
        {
            // A burst of the neighbour's failed here between its request and its query: the path is losing bursts both ways, and that explains a lost answer as well as a short lead-in would.
            nb.LeadMisses = 0;
            return;
        }

        if (nb.LeadMisses > 0 && (start - nb.LeadMissAt > LeadAskWindowSamples || nb.FailedFromThem != nb.LeadRunFailures))
        {
            // In a row means one run of the neighbour's queries, with every burst of the neighbour's read cleanly across it: a loss long after the last, or after one of the neighbour's bursts failed here, is a new run.
            nb.LeadMisses = 0;
        }

        if (nb.LeadMisses == 0)
        {
            nb.LeadRunFailures = askFailures;
        }

        nb.LeadMissAt = start;
        if (++nb.LeadMisses < LeadMissesNeeded(nb) || nb.LeadSamples >= LeadMaxSamples)
        {
            return;
        }

        nb.LeadMisses = 0;
        nb.LeadMarginOwed = true;
        EndLeadProbe(nb);
        SetLead(sender, nb, Math.Min(LeadMaxSamples, nb.LeadSamples + LeadStepSamples), null, margin: false);
    }

    /// <summary>
    /// Lost answers in a row that grow the lead-in for <paramref name="nb"/>: as unlikely, on a path that loses bursts alike both ways, as <see cref="LeadMissesToGrow"/> on a path that loses
    /// <see cref="LeadSettledLoss"/>. The chance the path from the neighbour loses a burst is taken from its bursts this station has read and not read, and no less than <see cref="LeadSettledLoss"/>:
    /// three at or below that, four at one in twenty, six at one in ten, eight at one in five, eighteen at one in two (M0LTE.OfdmFm#133).
    /// </summary>
    internal static int LeadMissesNeeded(LinkNeighbour nb)
    {
        int seen = nb.FailedFromThem + nb.DecodedFromThem;
        double loss = seen == 0 ? 0.0 : nb.FailedFromThem / (double)seen;
        if (loss <= LeadSettledLoss)
        {
            return LeadMissesToGrow;
        }

        if (loss >= 1.0)
        {
            return int.MaxValue;
        }

        return (int)Math.Ceiling(LeadMissesToGrow * Math.Log(LeadSettledLoss) / Math.Log(loss));
    }

    /// <summary>
    /// <paramref name="sender"/> recommended <paramref name="format"/> to this station, in a report alone or in a data burst's prelude, <paramref name="failed"/> when it said this station's last burst failed. Runs the lead-in trial: starts one when the neighbour has recommended a
    /// long opening <see cref="LeadWindow"/> times in a row, each after another burst of this station's, and never a full one at the lead-in in use, while this station recommends it a full one, and judges a running one on the reports about bursts
    /// sent at its lead-in: kept on <see cref="LeadWindow"/> in a row recommending a full opening faster than anything recommended at the old lead-in, dropped after <see cref="LeadWindow"/> bursts measured with no rise.
    /// </summary>
    private void NoteReportForLead(int sender, int format, bool failed)
    {
        if (sender is < 1 or > 63 || !_link.TryGetNeighbour(sender, out LinkNeighbour? nb) || nb is null)
        {
            return;
        }

        FormatSpec told = StandardFormats.Describe(format);
        if (nb.LeadProbeFrom >= 0)
        {
            if (nb.LeadBurstsSent == nb.LeadProbeBursts)
            {
                // Not about a burst at the trial's lead-in, or about the same one as the last report: not a new measurement.
                return;
            }

            nb.LeadProbeBursts = nb.LeadBurstsSent;
            if (!failed && told.Opening == FormatOpening.Full && told.KbitPerSecond > nb.LeadProbeBeforeKbit)
            {
                // The neighbour read this station's burst and recommends a full opening faster than anything it recommended at the lead-in before. Three such in a row, as the other lead-in rules take
                // three, and the start of this station's bursts was being lost: the longer lead-in is kept. A report that says the burst failed is not one: what it recommends comes after a loss.
                if (++nb.LeadProbeWins < LeadWindow)
                {
                    return;
                }

                nb.LeadProbeFrom = -1;
                nb.LeadBestKbit = told.KbitPerSecond;
                LeadTrialsKept++;
                if (WantsFlow())
                {
                    Flow(TraceText.LeadProbeKept(StationName(sender), nb.LeadSamples / 48.0));
                }

                return;
            }

            nb.LeadProbeWins = 0;
            if (told.KbitPerSecond > nb.LeadProbeHighKbit)
            {
                // Still climbing: the neighbour's estimate rises by steps, a burst or two each, so the trial goes on while it pays.
                nb.LeadProbeHighKbit = told.KbitPerSecond;
                nb.LeadProbeReports = 0;
                return;
            }

            if (++nb.LeadProbeReports >= LeadWindow)
            {
                // Three bursts at the longer lead-in measured with no rise: the path, not the key-up, is what limits the neighbour's recommendation.
                int back = nb.LeadProbeFrom;
                nb.LeadProbeFrom = -1;
                SetLead(sender, nb, back, null, margin: false, trial: true);
                nb.LeadBestKbit = nb.LeadProbeBeforeKbit;
                if (WantsFlow())
                {
                    Flow(TraceText.LeadProbeDropped(StationName(sender), back / 48.0));
                }
            }

            return;
        }

        nb.LeadBestKbit = Math.Max(nb.LeadBestKbit, told.KbitPerSecond);
        if (told.Opening == FormatOpening.Full)
        {
            // The neighbour's measurement of this station's bursts is good enough for a full opening at this lead-in: their start is not being lost, and no trial is made from it.
            nb.LeadFullSeen = true;
        }

        if (told.Opening == FormatOpening.Full || nb.Recommended is not int heard || StandardFormats.Describe(heard).Opening != FormatOpening.Full)
        {
            nb.LeadLongOpenings = 0;
            nb.LeadLongFormat = -1;
            return;
        }

        if (format != nb.LeadLongFormat)
        {
            nb.LeadLongFormat = format;
            nb.LeadLongOpenings = 1;
            nb.LeadLongBursts = nb.LeadBurstsSent;
            return;
        }

        if (nb.LeadBurstsSent == nb.LeadLongBursts)
        {
            // The same recommendation again with no new burst of this station's to measure: not a new measurement.
            return;
        }

        // The same recommendation after another burst of this station's: the neighbour's measurement of it has settled at the lead-in in use.
        nb.LeadLongBursts = nb.LeadBurstsSent;
        if (++nb.LeadLongOpenings < LeadWindow || nb.LeadFullSeen || nb.LeadMeasuredByThem || nb.LeadMarginOwed || nb.LeadProbedFrom == nb.LeadSamples || nb.LeadSamples >= LeadMaxSamples)
        {
            return;
        }

        nb.LeadProbedFrom = nb.LeadSamples;
        nb.LeadProbeFrom = nb.LeadSamples;
        nb.LeadProbeBeforeKbit = nb.LeadBestKbit;
        nb.LeadProbeHighKbit = told.KbitPerSecond;
        nb.LeadProbeReports = 0;
        nb.LeadProbeWins = 0;
        nb.LeadProbeBursts = 0;
        LeadTrials++;
        SetLead(sender, nb, Math.Min(LeadMaxSamples, nb.LeadSamples + LeadProbeSamples), null, margin: false, trial: true);
        if (WantsFlow())
        {
            Flow(TraceText.LeadProbing(StationName(sender), nb.LeadSamples / 48.0));
        }
    }

    /// <summary>Other evidence has set the lead-in: a trial that was running ends with it.</summary>
    private static void EndLeadProbe(LinkNeighbour nb) => nb.LeadProbeFrom = -1;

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

    /// <summary>A data burst from <paramref name="sender"/>, to anyone, whose header was read: counted as decoded or failed, for how often the path from the neighbour loses a burst.</summary>
    private void NoteDataForLead(int sender, bool decoded)
    {
        if (sender is < 1 or > 63 || !_link.TryGetNeighbour(sender, out LinkNeighbour? nb) || nb is null)
        {
            return;
        }

        if (decoded)
        {
            nb.DecodedFromThem++;
        }
        else
        {
            nb.FailedFromThem++;
        }
    }

    /// <summary>The neighbour asked this station for a report in a data burst, read to its end at <paramref name="end"/>.</summary>
    private void NoteAskForLead(int sender, long end)
    {
        _askHeardAt[sender] = end;
        _askFailures[sender] = _link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null ? nb.FailedFromThem : 0;
    }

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
        _askFailures[who] = 0;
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
        if (nb.LeadSeenCount > 0 && Math.Abs(lead - nb.LeadSeenLast) > LeadMarginSamples)
        {
            nb.LeadSeenMin = int.MaxValue;
            nb.LeadSeenCount = 0;
        }

        nb.LeadSeenLast = lead;
        nb.LeadSeenMin = Math.Min(nb.LeadSeenMin, lead);
        nb.LeadSeenCount++;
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
        return nb.LeadSentValue == value && nb.LeadSentRepeats >= 2 ? null : value;
    }

    /// <summary>Writes the Lead item due for <paramref name="dest"/> into the burst being built, and starts the receiver's window again.</summary>
    private void WriteLead(int dest, byte value)
    {
        LinkNeighbour nb = _link.NeighbourAt(dest, ClockSeconds(SampleCount));
        _leadItemValue[0] = value;
        nb.LeadSentRepeats = nb.LeadSentValue == value ? nb.LeadSentRepeats + 1 : 1;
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
            LinkNeighbour nb = _link.NeighbourAt(sender, now);
            nb.LeadMeasuredByThem = true;
            if (nb.LeadBurstsSent < LeadWindow)
            {
                return;
            }

            int seen = unchecked((sbyte)value[0]) * LeadUnitSamples;
            int keyUp = nb.LeadSamples - seen;
            int lead = Math.Clamp(keyUp + LeadMarginSamples, LeadFloorSamples, LeadMaxSamples);
            lead = (lead + LeadUnitSamples - 1) / LeadUnitSamples * LeadUnitSamples;
            if (lead > nb.LeadSamples || nb.LeadSamples - lead >= LeadHysteresisSamples)
            {
                nb.LeadMarginOwed = false;
                EndLeadProbe(nb);
                SetLead(sender, nb, lead, seen, margin: false);
            }

            return;
        }
    }

    /// <summary>Sets the lead-in for <paramref name="who"/>. A trial's start and end (<paramref name="trial"/>) are traced by the trial and counted as trials, not as lead-ins learned.</summary>
    private void SetLead(int who, LinkNeighbour nb, int lead, int? seen, bool margin, bool trial = false)
    {
        if (!trial)
        {
            if (lead > nb.LeadSamples)
            {
                LeadsLengthened++;
            }
            else
            {
                LeadsShortened++;
            }
        }

        nb.LeadSamples = lead;
        nb.LeadBurstsSent = 0;
        nb.LeadLongOpenings = 0;
        nb.LeadLongFormat = -1;
        nb.LeadBestKbit = 0;
        nb.LeadFullSeen = false;
        if (!trial && WantsFlow())
        {
            string name = StationName(who);
            Flow(seen is int s ? TraceText.LeadMeasured(name, lead / 48.0, s / 48.0) : margin ? TraceText.LeadMargin(name, lead / 48.0) : TraceText.LeadLengthened(name, lead / 48.0));
        }
    }
}
