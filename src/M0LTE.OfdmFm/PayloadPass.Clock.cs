using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

/// <content>
/// The payload's timing on BPSK and QPSK payloads: the far station's clock followed as a delay and a rate by a small bank of
/// filters, the burst's own evidence choosing between them, and the whole burst read again backwards once it is all here. This
/// is the library's own, not the prototype's <c>follow</c>, which the denser payloads keep (see <see cref="FollowSymbol"/>).
/// </content>
/// <remarks>
/// <para>The prototype's follower decides each tone's point, takes the delay that fits the decided points best and moves
/// the whole of it, every symbol. Where a symbol's tones stand near or under the noise most decisions are wrong, the
/// delay that fits them is noise, and the follower walks away from the burst by hundreds of microseconds
/// (M0LTE.OfdmFm#158; the review of #162). The denser payloads only work where decisions are mostly right, and a fine
/// track follows them, so they are left as they were.</para>
/// <para><b>One symbol.</b> Each tone's point is the mean of what it could have been given where it fell (the known point,
/// for a symbol of the opening), so a tone that could be either point says nothing and a tone that is plainly one says
/// everything. From those the slope and the curvature of the symbol's likelihood against delay give a step and what the
/// step is worth; the scatter of the tones' own slopes about that step lowers the worth when the symbol fits worse than the
/// noise estimate says. A two-state filter (delay, rate) moves by the step in proportion to its worth against what was
/// already known: a strong symbol is followed whole, a weak one hardly moves it, and one that says nothing (a fade, a gap)
/// leaves the clock running on at the rate found so far.</para>
/// <para><b>The bank.</b> How fast the rate may change is the one thing the filter must be told, and no one figure serves: two
/// sound cards that have been running differ by a steady rate, and a radio's clock just after key-up can go from 300 to 1200
/// parts in a million in three symbols and back (a recording in the test corpus does). So filters that differ only in that run
/// side by side (<see cref="Walks"/>), and each keeps the evidence for itself: how likely it made the symbols, less what its
/// freedom to move cost. The one with the most is the burst's. On a steady clock that is the tightest nearly always, and
/// where it is not the looser one costs next to nothing, because it is chosen only when the symbols fitted it as well.</para>
/// <para><b>Jumps.</b> A sound card that loses samples moves the clock at once, and on a wide payload a symbol a few tens of
/// microseconds out has other places to settle, or none. One more member of the bank may look further about
/// (<see cref="Seek"/>). It is judged over the burst like the rest, and stands only while the burst it follows goes on
/// fitting as the opening did, but for what its own rate must smear (<see cref="SmearAllowed"/>), and it has not had to look often: a moving echo, a fade or another burst on top changes the
/// shape of the path and not only its delay, and is not followed.</para>
/// <para>Delays are counted from the mean of what the capture was resampled along over the opening, because the channel
/// estimate takes up whatever delay the opening's symbols share: they are then the same on every pass of the tracked
/// receiver, whatever the curve of the pass before. What is known before the burst is counted once on every pass, from the
/// same place, so a pass never takes the last one's answer as fresh evidence; a later pass only starts each symbol's
/// measurement from where the last left it. The opening's own delays are read again backwards as soon as it is complete, so
/// its first symbols do not lag, and set to average nothing, which is what the channel estimate made of them. When the pass
/// is the one kept, the chosen filter's burst is read again backwards (<see cref="SmoothClock"/>): what the later symbols say
/// of the rate corrects the earlier ones, and every symbol is turned to its corrected delay before the payload is read.</para>
/// </remarks>
internal sealed partial class PayloadPass
{
    /// <summary>The densest constellation the clock filters follow: QPSK. Denser payloads keep the prototype's follower and have the fine track.</summary>
    internal const int ClockFollowedBits = 2;

    /// <summary>Steps of one symbol's measurement: each starts from where the last left the symbol.</summary>
    private const int ClockMeasurements = 3;

