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
/// the eighth; until then a three-point median of the symbols' delays is added to the curve (on BPSK and QPSK payloads, whose clock
/// filters have weighed each delay against its neighbours already, the delay itself). A BPSK or QPSK burst that does not decode is
/// tried again, if it was strong enough to be worth it, with the steadiest filter alone and then with the prototype's follower; the payload's check decides, and what is reported comes from one attempt whole. When the payload's constellation is
/// denser than QPSK a fine track follows: the burst is rebuilt from the decided symbols, the resampled capture is measured
/// against it in blocks a few milliseconds apart, and the capture is received again along the refined curve, up to three times; a
/// correction spanning more than 60 microseconds is not believed (the round is dropped and the loop ends), one under 0.3
/// microseconds ends it.</para>
/// <para>Where the prototype receives a trial and then drops it for spanning too much, this receives nothing: the result is the
/// same (the earlier receive stays the receiver's last), the pass is counted all the same.</para>
/// <para>The resampled capture is rounded to float for the receiver, which reads floats. One instance per receiver; not
/// thread-safe. Every buffer for the longest burst is allocated by the constructor, so a call allocates nothing once the code
/// plans for the burst's shape are cached.</para>
/// <para>A receive is fed its capture in order and advanced through the symbol-loop passes as a pipeline: each pass's symbol
/// k runs once the previous pass has reached symbol k+2 and the capture around it has arrived. The passes come from a pool
/// on <see cref="PayloadReceiver"/> and are reused across bursts; the one-shot <see cref="Receive"/> feeds the whole capture
/// and runs the same pipeline to the end.</para>
/// </remarks>
public sealed class TrackedReceiver
{
    /// <summary>The most passes of the per-symbol loop.</summary>
    internal const int MaxSymbolPasses = 8;

    /// <summary>The most passes of the relaxed second attempt of the prototype's follower, run only when its first does not settle (see <see cref="Receive"/>).</summary>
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
    private static readonly int MaxSymbols = StandardFormats.MaxOpeningSymbols + StandardFormats.MaxSymbols;
    private static readonly int MaxSamples = Lead + (MaxSymbols * SymbolSamples);
    private const double Settle = 2e-6;
    private const double Believable = 60e-6;
    private const double Converged = 0.3e-6;

    private static readonly string[] FineRoundNames = ["fine round 1", "fine round 2", "fine round 3"];

    private readonly PayloadReceiver _receiver = new();

    /// <summary>The opening measurer, for <see cref="ReceiveWindow"/>.</summary>
    internal OpeningMeasurer Opening => _receiver.Opening;

    /// <summary>How the openings it receives divide: the one on the air unless a test sets another.</summary>
    internal OpeningLayout Layout
    {
        get => _receiver.Layout;
        set => _receiver.Layout = value;
    }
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
    private readonly byte[] _headerCoded = new byte[StandardFormats.MaxHeaderCodedBits];
    private readonly double[] _times = new double[MaxSymbols];
    private readonly double[] _curve = new double[MaxSymbols];
    private readonly double[] _symbolDelays = new double[MaxSymbols];
    private readonly double[] _knots;
    private readonly double[] _along;
    private readonly double[] _fineTimes;
    private readonly double[] _fineTau;
    private readonly double[] _trial;

    private readonly PassNode[] _nodes = new PassNode[RecoveryPasses];
    private readonly byte[] _streamHeaderBits = new byte[BurstHeaderCodec.HeaderBits];
    private float[] _streamCapture = [];
    private byte[] _streamPayload = [];

    private bool _valid;
    private int _symbols;
    private int _passes;
    private int _symbolPasses;
    private bool _fineRan;
    private int _knotCount;
    private long[]? _stageTicks;
    private long _stageMark;
    private string _firstCheckStage = "none";

    private bool _streamActive;
    private bool _symbolLoopDone;
    private bool _allFed;
    private BurstHeader _streamHeader;
    private int _streamStart;
    private int _streamAt;
    private int _streamCaptureLength;
    private int _streamCaptureFed;
    private int _streamPayloadRoom;
    private int _streamSymbols;
    private int _streamSymbolsFed;
    private bool _streamClockFollowed;

    // What follows the timing in this attempt, and what the first attempt at a BPSK or QPSK burst made of it, held while the last resorts have their try.
    private PayloadFollower _follower;
    private PayloadPass? _clockPass;
    private PayloadReceiveResult _clockResult;
    private int _clockPasses;
    private readonly double[] _clockCurve = new double[MaxSymbols];
    private readonly double[] _clockDelays = new double[MaxSymbols];
    private int _streamPayloadWritten;
    private PayloadPass? _heldResultPass;

    // Where the symbol loop has got to: 1 the first attempt, 3 and 5 waiting to begin the second and the third, 6 done; LastResort and the one after it, waiting to begin the steady filter's attempt and the old follower's.
    private int _loopStage;
    private const int LastResort = 7;

