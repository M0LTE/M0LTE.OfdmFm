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
/// samples before the found start. That figure is taken from the sweep, not from a margin over the latest start: the latest start
/// measured is 21 (a 300 Hz high-pass with a 4 kHz low-pass, on the 1.5 kHz opening), one more than the slack, and there 20 early
/// reads within 0.3 dB of the best start. A detector that lands later than today's leaves nothing in hand.</para>
/// <para>Where the opening can tell (see <see cref="Chosen"/>) a station does better than a fixed slack: it measures the opening at each of
/// <see cref="Candidates"/> and reads the burst from the one that measures best. A high-pass on a full-band burst, whose start is found
/// right, is then read from the found start; a linear-phase filter from 30 early.</para>
/// <para>Only the reading moves. The found start stays the burst's start for everything timed from it: the burst's extent, the
/// key-up lead, the reply turn and a sounding's steps.</para>
/// </remarks>
public static class ReceiveWindow
{
    /// <summary>Samples before a found start that the header and the payload are read from.</summary>
    public const int Slack = 20;

    /// <summary>The earliest start a station tries, in samples before the found start.</summary>
    internal const int Furthest = 30;

    /// <summary>The starts a station tries for a burst whose window it chooses, in samples before the found start.</summary>
    internal static ReadOnlySpan<int> Candidates => [0, 10, 20, 30];

    /// <summary>
    /// Whether a station chooses the window burst by burst for a burst of this format, by which candidate's opening measures best, or keeps <see cref="Slack"/>.
    /// </summary>
    /// <remarks>
    /// The opening can tell one start from another only as far as it can be measured. A format sent 6 dB over full drive (the slow, robust rungs) has the sender's peak limit in its
    /// opening, which holds the opening's reading to 24 to 29 dB whatever the signal; above that every start reads alike, and that is where the start matters. Those formats keep the
    /// slack. A format at 3 dB over reads to about 48 dB and one at full drive follows the signal, so their window is chosen.
    /// </remarks>
    internal static bool Chosen(int format) => (uint)format < StandardFormats.Count && StandardFormats.Describe(format).DriveDb <= 3.0;

    /// <summary>
    /// The sample to read a burst from, for a burst found at <paramref name="found"/> in <paramref name="capture"/> whose header has been read: as a station chooses it. For a
    /// format whose window is chosen, the candidate start whose opening measures best (the mean over the opening's tones of the quality in decibels); otherwise, and when the
    /// opening cannot be measured or no candidate measures better, <see cref="ReadFrom(int)"/>.
    /// </summary>
    /// <param name="measurer">A receiver to measure the opening with. Its last receive's results are not disturbed.</param>
    /// <param name="capture">The audio, holding the burst's opening from the earliest candidate on.</param>
    /// <param name="found">The burst's found start in the capture.</param>
    /// <param name="header">The burst's header.</param>
    /// <param name="headerBits">The header's bits: 55.</param>
    public static int Choose(PayloadReceiver measurer, ReadOnlySpan<float> capture, int found, in BurstHeader header, ReadOnlySpan<byte> headerBits)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        return Choose(measurer.Opening, capture, found, header, headerBits, new double[BurstRenderer.Carriers]);
    }

    /// <summary>As <see cref="Choose(PayloadReceiver, ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte})"/>, measuring with a tracked receiver.</summary>
    internal static int Choose(TrackedReceiver measurer, ReadOnlySpan<float> capture, int found, in BurstHeader header, ReadOnlySpan<byte> headerBits)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        return Choose(measurer.Opening, capture, found, header, headerBits, new double[BurstRenderer.Carriers]);
    }

    /// <summary>As <see cref="Choose(PayloadReceiver, ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte})"/> with the caller's measurer and room for 333 values.</summary>
    internal static int Choose(OpeningMeasurer measurer, ReadOnlySpan<float> capture, int found, in BurstHeader header, ReadOnlySpan<byte> headerBits, double[] quality)
    {
        int otherwise = ReadFrom(found);
        if (found < 0 || !Chosen(header.Format))
        {
            return otherwise;
        }

        FormatSpec spec = StandardFormats.Describe(header.Format);
        int tones = HeaderReader.OpeningCarriers(spec.Opening);
        measurer.Prepare(spec.Opening, spec.DriveDb, headerBits[..BurstHeaderCodec.BitCount(header)]);
        double best = MeanDb(measurer, capture, otherwise, quality, tones);
        if (double.IsNaN(best))
        {
            return otherwise;
        }

        int start = otherwise;
        foreach (int candidate in Candidates)
        {
            int at = found - candidate;
            if (at == otherwise || at < 0)
            {
                continue;
            }

            double mean = MeanDb(measurer, capture, at, quality, tones);
            if (mean > best)
            {
                best = mean;
                start = at;
            }
        }

        return start;
    }

    private static double MeanDb(OpeningMeasurer measurer, ReadOnlySpan<float> capture, int start, double[] quality, int tones)
    {
        if (!measurer.MeasurePrepared(capture, start, quality))
        {
            return double.NaN;
        }

        double sum = 0;
        int count = 0;
        for (int i = 0; i < tones; i++)
        {
            double q = quality[i];
            if (!double.IsNaN(q))
            {
                sum += 10 * Math.Log10(Math.Max(q, 1e-12));
                count++;
            }
        }

        return count == 0 ? double.NaN : sum / count;
    }

    /// <summary>The sample to hand a reader for a burst found at <paramref name="found"/>: <see cref="Slack"/> earlier, or the capture's first sample when the burst starts nearer to it than that.</summary>
    public static int ReadFrom(int found) => found < 0 ? found : Math.Max(0, found - Slack);
}
