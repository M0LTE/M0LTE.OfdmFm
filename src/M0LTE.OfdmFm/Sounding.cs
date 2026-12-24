namespace M0LTE.OfdmFm;

/// <summary>
/// The sounding signal of docs/self-tuning-design.md section 3: a 1 kHz tone stepped through the trial's ladder, then a
/// fixed multitone, appended to an ordinary opening and header. The tone levels are the transmitter's audio levels in
/// dBFS (peak amplitude over full scale); what a receiver measures is the deviation they produce, which is the same
/// shape scaled by the transmitter's peak deviation at full scale.
/// </summary>
/// <remarks>
/// The ladder runs -24, -18, -12, -9, -6, -3 and -1 dBFS, 80 ms each. The design sends a first sounding of five steps (to
/// -6 dBFS) and the full seven only once a calibrated figure shows full scale is inside the cap; a sounding's header
/// carries the number of steps in its burst-number field. The multitone follows the ladder: equal-amplitude tones at 1, 3 and 8 kHz,
/// the last the top of the widest standard band, at -12 dBFS peak. 8 kHz is the reference point for "the top of the
/// band" in the calibration item; 3 kHz is the highest tone a narrow-band radio passes, and 1 kHz is the reference.
/// </remarks>
public static class Sounding
{
    /// <summary>The sample rate the waveform is made at, hertz.</summary>
    public const int SampleRate = 48000;

    /// <summary>The tone's frequency, hertz.</summary>
    public const double ToneHz = 1000.0;

    /// <summary>The 80 ms each ladder step lasts, samples.</summary>
    public const int StepSamples = 3840;

    /// <summary>10 ms skipped at each end of a step so that its edges and the receiver's filters do not enter the measurement.</summary>
    public const int StepGuardSamples = 480;

    /// <summary>The multitone's length, samples: 200 ms.</summary>
    public const int MultiToneSamples = 9600;

    /// <summary>The multitone's total peak level, dBFS: the three components' peaks add to this, so the waveform never rises above it. Peak, not root mean square, so that the first sounding stays under its highest ladder step.</summary>
    public const double MultiToneDbfs = -12.0;

    internal static readonly double[] Multi = [1000.0, 3000.0, 8000.0];

    internal static readonly double[] Harmonics = [2000.0, 3000.0];

    /// <summary>The multitone's frequencies, hertz: the response is reported at 3 kHz and 8 kHz against 1 kHz.</summary>
    public static ReadOnlySpan<double> MultiToneHz => Multi;

    /// <summary>The frequencies at which a sounding measures harmonics, hertz: the second and third of the tone.</summary>
    public static ReadOnlySpan<double> HarmonicHz => Harmonics;

    /// <summary>Symbols in the ordinary opening and header before the tone: the first-contact format's training and header symbols.</summary>
    public static int OpeningSymbols => StandardFormats.OpeningSymbols(StandardFormats.FirstContact);

    /// <summary>Samples in the ordinary opening and header before the tone.</summary>
    public static int OpeningSamples => OpeningSymbols * BurstRenderer.SymbolSamples;

    /// <summary>The most ladder steps a sounding can carry: the full ladder.</summary>
    public const int MaxSteps = 7;

    /// <summary>The steps the first sounding carries: five, to -6 dBFS. The sixth and seventh raise the tone above that, and wait until a calibrated figure shows full scale fits the station's cap.</summary>
    public const int FirstSoundingSteps = 5;

    private static readonly double[] Ladder = [-24.0, -18.0, -12.0, -9.0, -6.0, -3.0, -1.0];

    /// <summary>The ladder's levels in dBFS, lowest first. The design's trial used these steps, whose first two are 6 dB apart and the rest 3 dB.</summary>
    public static ReadOnlySpan<double> LadderDbfs => Ladder;

    /// <summary>Samples the tone and multitone take for a ladder of <paramref name="steps"/> steps.</summary>
    public static int ToneSamples(int steps)
    {
        ValidateSteps(steps);
        return (steps * StepSamples) + MultiToneSamples;
    }

    /// <summary>Samples the whole sounding takes, the ordinary opening and header included and any lead-in not.</summary>
    public static int TotalSamples(int steps) => OpeningSamples + ToneSamples(steps);

