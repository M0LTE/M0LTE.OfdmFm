using System.Diagnostics;

namespace M0LTE.OfdmFm;

/// <summary>
/// Receives a burst from a far station whose sample clock is not ours, following the clock through the burst: the prototype's
/// <c>modem.receive_tracked(resample, design, None, tracker=lab.track)</c> as the station calls it (<c>passes=8</c>,
/// <c>least=3</c>, <c>settle=2e-6</c>, <c>repair=False</c>, <c>fine_passes=3</c>), over <see cref="PayloadReceiver"/>,
/// <see cref="DelayResampler"/> and <see cref="BlockTracker"/>.
/// </summary>
/// <remarks>
/// <para>Each pass resamples the capture along the delay curve found so far (none at first), receives it, and takes each symbol's
/// delay from the receiver. The loop stops when no symbol moved by more than 2 microseconds after at least three passes, or at
/// the eighth; until then a three-point median of the symbols' delays is added to the curve. When the payload's constellation is
/// denser than QPSK a fine track follows: the burst is rebuilt from the decided symbols, the resampled capture is measured
/// against it in blocks a few milliseconds apart, and the capture is received again along the refined curve, up to three times; a
/// correction spanning more than 60 microseconds is not believed (the round is dropped and the loop ends), one under 0.3
/// microseconds ends it.</para>
/// <para>Where the prototype receives a trial and then drops it for spanning too much, this receives nothing: the result is the
/// same (the earlier receive stays the receiver's last), the pass is counted all the same.</para>
/// <para>The resampled capture is rounded to float for the receiver, which reads floats. One instance per receiver; not
/// thread-safe. Every buffer for the longest burst is allocated by the constructor, so a call allocates nothing once the code
/// plans for the burst's shape are cached.</para>
/// </remarks>
public sealed class TrackedReceiver
{
    /// <summary>The most passes of the per-symbol loop.</summary>
    internal const int MaxSymbolPasses = 8;

    /// <summary>The most passes of the relaxed second attempt, run only when the first does not settle (see <see cref="Receive"/>).</summary>
    internal const int RecoveryPasses = 24;

    /// <summary>The share of the residual each pass of the relaxed second attempt takes.</summary>
    internal const double RecoveryRelaxation = 0.5;

    /// <summary>The fewest passes of the per-symbol loop before it may stop.</summary>
    internal const int LeastSymbolPasses = 3;

    /// <summary>The most rounds of the fine track.</summary>
    internal const int MaxFinePasses = 3;

    private const int Carriers = BurstRenderer.Carriers;
    private const int SymbolSamples = BurstRenderer.SymbolSamples;
    private const int Lead = BurstRenderer.DefaultLeadSamples;
    private const int MaxSymbols = 9 + StandardFormats.MaxSymbols;
    private const int MaxSamples = Lead + (MaxSymbols * SymbolSamples);
    private const double Settle = 2e-6;
    private const double Believable = 60e-6;
    private const double Converged = 0.3e-6;

    private static readonly string[] FineRoundNames = ["fine round 1", "fine round 2", "fine round 3"];

    private readonly PayloadReceiver _receiver = new();
    private readonly BlockTracker _tracker = new(MaxSamples);
    private readonly DelayResampler.CoarseResampleJob _resampleJob = new();
    private readonly BurstTransformJob _referenceTransformJob = new();
    private readonly float[] _wave = new float[MaxSamples];
    private readonly double[] _reference = new double[MaxSamples];
    private readonly double[] _gridRe = new double[MaxSymbols * Carriers];
    private readonly double[] _gridIm = new double[MaxSymbols * Carriers];
    private readonly double[] _body = new double[MaxSymbols * SymbolSamples];
    private readonly double[] _fftRe = new double[BurstRenderer.FftSize];
    private readonly double[] _fftIm = new double[BurstRenderer.FftSize];
    private readonly byte[] _loading = new byte[Carriers];
    private readonly byte[] _headerCoded = new byte[666];
    private readonly double[] _times = new double[MaxSymbols];
    private readonly double[] _curve = new double[MaxSymbols];
    private readonly double[] _knots;
    private readonly double[] _along;
    private readonly double[] _fineTimes;
    private readonly double[] _fineTau;
    private readonly double[] _trial;

    private bool _valid;
    private int _symbols;
    private int _passes;
    private int _symbolPasses;
    private bool _fineRan;
    private int _knotCount;
    private long[]? _stageTicks;
    private long _stageMark;
    private string _firstCheckStage = "none";

