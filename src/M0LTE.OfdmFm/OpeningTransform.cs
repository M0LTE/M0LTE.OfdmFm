namespace M0LTE.OfdmFm;

/// <summary>
/// The prototype's <c>first_two</c>: the carriers of a burst's symbols, taken from the capture one symbol at a time, each
/// as the 2048-point forward transform of the symbol after its 64-sample prefix, bins 9 to 341 (333 carriers). Used for
/// the opening's training and header symbols; the payload receiver takes its symbols the same way. Owns its buffers.
/// </summary>
internal sealed class OpeningTransform
{
    private readonly double[] _re = new double[BurstRenderer.FftSize];
    private readonly double[] _im = new double[BurstRenderer.FftSize];
    private readonly double[] _outRe;
    private readonly double[] _outIm;
    private readonly SymbolTransformJob _job = new();
    private int _symbols;

    /// <summary>Makes a transform with room for <paramref name="maxSymbols"/> symbols.</summary>
    public OpeningTransform(int maxSymbols)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSymbols, 1);
        _outRe = new double[maxSymbols * BurstRenderer.Carriers];
        _outIm = new double[maxSymbols * BurstRenderer.Carriers];
    }

    /// <summary>Symbols the last <see cref="Transform"/> took.</summary>
    public int Symbols => _symbols;

    /// <summary>Real parts of the last symbols' carriers, symbol by symbol, 333 each.</summary>
    public ReadOnlySpan<double> Real => _outRe.AsSpan(0, _symbols * BurstRenderer.Carriers);

    /// <summary>Imaginary parts, as <see cref="Real"/>.</summary>
    public ReadOnlySpan<double> Imaginary => _outIm.AsSpan(0, _symbols * BurstRenderer.Carriers);

    /// <summary>
    /// Takes <paramref name="symbols"/> symbols whose first sample (the prefix's) is <paramref name="start"/>. The capture
    /// must hold all of them.
    /// </summary>
    public void Transform(ReadOnlySpan<float> capture, int start, int symbols)
    {
        Check(capture, start, symbols);
        for (int k = 0; k < symbols; k++)
        {
            TransformOne(capture, start + (k * BurstRenderer.SymbolSamples), k);
        }

        _symbols = symbols;
    }

    /// <summary>Prepares the output for <paramref name="symbols"/> symbol rows, to be filled one at a time with <see cref="TransformSymbol"/>.</summary>
    internal void BeginSymbols(int symbols)
    {
        if (symbols < 1 || symbols * BurstRenderer.Carriers > _outRe.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(symbols));
        }

        _symbols = symbols;
    }

    /// <summary>Transforms one symbol into its row <paramref name="index"/>: the 2112 samples starting with its cyclic prefix, at <paramref name="start"/> in <paramref name="capture"/>.</summary>
    internal void TransformSymbol(ReadOnlySpan<float> capture, int start, int index)
    {
        if (index < 0 || index >= _symbols)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        if (start < 0 || capture.Length - start < BurstRenderer.SymbolSamples)
        {
            throw new ArgumentException("The capture does not hold the symbol.", nameof(capture));
        }

        TransformOne(capture, start, index);
    }

    private void TransformOne(ReadOnlySpan<float> capture, int start, int index)
    {
        ReadOnlySpan<float> body = capture.Slice(start + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize);
        for (int j = 0; j < BurstRenderer.FftSize; j++)
        {
            _re[j] = body[j];
            _im[j] = 0;
        }

        RealFft.Forward(_re, _im);
        Array.Copy(_re, BurstRenderer.FirstBin, _outRe, index * BurstRenderer.Carriers, BurstRenderer.Carriers);
        Array.Copy(_im, BurstRenderer.FirstBin, _outIm, index * BurstRenderer.Carriers, BurstRenderer.Carriers);
    }

    /// <summary>As <see cref="Transform(ReadOnlySpan{float}, int, int)"/>, with each symbol's transform on the helper pool when helpers are free.</summary>
    internal unsafe void TransformParallel(ReadOnlySpan<float> capture, int start, int symbols)
    {
        Check(capture, start, symbols);
        if (!BlockDecodePool.HelpersAvailable(symbols))
        {
            Transform(capture, start, symbols);
            return;
        }

        _job.Start = start;
        _job.RowOffset = 0;
        _job.CaptureLength = capture.Length;
        _job.OutputRe = _outRe;
        _job.OutputIm = _outIm;
        fixed (float* cp = capture)
        {
            _job.Capture = cp;
            BlockDecodePool.Run(_job, symbols);
        }

        _symbols = symbols;
    }

    /// <summary>
    /// As <see cref="TransformSymbol"/> for consecutive symbols starting at row <paramref name="firstRow"/>, on the helper pool
    /// when helpers are free and more than one symbol is asked for. The output row count stays as set by <see cref="BeginSymbols"/>.
    /// </summary>
    internal unsafe void TransformRowsParallel(ReadOnlySpan<float> capture, int start, int firstRow, int count)
    {
        if (firstRow < 0 || count < 1 || firstRow + count > _symbols)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (start < 0 || capture.Length - start < count * BurstRenderer.SymbolSamples)
        {
            throw new ArgumentException("The capture does not hold the symbols.", nameof(capture));
        }

        if (!BlockDecodePool.HelpersAvailable(count))
        {
            for (int k = 0; k < count; k++)
            {
                TransformOne(capture, start + (k * BurstRenderer.SymbolSamples), firstRow + k);
            }

            return;
        }

        _job.Start = start;
        _job.RowOffset = firstRow;
        _job.CaptureLength = capture.Length;
        _job.OutputRe = _outRe;
        _job.OutputIm = _outIm;
        fixed (float* cp = capture)
        {
            _job.Capture = cp;
            BlockDecodePool.Run(_job, count);
        }
    }

    private void Check(ReadOnlySpan<float> capture, int start, int symbols)
    {
        if (symbols < 1 || symbols * BurstRenderer.Carriers > _outRe.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(symbols));
        }

        if (start < 0 || capture.Length - start < symbols * BurstRenderer.SymbolSamples)
        {
            throw new ArgumentException("The capture does not hold the symbols.", nameof(capture));
        }
    }
}
