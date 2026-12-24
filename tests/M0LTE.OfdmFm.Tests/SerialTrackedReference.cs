using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The pre-pipeline TrackedReceiver symbol loop and fine track, kept as a test-only serial reference to compare streamed
/// and one-shot receives against.
/// </summary>
internal sealed class SerialTrackedReference
{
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

    // What follows the timing in this attempt, and whether the clock filters did in the burst's first.
    private PayloadFollower _follower;
    private bool _streamClock;
    private bool _valid;
    private int _symbols;
    private int _passes;
    private int _symbolPasses;
    private bool _fineRan;
    private int _knotCount;
    private string _firstCheckStage = "none";

    internal List<RoundOutcome>? RoundLog { get; set; }

    internal List<PassResiduals>? PassLog { get; set; }

    internal string FirstCheckStage => _firstCheckStage;

    internal int MeasureCalls => _receiver.MeasureCalls;

    internal SerialTrackedReference()
    {
        int blocks = _tracker.MaxBlocks;
        _knots = new double[blocks];
        _along = new double[blocks];
        _fineTimes = new double[blocks];
        _fineTau = new double[blocks];
        _trial = new double[blocks];
    }

    public bool HasResult => _valid;

    public int Passes => _valid ? _passes : 0;

    public int SymbolPasses => _valid ? _symbolPasses : 0;

    public bool FineTrackRan => _valid && _fineRan;

    internal ReadOnlySpan<double> Curve => _valid ? _curve.AsSpan(0, _symbols) : default;

    internal ReadOnlySpan<double> FineKnots => _valid && _fineRan ? _knots.AsSpan(0, _knotCount) : default;

    internal ReadOnlySpan<double> FineDelays => _valid && _fineRan ? _along.AsSpan(0, _knotCount) : default;

    internal ReadOnlySpan<double> Delays => _receiver.Delays;

    internal ReadOnlySpan<double> Miss => _receiver.Miss;

    public int KnownSymbols => _receiver.KnownSymbols;

    public ReadOnlySpan<double> Quality => _receiver.Quality;

    public bool Sudden => _receiver.Sudden;

    public int GuardedCarriers => _receiver.GuardedCarriers;

    internal ReadOnlySpan<double> DecidedReal => _receiver.DecidedReal;

    internal ReadOnlySpan<double> DecidedImaginary => _receiver.DecidedImaginary;