    /// <summary>What is known of the first symbol's delay before it is measured: nothing (a millisecond, squared).</summary>
    private const double FirstDelayVariance = 1e-6;

    /// <summary>
    /// How far the rate may move from one symbol to the next in the tightest filter (0.4 microseconds a symbol, squared: about 9 ppm a symbol), and what is known of
    /// it before the burst (within about 150 ppm of ours, squared): two sound cards' crystals, warm. Fitted on weak first-contact bursts (M0LTE.OfdmFm#178).
    /// </summary>
    private const double SteadyWalk = 0.4e-6 * 0.4e-6;

    private const double SteadyRate = 6.6e-6 * 6.6e-6;

    /// <summary>The delay's own movement from one symbol to the next, in <see cref="SteadyWalk"/>'s units: it makes the rate take about a fifth of each move once measurements are sure.</summary>
    private const double DelayShare = 20;

    /// <summary>
    /// How much faster than the tightest each filter lets the rate change, as a variance: 9, 36 and 145 ppm a symbol, and the seeking filter's 580 (<see cref="SeekWalk"/>), four times
    /// apart. The last covers the fastest change recorded off a radio's key-up (about 1500 ppm between two symbols) at under three deviations. What is known of the first rate widens
    /// with the square root of these, from 150 to 1200 ppm. The tables of M0LTE.OfdmFm#178 have a coarser and a finer bank beside this one.
    /// </summary>
    private static readonly double[] Walks = [1, 16, 256];

    /// <summary>The seeking filter's, the loosest: its delay moves only by its rate (jumps are what it looks for, so it need not allow for them).</summary>
    private const double SeekWalk = 4096;

    /// <summary>How much better a jump must explain a symbol before the seeking filter takes it, in natural log units: 160,000 to 1.</summary>
    private const double JumpPenalty = 12;

    /// <summary>How badly a symbol may fit where it is said to have jumped to, and the burst's middle symbol after it, against the opening's middle symbol: what the noise does, before what the rate smears (<see cref="SmearAllowed"/>).</summary>
    private const double JumpFit = 1.3;

    /// <summary>
    /// The seeking filter's rate, times this, is what it may be smearing by: the rate it has found trails one that is changing. Anything from 1.2 to 1.5 serves (M0LTE.OfdmFm#178).
    /// </summary>
    private const double SmearMargin = 1.5;

    /// <summary>The rate a symbol may be smearing by where it is said to have jumped to, when the filter cannot know its rate: the fastest a key-up has been recorded to turn, 1500 ppm.</summary>
    private const double JumpSmear = 1500e-6;

    /// <summary>Jumps a burst may have before the seeking filter is given up for it: samples are lost rarely, and a path that needs more is changing shape.</summary>
    private const int JumpsBelieved = 4;

    /// <summary>What measuring from the best of the delays tried can still add to its likelihood; less than this short of the penalty is not worth measuring.</summary>
    private const double JumpRefines = 3;

    /// <summary>
    /// Delays tried each way for a jump, a sixteenth of a turn of the payload's top tone apart (8 microseconds on the widest payload, 62 on the narrowest): a whole turn, which is six
    /// samples lost on the widest, and the 66 microseconds a symbol by which the recorded key-up clock turns round.
    /// </summary>
    private const int JumpSteps = 16;

    /// <summary>What a jump may do to the rate (about 600 ppm, squared).</summary>
    private const double JumpRate = 26e-6 * 26e-6;

    private const double SymbolSeconds = (double)BurstRenderer.SymbolSamples / BurstRenderer.SampleRate;

    private const double Ln2 = 0.69314718055994531;

    /// <summary>One filter of the bank: the clock it holds, the evidence for it, the symbol it is working on, and what it held before and after every symbol (delay, rate and their three covariances, five to a symbol).</summary>
    private sealed class ClockTrack
    {
        public double RateWalk;
        public double DelayWalk;
        public double CrossWalk;
        public bool Seeks;
        public int Jumps;
        public double Delay;
        public double Rate;
        public double P00;
        public double P01;
        public double P11;
        public double Evidence;

