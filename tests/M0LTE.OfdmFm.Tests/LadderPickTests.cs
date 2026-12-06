using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The ladder's shortlist against the full double ladder on constellation points with noise down to the variance floor, a true
/// delay halfway between two ladder steps, and deep-faded carriers whose float sums are not finite. Both the known and the
/// unknown symbol branches run. The old part-in-a-thousand margin is run on the same cases and must be wrong where the bound
/// is right, so that the test proves the bound and fails on the old margin.
/// </summary>
public class LadderPickTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void The_Bound_Shortlist_Chooses_The_Full_Double_Step(int bits)
    {
        const int Carriers = BurstRenderer.Carriers;
        double scale = Constellation.For(bits).HalfDistance;
        int mi = (bits + 1) / 2;
        int mq = bits / 2;
        double niM1 = (1 << mi) - 1;
        double nqM1 = mq == 0 ? 0 : (1 << mq) - 1;

        var yRe = new double[Carriers];
        var yIm = new double[Carriers];
        var knownRe = new double[Carriers];
        var knownIm = new double[Carriers];
        var hInvRe = new double[Carriers];
        var hInvIm = new double[Carriers];
        var sigma2 = new double[Carriers];
        var steady = new int[Carriers];
        for (int c = 0; c < Carriers; c++)
        {
            steady[c] = c;
            hInvRe[c] = 1;
        }

        var miss = new float[PayloadReceiver.LadderStrideF];
        var wRe = new double[Carriers];
        var wIm = new double[Carriers];
        var random = new Random(7000 + bits);
        int newWrong = 0;
        int oldWrong = 0;
        int cases = 0;
        for (int trial = 0; trial < 2000; trial++)
        {
            bool known = (trial & 1) == 0;

            // The true delay sits halfway between two of the ladder's quarter-microsecond steps.
            int between = 1 + random.Next(78);
            double tau = -10e-6 + ((between + 0.5) * 0.25e-6);

            // Every carrier is a constellation point, turned by the true delay, with complex Gaussian noise.
            double varianceScale = trial % 5 == 0 ? 1e-30 : Math.Pow(10, -2 - (12 * random.NextDouble()));
            for (int c = 0; c < Carriers; c++)
            {
                double levelI = ((2 * random.Next(1 << mi)) - niM1) * scale;
                double levelQ = mq == 0 ? 0 : ((2 * random.Next(1 << mq)) - nqM1) * scale;
                double angle = 2 * Math.PI * ((BurstRenderer.FirstBin + c) * BurstRenderer.SampleRate / (double)BurstRenderer.FftSize) * tau;
                double cs = Math.Cos(angle);
                double sn = Math.Sin(angle);
                double variance = varianceScale * (0.5 + random.NextDouble());
                double noiseRe = Gaussian(random) * Math.Sqrt(variance / 2);
                double noiseIm = Gaussian(random) * Math.Sqrt(variance / 2);
                yRe[c] = ((levelI * cs) - (levelQ * sn)) + noiseRe;
                yIm[c] = ((levelI * sn) + (levelQ * cs)) + noiseIm;
                knownRe[c] = levelI;
                knownIm[c] = levelQ;
                sigma2[c] = variance;
            }

            // A deep fade below the float's smallest subnormal: its float term is not finite while the double term is.
            if (trial % 37 == 0)
            {
                sigma2[0] = 1e-50;
            }

            // A carrier faded to nothing with a variance below the float's smallest subnormal makes every float step 0/0,
            // while every double term is a finite zero: the old margin has no candidate at all.
            if (trial % 11 == 0)
            {
                yRe[2] = 0;
                yIm[2] = 0;
                knownRe[2] = 0;
                knownIm[2] = 0;
                sigma2[2] = 1e-50;
            }

            // A carrier beyond the float's range, for the other kind of non-finite float sum.
            if (trial % 41 == 0)
            {
                yRe[1] = 1e30;
            }

            int full = PayloadReceiver.ChooseLadderStep(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, Carriers, known, row: 0, scale, niM1, nqM1, mq != 0, miss, wRe, wIm, fullDouble: true);
            int found = PayloadReceiver.ChooseLadderStep(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, Carriers, known, row: 0, scale, niM1, nqM1, mq != 0, miss, wRe, wIm, fullDouble: false);
            int old = PayloadReceiver.ChooseLadderStepOldMargin(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, Carriers, known, row: 0, scale, niM1, nqM1, mq != 0, miss, wRe, wIm);
            if (found != full)
            {
                newWrong++;
            }

            if (old != full)
            {
                oldWrong++;
            }

            cases++;
        }

        newWrong.Should().Be(0, $"the bound must choose the double step in all {cases} cases");
        oldWrong.Should().BeGreaterThan(0, "the old part-in-a-thousand margin must be wrong on these cases, so the test proves the difference");
        Console.WriteLine($"format {bits}: {cases} cases; new bound wrong {newWrong}, old margin wrong {oldWrong}");
    }

    private static double Gaussian(Random random)
    {
        double u1 = 1.0 - random.NextDouble();
        double u2 = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
