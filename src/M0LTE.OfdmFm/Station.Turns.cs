namespace M0LTE.OfdmFm;

// The measured turn-round, story 2.2 of docs/dev/ofdm-fm/link-tuneables.md in packet-net/pdn-soundmodem:
// from the end of a data burst this station sent to the first sample of the neighbour's reply, less time the channel was busy with someone else.
// The figures themselves are kept with the neighbour (LinkNeighbour) and used where the reply waits are built.

public sealed partial class Station
{
    /// <summary>
    /// The longest gap an answer may show and still be measured as a turn-round, in samples (60 s): a reply after the query wait's ceiling is a new turn, not an answer to this burst.
    /// </summary>
    private const long TurnCeilingSamples = 60L * 48000;

    // One pending turn for each station number: the sample a data burst to it ended, the busy time from other stations accumulated since, whether a busy interval is open now and where it began, and whether the turn is still waiting for its answer.
    private readonly long[] _turnStart = new long[64];
    private readonly long[] _turnBusy = new long[64];
    private readonly long[] _turnOpenAt = new long[64];
    private readonly bool[] _turnOpen = new bool[64];
    private readonly bool[] _turnArmed = new bool[64];

    /// <summary>
    /// A data burst to <paramref name="dest"/> ended at <paramref name="end"/>: the turn-round to it is measured from here. A later data burst to the same station replaces the pending one, and the station's own next
    /// transmission of any kind ends it (see <see cref="OnTransmitStarted"/>): a reply after this station has spoken again is not an answer to this burst.
    /// </summary>
    private void ArmTurn(int dest, long end)
    {
        if (dest is < 1 or > 63)
        {
            return;
        }

        _turnStart[dest] = end;
        _turnBusy[dest] = 0;
        _turnArmed[dest] = true;
        _turnOpen[dest] = false;
        if (IsChannelBusy && !InOwnWindow(SampleCount))
        {
            _turnOpen[dest] = true;
            _turnOpenAt[dest] = SampleCount;
        }
    }

    /// <summary>Every pending turn is dropped: this station is about to speak, so what follows is not a reply to the burst that armed it.</summary>
    private void DisarmTurns()
    {
        Array.Clear(_turnArmed);
        Array.Clear(_turnOpen);
    }

    /// <summary>The channel's busy union changed: from anyone but this station at the moment (its own transmission disarms the turns) it is not counted in the turn-round.</summary>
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
    /// A header from <paramref name="sender"/> was read at training sample <paramref name="start"/>. If a turn is pending for it, the first burst from it closes the turn: a data burst addressed to this station is its reply
    /// and is measured; anything else from it, a burst to anyone else or an identification or sounding, ends the turn without a measurement, because the reply did not come first. A report addressed to this station does not
    /// close the turn: it is made from the header before the payload is decoded, and the host's data reply, the one a retry timer waits for, may follow it. The gap runs to the carrier edge of the reply where the station saw
    /// it, less the busy time other stations held, and is handed to the neighbour's window. A gap of over a minute is not an answer and is dropped.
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

        _link.NoteTurnRound(sender, gap / (double)SampleRate);
    }

    /// <summary>A station number changed hands or was forgotten: a turn being timed against it was someone else's.</summary>
    private void ForgetTurns(int who)
    {
        if ((uint)who < (uint)_turnArmed.Length)
        {
            _turnArmed[who] = false;
            _turnOpen[who] = false;
        }
    }
}
