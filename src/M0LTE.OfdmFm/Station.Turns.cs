namespace M0LTE.OfdmFm;

// The measured turn-round, story 2.2 of docs/dev/ofdm-fm/link-tuneables.md in packet-net/pdn-soundmodem:
// from the end of a data burst this station sent to the first sample of the neighbour's data reply, less time the channel was busy with someone else.
// The figures themselves are kept with the neighbour (LinkNeighbour) as the gap's excess over the per-format decode estimate of the burst it answered.

public sealed partial class Station
{
    /// <summary>
    /// The longest gap an answer may show and still be measured as a turn-round, in samples (60 s): a reply after the query wait's ceiling is a new turn, not an answer to this burst.
    /// </summary>
    private const long TurnCeilingSamples = 60L * 48000;

    // One pending turn for each station number: the sample and the burst a data burst to it ended with, the busy time from other stations accumulated since, whether a busy interval is open now and where it began,
    // whether the turn is still waiting for its answer, and whether this station has transmitted since the anchor (so a reply may be to a later burst and the gap is an upper bound).
    private readonly long[] _turnStart = new long[64];
    private readonly int[] _turnFormat = new int[64];
    private readonly double[] _turnAirtime = new double[64];
    private readonly long[] _turnBusy = new long[64];
    private readonly long[] _turnOpenAt = new long[64];
    private readonly bool[] _turnOpen = new bool[64];
    private readonly bool[] _turnArmed = new bool[64];
    private readonly bool[] _turnUnsure = new bool[64];

    /// <summary>
    /// A data burst to <paramref name="dest"/> ended at <paramref name="end"/>: the turn-round to it is measured from here, with the burst's format and airtime for its decode estimate. If a turn to that station is still unanswered,
    /// the oldest anchor is kept and the turn is marked unsure rather than re-anchored to the newer burst: a slow peer's reply may answer the earlier burst, and the later anchor would make it look short. The turn's gap is then an upper
    /// bound, as it contains this station's own later transmission.
    /// </summary>
    private void ArmTurn(int dest, long end, int format, double airtime)
    {
        if (dest is < 1 or > 63)
        {
            return;
        }

        if (_turnArmed[dest])
        {
            _turnUnsure[dest] = true;
            return;
        }

        _turnStart[dest] = end;
        _turnFormat[dest] = format;
        _turnAirtime[dest] = airtime;
        _turnBusy[dest] = 0;
        _turnArmed[dest] = true;
        _turnUnsure[dest] = false;
        _turnOpen[dest] = false;
        if (IsChannelBusy && !InOwnWindow(SampleCount))
        {
            _turnOpen[dest] = true;
            _turnOpenAt[dest] = SampleCount;
        }
    }

    /// <summary>
    /// This station is about to transmit to <paramref name="dest"/> (0 for everyone, or for anything that is not a data burst or a lone report): a turn to that same station stays anchored at the older burst and is marked unsure,
    /// because the reply may answer it; a turn to any other station, or all of them when this transmission is not to that station, is dropped, because a reply after this station's own transmission is not a clean answer to it.
    /// </summary>
    private void NoteOwnTransmission(int dest)
    {
        for (int who = 1; who < _turnArmed.Length; who++)
        {
            if (!_turnArmed[who])
            {
                continue;
            }

            if (dest != 0 && who == dest)
            {
                _turnUnsure[who] = true;
                continue;
            }

            _turnArmed[who] = false;
            _turnOpen[who] = false;
        }
    }

    /// <summary>The channel's busy union changed: from anyone but this station at the moment it is not counted in the turn-round. An interval that is already open stays open across this station's own transmission, so the own time is not counted either.</summary>
    private void TurnBusyChanged(bool busy)
    {
        for (int who = 1; who < _turnArmed.Length; who++)
        {
            if (!_turnArmed[who])
            {
                continue;
            }

            if (busy)
            {
                if (!_turnOpen[who] && !InOwnWindow(SampleCount))
                {
                    _turnOpen[who] = true;
                    _turnOpenAt[who] = SampleCount;
                }
            }
            else if (_turnOpen[who])
            {
                _turnBusy[who] += SampleCount - _turnOpenAt[who];
                _turnOpen[who] = false;
            }
        }
    }

    /// <summary>
    /// A header from <paramref name="sender"/> was read at training sample <paramref name="start"/>. The first burst from it after the anchor closes the turn: a data burst addressed to this station is its reply and is measured; a report
    /// addressed to this station does not close it, as it is made from the header before the host's data reply, which may follow; a burst from it to anyone else ends the turn unmeasured. A reply that starts before this station's burst
    /// ended, or too soon after it for the peer to have decoded the payload and keyed a first slot, was not made after hearing the burst and does not close the turn. The gap runs to the carrier edge of the reply where the station saw it,
    /// less the busy time other stations held, and less the per-format decode estimate of the burst it answered; that excess goes to the neighbour's window. A gap of over a minute is not an answer and is dropped.
    /// </summary>
    private void NoteTurnReply(int sender, BurstKind kind, int destination, long start)
    {
        if (sender is < 1 or > 63 || !_turnArmed[sender])
        {
            return;
        }

        if (kind == BurstKind.Report && destination == _number)
        {
            return;
        }

        _turnArmed[sender] = false;
        if (kind != BurstKind.Data || destination != _number)
        {
            _turnOpen[sender] = false;
            return;
        }

        long anchor = _turnStart[sender];
        long edge = CarrierEdgeFor(start);
        long reply = edge >= 0 ? edge : start;
        long gap = reply - anchor;
        if (gap <= 0 || gap > TurnCeilingSamples)
        {
            _turnOpen[sender] = false;
            return;
        }

        // A data reply cannot start before the peer has decoded our payload and keyed a first slot: a burst sooner than that was already queued, not made after hearing us.
        double decode = ReplyWait.DecodeSeconds(_turnFormat[sender], _turnAirtime[sender]);
        long earliest = (long)((decode + ((ChannelAccess.FirstSlotClear + BurstRenderer.DefaultLeadSamples) / (double)SampleRate)) * SampleRate);
        if (gap < earliest)
        {
            _turnOpen[sender] = false;
            return;
        }

        long busy = _turnBusy[sender];
        if (_turnOpen[sender])
        {
            long from = _turnOpenAt[sender];
            if (from < reply)
            {
                busy += reply - from;
            }

            _turnOpen[sender] = false;
        }

        gap -= busy;
        if (gap < 0)
        {
            gap = 0;
        }

        _turnUnsure[sender] = false;
        double excess = (gap / (double)SampleRate) - decode;
        _link.NoteTurnRound(sender, excess, ClockSeconds(SampleCount));
    }

    /// <summary>A station number changed hands or was forgotten: a turn being timed against it was someone else's.</summary>
    private void ForgetTurns(int who)
    {
        if ((uint)who < (uint)_turnArmed.Length)
        {
            _turnArmed[who] = false;
            _turnOpen[who] = false;
            _turnUnsure[who] = false;
        }
    }
}
