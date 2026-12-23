using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

/// <summary>
/// Measures a probe (M0LTE.OfdmFm#158, part 2): from the capture and the sample where the probe's first symbol starts, a quality
/// figure for each of the 333 tones on the common footing (what a full-band burst at full drive would show), or "not detected".
/// Standalone: nothing in the station calls it yet.
/// </summary>
/// <remarks>
/// <para>The steps. Each symbol is transformed and divided by the table, which gives the channel once a symbol. The delay of each
/// symbol against the others is found on a ladder (two sound cards' clocks differ, and without this the top tones cancel when the
/// symbols are added); the capture is then resampled along those delays, as the payload receiver does, transformed again, and what
/// delay is left is turned out. The channel is the mean of the symbols, smoothed across neighbouring tones with the opening's local
/// quadratic fit. The noise on a tone is the scatter of the symbols about their mean, averaged over the same neighbours. The noise
/// that the smoothed mean itself still holds is taken out of the channel's power. A tone whose power does not stand
/// <see cref="DetectionLimitDb"/> over that share is not detected.</para>
/// <para>Every window is taken <see cref="WindowSlack"/> samples early, inside the cyclic prefix, and the known turn that makes is
/// taken out. A window that starts late takes in the next symbol; one that starts early only gives up prefix. So the probe's start
/// may be wrong by up to the slack either way, plus whatever the clocks drift over the probe, at no cost.</para>
/// <para>One instance per receiver; not thread-safe. Nothing is allocated by a measurement.</para>
/// </remarks>
internal sealed class ProbeMeasurer
{
    /// <summary>How many samples early each window is taken: a quarter of the cyclic prefix.</summary>
    public const int WindowSlack = 16;

    /// <summary>Tones either side in the smoothing across tones: the opening's own, a window of 11.</summary>
    public const int SmoothHalf = 5;

    /// <summary>How far a tone's smoothed power must stand over the noise's own share of it to count as detected, in decibels.</summary>
    public const double DetectionLimitDb = 6.0;

    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;
    private const int Pad = 64;
    private const int MaxSymbols = ProbeSymbols.Rows;

    // The first search, one symbol against the one before: 950 ppm is 42 millionths of a second a symbol.
    private const double PairSpan = 60e-6;
    private const double PairStep = 0.5e-6;

    // The second, each symbol against the rest: the opening measurement's step.
    private const double FineSpan = 12e-6;
    private const double FineStep = 0.25e-6;

    private static readonly double FootingRatio = Math.Pow(10, ProbeRenderer.LevelDb / 10);

    private readonly int _half;
    private readonly double _limitRatio;
    private readonly QuadraticSmoother _smoother;
    private readonly double[] _gain = new double[Carriers];
    private readonly double[] _knownRe = new double[MaxSymbols * Carriers];
    private readonly double[] _knownIm = new double[MaxSymbols * Carriers];
    private readonly double[] _zRe = new double[MaxSymbols * Carriers];
    private readonly double[] _zIm = new double[MaxSymbols * Carriers];
    private readonly double[] _refRe = new double[Carriers];
    private readonly double[] _refIm = new double[Carriers];
    private readonly double[] _hRe = new double[Carriers];
    private readonly double[] _hIm = new double[Carriers];
    private readonly double[] _sRe = new double[Carriers];
    private readonly double[] _sIm = new double[Carriers];
    private readonly double[] _scatter = new double[Carriers];
    private readonly double[] _noise = new double[Carriers];
    private readonly double[] _ratio = new double[Carriers];
    private readonly double[] _fftRe = new double[Fft];
    private readonly double[] _fftIm = new double[Fft];
    private readonly double[] _wave = new double[(MaxSymbols * SymbolSamples) + (2 * Pad)];
    private readonly double[] _tau = new double[MaxSymbols];
    private readonly double[] _left = new double[MaxSymbols];
    private readonly double[] _knots = new double[MaxSymbols + 2];
    private readonly double[] _along = new double[MaxSymbols + 2];
    private readonly double[] _pair = new double[MaxSymbols];
    private readonly double[] _turnRe = new double[Carriers];
    private readonly double[] _turnIm = new double[Carriers];
    private readonly double[] _stepRe = new double[Carriers];
    private readonly double[] _stepIm = new double[Carriers];

