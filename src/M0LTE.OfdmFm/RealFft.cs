using System.Numerics;
using System.Runtime.InteropServices;

namespace M0LTE.OfdmFm;

/// <summary>
/// Radix-2 complex FFT, plus the two real-signal wrappers an OFDM chain needs: a spectrum with
/// Hermitian symmetry becomes a real waveform, and a real waveform becomes half a spectrum.
/// </summary>
/// <remarks>
/// <para>Self-contained on purpose. This is the one piece of DSP where a subtle convention mismatch
/// (scaling, bin ordering, which half is conjugated) produces a signal that looks plausible and
/// decodes to nothing, so it is worth having the whole thing in view rather than split across a
/// dependency's assumptions.</para>
/// <para>The two sizes the receive path uses (the 2048-point symbol transform and the block tracker's 1024-point
/// one) have their twiddles and bit reversal worked out once, by the same recurrence the general path uses, and their
/// butterflies are taken a vector of independent butterflies at a time: each lane does exactly the scalar loop's
/// arithmetic in the same order, so the results are bit for bit the same. Any other size takes the general path.</para>
/// </remarks>
internal static class RealFft
{
    private static readonly Tables? Fixed2048Forward = new(2048, inverse: false);
    private static readonly Tables? Fixed2048Inverse = new(2048, inverse: true);
    private static readonly Tables? Fixed1024Forward = new(1024, inverse: false);
    private static readonly Tables? Fixed1024Inverse = new(1024, inverse: true);

    /// <summary>Makes the fixed sizes' tables, so that a receiver's constructor can put their one allocation off the receive path.</summary>
    internal static void Prepare()
    {
        _ = Fixed1024Forward;
        _ = Fixed1024Inverse;
        _ = Fixed2048Forward;
        _ = Fixed2048Inverse;
    }

    /// <summary>In-place forward transform.</summary>
    public static void Forward(double[] re, double[] im) => Transform(re, im, inverse: false);

    /// <summary>In-place inverse transform, 1/N scaled.</summary>
    public static void Inverse(double[] re, double[] im) => Transform(re, im, inverse: true);

    /// <summary>
    /// Builds a real time-domain symbol from the positive-frequency bins, by mirroring them
    /// conjugate-symmetrically into the negative half. DC and Nyquist are left empty: neither can
    /// carry a phase, so neither is ever an OFDM subcarrier.
    /// </summary>
    public static double[] ToTimeDomain(double[] binRe, double[] binIm, int fftSize)
    {
        var re = new double[fftSize];
        var im = new double[fftSize];
        int half = fftSize / 2;
        for (int k = 1; k < half; k++)
        {
            re[k] = binRe[k];
            im[k] = binIm[k];
            re[fftSize - k] = binRe[k];
            im[fftSize - k] = -binIm[k];
        }

        Inverse(re, im);
        return re;
    }

    /// <summary>Transforms a real symbol and returns its positive-frequency bins.</summary>
    public static (double[] Re, double[] Im) ToBins(ReadOnlySpan<double> symbol, int fftSize)
    {
        var re = new double[fftSize];
        var im = new double[fftSize];
        symbol[..fftSize].CopyTo(re);
        Forward(re, im);
        return (re, im);
    }

