using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

// LAB (mode 5): a bank of clock filters that differ in how fast they let the rate move, chosen by their evidence, and a jump tested over a window of symbols.
internal sealed partial class PayloadPass
{
    private const double LnTwo = 0.69314718055994531;

    private sealed class Track
    {
        public double Delay, Rate, P00, P01, P11, Evidence, RateWalk, DelayWalk;
        public bool Seeks;
        public int Jumps;
        public double Tau, Moved, Worth, Like, Fit, Trust;
        public readonly double[] Forecast = new double[MaxSymbols * 5];
        public readonly double[] Filtered = new double[MaxSymbols * 5];
        public readonly double[] Re = new double[Carriers];
        public readonly double[] Im = new double[Carriers];

    }

    private readonly Track[] _bank = [new(), new(), new(), new(), new()];
    private int _tracks;
    private int _best;
    private readonly double[] _fits = new double[MaxSymbols];
    private int _fitCount;
    private double _bankAnchor;
    private bool _bankResampled;

    private double TypicalFit => _fitCount == 0 ? 1 : _fits[_fitCount / 2];

    private void FollowBank(ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int k, TimingLab lab)
    {
        bool isKnown = k < _known;
        int row = k * Carriers;
        if (k == 0)
        {
            double sum = 0;
            bool any = false;
            for (int j = 0; j < _known; j++)
            {
                sum += _applied[j];
                any |= _applied[j] != 0;
            }

            _bankAnchor = sum / _known;
            _bankResampled = any;
            _tracks = lab.Walks.Length + (lab.SeekWalk > 0 ? 1 : 0);
            _best = 0;
            _fitCount = 0;
            _seekFitCount = 0;
            for (int m = 0; m < _tracks; m++)
            {
                Track t = _bank[m];
                t.Seeks = m == lab.Walks.Length;
                t.Jumps = 0;
                double walk = t.Seeks ? lab.SeekWalk : lab.Walks[m];
                t.RateWalk = 0.16e-12 * walk;
                t.DelayWalk = (t.Seeks ? lab.SeekShare : lab.DelayShare) * t.RateWalk;
                t.Delay = _applied[0] - _bankAnchor;
                t.Rate = 0;
                t.P00 = 1e-6;
                t.P01 = 0;
                t.P11 = 6.6e-6 * 6.6e-6 * (lab.WideFirst ? Math.Sqrt(walk) : 1);
                t.Evidence = 0;
            }
        }
        else
        {
            for (int m = 0; m < _tracks; m++)
            {
                Forward(_bank[m]);
            }

        }

        double applied = _applied[k] - _bankAnchor;
        double power = 0;
        double axes = (_followQuadrature ? 2 : 1) * _followUsed;
        if (!isKnown)
        {
            double points = _followScale * _followScale * (_followQuadrature ? 2 : 1);
            for (int c = 0; c < _followUsed; c++)
            {
                power += ((((rawRe[row + c] * rawRe[row + c]) + (rawIm[row + c] * rawIm[row + c])) * ((_hinvRe[c] * _hinvRe[c]) + (_hinvIm[c] * _hinvIm[c]))) + points) / (2 * _sigma2[c]);
            }
        }

        double fit = double.PositiveInfinity;
        for (int m = 0; m < _tracks; m++)
        {
            Track t = _bank[m];
            double expected = t.Delay - applied;
            double start = _bankResampled ? 0 : expected;
            MeasureTrack(t, rawRe, rawIm, row, k, isKnown, expected, start, power, axes, lab);
            if (t.Seeks && !isKnown)
            {
                Seek(t, rawRe, rawIm, row, k, expected, start, power, axes, lab);
            }

            fit = Math.Min(fit, t.Fit);
        }

        // A symbol that fits badly everywhere (something else is on it) says as much less about which track is right.
        double typical = TypicalFit;
        double temper = lab.Temper && fit > typical ? typical / fit : 1;
        if (lab.TrustTemper)
        {
            // From the track the symbol likes best: one that has lost the symbol says nothing about how far its tones agree.
            int liked = 0;
            for (int m = 1; m < _tracks; m++)
            {
                if (_bank[m].Like > _bank[liked].Like)
                {
                    liked = m;
                }
            }

            temper = Math.Min(temper, _bank[liked].Trust);
        }

        for (int m = 0; m < _tracks; m++)
        {
            Settle(_bank[m], k, temper);
        }

        int b = 0;
        for (int m = 1; m < _tracks; m++)
        {
            if (Standing(_bank[m], lab) > Standing(_bank[b], lab))
            {
                b = m;
            }
        }

        _best = b;
        // Typical fit: the running median of the symbols' own.
        double own = isKnown ? OpeningFit(row, _bank[_best]) : _bank[_best].Fit;
        Insert(_fits, ref _fitCount, own);
        if (isKnown)
        {
            _openingTypical = TypicalFit;
        }
        else if (_bank[_tracks - 1].Seeks)
        {
            Insert(_seekFits, ref _seekFitCount, _bank[_tracks - 1].Fit);
        }

        Track show = _bank[_best];
        for (int c = 0; c < Carriers; c++)
        {
            _corrRe[row + c] = show.Re[c];
            _corrIm[row + c] = show.Im[c];
        }

        _taus[k] = show.Tau;
        _miss[k] = BankMiss(row, isKnown);
        if (k == _known - 1)
        {
            for (int m = 0; m < _tracks; m++)
            {
                Track t = _bank[m];
                double mean = SmoothTrack(t, k, false, 0);
                for (int j = 0; j <= k; j++)
                {
                    t.Filtered[j * 5] -= mean;
                    t.Forecast[j * 5] -= mean;
                }

                t.Delay -= mean;
            }

            SmoothTrack(_bank[_best], k, true, 0);
        }
    }