    public PayloadReceiveResult Receive(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload)
    {
        _valid = false;
        RoundLog?.Clear();
        PassLog?.Clear();
        _firstCheckStage = "none";
        int need = PayloadReceiver.SamplesNeeded(header);
        if (need < 0)
        {
            return _receiver.Receive(capture, start, header, headerBits, payload);
        }

        if (start < 0 || capture.Length - start < need)
        {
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

        _streamClock = spec.ConstellationBits <= PayloadPass.ClockFollowedBits;
        _follower = _streamClock ? PayloadFollower.Bank : PayloadFollower.Old;
        PayloadReceiveResult result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 1, recovery: false, out bool settled, out bool drifting, out int passes);
        RecordLoopCheck(1, result.CheckPassed);
        if (_streamClock && !result.CheckPassed)
        {
            // The last resorts: the steadiest filter alone, then the prototype's follower, its own recovery included. When none decodes, the first attempt is made again (it is the same every time) and stands.
            int total = passes;
            _follower = PayloadFollower.Steady;
            result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 2, recovery: true, out _, out _, out passes);
            RecordLoopCheck(2, result.CheckPassed);
            total += passes;
            if (!result.CheckPassed)
            {
                _follower = PayloadFollower.Old;
                result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 3, recovery: true, out settled, out drifting, out passes);
                RecordLoopCheck(3, result.CheckPassed);
                total += passes;
                if (!settled && drifting && !result.CheckPassed)
                {
                    result = SymbolLoop(capture, at, length, n, header, headerBits, payload, TrackedReceiver.RecoveryRelaxation, Believable, TrackedReceiver.RecoveryPasses, attempt: 4, recovery: true, out _, out _, out passes);
                    RecordLoopCheck(4, result.CheckPassed);
                    total += passes;
                    if (!result.CheckPassed)
                    {
                        result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 5, recovery: true, out _, out _, out passes);
                        RecordLoopCheck(5, result.CheckPassed);
                        total += passes;
                    }
                }
            }

            if (!result.CheckPassed)
            {
                (List<RoundOutcome>? rounds, List<PassResiduals>? residuals) = (RoundLog, PassLog);
                (RoundLog, PassLog) = (null, null);
                _follower = PayloadFollower.Bank;
                result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 1, recovery: false, out _, out _, out _);
                (RoundLog, PassLog) = (rounds, residuals);
            }

            passes = total;
        }
        else if (!settled && drifting && !result.CheckPassed)
        {
            int first = passes;
            PayloadReceiveResult recovered = SymbolLoop(capture, at, length, n, header, headerBits, payload, TrackedReceiver.RecoveryRelaxation, Believable, TrackedReceiver.RecoveryPasses, attempt: 2, recovery: true, out _, out _, out int more);
            RecordLoopCheck(2, recovered.CheckPassed);
            if (recovered.CheckPassed)
            {
                result = recovered;
                passes = first + more;
            }
            else
            {
                result = SymbolLoop(capture, at, length, n, header, headerBits, payload, 1.0, double.PositiveInfinity, TrackedReceiver.MaxSymbolPasses, attempt: 3, recovery: true, out _, out _, out passes);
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
            for (int round = 0; round < TrackedReceiver.MaxFinePasses; round++)
            {
                BuildReference(header, headerBits, spec, n);
                if (!waveAlong)
                {
                    DelayResampler.ResampleCoarse(capture, at, length, _knots.AsSpan(0, _knotCount), _along.AsSpan(0, _knotCount), Lead, _wave, _resampleJob);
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

                DelayResampler.ResampleCoarse(capture, at, length, _fineTimes.AsSpan(0, m), _trial.AsSpan(0, m), Lead, _wave, _resampleJob);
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
            _firstCheckStage = attempt switch { 1 => "symbol loop", 2 when _streamClock => "steady filter", _ when _streamClock => "old follower", 2 => "symbol loop recovery", _ => "symbol loop rerun" };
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

    private PayloadReceiveResult SymbolLoop(ReadOnlySpan<float> capture, int at, int length, int n, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload, double relaxation, double cap, int maxPasses, int attempt, bool recovery, out bool settled, out bool drifting, out int passes)
    {
        _curve.AsSpan(0, n).Clear();
        PayloadReceiveResult result = default;
        settled = false;
        drifting = false;
        passes = 0;
        _receiver.StageContext = recovery ? 1 : 0;
        for (int p = 0; p < maxPasses; p++)
        {
            if (IsZero(_curve.AsSpan(0, n)))
            {
                DelayResampler.Copy(capture, at, length, _wave);
            }
            else
            {
                DelayResampler.ResampleCoarse(capture, at, length, _times.AsSpan(0, n), _curve.AsSpan(0, n), Lead, _wave, _resampleJob);
            }

            _receiver.Prepare(_wave.AsSpan(0, length), Lead, header, headerBits, payload.Length, _curve.AsSpan(0, n), _follower);
            passes = p + 1;
            ReadOnlySpan<double> tau = _receiver.FollowedDelays;
            if (p == 0)
            {
                drifting = TrackedReceiver.Climbs(tau);
            }

            double largest = 0;
            for (int i = 0; i < n; i++)
            {
                largest = Math.Max(largest, Math.Abs(tau[i]));
            }

            bool last = p == maxPasses - 1;
            bool converged = p >= TrackedReceiver.LeastSymbolPasses - 1 && largest < Settle;
            if (converged)
            {
                settled = true;
                last = true;
            }

            PassLog?.Add(new PassResiduals(attempt, p + 1, tau.ToArray()));
            RoundLog?.Add(new RoundOutcome(RoundKind.SymbolPass, attempt, p + 1, largest, converged, 0, true, 0, false, false, 0));
            if (last)
            {
                // Finish reads the clock filter's delays again from the whole burst (tau is a view of them), and the curve takes those.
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
                _curve[i] += Capped(_follower != PayloadFollower.Old ? b : Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c)), relaxation, cap);
            }
        }

        return result;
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
