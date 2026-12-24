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
/// may be late by up to the slack, or early by about as much, at no cost. The start is the probe's own first sample as the payload's tracking
/// leaves it (the end of the last payload symbol), not the reader's earlier position.</para>
/// <para>One instance per receiver; not thread-safe. Nothing is allocated by a measurement.</para>
/// </remarks>
internal sealed class ProbeMeasurer
{
    // The delay search's constants, settled by the probe bench's clock sweep (widths 34 to 333 tones, levels -8 to 35, offsets 0 to 950 ppm, four paths).
    //
    // A tone's say in the search follows its signal to noise ratio, up to 30 dB (one less the coherence squared is held to a thousandth). Giving every coherent
    // tone the same say however strong left the two priors below in charge on a strong probe: a narrow probe (whose low tones hardly turn with delay) then
    // read 8 dB low at 100 ppm and 2.7 dB low with no offset at all, because each symbol's delay wandered inside the prior and showed as noise.
    internal const double DefaultCoherenceFloor = 1e-3;

    // What the searches expect unless the tones say otherwise: an offset of about 450 parts in a million or less (20 millionths of a second a symbol), and each
    // symbol within about a millionth of a second of the straight line. On a weak probe an offset of 950 ppm is found short, which reads it up to 1 dB low.
    internal const double DefaultOffsetPrior = 20e-6;
    internal const double DefaultLinePrior = 1e-6;

    // The capture is resampled along the delays found, the delays found again on the cleaner symbols, and it is resampled once more if they moved.
    internal const int DefaultPasses = 2;

    /// <summary>
    /// How many samples early each window is taken. The same as the header's and payload's readers take (the receive-window slack of M0LTE.OfdmFm#152, which this
    /// does not depend on): a found start is up to 18 samples late on a path with a linear-phase filter.
    /// </summary>
    public const int WindowSlack = 20;

    /// <summary>Tones either side in the smoothing across tones: the opening's own, a window of 11.</summary>
    public const int SmoothHalf = 5;

    /// <summary>How far a tone's smoothed power must stand over the noise's own share of it to count as detected, in decibels.</summary>
    public const double DetectionLimitDb = 6.0;

    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;
    private const int Pad = 64;
    private const int MaxSymbols = ProbeSymbols.Rows;

    // The first search, each symbol against the one before: 950 ppm is 42 millionths of a second a symbol.
    private const double PairSpan = 60e-6;
    private const double PairStep = 0.5e-6;

    // The second, each symbol against the rest: the opening measurement's step.
    private const double FineSpan = 4e-6;
    private const double FineStep = 0.25e-6;

    // Tones either side over which a tone's coherence is judged, and how many times what noise alone gives it must reach to have a say.
    private const int WeighHalf = 8;
    private const double CoherenceGate = 2.5;

    // A detected tone's own support. The unsmoothed power of the three tones ending at it, and of the three starting at it, are each looked at, and the weaker
    // of the two decides. Three things are asked of it, of which the first matters least:
    //  - it must be at least this share of what the smoothed figure says a tone holds (signal and noise). Shares from 0.06 to 0.25 pick alike; it only
    //    refuses the strongest false claims a little sooner.
    //  - it must stand above the noise's own mean, or the tone is not detected (the signal left after the cap below is not above nothing). This does most of the
    //    work: past a sender's edge the weaker side is noise alone, and is under its own mean about half the time.
    //  - the tone reads no more than CapTimes what the weaker side shows over the noise. This matters: without a cap, four times as many picks on a 34-tone
    //    sender at level 8 lose their margin. The last tone a sender sent has one of the three tones after it, so a third of its signal there: three times
    //    keeps it whole. A smaller cap closes more of what is left past an edge but costs rate at full width on a weak path.
    // What is left: a tone or two just past an edge reads weakly detected, a few dB at most, on some probes at weak and middling levels.
    private const double SupportShare = 0.12;
    private const int SupportTones = 3;
    private const double CapTimes = 3.0;