    // What a BPSK or QPSK burst's soft values must hold for the last resorts to be tried, against what the payload carries (PayloadPass.InformationHeld): of the bursts they
    // rescue in the trial of M0LTE.OfdmFm#178, all but one of 1273 held this much, and few bursts more than 3 dB too weak do.
    internal const double WorthAnotherTry = 1.1;
    private bool _attemptActive;
    private bool _attemptDone;
    private int _attempt;
    private double _attemptRelaxation;
    private double _attemptCap;
    private int _attemptMaxPasses;
    private bool _attemptRecovery;
    private int _attemptNodeCount;
    private bool _attemptSettled;
    private bool _attemptDrifting;
    private PayloadReceiveResult _attemptResult;
    private int _attemptUnsatisfied;
    private int _attemptPasses;

    private int _firstAttemptPasses;
    private bool _firstAttemptSettled;
    private bool _firstAttemptDrifting;
    private PayloadReceiveResult _loopResult;
    private int _finalPasses;

    private sealed class PassNode
    {
        internal PayloadPass? Pass;
        internal readonly double[] Tau = new double[MaxSymbols];
        internal readonly double[] Curve = new double[MaxSymbols];
        internal int CurveReady;
        internal int Fed;
        internal int TauReady;
        internal int P;
        internal bool Ended;
        internal bool Last;
        internal bool Converged;
        internal double Largest;
    }

