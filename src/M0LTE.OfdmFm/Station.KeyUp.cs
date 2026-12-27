namespace M0LTE.OfdmFm;

// The key-up lead, measured at the receiver (packet-net/pdn-soundmodem#826, #890).
//
// A sender keys its transmitter, and after its host's lead and the burst renderer's own lead-in the first training symbol arrives. The receiver sees the carrier arrive, by its own audio going quiet or
// from the radio's indication, at a sample of its own clock. The difference between that edge and the burst's first training sample is the lead the sender gave, as this receiver saw it: the air time
// it spent keyed with nothing on it, less however long the radio took to come up. Every decoded burst is timed this way against the edge of the carrier episode it began in, once per burst. The figures
// go to the trace and out through KeyUpLeads, per sender, so that a host can show the distribution.

public sealed partial class Station
{
    /// <summary>
    /// The longest lead a burst can show and still be measured, in samples (1 s): across the whole protocol a host may put at most 300 ms in front of a burst and the renderer's own lead-in is 88 ms.
    /// A burst starting further after a carrier edge is in a carrier that was already up for something else, so the edge is not its own and the lead is not measured.
    /// </summary>
    internal const int KeyUpWindow = 48000;

    /// <summary>
    /// How far before the carrier edge a burst's first training sample may sit and still be measured, in samples (100 ms). Less than nothing is a real and useful measurement: the audio began
    /// before the receiver saw the carrier, so the sender's lead was shorter than its radio's key-up.
    /// </summary>
    internal const int KeyUpStartTolerance = 4800;

    /// <summary>Carrier episodes kept for the measurement: a burst's header is read after more episodes may have begun, and 16 covers any decoding that is not falling behind.</summary>
    private const int KeyUpEpisodes = 16;

    private readonly (long Start, long End)[] _carrierEpisodes = new (long, long)[KeyUpEpisodes];
    private int _carrierEpisodeNext;
    private int _carrierEpisodesStored;
    private long _carrierSince = -1;
    private readonly Dictionary<int, KeyUpFor> _keyUps = [];
    private readonly List<int> _keyUpOrder = [];

    /// <summary>
    /// How long each sender's carrier was up before the first training symbol of its bursts, as this receiver saw it, one entry per sender in the order each was first heard. The sender is named by the
    /// address it is known by, or 0 when none is. A burst whose carrier edge the station did not see the start of (it was already busy when the station started listening), or whose edge was too far
    /// from its start to be its own, counts as unmeasured.
    /// </summary>
    /// <remarks>
    /// The edge is the first sign of the carrier from either source: the radio's own indication, or, for a radio without one, the receiver's audio going quiet (docs/station-design.md, "Carrier sense
    /// from the receiver's audio"). Its resolution is the sample clock for the audio and the host's block for an indication read once per block. Audio thread, serialised with <see cref="Push"/>. Allocates the list.
    /// </remarks>
    public IReadOnlyList<SenderKeyUp> KeyUpLeads
    {
        get
        {
            var list = new List<SenderKeyUp>(_keyUpOrder.Count);
            foreach (int sender in _keyUpOrder)
            {
                KeyUpFor stats = _keyUps[sender];
                uint key = 0;
                foreach (KeyValuePair<uint, AddressTable.Entry> entry in _table.Entries)
                {
                    if (entry.Value.Number == sender && (key == 0 || entry.Key < key))
                    {
                        key = entry.Key;
                    }
                }

                if (stats.Count == 0)
                {
                    list.Add(new SenderKeyUp(key, 0, stats.Unmeasured, 0, 0, 0));
                    continue;
                }

                int[] sorted = stats.Recent.AsSpan(0, Math.Min(stats.Count, KeyUpKept)).ToArray();
                Array.Sort(sorted);
                double median = sorted.Length % 2 == 1
                    ? sorted[sorted.Length / 2]
                    : (sorted[(sorted.Length / 2) - 1] + (double)sorted[sorted.Length / 2]) / 2;
                list.Add(new SenderKeyUp(key, stats.Count, stats.Unmeasured, sorted[0] / 48.0, median / 48.0, sorted[^1] / 48.0));
            }

            return list;
        }
    }

    /// <summary>A carrier has arrived: an episode begins here unless one is already open.</summary>
    private void CarrierArrived(long sample)
    {
        if (_carrierSince >= 0)
        {
            return;
        }

        _carrierSince = sample;
    }

    /// <summary>The carrier has gone: the open episode ends here.</summary>
    private void CarrierGone(long sample)
    {
        if (_carrierSince < 0)
        {
            return;
        }

        _carrierEpisodes[_carrierEpisodeNext] = (_carrierSince, sample);
        _carrierEpisodeNext = (_carrierEpisodeNext + 1) % KeyUpEpisodes;
        if (_carrierEpisodesStored < KeyUpEpisodes)
        {
            _carrierEpisodesStored++;
        }

        _carrierSince = -1;
    }

    /// <summary>The carrier edge of the episode this burst began in, or -1 when none holds its start.</summary>
    private long CarrierEdgeFor(long start)
    {
        for (int k = 1; k <= _carrierEpisodesStored; k++)
        {
            int at = ((_carrierEpisodeNext - k) % KeyUpEpisodes + KeyUpEpisodes) % KeyUpEpisodes;
            (long began, long ended) = _carrierEpisodes[at];
            if (start > ended || start < began - KeyUpStartTolerance)
            {
                continue;
            }

            return began;
        }

        if (_carrierSince >= 0 && start >= _carrierSince - KeyUpStartTolerance)
        {
            return _carrierSince;
        }

        return -1;
    }