    private double _openingTypical;
    private readonly double[] _seekFits = new double[MaxSymbols];
    private int _seekFitCount;

    private static void Insert(double[] sorted, ref int count, double value)
    {
        int at = count++;
        while (at > 0 && sorted[at - 1] > value)
        {
            sorted[at] = sorted[at - 1];
            at--;
        }

        sorted[at] = value;
    }

    // A track's evidence. The one that seeks does not stand at all once it has had to look about more often than a clock jumps, or while the burst it follows does not fit as its opening did.
    private double Standing(Track t, TimingLab lab) =>
        t.Seeks && (t.Jumps > lab.JumpCap || (_seekFitCount > 0 && _seekFits[_seekFitCount / 2] > lab.JumpFit * _openingTypical)) ? double.NegativeInfinity : t.Evidence;

    private readonly double[] _keptRe = new double[Carriers];
    private readonly double[] _keptIm = new double[Carriers];

    // Looks half a turn of the top tone each way for a place that explains the symbol far better than where the track found it, and as well as the opening was explained.
    private void Seek(Track t, ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int row, int k, double expected, double start, double power, double axes, TimingLab lab)
    {
        if (t.Jumps > lab.JumpCap)
        {
            return;
        }

        double unit = 1 / (TwoPiF[_followUsed - 1] / (2 * Math.PI)) / 16;
        double low = start - (lab.JumpSteps * unit);
        for (int c = 0; c < Carriers; c++)
        {
            _yRe[c] = rawRe[row + c];
            _yIm[c] = rawIm[row + c];
        }

        Rotate(low);
        double top = double.NegativeInfinity;
        double at = start;
        for (int i = 0; i <= 2 * lab.JumpSteps; i++)
        {
            double l = LogLikelihood();
            if (l > top)
            {
                top = l;
                at = low + (i * unit);
            }

            Rotate(unit);
        }

        double here = t.Like - (t.Moved * t.Moved / (2 * t.P00));
        if (top + 3 - here < lab.JumpPenalty)
        {
            return;
        }

        (double tau, double moved, double worth, double like, double fit, double p00, double p11) = (t.Tau, t.Moved, t.Worth, t.Like, t.Fit, t.P00, t.P11);
        t.Re.AsSpan().CopyTo(_keptRe);
        t.Im.AsSpan().CopyTo(_keptIm);
        double reach = lab.JumpSteps * unit;
        t.P00 += reach * reach / 3;
        t.P11 += lab.JumpRate * lab.JumpRate;
        MeasureTrack(t, rawRe, rawIm, row, k, false, expected, at, power, axes, lab);
        if ((t.Like - (t.Moved * t.Moved / (2 * t.P00)) - here) * (lab.TrustTemper ? t.Trust : 1) > lab.JumpPenalty && t.Fit <= lab.JumpFit * _openingTypical)
        {
            t.Jumps++;
            t.Evidence -= lab.JumpPenalty;
            lab.Jumps++;
            return;
        }

        (t.Tau, t.Moved, t.Worth, t.Like, t.Fit, t.P00, t.P11) = (tau, moved, worth, like, fit, p00, p11);
        _keptRe.AsSpan().CopyTo(t.Re);
        _keptIm.AsSpan().CopyTo(t.Im);
    }

