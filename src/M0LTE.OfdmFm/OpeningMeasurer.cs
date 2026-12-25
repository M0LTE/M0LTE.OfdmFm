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

    private FormatOpening _preparedOpening;

    // The delay found for each header symbol by the first measurement after Prepare. It is the delay of a header symbol against the training, which moving the window does not change
    // (the channel estimate carries the window's shift for both), so the measurements of the same burst at other starts use it and skip the 321-step search, which is most of the cost.
    private readonly double[] _preparedDelays = new double[StandardFormats.MaxHeaderSymbols];
    private bool _delaysFound;

    /// <summary>The first training symbol that arrived whole in the last measurement (see <see cref="OpeningStart"/>): 0 for a whole opening, the opening's training symbols when none did, and then all of them were used as they came.</summary>
    internal int LastFirstWhole { get; private set; }

    /// <summary>How much of the opening did not arrive in the last measurement, samples; 0 for a whole opening.</summary>
    internal int LastCutSamples { get; private set; }

    /// <summary>Whether a start that did not arrive is left out of the measurement (the default); see <see cref="PayloadReceiver.LeaveOutCutStart"/>.</summary>
    internal bool LeaveOutCutStart { get; set; } = true;

    /// <summary>What each tone of the opening left over in the last measurement, before the smoothing across tones: the header symbols' mean squared miss against the known symbols, in the known symbols' units. For measurements of the measurement.</summary>
    internal ReadOnlySpan<double> LastError => _qErr.AsSpan(0, HeaderReader.OpeningCarriers(_preparedOpening));

    /// <summary>The channel's power on each tone of the opening in the last measurement, in the units of the capture's carriers squared. For measurements of the measurement.</summary>
    internal ReadOnlySpan<double> LastChannelPower => _h2.AsSpan(0, HeaderReader.OpeningCarriers(_preparedOpening));

    /// <summary>The opening's symbols as measured in the last measurement, real parts: training then header, 333 carriers a symbol. For measurements of the measurement.</summary>
    internal ReadOnlySpan<double> LastCarriersReal => _transform.Real;

    /// <summary>Imaginary parts, as <see cref="LastCarriersReal"/>.</summary>
    internal ReadOnlySpan<double> LastCarriersImaginary => _transform.Imaginary;

    /// <summary>The opening as sent, as <see cref="Prepare"/> built it, real parts, laid out as <see cref="LastCarriersReal"/>. For measurements of the measurement.</summary>
    internal ReadOnlySpan<double> KnownReal => _knownRe;

    /// <summary>Imaginary parts, as <see cref="KnownReal"/>.</summary>
    internal ReadOnlySpan<double> KnownImaginary => _knownIm;

    /// <summary>How the openings it measures divide: the one on the air unless a test sets another.</summary>
    internal OpeningLayout Layout { get; set; } = OpeningLayout.Current;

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

        int symbols = Layout.OpeningSymbols(opening);
        if (start < 0 || capture.Length - start < symbols * SymbolSamples)
        {
            return false;
        }

        Prepare(opening, driveDb, headerBits);
        return MeasurePrepared(capture, start, quality);
    }

    /// <summary>
    /// The first training symbol that arrived whole of an opening whose header has been read from <paramref name="start"/> (see <see cref="OpeningStart"/>): 0 for a whole opening. The opening is
    /// compared as built, with no peak limit, since a report's drive is not known to its reader. False, with a whole opening reported, when the capture does not hold the opening from there.
    /// </summary>
    internal bool FindStart(ReadOnlySpan<float> capture, int start, FormatOpening opening, ReadOnlySpan<byte> headerBits, out int firstWhole, out int cutSamples) =>
        FindStart(capture, start, opening, headerBits, out firstWhole, out cutSamples, out _);

    /// <summary>The same, saying also whether the shortfall has the shape a slow key-up leaves (see <see cref="OpeningStart"/>).</summary>
    internal bool FindStart(ReadOnlySpan<float> capture, int start, FormatOpening opening, ReadOnlySpan<byte> headerBits, out int firstWhole, out int cutSamples, out bool keyUp)
    {
        firstWhole = 0;
        cutSamples = 0;
        keyUp = false;
        int t = Layout.TrainingSymbols(opening);
        int h = Layout.HeaderSymbols(opening);
        if (start < 0 || capture.Length - start < (t + h) * SymbolSamples)
        {
            return false;
        }

        Prepare(opening, double.NaN, headerBits);
        _transform.Transform(capture, start, t + h);
        firstWhole = OpeningStart.Find(_transform.Real, _transform.Imaginary, _knownRe, _knownIm, t, h, HeaderReader.OpeningCarriers(opening), out cutSamples, out keyUp);
        return true;
    }

    /// <summary>
    /// Builds what the opening holds as sent, once, for several <see cref="MeasurePrepared"/> calls on the same burst at different starts (<see cref="ReceiveWindow"/>): the known
    /// training and header symbols with the sender's peak limit applied. The known opening does not depend on the start, so measuring it at four starts need build it only once.
    /// </summary>
    internal void Prepare(FormatOpening opening, double driveDb, ReadOnlySpan<byte> headerBits)
    {
        if (headerBits.Length is not (BurstHeaderCodec.HeaderBits or BurstHeaderCodec.Version0HeaderBits))
        {
            throw new ArgumentException("Need the header's 55 bits.", nameof(headerBits));
        }

        _preparedOpening = opening;
        _delaysFound = false;
        int symbols = Layout.OpeningSymbols(opening);
        BurstGrid.BuildOpening(Layout, opening, headerBits, 1.0, _knownRe, _knownIm, _scratchLoading, _headerCoded);
        if (!double.IsNaN(driveDb))
        {
            Limit(_knownRe, _knownIm, symbols, driveDb);
        }
    }

    /// <summary>
    /// Measures the opening last given to <see cref="Prepare"/> from <paramref name="start"/>. False, with nothing written, when the capture does not hold the opening from there. The
    /// first measurement after a <see cref="Prepare"/> searches for each header symbol's delay, exactly as <see cref="MeasureOpening(ReadOnlySpan{float}, int, FormatOpening, double, ReadOnlySpan{byte}, Span{double})"/>
    /// does; later ones reuse it.
    /// </summary>
    internal bool MeasurePrepared(ReadOnlySpan<float> capture, int start, Span<double> quality)
    {
        if (quality.Length < Carriers)
        {
            throw new ArgumentException("Need room for 333 values.", nameof(quality));
        }

        FormatOpening opening = _preparedOpening;
        int t = Layout.TrainingSymbols(opening);
        int h = Layout.HeaderSymbols(opening);
        int nb = HeaderReader.OpeningCarriers(opening);
        int symbols = t + h;
        if (start < 0 || capture.Length - start < symbols * SymbolSamples)
        {
            return false;
        }

        _transform.Transform(capture, start, symbols);
        ReadOnlySpan<double> yRe = _transform.Real;
        ReadOnlySpan<double> yIm = _transform.Imaginary;

        // A start that was cut off (a transmitter slow to key) is left out: the channel comes from the training symbols that arrived (M0LTE.OfdmFm#133). Averaged in, the missing
        // symbols read as a path that lost them: 8 dB where the path gives 50. With no training symbol whole there is nothing better than all of them, taken as before: a receiver
        // whose attack is longer than a short opening's training still gives a figure (packet-net/pdn-soundmodem#995), and so does a start cut that far, which then reads low.
        int first = OpeningStart.Find(yRe, yIm, _knownRe, _knownIm, t, h, nb, out int cutSamples, out bool keyUp);
        LastFirstWhole = first;
        LastCutSamples = cutSamples;
        if (first >= t || !keyUp || !LeaveOutCutStart)
        {
            first = 0;
        }

        int whole = t - first;

        // The opening's power in its training and in its header. A receiver's attack is a common gain over the first symbols: it
        // lifts the header above the training, and the channel from the training is then low by that much.
        double trainingPower = 0;
        for (int r = first; r < t; r++)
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
            for (int r = first; r < t; r++)
            {
                int at = (r * Carriers) + c;
                sr += (yRe[at] * _knownRe[at]) + (yIm[at] * _knownIm[at]);
                si += (yIm[at] * _knownRe[at]) - (yRe[at] * _knownIm[at]);
            }

            _rawRe[c] = sr / whole;
            _rawIm[c] = si / whole;
        }

        // If the header is stronger than the training, the receiver was still coming out of its quieting over the training: take the
        // channel up to the header's level. The attack is a gain on the whole opening, so one scale serves every carrier; the header's
        // own fit to the corrected channel is then what is left over, the path's and the noise's.
        double trainingMean = trainingPower / (whole * (double)nb);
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
            double bestDelay = _preparedDelays[k];
            if (!_delaysFound)
            {
                double bestCost = double.PositiveInfinity;
                bestDelay = 0;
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

                _preparedDelays[k] = bestDelay;
            }

            for (int c = 0; c < nb; c++)
            {
                HeaderMiss(yRe[row + c], yIm[row + c], c, bestDelay, row, out double e);
                _qErr[c] += e;
            }
        }

        _delaysFound = true;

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
            double err = _qErrMedian[c] * (whole / (whole + 1.0)) / power;
            quality[c] = Math.Max((1.0 / Math.Max(err, 1e-9)) - (1.0 / (5.0 * whole)), 1e-3);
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