    /// <summary>Makes a measurer. The arguments are for the measurement that settled the constants; the station uses the defaults.</summary>
    internal ProbeMeasurer(int smoothHalf = SmoothHalf, double detectionLimitDb = DetectionLimitDb)
    {
        _half = smoothHalf;
        _limitRatio = Math.Pow(10, detectionLimitDb / 10);
        _smoother = new QuadraticSmoother(Carriers, smoothHalf);

        // How much of a tone's noise the smoothed value keeps: the sum of the squares of the fit's weights, found by smoothing one tone at a time.
        var one = new double[Carriers];
        var zero = new double[Carriers];
        var outRe = new double[Carriers];
        var outIm = new double[Carriers];
        for (int j = 0; j < Carriers; j++)
        {
            one[j] = 1;
            _smoother.Smooth(one, zero, outRe, outIm);
            one[j] = 0;
            for (int c = Math.Max(0, j - smoothHalf); c < Math.Min(Carriers, j + smoothHalf + 1); c++)
            {
                _gain[c] += outRe[c] * outRe[c];
            }
        }

        for (int s = 0; s < MaxSymbols; s++)
        {
            ProbeSymbols.Points(s, _knownRe.AsSpan(s * Carriers, Carriers), _knownIm.AsSpan(s * Carriers, Carriers));
        }
    }

    /// <summary>The delay found for each symbol of the last measurement against the mean of them, seconds: what the resampling took out plus what was turned out after it.</summary>
    internal ReadOnlySpan<double> Delays => _tau;

    /// <summary>Each tone's smoothed power over the noise's own share of it in the last measurement (a ratio): what the detection limit is applied to.</summary>
    internal ReadOnlySpan<double> DetectionRatio => _ratio;

    /// <summary>The share of one symbol's noise that the smoothed channel keeps on each tone, before it is divided by the number of symbols.</summary>
    internal ReadOnlySpan<double> SmoothingGain => _gain;