    /// <summary>When set (by the slice 1 benchmark), each receive adds the stopwatch ticks of each <see cref="ReceiveStage"/> to this array. Null (the default) times nothing.</summary>
    internal long[]? StageTicks
    {
        get => _stageTicks;
        set
        {
            _stageTicks = value;
            _receiver.StageTicks = value;
            for (int i = 0; i < _nodes.Length; i++)
            {
                if (_nodes[i].Pass is { } pass)
                {
                    pass.StageTicks = value;
                }
            }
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

    /// <summary>When set, each accepted call records every symbol pass's residuals here (cleared at the start of the call), for the per-pass dump and schedule tests.</summary>
    internal List<PassResiduals>? PassLog { get; set; }

    /// <summary>The first stage at which the last accepted call's check passed: none, symbol loop, symbol loop recovery, symbol loop rerun, or fine round 1 to 3.</summary>
    internal string FirstCheckStage => _firstCheckStage;

    /// <summary>Path measurements run on the underlying receiver since this receiver was made, for tests of the measure-once path.</summary>
    internal int MeasureCalls => _receiver.MeasureCalls;

    /// <summary>Whether a streaming receive has begun and not been finished or aborted.</summary>
    internal bool StreamActive => _streamActive;

    /// <summary>Symbol cells fed into the streaming pipeline since <see cref="BeginStream"/>, for tests of the per-step cap.</summary>
    internal int SymbolsFed => _streamSymbolsFed;

    /// <summary>Passes currently idle in the underlying receiver's pool, for tests that abandoned receives return them.</summary>
    internal int PooledPasses => _receiver.PoolCount;

    /// <summary>Payload passes made by the underlying receiver, for the pass-leak tests.</summary>
    internal int PassesCreated => _receiver.CreatedPasses;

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
        for (int i = 0; i < _nodes.Length; i++)
        {
            _nodes[i] = new PassNode();
        }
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

    /// <summary>
    /// The delay of each symbol of the burst, all told (the opening's first, seconds; a positive value is later in the capture): everything the last receive
    /// took out of the symbol, by resampling and by turning its carriers. With no fine track that is <see cref="Curve"/>, whose last step already holds the
    /// kept pass's <see cref="Delays"/>; after a fine round that was received, the fine curve at the symbol's middle plus that receive's <see cref="Delays"/>.
    /// Use this, not Curve plus Delays, for where a symbol stood: that sum counts the kept pass's delays twice when no fine round was received.
    /// </summary>
    internal ReadOnlySpan<double> SymbolDelays => _valid ? _symbolDelays.AsSpan(0, _symbols) : default;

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

    /// <summary>The first training symbol of the last burst's opening that arrived whole; see <see cref="PayloadReceiver.FirstWholeSymbol"/>.</summary>
    internal int FirstWholeSymbol => _receiver.FirstWholeSymbol;

    /// <summary>Whether a start that did not arrive is left out of what the next receive learns; see <see cref="PayloadReceiver.LeaveOutCutStart"/>.</summary>
    internal bool LeaveOutCutStart
    {
        get => _receiver.LeaveOutCutStart;
        set => _receiver.LeaveOutCutStart = value;
    }

    /// <summary>The measured quality of the path on each of 333 carriers when the last check passed; see <see cref="PayloadReceiver.Quality"/>.</summary>
    public ReadOnlySpan<double> Quality => _receiver.Quality;

    /// <summary>See <see cref="PayloadPass.OpeningLowQuality"/>.</summary>
    internal ReadOnlySpan<double> OpeningLowQuality => _receiver.OpeningLowQuality;

    /// <summary>
    /// Where the tracking left the burst: the delay of the symbol after its last, seconds against where the burst was read from, and the slope of the delay over the whole burst, in parts in a million
    /// (positive when the symbols came later and later). False when nothing was tracked. What follows a burst is found from here and not from its nominal length, which after a long payload is wrong by
    /// tens of samples at ordinary clock offsets.
    /// </summary>
    internal bool TryTrackedEnd(out double delaySeconds, out double offsetPpm)
    {
        delaySeconds = 0;
        offsetPpm = 0;
        ReadOnlySpan<double> curve = SymbolDelays;
        int n = curve.Length;
        if (n < 2)
        {
            return false;
        }

        // the least-squares line, so that one symbol's own error does not set the slope
        double mean = 0;
        foreach (double d in curve)
        {
            mean += d;
        }

        mean /= n;
        double middle = (n - 1) / 2.0;
        double up = 0;
        double across = 0;
        for (int i = 0; i < n; i++)
        {
            up += (i - middle) * (curve[i] - mean);
            across += (i - middle) * (i - middle);
        }

        double slope = up / across;
        double last = 0;
        int few = Math.Min(n, 4);
        for (int i = n - few; i < n; i++)
        {
            last += curve[i] + (slope * (n - i));
        }

        delaySeconds = last / few;
        offsetPpm = slope * BurstRenderer.SampleRate / SymbolSamples * 1e6;
        return double.IsFinite(delaySeconds);
    }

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
    /// <exception cref="ArgumentException">The header's bits are fewer than 55, or the payload span is smaller than <see cref="PayloadReceiver.PayloadRoom"/>.</exception>
    public PayloadReceiveResult Receive(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload)
    {
        _valid = false;
        RoundLog?.Clear();
        PassLog?.Clear();
        _firstCheckStage = "none";
        AbortStream();
        int need = PayloadReceiver.SamplesNeededIf(header, Layout);
        if (need < 0)
        {
            _receiver.StageContext = 0;
            return _receiver.Receive(capture, start, header, headerBits, payload);
        }

        if (start < 0 || capture.Length - start < need)
        {
            // Refused as the receiver refuses it (it also clears its own last result and checks the arguments).
            _receiver.StageContext = 0;
            return _receiver.Receive(capture, -1, header, headerBits, payload);
        }

        BeginStream(start, capture.Length, header, headerBits, payload.Length);
        FeedCapture(capture);
        return FinishStream(payload);
    }

    /// <summary>
    /// Begins a streaming receive of the burst at <paramref name="start"/> in a capture of <paramref name="captureLength"/>
    /// samples: feed the capture in order with <see cref="FeedCapture"/>, advance the symbol-loop pipeline with
    /// <see cref="StepPipeline(Random?)"/>, and finish with <see cref="FinishStream"/> once every sample has been fed.
    /// </summary>
    internal void BeginStream(int start, int captureLength, in BurstHeader header, ReadOnlySpan<byte> headerBits, int payloadRoom)
    {
        _valid = false;
        RoundLog?.Clear();
        PassLog?.Clear();
        _firstCheckStage = "none";
        AbortStream();
        if (!PayloadReceiver.Readable(header, Layout))
        {
            throw new InvalidOperationException("BeginStream needs a readable data header.");
        }

        int headerBitCount = BurstHeaderCodec.BitCount(header);
        if (headerBits.Length < headerBitCount)
        {
            throw new ArgumentException("Need the header's bits.", nameof(headerBits));
        }

        int room = PayloadCodec.Capacity(header.Format, header.PayloadSymbols);
        if (payloadRoom < room)
        {
            throw new ArgumentException($"Need room for {room} payload bytes.", "payload");
        }

        int need = PayloadReceiver.SamplesNeededIf(header, Layout);
        if (start < 0 || captureLength - start < need || captureLength < 1)
        {
            throw new ArgumentException("The capture does not hold the burst.", nameof(captureLength));
        }

        _streamHeader = header;
        headerBits.Slice(0, headerBitCount).CopyTo(_streamHeaderBits);
        _streamStart = start;
        _streamAt = start - Lead;
        _streamCaptureLength = captureLength;
        _streamCaptureFed = 0;
        _streamPayloadRoom = payloadRoom;
        _streamPayloadWritten = 0;
        _streamSymbols = need / SymbolSamples;
        _streamClockFollowed = StandardFormats.Describe(header.Format).ConstellationBits <= PayloadPass.ClockFollowedBits;
        _streamSymbolsFed = 0;
        _allFed = false;
        _streamActive = true;
        _symbolLoopDone = false;
        _loopStage = 1;
        try
        {
            if (_streamCapture.Length < captureLength)
            {
                _streamCapture = new float[captureLength];
            }

            if (_streamPayload.Length < payloadRoom)
            {
                _streamPayload = new byte[payloadRoom];
            }

            for (int i = 0; i < _streamSymbols; i++)
            {
                _times[i] = ((i * SymbolSamples) + (SymbolSamples / 2.0)) / BurstRenderer.SampleRate;
            }

            _follower = _streamClockFollowed ? PayloadFollower.Bank : PayloadFollower.Old;
            StartAttempt(1, 1.0, double.PositiveInfinity, MaxSymbolPasses, recovery: false);
        }
        catch
        {
            AbortStream();
            throw;
        }
    }

    /// <summary>Feeds the next samples of a streaming receive's capture, in order.</summary>
    internal void FeedCapture(ReadOnlySpan<float> chunk)
    {
        if (!_streamActive)
        {
            throw new InvalidOperationException("BeginStream first.");
        }

        try
        {
            if (chunk.Length > _streamCaptureLength - _streamCaptureFed)
            {
                throw new ArgumentException("The capture length has been exceeded.", nameof(chunk));
            }

            chunk.CopyTo(_streamCapture.AsSpan(_streamCaptureFed));
            _streamCaptureFed += chunk.Length;
            if (_streamCaptureFed == _streamCaptureLength)
            {
                _allFed = true;
            }
        }
        catch
        {
            AbortStream();
            throw;
        }
    }

    /// <summary>Advances the symbol-loop pipeline by one ready cell; false when nothing is ready (more audio is needed) or the symbol loop is done.</summary>
    internal bool StepPipeline(Random? schedule = null) => StepPipeline(int.MaxValue, schedule);

    /// <summary>
    /// Advances the symbol-loop pipeline by ready cells, feeding at most <paramref name="maxSymbols"/> symbols before returning;
    /// false when nothing was ready (more audio is needed) or the symbol loop is done. A bounded step lets a worker yield between
    /// small pieces of receive work.
    /// </summary>
    internal bool StepPipeline(int maxSymbols, Random? schedule = null)
    {
        if (!_streamActive)
        {
            throw new InvalidOperationException("BeginStream first.");
        }

        if (maxSymbols <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSymbols));
        }

        try
        {
            return StepPipelineCore(maxSymbols, schedule);
        }
        catch
        {
            AbortStream();
            throw;
        }
    }

