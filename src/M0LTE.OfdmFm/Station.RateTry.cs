namespace M0LTE.OfdmFm;

// #124: a rate a station has not sent at since the last failure is tried with a short burst before a full one. A recommendation is the receiver's
// estimate from bursts it has already heard, and on a path that has just got worse it is from before the change: a full burst then loses every
// datagram in it, and a host such as AX.25 waits out its timer for the lot. The short burst carries what is expedited, and the ordinary datagrams only
// when all of them fit, so that a failure leaves no gap in a host's sequence. Its "failed" report arrives in the first slot and brings the rate
// down before the window is built.

public sealed partial class Station
{
    /// <summary>The most payload symbols a short burst at a rate not yet sent at may have: eight, about 0.35 s, as for a drive trial.</summary>
    internal const int TryRateMaxSymbols = 8;

    /// <summary>
    /// Per neighbour: the fastest rate, kbit/s, of a data burst sent to it since its last failed report that is held against the path; 0 when one has failed since and nothing has gone,
    /// -1 when nothing has been sent to it and nothing has failed.
    /// </summary>
    private readonly double[] _sentRate = NewSentRates();

    /// <summary>Short bursts sent to try a rate, for tests.</summary>
    internal long RateTries { get; private set; }

    private static double[] NewSentRates()
    {
        var rates = new double[64];
        Array.Fill(rates, -1.0);
        return rates;
    }

    /// <summary>
    /// True when a data burst to <paramref name="dest"/> at <paramref name="format"/> goes faster than any sent to that station since its last failure, or is the first since one.
    /// The first burst to a station is not: it goes at the station's own cautious estimate and asks for a report.
    /// </summary>
    private bool RateUntried(int dest, int format) => _sentRate[dest] >= 0 && StandardFormats.Rate(format) > _sentRate[dest];

    /// <summary>The sample the window left by an empty try may go at, once the channel has cleared after the try; -1 for none.</summary>
    private long _tryFollowAt = -1;

    /// <summary>
    /// A data burst at <paramref name="format"/> to <paramref name="dest"/> has ended at <paramref name="endedAt"/>. After a try that carried no datagram the other station has nothing to answer unless
    /// the try failed, and a "failed" report goes in its first slot: the window waits the answer window from the try's end for it, and then goes in the first slot, not after the turn and a random wait.
    /// </summary>
    private void NoteRateSent(int dest, int format, bool emptyTry, long endedAt)
    {
        _sentRate[dest] = Math.Max(_sentRate[dest], StandardFormats.Rate(format));
        if (emptyTry)
        {
            _tryFollowAt = endedAt + ChannelAccess.AnswerWindow;
        }
    }

    /// <summary>The channel has cleared: after an empty try, the window keeps the first slot of this clear period, at the end of the answer window.</summary>
    private void ResolveTryFollow()
    {
        if (_tryFollowAt < 0)
        {
            return;
        }

        long at = _tryFollowAt;
        _tryFollowAt = -1;
        _access.GoStraightOnAt(at);
    }

    /// <summary>A report from <paramref name="sender"/>: one that failed and is held against the path means no rate is known to work there any more.</summary>
    private void NoteRateReport(int sender, bool failed, bool notHeld)
    {
        if (failed && !notHeld)
        {
            _sentRate[sender] = 0;
        }
    }

    /// <summary>Forgets what was sent to a station number that has gone or changed hands.</summary>
    private void ForgetSentRate(int who) => _sentRate[who] = -1;
}