    /// <summary>
    /// Measures a probe of <paramref name="symbols"/> symbols whose first sample (its prefix's) is <paramref name="start"/>.
    /// <paramref name="quality"/> takes 333 values: the signal to noise ratio (a power ratio) a tone of a full-band burst at full drive
    /// would have, or 0 for a tone not detected. <paramref name="bound"/> takes, for each tone, the most its quality could be and still
    /// go undetected: what an undetected tone is worth as an upper bound. False, with nothing written, when the capture does not hold the probe.
    /// </summary>
    internal bool Measure(ReadOnlySpan<float> capture, int start, int symbols, Span<double> quality, Span<double> bound)
    {
        if (symbols < 2 || symbols > MaxSymbols)
        {
            throw new ArgumentOutOfRangeException(nameof(symbols), symbols, "A probe has 2 to 6 symbols.");
        }

        if (quality.Length < Carriers || bound.Length < Carriers)
        {
            throw new ArgumentException("Need room for 333 values.");
        }

        if (start < WindowSlack || capture.Length - start < symbols * SymbolSamples)
        {
            return false;
        }

        // First pass, on the capture as it is: enough to find each symbol's delay.
        for (int s = 0; s < symbols; s++)
        {
            for (int i = 0; i < Fft; i++)
            {
                _fftRe[i] = capture[start + (s * SymbolSamples) + Cp - WindowSlack + i];
                _fftIm[i] = 0;
            }

            Divide(s);
        }

        FindDelays(symbols);

        // Second pass: the capture resampled along the delays, so a clock offset does not smear a symbol's own tones.
        for (int s = 0; s < symbols; s++)
        {
            _knots[s + 1] = ((s * SymbolSamples) + Cp - WindowSlack + (Fft / 2)) / (double)BurstRenderer.SampleRate;
            _along[s + 1] = _tau[s];
        }

        double symbolSeconds = SymbolSamples / (double)BurstRenderer.SampleRate;
        _knots[0] = _knots[1] - symbolSeconds;
        _along[0] = (2 * _along[1]) - _along[2];
        _knots[symbols + 1] = _knots[symbols] + symbolSeconds;
        _along[symbols + 1] = (2 * _along[symbols]) - _along[symbols - 1];
        int n = (symbols * SymbolSamples) + (2 * Pad);
        DelayResampler.Resample(capture, start - Pad, n, _knots.AsSpan(0, symbols + 2), _along.AsSpan(0, symbols + 2), Pad, _wave.AsSpan(0, n));
        for (int s = 0; s < symbols; s++)
        {
            _wave.AsSpan(Pad + (s * SymbolSamples) + Cp - WindowSlack, Fft).CopyTo(_fftRe);
            Array.Clear(_fftIm);
            Divide(s);
        }

        // What delay the resampling left, each symbol against the rest, turned out of the symbol.
        Array.Clear(_left);
        Refine(symbols, _left);
        Refine(symbols, _left);
        for (int s = 0; s < symbols; s++)
        {
            Turn(s, _left[s]);
            _tau[s] += _left[s];
        }

        // The channel: the mean of the symbols. The noise of one symbol on a tone: their scatter about it.
        for (int c = 0; c < Carriers; c++)
        {
            double sr = 0;
            double si = 0;
            for (int s = 0; s < symbols; s++)
            {
                sr += _zRe[(s * Carriers) + c];
                si += _zIm[(s * Carriers) + c];
            }

            sr /= symbols;
            si /= symbols;
            double e = 0;
            for (int s = 0; s < symbols; s++)
            {
                double dr = _zRe[(s * Carriers) + c] - sr;
                double di = _zIm[(s * Carriers) + c] - si;
                e += (dr * dr) + (di * di);
            }

            _hRe[c] = sr;
            _hIm[c] = si;
            _scatter[c] = e / (symbols - 1);
        }

        _smoother.Smooth(_hRe, _hIm, _sRe, _sIm);
        for (int c = 0; c < Carriers; c++)
        {
            int lo = Math.Max(0, c - _half);
            int hi = Math.Min(Carriers, c + _half + 1);
            double sum = 0;
            for (int j = lo; j < hi; j++)
            {
                sum += _scatter[j];
            }

            _noise[c] = Math.Max(sum / (hi - lo), VarianceFloor);
        }

        for (int c = 0; c < Carriers; c++)
        {
            double power = (_sRe[c] * _sRe[c]) + (_sIm[c] * _sIm[c]);
            double own = _gain[c] * _noise[c] / symbols;
            _ratio[c] = power / own;
            bound[c] = (_limitRatio - 1) * _gain[c] / symbols / FootingRatio;
            quality[c] = _ratio[c] >= _limitRatio ? (power - own) / _noise[c] / FootingRatio : 0;
        }

        return true;
    }

    // The transform of the window in the scratch, divided by the table's symbol s, with the turn the early window made taken out.
    private void Divide(int s)
    {
        RealFft.Forward(_fftRe, _fftIm);
        int row = s * Carriers;
        double early = WindowSlack / (double)BurstRenderer.SampleRate;
        for (int c = 0; c < Carriers; c++)
        {
            double yr = _fftRe[BurstRenderer.FirstBin + c];
            double yi = _fftIm[BurstRenderer.FirstBin + c];
            double zr = (yr * _knownRe[row + c]) + (yi * _knownIm[row + c]);
            double zi = (yi * _knownRe[row + c]) - (yr * _knownIm[row + c]);
            double th = TwoPiF[c] * early;
            double cs = Math.Cos(th);
            double sn = Math.Sin(th);
            _zRe[row + c] = (zr * cs) - (zi * sn);
            _zIm[row + c] = (zr * sn) + (zi * cs);
        }
    }

    // Turns symbol s by a delay: a symbol that arrived late by the delay is brought back.
    private void Turn(int s, double delay)
    {
        int row = s * Carriers;
        for (int c = 0; c < Carriers; c++)
        {
            double th = TwoPiF[c] * delay;
            double cs = Math.Cos(th);
            double sn = Math.Sin(th);
            double zr = _zRe[row + c];
            double zi = _zIm[row + c];
            _zRe[row + c] = (zr * cs) - (zi * sn);
            _zIm[row + c] = (zr * sn) + (zi * cs);
        }
    }

