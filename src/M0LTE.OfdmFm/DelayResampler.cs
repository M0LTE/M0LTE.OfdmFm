namespace M0LTE.OfdmFm;

/// <summary>
/// Takes a time-varying delay out of a stretch of a capture: the prototype's <c>lab.resample_delay</c>. Output sample
/// <c>i</c> is the capture read at <c>at + i + d(i)</c>, where <c>d</c> is the delay curve in samples, by a 48-tap
/// Hann-windowed sinc interpolation; the curve is given at knots (seconds from the burst's first sample, the lead-in's
/// <c>lead</c> samples before output sample <c>lead</c>) and is linear between them, the first value before the first knot
/// and the last value after the last. Reads before the capture's first sample and after its last take those samples.
/// </summary>
/// <remarks>
/// The prototype builds each kernel from a sinc and a window evaluated tap by tap. Here the sinc's numerator is
/// <c>sin(pi (k - f)) = -(-1)^k sin(pi f)</c> and the window's cosine is <c>cos(pi k / 24) cos(pi f / 24) + sin(pi k / 24) sin(pi f / 24)</c>,
/// the same numbers (identities, not approximations) with two trigonometric calls a sample instead of ninety-six; the
/// fixed cosines and sines of <c>pi k / 24</c> are computed once. Nothing is stored between calls, so one instance (or
/// the static methods) may be used from anywhere.
/// </remarks>
internal static class DelayResampler
{
    /// <summary>Taps of the interpolation.</summary>
    public const int Taps = 48;

    private const int Half = Taps / 2;
    private const double SampleRate = BurstRenderer.SampleRate;

    /// <summary>Taps of the receiver's cheaper interpolation, for the symbol loop: the same kernel shape, shorter.</summary>
    internal const int CoarseTaps = 24;

    private const int CoarseHalf = CoarseTaps / 2;

    private static readonly double[] CosK = BuildK(false);
    private static readonly double[] SinK = BuildK(true);
    private static readonly double[] HalfCosK = Scale(CosK, 0.5);
    private static readonly double[] HalfSinK = Scale(SinK, 0.5);
    private static readonly double[] SignK = BuildSign();
    private static readonly double[] CoarseCosK = BuildCoarseK(false);
    private static readonly double[] CoarseSinK = BuildCoarseK(true);
    private static readonly double[] CoarseHalfCosK = Scale(CoarseCosK, 0.5);
    private static readonly double[] CoarseHalfSinK = Scale(CoarseSinK, 0.5);
    private static readonly double[] CoarseSignK = BuildCoarseSign();

    /// <summary>Resamples <paramref name="n"/> samples of <paramref name="capture"/> from <paramref name="at"/> (which may lie before the capture) along the delay curve, into <paramref name="output"/>.</summary>
    /// <param name="capture">The capture.</param>
    /// <param name="at">The index in the capture of output sample 0 before any delay.</param>
    /// <param name="n">Samples to produce.</param>
    /// <param name="knots">Times of the curve's knots in seconds from the burst's first sample, increasing; at least one.</param>
    /// <param name="delays">The delay at each knot in seconds (positive reads the capture later).</param>
    /// <param name="lead">Output samples before the burst's first sample.</param>
    /// <param name="output">At least <paramref name="n"/> samples.</param>
    public static void Resample(ReadOnlySpan<float> capture, int at, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, Span<double> output)
    {
        Check(capture, n, knots, delays, output.Length);
        int segment = 0;
        for (int i = 0; i < n; i++)
        {
            output[i] = Sample(capture, at, i, knots, delays, lead, ref segment);
        }
    }

    /// <summary>As <see cref="Resample(ReadOnlySpan{float}, int, int, ReadOnlySpan{double}, ReadOnlySpan{double}, int, Span{double})"/>, each output rounded to a float.</summary>
    public static void Resample(ReadOnlySpan<float> capture, int at, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, Span<float> output)
    {
        Check(capture, n, knots, delays, output.Length);
        int segment = 0;
        for (int i = 0; i < n; i++)
        {
            output[i] = (float)Sample(capture, at, i, knots, delays, lead, ref segment);
        }
    }

    /// <summary>
    /// As <see cref="Resample(ReadOnlySpan{float}, int, int, ReadOnlySpan{double}, ReadOnlySpan{double}, int, Span{float})"/> with
    /// a <see cref="CoarseTaps"/>-tap kernel: a cheaper interpolation for the receiver's symbol loop and fine track, whose residual error the delay
    /// ladder and the block tracker take out.
    /// </summary>
    internal static void ResampleCoarse(ReadOnlySpan<float> capture, int at, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, Span<float> output)
    {
        Check(capture, n, knots, delays, output.Length);
        int segment = 0;
        for (int i = 0; i < n; i++)
        {
            output[i] = (float)CoarseSample(capture, at, i, knots, delays, lead, ref segment);
        }
    }

    private const int ParallelChunk = 512;