    private static void Forward(Track t)
    {
        t.Delay += t.Rate;
        t.P00 += (2 * t.P01) + t.P11 + t.DelayWalk;
        t.P01 += t.P11 + (t.DelayWalk < t.RateWalk ? t.RateWalk / 2 : 0);
        t.P11 += t.RateWalk;
    }

    private void MeasureTrack(Track t, ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int row, int k, bool isKnown, double expected, double start, double power, double axes, TimingLab lab)
    {
        for (int c = 0; c < Carriers; c++)
        {
            _yRe[c] = rawRe[row + c];
            _yIm[c] = rawIm[row + c];
        }

        double tau = start;
        Rotate(tau);
        double moved = tau - expected;
        double worth = 0;
        double trust = 1;
        for (int i = 0; i < lab.Iterations; i++)
        {
            SoftScore(row, isKnown, out double u, out double h, out double b);
            double full = lab.Fisher ? Math.Max(h, lab.FisherShare * _fisher) : h;
            worth = full > 0 ? (b > full ? full * (full / b) : full) : 0;
            trust = full > 0 ? worth / full : trust;
            double pull = full > 0 ? u * (worth / full) : 0;
            double step = double.IsNaN(u) || double.IsNaN(h) ? double.NaN : (pull - (moved / t.P00)) / (worth + (1 / t.P00));
            if (lab.StepLimit)
            {
                double limit = 0.125 / (TwoPiF[_followUsed - 1] / (2 * Math.PI));
                step = Math.Clamp(step, -limit, limit);
            }

            Rotate(step);
            tau += step;
            moved += step;
        }

        (t.Tau, t.Moved, t.Worth, t.Trust) = (tau, moved, worth, trust);
        if (isKnown)
        {
            double sum = 0;
            for (int c = 0; c < _followUsed; c++)
            {
                double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
                double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
                sum += ((zr * _knownRe[row + c]) + (zi * _knownIm[row + c])) / _sigma2[c];
            }

            t.Like = sum;
            t.Fit = 1;
        }
        else
        {
            t.Like = LogLikelihood();
            t.Fit = (power - t.Like - (axes * LnTwo)) / _followUsed;
        }

        _yRe.AsSpan().CopyTo(t.Re);
        _yIm.AsSpan().CopyTo(t.Im);
    }

    private static void Settle(Track t, int k, double temper)
    {
        int at = k * 5;
        t.Forecast[at] = t.Delay;
        t.Forecast[at + 1] = t.Rate;
        t.Forecast[at + 2] = t.P00;
        t.Forecast[at + 3] = t.P01;
        t.Forecast[at + 4] = t.P11;
        double worth = t.Worth;
        t.Evidence += (temper * t.Like) - (t.Moved * t.Moved / (2 * t.P00)) - (0.5 * Math.Log(1 + (t.P00 * worth)));
        double after = 1 / (worth + (1 / t.P00));
        double kept = after / t.P00;
        t.Delay += t.Moved;
        t.Rate += t.P01 / t.P00 * t.Moved;
        t.P11 = Math.Max(t.P11 - (t.P01 * t.P01 / t.P00 * (1 - kept)), 0);
        t.P01 *= kept;
        t.P00 = after;
        t.Filtered[at] = t.Delay;
        t.Filtered[at + 1] = t.Rate;
        t.Filtered[at + 2] = t.P00;
        t.Filtered[at + 3] = t.P01;
        t.Filtered[at + 4] = t.P11;
    }

