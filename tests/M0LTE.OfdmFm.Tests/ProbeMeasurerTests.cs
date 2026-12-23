using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The probe's measurement (M0LTE.OfdmFm#158, part 2), on its own: its footing, clock offsets, the window slack, tones not sent, and noise alone.</summary>
public class ProbeMeasurerTests
{
    private static readonly ProbeChannel Flat = new("flat", receiverLowPass: true);

    private static (double[] Quality, double[] Bound, ProbeMeasurer Measurer) Measure(ProbeChannel channel, int symbols, int tones, double ppm, double level, int seed, int startError = 0)
    {
        (float[] clean, int _, int start) = channel.Clean(null, symbols, tones, ppm);
        float[] heard = channel.Heard(clean, level, seed);
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        m.Measure(heard, start + startError, symbols, q, b).Should().BeTrue();
        return (q, b, m);
    }

    // The mean over a range of tones of the measured quality against the truth, dB, and how many of them were detected.
    private static (double MeanDb, int Detected) Against(double[] q, double[] truth, int from, int to)
    {
        double sum = 0;
        int n = 0;
        for (int c = from; c < to; c++)
        {
            if (q[c] > 0)
            {
                sum += ProbeChannel.Db(q[c]) - ProbeChannel.Db(truth[c]);
                n++;
            }
        }

        return (n == 0 ? double.NaN : sum / n, n);
    }

    [Fact]
    public void The_Level_Is_The_Signal_To_Noise_Ratio_At_1_kHz_For_A_Full_Band_Burst_At_Full_Drive()
    {
        // The truth the measurements are judged by, against the definition of the level: tone 34 is 1008 Hz.
        foreach (bool lowPass in new[] { true, false })
        {
            double[] truth = new ProbeChannel("flat", lowPass).Truth(10.0);
            ProbeChannel.Db(truth[34]).Should().BeApproximately(10.0, 0.6);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void A_Clean_Probe_Reads_The_True_Quality_On_The_Common_Footing(int symbols)
    {
        double[] truth = Flat.Truth(20.0);
        double worst = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, _, _) = Measure(Flat, symbols, 333, 0, 20.0, seed);
            (double mean, int detected) = Against(q, truth, 0, 333);
            // Two symbols give one difference a tone to judge the noise by, and now and then a tone's neighbourhood reads noisy enough to miss it.
            detected.Should().BeGreaterThanOrEqualTo(symbols == 2 ? 330 : 333);
            worst = Math.Max(worst, Math.Abs(mean));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {symbols} symbols, flat, level 20: mean error over the band, worst of seeds 1 to 8, {worst:F2} dB"));
        worst.Should().BeLessThan(symbols == 2 ? 1.0 : 0.6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(950)]
    [InlineData(-100)]
    public void A_Clock_Offset_Is_Followed_And_Costs_The_Top_Tones_Nothing(double ppm)
    {
        // A strong signal, so that any smearing of the top tones would show: at 30 dB with no correction, six symbols 950 ppm apart would all but cancel at 8 kHz.
        double[] truth = Flat.Truth(30.0);
        for (int seed = 1; seed <= 3; seed++)
        {
            (double[] q, _, ProbeMeasurer m) = Measure(Flat, 6, 333, ppm, 30.0, seed);
            (double top, int detected) = Against(q, truth, 247, 333);
            detected.Should().Be(86);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {ppm} ppm seed {seed}: 6 to 8 kHz reads {top:F2} dB against the truth; delay a symbol {(m.Delays[5] - m.Delays[0]) / 5 * 1e6:F2} millionths of a second"));
            top.Should().BeInRange(-1.0, 1.0);

            // The symbols arrive earlier by the offset times a symbol's length each.
            double want = -ppm * 1e-6 * BurstRenderer.SymbolSamples / 48000.0;
            ((m.Delays[5] - m.Delays[0]) / 5).Should().BeApproximately(want, 1.0e-6);
        }
    }

    [Theory]
    [InlineData(-12)]
    [InlineData(-6)]
    [InlineData(6)]
    [InlineData(12)]
    public void A_Start_Wrong_By_Less_Than_The_Slack_Costs_Nothing(int error)
    {
        double[] truth = Flat.Truth(30.0);
        (double[] right, _, _) = Measure(Flat, 4, 333, 50, 30.0, 1);
        (double[] wrong, _, _) = Measure(Flat, 4, 333, 50, 30.0, 1, error);
        (double a, int _) = Against(right, truth, 0, 333);
        (double b, int detected) = Against(wrong, truth, 0, 333);
        detected.Should().Be(333);
        b.Should().BeApproximately(a, 0.3);
    }

    [Fact]
    public void A_Start_Late_By_More_Than_The_Slack_Is_What_Costs()
    {
        // Why the windows are taken early: 40 samples late takes 24 samples of the next symbol into each window, and a strong signal's quality falls; 40 early is still inside the prefix.
        double[] truth = Flat.Truth(40.0);
        (double[] late, _, _) = Measure(Flat, 4, 333, 0, 40.0, 1, 40);
        (double[] early, _, _) = Measure(Flat, 4, 333, 0, 40.0, 1, -40);
        (double l, int _) = Against(late, truth, 0, 333);
        (double e, int _) = Against(early, truth, 0, 333);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE level 40: 40 samples late reads {l:F1} dB against the truth, 40 early {e:F1} dB"));
        l.Should().BeLessThan(-6.0);
        e.Should().BeGreaterThan(-1.0);
    }

    [Fact]
    public void Tones_A_Capped_Sender_Does_Not_Send_Are_Not_Detected()
    {
        int sentDetected = 0;
        int unsentDetected = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, double[] bound, _) = Measure(Flat, 4, 120, 50, 20.0, seed);
            for (int c = 0; c < 333; c++)
            {
                bound[c].Should().BeGreaterThan(0);

                // The smoothing spreads the edge by its half width either side.
                if (c < 120 - ProbeMeasurer.SmoothHalf && q[c] > 0)
                {
                    sentDetected++;
                }
                else if (c >= 120 + ProbeMeasurer.SmoothHalf + 1 && q[c] > 0)
                {
                    unsentDetected++;
                }
            }
        }

        Hostile.Say($"PROBE-MEASURE 120 tones sent, level 20, seeds 1 to 8: {sentDetected} of {8 * 115} sent tones detected, {unsentDetected} of {8 * 207} unsent tones detected");
        sentDetected.Should().Be(8 * 115);
        unsentDetected.Should().BeLessThan(8 * 207 / 20);
    }