    /// <summary>
    /// Writes the tone and multitone into <paramref name="destination"/>, <see cref="ToneSamples"/> samples. The first
    /// sample is the first sample after the header. The tone is continuous in phase from step to step (each step's
    /// amplitude changes at a zero crossing), and the multitone's components all start at phase zero.
    /// </summary>
    public static void WriteTone(Span<double> destination, int steps)
    {
        int total = ToneSamples(steps);
        if (destination.Length < total)
        {
            throw new ArgumentException($"Need room for {total} samples.", nameof(destination));
        }

        int at = 0;
        for (int step = 0; step < steps; step++)
        {
            double amplitude = DbToAmplitude(Ladder[step]);
            for (int i = 0; i < StepSamples; i++, at++)
            {
                destination[at] = amplitude * Math.Sin(2.0 * Math.PI * ToneHz * i / SampleRate);
            }
        }

        // Each component is an equal share of the multitone's peak, so the three peaks add up to the level named.
        double each = DbToAmplitude(MultiToneDbfs) / Multi.Length;
        for (int i = 0; i < MultiToneSamples; i++, at++)
        {
            double v = 0;
            foreach (double hz in Multi)
            {
                v += each * Math.Sin(2.0 * Math.PI * hz * i / SampleRate);
            }

            destination[at] = v;
        }
    }

    internal static void ValidateSteps(int steps)
    {
        if (steps is < 1 or > MaxSteps)
        {
            throw new ArgumentOutOfRangeException(nameof(steps), steps, $"A sounding has 1 to {MaxSteps} ladder steps.");
        }
    }

    internal static double DbToAmplitude(double db) => Math.Pow(10.0, db / 20.0);
}

/// <summary>
/// What a receiver measured from one sounding of one transmitter: the ladder's levels, how far they are linear, where
/// limiting begins, the tone's harmonics, and the multitone's response against 1 kHz. The levels are in the receiver's
/// own audio units, and in kHz when the receiver knows its own scale (an anchor); without one only ratios mean anything,
/// which is why the design's calibration item may carry 0 for the absolute figure.
/// </summary>
public sealed class SoundingMeasurement
{
    private readonly double[] _levelsDb;
    private readonly double[] _deviationKhz;

    private SoundingMeasurement(
        int steps,
        double[] levelsDb,
        double[] deviationKhz,
        bool anchored,
        double audioAtFullScale,
        double? peakDeviationKhz,
        double? onsetDbfs,
        double linearityDb,
        double harmonicsDb,
        double response3KhzDb,
        double responseTopDb)
    {
        Steps = steps;
        _levelsDb = levelsDb;
        _deviationKhz = deviationKhz;
        Anchored = anchored;
        AudioAtFullScale = audioAtFullScale;
        PeakDeviationKhz = peakDeviationKhz;
        OnsetDbfs = onsetDbfs;
        LinearityDb = linearityDb;
        HarmonicsDb = harmonicsDb;
        Response3KhzDb = response3KhzDb;
        ResponseTopDb = responseTopDb;
    }

    /// <summary>Ladder steps measured.</summary>
    public int Steps { get; }

    /// <summary>True when the receiver knows its audio level per kHz, so the kHz figures are absolute.</summary>
    public bool Anchored { get; }

    /// <summary>The tone's amplitude at full scale in the receiver's own audio units, from the line through the linear steps: the figure an unanchored receiver divides by a known transmission's kHz to find its own scale.</summary>
    public double AudioAtFullScale { get; }

    /// <summary>The transmitter's peak deviation at full scale, kHz: the ladder's line extended to 0 dBFS, or the level it flattens at when the transmitter limits. Null without an anchor.</summary>
    public double? PeakDeviationKhz { get; }

    /// <summary>The first ladder step that falls 1 dB short of the line through the low steps, in dBFS; null when the ladder is linear to its top.</summary>
    public double? OnsetDbfs { get; }

    /// <summary>The worst departure of a linear step from the line through the two lowest steps, dB. A clean ladder is a few hundredths; a sounding with something else on top of it is far larger, and a station should not trust it.</summary>
    public double LinearityDb { get; }

    /// <summary>The worst second or third harmonic of the tone against the fundamental, dB, over the linear steps.</summary>
    public double HarmonicsDb { get; }

