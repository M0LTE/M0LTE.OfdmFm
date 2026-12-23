namespace M0LTE.OfdmFm;

/// <summary>
/// Where the receiver reads a burst from, given where the burst was found (M0LTE.OfdmFm#152).
/// </summary>
/// <remarks>
/// <para>A finder's start is the delay at which the opening's energy lines up best. Where the path delays some of the band (a
/// high-pass or a steep edge delays the tones next to it), that is later than the first of the burst to arrive, and a symbol's
/// 2048-sample transform window taken from a late start runs into the next symbol's prefix: every tone is then capped, whatever
/// the signal (4 samples late near 28 dB, 16 late near 21 dB). An early start costs nothing while it stays inside the 64-sample
/// prefix, less what the path's own ringing needs: the training symbols are read through the same windows, so the channel
/// estimate carries the shift.</para>
/// <para>So the header and the payload are read from <see cref="Slack"/> samples before the found start. Only the reading moves.
/// The found start stays the burst's start for everything timed from it: the burst's extent, the key-up lead, the reply turn and
/// a sounding's steps.</para>
/// </remarks>
public static class ReceiveWindow
{
    /// <summary>Samples before a found start that the header and the payload are read from.</summary>
    public const int Slack = 20;

    /// <summary>The sample to hand a reader for a burst found at <paramref name="found"/>: <see cref="Slack"/> earlier, or the capture's first sample when the burst starts nearer to it than that.</summary>
    public static int ReadFrom(int found) => found < 0 ? found : Math.Max(0, found - Slack);

    /// <summary>As <see cref="ReadFrom(int)"/> for a position in a stream.</summary>
    public static long ReadFrom(long found) => found < 0 ? found : Math.Max(0, found - Slack);
}