    // What is sought after a resampling: the little the first search left.
    private const double ResidualSpan = 6e-6;

    private readonly double FootingRatio;
    private readonly double _coherenceFloor;
    private readonly double _offsetPrior;
    private readonly double _linePrior;
    private readonly int _passes;
    private double _sought;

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
    private readonly double[] _rawSum = new double[Carriers + 1];
    private readonly bool _edgeGuard;
    private readonly double[] _prodRe = new double[Carriers];
    private readonly double[] _prodIm = new double[Carriers];
    private readonly double[] _power = new double[Carriers];
    private readonly double[] _say = new double[Carriers];
    private readonly double[] _turnRe = new double[Carriers];
    private readonly double[] _turnIm = new double[Carriers];
    private readonly double[] _stepRe = new double[Carriers];
    private readonly double[] _stepIm = new double[Carriers];

    /// <summary>Makes a measurer. The arguments are for the measurement that settled the constants; the station uses the defaults.</summary>
    internal ProbeMeasurer(int smoothHalf = SmoothHalf, double detectionLimitDb = DetectionLimitDb, ProbeTuning? tuning = null)
    {
        tuning ??= new ProbeTuning();
        FootingRatio = Math.Pow(10, tuning.LevelDb / 10);
        _coherenceFloor = tuning.CoherenceFloor;
        _offsetPrior = tuning.OffsetPrior;
        _linePrior = tuning.LinePrior;
        _passes = tuning.Passes;
        _edgeGuard = tuning.EdgeGuard;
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
            for (int c = 0; tuning.Table is not null && c < Carriers; c++)
            {
                double th = 2 * Math.PI * tuning.Table[(s * Carriers) + c] / ProbeSymbols.Steps;
                _knownRe[(s * Carriers) + c] = Math.Cos(th);
                _knownIm[(s * Carriers) + c] = Math.Sin(th);
            }
        }
    }

    /// <summary>
    /// The fewest tones that must be detected for a probe to count as found. Noise alone detects about seven of the 333 (2%), in clumps; a probe in the right place
    /// on a path that carries anything detects many more. Under this the capture does not hold this table where the caller said, or holds too little of it to use.
    /// </summary>
    public const int FewestDetected = 20;

    /// <summary>How the last measurement ended.</summary>
    internal ProbeOutcome Outcome { get; private set; }

    /// <summary>Tones detected in the last measurement.</summary>
    internal int Detected { get; private set; }

    /// <summary>
    /// The clock offset the last measurement found across the probe's own symbols, in parts in a million: positive when the symbols came early (the receiver's clock
    /// the faster). It is good to a few tens of ppm on a strong probe and held towards zero on a weak one. The offset over the whole burst, which the design's rule
    /// for discarding a probe uses (beyond 300 ppm), is the payload tracker's: the slope of the delay it ended on (<see cref="TrackedReceiver.SymbolDelays"/>) over the burst's length.
    /// </summary>
    internal double ClockOffsetPpm { get; private set; }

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
    /// go undetected: what an undetected tone is worth as an upper limit. It is never evidence that a tone is there: only detected tones count
    /// towards widening a band or holding a format, and a bound only stops a weak path being taken for a wall. False when the probe was not measured: either the capture does not hold
    /// the samples (nothing is written), or fewer than <see cref="FewestDetected"/> tones were detected, which is what the wrong place, or no probe, or a path that
    /// carries next to nothing gives (every quality is then 0 and the bounds stand). <see cref="Outcome"/> says which. A probe not measured tells the caller nothing
    /// about the path: it is not a measurement of a dead one.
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
            Outcome = ProbeOutcome.NotInCapture;
            Detected = 0;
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

        Array.Clear(_tau);
        FindDelays(symbols, _tau, PairSpan, PairStep);

        // Then the capture resampled along the delays, so a clock offset does not smear a symbol's own tones, and the delays found again on the cleaner symbols.
        // Once more if that moved anything; what is left after the last resampling is turned out of the symbols.
        double symbolSeconds = SymbolSamples / (double)BurstRenderer.SampleRate;
        int n = (symbols * SymbolSamples) + (2 * Pad);
        for (int pass = 0; pass < _passes; pass++)
        {
            for (int s = 0; s < symbols; s++)
            {
                _knots[s + 1] = ((s * SymbolSamples) + Cp - WindowSlack + (Fft / 2)) / (double)BurstRenderer.SampleRate;
                _along[s + 1] = _tau[s];
            }

            _knots[0] = _knots[1] - symbolSeconds;
            _along[0] = (2 * _along[1]) - _along[2];
            _knots[symbols + 1] = _knots[symbols] + symbolSeconds;
            _along[symbols + 1] = (2 * _along[symbols]) - _along[symbols - 1];
            DelayResampler.Resample(capture, start - Pad, n, _knots.AsSpan(0, symbols + 2), _along.AsSpan(0, symbols + 2), Pad, _wave.AsSpan(0, n));
            for (int s = 0; s < symbols; s++)
            {
                _wave.AsSpan(Pad + (s * SymbolSamples) + Cp - WindowSlack, Fft).CopyTo(_fftRe);
                Array.Clear(_fftIm);
                Divide(s);
            }

            // What delay the resampling left: sought near none, with the offset already taken out counted against the prior.
            _sought = (_tau[symbols - 1] - _tau[0]) / (symbols - 1);
            FindDelays(symbols, _left, ResidualSpan, FineStep);
            double largest = 0;
            for (int s = 0; s < symbols; s++)
            {
                largest = Math.Max(largest, Math.Abs(_left[s]));
                _tau[s] += _left[s];
            }

            if (pass == _passes - 1 || largest < FineStep)
            {
                for (int s = 0; s < symbols; s++)
                {
                    Turn(s, _left[s]);
                }

                break;
            }
        }

        _sought = 0;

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

        // Each tone's own power, before any smoothing, summed up to the tone so that a stretch's mean is one subtraction.
        _rawSum[0] = 0;
        for (int c = 0; c < Carriers; c++)
        {
            _rawSum[c + 1] = _rawSum[c] + (_hRe[c] * _hRe[c]) + (_hIm[c] * _hIm[c]);
        }

        int detected = 0;
        for (int c = 0; c < Carriers; c++)
        {
            double power = (_sRe[c] * _sRe[c]) + (_sIm[c] * _sIm[c]);
            double own = _gain[c] * _noise[c] / symbols;
            _ratio[c] = power / own;
            bound[c] = (_limitRatio - 1) * _gain[c] / symbols / FootingRatio;
            double signal = power - own;
            bool found = _ratio[c] >= _limitRatio;
            if (found && _edgeGuard)
            {
                // The smoothing reaches five tones either way, so past the last tone a sender sent it still shows what the tones before it had. A tone is
                // not detected on its neighbours' strength: the tones' own power, unsmoothed, must bear the smoothed figure out on both sides of it.
                // The noise one unsmoothed tone holds is a symbol's noise over the number of symbols.
                double noise = _noise[c] / symbols;
                double before = c >= SupportTones - 1 ? Raw(c - SupportTones + 1, c) : double.PositiveInfinity;
                double after = c + SupportTones <= Carriers ? Raw(c, c + SupportTones - 1) : double.PositiveInfinity;
                double weaker = Math.Min(before, after);
                if (weaker < SupportShare * (signal + noise))
                {
                    found = false;
                }
                else
                {
                    // And it reads no more than a few times what the weaker side shows of its own, so that whatever does slip through reads as noise does.
                    signal = Math.Min(signal, CapTimes * (weaker - noise));
                    found = signal > 0;
                }
            }

            quality[c] = found ? signal / _noise[c] / FootingRatio : 0;
            detected += found ? 1 : 0;
        }

        Detected = detected;
        ClockOffsetPpm = -(_tau[symbols - 1] - _tau[0]) / (symbols - 1) / symbolSeconds * 1e6;
        if (detected < FewestDetected)
        {
            quality.Slice(0, Carriers).Clear();
            Outcome = ProbeOutcome.NothingFound;
            return false;
        }

        Outcome = ProbeOutcome.Measured;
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

    // How much each tone is trusted to say anything about delay, from the first pass. A tone that is only noise has as much say in a search over delay as one that
    // carries the probe, and where the probe reaches only the low tones (which hardly turn with delay) the many empty ones above would decide it. So each tone's
    // products of one symbol with the one before are averaged over its neighbours and set against its power: where that coherence is no more than noise gives,
    // the tone has no say; elsewhere its say is the coherence squared over its power, so that a wholly coherent tone counts once for each pair of symbols.
    private void Weigh(int symbols)
    {
        Array.Clear(_prodRe);
        Array.Clear(_prodIm);
        Array.Clear(_power);
        for (int s = 0; s < symbols; s++)
        {
            int row = s * Carriers;
            int before = row - Carriers;
            for (int c = 0; c < Carriers; c++)
            {
                _power[c] += (_zRe[row + c] * _zRe[row + c]) + (_zIm[row + c] * _zIm[row + c]);
                if (s > 0)
                {
                    _prodRe[c] += (_zRe[row + c] * _zRe[before + c]) + (_zIm[row + c] * _zIm[before + c]);
                    _prodIm[c] += (_zIm[row + c] * _zRe[before + c]) - (_zRe[row + c] * _zIm[before + c]);
                }
            }
        }

        // What noise alone gives: the mean size of the average of (2 * 8 + 1)(symbols - 1) products, over the power of symbols - 1 of them.
        double noiseAlone = 0.886 / Math.Sqrt(((2 * WeighHalf) + 1) * (symbols - 1));
        for (int c = 0; c < Carriers; c++)
        {
            int lo = Math.Max(0, c - WeighHalf);
            int hi = Math.Min(Carriers, c + WeighHalf + 1);
            double pr = 0;
            double pi = 0;
            double e = 0;
            for (int j = lo; j < hi; j++)
            {
                pr += _prodRe[j];
                pi += _prodIm[j];
                e += _power[j];
            }

            double each = Math.Max(e / symbols, VarianceFloor);
            double coherence = Math.Sqrt((pr * pr) + (pi * pi)) / (each * (symbols - 1));
            double capped = Math.Min(coherence, 1);
            _say[c] = coherence > CoherenceGate * noiseAlone ? coherence * coherence * (hi - lo) / (each * Math.Max(1 - (capped * capped), _coherenceFloor)) : 0;
        }
    }

    // Each symbol's delay against the mean of them all, as the symbols now stand. The clocks' offset is one delay a symbol: it is searched for once, with every
    // symbol set against the one before it and the products added, so a weak probe has all its symbols behind the one search. Each symbol is then placed
    // against the rest, near where that offset puts it. Both searches lean towards no offset and a straight line unless the tones say otherwise.
    private void FindDelays(int symbols, double[] tau, double span, double step)
    {
        Weigh(symbols);
        for (int c = 0; c < Carriers; c++)
        {
            _prodRe[c] *= _say[c];
            _prodIm[c] *= _say[c];
        }

        double offset = Climb(0, span, step, -_sought, _offsetPrior);
        for (int s = 0; s < symbols; s++)
        {
            tau[s] = offset * (s - ((symbols - 1) / 2.0));
        }

        Refine(symbols, tau);
        Refine(symbols, tau);
        double mean = 0;
        for (int s = 0; s < symbols; s++)
        {
            mean += tau[s];
        }

        mean /= symbols;
        for (int s = 0; s < symbols; s++)
        {
            tau[s] -= mean;
        }
    }

    // The mean unsmoothed power of tones from to to, both counted.
    private double Raw(int from, int to) => (_rawSum[to + 1] - _rawSum[from]) / (to - from + 1);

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

            int own = s * Carriers;
            for (int c = 0; c < Carriers; c++)
            {
                double say = _say[c] / (symbols - 1);
                _prodRe[c] = say * ((_zRe[own + c] * _refRe[c]) + (_zIm[own + c] * _refIm[c]));
                _prodIm[c] = say * ((_zIm[own + c] * _refRe[c]) - (_zRe[own + c] * _refIm[c]));
            }

            tau[s] = Climb(tau[s], FineSpan, FineStep, tau[s], _linePrior);
        }
    }

    // The delay, within span of centre, that turns the products (a symbol times the conjugate of what it is set against, tone by tone, weighed) most nearly real
    // and positive: the largest real part of their sum, less what the prior takes for the distance from where the delay is expected. Each tone's turn is stepped
    // along the ladder by one multiplication a step instead of being worked out afresh.
    private double Climb(double centre, double span, double step, double expected, double prior)
    {
        int steps = (int)Math.Round(span / step);
        double first = centre - (steps * step);
        for (int c = 0; c < Carriers; c++)
        {
            double th = TwoPiF[c] * first;
            double cs = Math.Cos(th);
            double sn = Math.Sin(th);
            _turnRe[c] = (_prodRe[c] * cs) - (_prodIm[c] * sn);
            _turnIm[c] = (_prodRe[c] * sn) + (_prodIm[c] * cs);
            double by = TwoPiF[c] * step;
            _stepRe[c] = Math.Cos(by);
            _stepIm[c] = Math.Sin(by);
        }

        double best = double.NegativeInfinity;
        int at = steps;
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

            double away = (first + (i * step) - expected) / prior;
            sum -= away * away / 2;
            if (sum > best)
            {
                best = sum;
                at = i;
            }
        }

        return first + (at * step);
    }
}

