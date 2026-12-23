using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

/// <summary>
/// The opening-only quality measurement (<c>modem.opening_quality</c>), with its own working buffers so it never touches a
/// symbol pass that is being fed or is waiting to be measured.
/// </summary>
internal sealed class OpeningMeasurer
{
    private static readonly int MaxOpeningSymbols = StandardFormats.MaxOpeningSymbols;

    private readonly OpeningTransform _transform = new(MaxOpeningSymbols);
    private readonly QuadraticSmoother[] _smooth5 = new QuadraticSmoother[3];
    private readonly RunningMedian _median12 = new(12);
    private readonly double[] _knownRe = new double[MaxOpeningSymbols * Carriers];
    private readonly double[] _knownIm = new double[MaxOpeningSymbols * Carriers];
    private readonly double[] _rawRe = new double[Carriers];
    private readonly double[] _rawIm = new double[Carriers];
    private readonly double[] _qhRe = new double[Carriers];
    private readonly double[] _qhIm = new double[Carriers];
    private readonly double[] _h2 = new double[Carriers];
    private readonly double[] _hinvRe = new double[Carriers];
    private readonly double[] _hinvIm = new double[Carriers];
    private readonly double[] _qErr = new double[Carriers];
    private readonly double[] _qErrMedian = new double[Carriers];
    private readonly byte[] _scratchLoading = new byte[Carriers];
    private readonly byte[] _headerCoded = new byte[StandardFormats.MaxHeaderCodedBits];
    private readonly double[] _fftRe = new double[BurstRenderer.FftSize];
    private readonly double[] _fftIm = new double[BurstRenderer.FftSize];
    private readonly double[] _body = new double[MaxOpeningSymbols * SymbolSamples];
    private readonly BurstTransformJob _limitTransformJob = new();
    private readonly LimitFftJob _limitFftJob = new();

    internal OpeningMeasurer()
    {
        for (int o = 0; o < 3; o++)
        {
            int nb = HeaderReader.OpeningCarriers((FormatOpening)o);
            _smooth5[o] = new QuadraticSmoother(nb, 5);
        }
    }

    /// <summary>
    /// The quality on each carrier from a burst's opening alone, for a burst whose payload failed: the prototype's
    /// <c>modem.opening_quality</c>. The opening's training gives the channel and the header, whose bits are known, gives what
    /// is left over on each carrier, smoothed across neighbouring carriers. Writes 333 values into <paramref name="quality"/>,
    /// NaN on carriers the opening does not use. The drive is the format's, and the opening is measured against what the sender's
    /// peak limit left of it. False, with nothing written, when the header names no format or the capture does not hold the opening.
    /// </summary>
    internal bool MeasureOpening(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<double> quality)
    {
        if ((uint)header.Format >= StandardFormats.Count)
        {
            return false;
        }

        FormatSpec spec = StandardFormats.Describe(header.Format);
        int headerBitCount = BurstHeaderCodec.BitCount(header);
        if (headerBits.Length < headerBitCount)
        {
            throw new ArgumentException("Need the header's bits.", nameof(headerBits));
        }

        return MeasureOpening(capture, start, spec.Opening, spec.DriveDb, headerBits[..headerBitCount], quality);
    }

