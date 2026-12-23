namespace M0LTE.OfdmFm;

/// <summary>
/// Where the receiver reads a burst from, given where the burst was found (M0LTE.OfdmFm#152).
/// </summary>
/// <remarks>
/// <para>A finder's start is the delay at which the opening's energy lines up best. Where the path delays part of the band, that is
/// later than the first of the burst to arrive: a high-pass delays the tones next to it and pulls the start 9 to 16 samples late on
/// the two narrow openings, a low-pass pulls it 5 to 6 late on all three, and a linear-phase filter rings as far ahead of the start
/// as behind it. A symbol's 2048-sample transform window taken from a late start runs into the next symbol's prefix, and every tone
/// is then capped whatever the signal: 4 samples late near 28 dB, 16 late near 21 dB.</para>
/// <para>An early start costs nothing on a flat path while it stays inside the 64-sample prefix, because the training symbols are
/// read through the same windows and the channel estimate carries the shift. On a path that rings it costs a little: each sample
/// earlier lets in a sample more of the previous symbol's tail. The late side is a cliff and the early side a gentle slope (about a
/// decibel in the passband for 10 samples, above 35 dB of signal), so the header and the payload are read from <see cref="Slack"/>
/// samples before the found start: the latest start measured, 16, and 4 in hand.</para>
/// <para>Only the reading moves. The found start stays the burst's start for everything timed from it: the burst's extent, the
/// key-up lead, the reply turn and a sounding's steps.</para>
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
