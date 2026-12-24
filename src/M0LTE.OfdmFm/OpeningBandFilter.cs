namespace M0LTE.OfdmFm;

/// <summary>
/// The band-pass each opening's burst search listens through: what lies outside the opening's own tones is taken out of the audio before it is correlated with the opening's training
/// and before its energy is summed, so that neither sees it. Both must see the same audio: a correlation divided by the energy of a narrower band than it was taken over is not bounded
/// by 1, and reads tones outside the band as bursts (M0LTE.OfdmFm#153 and the review of #162).
/// </summary>
/// <remarks>
/// <para>A linear-phase filter of <see cref="Length"/> taps (a windowed sinc, Hamming window), applied with its delay taken out: output sample n is the weighted sum of input samples
/// n - <see cref="HalfLength"/> to n + <see cref="HalfLength"/>. So a burst found in the filtered audio starts at the same sample as in the unfiltered audio, and a search needs
/// <see cref="HalfLength"/> samples either side of what it searches.</para>
/// <para>The passband is the opening's tones, half a tone's spacing beyond the first and the last. The response is half-way down <see cref="EdgeHz"/> beyond that and 53 dB down about
/// twice as far, so at the bottom of every band 50 Hz hum is 41 dB down and 60 Hz hum 31 dB down. Sub-audible tones from about 120 Hz up are not taken out: they lie too close to the first tone (211 Hz) to part from it.</para>
/// </remarks>
internal static class OpeningBandFilter
{
    /// <summary>Samples of input the filter needs either side of an output sample.</summary>
    public const int HalfLength = 512;

    /// <summary>Taps.</summary>
    public const int Length = (2 * HalfLength) + 1;

    /// <summary>How far beyond the passband's edge the response is half-way down: half the transition a Hamming window of this length gives (3.3 x 48000 / 1025 = 155 Hz).</summary>
    public const double EdgeHz = 78.0;

    private static readonly double[][] AllTaps = [Design(FormatOpening.Full), Design(FormatOpening.UpTo3000Hz), Design(FormatOpening.UpTo1500Hz)];

    /// <summary>The opening's taps, symmetric about the middle one.</summary>
    public static ReadOnlySpan<double> Taps(FormatOpening opening) => AllTaps[Index(opening)];

    /// <summary>
    /// The filter's gain at each bin of a transform of <paramref name="size"/> samples, with its delay taken out (so the gains are real): bin k is frequency k x 48000 / size, and bins above the
    /// middle mirror those below. Multiplying a frame's transform by this and transforming back gives the filtered frame, exact except within <see cref="HalfLength"/> samples of either end.
    /// </summary>
    public static double[] Response(FormatOpening opening, int size)
    {
        ReadOnlySpan<double> taps = Taps(opening);
        var gain = new double[size];
        for (int k = 0; k <= size / 2; k++)
        {
            // Symmetric taps: the middle one plus twice the cosine sum of the rest.
            double w = 2 * Math.PI * k / size;
            double sum = taps[HalfLength];
            for (int n = 1; n <= HalfLength; n++)
            {
                sum += 2 * taps[HalfLength + n] * Math.Cos(w * n);
            }

            gain[k] = sum;
            if (k > 0 && k < size / 2)
            {
                gain[size - k] = sum;
            }
        }

        return gain;
    }

    /// <summary>The capture through the opening's filter, the same length, taking what lies before its first sample and after its last as silence.</summary>
    public static double[] Apply(FormatOpening opening, double[] capture)
    {
        var padded = new double[capture.Length + (2 * HalfLength)];
        capture.CopyTo(padded, HalfLength);

        // The taps are symmetric, so a correlation with them is the convolution.
        return BurstFinder.Correlate(padded, AllTaps[Index(opening)]);
    }

    private static int Index(FormatOpening opening) => opening switch
    {
        FormatOpening.Full => 0,
        FormatOpening.UpTo3000Hz => 1,
        FormatOpening.UpTo1500Hz => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(opening)),
    };

    private static double[] Design(FormatOpening opening)
    {
        int tones = HeaderReader.OpeningCarriers(opening);
        double spacing = (double)BurstRenderer.SampleRate / BurstRenderer.FftSize;
        double low = (((BurstRenderer.FirstBin - 0.5) * spacing) - EdgeHz) / BurstRenderer.SampleRate;
        double high = (((BurstRenderer.FirstBin + tones - 0.5) * spacing) + EdgeHz) / BurstRenderer.SampleRate;
        var taps = new double[Length];
        for (int i = 0; i < Length; i++)
        {
            int n = i - HalfLength;
            double ideal = n == 0 ? 2 * (high - low) : (Math.Sin(2 * Math.PI * high * n) - Math.Sin(2 * Math.PI * low * n)) / (Math.PI * n);
            double window = 0.54 - (0.46 * Math.Cos(2 * Math.PI * i / (Length - 1)));
            taps[i] = ideal * window;
        }

        return taps;
    }
}