    /// <summary>As <see cref="MeasureOpening(ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte}, Span{double})"/> for an opening and a drive (decibels over full drive; NaN for none, the opening measured as sent). The header's bits are exactly its 55 (or the 51 of version 0).</summary>
    internal bool MeasureOpening(ReadOnlySpan<float> capture, int start, FormatOpening opening, double driveDb, ReadOnlySpan<byte> headerBits, Span<double> quality)
    {
        if (quality.Length < Carriers)
        {
            throw new ArgumentException("Need room for 333 values.", nameof(quality));
        }

        if (headerBits.Length is not (BurstHeaderCodec.HeaderBits or BurstHeaderCodec.Version0HeaderBits))
        {
            throw new ArgumentException("Need the header's 55 bits.", nameof(headerBits));
        }

        int t = HeaderReader.TrainingSymbolCount(opening);
        int h = HeaderReader.HeaderSymbolCount(opening);
        int nb = HeaderReader.OpeningCarriers(opening);
        int symbols = t + h;
        if (start < 0 || capture.Length - start < symbols * SymbolSamples)
        {
            return false;
        }

        _transform.Transform(capture, start, symbols);
        ReadOnlySpan<double> yRe = _transform.Real;
        ReadOnlySpan<double> yIm = _transform.Imaginary;
        BurstGrid.BuildOpening(opening, headerBits, 1.0, _knownRe, _knownIm, _scratchLoading, _headerCoded);
        if (!double.IsNaN(driveDb))
        {
            Limit(_knownRe, _knownIm, symbols, driveDb);
        }

        // The opening's power in its training and in its header. A receiver's attack is a common gain over the first symbols: it
        // lifts the header above the training, and the channel from the training is then low by that much.
        double trainingPower = 0;
        for (int r = 0; r < t; r++)
        {
            int row = r * Carriers;
            for (int c = 0; c < nb; c++)
            {
                double re = yRe[row + c];
                double im = yIm[row + c];
                trainingPower += (re * re) + (im * im);
            }
        }

        double headerPower = 0;
        for (int r = t; r < symbols; r++)
        {
            int row = r * Carriers;
            for (int c = 0; c < nb; c++)
            {
                double re = yRe[row + c];
                double im = yIm[row + c];
                headerPower += (re * re) + (im * im);
            }
        }

        // The channel from the training alone.
        for (int c = 0; c < nb; c++)
        {
            double sr = 0;
            double si = 0;
            for (int r = 0; r < t; r++)
            {
                int at = (r * Carriers) + c;
                sr += (yRe[at] * _knownRe[at]) + (yIm[at] * _knownIm[at]);
                si += (yIm[at] * _knownRe[at]) - (yRe[at] * _knownIm[at]);
            }

            _rawRe[c] = sr / t;
            _rawIm[c] = si / t;
        }

        // If the header is stronger than the training, the receiver was still coming out of its quieting over the training: take the
        // channel up to the header's level. The attack is a gain on the whole opening, so one scale serves every carrier; the header's
        // own fit to the corrected channel is then what is left over, the path's and the noise's.
        double trainingMean = trainingPower / (t * (double)nb);
        double headerMean = headerPower / (h * (double)nb);
        if (headerMean > trainingMean * Math.Pow(10.0, AttackPowerDb / 10.0))
        {
            double scale = Math.Sqrt(headerMean / trainingMean);
            for (int c = 0; c < nb; c++)
            {
                _rawRe[c] *= scale;
                _rawIm[c] *= scale;
            }
        }

        _smooth5[(int)opening].Smooth(_rawRe, _rawIm, _qhRe, _qhIm);
        for (int c = 0; c < nb; c++)
        {
            double h2 = (_qhRe[c] * _qhRe[c]) + (_qhIm[c] * _qhIm[c]);
            double d = Math.Max(h2, VarianceFloor);
            _h2[c] = h2;
            _hinvRe[c] = _qhRe[c] / d;
            _hinvIm[c] = -_qhIm[c] / d;
            _qErr[c] = 0;
        }

        // What each header symbol leaves over on each carrier, at the delay that suits it best.
        for (int k = 0; k < h; k++)
        {
            int row = (t + k) * Carriers;
            double bestCost = double.PositiveInfinity;
            double bestDelay = 0;
            for (int i = 0; i < QualityLadderSteps; i++)
            {
                double cost = 0;
                for (int c = 0; c < nb; c++)
                {
                    HeaderMiss(yRe[row + c], yIm[row + c], c, QualityLadder[i], row, out double e);
                    cost += e * _h2[c];
                }

                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestDelay = QualityLadder[i];
                }
            }

            for (int c = 0; c < nb; c++)
            {
                HeaderMiss(yRe[row + c], yIm[row + c], c, bestDelay, row, out double e);
                _qErr[c] += e;
            }
        }