    /// <summary>When set (by the slice 1 benchmark), each receive adds the stopwatch ticks of each <see cref="ReceiveStage"/> to this array. Null (the default) times nothing.</summary>
    internal long[]? StageTicks
    {
        get => _stageTicks;
        set
        {
            _stageTicks = value;
            _receiver.StageTicks = value;
        }
    }

    /// <summary>When set, the fine track's block tracker adds its eight phase timings to this array (see <see cref="BlockTracker.PhaseTicks"/>).</summary>
    internal long[]? TrackerPhaseTicks
    {
        get => _tracker.PhaseTicks;
        set => _tracker.PhaseTicks = value;
    }

    /// <summary>When set, each accepted call records its per-round outcomes here (cleared at the start of the call), for the per-round outcome dump.</summary>
    internal List<RoundOutcome>? RoundLog { get; set; }

    /// <summary>The first stage at which the last accepted call's check passed: none, symbol loop, symbol loop recovery, symbol loop rerun, or fine round 1 to 3.</summary>
    internal string FirstCheckStage => _firstCheckStage;

    /// <summary>Path measurements run on the underlying receiver since this receiver was made, for tests of the measure-once path.</summary>
    internal int MeasureCalls => _receiver.MeasureCalls;

    private void BeginStage()
    {
        if (_stageTicks is not null)
        {
            _stageMark = Stopwatch.GetTimestamp();
        }
    }

    private void MarkStage(ReceiveStage stage)
    {
        if (_stageTicks is { } ticks)
        {
            long now = Stopwatch.GetTimestamp();
            ticks[(int)stage] += now - _stageMark;
            _stageMark = now;
        }
    }

    /// <summary>Makes a receiver, with every buffer for the longest burst.</summary>
    public TrackedReceiver()
    {
        PoolScratch.Prepare();
        int blocks = _tracker.MaxBlocks;
        _knots = new double[blocks];
        _along = new double[blocks];
        _fineTimes = new double[blocks];
        _fineTau = new double[blocks];
        _trial = new double[blocks];
    }

    /// <summary>Whether the last call computed anything (it was accepted).</summary>
    public bool HasResult => _valid;

    /// <summary>Receives passes the last call made: the per-symbol passes, then one for each round of the fine track that was begun (a round dropped for spanning too much counts).</summary>
    public int Passes => _valid ? _passes : 0;

    /// <summary>Passes of the per-symbol loop alone.</summary>
    public int SymbolPasses => _valid ? _symbolPasses : 0;

    /// <summary>Whether the fine track ran: the payload's constellation is denser than QPSK.</summary>
    public bool FineTrackRan => _valid && _fineRan;

    /// <summary>The delay curve the per-symbol loop settled on, one value for each symbol (the opening's first) in seconds: the capture was resampled along it, and a positive value reads the capture later.</summary>
    internal ReadOnlySpan<double> Curve => _valid ? _curve.AsSpan(0, _symbols) : default;

    /// <summary>The knots (seconds from the burst's first sample) of the curve the fine track ended on: the last round it believed, or the symbols' own times when it believed none. Empty when it did not run.</summary>
    internal ReadOnlySpan<double> FineKnots => _valid && _fineRan ? _knots.AsSpan(0, _knotCount) : default;

    /// <summary>The delay at each of <see cref="FineKnots"/>, in seconds.</summary>
    internal ReadOnlySpan<double> FineDelays => _valid && _fineRan ? _along.AsSpan(0, _knotCount) : default;

    /// <summary>The underlying receiver's per-symbol delays from the last receive, in seconds (what remained to take out of the final resample).</summary>
    internal ReadOnlySpan<double> Delays => _receiver.Delays;

    /// <summary>Each symbol's miss from the last receive; see <see cref="PayloadReceiver.Miss"/>.</summary>
    internal ReadOnlySpan<double> Miss => _receiver.Miss;

    /// <summary>Symbols the burst's opening has; see <see cref="PayloadReceiver.KnownSymbols"/>.</summary>
    public int KnownSymbols => _receiver.KnownSymbols;

    /// <summary>The measured quality of the path on each of 333 carriers when the last check passed; see <see cref="PayloadReceiver.Quality"/>.</summary>
    public ReadOnlySpan<double> Quality => _receiver.Quality;

    /// <summary>Whether the last burst's quality collapsed part-way; see <see cref="PayloadReceiver.Sudden"/>.</summary>
    public bool Sudden => _receiver.Sudden;

