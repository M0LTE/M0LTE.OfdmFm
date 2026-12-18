namespace M0LTE.OfdmFm;

// #124: the first rate a station takes from a neighbour's report, when it is faster than the station's own first estimate, is tried with a short burst
// before a window goes at it. The station's first burst to a neighbour goes at its own cautious estimate and asks for a report; the report's
// recommendation is the receiver's estimate from that one short burst, and on a path that has got worse since, a window filled at it is lost whole and
// a host such as AX.25 waits out its timer for the lot. The short burst carries what is expedited, and the ordinary datagrams only when all of them
// fit, so that a failure leaves no gap in a host's sequence. Its "failed" report arrives in the turn the try gave away and brings the rate down before
// the window is built. One try per neighbour: later rises, and the climb back after a failure, come from recommendations built on many bursts, and a
// try there cost more than it saved in the simulated transfers (M0LTE.OfdmFm#124).

public sealed partial class Station
{
    /// <summary>
    /// The most payload symbols the try may have: eight, about 0.35 s, as for a drive trial. A datagram that does not fit stays for the window, and the Transmit and Calibration items wait
    /// for a later burst, so a try is never longer, except at the slowest formats, where the prelude, the From item and a Tune item alone need more.
    /// </summary>
    internal const int TryRateMaxSymbols = 8;

    /// <summary>Per neighbour: the rate, kbit/s, of the first data burst sent to it, 0 before one.</summary>
    private readonly double[] _firstRate = new double[64];

    /// <summary>Per neighbour: true once its try has been built.</summary>
    private readonly bool[] _rateTried = new bool[64];

    /// <summary>True from the end of an empty try until the channel clears after it.</summary>
    private bool _tryFollowPending;

    /// <summary>The notice time the channel-access rules end a reply turn with, samples, for tests.</summary>
    internal int ReplyNoticeSamples => _access.ReplyNotice;

    /// <summary>Short bursts sent to try a rate, for tests.</summary>
    internal long RateTries { get; private set; }

    /// <summary>True when a data burst to <paramref name="dest"/> at <paramref name="format"/> is the station's try: the first faster than its first burst to that station, and none tried yet.</summary>
    private bool RateUntried(int dest, int format) => !_rateTried[dest] && _firstRate[dest] > 0 && StandardFormats.Rate(format) > _firstRate[dest];

    /// <summary>The try to <paramref name="dest"/> has been built: no other is.</summary>
    private void NoteRateTried(int dest) => _rateTried[dest] = true;

    /// <summary>
    /// A data burst at <paramref name="format"/> to <paramref name="dest"/> has ended. After a try that carried no datagram the other station has nothing to answer unless the try failed, and a
    /// "failed" report goes in its first slot: the window waits out the turn the try gave away (the answer window and the notice time), so that a report heard in it is acted on, and then goes in
    /// the first slot, not after the 0.8 s wait and a random draw.
    /// </summary>
    private void NoteRateSent(int dest, int format, bool emptyTry)
    {
        if (_firstRate[dest] == 0)
        {
            _firstRate[dest] = StandardFormats.Rate(format);
        }

        _tryFollowPending |= emptyTry;
    }

    /// <summary>The channel has cleared: after an empty try, the window keeps the first slot after the turn the try gave away.</summary>
    private void ResolveTryFollow()
    {
        if (!_tryFollowPending)
        {
            return;
        }

        _tryFollowPending = false;
        _access.GoStraightOnAfterTurn();
    }

    /// <summary>Forgets what was sent to a station number that has gone or changed hands.</summary>
    private void ForgetSentRate(int who)
    {
        _firstRate[who] = 0;
        _rateTried[who] = false;
    }
}