    private static void Transform(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        Tables? tables = n == 2048
            ? (inverse ? Fixed2048Inverse : Fixed2048Forward)
            : n == 1024
                ? (inverse ? Fixed1024Inverse : Fixed1024Forward)
                : null;
        if (tables is null)
        {
            TransformGeneral(re, im, inverse);
            return;
        }

        int[] reverse = tables.Reverse;
        for (int i = 1; i < n; i++)
        {
            int j = reverse[i];
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        int lanes = Vector<double>.Count;
        if (lanes > 1 && n >= lanes)
        {
            Span<Vector<double>> vr = MemoryMarshal.Cast<double, Vector<double>>(re.AsSpan());
            Span<Vector<double>> vi = MemoryMarshal.Cast<double, Vector<double>>(im.AsSpan());
            Vector<double>[][] twRe = tables.VectorRe;
            Vector<double>[][] twIm = tables.VectorIm;
            for (int level = 0; level < tables.Levels; level++)
            {
                int len = 2 << level;
                int half = len >> 1;
                if (half >= lanes)
                {
                    Vector<double>[] wr = twRe[level];
                    Vector<double>[] wi = twIm[level];
                    int groups = half / lanes;
                    int span = len / lanes;
                    int hspan = half / lanes;
                    for (int i = 0; i < vr.Length; i += span)
                    {
                        int a = i;
                        int b = i + hspan;
                        for (int k = 0; k < groups; k++)
                        {
                            Vector<double> ar = vr[a + k];
                            Vector<double> ai = vi[a + k];
                            Vector<double> br = vr[b + k];
                            Vector<double> bi = vi[b + k];
                            Vector<double> xr = (br * wr[k]) - (bi * wi[k]);
                            Vector<double> xi = (br * wi[k]) + (bi * wr[k]);
                            vr[a + k] = ar + xr;
                            vi[a + k] = ai + xi;
                            vr[b + k] = ar - xr;
                            vi[b + k] = ai - xi;
                        }
                    }
                }
                else
                {
                    double[] cr = tables.Re[level];
                    double[] ci = tables.Im[level];
                    for (int i = 0; i < n; i += len)
                    {
                        for (int k = 0; k < half; k++)
                        {
                            int a = i + k;
                            int b = a + half;
                            double xr = (re[b] * cr[k]) - (im[b] * ci[k]);
                            double xi = (re[b] * ci[k]) + (im[b] * cr[k]);
                            re[b] = re[a] - xr;
                            im[b] = im[a] - xi;
                            re[a] += xr;
                            im[a] += xi;
                        }
                    }
                }
            }

            if (inverse)
            {
                var scale = new Vector<double>(n);
                for (int i = 0; i < vr.Length; i++)
                {
                    vr[i] /= scale;
                    vi[i] /= scale;
                }
            }

            return;
        }

        for (int level = 0; level < tables.Levels; level++)
        {
            int len = 2 << level;
            int half = len >> 1;
            double[] cr = tables.Re[level];
            double[] ci = tables.Im[level];
            for (int i = 0; i < n; i += len)
            {
                for (int k = 0; k < half; k++)
                {
                    int a = i + k;
                    int b = a + half;
                    double xr = (re[b] * cr[k]) - (im[b] * ci[k]);
                    double xi = (re[b] * ci[k]) + (im[b] * cr[k]);
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++)
            {
                re[i] /= n;
                im[i] /= n;
            }
        }
    }

    // The transform as it was for any other size: the twiddles by the recurrence, stage by stage.
    private static void TransformGeneral(double[] re, double[] im, bool inverse)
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

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = 2 * Math.PI / len * (inverse ? 1 : -1);
            double wRe = Math.Cos(angle);
            double wIm = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double curRe = 1;
                double curIm = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k;
                    int b = a + (len / 2);
                    double vRe = (re[b] * curRe) - (im[b] * curIm);
                    double vIm = (re[b] * curIm) + (im[b] * curRe);
                    re[b] = re[a] - vRe;
                    im[b] = im[a] - vIm;
                    re[a] += vRe;
                    im[a] += vIm;
                    double nextRe = (curRe * wRe) - (curIm * wIm);
                    curIm = (curRe * wIm) + (curIm * wRe);
                    curRe = nextRe;
                }
            }
        }

        if (!inverse)
        {
            return;
        }

        for (int i = 0; i < n; i++)
        {
            re[i] /= n;
            im[i] /= n;
        }
    }

    // The fixed sizes' bit reversal and twiddles, stage by stage: the same values the recurrence in TransformGeneral makes.
    private sealed class Tables
    {
        public readonly int[] Reverse;
        public readonly double[][] Re;
        public readonly double[][] Im;
        public readonly Vector<double>[][] VectorRe;
        public readonly Vector<double>[][] VectorIm;
        public readonly int Levels;

        public Tables(int n, bool inverse)
        {
            int bits = System.Numerics.BitOperations.Log2((uint)n);
            Reverse = new int[n];
            for (int i = 0; i < n; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++)
                {
                    r |= ((i >> b) & 1) << (bits - 1 - b);
                }

                Reverse[i] = r;
            }

            Levels = bits;
            Re = new double[Levels][];
            Im = new double[Levels][];
            VectorRe = new Vector<double>[Levels][];
            VectorIm = new Vector<double>[Levels][];
            int lanes = Vector<double>.Count;
            for (int level = 0; level < Levels; level++)
            {
                int len = 2 << level;
                int half = len >> 1;
                Re[level] = new double[half];
                Im[level] = new double[half];
                double angle = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wRe = Math.Cos(angle);
                double wIm = Math.Sin(angle);
                double curRe = 1;
                double curIm = 0;
                for (int k = 0; k < half; k++)
                {
                    Re[level][k] = curRe;
                    Im[level][k] = curIm;
                    double nextRe = (curRe * wRe) - (curIm * wIm);
                    curIm = (curRe * wIm) + (curIm * wRe);
                    curRe = nextRe;
                }

                if (lanes > 1 && half >= lanes && half % lanes == 0)
                {
                    VectorRe[level] = new Vector<double>[half / lanes];
                    VectorIm[level] = new Vector<double>[half / lanes];
                    for (int k = 0; k < half / lanes; k++)
                    {
                        VectorRe[level][k] = new Vector<double>(Re[level], k * lanes);
                        VectorIm[level][k] = new Vector<double>(Im[level], k * lanes);
                    }
                }
                else
                {
                    VectorRe[level] = [];
                    VectorIm[level] = [];
                }
            }
        }
    }
}