    /// <summary>The carriers the tone guard raised the noise estimate on in the last receive.</summary>
    public int GuardedCarriers => _receiver.GuardedCarriers;

    /// <summary>The decided symbols' real parts from the last receive; see <see cref="PayloadReceiver.DecidedReal"/>.</summary>
    internal ReadOnlySpan<double> DecidedReal => _receiver.DecidedReal;

    /// <summary>The decided symbols' imaginary parts from the last receive.</summary>
    internal ReadOnlySpan<double> DecidedImaginary => _receiver.DecidedImaginary;

    /// <summary>The quality from a burst's opening alone, for a burst whose payload failed; see <see cref="PayloadReceiver.MeasureOpening(ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte}, Span{double})"/>. Does not disturb the last receive's results.</summary>
    internal bool MeasureOpening(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<double> quality) =>
        _receiver.MeasureOpening(capture, start, header, headerBits, quality);

    /// <summary>
    /// Receives the burst whose first training sample is <paramref name="start"/> in the capture, which must hold
    /// <see cref="PayloadReceiver.SamplesNeeded"/> samples from there (the burst's own; what lies before it and after it is read
    /// where the delays reach, and the capture's first and last samples stand for what lies beyond them). Arguments and result as
    /// <see cref="PayloadReceiver.Receive"/>, for the last receive of the loop.
    /// </summary>
    /// <exception cref="ArgumentException">The header's bits are fewer than 51, or the payload span is smaller than <see cref="PayloadReceiver.PayloadRoom"/>.</exception>
    public PayloadReceiveResult Receive(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload)
    {
        _valid = false;
        RoundLog?.Clear();
        _firstCheckStage = "none";
        int need = PayloadReceiver.SamplesNeeded(header);
        if (need < 0)
        {
            return _receiver.Receive(capture, start, header, headerBits, payload);
        }

        if (start < 0 || capture.Length - start < need)
        {
            // Refused as the receiver refuses it (it also clears its own last result and checks the arguments).
            _receiver.StageContext = 0;
            return _receiver.Receive(capture, -1, header, headerBits, payload);
        }

        FormatSpec spec = StandardFormats.Describe(header.Format);
        int n = need / SymbolSamples;
        int length = Lead + need;
        int at = start - Lead;
        for (int i = 0; i < n; i++)
        {
            _times[i] = ((i * SymbolSamples) + (SymbolSamples / 2.0)) / BurstRenderer.SampleRate;
        }

        PayloadReceiveResult result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, MaxSymbolPasses, attempt: 1, recovery: false, out bool settled, out bool drifting, out int passes);
        RecordLoopCheck(1, result.CheckPassed);

