namespace M0LTE.OfdmFm;

// The lead-in, learned per neighbour: this modem's TXDELAY (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123).
//
// Every burst starts with silence, the lead-in, so that the transmitter is up before the opening. A radio that keys up slower than the lead-in loses the start of the opening, and a burst whose opening is cut
// short is usually not read at all: the receiver sees nothing it can name, so no report says what went wrong. A lead-in longer than the key-up costs airtime on every burst. The key-up is a property of the sending
// radio, so the lead-in is learned for each neighbour and kept.
//
// Too short is learned by the sender, from the neighbour asking again. The neighbour asked for a report (a data burst that asked, or a query), this station heard it and sent the neighbour a burst after it,
// and the neighbour then queried: it heard nothing addressed to it in its wait, so this station's burst did not reach it. Each time, the lead-in for that neighbour grows by one symbol.
//
// Too long is seen only by a receiver that knows when the carrier came up, by the radio's indication or by its own audio going quiet (Station.KeyUp.cs). It sends the smallest lead it measured on the sender's
// last few bursts back in the Lead item, and the sender sets its lead-in to what it used less that, plus a margin. A lead measured below the margin, or below nothing, lengthens it the same way.
//
// First contact, bursts to everyone, identifications and soundings keep the default.

public sealed partial class Station
{
    /// <summary>The Lead item's tag: one signed byte, the smallest key-up lead the sender of the item measured on the addressee's latest bursts, in units of <see cref="LeadUnitSamples"/>.</summary>
    internal const byte LeadTag = 7;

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

    /// <summary>The longest lead-in, samples (300 ms): the most any host was ever to put in front of a burst.</summary>
    internal const int LeadMaxSamples = 14400;

    /// <summary>What each query after the first adds to the lead-in, samples: one symbol (44 ms).</summary>
    internal const int LeadStepSamples = BurstRenderer.SymbolSamples;

    /// <summary>Bursts measured before a Lead item is sent, and sent at one lead-in before an item is acted on: three, so that the smallest is a fair figure and is of bursts at the lead-in now in use.</summary>
    internal const int LeadWindow = 3;

    /// <summary>The least shortening worth making, samples (10 ms): less is left alone, so the lead-in does not hunt.</summary>
    internal const int LeadHysteresisSamples = 480;

    /// <summary>How long after hearing a neighbour's request its query still says the answer was lost, samples (75 s): the longest query wait, a minute, and its spread, with room.</summary>
    internal const long LeadAskWindowSamples = 75L * 48000;

    private readonly byte[] _leadItemValue = new byte[1];
    private readonly long[] _askHeardAt = NewSampleMarks();
    private readonly long[] _sentToAt = NewSampleMarks();

    private static long[] NewSampleMarks()
    {
        var marks = new long[64];
        Array.Fill(marks, -1L);
        return marks;
    }

    /// <summary>The lead-ins learned per neighbour and changed since the station started: the times it was lengthened and shortened. For tests.</summary>
    internal int LeadsLengthened { get; private set; }

    internal int LeadsShortened { get; private set; }

    /// <summary>The lead-in this station uses for bursts to <paramref name="dest"/>, samples: the default for everyone and for a station it holds nothing about.</summary>
    internal int LeadFor(int dest) =>
        dest != 0 && _link.TryGetNeighbour(dest, out LinkNeighbour? nb) && nb is not null ? nb.LeadSamples : BurstRenderer.DefaultLeadSamples;

    /// <summary>
    /// A query came from <paramref name="sender"/>, read at sample <paramref name="start"/>. If this station heard the neighbour's previous request for a report within <see cref="LeadAskWindowSamples"/> and sent the
    /// neighbour a burst after it, that burst never reached the neighbour, which is still asking. A neighbour that hears this station's bursts would not ask, so the start of them is being lost: grow the lead-in by a step.
    /// </summary>
    private void NoteQueryForLead(int sender, long start, long end)
    {
        long asked = _askHeardAt[sender];
        long sent = _sentToAt[sender];
        _askHeardAt[sender] = end;
        if (asked < 0 || sent <= asked || sent >= start || start - asked > LeadAskWindowSamples)
        {
            return;
        }

        LinkNeighbour nb = _link.NeighbourAt(sender, ClockSeconds(end));
        if (nb.LeadSamples >= LeadMaxSamples)
        {
            return;
        }

        SetLead(sender, nb, Math.Min(LeadMaxSamples, nb.LeadSamples + LeadStepSamples), null);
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

    /// <summary>A data burst went to <paramref name="dest"/> at the lead-in in use.</summary>
    private void NoteLeadBurstSent(int dest)
    {
        if (_link.TryGetNeighbour(dest, out LinkNeighbour? nb) && nb is not null)
        {
            nb.LeadBurstsSent++;
        }
    }

    /// <summary>A key-up lead was measured on a burst from <paramref name="sender"/>, samples: kept for the next Lead item to it.</summary>
    private void NoteLeadSeen(int sender, int lead)
    {
        if (sender is < 1 or > 63)
        {
            return;
        }

        LinkNeighbour nb = _link.NeighbourAt(sender, ClockSeconds(SampleCount));
        nb.LeadSeenMin = Math.Min(nb.LeadSeenMin, lead);
        nb.LeadSeenCount++;
    }

    /// <summary>
    /// Writes the Lead item for a data burst to <paramref name="dest"/> when <see cref="LeadWindow"/> of its bursts have been measured since the last one and their smallest lead says the sender should change:
    /// under the margin, or more than the margin and <see cref="LeadHysteresisSamples"/> over it. A station that never sees a carrier edge measures nothing and sends none.
    /// </summary>
    private bool TryWriteLead(int dest)
    {
        if (!_link.TryGetNeighbour(dest, out LinkNeighbour? nb) || nb is null || nb.LeadSeenCount < LeadWindow)
        {
            return false;
        }

        int seen = nb.LeadSeenMin;
        if (seen >= LeadMarginSamples && seen <= LeadMarginSamples + LeadHysteresisSamples)
        {
            return false;
        }

        _leadItemValue[0] = unchecked((byte)(sbyte)Math.Clamp((int)Math.Round(seen / (double)LeadUnitSamples), sbyte.MinValue, sbyte.MaxValue));
        nb.LeadSeenMin = int.MaxValue;
        nb.LeadSeenCount = 0;
        LeadItemsSent++;
        return true;
    }

    /// <summary>Lead items written and read since the station started. For tests.</summary>
    internal int LeadItemsSent { get; private set; }

    internal int LeadItemsRead { get; private set; }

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
                SetLead(sender, nb, lead, seen);
            }

            return;
        }
    }

    private void SetLead(int who, LinkNeighbour nb, int lead, int? seen)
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
            Flow(seen is int s ? TraceText.LeadMeasured(StationName(who), lead / 48.0, s / 48.0) : TraceText.LeadLengthened(StationName(who), lead / 48.0));
        }
    }
}
