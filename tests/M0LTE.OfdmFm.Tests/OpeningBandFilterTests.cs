using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The band-pass each opening's burst search listens through: its shape, and that it is what it says (linear phase, delay taken out).</summary>
public class OpeningBandFilterTests
{
    private const double Spacing = (double)BurstRenderer.SampleRate / BurstRenderer.FftSize;

    public static TheoryData<FormatOpening> Openings => [FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz];

    /// <summary>The filter's gain at a frequency, in dB, straight from the taps (the middle tap is time 0, so the sum is real).</summary>
    private static double GainDb(FormatOpening opening, double hz)
    {
        ReadOnlySpan<double> taps = OpeningBandFilter.Taps(opening);
        double w = 2 * Math.PI * hz / BurstRenderer.SampleRate;
        double re = 0;
        double im = 0;
        for (int i = 0; i < taps.Length; i++)
        {
            int n = i - OpeningBandFilter.HalfLength;
            re += taps[i] * Math.Cos(w * n);
            im -= taps[i] * Math.Sin(w * n);
        }

        return 10 * Math.Log10(Math.Max((re * re) + (im * im), 1e-30));
    }

    private static double FirstTone => BurstRenderer.FirstBin * Spacing;

    private static double LastTone(FormatOpening opening) => (BurstRenderer.FirstBin + HeaderReader.OpeningCarriers(opening) - 1) * Spacing;

