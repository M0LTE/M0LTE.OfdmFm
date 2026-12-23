using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

/// <content>
/// The payload's timing on BPSK and QPSK payloads: the far station's clock followed as a delay and a rate, each symbol's
/// measurement taken for what it is worth, and the whole burst read again backwards once it is all here. This is the
/// library's own, not the prototype's <c>follow</c>, which the denser payloads keep (see <see cref="FollowSymbol"/>).
/// </content>
/// <remarks>
/// <para>The prototype's follower decides each tone's point, takes the delay that fits the decided points best and moves
/// the whole of it, every symbol. Where a symbol's tones stand near or under the noise most decisions are wrong, the
/// delay that fits them is noise, and the follower walks away from the burst by hundreds of microseconds
/// (M0LTE.OfdmFm#158; the review of #162). The denser payloads only work where decisions are mostly right, and a fine
/// track follows them, so they are left as they were.</para>
/// <para>Here a symbol is measured once from where the clock is expected to be. Each tone's point is the mean of what it
/// could have been given where it fell (the known point, for a symbol of the opening), so a tone that could be either
/// point says nothing and a tone that is plainly one says everything. From those the slope and the curvature of the
/// symbol's likelihood against delay give a step and what the step is worth; the scatter of the tones' own slopes about
/// that step lowers the worth when the symbol fits worse than the noise estimate says. A two-state filter (delay, rate)
/// then moves by the step in proportion to its worth against what was already known: a strong symbol is followed
/// whole, a weak one hardly moves it, and a symbol that says nothing (a fade, a gap) leaves the clock running on at
/// the rate found so far. A clock that jumps (samples lost by a sound card, a rate that changes at once) is found by
/// looking further about when the symbol fits much better elsewhere (<see cref="FindJump"/>).</para>
/// <para>Delays are counted from the mean of what the capture was resampled along over the opening, because the channel
/// estimate takes up whatever delay the opening's symbols share: the filter's delays are then the same on every pass of
/// the tracked receiver, whatever the curve of the pass before. What is known before the burst (<see cref="FirstRateVariance"/>)
/// is counted once on every pass, from the same place, so a pass never takes the last one's answer as fresh evidence; a
/// later pass only starts each symbol's measurement from where the last left it. The opening's own delays are read again backwards as soon as it is complete, so its first symbols do not lag,
/// and set to average nothing, which is what the channel estimate made of them. When the pass is the one kept, the whole
/// burst is read again backwards (<see cref="SmoothClock"/>): what the later symbols say of the rate corrects the
/// earlier ones, and every symbol is turned to its corrected delay before the payload is read.</para>
/// </remarks>
internal sealed partial class PayloadPass
{
    /// <summary>The densest constellation the clock filter follows: QPSK. Denser payloads keep the prototype's follower and have the fine track.</summary>
    internal const int ClockFollowedBits = 2;

    /// <summary>Steps of one symbol's measurement: each starts from where the last left the symbol.</summary>
    private const int ClockMeasurements = 3;

    /// <summary>What is known of the first symbol's delay before it is measured: nothing (a millisecond, squared).</summary>
    private const double FirstDelayVariance = 1e-6;

    /// <summary>
    /// What is known of the far clock's rate before the burst: within about 150 parts in a million of ours (6.6 microseconds a
    /// symbol, squared). Two sound cards' crystals differ by less than that; a clock further off is still followed, because a
    /// few readable symbols outweigh this at once. Measured both ways on weak first-contact bursts (M0LTE.OfdmFm#173): twice as
    /// wide lost about one burst in twenty at the edge of reach with no offset, and gained less than that at 300 ppm.
    /// </summary>
    private const double FirstRateVariance = 6.6e-6 * 6.6e-6;

    /// <summary>
    /// How far the rate may move from one symbol to the next (0.4 microseconds a symbol, squared: about 9 ppm a symbol, 200 ppm a
    /// second), so a clock that is settling after a key-up is followed and a weak burst is still averaged over a dozen symbols or so.
    /// </summary>
    private const double RateWalk = 0.4e-6 * 0.4e-6;

    /// <summary>
    /// How far the delay may move by itself from one symbol to the next (1.8 microseconds, squared): twenty times <see cref="RateWalk"/>,
    /// which makes the rate take a fifth of each move once measurements are sure, as the drift of the follower this replaces did.
    /// </summary>
    private const double DelayWalk = 20 * RateWalk;

