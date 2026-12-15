namespace M0LTE.OfdmFm;

/// <summary>
/// Transforms one symbol of a capture for <see cref="OpeningTransform"/>: the forward transform of the symbol after its
/// cyclic prefix, written to its own row of the output. Every task writes disjoint rows, so the transform's output does not
/// depend on which thread runs which symbol.
/// </summary>
internal sealed unsafe class SymbolTransformJob : PoolJob
{
    internal float* Capture;
    internal int CaptureLength;
    internal int Start;
    internal int RowOffset;
    internal double[] OutputRe = [];
    internal double[] OutputIm = [];

    internal override void Run(int index, PoolScratch scratch, bool helper)
    {
        double[] re = scratch.FftRe;
        double[] im = scratch.FftIm;
        ReadOnlySpan<float> capture = new(Capture, CaptureLength);
        ReadOnlySpan<float> body = capture.Slice(Start + (index * BurstRenderer.SymbolSamples) + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize);
        for (int j = 0; j < BurstRenderer.FftSize; j++)
        {
            re[j] = body[j];
            im[j] = 0;
        }

        RealFft.Forward(re, im);
        int at = (RowOffset + index) * BurstRenderer.Carriers;
        for (int c = 0; c < BurstRenderer.Carriers; c++)
        {
            OutputRe[at + c] = re[BurstRenderer.FirstBin + c];
            OutputIm[at + c] = im[BurstRenderer.FirstBin + c];
        }
    }
}

/// <summary>
/// Builds the body of a burst from its grid in <see cref="BurstGrid"/>: each symbol is its own inverse transform, written to
/// its own span of the body. Every task writes disjoint output, so the body is the serial loop's bit for bit.
/// </summary>
internal sealed class BurstTransformJob : PoolJob
{
    internal double[] GridRe = [];
    internal double[] GridIm = [];
    internal double[] Body = [];

    internal override void Run(int index, PoolScratch scratch, bool helper)
    {
        double[] re = scratch.FftRe;
        double[] im = scratch.FftIm;
        Array.Clear(re);
        Array.Clear(im);
        int at = index * BurstRenderer.Carriers;
        for (int c = 0; c < BurstRenderer.Carriers; c++)
        {
            int k = BurstRenderer.FirstBin + c;
            double gr = GridRe[at + c];
            double gi = GridIm[at + c];
            re[k] = gr;
            im[k] = gi;
            re[BurstRenderer.FftSize - k] = gr;
            im[BurstRenderer.FftSize - k] = -gi;
        }

        RealFft.Inverse(re, im);
        int o = index * BurstRenderer.SymbolSamples;
        re.AsSpan(BurstRenderer.FftSize - BurstRenderer.CyclicPrefix, BurstRenderer.CyclicPrefix).CopyTo(Body.AsSpan(o, BurstRenderer.CyclicPrefix));
        re.AsSpan(0, BurstRenderer.FftSize).CopyTo(Body.AsSpan(o + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize));
    }
}