        // The symbol as this filter found it: its delay, how far that is from where it was expected, what the measurement is worth, its likelihood and how badly it fits.
        public double Tau;
        public double Moved;
        public double Worth;
        public double Trust;
        public double Likelihood;
        public double Misfit;
        public readonly double[] Re = new double[Carriers];
        public readonly double[] Im = new double[Carriers];
        public readonly double[] Forecast = new double[MaxSymbols * 5];
        public readonly double[] Filtered = new double[MaxSymbols * 5];
    }

    private readonly ClockTrack[] _tracks = [new(), new(), new(), new()];

    // The filters at work: the bank, or the steadiest one alone.
    private ReadOnlySpan<ClockTrack> Tracks => _tracks.AsSpan(0, Follower == PayloadFollower.Steady ? 1 : _tracks.Length);

    private readonly double[] _heldRe = new double[Carriers];
    private readonly double[] _heldIm = new double[Carriers];
    private readonly double[] _jumpCos = new double[Carriers];
    private readonly double[] _jumpSin = new double[Carriers];

    // How badly symbols fitted so far, in order of size: the chosen filter's (the opening's symbols and then the payload's), and the seeking filter's over the payload alone.
    private readonly double[] _misfits = new double[MaxSymbols];
    // The seeking filter's again with what its rate must have smeared taken off, which is what it is judged by.
    private readonly double[] _seekMisfits = new double[MaxSymbols];
    private readonly double[] _seekUnsmeared = new double[MaxSymbols];
    private int _misfitCount;
    private int _seekMisfitCount;
    private int _seekUnsmearedCount;
    private double _openingMisfit;
    private double _smear;
    private int _chosen;
    private double _jumpStep;
    private int _clockFirst;
    private int _clockEnd;
    private bool _clockFollowed;
    private bool _clockSmoothed;
    private bool _clockResampled;
    private double _clockAnchor;