    private double OpeningFit(int row, Track t)
    {
        double sum = 0;
        for (int c = 0; c < _followUsed; c++)
        {
            double zr = (t.Re[c] * _hinvRe[c]) - (t.Im[c] * _hinvIm[c]) - _knownRe[row + c];
            double zi = (t.Re[c] * _hinvIm[c]) + (t.Im[c] * _hinvRe[c]) - _knownIm[row + c];
            sum += ((zr * zr) + (zi * zi)) / (2 * _sigma2[c]);
        }

        return sum / _followUsed;
    }

    private void SmoothBank()
    {
        if (_smoothed || !_followed)
        {
            return;
        }

        _smoothed = true;
        TimingLab.Now!.Picks[_best]++;
        SmoothTrack(_bank[_best], _total - 1, true, 0);
    }

    // The smoother over symbols 0 to last of one track. When turn is set each corrected symbol is turned to the smoothed delay; otherwise nothing is changed and the mean of the delays left is returned.
    private double SmoothTrack(Track t, int last, bool turn, double shift)
    {
        double delay = t.Filtered[last * 5];
        double rate = t.Filtered[(last * 5) + 1];
        double sum = 0;
        for (int k = last; k >= 0; k--)
        {
            if (k < last)
            {
                int f = k * 5;
                int p = (k + 1) * 5;
                double f00 = t.Filtered[f + 2];
                double f01 = t.Filtered[f + 3];
                double f11 = t.Filtered[f + 4];
                double p00 = t.Forecast[p + 2];
                double p01 = t.Forecast[p + 3];
                double p11 = t.Forecast[p + 4];
                double det = (p00 * p11) - (p01 * p01);
                if (!(det > 0))
                {
                    delay = t.Filtered[f];
                    rate = t.Filtered[f + 1];
                }
                else
                {
                    double a00 = f00 + f01;
                    double a10 = f01 + f11;
                    double dDelay = delay - t.Forecast[p];
                    double dRate = rate - t.Forecast[p + 1];
                    delay = t.Filtered[f] + (((a00 * p11) - (f01 * p01)) / det * dDelay) + (((f01 * p00) - (a00 * p01)) / det * dRate);
                    rate = t.Filtered[f + 1] + (((a10 * p11) - (f11 * p01)) / det * dDelay) + (((f11 * p00) - (a10 * p01)) / det * dRate);
                }
            }

            double left = delay - (_applied[k] - _bankAnchor);
            sum += left;
            if (turn)
            {
                double by = left - _taus[k];
                int row = k * Carriers;
                for (int c = 0; c < Carriers; c++)
                {
                    (double sn, double cs) = Math.SinCos(TwoPiF[c] * by);
                    double r = (_corrRe[row + c] * cs) - (_corrIm[row + c] * sn);
                    _corrIm[row + c] = (_corrRe[row + c] * sn) + (_corrIm[row + c] * cs);
                    _corrRe[row + c] = r;
                }

                _taus[k] = left;
                _miss[k] = BankMiss(row, k < _known);
            }
        }

        return sum / (last + 1);
    }

    private double BankMiss(int row, bool isKnown)
    {
        double sum = 0;
        for (int j = 0; j < _followListed; j++)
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
                Nearest(zr, zi, _followScale, _followNiM1, _followNqM1, _followQuadrature, out rr, out ri);
            }

            sum += (((zr - rr) * (zr - rr)) + ((zi - ri) * (zi - ri))) / _sigma2[c];
        }

        return sum / Math.Max(1, _followSteadyCount);
    }
}