    [Fact]
    public void The_Filter_Reaches_512_Samples_Either_Side()
    {
        OpeningBandFilter.HalfLength.Should().Be(512);
        OpeningBandFilter.Length.Should().Be(1025);
        foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
        {
            OpeningBandFilter.Taps(o).Length.Should().Be(1025);
        }
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void The_Taps_Are_Symmetric_About_The_Middle_One(FormatOpening opening)
    {
        // Symmetric taps are what makes the phase linear, so that taking 512 samples of delay out leaves a burst where it was.
        // The window's two halves are computed from different angles, so the two sides agree to rounding, not bit for bit.
        ReadOnlySpan<double> taps = OpeningBandFilter.Taps(opening);
        double worst = 0;
        double largest = 0;
        for (int i = 0; i < taps.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(taps[i] - taps[taps.Length - 1 - i]));
            largest = Math.Max(largest, Math.Abs(taps[i]));
        }

        largest.Should().Be(taps[OpeningBandFilter.HalfLength]);
        worst.Should().BeLessThan(1e-15);
        Hostile.Say($"band filter {opening}: taps differ from their mirror by at most {worst:E1} (middle tap {largest:F4})");
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void The_Passband_Is_Flat_Within_A_Tenth_Of_A_dB_Over_The_Openings_Tones(FormatOpening opening)
    {
        int tones = HeaderReader.OpeningCarriers(opening);
        double low = double.MaxValue;
        double high = double.MinValue;
        for (int c = 0; c < tones; c++)
        {
            double db = GainDb(opening, (BurstRenderer.FirstBin + c) * Spacing);
            low = Math.Min(low, db);
            high = Math.Max(high, db);
        }

        low.Should().BeGreaterThan(-0.1);
        high.Should().BeLessThan(0.1);
        Hostile.Say($"band filter {opening}: {tones} tones from {FirstTone:F0} to {LastTone(opening):F0} Hz, gain {low:F4} to {high:F4} dB");
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Mains_Hum_At_50_Hz_And_Everything_300_Hz_Beyond_The_Top_Tone_Is_40_dB_Down(FormatOpening opening)
    {
        double at50 = GainDb(opening, 50);
        at50.Should().BeLessThan(-40);

        // Everything from 0 to 50 Hz, and from 300 Hz over the top edge (half a tone's spacing beyond the last tone) to half the sample rate, every 5 Hz.
        double worstBelow = double.MinValue;
        for (double hz = 0; hz <= 50; hz += 5)
        {
            worstBelow = Math.Max(worstBelow, GainDb(opening, hz));
        }

        double top = LastTone(opening) + (Spacing / 2);
        double worstAbove = double.MinValue;
        for (double hz = top + 300; hz <= BurstRenderer.SampleRate / 2; hz += 5)
        {
            worstAbove = Math.Max(worstAbove, GainDb(opening, hz));
        }

        worstBelow.Should().BeLessThan(-40);
        worstAbove.Should().BeLessThan(-40);

        // Stated, not required: 60 Hz hum, sub-audible tones, and the half-way points the design names.
        double halfLow = GainDb(opening, FirstTone - (Spacing / 2) - OpeningBandFilter.EdgeHz);
        double halfHigh = GainDb(opening, top + OpeningBandFilter.EdgeHz);
        halfLow.Should().BeApproximately(-6.0, 0.5);
        halfHigh.Should().BeApproximately(-6.0, 0.5);
        Hostile.Say($"band filter {opening}: 50 Hz {at50:F1} dB, 60 Hz {GainDb(opening, 60):F1} dB, 67 Hz {GainDb(opening, 67):F1} dB, 100 Hz {GainDb(opening, 100):F1} dB, 123 Hz {GainDb(opening, 123):F1} dB; worst to 50 Hz {worstBelow:F1} dB; worst from {top + 300:F0} Hz up {worstAbove:F1} dB; at the half-way points {halfLow:F2} and {halfHigh:F2} dB");
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void The_Response_Is_The_Transform_Of_The_Taps_With_The_Delay_Taken_Out(FormatOpening opening)
    {
        // The taps laid around sample 0 of a transform (the middle tap at 0, the earlier half wrapped to the end) transform to real gains: those are the response.
        foreach (int size in new[] { 2048, 16384 })
        {
            ReadOnlySpan<double> taps = OpeningBandFilter.Taps(opening);
            var re = new double[size];
            var im = new double[size];
            for (int i = 0; i < taps.Length; i++)
            {
                int n = i - OpeningBandFilter.HalfLength;
                re[((n % size) + size) % size] += taps[i];
            }

            new ComplexFft(size).Forward(re, im);
            double[] response = OpeningBandFilter.Response(opening, size);
            response.Length.Should().Be(size);
            double worst = 0;
            double worstImaginary = 0;
            for (int k = 0; k < size; k++)
            {
                worst = Math.Max(worst, Math.Abs(response[k] - re[k]));
                worstImaginary = Math.Max(worstImaginary, Math.Abs(im[k]));
            }

            worst.Should().BeLessThan(1e-12, $"size {size}");
            worstImaginary.Should().BeLessThan(1e-12, $"size {size}");
        }
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Applying_It_Is_The_Plain_Weighted_Sum_Around_Each_Sample_With_Silence_Beyond_The_Ends(FormatOpening opening)
    {
        var rng = new Random(1);
        var x = new double[3000];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = rng.NextDouble() - 0.5;
        }

        double[] y = OpeningBandFilter.Apply(opening, x);
        y.Length.Should().Be(x.Length);
        ReadOnlySpan<double> taps = OpeningBandFilter.Taps(opening);
        double worst = 0;
        for (int n = 0; n < x.Length; n++)
        {
            double sum = 0;
            for (int i = 0; i < taps.Length; i++)
            {
                int at = n + i - OpeningBandFilter.HalfLength;
                if (at >= 0 && at < x.Length)
                {
                    sum += taps[i] * x[at];
                }
            }

            worst = Math.Max(worst, Math.Abs(sum - y[n]));
        }

        worst.Should().BeLessThan(1e-12);
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void A_Tone_Of_The_Opening_Comes_Through_Where_It_Was_And_As_It_Was(FormatOpening opening)
    {
        // No delay and no change of level: away from the ends, the filtered tone is the tone, sample for sample.
        double hz = (BurstRenderer.FirstBin + (HeaderReader.OpeningCarriers(opening) / 2)) * Spacing;
        var x = new double[8000];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = Math.Sin(2 * Math.PI * hz * i / BurstRenderer.SampleRate);
        }

        double[] y = OpeningBandFilter.Apply(opening, x);
        double worst = 0;
        for (int i = OpeningBandFilter.HalfLength; i < x.Length - OpeningBandFilter.HalfLength; i++)
        {
            worst = Math.Max(worst, Math.Abs(y[i] - x[i]));
        }

        // 0.1 dB is 1.2 percent; the ripple measured is far under it.
        worst.Should().BeLessThan(0.005);
        Hostile.Say($"band filter {opening}: a {hz:F0} Hz tone differs from itself after the filter by at most {worst:E1} of full scale");
    }
}
