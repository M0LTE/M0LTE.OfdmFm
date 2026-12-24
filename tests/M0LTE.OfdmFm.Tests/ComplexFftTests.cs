using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The streaming detector's transform: the same bits as the plain radix-2 loop, however many values the processor works at a time.</summary>
public class ComplexFftTests
{
    [Fact]
    public void Every_Size_Gives_The_Plain_Radix_2_Transform_To_The_Last_Bit()
    {
        var rng = new Random(24);
        for (int n = 4; n <= StreamingBurstDetector.TransformSize; n *= 2)
        {
            double[] re = [.. Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5)];
            double[] im = [.. Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5)];
            double[] plainRe = [.. re];
            double[] plainIm = [.. im];
            Plain(plainRe, plainIm);
            new ComplexFft(n).Forward(re, im);
            for (int k = 0; k < n; k++)
            {
                if (BitConverter.DoubleToInt64Bits(re[k]) != BitConverter.DoubleToInt64Bits(plainRe[k]) || BitConverter.DoubleToInt64Bits(im[k]) != BitConverter.DoubleToInt64Bits(plainIm[k]))
                {
                    Assert.Fail($"size {n}, bin {k}: {re[k]:R}, {im[k]:R} is not {plainRe[k]:R}, {plainIm[k]:R}");
                }
            }
        }
    }

    [Fact]
    public void The_Inverse_Gives_The_Input_Back_Times_The_Size()
    {
        const int n = 256;
        var rng = new Random(25);
        double[] re = [.. Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5)];
        double[] im = [.. Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5)];
        double[] a = [.. re];
        double[] b = [.. im];
        var fft = new ComplexFft(n);
        fft.Forward(a, b);
        fft.InverseUnscaled(a, b);
        for (int i = 0; i < n; i++)
        {
            (a[i] / n).Should().BeApproximately(re[i], 1e-14);
            (b[i] / n).Should().BeApproximately(im[i], 1e-14);
        }
    }

    private static void Plain(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int half = 1; half < n; half *= 2)
        {
            for (int i = 0; i < n; i += 2 * half)
            {
                for (int k = 0; k < half; k++)
                {
                    double w = 2 * Math.PI * (k * (n / (2 * half))) / n;
                    double wr = half == 1 ? 1 : Math.Cos(w);
                    double wi = half == 1 ? 0 : -Math.Sin(w);
                    int a = i + k;
                    int b = a + half;
                    double vr = (re[b] * wr) - (im[b] * wi);
                    double vi = (re[b] * wi) + (im[b] * wr);
                    re[b] = re[a] - vr;
                    im[b] = im[a] - vi;
                    re[a] += vr;
                    im[a] += vi;
                }
            }
        }
    }
}