    [Fact]
    public void Noise_Alone_Is_Almost_Never_Detected()
    {
        int detected = 0;
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        for (int seed = 1; seed <= 8; seed++)
        {
            var s = new float[(6 * BurstRenderer.SymbolSamples) + 9600];
            float[] heard = Flat.Heard(s, 0.0, seed);
            m.Measure(heard, 4800, 4, q, b).Should().BeTrue();
            detected += q.Count(v => v > 0);
        }

        Hostile.Say($"PROBE-MEASURE noise alone, seeds 1 to 8: {detected} of {8 * 333} tones detected");
        detected.Should().BeLessThan(8 * 333 / 20);
    }

    [Fact]
    public void Empty_Upper_Tones_Do_Not_Steer_The_Delay_And_Cost_The_Low_Tones()
    {
        // A sloping path at a middling level: the probe reaches the receiver on the low tones only, which hardly turn with delay, and two hundred tones above them are noise.
        // A delay search that gave every tone the same say put the symbols tens of millionths of a second apart here and read the low tones up to 4 dB low.
        var slope = new ProbeChannel("slope", receiverLowPass: true);
        double[] truth = slope.Truth(8.0);
        double worst = 0;
        double widest = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, _, ProbeMeasurer m) = Measure(slope, 6, 333, 50, 8.0, seed);
            (double low, int detected) = Against(q, truth, 0, 34);
            detected.Should().Be(34);
            worst = Math.Max(worst, Math.Abs(low));
            widest = Math.Max(widest, Math.Abs(m.Delays[5] - m.Delays[0]));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE slope, level 8, 6 symbols: 0.2 to 1 kHz reads within {worst:F2} dB of the truth on seeds 1 to 8; first to last symbol at most {widest * 1e6:F1} millionths of a second apart"));
        worst.Should().BeLessThan(0.7);
        widest.Should().BeLessThan(25e-6);
    }

    [Fact]
    public void A_Capture_That_Does_Not_Hold_The_Probe_Is_Refused()
    {
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        var s = new float[(4 * BurstRenderer.SymbolSamples) + 100];
        m.Measure(s, 101, 4, q, b).Should().BeFalse();
        m.Measure(s, 8, 4, q, b).Should().BeFalse();
        m.Measure(s, 100, 4, q, b).Should().BeTrue();
        ((Action)(() => m.Measure(s, 100, 1, q, b))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => m.Measure(s, 100, 7, q, b))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => m.Measure(s, 100, 4, new double[10], b))).Should().Throw<ArgumentException>();
    }
}