    /// <summary>
    /// One chunk of output samples for a coarse resample on a helper pool thread: every output sample depends only on the
    /// capture and the curve, so samples split into disjoint chunks and each is computed exactly as the serial loop does.
    /// </summary>
    internal sealed unsafe class CoarseResampleJob : PoolJob
    {
        internal float* Capture;
        internal int CaptureLength;
        internal float* Output;
        internal double* Knots;
        internal double* Delays;
        internal int KnotCount;
        internal int At;
        internal int First;
        internal int N;
        internal int Lead;

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            int start = index * ParallelChunk;
            int end = Math.Min(start + ParallelChunk, N);
            var capture = new ReadOnlySpan<float>(Capture, CaptureLength);
            var knots = new ReadOnlySpan<double>(Knots, KnotCount);
            var delays = new ReadOnlySpan<double>(Delays, KnotCount);
            int segment = 0;
            for (int i = start; i < end; i++)
            {
                Output[i] = (float)CoarseSample(capture, At, First + i, knots, delays, Lead, ref segment);
            }
        }
    }

    /// <summary>As <see cref="ResampleCoarse(ReadOnlySpan{float}, int, int, ReadOnlySpan{double}, ReadOnlySpan{double}, int, Span{float})"/>, over the helper pool when helpers are free.</summary>
    internal static unsafe void ResampleCoarse(ReadOnlySpan<float> capture, int at, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, Span<float> output, CoarseResampleJob job) =>
        ResampleCoarseRange(capture, at, 0, n, knots, delays, lead, output, job);

    /// <summary>As <see cref="ResampleCoarse(ReadOnlySpan{float}, int, int, ReadOnlySpan{double}, ReadOnlySpan{double}, int, Span{float})"/> for output samples <paramref name="first"/> to <paramref name="first"/> + <paramref name="n"/> - 1, written from index 0 of <paramref name="output"/>.</summary>
    internal static unsafe void ResampleCoarseRange(ReadOnlySpan<float> capture, int at, int first, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, Span<float> output, CoarseResampleJob job)
    {
        Check(capture, n, knots, delays, output.Length);
        if (n == 0)
        {
            return;
        }

        int chunks = (n + ParallelChunk - 1) / ParallelChunk;
        // Small resamples (one symbol at a time in a streaming receive) cost more to dispatch to helpers than to run here.
        if (chunks < 8 || !BlockDecodePool.HelpersAvailable(chunks))
        {
            int segment = 0;
            for (int i = 0; i < n; i++)
            {
                output[i] = (float)CoarseSample(capture, at, first + i, knots, delays, lead, ref segment);
            }

            return;
        }

        job.CaptureLength = capture.Length;
        job.KnotCount = knots.Length;
        job.At = at;
        job.First = first;
        job.N = n;
        job.Lead = lead;
        fixed (float* cp = capture)
        fixed (float* op = output)
        fixed (double* kp = knots)
        fixed (double* dp = delays)
        {
            job.Capture = cp;
            job.Output = op;
            job.Knots = kp;
            job.Delays = dp;
            BlockDecodePool.Run(job, chunks);
        }
    }

    /// <summary>
    /// The zero-delay case without the interpolation: output sample <c>i</c> is the capture at <c>at + i</c>, rounded to a
    /// float, with reads outside the capture taking its first or last sample. This is exactly
    /// <see cref="Resample(ReadOnlySpan{float}, int, int, ReadOnlySpan{double}, ReadOnlySpan{double}, int, Span{float})"/> with a
    /// curve of zero, because only the sinc's centre tap is then non-zero, and it is 1; a negative zero comes out positive, as the
    /// resampler's sum makes it.
    /// </summary>
    public static void Copy(ReadOnlySpan<float> capture, int at, int n, Span<float> output)
    {
        if ((uint)n > (uint)output.Length || capture.Length == 0)
        {
            throw new ArgumentException("The output cannot hold the samples, or the capture is empty.", nameof(n));
        }

        // The resampler's sum starts at +0 and turns a negative zero into it; adding +0 does the same, and leaves every other sample alone.
        if (at >= 0 && at <= capture.Length - n)
        {
            for (int i = 0; i < n; i++)
            {
                output[i] = capture[at + i] + 0.0f;
            }

            return;
        }

        for (int i = 0; i < n; i++)
        {
            output[i] = capture[Math.Clamp(at + i, 0, capture.Length - 1)] + 0.0f;
        }
    }

    /// <summary>
    /// <c>numpy.interp</c> of <paramref name="x"/> on <paramref name="xp"/> (increasing) and <paramref name="fp"/>: linear between
    /// the points, the end values outside. <paramref name="segment"/> remembers where the last call ended and must start at 0;
    /// successive calls must not decrease <paramref name="x"/>.
    /// </summary>
    internal static double Interpolate(double x, ReadOnlySpan<double> xp, ReadOnlySpan<double> fp, ref int segment)
    {
        int last = xp.Length - 1;
        if (x < xp[0])
        {
            return fp[0];
        }

        if (x > xp[last])
        {
            return fp[last];
        }

        while (segment < last && x >= xp[segment + 1])
        {
            segment++;
        }

        if (segment == last)
        {
            return fp[last];
        }

        double slope = (fp[segment + 1] - fp[segment]) / (xp[segment + 1] - xp[segment]);
        return (slope * (x - xp[segment])) + fp[segment];
    }

    private static void Check(ReadOnlySpan<float> capture, int n, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int room)
    {
        if (capture.Length == 0)
        {
            throw new ArgumentException("The capture is empty.", nameof(capture));
        }

        if (knots.Length == 0 || delays.Length != knots.Length)
        {
            throw new ArgumentException("Need at least one knot, and a delay for each.", nameof(delays));
        }

        if (n < 0 || room < n)
        {
            throw new ArgumentException("The output cannot hold the samples.", nameof(n));
        }
    }

    private static double Sample(ReadOnlySpan<float> capture, int at, int i, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, ref int segment)
    {
        double tt = (i - lead) / SampleRate;
        double d = Interpolate(tt, knots, delays, ref segment) * SampleRate;
        double pos = (at + (double)i) + d;
        double floor = Math.Floor(pos);
        double frac = pos - floor;
        int baseIndex = (int)floor;
        double sinF = Math.Sin(Math.PI * frac);
        (double sinW, double cosW) = Math.SinCos(Math.PI * frac / Half);
        int first = baseIndex - Half + 1;
        double sum = 0;
        if (first >= 0 && first + Taps <= capture.Length)
        {
            for (int j = 0; j < Taps; j++)
            {
                int k = j - Half + 1;
                double x = k - frac;
                double sinc;
                if (x == 0)
                {
                    sinc = 1.0;
                }
                else
                {
                    sinc = (SignK[j] * sinF) / (Math.PI * x);
                }

                double window = 0.5 + ((HalfCosK[j] * cosW) + (HalfSinK[j] * sinW));
                sum += capture[first + j] * (sinc * window);
            }
        }
        else
        {
            for (int j = 0; j < Taps; j++)
            {
                int k = j - Half + 1;
                double x = k - frac;
                double sinc;
                if (x == 0)
                {
                    sinc = 1.0;
                }
                else
                {
                    sinc = (SignK[j] * sinF) / (Math.PI * x);
                }

                double window = 0.5 + ((HalfCosK[j] * cosW) + (HalfSinK[j] * sinW));
                sum += capture[Math.Clamp(first + j, 0, capture.Length - 1)] * (sinc * window);
            }
        }

        return sum;
    }

    private static double CoarseSample(ReadOnlySpan<float> capture, int at, int i, ReadOnlySpan<double> knots, ReadOnlySpan<double> delays, int lead, ref int segment)
    {
        double tt = (i - lead) / SampleRate;
        double d = Interpolate(tt, knots, delays, ref segment) * SampleRate;
        double pos = (at + (double)i) + d;
        double floor = Math.Floor(pos);
        double frac = pos - floor;
        int baseIndex = (int)floor;
        double sinF = Math.Sin(Math.PI * frac);
        (double sinW, double cosW) = Math.SinCos(Math.PI * frac / CoarseHalf);
        int first = baseIndex - CoarseHalf + 1;
        double sum = 0;
        for (int j = 0; j < CoarseTaps; j++)
        {
            int k = j - CoarseHalf + 1;
            double x = k - frac;
            double sinc;
            if (x == 0)
            {
                sinc = 1.0;
            }
            else
            {
                sinc = (CoarseSignK[j] * sinF) / (Math.PI * x);
            }

            double window = 0.5 + ((CoarseHalfCosK[j] * cosW) + (CoarseHalfSinK[j] * sinW));
            sum += capture[Math.Clamp(first + j, 0, capture.Length - 1)] * (sinc * window);
        }

        return sum;
    }

    private static double[] BuildCoarseK(bool sine)
    {
        var table = new double[CoarseTaps];
        for (int j = 0; j < CoarseTaps; j++)
        {
            int k = j - CoarseHalf + 1;
            double a = Math.PI * k / CoarseHalf;
            table[j] = sine ? Math.Sin(a) : Math.Cos(a);
        }

        return table;
    }

    private static double[] BuildCoarseSign()
    {
        var table = new double[CoarseTaps];
        for (int j = 0; j < CoarseTaps; j++)
        {
            table[j] = ((j - CoarseHalf + 1) & 1) == 0 ? -1.0 : 1.0;
        }

        return table;
    }

    // cos and sin of pi k / 24 for the taps k = -23 .. 24 (index j = k + 23).
    private static double[] BuildK(bool sine)
    {
        var table = new double[Taps];
        for (int j = 0; j < Taps; j++)
        {
            int k = j - Half + 1;
            double a = Math.PI * k / Half;
            table[j] = sine ? Math.Sin(a) : Math.Cos(a);
        }

        return table;
    }

    private static double[] Scale(double[] table, double factor)
    {
        var scaled = new double[table.Length];
        for (int j = 0; j < table.Length; j++)
        {
            scaled[j] = table[j] * factor;
        }

        return scaled;
    }

    // -(-1)^k: the sinc's numerator is this times sin(pi f).
    private static double[] BuildSign()
    {
        var table = new double[Taps];
        for (int j = 0; j < Taps; j++)
        {
            table[j] = ((j - Half + 1) & 1) == 0 ? -1.0 : 1.0;
        }

        return table;
    }
}