    private void FollowClock(ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int k)
    {
        if (k == 0)
        {
            BeginClock();
        }
        else
        {
            foreach (ClockTrack t in Tracks)
            {
                t.Delay += t.Rate;
                t.P00 += (2 * t.P01) + t.P11 + t.DelayWalk;
                t.P01 += t.P11 + t.CrossWalk;
                t.P11 += t.RateWalk;
            }
        }

        bool isKnown = k < _known;
        int row = k * Carriers;
        rawRe = rawRe.Slice(row, Carriers);
        rawIm = rawIm.Slice(row, Carriers);
        double power = isKnown ? 0 : SymbolPower(rawRe, rawIm);
        if (k == 0)
        {
            _smear = Smear();
        }

        // Where a measurement starts. On a first pass, from where the filter expects the symbol. On a later one, from where the pass before put it, which is where it
        // was resampled to (nothing left in it): what is expected still pulls on the measurement for what it is worth, but the slope is taken near the answer.
        double applied = _applied[k] - _clockAnchor;
        double best = double.PositiveInfinity;
        foreach (ClockTrack t in Tracks)
        {
            double expected = t.Delay - applied;
            double start = _clockResampled ? 0 : expected;
            Measure(t, rawRe, rawIm, row, isKnown, expected, start, power);
            if (t.Seeks && !isKnown)
            {
                Seek(t, rawRe, rawIm, row, expected, start, power);
            }

            best = Math.Min(best, t.Misfit);
        }

        // A symbol that fits badly everywhere has something else on it, and one whose tones disagree more than the noise explains is worth less: either way it says as
        // much less about which filter is right. How far the tones agree is taken from the filter the symbol likes best: one that has lost the symbol cannot tell.
        double typical = Middle(_misfits, _misfitCount);
        ClockTrack liked = _tracks[0];
        foreach (ClockTrack t in Tracks)
        {
            liked = t.Likelihood > liked.Likelihood ? t : liked;
        }

        double trust = Math.Min(best > typical ? typical / best : 1, liked.Trust);
        bool cut = k < _firstWhole;
        if (cut)
        {
            // A symbol of a start that a key-up cut off (M0LTE.OfdmFm#133): there is nothing in it to time. The filters run on through it untouched.
            trust = 0;
            foreach (ClockTrack t in Tracks)
            {
                t.Moved = 0;
                t.Worth = 0;
            }
        }

        foreach (ClockTrack t in Tracks)
        {
            Take(t, k, trust);
        }

        _chosen = 0;
        for (int m = 1; m < Tracks.Length; m++)
        {
            if (Standing(_tracks[m]) > Standing(_tracks[_chosen]))
            {
                _chosen = m;
            }
        }

        ClockTrack chosen = _tracks[_chosen];
        if (!cut)
        {
            Insert(_misfits, ref _misfitCount, chosen.Misfit);
        }

        if (isKnown)
        {
            _openingMisfit = Middle(_misfits, _misfitCount);
        }
        else
        {
            ClockTrack seeker = Tracks[^1];
            Insert(_seekMisfits, ref _seekMisfitCount, seeker.Misfit);
            Insert(_seekUnsmeared, ref _seekUnsmearedCount, seeker.Misfit - SmearAllowed(SmearMargin * seeker.Rate / SymbolSeconds));
        }

        chosen.Re.AsSpan().CopyTo(_corrRe.AsSpan(row));
        chosen.Im.AsSpan().CopyTo(_corrIm.AsSpan(row));
        _miss[k] = CorrectedMiss(row, isKnown);
        _taus[k] = chosen.Tau;
        if (k == _known - 1)
        {
            // The opening is all here at once: each filter's delays over it again from the whole of it, so the first of them do not lag. The channel estimate was fitted
            // to these symbols, so the delays they have left average nothing: what the estimates average is taken off them and off the filter.
            foreach (ClockTrack t in Tracks)
            {
                double mean = SmoothBack(t, k, turn: false);
                for (int j = 0; j <= k; j++)
                {
                    t.Filtered[j * 5] -= mean;
                    t.Forecast[j * 5] -= mean;
                }

                t.Delay -= mean;
            }

            SmoothBack(chosen, k, turn: true);
        }
    }

    private void BeginClock()
    {
        ReadOnlySpan<double> applied = _applied.AsSpan(0, _known);
        double sum = 0;
        foreach (double a in applied)
        {
            sum += a;
        }

        _clockAnchor = sum / _known;
        _clockResampled = applied.ContainsAnyExcept(0.0);
        _chosen = 0;
        _misfitCount = 0;
        _seekMisfitCount = 0;
        _seekUnsmearedCount = 0;

        // The payload's own tones, from its loading: nothing is sent on the rest, and the noise estimate there says nothing about these.
        _clockFirst = _loading.AsSpan().IndexOfAnyExcept((byte)0);
        _clockEnd = _loading.AsSpan().LastIndexOfAnyExcept((byte)0) + 1;
        _jumpStep = 2 * Math.PI / 16 / TwoPiF[_clockEnd - 1];
        for (int c = 0; c < Carriers; c++)
        {
            (_jumpSin[c], _jumpCos[c]) = Math.SinCos(TwoPiF[c] * _jumpStep);
        }

        for (int m = 0; m < _tracks.Length; m++)
        {
            ClockTrack t = _tracks[m];
            t.Seeks = m == Walks.Length;
            double walk = t.Seeks ? SeekWalk : Walks[m];
            t.RateWalk = walk * SteadyWalk;

            // The seeking filter's delay is its rate added up, and a rate that wanders during a symbol moves the delay by a third of the variance and the two together by half.
            t.DelayWalk = t.RateWalk * (t.Seeks ? 1.0 / 3 : DelayShare);
            t.CrossWalk = t.Seeks ? t.RateWalk / 2 : 0;
            t.Jumps = 0;
            t.Delay = _applied[0] - _clockAnchor;
            t.Rate = 0;
            t.P00 = FirstDelayVariance;
            t.P01 = 0;
            t.P11 = SteadyRate * Math.Sqrt(walk);
            t.Evidence = 0;
        }
    }