        // Each pass's residual is measured by a ladder of +/-10 us (PayloadReceiver.Follow). A far clock moving faster than
        // that pins the ladder at its ends, so the loop leans on its extrapolation of the drift and does not settle: the
        // curve runs away and the payload fails. The first pass says whether the clock is moving: with no curve applied yet,
        // a clock that moves leaves a residual that climbs steadily in one direction past the ladder's reach, where noise
        // leaves it scattered. A second attempt takes each pass's step relaxed and capped at what the tracker already calls a
        // believable correction, which converges. It runs only where the clock was seen to move, and only where it decodes,
        // so a steady clock and a burst too weak to read are both untouched.
        if (!settled && drifting && !result.CheckPassed)
        {
            int first = passes;
            PayloadReceiveResult recovered = SymbolLoop(capture, at, length, n, header, headerBits, payload, RecoveryRelaxation, Believable, RecoveryPasses, attempt: 2, recovery: true, out _, out _, out int more);
            RecordLoopCheck(2, recovered.CheckPassed);
            if (recovered.CheckPassed)
            {
                result = recovered;
                passes = first + more;
            }
            else
            {
                // Nothing gained: run the first attempt again so its curve and the receiver's state are the ones left behind.
                result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, MaxSymbolPasses, attempt: 3, recovery: true, out _, out _, out passes);
                RecordLoopCheck(3, result.CheckPassed);
            }
        }

        _symbols = n;
        _symbolPasses = passes;
        _fineRan = spec.ConstellationBits > 2;
        _knotCount = n;
        if (_fineRan)
        {
            _times.AsSpan(0, n).CopyTo(_knots);
            _curve.AsSpan(0, n).CopyTo(_along);
            bool waveAlong = false;
            for (int round = 0; round < MaxFinePasses; round++)
            {
                BeginStage();
                BuildReference(header, headerBits, spec, n);
                MarkStage(ReceiveStage.FineReference);

                // After a round that went on, the capture is already resampled along the knots it left.
                if (!waveAlong)
                {
                    BeginStage();
                    DelayResampler.ResampleCoarse(capture, at, length, _knots.AsSpan(0, _knotCount), _along.AsSpan(0, _knotCount), Lead, _wave, _resampleJob);
                    MarkStage(ReceiveStage.FineResample);
                }

                int m = _tracker.Track(_wave.AsSpan(0, length), _reference.AsSpan(0, length), _fineTimes, _fineTau);
                passes++;
                if (m == 0)
                {
                    RecordFineRound(round + 1, 0, 0, true, false, false, 0);
                    break;
                }

                double low = _fineTau[0];
                double high = _fineTau[0];
                int segment = 0;
                for (int i = 0; i < m; i++)
                {
                    low = Math.Min(low, _fineTau[i]);
                    high = Math.Max(high, _fineTau[i]);
                    _trial[i] = DelayResampler.Interpolate(_fineTimes[i], _knots.AsSpan(0, _knotCount), _along.AsSpan(0, _knotCount), ref segment) + _fineTau[i];
                }

                double ptp = high - low;
                if (ptp > Believable)
                {
                    RecordFineRound(round + 1, m, ptp, false, false, false, 0);
                    break;
                }

                BeginStage();
                DelayResampler.ResampleCoarse(capture, at, length, _fineTimes.AsSpan(0, m), _trial.AsSpan(0, m), Lead, _wave, _resampleJob);
                MarkStage(ReceiveStage.FineResample);
                _receiver.StageContext = 2;
                result = _receiver.ReceiveDeferred(_wave.AsSpan(0, length), Lead, header, headerBits, payload);
                RecordFineRound(round + 1, m, ptp, true, true, result.CheckPassed, _receiver.LastUnsatisfiedBlocks);
                _fineTimes.AsSpan(0, m).CopyTo(_knots);
                _trial.AsSpan(0, m).CopyTo(_along);
                _knotCount = m;
                waveAlong = true;
                if (ptp < Converged)
                {
                    break;
                }
            }
        }

        if (result.CheckPassed)
        {
            _receiver.MeasurePending();
        }

        _passes = passes;
        _valid = true;
        return result;
    }

    private void RecordLoopCheck(int attempt, bool passed)
    {
        if (RoundLog is { } rounds)
        {
            rounds.Add(new RoundOutcome(RoundKind.SymbolLoopCheck, attempt, 0, 0, false, 0, true, 0, true, passed, _receiver.LastUnsatisfiedBlocks));
        }

        if (passed && _firstCheckStage == "none")
        {
            _firstCheckStage = attempt switch { 1 => "symbol loop", 2 => "symbol loop recovery", _ => "symbol loop rerun" };
        }
    }

    private void RecordFineRound(int round, int blocks, double span, bool believed, bool checkRan, bool passed, int unsatisfied)
    {
        if (RoundLog is { } rounds)
        {
            rounds.Add(new RoundOutcome(RoundKind.FineRound, 0, round, 0, false, span, believed, blocks, checkRan, passed, unsatisfied));
        }

        if (passed && _firstCheckStage == "none")
        {
            _firstCheckStage = FineRoundNames[round - 1];
        }
    }

    // The per-symbol loop: resample the capture along the curve, take each symbol's residual delay, and move the curve by
    // it (the median of three, a symbol that stands apart from both neighbours pulled back), until no symbol moves more
    // than Settle after three passes or the passes run out. The payload is read once, from the last pass's capture.
    // `relaxation` scales each pass's step and `cap` bounds it (samples give way to seconds): with 1 and infinity this is
    // the loop as it always was, and a pinned ladder cannot run the curve away.
    private PayloadReceiveResult SymbolLoop(ReadOnlySpan<float> capture, int at, int length, int n, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload, double relaxation, double cap, int maxPasses, int attempt, bool recovery, out bool settled, out bool drifting, out int passes)
    {
        _curve.AsSpan(0, n).Clear();
        PayloadReceiveResult result = default;
        settled = false;
        drifting = false;
        passes = 0;
        int stageContext = recovery ? 1 : 0;
        ReceiveStage resampleStage = recovery ? ReceiveStage.RecoveryResample : ReceiveStage.SymbolResample;
        _receiver.StageContext = stageContext;
        for (int p = 0; p < maxPasses; p++)
        {
            BeginStage();
            if (IsZero(_curve.AsSpan(0, n)))
            {
                // A zero curve is a pure copy: the sinc's only non-zero tap is its centre, which is 1.
                DelayResampler.Copy(capture, at, length, _wave);
            }
            else
            {
                // The residual goes to the ladder, which takes out a fraction of a sample; a shorter kernel is enough for
                // that, here and in the fine track.
                DelayResampler.ResampleCoarse(capture, at, length, _times.AsSpan(0, n), _curve.AsSpan(0, n), Lead, _wave, _resampleJob);
            }

            MarkStage(resampleStage);
            _receiver.Prepare(_wave.AsSpan(0, length), Lead, header, headerBits, payload.Length);
            passes = p + 1;
            ReadOnlySpan<double> tau = _receiver.FollowedDelays;
            if (p == 0)
            {
                drifting = Climbs(tau);
            }
            double largest = 0;
            for (int i = 0; i < n; i++)
            {
                largest = Math.Max(largest, Math.Abs(tau[i]));
            }

            bool last = p == maxPasses - 1;
            bool converged = p >= LeastSymbolPasses - 1 && largest < Settle;
            if (converged)
            {
                settled = true;
                last = true;
            }

            RoundLog?.Add(new RoundOutcome(RoundKind.SymbolPass, attempt, p + 1, largest, converged, 0, true, 0, false, false, 0));

            if (last)
            {
                result = _receiver.FinishDeferred(header, payload);
                for (int i = 0; i < n; i++)
                {
                    _curve[i] += Capped(tau[i], relaxation, cap);
                }

                break;
            }

            for (int i = 0; i < n; i++)
            {
                double a = tau[Math.Max(i - 1, 0)];
                double b = tau[i];
                double c = tau[Math.Min(i + 1, n - 1)];
                _curve[i] += Capped(Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c)), relaxation, cap);
            }
        }

        return result;
    }

    // Whether the first pass's residual says the far clock moved during the burst: it climbs (or falls) steadily and ends
    // far past the ladder's reach, which the ladder could not take out. Noise leaves the residual scattered; a steady clock
    // leaves it flat. Nine steps in ten must share the net direction, and the net must exceed forty times the ladder's
    // half-reach (PayloadReceiver's ladder is +/-10 us). A clock moving faster than the ladder can follow leaves several
    // times that: on the bench recording (packet-net/pdn-soundmodem#981) the first pass climbs 2.2 ms at every step, where
    // noise on a burst at the threshold scatters inside 0.2 ms.
    internal static bool Climbs(ReadOnlySpan<double> residual)
    {
        const double LadderReach = 10e-6;
        const double LeastClimb = 40 * LadderReach;
        if (residual.Length < 8)
        {
            return false;
        }

        double net = residual[^1] - residual[0];
        if (Math.Abs(net) < LeastClimb)
        {
            return false;
        }

        int same = 0;
        int steps = 0;
        for (int i = 1; i < residual.Length; i++)
        {
            double move = residual[i] - residual[i - 1];
            if (move != 0)
            {
                steps++;
                if ((move > 0) == (net > 0))
                {
                    same++;
                }
            }
        }

        return steps >= 8 && same * 10 >= steps * 9;
    }

    private static bool IsZero(ReadOnlySpan<double> curve)
    {
        for (int i = 0; i < curve.Length; i++)
        {
            if (curve[i] != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static double Capped(double value, double relaxation, double cap)
    {
        double v = value * relaxation;
        return v > cap ? cap : v < -cap ? -cap : v;
    }

    // The burst rebuilt from the known opening and the last receive's decided symbols, behind the lead-in's silence.
    private void BuildReference(in BurstHeader header, ReadOnlySpan<byte> headerBits, FormatSpec spec, int n)
    {
        FormatOpening opening = spec.Opening;
        int band = HeaderReader.OpeningCarriers(opening);
        int known = _receiver.KnownSymbols;
        double gain = Math.Sqrt((double)spec.Carriers / band);
        BurstGrid.BuildOpening(opening, headerBits, gain, _gridRe, _gridIm, _loading, _headerCoded);
        _receiver.DecidedReal.CopyTo(_gridRe.AsSpan(known * Carriers));
        _receiver.DecidedImaginary.CopyTo(_gridIm.AsSpan(known * Carriers));
        BurstGrid.TransformParallel(_gridRe, _gridIm, n, _fftRe, _fftIm, _body, _referenceTransformJob);
        _reference.AsSpan(0, Lead).Clear();
        _body.AsSpan(0, n * SymbolSamples).CopyTo(_reference.AsSpan(Lead));
    }
}