    /// <summary>
    /// How much better a jump must explain a symbol before it is believed, in natural log units: 160,000 to 1. A weak symbol's noise offers less than that (on first-contact
    /// bursts at the edge of reach 12 cost nothing in 200 a point, and 8 a burst or two), and one symbol of a wide burst offers far more where the clock really moved.
    /// </summary>
    private const double JumpPenalty = 12;

    /// <summary>
    /// How badly the symbol may fit where it is said to have jumped to, against the worst symbol of the opening. Another station's burst over this one also fits better at some
    /// other delay than at this burst's own, but nowhere fits well; following it there turned bursts the code would have carried into lost ones.
    /// </summary>
    private const double JumpFit = 1.6;

    /// <summary>What measuring from the best of the delays tried can still add to its likelihood; less than this short of the penalty is not worth measuring.</summary>
    private const double JumpRefines = 3;

    /// <summary>Delays tried each way for a jump, a sixteenth of a turn of the payload's top tone apart (8 microseconds on the widest payload, 62 on the narrowest).</summary>
    private const int JumpSteps = 8;

    private const double Ln2 = 0.69314718055994531;

    // What the filter held before each symbol's measurement and after it: delay, rate and their three covariances, five to a symbol.
    private readonly double[] _forecast = new double[MaxSymbols * 5];
    private readonly double[] _filtered = new double[MaxSymbols * 5];
    private bool _clockFollowed;
    private bool _clockSmoothed;
    private readonly double[] _heldRe = new double[Carriers];
    private readonly double[] _heldIm = new double[Carriers];
    private readonly double[] _jumpCos = new double[Carriers];
    private readonly double[] _jumpSin = new double[Carriers];
    private double _jumpStep;
    private double _openingMisfit;
    private int _clockFirst;
    private int _clockEnd;
    private bool _clockResampled;
    private double _clockAnchor;
    private double _clockDelay;
    private double _clockRate;
    private double _p00;
    private double _p01;
    private double _p11;

    private void FollowClock(ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int k)
    {
        bool isKnown = k < _known;
        int row = k * Carriers;
        if (k == 0)
        {
            double sum = 0;
            for (int j = 0; j < _known; j++)
            {
                sum += _applied[j];
            }

            _clockAnchor = sum / _known;
            _clockDelay = _applied[0] - _clockAnchor;
            _clockRate = 0;
            _clockResampled = _applied.AsSpan(0, _known).ContainsAnyExcept(0.0);
            _p00 = FirstDelayVariance;
            _p01 = 0;
            _p11 = FirstRateVariance;

            // The payload's own tones, from its loading: nothing is sent on the rest, and the noise estimate there says nothing about these.
            _clockFirst = _loading.AsSpan().IndexOfAnyExcept((byte)0);
            _clockEnd = _loading.AsSpan().LastIndexOfAnyExcept((byte)0) + 1;
            _jumpStep = 2 * Math.PI / 16 / TwoPiF[_clockEnd - 1];
            for (int c = 0; c < Carriers; c++)
            {
                (_jumpSin[c], _jumpCos[c]) = Math.SinCos(TwoPiF[c] * _jumpStep);
            }
        }
        else
        {
            _clockDelay += _clockRate;
            _p00 += (2 * _p01) + _p11 + DelayWalk;
            _p01 += _p11;
            _p11 += RateWalk;
        }

        int at = k * 5;
        _forecast[at] = _clockDelay;
        _forecast[at + 1] = _clockRate;
        _forecast[at + 2] = _p00;
        _forecast[at + 3] = _p01;
        _forecast[at + 4] = _p11;

        // Where the measurement starts. On a first pass, from where the clock is expected. On a later one, from where the pass before put the symbol, which is
        // where it was resampled to (nothing left in it): what is expected still pulls on the measurement for what it is worth, but the slope is taken near the
        // answer. Starting a later pass from the expected place again lost wide bursts the first pass had right, wherever the clock's rate moved fast enough
        // to put the top tones a quarter turn out.
        double applied = _applied[k] - _clockAnchor;
        double expected = _clockDelay - applied;
        double tau = _clockResampled ? 0 : expected;
        for (int c = 0; c < Carriers; c++)
        {
            _yRe[c] = rawRe[row + c];
            _yIm[c] = rawIm[row + c];
        }

        Rotate(tau);

        double moved = tau - expected;
        double worth = MeasureClock(row, isKnown, _p00, ref tau, ref moved);
        if (isKnown)
        {
            _openingMisfit = Math.Max(k == 0 ? 0 : _openingMisfit, OpeningMisfit(row));
        }
        else
        {
            FindJump(row, k, expected, ref tau, ref moved, ref worth);
        }

        // The filter after the measurement: the delay moved, the rate by its share of the move, and both known better by what the measurement was worth.
        double after = 1 / (worth + (1 / _p00));
        double kept = after / _p00;
        _clockDelay += moved;
        _clockRate += _p01 / _p00 * moved;
        _p11 = Math.Max(_p11 - (_p01 * _p01 / _p00 * (1 - kept)), 0);
        _p01 *= kept;
        _p00 = after;
        _filtered[at] = _clockDelay;
        _filtered[at + 1] = _clockRate;
        _filtered[at + 2] = _p00;
        _filtered[at + 3] = _p01;
        _filtered[at + 4] = _p11;
        for (int c = 0; c < Carriers; c++)
        {
            _corrRe[row + c] = _yRe[c];
            _corrIm[row + c] = _yIm[c];
        }

        _miss[k] = CorrectedMiss(row, isKnown);
        _taus[k] = tau;
        if (k == _known - 1)
        {
            // The opening is all here at once: its symbols' delays again from the whole of it, so the first of them do not lag.
            SmoothBack(k);

            // The channel estimate was fitted to these symbols, so the delays they have left average nothing: what the estimates average is taken off them and off the filter.
            double mean = 0;
            for (int j = 0; j <= k; j++)
            {
                mean += _taus[j];
            }

            mean /= k + 1;
            for (int j = 0; j <= k; j++)
            {
                TurnCorrected(j * Carriers, -mean);
                _taus[j] -= mean;
                _filtered[j * 5] -= mean;
                _forecast[j * 5] -= mean;
            }

            _clockDelay -= mean;
        }
    }