    // Each symbol's delay against the mean of them all, from the first pass. One symbol against the one before gives a delay a symbol;
    // the middle one of those is the clocks' offset, and each symbol is then placed against the rest, near where that offset puts it.
    private void FindDelays(int symbols)
    {
        for (int s = 1; s < symbols; s++)
        {
            _zRe.AsSpan((s - 1) * Carriers, Carriers).CopyTo(_refRe);
            _zIm.AsSpan((s - 1) * Carriers, Carriers).CopyTo(_refIm);
            _pair[s - 1] = Best(s, 0, PairSpan, PairStep);
        }

        Array.Sort(_pair, 0, symbols - 1);
        int m = symbols - 1;
        double offset = (m & 1) == 1 ? _pair[m / 2] : (_pair[(m / 2) - 1] + _pair[m / 2]) / 2;
        for (int s = 0; s < symbols; s++)
        {
            _tau[s] = offset * (s - ((symbols - 1) / 2.0));
        }

        Refine(symbols, _tau);
        Refine(symbols, _tau);
        double mean = 0;
        for (int s = 0; s < symbols; s++)
        {
            mean += _tau[s];
        }

        mean /= symbols;
        for (int s = 0; s < symbols; s++)
        {
            _tau[s] -= mean;
        }
    }

    // One round of placing each symbol against the sum of the others as they now stand.
    private void Refine(int symbols, double[] tau)
    {
        for (int s = 0; s < symbols; s++)
        {
            Array.Clear(_refRe);
            Array.Clear(_refIm);
            for (int t = 0; t < symbols; t++)
            {
                if (t == s)
                {
                    continue;
                }

                int row = t * Carriers;
                for (int c = 0; c < Carriers; c++)
                {
                    double th = TwoPiF[c] * tau[t];
                    double cs = Math.Cos(th);
                    double sn = Math.Sin(th);
                    _refRe[c] += (_zRe[row + c] * cs) - (_zIm[row + c] * sn);
                    _refIm[c] += (_zRe[row + c] * sn) + (_zIm[row + c] * cs);
                }
            }

            tau[s] = Best(s, tau[s], FineSpan, FineStep);
        }
    }

    // The delay, within span of centre, at which symbol s turned by it agrees best with the reference: the largest real part of the sum over the tones.
    // Each tone's turn is stepped along the ladder by one multiplication a step instead of being worked out afresh.
    private double Best(int s, double centre, double span, double step)
    {
        int row = s * Carriers;
        int steps = (int)Math.Round(span / step);
        double first = centre - (steps * step);
        for (int c = 0; c < Carriers; c++)
        {
            // The product of the symbol and the reference's conjugate, already turned to the ladder's first step.
            double pr = (_zRe[row + c] * _refRe[c]) + (_zIm[row + c] * _refIm[c]);
            double pi = (_zIm[row + c] * _refRe[c]) - (_zRe[row + c] * _refIm[c]);
            double th = TwoPiF[c] * first;
            double cs = Math.Cos(th);
            double sn = Math.Sin(th);
            _turnRe[c] = (pr * cs) - (pi * sn);
            _turnIm[c] = (pr * sn) + (pi * cs);
            double by = TwoPiF[c] * step;
            _stepRe[c] = Math.Cos(by);
            _stepIm[c] = Math.Sin(by);
        }

        double best = double.NegativeInfinity;
        int at = 0;
        for (int i = 0; i <= 2 * steps; i++)
        {
            double sum = 0;
            for (int c = 0; c < Carriers; c++)
            {
                double re = _turnRe[c];
                double im = _turnIm[c];
                sum += re;
                _turnRe[c] = (re * _stepRe[c]) - (im * _stepIm[c]);
                _turnIm[c] = (re * _stepIm[c]) + (im * _stepRe[c]);
            }

            if (sum > best)
            {
                best = sum;
                at = i;
            }
        }

        return first + (at * step);
    }
}