    /// <summary>The multitone's 3 kHz level against its 1 kHz level, dB.</summary>
    public double Response3KhzDb { get; }

    /// <summary>The multitone's 8 kHz level against its 1 kHz level, dB.</summary>
    public double ResponseTopDb { get; }

    /// <summary>Each step's tone level in the receiver's audio units, dB relative to full scale.</summary>
    public ReadOnlySpan<double> StepLevelsDb => _levelsDb;

    /// <summary>Each step's deviation in kHz when anchored; empty when not.</summary>
    public ReadOnlySpan<double> StepDeviationKhz => _deviationKhz;

    /// <summary>
    /// Measures a sounding from received audio. <paramref name="start"/> is the first training sample of the burst (what
    /// the detector gives); <paramref name="steps"/> is the header's burst number. <paramref name="audioUnitsPerKhz"/> is
    /// the receiver's own audio level per kHz of deviation, or null when it has no anchor.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is not 1 to 7, <paramref name="start"/> is negative, or the level is not positive.</exception>
    /// <exception cref="ArgumentException">The audio does not hold the whole sounding.</exception>
    public static SoundingMeasurement Measure(ReadOnlySpan<float> audio, int start, int steps, double? audioUnitsPerKhz) =>
        Measure(OpeningLayout.Current, audio, start, steps, audioUnitsPerKhz);

