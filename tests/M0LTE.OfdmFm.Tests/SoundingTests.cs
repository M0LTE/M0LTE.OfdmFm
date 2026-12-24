using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The sounding signal and the receiver's measurement of it (docs/self-tuning-design.md section 3, build-plan slice
/// 2): the stepped tone, the multitone, linearity, the onset of limiting, harmonics, and the response. Nothing here
/// changes what a station sends: the waveform is rendered and measured on its own, through the simulated radio's
/// deviation, limiter, filters and noise.
/// </summary>
public class SoundingTests
{
    private const int Lead = BurstRenderer.DefaultLeadSamples;

    [Fact]
    public void The_Waveform_Is_The_Designed_Length_And_Levels()
    {
        var renderer = new BurstRenderer();
        int total = renderer.SoundingSamples(7);
        total.Should().Be(BurstRenderer.DefaultLeadSamples + Sounding.OpeningSamples + (7 * Sounding.StepSamples) + Sounding.MultiToneSamples);
        var samples = new float[total];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, 7), samples);

        // The tone is at the ladder's levels, which a receiver with a unity scale measures directly.
        SoundingMeasurement m = SoundingMeasurement.Measure(samples, Lead, 7, 1.0);
        for (int step = 0; step < 7; step++)
        {
            m.StepLevelsDb[step].Should().BeApproximately(Sounding.LadderDbfs[step], 0.01, $"step {step}");
        }

        // The multitone's total root mean square is -12 dBFS: a flat receiver measures all three tones equally.
        m.Response3KhzDb.Should().BeApproximately(0, 0.01);
        m.ResponseTopDb.Should().BeApproximately(0, 0.01);
        m.PeakDeviationKhz.Should().BeApproximately(Sounding.DbToAmplitude(0), 0.01);
    }

    /// <summary>Each row is a transmitter unknown to the station: its peak deviation at full scale, and its limiter's full-scale input level (null for none).</summary>
    public static IEnumerable<object[]> Transmitters()
    {
        yield return [0.86, null!];
        yield return [5.2, null!];
        yield return [5.2, 0.35];
    }

    [Theory]
    [MemberData(nameof(Transmitters))]
    public void An_Anchored_Receiver_Recovers_Peak_Deviation_Within_Half_A_Decibel(double peakKhz, double? limiter)
    {
        foreach (int seed in Enumerable.Range(1, 8))
        {
            float[] audio = Receive(peakKhz, limiter, unitsPerKhz: 1000.0, seed, noiseRms: 0.004);
            SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 7, 1000.0);
            double truth = limiter is { } level ? peakKhz * level : peakKhz;
            double error = 20.0 * Math.Log10(m.PeakDeviationKhz!.Value / truth);
            Console.WriteLine($"SOUNDTX khz={peakKhz} limiter={(limiter?.ToString() ?? "none")} seed={seed} measured={m.PeakDeviationKhz:F3} truth={truth:F3} error_db={error:F2}");
            Math.Abs(error).Should().BeLessThanOrEqualTo(0.5, $"seed {seed}: {peakKhz} kHz at full scale");
        }
    }

    [Theory]
    [MemberData(nameof(Transmitters))]
    public void An_Unanchored_Receiver_Reports_Ratios_And_No_Khz(double peakKhz, double? limiter)
    {
        float[] audio = Receive(peakKhz, limiter, unitsPerKhz: 1000.0, seed: 1, noiseRms: 0.004);
        SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 7, null);

        m.Anchored.Should().BeFalse();
        m.PeakDeviationKhz.Should().BeNull();
        m.StepDeviationKhz.Length.Should().Be(0);

        // The steps that are not limited still measure the ladder's own differences, whatever the transmitter's kHz.
        int linear = limiter is { } level ? FirstShortStep(m) : 7;
        for (int step = 1; step < linear; step++)
        {
            double measured = m.StepLevelsDb[step] - m.StepLevelsDb[step - 1];
            double expected = Sounding.LadderDbfs[step] - Sounding.LadderDbfs[step - 1];
            measured.Should().BeApproximately(expected, 0.1, $"step {step}");
        }
    }

    [Fact]
    public void A_Dipped_Step_Is_Not_An_Onset_And_The_Measurement_Is_Discarded()
    {
        // A short fade or collision dips one middle step. That is not a flat top; reading it as limiting would
        // under-state the deviation, the unsafe side for the cap.
        var renderer = new BurstRenderer();
        var audio = new float[renderer.SoundingSamples(7)];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, 7), audio);
        int step = 3;
        int from = Lead + Sounding.OpeningSamples + (step * Sounding.StepSamples) + (Sounding.StepSamples / 2);
        for (int i = from; i < from + (Sounding.StepSamples / 2); i++)
        {
            audio[i] *= 0.6f; // a 4.4 dB dip in the second half of one step
        }

        SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 7, 1.0);
        m.OnsetDbfs.Should().BeNull("one dipped step is not a limiting plateau");
        m.LinearityDb.Should().BeGreaterThan(0.5, "and the ladder is no longer linear, so a station discards it");
    }

    [Fact]
    public void An_All_Zero_Sounding_Fails_The_Linearity_Gate()
    {
        var audio = new float[BurstRenderer.DefaultLeadSamples + Sounding.TotalSamples(5)];
        SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 5, 1.0);
        double.IsFinite(m.LinearityDb).Should().BeFalse("a sounding with no tone cannot pass the gate");
    }

    [Fact]
    public void The_Onset_Of_Limiting_Is_The_First_Step_One_Decibel_Short()
    {
        foreach (double level in new[] { 0.7, 0.5, 0.35, 0.25 })
        {
            float[] audio = Receive(5.2, level, unitsPerKhz: 1000.0, seed: 1, noiseRms: 0.004);
            SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 7, 1000.0);
            double expected = ExpectedOnset(level);
            Console.WriteLine($"SOUNDONSET limiter={level} expected={expected:F3} measured={(m.OnsetDbfs?.ToString("F3") ?? "none")}");
            m.OnsetDbfs.Should().Be(expected, $"a hard limiter at {level} full scale starts to bite at {expected} dBFS");
        }

        float[] linear = Receive(5.2, null, unitsPerKhz: 1000.0, seed: 1, noiseRms: 0.004);
        SoundingMeasurement.Measure(linear, Lead, 7, 1000.0).OnsetDbfs.Should().BeNull();
    }

    [Fact]
    public void Harmonics_Are_Low_On_A_Linear_Transmitter_And_Rise_At_A_Hard_Limiter()
    {
        SoundingMeasurement linear = SoundingMeasurement.Measure(Receive(5.2, null, 1000.0, 1, 0.004), Lead, 7, 1000.0);
        SoundingMeasurement limited = SoundingMeasurement.Measure(Receive(5.2, 0.35, 1000.0, 1, 0.004), Lead, 7, 1000.0);
        Console.WriteLine($"SOUNDHARM linear={linear.HarmonicsDb:F1} limited={limited.HarmonicsDb:F1}");
        linear.HarmonicsDb.Should().BeLessThan(-40.0);
        limited.HarmonicsDb.Should().BeGreaterThan(-25.0);
    }

    [Fact]
    public void The_Multitone_Measures_The_Response_Against_One_kHz()
    {
        var curve = new AudioCurve((100, 0), (1000, 0), (3000, -6), (8000, -12)).Build();
        float[] audio = Receive(5.2, null, 1000.0, 1, 0.004);
        curve.Process(audio.AsSpan());
        SoundingMeasurement m = SoundingMeasurement.Measure(audio, Lead, 7, 1000.0);
        Console.WriteLine($"SOUNDRESP three={m.Response3KhzDb:F2} top={m.ResponseTopDb:F2}");
        m.Response3KhzDb.Should().BeApproximately(-6.0, 1.0);
        m.ResponseTopDb.Should().BeApproximately(-12.0, 1.0);
    }

    [Fact]
    public void The_Header_Names_Type_Three_And_Its_Steps_And_An_Older_Station_Holds_Long_Enough()
    {
        for (int steps = 1; steps <= Sounding.MaxSteps; steps++)
        {
            BurstHeader h = BurstHeader.SoundingBurst(1, 2, steps);
            h.Kind.Should().Be(BurstKind.Sounding);
            h.Format.Should().Be(StandardFormats.FirstContact);
            h.Destination.Should().Be(2);
            h.BurstNumber.Should().Be(steps);

            // A station that does not know type 3 holds the channel for the opening and the payload symbols the header
            // names, which must cover the tone even though there are no OFDM payload symbols.
            (h.PayloadSymbols * BurstRenderer.SymbolSamples).Should().BeGreaterThanOrEqualTo(Sounding.ToneSamples(steps));

            var bits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(h, bits);
            BurstHeaderCodec.TryRead(bits, out BurstHeader read).Should().BeTrue();
            read.Kind.Should().Be(BurstKind.Sounding);
            read.BurstNumber.Should().Be(steps);
        }
    }

    [Fact]
    public void A_Five_Step_Sounding_Is_The_Designs_First_Sounding()
    {
        var renderer = new BurstRenderer();
        var samples = new float[renderer.SoundingSamples(5)];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, 5), samples);
        renderer.SoundingSamples(5).Should().Be(Lead + Sounding.OpeningSamples + (5 * Sounding.StepSamples) + Sounding.MultiToneSamples);
        SoundingMeasurement m = SoundingMeasurement.Measure(samples, Lead, 5, 1.0);
        m.Steps.Should().Be(5);
        m.PeakDeviationKhz.Should().BeApproximately(1.0, 0.02);
        Sounding.LadderDbfs[4].Should().Be(-6.0, "five steps stop at -6 dBFS, as the design says");
    }

    [Fact]
    public void The_Multitone_Peak_Is_Under_The_First_Soundings_Highest_Step()
    {
        var renderer = new BurstRenderer();
        var samples = new float[renderer.SoundingSamples(5)];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, 5), samples);
        int start = Lead + Sounding.OpeningSamples + (5 * Sounding.StepSamples);
        double peak = 0;
        for (int i = start; i < start + Sounding.MultiToneSamples; i++)
        {
            peak = Math.Max(peak, Math.Abs(samples[i]));
        }

        (20.0 * Math.Log10(peak)).Should().BeLessThanOrEqualTo(Sounding.LadderDbfs[4] + 0.01);
    }

    private static int FirstShortStep(SoundingMeasurement m)
    {
        double offset = (m.StepLevelsDb[0] - Sounding.LadderDbfs[0] + m.StepLevelsDb[1] - Sounding.LadderDbfs[1]) / 2.0;
        for (int step = 1; step < m.Steps; step++)
        {
            if (m.StepLevelsDb[step] - (Sounding.LadderDbfs[step] + offset) < -1.0)
            {
                return step;
            }
        }

        return m.Steps;
    }

    /// <summary>The first ladder level whose fundamental is more than 1 dB short once a hard limiter at <paramref name="level"/> has clipped it.</summary>
    private static double ExpectedOnset(double level)
    {
        foreach (double dbfs in Sounding.LadderDbfs)
        {
            double amplitude = Sounding.DbToAmplitude(dbfs);
            if (20.0 * Math.Log10(ClippedFundamental(amplitude, level) / amplitude) < -1.0)
            {
                return dbfs;
            }
        }

        return double.NaN;
    }

    /// <summary>The fundamental of a sine of amplitude <paramref name="amplitude"/> after a hard clip at <paramref name="level"/>.</summary>
    private static double ClippedFundamental(double amplitude, double level)
    {
        if (amplitude <= level)
        {
            return amplitude;
        }

        double phi = Math.Asin(level / amplitude);
        return (4.0 / Math.PI) * ((amplitude * ((phi / 2.0) - (Math.Sin(2.0 * phi) / 4.0))) + (level * Math.Cos(phi)));
    }

    /// <summary>
    /// A sounding as a receiver hears it: the rendered waveform through the transmitter's input level and hard limiter
    /// (both in full-scale units), the radio's peak deviation at full scale and the receiver's own audio level per kHz,
    /// then the receiver's filter and noise.
    /// </summary>
    internal static float[] Receive(double peakDeviationKhz, double? limiter, double unitsPerKhz, int seed, double noiseRms, int steps = 7)
    {
        var renderer = new BurstRenderer();
        var audio = new float[renderer.SoundingSamples(steps)];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, steps), audio);
        double scale = peakDeviationKhz * unitsPerKhz;
        for (int i = 0; i < audio.Length; i++)
        {
            double v = audio[i];
            if (limiter is { } level)
            {
                v = Math.Clamp(v, -level, level);
            }

            audio[i] = (float)(v * scale);
        }

        if (noiseRms > 0)
        {
            new FmNoise(seed, noiseRms * unitsPerKhz).AddTo(audio.AsSpan());
        }

        return audio;
    }
}