    // Measures a symbol for one filter, starting `start` from where it was resampled to: each step moves it to where its own likelihood and what the filter expected agree,
    // the two weighed by what each is worth.
    private void Measure(ClockTrack t, ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int row, bool isKnown, double expected, double start, double power)
    {
        rawRe.CopyTo(_yRe);
        rawIm.CopyTo(_yIm);
        double tau = start;
        double moved = start - expected;
        double worth = 0;
        double trust = 1;
        if (tau != 0)
        {
            Rotate(tau);
        }

        for (int measurement = 0; measurement < ClockMeasurements; measurement++)
        {
            Slope(row, isKnown, out double slope, out double curvature, out double scatter);
            double step = double.NaN;
            if (curvature > 0)
            {
                trust = scatter > curvature ? curvature / scatter : 1;
                worth = curvature * trust;
                step = ((slope * trust) - (moved / t.P00)) / (worth + (1 / t.P00));
            }
            else if (curvature <= 0 && !double.IsNaN(slope))
            {
                worth = 0;
                step = -moved;
            }

            Rotate(step);
            tau += step;
            moved += step;
        }

        (t.Tau, t.Moved, t.Worth, t.Trust) = (tau, moved, worth, trust);
        if (isKnown)
        {
            Known(row, out t.Likelihood, out t.Misfit);
        }
        else
        {
            t.Likelihood = Likelihood();
            t.Misfit = (power - t.Likelihood - (Axes * Ln2)) / (_clockEnd - _clockFirst);
        }

        _yRe.AsSpan().CopyTo(t.Re);
        _yIm.AsSpan().CopyTo(t.Im);
    }

    // The filter after its measurement: the delay moved, the rate by its share of the move, both known better by what the measurement was worth, and the evidence by how
    // likely the symbol was where it was found, less how far that was from what was expected and what being free to go there cost.
    private static void Take(ClockTrack t, int k, double trust)
    {
        Span<double> forecast = t.Forecast.AsSpan(k * 5, 5);
        (forecast[0], forecast[1], forecast[2], forecast[3], forecast[4]) = (t.Delay, t.Rate, t.P00, t.P01, t.P11);
        t.Evidence += (trust * t.Likelihood) - (t.Moved * t.Moved / (2 * t.P00)) - (0.5 * Math.Log(1 + (t.P00 * t.Worth)));
        double after = 1 / (t.Worth + (1 / t.P00));
        double kept = after / t.P00;
        t.Delay += t.Moved;
        t.Rate += t.P01 / t.P00 * t.Moved;
        t.P11 = Math.Max(t.P11 - (t.P01 * t.P01 / t.P00 * (1 - kept)), 0);
        t.P01 *= kept;
        t.P00 = after;
        Span<double> filtered = t.Filtered.AsSpan(k * 5, 5);
        (filtered[0], filtered[1], filtered[2], filtered[3], filtered[4]) = (t.Delay, t.Rate, t.P00, t.P01, t.P11);
    }

    // A filter's evidence. The seeking one does not stand once it has had to look more often than samples are lost, nor while the burst as it follows it does not fit as the
    // opening did, but for what its rate smears: the path is changing shape, and only delay is followed here.
    private double Standing(ClockTrack t) =>
        t.Seeks && (t.Jumps > JumpsBelieved || (_seekUnsmearedCount > 0 && Middle(_seekUnsmeared, _seekUnsmearedCount) > JumpFit * _openingMisfit)) ? double.NegativeInfinity : t.Evidence;

    // How much worse a symbol fits for being read by a clock this fast (seconds a second). The delay runs on through the symbol, and only its middle can be put right: a tone
    // is spread by its turn over the symbol, squared, over twelve, as a share of its own power. The misfit is counted in the noise, so this grows with the signal as the smear does;
    // a limit in the noise alone would bar the right filter from a strong burst.
    private double SmearAllowed(double rate) => JumpFit * _smear * rate * rate;

