using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The ladder's shortlist against the full double ladder on random clean and high-SNR inputs: every pick must be the double pick.
/// The inputs include carriers at the full constellation scale and noise variances down below the float's resolution, where the
/// float sums are not finite and every step must be shortlisted.
/// </summary>
public class LadderPickTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void The_Shortlist_Chooses_The_Full_Double_Step(int bits)
    {
        const int Carriers = BurstRenderer.Carriers;
        double scale = Constellation.For(bits).HalfDistance;
        int mi = (bits + 1) / 2;
        int mq = bits / 2;
        double niM1 = (1 << mi) - 1;
        double nqM1 = mq == 0 ? 0 : (1 << mq) - 1;

        var yRe = new double[Carriers];
        var yIm = new double[Carriers];
        var hInvRe = new double[Carriers];
        var hInvIm = new double[Carriers];
        var knownRe = new double[Carriers];
        var knownIm = new double[Carriers];
        var sigma2 = new double[Carriers];
        var steady = new int[Carriers];
        for (int c = 0; c < Carriers; c++)
        {
            steady[c] = c;
        }

        var miss = new float[PayloadReceiver.LadderStrideF];
        var wRe = new double[Carriers];
        var wIm = new double[Carriers];
        var random = new Random(1000 + bits);
        int mismatches = 0;
        int cases = 0;
        for (int trial = 0; trial < 3000; trial++)
        {
            double sigma = Math.Pow(10, -2 - (14 * random.NextDouble()));
            for (int c = 0; c < Carriers; c++)
            {
                double magnitude = 31 * scale * (0.05 + (0.95 * random.NextDouble()));
                double phase = 2 * Math.PI * random.NextDouble();
                yRe[c] = magnitude * Math.Cos(phase);
                yIm[c] = magnitude * Math.Sin(phase);
                double gain = 0.5 + random.NextDouble();
                double turn = 2 * Math.PI * random.NextDouble();
                hInvRe[c] = gain * Math.Cos(turn);
                hInvIm[c] = gain * Math.Sin(turn);
                knownRe[c] = 0;
                knownIm[c] = 0;
                sigma2[c] = sigma * (0.5 + random.NextDouble());
            }

            // A few cases put one carrier's variance below what a float can hold: the float sums are not finite and every step must be shortlisted.
            if (trial % 500 == 0)
            {
                sigma2[0] = 1e-40;
            }

            int full = PayloadReceiver.ChooseLadderStep(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, Carriers, isKnown: false, row: 0, scale, niM1, nqM1, mq != 0, miss, wRe, wIm, fullDouble: true);
            int found = PayloadReceiver.ChooseLadderStep(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, Carriers, isKnown: false, row: 0, scale, niM1, nqM1, mq != 0, miss, wRe, wIm, fullDouble: false);
            if (full != found)
            {
                mismatches++;
            }

            cases++;
        }

        cases.Should().Be(3000);
        mismatches.Should().Be(0);
    }
}