    /// <summary>As the public form, for a sounding whose opening has another <paramref name="layout"/>.</summary>
    internal static SoundingMeasurement Measure(OpeningLayout layout, ReadOnlySpan<float> audio, int start, int steps, double? audioUnitsPerKhz)
    {
        Sounding.ValidateSteps(steps);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        if (audioUnitsPerKhz is { } units && (!(units > 0) || double.IsInfinity(units)))
        {
            throw new ArgumentOutOfRangeException(nameof(audioUnitsPerKhz), units, "The receiver's level per kHz must be positive.");
        }

        int openingSamples = layout.OpeningSamples(FormatOpening.UpTo1500Hz);
        int toneStart = start + openingSamples;
        int total = openingSamples + Sounding.ToneSamples(steps);
        if (start + total > audio.Length)
        {
            throw new ArgumentException($"The audio does not hold a sounding of {total} samples from sample {start}.", nameof(audio));
        }

        int window = Sounding.StepSamples - (2 * Sounding.StepGuardSamples);
        var levelsDb = new double[steps];
        var amplitudes = new double[steps];
        var peaks = new double[steps];
        var harmonics = new double[steps];
        for (int step = 0; step < steps; step++)
        {
            int from = toneStart + (step * Sounding.StepSamples) + Sounding.StepGuardSamples;
            double fundamental = Amplitude(audio.Slice(from, window), Sounding.ToneHz);
            amplitudes[step] = fundamental;
            peaks[step] = PeakAmplitude(audio.Slice(from, window));
            levelsDb[step] = fundamental > 0 ? 20.0 * Math.Log10(fundamental) : double.NegativeInfinity;
            double harmonicPower = 0;
            foreach (double hz in Sounding.Harmonics)
            {
                double h = Amplitude(audio.Slice(from, window), hz);
                harmonicPower += h * h;
            }

            harmonics[step] = fundamental > 0 && harmonicPower > 0 ? 10.0 * Math.Log10(harmonicPower / (fundamental * fundamental)) : -200.0;
        }

        // The two lowest steps give the line; a step more than 1 dB below it is where limiting starts. The design's
        // "first step 1 dB short" is exactly this test, and taking the line from the bottom keeps a limiter's flat top
        // from tilting it.
        double offset = ((levelsDb[0] - Sounding.LadderDbfs[0]) + (levelsDb[Math.Min(1, steps - 1)] - Sounding.LadderDbfs[Math.Min(1, steps - 1)])) / 2.0;
        int linear = steps;
        double? onset = null;
        for (int step = 1; step < steps; step++)
        {
            if (levelsDb[step] - (Sounding.LadderDbfs[step] + offset) < -1.0)
            {
                // Limiting is a flat top, not one dip: the candidate counts only when every later step is also at
                // least 1 dB short of the line and the ladder never falls. A fade or a collision in one step is not
                // limiting, and treating it as one would under-state the deviation.
                bool flat = true;
                for (int later = step; later < steps && flat; later++)
                {
                    flat = levelsDb[later] - (Sounding.LadderDbfs[later] + offset) <= -1.0
                        && (later == step || levelsDb[later] >= levelsDb[later - 1] - 0.2);
                }

                if (flat)
                {
                    onset = Sounding.LadderDbfs[step];
                    linear = step;
                }

                break;
            }
        }

        double worstHarmonic = -200.0;
        double linearity = 0;
        if (!double.IsFinite(offset))
        {
            linearity = double.PositiveInfinity;
        }

        for (int step = 0; step < steps; step++)
        {
            worstHarmonic = Math.Max(worstHarmonic, harmonics[step]);
            if (step < linear)
            {
                linearity = Math.Max(linearity, Math.Abs(levelsDb[step] - (Sounding.LadderDbfs[step] + offset)));
            }
        }

        int multiStart = toneStart + (steps * Sounding.StepSamples);
        int multiWindow = Sounding.MultiToneSamples - 480;
        var multi = new double[Sounding.Multi.Length];
        for (int i = 0; i < multi.Length; i++)
        {
            multi[i] = Amplitude(audio.Slice(multiStart + 240, multiWindow), Sounding.Multi[i]);
        }

        double response3 = Ratio(multi[1], multi[0]);
        double responseTop = Ratio(multi[2], multi[0]);

        double audioAtFull = 0;
        int counted = 0;
        for (int step = 0; step < linear; step++)
        {
            audioAtFull += amplitudes[step] / Sounding.DbToAmplitude(Sounding.LadderDbfs[step]);
            counted++;
        }

        audioAtFull /= counted;

        var deviation = Array.Empty<double>();
        double? peak = null;
        if (audioUnitsPerKhz is { } scale)
        {
            deviation = new double[steps];
            double fitted = 0;
            int fittedCount = 0;
            for (int step = 0; step < steps; step++)
            {
                deviation[step] = amplitudes[step] / scale;
                if (step < linear)
                {
                    // What the line through the low steps says full scale gives.
                    fitted += deviation[step] / Sounding.DbToAmplitude(Sounding.LadderDbfs[step]);
                    fittedCount++;
                }
            }

            fitted /= fittedCount;
            if (onset is null)
            {
                peak = fitted;
            }
            else
            {
                // The transmitter is compressing, so the fundamental no longer follows the drive. Its flat top is the
                // deviation it reaches, but only when the two highest steps agree that it has stopped rising; one
                // clipped step is not a plateau, and the line through the linear steps over-states, which is the safe side.
                double highest = peaks[steps - 1];
                double second = steps >= 2 ? peaks[steps - 2] : 0;
                bool plateau = highest > 0 && second > 0 && 20.0 * Math.Log10(highest / second) <= 0.5;
                double top = 0;
                if (plateau)
                {
                    for (int step = 0; step < steps; step++)
                    {
                        top = Math.Max(top, peaks[step]);
                    }
                }

                peak = top > 0 ? top / scale : fitted;
            }
        }

        return new SoundingMeasurement(steps, levelsDb, deviation, audioUnitsPerKhz is not null, audioAtFull, peak, onset, linearity, worstHarmonic, response3, responseTop);
    }

    private static double Ratio(double numerator, double denominator) =>
        numerator > 0 && denominator > 0 && double.IsFinite(20.0 * Math.Log10(numerator / denominator))
            ? 20.0 * Math.Log10(numerator / denominator)
            : -8.0;

    /// <summary>The amplitude of a sinusoid at <paramref name="hz"/> in a window that holds a whole number of its cycles (Goertzel).</summary>
    internal static double Amplitude(ReadOnlySpan<float> x, double hz)
    {
        double w = 2.0 * Math.PI * hz / Sounding.SampleRate;
        double coefficient = 2.0 * Math.Cos(w);
        double s1 = 0;
        double s2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double s0 = x[i] + (coefficient * s1) - s2;
            s2 = s1;
            s1 = s0;
        }

        double power = (s1 * s1) + (s2 * s2) - (coefficient * s1 * s2);
        return 2.0 * Math.Sqrt(Math.Max(0.0, power)) / x.Length;
    }

    private static double PeakAmplitude(ReadOnlySpan<float> x)
    {
        double peak = 0;
        for (int i = 0; i < x.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(x[i]));
        }

        return peak;
    }
}