    private bool StepPipelineCore(int maxSymbols, Random? schedule)
    {
        if (_symbolLoopDone)
        {
            return false;
        }

        if (!_attemptActive)
        {
            if (_loopStage == 3)
            {
                if (!_allFed)
                {
                    return false;
                }

                _loopStage = 4;
                StartAttempt(2, RecoveryRelaxation, Believable, RecoveryPasses, recovery: true);
            }
            else if (_loopStage == LastResort)
            {
                if (!_allFed)
                {
                    return false;
                }

                _follower = PayloadFollower.Steady;
                StartAttempt(2, 1.0, double.PositiveInfinity, MaxSymbolPasses, recovery: true);
            }
            else if (_loopStage == LastResort + 1)
            {
                _follower = PayloadFollower.Old;
                StartAttempt(3, 1.0, double.PositiveInfinity, MaxSymbolPasses, recovery: true);
            }
            else if (_loopStage == 5)
            {
                StartAttempt(3, 1.0, double.PositiveInfinity, MaxSymbolPasses, recovery: true);
            }
            else
            {
                return false;
            }
        }

        int budget = maxSymbols;
        bool did = false;
        while (budget > 0 && StepAttempt(schedule, ref budget))
        {
            did = true;
        }

        if (_attemptDone)
        {
            _attemptDone = false;
            OnAttemptDone();
        }

        return did;
    }