/// <summary>
/// What the probe's measurements vary to settle the measurer's constants, and to try another table or level; the station uses the defaults.
/// </summary>
/// <param name="Table">Six rows of 333 phases in 4096ths of a turn to measure against, or null for <see cref="ProbeSymbols"/>.</param>
/// <param name="LevelDb">The level the probe was sent at, decibels over full drive for the full band.</param>
/// <param name="CoherenceFloor">The least that one less the coherence squared may be in a tone's say: 1 gives every coherent tone the same say however strong; smaller lets a strong tone say more, up to one over this.</param>
/// <param name="OffsetPrior">The clock offset the search expects or less, seconds a symbol.</param>
/// <param name="LinePrior">How far from the straight line a symbol is expected to be or less, seconds.</param>
/// <param name="Passes">How many times the capture may be resampled.</param>
/// <param name="EdgeGuard">Whether a detected tone must be borne out by the unsmoothed power about it: off only to measure what that guards against.</param>
internal sealed record ProbeTuning(short[]? Table = null, double LevelDb = ProbeRenderer.LevelDb, double CoherenceFloor = ProbeMeasurer.DefaultCoherenceFloor, double OffsetPrior = ProbeMeasurer.DefaultOffsetPrior, double LinePrior = ProbeMeasurer.DefaultLinePrior, int Passes = ProbeMeasurer.DefaultPasses, bool EdgeGuard = true);

/// <summary>How a probe's measurement ended.</summary>
internal enum ProbeOutcome
{
    /// <summary>Measured: the figures are the path's.</summary>
    Measured,

    /// <summary>Too few tones of the table were found where the probe was said to be: no probe there, the wrong place, or a path carrying next to nothing. Not a measurement.</summary>
    NothingFound,

    /// <summary>The capture does not hold the samples.</summary>
    NotInCapture,
}