    /// <summary>
    /// Once every symbol has been followed, on the pass that is kept: each symbol's delay again from the whole burst (what the later
    /// symbols say of the clock carried back to the earlier ones), and each symbol turned to it. Does nothing a second time, and
    /// nothing on a payload the clock filter does not follow.
    /// </summary>
    internal void SmoothClock()
    {
        if (!_clockFollowed || _clockSmoothed || !_followed)
        {
            return;
        }

        _clockSmoothed = true;
        SmoothBack(_total - 1);
    }

    // The fixed-interval smoother over symbols 0 to last: from the last symbol's filtered state back, each symbol's delay corrected by what
    // the symbols after it found, the symbol turned by the correction and its miss taken again.
    private void SmoothBack(int last)
    {
        double delay = _filtered[last * 5];
        double rate = _filtered[(last * 5) + 1];
        for (int k = last - 1; k >= 0; k--)
        {
            int f = k * 5;
            int p = (k + 1) * 5;
            double f00 = _filtered[f + 2];
            double f01 = _filtered[f + 3];
            double f11 = _filtered[f + 4];
            double p00 = _forecast[p + 2];
            double p01 = _forecast[p + 3];
            double p11 = _forecast[p + 4];
            double det = (p00 * p11) - (p01 * p01);
            if (!(det > 0))
            {
                delay = _filtered[f];
                rate = _filtered[f + 1];
                continue;
            }

            // The filtered covariance carried one symbol on, times the inverse of the forecast's.
            double a00 = f00 + f01;
            double a01 = f01;
            double a10 = f01 + f11;
            double a11 = f11;
            double c00 = ((a00 * p11) - (a01 * p01)) / det;
            double c01 = ((a01 * p00) - (a00 * p01)) / det;
            double c10 = ((a10 * p11) - (a11 * p01)) / det;
            double c11 = ((a11 * p00) - (a10 * p01)) / det;
            double dDelay = delay - _forecast[p];
            double dRate = rate - _forecast[p + 1];
            delay = _filtered[f] + (c00 * dDelay) + (c01 * dRate);
            rate = _filtered[f + 1] + (c10 * dDelay) + (c11 * dRate);
            double turn = delay - (_applied[k] - _clockAnchor) - _taus[k];
            int row = k * Carriers;
            TurnCorrected(row, turn);
            _miss[k] = CorrectedMiss(row, k < _known);
            _taus[k] += turn;
        }
    }

