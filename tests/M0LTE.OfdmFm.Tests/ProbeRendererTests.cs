using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The probe's rendering (M0LTE.OfdmFm#158, part 2): its fixed level, its prefix, and that nothing clips.</summary>
public class ProbeRendererTests
{
    private const int Sym = BurstRenderer.SymbolSamples;

    [Fact]
    public void A_Full_Band_Probe_Has_The_Level_Of_A_Full_Band_Symbol_At_Full_Drive()
    {
        var samples = new float[ProbeRenderer.Samples(6)];
        ProbeRenderer.Render(6, 333, samples).Should().Be(6 * Sym);
        ProbeRenderer.LevelDb.Should().Be(0.0);
        double want = BurstRenderer.RmsFull;
        for (int s = 0; s < 6; s++)
        {
            Rms(samples.AsSpan((s * Sym) + 64, 2048)).Should().BeApproximately(want, want * 1e-6);
        }
    }

    [Fact]
    public void Each_Tone_Has_The_Same_Power_At_Every_Width()
    {
        double full = ToneSize(333, 0, 100);
        full.Should().BeApproximately(ProbeRenderer.ToneSize, ProbeRenderer.ToneSize * 1e-5);
        foreach (int width in ProbeKit.Widths)
        {
            for (int s = 0; s < 6; s += 5)
            {
                ToneSize(width, s, 0).Should().BeApproximately(full, full * 1e-5);
                ToneSize(width, s, width - 1).Should().BeApproximately(full, full * 1e-5);
                if (width < 333)
                {
                    ToneSize(width, s, width).Should().BeLessThan(full * 1e-5);
                }
            }

            var samples = new float[ProbeRenderer.Samples(2)];
            ProbeRenderer.Render(2, width, samples);
            double rmsDb = 20 * Math.Log10(Rms(samples.AsSpan(64, 2048)) / BurstRenderer.RmsFull);
            rmsDb.Should().BeApproximately(ProbeRenderer.TotalDriveDb(width), 1e-4);
        }
    }

    [Fact]
    public void A_Full_Band_Payload_At_Its_Drive_Has_The_Level_The_Footing_Assumes()
    {
        // The footing the receiver's arithmetic assumes: a full-band data burst's payload symbols sit at the format's drive over full drive, the probe at full drive.
        // Format 31 is the full band at full drive (0 dB), which the peak limit hardly touches; a format driven 6 dB over is clipped and sits about 0.3 dB under its nominal level.
        int format = 31;
        FormatSpec spec = StandardFormats.Describe(format);
        spec.Carriers.Should().Be(333);
        spec.DriveDb.Should().Be(0.0);
        TestBurst burst = SuddenBench.Burst(format, 2, 900_001, 8, 16);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        double sum = 0;
        int n = burst.Header.PayloadSymbols;
        for (int s = 0; s < n; s++)
        {
            sum += Math.Pow(Rms(burst.Audio.AsSpan(burst.Lead + ((known + s) * Sym) + 64, 2048)), 2);
        }

        double payloadDb = (10 * Math.Log10(sum / n)) - (20 * Math.Log10(BurstRenderer.RmsFull));
        payloadDb.Should().BeApproximately(spec.DriveDb, 0.3);
    }

    [Fact]
    public void Each_Symbol_Starts_With_Its_Own_Last_64_Samples()
    {
        var samples = new float[ProbeRenderer.Samples(6)];
        foreach (int width in new[] { 333, 120, 34 })
        {
            ProbeRenderer.Render(6, width, samples);
            for (int s = 0; s < 6; s++)
            {
                for (int i = 0; i < 64; i++)
                {
                    samples[(s * Sym) + i].Should().Be(samples[(s * Sym) + 2048 + i]);
                }
            }
        }
    }

    [Fact]
    public void Nothing_Reaches_The_Peak_Limit_At_Any_Width_Or_Length()
    {
        foreach (int width in ProbeKit.Widths.Concat([1, 2, 22, 300]))
        {
            foreach (int symbols in new[] { 1, 2, 4, 6 })
            {
                var samples = new float[ProbeRenderer.Samples(symbols)];
                ProbeRenderer.Render(symbols, width, samples);
                double peak = 0;
                foreach (float v in samples)
                {
                    peak = Math.Max(peak, Math.Abs(v));
                }

                peak.Should().BeLessThan(BurstRenderer.PeakLimit);
            }
        }
    }

    [Fact]
    public void Bad_Arguments_Are_Refused()
    {
        var samples = new float[ProbeRenderer.Samples(6)];
        ((Action)(() => ProbeRenderer.Render(0, 333, samples))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => ProbeRenderer.Render(7, 333, samples))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => ProbeRenderer.Render(2, 0, samples))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => ProbeRenderer.Render(2, 334, samples))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => ProbeRenderer.Render(6, 333, new float[10]))).Should().Throw<ArgumentException>();
    }

    private static double Rms(ReadOnlySpan<float> x)
    {
        double e = 0;
        foreach (float v in x)
        {
            e += (double)v * v;
        }

        return Math.Sqrt(e / x.Length);
    }

    // The size of one tone's bin in the transform of a rendered symbol.
    private static double ToneSize(int width, int symbol, int tone)
    {
        var samples = new float[ProbeRenderer.Samples(6)];
        ProbeRenderer.Render(6, width, samples);
        var re = new double[2048];
        var im = new double[2048];
        for (int i = 0; i < 2048; i++)
        {
            re[i] = samples[(symbol * Sym) + 64 + i];
        }

        RealFft.Forward(re, im);
        int k = BurstRenderer.FirstBin + tone;
        return Math.Sqrt((re[k] * re[k]) + (im[k] * im[k]));
    }
}
