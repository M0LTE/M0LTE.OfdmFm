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

    /// <summary>The most a measured turn-round's excess over the decode estimate may be, seconds: a longer gap is idle time or a lost cycle that the host's own timer rode out, not the peer's turn-round, and is not measured.</summary>
    private const double TurnExcessCeilingSeconds = 20;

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
    private readonly bool[] _turnEarly = new bool[64];

    // The retries since the anchor: how many data bursts to the neighbour went after it, the sample the latest one ended at (a retry still on air has no end yet, so RetryEnd is 0).
    private readonly int[] _turnRetries = new int[64];
    private readonly long[] _turnRetryEnd = new long[64];

    /// <summary>
    /// A data burst to <paramref name="dest"/> ended at <paramref name="end"/>: the turn-round to it is measured from here, with the burst's format and airtime for its decode estimate. If a turn to that station is still unanswered,
    /// the oldest anchor is kept and the turn is marked unsure rather than re-anchored to the newer burst, so that a reply to the earlier burst is not made to look short. An unsure turn is added to the window only when it has had one retry and the reply could not have answered it (see <see cref="NoteTurnReply"/>); otherwise its gap may contain a lost cycle and it is not measured.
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
            _turnRetryEnd[dest] = end;
            return;
        }

        _turnStart[dest] = end;
        _turnFormat[dest] = format;
        _turnAirtime[dest] = airtime;
        _turnBusy[dest] = 0;
        _turnArmed[dest] = true;
        _turnUnsure[dest] = false;
        _turnEarly[dest] = false;
        _turnRetries[dest] = 0;
        _turnRetryEnd[dest] = 0;
        _turnOpen[dest] = false;
        if (IsChannelBusy && !InOwnWindow(SampleCount))
        {
            _turnOpen[dest] = true;
            _turnOpenAt[dest] = SampleCount;
        }
    }

    /// <summary>
    /// This station is about to transmit to <paramref name="dest"/> (0 for everyone, or for anything that is not a data burst or a lone report): a data burst to that same station leaves the turn anchored at the older burst and marks it unsure (a lone report to it changes nothing),
    /// because the reply may answer it; a turn to any other station, or all of them when this transmission is not to that station, is dropped, because a reply after this station's own transmission is not a clean answer to it.
    /// </summary>
    private void NoteOwnTransmission(int dest, bool report)
    {
        for (int who = 1; who < _turnArmed.Length; who++)
        {
            if (!_turnArmed[who])
            {
                continue;
            }

            if (dest != 0 && who == dest)
            {
                // A lone report is not a retry of the data: the neighbour's data reply is not to it, so the gap is unaffected.
                if (!report)
                {
                    _turnUnsure[who] = true;
                    _turnRetries[who]++;
                    _turnRetryEnd[who] = 0;
                }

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
    /// less the busy time other stations held, and less the per-format decode estimate of the burst it answered; that excess goes to the neighbour's window. A gap of over a minute, or an excess over the ceiling, is not an answer and is dropped; so is the turn of a report from it saying it failed to decode. A turn marked unsure closes but is not measured.
    /// </summary>
    private void NoteTurnReply(int sender, BurstKind kind, int destination, long start, bool failed = false)
    {
        if (sender is < 1 or > 63 || !_turnArmed[sender])
        {
            return;
        }

        if (kind == BurstKind.Report && destination == _number)
        {
            if (failed)
            {
                // The neighbour failed to decode the burst: what it sends next answers a retry, and the gap holds a lost cycle, so the turn is not measured.
                _turnArmed[sender] = false;
                _turnOpen[sender] = false;
                _turnUnsure[sender] = false;
            }

            return;
        }

        if (kind != BurstKind.Data || destination != _number)
        {
            _turnArmed[sender] = false;
            _turnOpen[sender] = false;
            return;
        }

        long anchor = _turnStart[sender];
        long edge = CarrierEdgeFor(start);
        long reply = edge >= 0 ? edge : start;
        long gap = reply - anchor;
        if (gap > TurnCeilingSamples)
        {
            _turnArmed[sender] = false;
            _turnOpen[sender] = false;
            return;
        }

        // A reply that began before our burst ended, or sooner than the peer could have decoded the payload and keyed a first slot, was already queued and is not an answer to this burst: the turn stays open for the real one.
        double decode = ReplyWait.DecodeSeconds(_turnFormat[sender], _turnAirtime[sender]);
        // The peer's lead-in may be as short as the floor (packet-net/pdn-soundmodem#890).
        long earliest = (long)((decode + ((ChannelAccess.FirstSlotClear + LeadFloorSamples) / (double)SampleRate)) * SampleRate);
        if (gap <= 0 || gap < earliest)
        {
            _turnEarly[sender] = true;
            return;
        }

        // A turn with exactly one retry: a reply that began before the retry ended, or sooner after it than the peer could have decoded it and keyed a first slot, cannot answer the retry, so it answers the original burst and the
        // gap from the original anchor is a true turn-round (it includes our own retry's time on air, which only makes the figure longer). Any other reply to an unsure turn may answer either burst and is not measured.
        bool unsure = _turnUnsure[sender];
        if (unsure && !AnswersOriginalBurst(sender, reply))
        {
            _turnArmed[sender] = false;
            _turnOpen[sender] = false;
            _turnUnsure[sender] = false;
            return;
        }

        _turnArmed[sender] = false;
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
        if (excess > TurnExcessCeilingSeconds || (_turnEarly[sender] && gap / (double)SampleRate > ReplyWaitsForBurst(sender, _turnFormat[sender], _turnAirtime[sender]).Upper))
        {
            return;
        }

        _link.NoteTurnRound(sender, excess, ClockSeconds(SampleCount));
        NoteHeardByForLead(sender);
    }

    /// <summary>True when the neighbour's reply at <paramref name="reply"/> to a turn with one retry cannot be an answer to that retry: it began before the retry ended, or within the first slot's clear time after it (no peer can answer the retry that soon, whatever its decode speed).</summary>
    private bool AnswersOriginalBurst(int who, long reply)
    {
        if (_turnRetries[who] != 1)
        {
            return false;
        }

        long retryEnd = _turnRetryEnd[who];
        if (retryEnd == 0)
        {
            return true;
        }

        // The bound is a lower bound, not the Pi 4 estimate: a faster peer, or one answering a poll without waiting (no T2), decodes the retry quicker than that estimate, and its answer to the retry would be credited to the original. So the
        // decode is taken as nothing and only the first slot's clear time counts: no station can key sooner than that after the retry's last sample.
        long earliest = ChannelAccess.FirstSlotClear;
        return reply - retryEnd < earliest;
    }

    /// <summary>A station number changed hands or was forgotten: a turn being timed against it was someone else's.</summary>
    private void ForgetTurns(int who)
    {
        if ((uint)who < (uint)_turnArmed.Length)
        {
            _turnArmed[who] = false;
            _turnOpen[who] = false;
            _turnUnsure[who] = false;
            _turnRetries[who] = 0;
        }
    }
}