    // Measures the working symbol: each step moves it to where its own likelihood and what the filter expected (variance `known`) agree, the two weighed by what each is
    // worth. `moved` is how far it stands from the expected place. Returns what the measurement is worth.
    private double MeasureClock(int row, bool isKnown, double known, ref double tau, ref double moved)
    {
        double worth = 0;
        for (int measurement = 0; measurement < ClockMeasurements; measurement++)
        {
            Slope(row, isKnown, out double slope, out double curvature, out double scatter);
            worth = curvature > 0 ? (scatter > curvature ? curvature * (curvature / scatter) : curvature) : 0;
            double pull = curvature > 0 ? slope * (worth / curvature) : 0;
            double step = double.IsNaN(slope) || double.IsNaN(curvature) ? double.NaN : (pull - (moved / known)) / (worth + (1 / known));
            Rotate(step);
            tau += step;
            moved += step;
        }

        return worth;
    }

    // Whether the clock jumped at this symbol. The measurement only climbs from where it starts, and a wide symbol put a few tens of microseconds out has other places to
    // settle, or none: the filter would then run on at the old rate and never find the burst again. So the symbol's likelihood is also taken over delays about where the
    // measurement started, half a turn of the top tone each way. Where one of those explains the symbol better by more than JumpPenalty, and as well as this burst's own
    // symbols are explained (JumpFit), the clock is taken to have moved: the symbol is measured from there with little held about the delay and the rate, and the smoother,
    // seeing the same, does not carry the move back to earlier symbols.
    private void FindJump(int row, int k, double expected, ref double tau, ref double moved, ref double worth)
    {
        double here = ClockLikelihood() - (moved * moved / (2 * _p00));
        double from = (_clockResampled ? 0 : expected) - (JumpSteps * _jumpStep);
        _yRe.AsSpan().CopyTo(_heldRe);
        _yIm.AsSpan().CopyTo(_heldIm);
        Rotate(from - tau);
        double best = double.NegativeInfinity;
        int pick = 0;
        for (int i = 0; i <= 2 * JumpSteps; i++)
        {
            double likelihood = ClockLikelihood();
            if (likelihood > best)
            {
                best = likelihood;
                pick = i;
            }

            for (int c = 0; c < Carriers; c++)
            {
                double r = (_yRe[c] * _jumpCos[c]) - (_yIm[c] * _jumpSin[c]);
                _yIm[c] = (_yRe[c] * _jumpSin[c]) + (_yIm[c] * _jumpCos[c]);
                _yRe[c] = r;
            }
        }

        if (best + JumpRefines > here + JumpPenalty)
        {
            double reach = JumpSteps * _jumpStep;
            double known = _p00 + (reach * reach / 3);
            double jumped = from + (pick * _jumpStep);
            double away = jumped - expected;
            Rotate((pick - ((2 * JumpSteps) + 1)) * _jumpStep);
            double jumpWorth = MeasureClock(row, false, known, ref jumped, ref away);
            if (ClockLikelihood() - (away * away / (2 * known)) > here + JumpPenalty && Misfit() <= JumpFit * _openingMisfit)
            {
                _p00 = known;
                _p11 += FirstRateVariance;
                _forecast[(k * 5) + 2] = _p00;
                _forecast[(k * 5) + 4] = _p11;
                tau = jumped;
                moved = away;
                worth = jumpWorth;
                return;
            }
        }

        _heldRe.AsSpan().CopyTo(_yRe);
        _heldIm.AsSpan().CopyTo(_yIm);
    }

    // How badly the working symbol fits points of the payload's kind sent at the opening's level, in units of the noise expected: one for a symbol with nothing on it but that noise.
    private double Misfit()
    {
        double sum = 0;
        double power = _followScale * _followScale * (_followQuadrature ? 2 : 1);
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
            double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
            sum += ((zr * zr) + (zi * zi) + power) / (2 * _sigma2[c]);
        }