    // What a clock one second a second out would smear, the mean over the payload's tones, in units of the noise.
    private double Smear()
    {
        const double Window = (double)BurstRenderer.FftSize / BurstRenderer.SampleRate;
        double points = _followScale * _followScale * (_followQuadrature ? 2 : 1);
        double sum = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double turn = TwoPiF[c] * Window;
            sum += points / (2 * _sigma2[c]) * turn * turn / 12;
        }

        return sum / (_clockEnd - _clockFirst);
    }

    // Whether the clock jumped at this symbol, for the seeking filter. The measurement only climbs from where it starts, so the symbol's likelihood is also taken over delays
    // about there, a turn of the top tone each way. Where one explains the symbol better by more than JumpPenalty, and as well as the opening was explained, the filter
    // goes there with little held about the delay and the rate, and pays the penalty in its evidence.
    private void Seek(ClockTrack t, ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int row, double expected, double start, double power)
    {
        // A jump that is believed makes the symbol fit better by the penalty, and it can hardly come to fit better than this burst's symbols do: one that is not
        // worse than the middle one by half of that is not worth looking about for.
        if (t.Jumps > JumpsBelieved
            || (_seekMisfitCount > 0 && (t.Misfit - Middle(_seekMisfits, _seekMisfitCount)) * (_clockEnd - _clockFirst) < JumpPenalty / 2))
        {
            return;
        }

        rawRe.CopyTo(_yRe);
        rawIm.CopyTo(_yIm);
        double from = start - (JumpSteps * _jumpStep);
        Rotate(from);
        double top = double.NegativeInfinity;
        int pick = 0;
        for (int i = 0; i <= 2 * JumpSteps; i++)
        {
            double likelihood = Likelihood();
            if (likelihood > top)
            {
                top = likelihood;
                pick = i;
            }

            for (int c = 0; c < Carriers; c++)
            {
                double r = (_yRe[c] * _jumpCos[c]) - (_yIm[c] * _jumpSin[c]);
                _yIm[c] = (_yRe[c] * _jumpSin[c]) + (_yIm[c] * _jumpCos[c]);
                _yRe[c] = r;
            }
        }

        double here = t.Likelihood - (t.Moved * t.Moved / (2 * t.P00));
        if (!(top + JumpRefines - here > JumpPenalty))
        {
            return;
        }

        (double tau, double moved, double worth, double trust, double likely, double misfit, double p00, double p11) = (t.Tau, t.Moved, t.Worth, t.Trust, t.Likelihood, t.Misfit, t.P00, t.P11);
        t.Re.AsSpan().CopyTo(_heldRe);
        t.Im.AsSpan().CopyTo(_heldIm);
        double reach = JumpSteps * _jumpStep;
        t.P00 += reach * reach / 3;
        t.P11 += JumpRate;
        Measure(t, rawRe, rawIm, row, false, expected, from + (pick * _jumpStep), power);
        if ((t.Likelihood - (t.Moved * t.Moved / (2 * t.P00)) - here) * t.Trust > JumpPenalty && t.Misfit <= (JumpFit * _openingMisfit) + SmearAllowed(JumpSmear))
        {
            t.Jumps++;
            t.Evidence -= JumpPenalty;
            return;
        }

        (t.Tau, t.Moved, t.Worth, t.Trust, t.Likelihood, t.Misfit, t.P00, t.P11) = (tau, moved, worth, trust, likely, misfit, p00, p11);
        _heldRe.AsSpan().CopyTo(t.Re);
        _heldIm.AsSpan().CopyTo(t.Im);
    }

    /// <summary>
    /// Once every symbol has been followed, on the pass that is kept: each symbol's delay again from the whole burst by the filter the burst chose (what the later
    /// symbols say of the clock carried back to the earlier ones), and each symbol turned to it. Does nothing a second time, and
    /// nothing on a payload the clock filters do not follow.
    /// </summary>
    internal void SmoothClock()
    {
        if (!_clockFollowed || _clockSmoothed || !_followed)
        {
            return;
        }

        _clockSmoothed = true;
        SmoothBack(_tracks[_chosen], _total - 1, turn: true);
    }

    // The fixed-interval smoother over symbols 0 to last of one filter: from the last symbol's state back, each symbol's delay corrected by what the symbols after it found.
    // With `turn`, each corrected symbol is turned to its smoothed delay and its miss taken again. Returns the mean of the delays the symbols have left.
    private double SmoothBack(ClockTrack t, int last, bool turn)
    {
        double delay = t.Filtered[last * 5];
        double rate = t.Filtered[(last * 5) + 1];
        double sum = 0;
        for (int k = last; k >= 0; k--)
        {
            if (k < last)
            {
                ReadOnlySpan<double> f = t.Filtered.AsSpan(k * 5, 5);
                ReadOnlySpan<double> p = t.Forecast.AsSpan((k + 1) * 5, 5);
                double det = (p[2] * p[4]) - (p[3] * p[3]);
                if (det > 0)
                {
                    // The filtered covariance carried one symbol on, times the inverse of the forecast's.
                    double a00 = f[2] + f[3];
                    double a10 = f[3] + f[4];
                    double dDelay = delay - p[0];
                    double dRate = rate - p[1];
                    delay = f[0] + (((a00 * p[4]) - (f[3] * p[3])) / det * dDelay) + (((f[3] * p[2]) - (a00 * p[3])) / det * dRate);
                    rate = f[1] + (((a10 * p[4]) - (f[4] * p[3])) / det * dDelay) + (((f[4] * p[2]) - (a10 * p[3])) / det * dRate);
                }
                else
                {
                    delay = f[0];
                    rate = f[1];
                }
            }

            double left = delay - (_applied[k] - _clockAnchor);
            sum += left;
            if (turn)
            {
                int row = k * Carriers;
                TurnCorrected(row, left - _taus[k]);
                _miss[k] = CorrectedMiss(row, k < _known);
                _taus[k] = left;
            }
        }

        return sum / (last + 1);
    }

    private static double Middle(double[] sorted, int count) => count == 0 ? 1 : sorted[count / 2];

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

    // Axes that carry the payload's points: one a tone on BPSK, two on QPSK.
    private int Axes => (_followQuadrature ? 2 : 1) * (_clockEnd - _clockFirst);

    // The part of a payload symbol's likelihood that its delay does not change: its own power and its points', in units of the noise.
    private double SymbolPower(ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm)
    {
        double points = _followScale * _followScale * (_followQuadrature ? 2 : 1);
        double sum = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double heard = ((rawRe[c] * rawRe[c]) + (rawIm[c] * rawIm[c])) * ((_hinvRe[c] * _hinvRe[c]) + (_hinvIm[c] * _hinvIm[c]));
            sum += (heard + points) / (2 * _sigma2[c]);
        }

        return sum;
    }

    // The working symbol's log-likelihood as it stands, to a constant that does not change with its delay.
    private double Likelihood()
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

    // The same for a symbol of the opening, whose points are known, and how badly it fits them: one for a symbol with nothing on it but the noise expected.
    private void Known(int row, out double likelihood, out double misfit)
    {
        double along = 0;
        double miss = 0;
        for (int c = _clockFirst; c < _clockEnd; c++)
        {
            double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
            double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
            double mr = _knownRe[row + c];
            double mi = _knownIm[row + c];
            along += ((zr * mr) + (zi * mi)) / _sigma2[c];
            miss += (((zr - mr) * (zr - mr)) + ((zi - mi) * (zi - mi))) / (2 * _sigma2[c]);
        }

        likelihood = along;
        misfit = miss / (_clockEnd - _clockFirst);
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