    /// <summary>Completes a streaming receive once all its capture has been fed: runs the rest of the symbol loop, the fine track and the final measurement, and copies the payload out.</summary>
    internal PayloadReceiveResult FinishStream(Span<byte> payload)
    {
        if (!_streamActive)
        {
            throw new InvalidOperationException("BeginStream first.");
        }

        try
        {
            if (!_allFed)
            {
                throw new InvalidOperationException("FinishStream needs the whole capture fed.");
            }

            while (StepPipeline(null))
            {
            }

            if (!_symbolLoopDone)
            {
                throw new InvalidOperationException("The symbol loop did not complete.");
            }

            PayloadReceiveResult result = _loopResult;
            int n = _streamSymbols;
            int passes = _finalPasses;
            FormatSpec spec = StandardFormats.Describe(_streamHeader.Format);
            _symbols = n;
            _symbolPasses = _finalPasses;
            _fineRan = spec.ConstellationBits > 2;
            _knotCount = n;
            bool waveAlong = false;
            if (_fineRan)
            {
                _times.AsSpan(0, n).CopyTo(_knots);
                _curve.AsSpan(0, n).CopyTo(_along);
                for (int round = 0; round < MaxFinePasses; round++)
                {
                    BeginStage();
                    BuildReference(_streamHeader, _streamHeaderBits, spec, n);
                    MarkStage(ReceiveStage.FineReference);

                    // After a round that went on, the capture is already resampled along the knots it left.
                    if (!waveAlong)
                    {
                        BeginStage();
                        DelayResampler.ResampleCoarse(_streamCapture.AsSpan(0, _streamCaptureLength), _streamAt, Lead + PayloadReceiver.SamplesNeededIf(_streamHeader, Layout), _knots.AsSpan(0, _knotCount), _along.AsSpan(0, _knotCount), Lead, _wave, _resampleJob);
                        MarkStage(ReceiveStage.FineResample);
                    }

                    int m = _tracker.Track(_wave.AsSpan(0, Lead + (n * SymbolSamples)), _reference.AsSpan(0, Lead + (n * SymbolSamples)), _fineTimes, _fineTau);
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
                    DelayResampler.ResampleCoarse(_streamCapture.AsSpan(0, _streamCaptureLength), _streamAt, Lead + (n * SymbolSamples), _fineTimes.AsSpan(0, m), _trial.AsSpan(0, m), Lead, _wave, _resampleJob);
                    MarkStage(ReceiveStage.FineResample);
                    _receiver.StageContext = 2;
                    result = _receiver.ReceiveDeferred(_wave.AsSpan(0, Lead + (n * SymbolSamples)), Lead, _streamHeader, _streamHeaderBits, _streamPayload.AsSpan(0, _streamPayloadRoom));
                    ReleaseHeldResultPass();
                    if (result.CheckPassed)
                    {
                        _streamPayloadWritten = result.PayloadBytes;
                    }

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

            int written = result.CheckPassed ? result.PayloadBytes : _streamPayloadWritten;
            if (written > 0)
            {
                if (payload.Length < written)
                {
                    throw new ArgumentException("The payload span is too small.", nameof(payload));
                }

                _streamPayload.AsSpan(0, written).CopyTo(payload);
            }

            if (waveAlong)
            {
                ReadOnlySpan<double> left = _receiver.Delays;
                int at = 0;
                for (int k = 0; k < n; k++)
                {
                    _symbolDelays[k] = DelayResampler.Interpolate(_times[k], _knots.AsSpan(0, _knotCount), _along.AsSpan(0, _knotCount), ref at) + left[k];
                }
            }
            _passes = passes;
            _valid = true;
            _streamActive = false;
            return result;
        }
        catch
        {
            AbortStream();
            throw;
        }
    }

    private void ReleaseHeldResultPass()
    {
        if (_heldResultPass is { } pass)
        {
            _heldResultPass = null;
            _receiver.ReturnPass(pass);
        }
    }

    /// <summary>Abandons a streaming receive, returning every pass it rented to the pool. Safe to call when no stream is active.</summary>
    internal void AbortStream()
    {
        for (int i = 0; i < _nodes.Length; i++)
        {
            PassNode node = _nodes[i];
            if (node.Pass is { } pass)
            {
                node.Pass = null;
                _receiver.ReturnPass(pass);
            }

            node.CurveReady = 0;
            node.Fed = 0;
            node.TauReady = 0;
            node.P = 0;
            node.Ended = false;
            node.Last = false;
            node.Converged = false;
            node.Largest = 0;
        }

        ReleaseHeldResultPass();
        if (_clockPass is { } first)
        {
            _clockPass = null;
            _receiver.ReturnPass(first);
        }

        _attemptActive = false;
        _attemptDone = false;
        _attemptNodeCount = 0;
        _attemptPasses = 0;
        _symbolLoopDone = false;
        _streamActive = false;
        _allFed = false;
        _loopStage = 0;
    }

    private void StartAttempt(int attempt, double relaxation, double cap, int maxPasses, bool recovery)
    {
        _attempt = attempt;
        _attemptRelaxation = relaxation;
        _attemptCap = cap;
        _attemptMaxPasses = maxPasses;
        _attemptRecovery = recovery;
        _attemptNodeCount = 0;
        _attemptSettled = false;
        _attemptDrifting = false;
        _attemptPasses = 0;
        _attemptDone = false;
        _attemptActive = true;
        for (int i = 0; i < _nodes.Length; i++)
        {
            PassNode node = _nodes[i];
            if (node.Pass is { } pass)
            {
                node.Pass = null;
                _receiver.ReturnPass(pass);
            }

            node.CurveReady = 0;
            node.Fed = 0;
            node.TauReady = 0;
            node.P = 0;
            node.Ended = false;
            node.Last = false;
            node.Converged = false;
            node.Largest = 0;
        }

        CreateNode(0);
    }

    private void CreateNode(int p)
    {
        PassNode node = _nodes[p];
        node.P = p;
        node.Pass = _receiver.RentPass();
        node.CurveReady = 0;
        node.Fed = 0;
        node.TauReady = 0;
        node.Ended = false;
        node.Last = false;
        node.Converged = false;
        node.Largest = 0;
        if (p == 0)
        {
            node.Curve.AsSpan(0, _streamSymbols).Clear();
        }

        node.Pass.StageContext = _attemptRecovery ? 1 : 0;
        node.Pass.Follower = _follower;
        if (!node.Pass.Begin(_streamHeader, _streamHeaderBits, _streamPayloadRoom))
        {
            throw new InvalidOperationException("The header could not begin a payload pass.");
        }

        _attemptNodeCount = p + 1;
    }

    // Makes the next pass only when the previous one is known not to be the last and the new pass can already start
    // (the previous pass has reached symbol 2 for the new pass's symbol 0); the one-shot path therefore rents one pass.
    private bool TryCreateNextNode()
    {
        if (_attemptNodeCount >= _attemptMaxPasses)
        {
            return false;
        }

        int p = _attemptNodeCount;
        PassNode pred = _nodes[p - 1];
        if (pred.Ended)
        {
            if (pred.Last)
            {
                return false;
            }

            CreateNode(p);
            return true;
        }

        if (pred.P >= _attemptMaxPasses - 1)
        {
            return false;
        }

        bool needed = pred.P < LeastSymbolPasses - 1;
        if (!needed)
        {
            for (int i = 0; i < pred.TauReady && i < _streamSymbols; i++)
            {
                if (!(Math.Abs(pred.Tau[i]) < Settle))
                {
                    needed = true;
                    break;
                }
            }
        }

        if (!needed)
        {
            return false;
        }

        int neededTau = Math.Min(2, _streamSymbols - 1);
        if (pred.TauReady <= neededTau)
        {
            return false;
        }

        CreateNode(p);
        return true;
    }

    private bool StepAttempt(Random? schedule, ref int budget)
    {
        TryCreateNextNode();
        int n = _streamSymbols;
        int chosen = -1;
        int seen = 0;
        for (int p = 0; p < _attemptNodeCount; p++)
        {
            PassNode node = _nodes[p];
            if (node.Ended || node.Fed >= n || !CanFeed(node, node.Fed))
            {
                continue;
            }

            seen++;
            if (schedule is null)
            {
                if (chosen < 0)
                {
                    chosen = p;
                }
            }
            else if (schedule.Next(seen) == 0)
            {
                chosen = p;
            }
        }

        if (chosen < 0)
        {
            return false;
        }

        PassNode picked = _nodes[chosen];
        int k = picked.Fed;
        int count = 1;
        int max = n - k;
        while (count < max && CanFeed(picked, k + count))
        {
            count++;
        }

        if (schedule is not null && count > 1)
        {
            count = schedule.Next(1, count + 1);
        }

        if (count > budget)
        {
            count = budget;
        }

        FeedNode(picked, k, count);
        budget -= count;
        return true;
    }

    private void FeedNode(PassNode node, int k, int count)
    {
        int n = _streamSymbols;
        int firstSample = Lead + (k * SymbolSamples);
        int samples = count * SymbolSamples;
        ReceiveStage resampleStage = _attemptRecovery ? ReceiveStage.RecoveryResample : ReceiveStage.SymbolResample;
        BeginStage();
        if (node.P == 0)
        {
            Span<float> outWave = _wave.AsSpan(0, samples);
            int at = _streamAt;
            int length = _streamCaptureLength;
            float[] capture = _streamCapture;
            for (int i = 0; i < samples; i++)
            {
                int index = at + firstSample + i;
                index = index < 0 ? 0 : index >= length ? length - 1 : index;
                outWave[i] = capture[index] + 0.0f;
            }
        }
        else
        {
            DelayResampler.ResampleCoarseRange(_streamCapture.AsSpan(0, _streamCaptureLength), _streamAt, firstSample, samples, _times.AsSpan(0, n), node.Curve.AsSpan(0, n), Lead, _wave.AsSpan(0, samples), _resampleJob);
        }

        MarkStage(resampleStage);
        if (count == 1)
        {
            node.Pass!.FeedSymbol(_wave.AsSpan(0, SymbolSamples), node.Curve[k]);
        }
        else
        {
            node.Pass!.FeedSymbols(_wave.AsSpan(0, samples), count, node.Curve.AsSpan(k, count));
        }

        node.Fed += count;
        _streamSymbolsFed += count;
        ReadOnlySpan<double> sofar = node.Pass.FollowedDelaysSoFar;
        for (int i = node.TauReady; i < sofar.Length; i++)
        {
            node.Tau[i] = sofar[i];
        }

        if (sofar.Length > node.TauReady)
        {
            node.TauReady = sofar.Length;
        }

        if (node.Fed == n)
        {
            EndPassNode(node);
        }
    }

    private bool CanFeed(PassNode node, int k)
    {
        int n = _streamSymbols;
        if (k < 0 || k >= n || node.Ended || node.Pass is null)
        {
            return false;
        }

        int jLo = Math.Max(k - 1, 0);
        int jHi = Math.Min(k + 1, n - 1);
        double dMax = 0;
        if (node.P > 0)
        {
            for (int j = jLo; j <= jHi; j++)
            {
                if (!EnsureCurve(node, j))
                {
                    return false;
                }
            }

            bool any = false;
            for (int j = jLo; j <= jHi; j++)
            {
                double value = node.Curve[j];
                if (double.IsNaN(value))
                {
                    continue;
                }

                if (!any || value > dMax)
                {
                    dMax = value;
                    any = true;
                }
            }
        }

        double rate = BurstRenderer.SampleRate;
        int i1 = Lead + (k * SymbolSamples) + SymbolSamples - 1;
        double hiPos = _streamAt + (double)i1 + (dMax * rate);
        int baseHi = (int)Math.Floor(hiPos);
        int half = DelayResampler.CoarseTaps / 2;
        int rawHi = baseHi + half;
        int hiC = Math.Clamp(rawHi + 1, 0, _streamCaptureLength - 1);
        return _streamCaptureFed >= hiC + 1;
    }

    private bool EnsureCurve(PassNode node, int j)
    {
        int n = _streamSymbols;
        if (node.P == 0)
        {
            node.Curve[j] = 0;
            return true;
        }

        PassNode parent = _nodes[node.P - 1];
        while (node.CurveReady <= j)
        {
            int e = node.CurveReady;
            int maxTauIndex = Math.Min(e + 1, n - 1);
            if (parent.TauReady <= maxTauIndex)
            {
                return false;
            }

            if (!EnsureCurve(parent, e))
            {
                return false;
            }

            int lo = Math.Max(e - 1, 0);
            int hi = Math.Min(e + 1, n - 1);
            double a = parent.Tau[lo];
            double b = parent.Tau[e];
            double c = parent.Tau[hi];

            // The clock filter's delays are already weighed against their neighbours, and a median of them would leave every turning point behind for good:
            // the curve takes each whole. The prototype's follower gives each symbol's own measurement, and the median of three keeps a wild one out.
            double step = _follower != PayloadFollower.Old ? b : Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
            node.Curve[e] = parent.Curve[e] + Capped(step, _attemptRelaxation, _attemptCap);
            node.CurveReady++;
        }

        return true;
    }

    private void EndPassNode(PassNode node)
    {
        int n = _streamSymbols;
        node.Ended = true;
        double largest = 0;
        for (int i = 0; i < n; i++)
        {
            largest = Math.Max(largest, Math.Abs(node.Tau[i]));
        }

        bool converged = node.P >= LeastSymbolPasses - 1 && largest < Settle;
        bool last = node.P == _attemptMaxPasses - 1 || converged;
        node.Largest = largest;
        node.Converged = converged;
        node.Last = last;
        if (converged)
        {
            _attemptSettled = true;
        }

        if (node.P == 0)
        {
            _attemptDrifting = Climbs(node.Tau.AsSpan(0, n));
        }

        _attemptPasses = node.P + 1;
        RoundLog?.Add(new RoundOutcome(RoundKind.SymbolPass, _attempt, node.P + 1, largest, converged, 0, true, 0, false, false, 0));
        if (PassLog is { } passes)
        {
            passes.Add(new PassResiduals(_attempt, node.P + 1, node.Tau.AsSpan(0, n).ToArray()));
        }

        if (last)
        {
            // The pass that is kept reads each symbol's delay again from the whole burst (where the clock filter follows the payload), and the curve takes those.
            node.Pass!.SmoothClock();
            node.Pass.FollowedDelays.CopyTo(node.Tau);
            ComputeFinalCurve(node);
            PayloadReceiveResult result = node.Pass!.FinishDeferred(_streamHeader, _streamPayload.AsSpan(0, _streamPayloadRoom));
            if (result.CheckPassed)
            {
                _streamPayloadWritten = result.PayloadBytes;
            }

            _attemptUnsatisfied = node.Pass.LastUnsatisfiedBlocks;
            PayloadPass finished = node.Pass!;
            _receiver.AdoptPass(finished);
            if (_heldResultPass is { } old && !ReferenceEquals(old, finished))
            {
                _receiver.ReturnPass(old);
            }

            if (_attempt == 1 && _streamClockFollowed && !result.CheckPassed)
            {
                // Kept whole while the last resorts try: what is reported of a burst nothing decodes is this attempt's.
                _heldResultPass = null;
                _clockPass = finished;
            }
            else if (_receiver.IsMainPass(finished))
            {
                _heldResultPass = null;
                _receiver.ReturnPass(finished);
            }
            else
            {
                _heldResultPass = finished;
            }

            node.Pass = null;
            _attemptResult = result;
            _attemptDone = true;
            _attemptActive = false;
        }
        else
        {
            PayloadPass pass = node.Pass!;
            node.Pass = null;
            _receiver.ReturnPass(pass);
        }
    }

    private void ComputeFinalCurve(PassNode node)
    {
        int n = _streamSymbols;
        for (int j = 0; j < n; j++)
        {
            if (!EnsureCurve(node, j))
            {
                throw new InvalidOperationException("The settled curve is not ready.");
            }

            // The last pass adds each symbol's own residual to the curve, not the three-point median.
            // What was taken out of the symbol is all of it: the pass turned the symbol by the whole, whatever share of it a relaxed attempt's curve took.
            _curve[j] = node.Curve[j] + Capped(node.Tau[j], _attemptRelaxation, _attemptCap);
            _symbolDelays[j] = node.Curve[j] + node.Tau[j];
        }
    }

    // The last resorts for a burst the bank of clock filters did not decode: the steadiest filter alone (a path that changes shape can look to the others like a clock that
    // moves), then the prototype's follower as it was, without its relaxed recovery: that was 32 of 56 passes and rescued next to nothing. A burst too weak for any of them is
    // not tried again. The payload's check decides, so they can only add bursts. When one decodes, everything reported is its own; when none does, everything reported is
    // the first attempt's.
    private void OnClockAttemptDone()
    {
        RecordLoopCheck(_attempt, _attemptResult.CheckPassed, _attemptUnsatisfied);
        if (_attempt == 1)
        {
            _clockPasses = _attemptPasses;
            if (!_attemptResult.CheckPassed && _clockPass!.InformationHeld(_streamHeader) >= WorthAnotherTry)
            {
                _clockResult = _attemptResult;
                _curve.AsSpan(0, _streamSymbols).CopyTo(_clockCurve);
                _symbolDelays.AsSpan(0, _streamSymbols).CopyTo(_clockDelays);
                _loopStage = LastResort;
                return;
            }

            if (_clockPass is { } only)
            {
                _clockPass = null;
                KeepResultPass(only);
            }
        }
        else
        {
            _clockPasses += _attemptPasses;
            if (!_attemptResult.CheckPassed)
            {
                ReleaseHeldResultPass();
                if (_attempt == 2)
                {
                    _loopStage++;
                    return;
                }

                PayloadPass first = _clockPass!;
                _clockPass = null;
                _receiver.AdoptPass(first);
                KeepResultPass(first);
                _attemptResult = _clockResult;
                _clockCurve.AsSpan(0, _streamSymbols).CopyTo(_curve);
                _clockDelays.AsSpan(0, _streamSymbols).CopyTo(_symbolDelays);
            }
            else
            {
                PayloadPass first = _clockPass!;
                _clockPass = null;
                _receiver.ReturnPass(first);
            }
        }

        _loopResult = _attemptResult;
        _finalPasses = _clockPasses;
        _symbolLoopDone = true;
        _loopStage = 6;
    }

    // The pass everything reported is read from: held until the next burst, unless it is the receiver's own.
    private void KeepResultPass(PayloadPass pass)
    {
        if (_receiver.IsMainPass(pass))
        {
            _receiver.ReturnPass(pass);
        }
        else
        {
            _heldResultPass = pass;
        }
    }

    private void OnAttemptDone()
    {
        if (_streamClockFollowed)
        {
            OnClockAttemptDone();
            return;
        }

        if (_attempt == 1)
        {
            RecordLoopCheck(1, _attemptResult.CheckPassed, _attemptUnsatisfied);
            _firstAttemptPasses = _attemptPasses;
            _firstAttemptSettled = _attemptSettled;
            _firstAttemptDrifting = _attemptDrifting;
            if (!_firstAttemptSettled && _firstAttemptDrifting && !_attemptResult.CheckPassed)
            {
                _loopStage = 3;
                ReleaseHeldResultPass();
            }
            else
            {
                _loopResult = _attemptResult;
                _finalPasses = _attemptPasses;
                _symbolLoopDone = true;
                _loopStage = 6;
            }
        }
        else if (_attempt == 2)
        {
            RecordLoopCheck(2, _attemptResult.CheckPassed, _attemptUnsatisfied);
            if (_attemptResult.CheckPassed)
            {
                _loopResult = _attemptResult;
                _finalPasses = _firstAttemptPasses + _attemptPasses;
                _symbolLoopDone = true;
                _loopStage = 6;
            }
            else
            {
                _loopStage = 5;
                ReleaseHeldResultPass();
            }
        }
        else
        {
            RecordLoopCheck(3, _attemptResult.CheckPassed, _attemptUnsatisfied);
            _loopResult = _attemptResult;
            _finalPasses = _attemptPasses;
            _symbolLoopDone = true;
            _loopStage = 6;
        }
    }

    private void RecordLoopCheck(int attempt, bool passed, int unsatisfied)
    {
        if (RoundLog is { } rounds)
        {
            rounds.Add(new RoundOutcome(RoundKind.SymbolLoopCheck, attempt, 0, 0, false, 0, true, 0, true, passed, unsatisfied));
        }

        if (passed && _firstCheckStage == "none")
        {
            _firstCheckStage = attempt switch { 1 => "symbol loop", 2 when _streamClockFollowed => "steady filter", _ when _streamClockFollowed => "old follower", 2 => "symbol loop recovery", _ => "symbol loop rerun" };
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
        BurstGrid.BuildOpening(Layout, opening, headerBits[..BurstHeaderCodec.BitCount(header)], gain, _gridRe, _gridIm, _loading, _headerCoded);
        _receiver.DecidedReal.CopyTo(_gridRe.AsSpan(known * Carriers));
        _receiver.DecidedImaginary.CopyTo(_gridIm.AsSpan(known * Carriers));
        BurstGrid.TransformParallel(_gridRe, _gridIm, n, _fftRe, _fftIm, _body, _referenceTransformJob);
        _reference.AsSpan(0, Lead).Clear();
        _body.AsSpan(0, n * SymbolSamples).CopyTo(_reference.AsSpan(Lead));
    }
}
