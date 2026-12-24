using System.Numerics;
using System.Runtime.InteropServices;

namespace M0LTE.OfdmFm;

/// <summary>
/// A fixed-size radix-2 complex transform with its tables built once, for the streaming detector, which runs one size for ever.
/// Twiddles come straight from <see cref="Math.Cos(double)"/> and <see cref="Math.Sin(double)"/>, not from a recurrence, so the
/// rounding does not grow with the size. Allocates only in the constructor.
/// </summary>
/// <remarks>
/// The butterflies are worked several at a time where the processor can. Each is the same three operations in the same order either way, so the results are the same to the last bit whatever the width. The transform is
/// most of what a listening station costs.
/// </remarks>
internal sealed class ComplexFft
{
    private readonly int _n;

    // The pairs of places the bit reversal swaps, one after the other.
    private readonly int[] _swaps;

    // The twiddles of every stage after the first, a stage after a stage: the stage whose butterflies span 2h samples has its h at h - 2.
    private readonly double[] _wRe;
    private readonly double[] _wIm;

    public ComplexFft(int size)
    {
        if (size < 4 || (size & (size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "a power of two of at least 4");
        }

        _n = size;
        int bits = BitOperations.Log2((uint)size);
        var swaps = new List<int>(size);
        for (int i = 0; i < size; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
            {
                r |= ((i >> b) & 1) << (bits - 1 - b);
            }

            if (i < r)
            {
                swaps.Add(i);
                swaps.Add(r);
            }
        }

        _swaps = [.. swaps];
        _wRe = new double[size - 2];
        _wIm = new double[size - 2];
        for (int half = 2; half < size; half <<= 1)
        {
            for (int k = 0; k < half; k++)
            {
                double a = 2 * Math.PI * (k * (size / (2 * half))) / size;
                _wRe[half - 2 + k] = Math.Cos(a);
                _wIm[half - 2 + k] = -Math.Sin(a);
            }
        }
    }

    public int Size => _n;

    /// <summary>In-place forward transform (no scaling).</summary>
    public void Forward(double[] re, double[] im)
    {
        int n = _n;
        ArgumentOutOfRangeException.ThrowIfLessThan(re.Length, n);
        ArgumentOutOfRangeException.ThrowIfLessThan(im.Length, n);
        int[] swaps = _swaps;
        for (int s = 0; s + 1 < swaps.Length; s += 2)
        {
            int i = swaps[s];
            int j = swaps[s + 1];
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        for (int i = 0; i < n; i += 2)
        {
            double tr = re[i + 1];
            double ti = im[i + 1];
            re[i + 1] = re[i] - tr;
            im[i + 1] = im[i] - ti;
            re[i] += tr;
            im[i] += ti;
        }

        int width = Vector<double>.Count;
        for (int half = 2; half < n; half <<= 1)
        {
            ReadOnlySpan<double> wRe = _wRe.AsSpan(half - 2, half);
            ReadOnlySpan<double> wIm = _wIm.AsSpan(half - 2, half);
            for (int i = 0; i < n; i += 2 * half)
            {
                Span<double> aRe = re.AsSpan(i, half);
                Span<double> aIm = im.AsSpan(i, half);
                Span<double> bRe = re.AsSpan(i + half, half);
                Span<double> bIm = im.AsSpan(i + half, half);
                if (half >= width)
                {
                    // Every stage from here on is a whole number of vectors: both are powers of two.
                    Butterflies(MemoryMarshal.Cast<double, Vector<double>>(aRe), MemoryMarshal.Cast<double, Vector<double>>(aIm), MemoryMarshal.Cast<double, Vector<double>>(bRe),
                        MemoryMarshal.Cast<double, Vector<double>>(bIm), MemoryMarshal.Cast<double, Vector<double>>(wRe), MemoryMarshal.Cast<double, Vector<double>>(wIm));
                    continue;
                }

                for (int k = 0; k < half; k++)
                {
                    double vr = (bRe[k] * wRe[k]) - (bIm[k] * wIm[k]);
                    double vi = (bRe[k] * wIm[k]) + (bIm[k] * wRe[k]);
                    bRe[k] = aRe[k] - vr;
                    bIm[k] = aIm[k] - vi;
                    aRe[k] += vr;
                    aIm[k] += vi;
                }
            }
        }
    }

    private static void Butterflies(Span<Vector<double>> aRe, Span<Vector<double>> aIm, Span<Vector<double>> bRe, Span<Vector<double>> bIm, ReadOnlySpan<Vector<double>> wRe, ReadOnlySpan<Vector<double>> wIm)
    {
        aIm = aIm[..aRe.Length];
        bRe = bRe[..aRe.Length];
        bIm = bIm[..aRe.Length];
        wRe = wRe[..aRe.Length];
        wIm = wIm[..aRe.Length];
        for (int k = 0; k < aRe.Length; k++)
        {
            Vector<double> br = bRe[k];
            Vector<double> bi = bIm[k];
            Vector<double> wr = wRe[k];
            Vector<double> wi = wIm[k];
            Vector<double> vr = (br * wr) - (bi * wi);
            Vector<double> vi = (br * wi) + (bi * wr);
            Vector<double> ar = aRe[k];
            Vector<double> ai = aIm[k];
            bRe[k] = ar - vr;
            bIm[k] = ai - vi;
            aRe[k] = ar + vr;
            aIm[k] = ai + vi;
        }
    }

    /// <summary>
    /// In-place inverse transform, without the 1/N scale: the forward transform with the two parts swapped, which gives the
    /// inverse times N.
    /// </summary>
    public void InverseUnscaled(double[] re, double[] im) => Forward(im, re);
}