    /// <summary>
    /// Times a decoded burst against the carrier edge it began in and records it for its sender. Called once for each burst whose header is read, from the audio thread.
    /// <paramref name="cutSamples"/> is how much of the burst's opening did not arrive (<see cref="OpeningStart"/>), which stands in for the edge when there is none.
    /// </summary>
    private void NoteKeyUpLead(long start, int sender, int dest, int cutSamples)
    {
        KeyUpFor stats = KeyUpStats(sender);
        long edge = CarrierEdgeFor(start);
        int lead = edge < 0 ? int.MinValue : (int)(start - edge);
        bool mine = _number != 0 && dest == _number;
        bool timed = lead != int.MinValue && Math.Abs(lead) <= KeyUpWindow;
        if (mine && timed && sender is >= 1 and <= 63)
        {
            // A receiver that opens late lets its audio through some time after the carrier it reports. What that time is shows on a cut burst: the lead the edge gives and the part
            // of the opening that was lost, together. It is taken off every lead timed against the edge from then on, so that a whole burst is not read as lead to spare and the
            // lead-in the cut asked for is not taken back by the next figure.
            LinkNeighbour late = _link.NeighbourAt(sender, ClockSeconds(SampleCount));
            if (cutSamples > 0)
            {
                late.LeadEdgeLate = Math.Max(late.LeadEdgeLate, lead + cutSamples);
            }

            lead -= late.LeadEdgeLate;
        }

        if (mine && cutSamples > 0)
        {
            // The opening itself says the lead-in was too short: the part of it that did not arrive is a lead below nothing by that much (M0LTE.OfdmFm#133). It stands in for the
            // carrier edge when there is none, and overrides one that says otherwise: a receiver that opens late shows a carrier long before the audio it lets through, and the
            // edge then reads as lead to spare while every start is lost.
            NoteLeadSeen(sender, timed ? Math.Min(lead, -cutSamples) : -cutSamples);
        }
        else if (mine && cutSamples == 0 && !timed)
        {
            // A whole opening with no edge to time it against says the lead-in was long enough and no more.
            NoteLeadWhole(sender);
        }

        if (!timed)
        {
            stats.Unmeasured++;
            if (WantsDetail())
            {
                Detail(TraceText.KeyUpLead(StationName(sender), null));
            }

            return;
        }

        LowSenseTimed(edge);
        stats.Add(lead);
        if (mine && cutSamples <= 0)
        {
            // Only a data burst or report to this station went at the lead-in the sender keeps for it: those are what the Lead item reports.
            NoteLeadSeen(sender, lead);
        }

        if (WantsDetail())
        {
            Detail(TraceText.KeyUpLead(StationName(sender), lead / 48.0));
        }
    }

    /// <summary>The leads kept per sender for the smallest, middle and largest: the latest 256. Older ones are counted and no longer kept, so a station heard for weeks holds a fixed amount and the audio thread never grows a list.</summary>
    internal const int KeyUpKept = 256;

    /// <summary>The median lead measured for <paramref name="sender"/>, seconds, or null when none was measured. For the drive's opening-failure test.</summary>
    internal double? KeyUpMedianSeconds(int sender)
    {
        if (!_keyUps.TryGetValue(sender, out KeyUpFor? stats) || stats.Count == 0)
        {
            return null;
        }

        int count = Math.Min(stats.Count, KeyUpKept);
        int[] sorted = stats.Recent.AsSpan(0, count).ToArray();
        Array.Sort(sorted);
        double median = count % 2 == 1 ? sorted[count / 2] : (sorted[(count / 2) - 1] + (double)sorted[count / 2]) / 2;
        return median / 48.0;
    }

    /// <summary>A station number has changed hands or been forgotten: the leads measured for it were someone else's, or are stale, and go.</summary>
    private void ForgetKeyUps(int who)
    {
        if (_keyUps.Remove(who))
        {
            _keyUpOrder.Remove(who);
        }
    }

    /// <summary>For a test: records a measured lead of <paramref name="lead"/> samples for <paramref name="sender"/>, as a decoded burst's header does.</summary>
    internal void RecordKeyUpLead(int sender, int lead) => KeyUpStats(sender).Add(lead);

    /// <summary>The record for <paramref name="sender"/>, made the first time it is heard (the only allocation, as for its neighbour record).</summary>
    private KeyUpFor KeyUpStats(int sender)
    {
        if (!_keyUps.TryGetValue(sender, out KeyUpFor? stats))
        {
            stats = new KeyUpFor();
            _keyUps[sender] = stats;
            _keyUpOrder.Add(sender);
        }

        return stats;
    }

    /// <summary>One sender's measured leads in samples (the latest <see cref="KeyUpKept"/>, in a ring), how many were measured in all, and how many of its bursts could not be measured.</summary>
    private sealed class KeyUpFor
    {
        public int[] Recent { get; } = new int[KeyUpKept];

        public int Unmeasured { get; set; }

        public int Count { get; private set; }

        private int _next;

        public void Add(int lead)
        {
            Recent[_next] = lead;
            _next = (_next + 1) % KeyUpKept;
            if (Count < int.MaxValue)
            {
                Count++;
            }
        }
    }
}
