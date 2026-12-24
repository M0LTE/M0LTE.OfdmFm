using System.Numerics;
using System.Runtime.CompilerServices;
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
        int half = 2;
        for (; half < width && half < n; half <<= 1)
        {
            ReadOnlySpan<double> wRe = _wRe.AsSpan(half - 2, half);
            ReadOnlySpan<double> wIm = _wIm.AsSpan(half - 2, half);
            for (int i = 0; i < n; i += 2 * half)
            {
                for (int k = 0; k < half; k++)
                {
                    int a = i + k;
                    int b = a + half;
                    double vr = (re[b] * wRe[k]) - (im[b] * wIm[k]);
                    double vi = (re[b] * wIm[k]) + (im[b] * wRe[k]);
                    re[b] = re[a] - vr;
                    im[b] = im[a] - vi;
                    re[a] += vr;
                    im[a] += vi;
                }
            }
        }

        // Every stage from here on is a whole number of vectors: both are powers of two.
        Span<Vector<double>> r = MemoryMarshal.Cast<double, Vector<double>>(re.AsSpan(0, n));
        Span<Vector<double>> m = MemoryMarshal.Cast<double, Vector<double>>(im.AsSpan(0, n));
        if (half < n && (BitOperations.Log2((uint)(n / half)) & 1) == 1)
        {
            OneStage(r, m, half / width, Twiddles(_wRe, half), Twiddles(_wIm, half));
            half <<= 1;
        }

        for (; half < n; half <<= 2)
        {
            TwoStages(r, m, half / width, Twiddles(_wRe, half), Twiddles(_wIm, half), Twiddles(_wRe, 2 * half), Twiddles(_wIm, 2 * half));
        }
    }

    private static ReadOnlySpan<Vector<double>> Twiddles(double[] table, int half) => MemoryMarshal.Cast<double, Vector<double>>(table.AsSpan(half - 2, half));

    private static void OneStage(Span<Vector<double>> re, Span<Vector<double>> im, int half, ReadOnlySpan<Vector<double>> wRe, ReadOnlySpan<Vector<double>> wIm)
    {
        for (int i = 0; i < re.Length; i += 2 * half)
        {
            Span<Vector<double>> ar = re.Slice(i, half), ai = im.Slice(i, half), br = re.Slice(i + half, half), bi = im.Slice(i + half, half);
            for (int k = 0; k < ar.Length; k++)
            {
                (Vector<double> vr, Vector<double> vi) = Turned(br[k], bi[k], wRe[k], wIm[k]);
                br[k] = ar[k] - vr;
                bi[k] = ai[k] - vi;
                ar[k] += vr;
                ai[k] += vi;
            }
        }
    }

    /// <summary>Two stages in one pass over the data, which is most of what they cost: the butterflies of the first over a and b and over c and d, then those of the second over a and c and over b and d.</summary>
    private static void TwoStages(Span<Vector<double>> re, Span<Vector<double>> im, int half, ReadOnlySpan<Vector<double>> w1Re, ReadOnlySpan<Vector<double>> w1Im, ReadOnlySpan<Vector<double>> w2Re, ReadOnlySpan<Vector<double>> w2Im)
    {
        w1Re = w1Re[..half];
        w1Im = w1Im[..half];
        ReadOnlySpan<Vector<double>> w2ReLow = w2Re[..half], w2ImLow = w2Im[..half], w2ReHigh = w2Re.Slice(half, half), w2ImHigh = w2Im.Slice(half, half);
        for (int i = 0; i < re.Length; i += 4 * half)
        {
            Span<Vector<double>> ar = re.Slice(i, half), ai = im.Slice(i, half), br = re.Slice(i + half, half), bi = im.Slice(i + half, half);
            Span<Vector<double>> cr = re.Slice(i + (2 * half), half), ci = im.Slice(i + (2 * half), half), dr = re.Slice(i + (3 * half), half), di = im.Slice(i + (3 * half), half);
            for (int k = 0; k < w1Re.Length; k++)
            {
                (Vector<double> vr, Vector<double> vi) = Turned(br[k], bi[k], w1Re[k], w1Im[k]);
                (Vector<double> ur, Vector<double> ui) = Turned(dr[k], di[k], w1Re[k], w1Im[k]);
                Vector<double> a1r = ar[k] + vr, a1i = ai[k] + vi, b1r = ar[k] - vr, b1i = ai[k] - vi;
                Vector<double> c1r = cr[k] + ur, c1i = ci[k] + ui, d1r = cr[k] - ur, d1i = ci[k] - ui;

                (vr, vi) = Turned(c1r, c1i, w2ReLow[k], w2ImLow[k]);
                (ur, ui) = Turned(d1r, d1i, w2ReHigh[k], w2ImHigh[k]);
                ar[k] = a1r + vr;
                ai[k] = a1i + vi;
                cr[k] = a1r - vr;
                ci[k] = a1i - vi;
                br[k] = b1r + ur;
                bi[k] = b1i + ui;
                dr[k] = b1r - ur;
                di[k] = b1i - ui;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector<double> Re, Vector<double> Im) Turned(Vector<double> re, Vector<double> im, Vector<double> wRe, Vector<double> wIm) => ((re * wRe) - (im * wIm), (re * wIm) + (im * wRe));

    /// <summary>
    /// In-place inverse transform, without the 1/N scale: the forward transform with the two parts swapped, which gives the
    /// inverse times N.
    /// </summary>
    public void InverseUnscaled(double[] re, double[] im) => Forward(im, re);
}