        double axes = (_followQuadrature ? 2 : 1) * (_clockEnd - _clockFirst);
        return (sum - ClockLikelihood() - (axes * Ln2)) / (_clockEnd - _clockFirst);
    }

    // The same of a symbol of the opening, against the points it is known to hold: what the noise and the sender's peak limit do to a symbol of this burst.
    private double OpeningMisfit(int row)
    {
        double sum = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]) - _knownRe[row + c];
            double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]) - _knownIm[row + c];
            sum += ((zr * zr) + (zi * zi)) / (2 * _sigma2[c]);
        }

        return sum / (_clockEnd - _clockFirst);
    }

    // The working symbol's log-likelihood as it stands, to a constant that does not change with its delay.
    private double ClockLikelihood()
    {
        double sum = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double weight = _followScale / _sigma2[c];
            sum += LogCosh(weight * ((_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c])));
            if (_followQuadrature)
            {
                sum += LogCosh(weight * ((_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c])));
            }
        }

        return sum;
    }

    private static double LogCosh(double x)
    {
        x = Math.Abs(x);
        return x > 12 ? x - Ln2 : x - Ln2 + Math.Log(1 + Math.Exp(-2 * x));
    }

    // Turns a corrected symbol's carriers by a further delay.
    private void TurnCorrected(int row, double delay)
    {
        for (int c = 0; c < Carriers; c++)
        {
            (double sn, double cs) = Math.SinCos(TwoPiF[c] * delay);
            double r = (_corrRe[row + c] * cs) - (_corrIm[row + c] * sn);
            _corrIm[row + c] = (_corrRe[row + c] * sn) + (_corrIm[row + c] * cs);
            _corrRe[row + c] = r;
        }
    }

    // A corrected symbol's mean squared miss from its points, as FollowSymbol takes it.
    private double CorrectedMiss(int row, bool isKnown)
    {
        double scale = _followScale;
        double niM1 = _followNiM1;
        double nqM1 = _followNqM1;
        bool quadrature = _followQuadrature;
        int listed = _followListed;
        double missSum = 0;
        for (int j = 0; j < listed; j++)
        {
            int c = _steady[j];
            double zr = (_corrRe[row + c] * _hinvRe[c]) - (_corrIm[row + c] * _hinvIm[c]);
            double zi = (_corrRe[row + c] * _hinvIm[c]) + (_corrIm[row + c] * _hinvRe[c]);
            double rr;
            double ri;
            if (isKnown)
            {
                rr = _knownRe[row + c];
                ri = _knownIm[row + c];
            }
            else
            {
                Nearest(zr, zi, scale, niM1, nqM1, quadrature, out rr, out ri);
            }

            double dr = zr - rr;
            double di = zi - ri;
            missSum += ((dr * dr) + (di * di)) / _sigma2[c];
        }

        return missSum / Math.Max(1, _followSteadyCount);
    }

    // Of the working symbol's log-likelihood against a delay: its slope, its curvature (what a step along the slope is worth, when the noise is as
    // estimated) and the scatter of the carriers' own slopes about the step they agree on (what the step is worth as the symbol itself shows it).
    // Each carrier's point is the mean of what it could have been given where it fell; for a symbol of the opening, the known point.
    private void Slope(int row, bool isKnown, out double slope, out double curvature, out double scatter)
    {
        double scale = _followScale;
        bool quadrature = _followQuadrature;
        double su = 0;
        double sh = 0;
        double sb = 0;
        double suh = 0;
        double shh = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
            double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
            double s1 = _sigma2[c];
            double mr;
            double mi;
            double vr = 0;
            double vi = 0;
            if (isKnown)
            {
                mr = _knownRe[row + c];
                mi = _knownIm[row + c];
            }
            else
            {
                SoftLevel(zr, scale, s1, out mr, out vr);
                if (quadrature)
                {
                    SoftLevel(zi, scale, s1, out mi, out vi);
                }
                else
                {
                    mi = 0;
                }
            }

            double kappa = TwoPiF[c];
            double uc = -kappa * ((mr * zi) - (mi * zr)) / s1;
            double hc = kappa * kappa * ((mr * zr) + (mi * zi) - (((vr * zi * zi) + (vi * zr * zr)) / s1)) / s1;
            su += uc;
            sb += uc * uc;
            sh += hc;
            suh += uc * hc;
            shh += hc * hc;
        }

        slope = su;
        curvature = sh;
        double agreed = sh > 0 ? su / sh : 0;
        scatter = Math.Max(sb - (2 * agreed * suh) + (agreed * agreed * shh), 0);
    }

    // The mean and variance of one axis of a carrier's point given where it fell (v) and the noise on that axis. BPSK and QPSK have two levels an axis, at plus and minus scale.
    private static void SoftLevel(double v, double scale, double s1, out double mean, out double variance)
    {
        double t = Math.Tanh(scale * v / s1);
        mean = scale * t;
        variance = scale * scale * (1 - (t * t));
    }
}