        // What is left over holds the header symbol's noise and the channel estimate's; the estimate's share is taken out.
        for (int c = 0; c < nb; c++)
        {
            _qErr[c] /= h;
        }

        _median12.Apply(_qErr.AsSpan(0, nb), _qErrMedian.AsSpan(0, nb));
        double power = 0;
        for (int k = 0; k < h; k++)
        {
            for (int c = 0; c < nb; c++)
            {
                int at = ((t + k) * Carriers) + c;
                power += (_knownRe[at] * _knownRe[at]) + (_knownIm[at] * _knownIm[at]);
            }
        }

        power /= h * nb;
        quality.Slice(0, Carriers).Fill(double.NaN);
        for (int c = 0; c < nb; c++)
        {
            double err = _qErrMedian[c] * (t / (t + 1.0)) / power;
            quality[c] = Math.Max((1.0 / Math.Max(err, 1e-9)) - (1.0 / (5.0 * t)), 1e-3);
        }

        return true;
    }

    // One header symbol's carrier c, turned by the delay, divided by the channel, against the header's symbol: the squared miss.
    private void HeaderMiss(double yr, double yi, int c, double delay, int row, out double e)
    {
        double th = TwoPiF[c] * delay;
        double cs = Math.Cos(th);
        double sn = Math.Sin(th);
        double ar = (yr * cs) - (yi * sn);
        double ai = (yr * sn) + (yi * cs);
        double zr = (ar * _hinvRe[c]) - (ai * _hinvIm[c]);
        double zi = (ar * _hinvIm[c]) + (ai * _hinvRe[c]);
        double dr = zr - _knownRe[row + c];
        double di = zi - _knownIm[row + c];
        e = (dr * dr) + (di * di);
    }

    // What a grid holds once the sender's peak limit has acted: the grid (symbols times 333 carriers) is turned into the body, scaled to the
    // drive's level, clipped, and transformed back, in the grid's own units (divided by the scale).
    private void Limit(double[] gridRe, double[] gridIm, int symbols, double driveDb)
    {
        Span<double> body = BurstGrid.TransformParallel(gridRe, gridIm, symbols, _fftRe, _fftIm, _body, _limitTransformJob);
        double c = BurstGrid.Level(body, driveDb);
        for (int i = 0; i < body.Length; i++)
        {
            double v = body[i] * c;
            body[i] = v > BurstRenderer.PeakLimit ? BurstRenderer.PeakLimit : v < -BurstRenderer.PeakLimit ? -BurstRenderer.PeakLimit : v;
        }

        if (BlockDecodePool.HelpersAvailable(symbols))
        {
            _limitFftJob.Body = _body;
            _limitFftJob.GridRe = gridRe;
            _limitFftJob.GridIm = gridIm;
            _limitFftJob.Scale = c;
            BlockDecodePool.Run(_limitFftJob, symbols);
            return;
        }

        for (int s = 0; s < symbols; s++)
        {
            body.Slice((s * SymbolSamples) + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize).CopyTo(_fftRe);
            Array.Clear(_fftIm);
            RealFft.Forward(_fftRe, _fftIm);
            int at = s * Carriers;
            for (int k = 0; k < Carriers; k++)
            {
                gridRe[at + k] = _fftRe[BurstRenderer.FirstBin + k] / c;
                gridIm[at + k] = _fftIm[BurstRenderer.FirstBin + k] / c;
            }
        }
    }

    private sealed class LimitFftJob : PoolJob
    {
        internal double[] Body = [];
        internal double[] GridRe = [];
        internal double[] GridIm = [];
        internal double Scale;

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            double[] re = scratch.FftRe;
            double[] im = scratch.FftIm;
            Body.AsSpan((index * SymbolSamples) + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize).CopyTo(re);
            Array.Clear(im);
            RealFft.Forward(re, im);
            int at = index * Carriers;
            for (int k = 0; k < Carriers; k++)
            {
                GridRe[at + k] = re[BurstRenderer.FirstBin + k] / Scale;
                GridIm[at + k] = im[BurstRenderer.FirstBin + k] / Scale;
            }
        }
    }
}
