using System.Diagnostics;
using static M0LTE.OfdmFm.PayloadReceiver;

namespace M0LTE.OfdmFm;

/// <summary>
/// One pass over a burst for <see cref="PayloadReceiver"/>: the opening, the channel and noise from its known symbols, and
/// each symbol's transform and delay step in order, then the payload read, decoded and checked. A pass owns every buffer it
/// works in, so two passes can be alive at once; begin with the header and feed the symbols in order. TrackedReceiver keeps
/// a pool of passes on the receiver and reuses them across bursts.
/// </summary>
internal sealed partial class PayloadPass
{
    private readonly PayloadReceiver? _owner;
    private readonly Interleaver _interleaver = new();
    private readonly PayloadCodeCache _codes = new();

    private readonly OpeningTransform _transform = new(MaxSymbols);
    private readonly QuadraticSmoother[] _smooth5 = new QuadraticSmoother[3];
    private readonly QuadraticSmoother[] _smooth3 = new QuadraticSmoother[3];
    private readonly RunningMedian _median12 = new(12);
    private readonly RunningMedian _median8 = new(8);
    private readonly RunningMedian _median6 = new(6);

    private readonly double[] _knownRe = new double[StandardFormats.MaxOpeningSymbols * Carriers];
    private readonly double[] _knownIm = new double[StandardFormats.MaxOpeningSymbols * Carriers];
    private readonly double[] _corrRe = new double[MaxSymbols * Carriers];
    private readonly double[] _corrIm = new double[MaxSymbols * Carriers];
    private readonly double[] _hRe = new double[Carriers];
    private readonly double[] _hIm = new double[Carriers];
    private readonly double[] _h2 = new double[Carriers];
    private readonly double[] _hinvRe = new double[Carriers];
    private readonly double[] _hinvIm = new double[Carriers];
    private readonly double[] _var = new double[Carriers];
    private readonly double[] _var2 = new double[Carriers];
    private readonly double[] _noise = new double[Carriers];
    private readonly double[] _rawRe = new double[Carriers];
    private readonly double[] _rawIm = new double[Carriers];
    private readonly double[] _vb = new double[Carriers];
    private readonly double[] _sigma2 = new double[Carriers];
    private readonly double[] _w0 = new double[Carriers];
    private readonly int[] _steady = new int[Carriers];
    private readonly bool[] _isSteady = new bool[Carriers];
    private readonly bool[] _isHot = new bool[Carriers];
    private readonly double[] _yRe = new double[Carriers];
    private readonly double[] _yIm = new double[Carriers];
    private readonly float[] _ladderMissF = new float[LadderStrideF];
    private readonly double[] _ladderWRe = new double[Carriers];
    private readonly double[] _ladderWIm = new double[Carriers];
    private readonly double[] _taus = new double[MaxSymbols];
    private readonly double[] _applied = new double[MaxSymbols];
    private readonly double[] _miss = new double[MaxSymbols];
    private readonly byte[] _loading = new byte[Carriers];
    private readonly byte[] _scratchLoading = new byte[Carriers];
    private readonly byte[] _headerCoded = new byte[StandardFormats.MaxHeaderCodedBits];
    private readonly double[] _scatter = new double[Carriers];
    private readonly double[] _scatterMedian = new double[Carriers];
    private readonly double[] _measured = new double[Carriers];
    private readonly double[] _hkRe = new double[Carriers];
    private readonly double[] _hkIm = new double[Carriers];
    private readonly double[] _vk = new double[Carriers];
    private readonly double[] _h2Re = new double[Carriers];
    private readonly double[] _h2Im = new double[Carriers];
    private readonly double[] _v2 = new double[Carriers];
    private readonly double[] _decidedRe;
    private readonly double[] _decidedIm;
    private readonly double[] _zRe;
    private readonly double[] _zIm;
    private readonly float[] _llr;
    private readonly float[] _flat;
    private readonly byte[] _signBits;
    private readonly byte[] _guess;
    private readonly byte[] _tx;
    private readonly byte[] _info;
    private readonly double[] _refRe = new double[MaxSymbols * Carriers];
    private readonly double[] _refIm = new double[MaxSymbols * Carriers];
    private readonly double[] _fftRe = new double[BurstRenderer.FftSize];
    private readonly double[] _fftIm = new double[BurstRenderer.FftSize];
    private readonly double[] _body = new double[MaxSymbols * SymbolSamples];
    private readonly BlockDecodeJob _blockJob = new();
    private readonly DemapJob _demapJob = new();
    private readonly MapJob _mapJob = new();
    private readonly BurstTransformJob _limitTransformJob = new();
    private readonly LimitFftJob _limitFftJob = new();
    private float[] _floatScratch = new float[1024];
    private byte[] _byteScratch = new byte[1024];

    private bool _valid;
    private bool _followed;
    private bool _measuredValid;
    private int _known;
    private int _training;
    private int _firstWhole;
    private int _cutSamples;
    private int _payloadSymbols;
    private int _guarded;
    private long _stageMark;
    private int _stageBase = 1;
    private bool _measurePending;
    private int _pendingFormat;
    private int _pendingInfoBits;
    private int _pendingCoded;
    private int _measureCalls;

    private bool _begun;
    private BurstHeader _startedHeader;
    private int _fed;
    private int _followedSymbols;
    private int _total;
    private FormatSpec _spec;
    private FormatOpening _opening;
    private int _nb;
    private bool _openingFollowed;
    private int _followFirst;
    private int _followEnd;
    private int _followSteadyCount;
    private int _followListed;
    private double _followScale;
    private double _followNiM1;
    private double _followNqM1;
    private bool _followQuadrature;
    private double _drift;

    /// <summary>When set (by the benchmark or a round dump), each stage of <see cref="Prepare"/> and <see cref="Finish"/> adds its stopwatch ticks to this array at <see cref="ReceiveStage"/> indices plus <see cref="StageContext"/>'s base. Null (the default) times nothing.</summary>
    internal long[]? StageTicks { get; set; }

    /// <summary>Which receive context the stage ticks go to: 0 symbol loop's first attempt, 1 recovery or its rerun, 2 fine round.</summary>
    internal int StageContext
    {
        set => _stageBase = value switch { 0 => 1, 1 => 13, _ => 26 };
    }

    /// <summary>The blocks the last decode left unsatisfied.</summary>
    internal int LastUnsatisfiedBlocks { get; private set; }

    /// <summary>
    /// How much of the payload the soft values of the last receive hold, as a multiple of what it carries: each coded bit counts one less the entropy its soft value leaves, over the
    /// payload's bits. A code cannot be read below one, and these need some more. A symbol read at the wrong delay still looks sure of itself, so this says when a burst was too weak to be worth another try, not when it was nearly read.
    /// </summary>
    internal double InformationHeld(in BurstHeader header)
    {
        FormatSpec spec = StandardFormats.Describe(header.Format);
        double held = 0;
        foreach (float value in _llr.AsSpan(0, _payloadSymbols * spec.Carriers * spec.ConstellationBits))
        {
            double wrong = 1 / (1 + Math.Exp(Math.Abs((double)value)));
            held += 1 + (wrong > 1e-12 ? (wrong * Math.Log2(wrong)) + ((1 - wrong) * Math.Log2(1 - wrong)) : 0);
        }

        return held / StandardFormats.InfoBits(header.Format, _payloadSymbols);
    }

    /// <summary>Path measurements run since this pass was made, for tests of the measure-once path.</summary>
    internal int MeasureCalls => _measureCalls;

    private void StartStage()
    {
        if (StageTicks is not null)
        {
            _stageMark = Stopwatch.GetTimestamp();
        }
    }

    private void MarkStage(int offset)
    {
        if (StageTicks is { } ticks)
        {
            long now = Stopwatch.GetTimestamp();
            ticks[_stageBase + offset] += now - _stageMark;
            _stageMark = now;
        }
    }

    /// <summary>Makes a pass, with every buffer for the longest burst.</summary>
    internal PayloadPass(PayloadReceiver? owner = null)
    {
        _owner = owner;
        PoolScratch.Prepare();
        RealFft.Prepare();
        _demapJob.Owner = this;
        _mapJob.Owner = this;
        for (int o = 0; o < 3; o++)
        {
            int nb = HeaderReader.OpeningCarriers((FormatOpening)o);
            _smooth5[o] = new QuadraticSmoother(nb, 5);
            _smooth3[o] = new QuadraticSmoother(nb, 3);
        }

        int info = 0;
        int coded = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec s = StandardFormats.Describe(n);
            info = Math.Max(info, StandardFormats.InfoBits(n, StandardFormats.MaxSymbols));
            coded = Math.Max(coded, s.Carriers * s.ConstellationBits * StandardFormats.MaxSymbols);
        }

        _info = new byte[info];
        _guess = new byte[coded];
        _tx = new byte[coded];
        _signBits = new byte[coded];
        _llr = new float[coded];
        _flat = new float[coded];
        _decidedRe = new double[StandardFormats.MaxSymbols * Carriers];
        _decidedIm = new double[StandardFormats.MaxSymbols * Carriers];
        _zRe = new double[StandardFormats.MaxSymbols * Carriers];
        _zIm = new double[StandardFormats.MaxSymbols * Carriers];
    }

    /// <summary>Whether the last call computed anything (it was accepted).</summary>
    internal bool HasResult => _valid;

    /// <summary>What follows the next burst's timing, when its payload is BPSK or QPSK. Set before the burst is begun.</summary>
    internal PayloadFollower Follower { get; set; }

    /// <summary>Symbols the opening has (training and header) for the last burst: the first payload symbol's index in <see cref="Delays"/> and <see cref="Miss"/>.</summary>
    internal int KnownSymbols => _valid ? _known : 0;

    /// <summary>The delay found for each symbol of the last burst, the opening's first, in seconds: what was left in the symbol as it was given, and was taken out.</summary>
    internal ReadOnlySpan<double> Delays => _valid ? _taus.AsSpan(0, _known + _payloadSymbols) : default;

    /// <summary>The delay found for each symbol, as <see cref="Delays"/>, once the symbols have been fed and followed (before <see cref="Finish"/>, and after it). On a payload the clock filter follows, <see cref="SmoothClock"/> (which Finish runs) reads them again from the whole burst.</summary>
    internal ReadOnlySpan<double> FollowedDelays => _followed ? _taus.AsSpan(0, _known + _payloadSymbols) : default;

    /// <summary>The delays found so far, in symbol order, while the symbols are being fed: the opening's once its last symbol is fed, then each payload symbol's after it is fed.</summary>
    internal ReadOnlySpan<double> FollowedDelaysSoFar => _begun && _openingFollowed ? _taus.AsSpan(0, _followedSymbols) : default;

    /// <summary>Each symbol's mean squared miss from its constellation points, in units of the noise expected.</summary>
    internal ReadOnlySpan<double> Miss => _valid ? _miss.AsSpan(0, _known + _payloadSymbols) : default;

    /// <summary>The carriers the tone guard raised the noise estimate on in the last burst (over all 333, as the prototype counts).</summary>
    internal int GuardedCarriers => _valid ? _guarded : 0;

    /// <summary>The decided symbols of the last burst: the carriers rebuilt from the decoder's best guess at every coded bit, payload symbols times 333, real parts.</summary>
    internal ReadOnlySpan<double> DecidedReal => _valid ? _decidedRe.AsSpan(0, _payloadSymbols * Carriers) : default;

    /// <summary>The decided symbols' imaginary parts, laid out as <see cref="DecidedReal"/>.</summary>
    internal ReadOnlySpan<double> DecidedImaginary => _valid ? _decidedIm.AsSpan(0, _payloadSymbols * Carriers) : default;

    /// <summary>The measured quality of the path on each of the 333 carriers (a power ratio), when the last burst's check passed; empty otherwise.</summary>
    internal ReadOnlySpan<double> Quality => _valid && _measuredValid ? _measured : default;

    private readonly double[] _openingLow = new double[StandardFormats.Lows];

    /// <summary>
    /// What the opening measured on the first four tones of each low edge by themselves, a power ratio, when the last burst's check passed; empty otherwise. <see cref="Quality"/> is smoothed over
    /// seven tones there, which is wider than the step from one low edge to the next and would read a cut edge as better than it is.
    /// </summary>
    internal ReadOnlySpan<double> OpeningLowQuality => _valid && _measuredValid ? _openingLow : default;

    /// <summary>The first training symbol of the burst's opening that arrived whole (see <see cref="OpeningStart"/>): 0 for a whole opening, the opening's training symbols when none did. Set once the opening's symbols are fed.</summary>
    internal int FirstWholeSymbol => _begun && _openingFollowed ? _firstWhole : 0;

    /// <summary>How much of the burst's opening did not arrive, samples; 0 for a whole opening.</summary>
    internal int CutSamples => _begun && _openingFollowed ? _cutSamples : 0;

    /// <summary>Whether the last burst's quality collapsed part-way (see <see cref="IsSudden"/>).</summary>
    internal bool Sudden => _valid && IsSudden(_miss.AsSpan(0, _known + _payloadSymbols), _known);

    /// <summary>
    /// Begins a pass with the burst's header: clears the last result, checks what the header names and builds the opening's
    /// known symbols and loading. False when the header is not one this receiver reads. Feed the burst's symbols in order
    /// with <see cref="FeedSymbol"/> afterwards, or read a whole capture at once with <see cref="Prepare"/>.
    /// </summary>
    internal bool Begin(in BurstHeader header, ReadOnlySpan<byte> headerBits, int payloadRoom)
    {
        _valid = false;
        _followed = false;
        _measuredValid = false;
        _measurePending = false;
        _guarded = 0;
        LastUnsatisfiedBlocks = 0;
        _begun = false;
        _fed = 0;
        _followedSymbols = 0;
        _openingFollowed = false;
        _clockSmoothed = false;
        _total = 0;
        OpeningLayout layout = _owner?.Layout ?? OpeningLayout.Current;
        if (!Readable(header, layout))
        {
            return false;
        }

        int headerBitCount = BurstHeaderCodec.BitCount(header);
        if (headerBits.Length < headerBitCount)
        {
            throw new ArgumentException("Need the header's bits.", nameof(headerBits));
        }

        headerBits = headerBits[..headerBitCount];

        int room = PayloadCodec.Capacity(header.Format, header.PayloadSymbols);
        if (payloadRoom < room)
        {
            throw new ArgumentException($"Need room for {room} payload bytes.", "payload");
        }

        FormatSpec spec = StandardFormats.Describe(header.Format);
        FormatOpening opening = spec.Opening;
        int training = layout.TrainingSymbols(opening);
        int nb = HeaderReader.OpeningCarriers(opening);
        int known = training + layout.HeaderSymbols(opening);
        int symbols = header.PayloadSymbols;
        int n = known + symbols;
        _known = known;
        _training = training;
        _firstWhole = 0;
        _cutSamples = 0;
        _payloadSymbols = symbols;
        _startedHeader = header;
        _spec = spec;
        _opening = opening;
        _nb = nb;
        _total = n;

        // The opening as known symbols, at the format's level gain, and the format's loading.
        StartStage();
        double gain = Math.Sqrt((double)spec.Carriers / nb);
        BurstGrid.BuildOpening(layout, opening, headerBits, gain, _knownRe, _knownIm, _scratchLoading, _headerCoded);
        _loading.AsSpan().Clear();
        _loading.AsSpan(spec.FirstCarrier, spec.Carriers).Fill((byte)spec.ConstellationBits);
        _transform.BeginSymbols(n);
        _applied.AsSpan(0, n).Clear();
        MarkStage(0);
        _begun = true;
        return true;
    }

    /// <summary>
    /// The first half of a receive for a whole capture: begin with the header, feed every symbol and follow its delay.
    /// False when the call was refused as <see cref="PayloadReceiver"/> refuses it. <paramref name="applied"/> is the delay
    /// already taken out of each symbol by resampling the capture (see <see cref="FeedSymbol"/>); empty for none.
    /// </summary>
    internal bool Prepare(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, int payloadRoom, ReadOnlySpan<double> applied = default)
    {
        if (!Begin(header, headerBits, payloadRoom))
        {
            return false;
        }

        if (start < 0 || capture.Length - start < _total * SymbolSamples)
        {
            _begun = false;
            return false;
        }

        if (!applied.IsEmpty)
        {
            applied.Slice(0, _total).CopyTo(_applied);
        }

        // Transform every symbol, on the helper pool when free, then the opening's channel and noise and the follow steps.
        StartStage();
        _transform.TransformParallel(capture, start, _total);
        MarkStage(0);
        StartStage();
        ChannelNoise();
        MarkStage(1);
        StartStage();
        ReadOnlySpan<double> rawRe = _transform.Real;
        ReadOnlySpan<double> rawIm = _transform.Imaginary;
        FollowBegin(_spec);
        for (int k = 0; k < _total; k++)
        {
            FollowSymbol(rawRe, rawIm, k);
        }

        _fed = _total;
        _followedSymbols = _total;
        _openingFollowed = true;
        _followed = true;
        MarkStage(2);
        return true;
    }

    /// <summary>
    /// Feeds the next symbol in order: its transform, and its delay step. The opening's channel and noise and its own delay
    /// steps run once the opening's last symbol is fed. The symbol's 2112 samples start with its cyclic prefix.
    /// <paramref name="applied"/> is the delay already taken out of this symbol by resampling the capture (seconds, at the
    /// symbol's middle; none on a first pass): the clock filter counts the far clock's delay as that plus what it finds left.
    /// </summary>
    internal void FeedSymbol(ReadOnlySpan<float> symbol, double applied = 0)
    {
        if (!_begun)
        {
            throw new InvalidOperationException("FeedSymbol needs a pass started by Begin.");
        }

        if (_fed >= _total)
        {
            throw new InvalidOperationException("Every symbol has already been fed.");
        }

        if (symbol.Length < SymbolSamples)
        {
            throw new ArgumentException("A symbol needs its 2112 samples.", nameof(symbol));
        }

        int k = _fed;
        _applied[k] = applied;
        StartStage();
        _transform.TransformSymbol(symbol, 0, k);
        _fed = k + 1;
        MarkStage(0);
        if (!_openingFollowed && _fed == _known)
        {
            StartStage();
            ChannelNoise();
            MarkStage(1);
            StartStage();
            ReadOnlySpan<double> rawRe = _transform.Real;
            ReadOnlySpan<double> rawIm = _transform.Imaginary;
            FollowBegin(_spec);
            for (int j = 0; j < _known; j++)
            {
                FollowSymbol(rawRe, rawIm, j);
            }

            _followedSymbols = _known;
            _openingFollowed = true;
            MarkStage(2);
        }
        else if (_openingFollowed && k >= _known)
        {
            StartStage();
            FollowSymbol(_transform.Real, _transform.Imaginary, k);
            _followedSymbols = k + 1;
            MarkStage(2);
        }

        if (_followedSymbols == _total)
        {
            _followed = true;
        }
    }

    /// <summary>
    /// Feeds <paramref name="count"/> consecutive symbols in order, their samples contiguous in <paramref name="symbols"/>:
    /// the transforms on the helper pool when helpers are free, then each symbol's delay step as <see cref="FeedSymbol"/> runs it.
    /// <paramref name="applied"/> holds the delay already taken out of each of them, as <see cref="FeedSymbol"/> takes it; empty for none.
    /// </summary>
    internal void FeedSymbols(ReadOnlySpan<float> symbols, int count, ReadOnlySpan<double> applied = default)
    {
        if (!_begun)
        {
            throw new InvalidOperationException("FeedSymbols needs a pass started by Begin.");
        }

        if (count < 1 || _fed + count > _total)
        {
            throw new InvalidOperationException("FeedSymbols needs one or more symbols still to feed.");
        }

        if (symbols.Length < count * SymbolSamples)
        {
            throw new ArgumentException("The symbols need 2112 samples each.", nameof(symbols));
        }

        int first = _fed;
        if (!applied.IsEmpty)
        {
            applied.Slice(0, count).CopyTo(_applied.AsSpan(first));
        }

        StartStage();
        _transform.TransformRowsParallel(symbols, 0, first, count);
        _fed = first + count;
        MarkStage(0);
        ReadOnlySpan<double> rawRe = _transform.Real;
        ReadOnlySpan<double> rawIm = _transform.Imaginary;
        for (int index = 0; index < count; index++)
        {
            int k = first + index;
            if (!_openingFollowed && k + 1 == _known)
            {
                StartStage();
                ChannelNoise();
                MarkStage(1);
                StartStage();
                FollowBegin(_spec);
                for (int j = 0; j < _known; j++)
                {
                    FollowSymbol(rawRe, rawIm, j);
                }

                _followedSymbols = _known;
                _openingFollowed = true;
                MarkStage(2);
            }
            else if (_openingFollowed && k >= _known)
            {
                StartStage();
                FollowSymbol(rawRe, rawIm, k);
                _followedSymbols = k + 1;
                MarkStage(2);
            }
        }

        if (_followedSymbols == _total)
        {
            _followed = true;
        }
    }

    private void ChannelNoise()
    {
        ReadOnlySpan<double> rawRe = _transform.Real;
        ReadOnlySpan<double> rawIm = _transform.Imaginary;

        // The channel and the noise from the known symbols, header included: every one that arrived. A start that was cut off (a transmitter slow to key) is left out, so that
        // the symbols that are missing are not averaged in as if the path had lost them (M0LTE.OfdmFm#133).
        _firstWhole = OpeningStart.Find(rawRe, rawIm, _knownRe, _knownIm, _training, _known - _training, _nb, out _cutSamples, out bool keyUp);
        if (!keyUp || _owner is { LeaveOutCutStart: false })
        {
            // Not the shape a key-up leaves, or the station does not take this shortfall for a key-up's: the start stays in, as the path's own.
            _firstWhole = 0;
            _cutSamples = 0;
        }

        Channel(rawRe, rawIm, _knownRe, _knownIm, _firstWhole, _known, _nb, _smooth5[(int)_opening], _hRe, _hIm);
        Noise(rawRe, rawIm, _knownRe, _knownIm, _firstWhole, _known, _nb, _hRe, _hIm, _median12, _var);
        for (int c = 0; c < Carriers; c++)
        {
            _var[c] = Math.Max(_var[c], VarianceFloor);
            _h2[c] = (_hRe[c] * _hRe[c]) + (_hIm[c] * _hIm[c]);
            double d = Math.Max(_h2[c], VarianceFloor);
            _hinvRe[c] = _hRe[c] / d;
            _hinvIm[c] = -_hIm[c] / d;
        }
    }
    /// <summary>The second half of a receive, for the burst <see cref="Prepare"/> last took in: the payload read, decoded and checked, and the path measured.</summary>
    internal PayloadReceiveResult Finish(in BurstHeader header, Span<byte> payload) => FinishCore(header, payload, deferMeasure: false);

    // As Finish, leaving a passing check's path measurement to MeasurePending so a caller that receives several times measures only the receive it keeps.
    internal PayloadReceiveResult FinishDeferred(in BurstHeader header, Span<byte> payload) => FinishCore(header, payload, deferMeasure: true);

    private PayloadReceiveResult FinishCore(in BurstHeader header, Span<byte> payload, bool deferMeasure)
    {
        if (!_begun || _fed != _total || !_followed)
        {
            throw new InvalidOperationException("Finish needs every symbol fed to a pass started by Begin.");
        }

        if (header != _startedHeader)
        {
            throw new InvalidOperationException("Finish's header differs from the one Begin started the pass with.");
        }

        SmoothClock();

        FormatSpec spec = StandardFormats.Describe(header.Format);
        int nb = HeaderReader.OpeningCarriers(spec.Opening);
        int known = _known;
        int symbols = _payloadSymbols;
        int n = known + symbols;

        // Equalise the payload symbols and read them: soft values, then the tone guard, then soft values again.
        StartStage();
        int perSymbol = spec.Carriers * spec.ConstellationBits;
        int coded = symbols * perSymbol;
        Span<float> llr = _llr.AsSpan(0, coded);
        ReadOnlySpan<double> zRe = _zRe.AsSpan(0, symbols * Carriers);
        ReadOnlySpan<double> zIm = _zIm.AsSpan(0, symbols * Carriers);
        if (BlockDecodePool.HelpersAvailable(symbols))
        {
            for (int c = 0; c < Carriers; c++)
            {
                _noise[c] = _var[c] / Math.Max(_h2[c], VarianceFloor);
            }

            _demapJob.Owner = this;
            _demapJob.Known = known;
            _demapJob.PerSymbol = perSymbol;
            BlockDecodePool.Run(_demapJob, symbols);
        }
        else
        {
            for (int s = 0; s < symbols; s++)
            {
                int at = (known + s) * Carriers;
                int o = s * Carriers;
                for (int c = 0; c < Carriers; c++)
                {
                    double yr = _corrRe[at + c];
                    double yi = _corrIm[at + c];
                    _zRe[o + c] = (yr * _hinvRe[c]) - (yi * _hinvIm[c]);
                    _zIm[o + c] = (yr * _hinvIm[c]) + (yi * _hinvRe[c]);
                }
            }

            for (int c = 0; c < Carriers; c++)
            {
                _noise[c] = _var[c] / Math.Max(_h2[c], VarianceFloor);
            }

            Demapper.DemapPayload(zRe, zIm, _noise, _loading, symbols, llr);
        }

        MarkStage(3);

        // The tone guard: carriers whose scatter about the nearest decided points is far above its neighbours' get the variance they show.
        for (int i = 0; i < coded; i++)
        {
            _signBits[i] = llr[i] < 0 ? (byte)1 : (byte)0;
        }

        for (int s = 0; s < symbols; s++)
        {
            Constellation.MapSymbol(_signBits.AsSpan(s * perSymbol, perSymbol), _loading, _decidedRe.AsSpan(s * Carriers, Carriers), _decidedIm.AsSpan(s * Carriers, Carriers));
        }

        for (int c = 0; c < Carriers; c++)
        {
            double sum = 0;
            for (int s = 0; s < symbols; s++)
            {
                int at = (s * Carriers) + c;
                double dr = _corrRe[((known + s) * Carriers) + c] - ((_hRe[c] * _decidedRe[at]) - (_hIm[c] * _decidedIm[at]));
                double di = _corrIm[((known + s) * Carriers) + c] - ((_hRe[c] * _decidedIm[at]) + (_hIm[c] * _decidedRe[at]));
                sum += (dr * dr) + (di * di);
            }

            _scatter[c] = sum / symbols;
        }

        MarkStage(4);
        _median8.Apply(_scatter, _scatterMedian);
        int hot = 0;
        for (int c = 0; c < Carriers; c++)
        {
            bool isHot = _scatter[c] > Guard * _scatterMedian[c];
            _isHot[c] = isHot;
            _var2[c] = isHot ? Math.Max(_var[c], _scatter[c]) : _var[c];
            if (isHot)
            {
                hot++;
            }

            _noise[c] = _var2[c] / Math.Max(_h2[c], VarianceFloor);
        }

        _guarded = hot;

        // Only the hot carriers' variances changed: the others' soft values are the first demap's, which this overwrites with nothing different.
        if (hot > 0)
        {
            Demapper.DemapCarriers(zRe, zIm, _noise, _loading, symbols, _isHot, llr);
        }

        MarkStage(5);

        // Decode, block by block.
        int infoBits = StandardFormats.InfoBits(header.Format, symbols);
        Span<float> flat = _flat.AsSpan(0, coded);
        _interleaver.Deinterleave<float>(llr, flat);
        MarkStage(6);
        PayloadCode code = _codes.Get(infoBits, coded);
        EnsureScratch(code);
        Span<byte> info = _info.AsSpan(0, infoBits);
        Span<byte> guess = _guess.AsSpan(0, coded);

        // The code blocks are independent once the soft values are in order: several cores decode them, with the serial decode's result bit for bit.
        bool all = BlockDecodePool.Decode(_blockJob, code, _flat, _info, _guess, _floatScratch, _byteScratch);
        LastUnsatisfiedBlocks = _blockJob.Unsatisfied;
        MarkStage(7);

        // The best guess at every coded bit, as the carriers a later stage rebuilds the burst from.
        Span<byte> tx = _tx.AsSpan(0, coded);
        _interleaver.Interleave<byte>(guess, tx);
        if (BlockDecodePool.HelpersAvailable(symbols))
        {
            _mapJob.Owner = this;
            _mapJob.Bits = _tx;
            _mapJob.OutRe = _decidedRe;
            _mapJob.OutIm = _decidedIm;
            _mapJob.Base = 0;
            _mapJob.PerSymbol = perSymbol;
            BlockDecodePool.Run(_mapJob, symbols);
        }
        else
        {
            for (int s = 0; s < symbols; s++)
            {
                Constellation.MapSymbol(tx.Slice(s * perSymbol, perSymbol), _loading, _decidedRe.AsSpan(s * Carriers, Carriers), _decidedIm.AsSpan(s * Carriers, Carriers));
            }
        }

        MarkStage(8);
        _valid = true;
        bool passed = PayloadCodec.TryDecode(info, header.Sender, header.Destination, header.BurstNumber, payload, out int length);
        MarkStage(9);
        if (passed)
        {
            if (deferMeasure)
            {
                _measurePending = true;
                _pendingFormat = header.Format;
                _pendingInfoBits = infoBits;
                _pendingCoded = coded;
            }
            else
            {
                Measure(spec, code, info, known, n, nb, symbols, perSymbol, coded);
                _measuredValid = true;
            }
        }

        if (!deferMeasure)
        {
            MarkStage(10);
        }

        return new PayloadReceiveResult(true, all, passed, passed ? length : 0, hot);
    }

    /// <summary>Measures the path against the last receive when <see cref="FinishDeferred"/> passed; true when it did.</summary>
    internal bool MeasurePending()
    {
        if (!_valid || !_measurePending)
        {
            return false;
        }

        _measurePending = false;
        FormatSpec spec = StandardFormats.Describe(_pendingFormat);
        int nb = HeaderReader.OpeningCarriers(spec.Opening);
        int known = _known;
        int symbols = _payloadSymbols;
        int n = known + symbols;
        int perSymbol = spec.Carriers * spec.ConstellationBits;
        PayloadCode code = _codes.Get(_pendingInfoBits, _pendingCoded);
        StartStage();
        Measure(spec, code, _info.AsSpan(0, _pendingInfoBits), known, n, nb, symbols, perSymbol, _pendingCoded);
        MarkStage(10);
        _measuredValid = true;
        return true;
    }

    private void EnsureScratch(PayloadCode code)
    {
        if (_floatScratch.Length < code.DecodeScratchLength)
        {
            _floatScratch = new float[code.DecodeScratchLength];
        }

        if (_byteScratch.Length < code.ScratchLength)
        {
            _byteScratch = new byte[code.ScratchLength];
        }
    }

    // The prototype's channel(): per carrier on the band, the sum over the rows of y times the conjugate of the reference over the sum of the
    // reference's power, smoothed (no smoother: as it is, which a half-window of 1 is); one beyond the band. The rows are from the first that arrived whole.
    private void Channel(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> refRe, ReadOnlySpan<double> refIm, int from, int rows, int nb, QuadraticSmoother? smoother, Span<double> hRe, Span<double> hIm)
    {
        for (int c = 0; c < nb; c++)
        {
            double sr = 0;
            double si = 0;
            double p = 0;
            for (int k = from; k < rows; k++)
            {
                int at = (k * Carriers) + c;
                sr += (yRe[at] * refRe[at]) + (yIm[at] * refIm[at]);
                si += (yIm[at] * refRe[at]) - (yRe[at] * refIm[at]);
                p += (refRe[at] * refRe[at]) + (refIm[at] * refIm[at]);
            }

            double d = Math.Max(p, VarianceFloor);
            _rawRe[c] = sr / d;
            _rawIm[c] = si / d;
        }

        if (smoother is null)
        {
            _rawRe.AsSpan(0, nb).CopyTo(hRe);
            _rawIm.AsSpan(0, nb).CopyTo(hIm);
        }
        else
        {
            smoother.Smooth(_rawRe, _rawIm, hRe, hIm);
        }

        for (int c = nb; c < Carriers; c++)
        {
            hRe[c] = 1;
            hIm[c] = 0;
        }
    }

    // The prototype's noise(): the mean over the rows of the squared difference between y and the channel times the reference, per carrier
    // on the band, then a running median when there is one; one beyond the band.
    private void Noise(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> refRe, ReadOnlySpan<double> refIm, int from, int rows, int nb, ReadOnlySpan<double> hRe, ReadOnlySpan<double> hIm, RunningMedian? median, Span<double> v)
    {
        for (int c = 0; c < nb; c++)
        {
            double sum = 0;
            for (int k = from; k < rows; k++)
            {
                int at = (k * Carriers) + c;
                double dr = yRe[at] - ((hRe[c] * refRe[at]) - (hIm[c] * refIm[at]));
                double di = yIm[at] - ((hRe[c] * refIm[at]) + (hIm[c] * refRe[at]));
                sum += (dr * dr) + (di * di);
            }

            _vb[c] = sum / (rows - from);
        }

        if (median is null)
        {
            _vb.AsSpan(0, nb).CopyTo(v);
        }
        else
        {
            median.Apply(_vb.AsSpan(0, nb), v.Slice(0, nb));
        }

        for (int c = nb; c < Carriers; c++)
        {
            v[c] = 1;
        }
    }

    // The prototype's follow(): each symbol's own delay found from the symbol and taken out, written to the corrected symbols, the delays
    // (seconds) and the misses. BPSK and QPSK payloads are followed by the clock filter instead (PayloadPass.Clock.cs).
    private void FollowBegin(FormatSpec spec)
    {
        _clockFollowed = spec.ConstellationBits <= ClockFollowedBits && Follower != PayloadFollower.Old;
        int used = spec.Carriers;
        Constellation constellation = Constellation.For(spec.ConstellationBits);
        double scale = constellation.HalfDistance;
        int mi = (spec.ConstellationBits + 1) / 2;
        int mq = spec.ConstellationBits / 2;
        _followScale = scale;
        _followNiM1 = (1 << mi) - 1;
        _followNqM1 = mq == 0 ? 0 : (1 << mq) - 1;
        _followQuadrature = mq != 0;
        int first = spec.FirstCarrier;
        int end = first + used;
        _followFirst = first;
        _followEnd = end;

        // Only carriers whose noise rarely moves a point across a boundary are used at all. The payload's own tones, from its first to its last.
        int steadyCount = 0;
        _isSteady.AsSpan(0, first).Clear();
        for (int c = first; c < end; c++)
        {
            double sigma = Math.Sqrt(_var[c] / Math.Max(_h2[c], VarianceFloor) / 2);
            _sigma2[c] = sigma * sigma;
            _w0[c] = _h2[c] / _var[c];
            bool steady = scale > 1.5 * sigma;
            _isSteady[c] = steady;
            if (steady)
            {
                steadyCount++;
            }
        }

        if (steadyCount < 12)
        {
            steadyCount = used;
            for (int c = first; c < end; c++)
            {
                _isSteady[c] = true;
            }
        }

        int listed = 0;
        for (int c = first; c < end; c++)
        {
            if (_isSteady[c])
            {
                _steady[listed++] = c;
            }
        }

        for (int c = end; c < Carriers; c++)
        {
            _isSteady[c] = false;
        }

        _followSteadyCount = steadyCount;
        _followListed = listed;
        _drift = 0;
    }

    private void FollowSymbol(ReadOnlySpan<double> rawRe, ReadOnlySpan<double> rawIm, int k)
    {
        if (_clockFollowed)
        {
            FollowClock(rawRe, rawIm, k);
            return;
        }

        int first = _followFirst;
        int end = _followEnd;
        double scale = _followScale;
        double niM1 = _followNiM1;
        double nqM1 = _followNqM1;
        bool quadrature = _followQuadrature;
        int listed = _followListed;
        int steadyCount = _followSteadyCount;
        bool isKnown = k < _known;
        int whole = _firstWhole;
        int row = k * Carriers;
        if (k < whole)
        {
            // A symbol of a start that was cut off: there is nothing in it to follow, and the first whole symbol starts the delay afresh.
            rawRe.Slice(row, Carriers).CopyTo(_corrRe.AsSpan(row, Carriers));
            rawIm.Slice(row, Carriers).CopyTo(_corrIm.AsSpan(row, Carriers));
            _miss[k] = 0;
            _taus[k] = 0;
            return;
        }

        double tau = k > whole ? _taus[k - 1] + _drift : 0.0;
        for (int c = 0; c < Carriers; c++)
        {
            _yRe[c] = rawRe[row + c];
            _yIm[c] = rawIm[row + c];
        }

        Rotate(tau);

        // The ladder: the delay that leaves the steady carriers nearest their points, chosen by the float sums and the double
        // sums they shortlist (see ChooseLadderStep).
        int pick = ChooseLadderStep(_yRe, _yIm, _hinvRe, _hinvIm, _knownRe, _knownIm, _sigma2, _steady, listed, isKnown, row,
            scale, niM1, nqM1, quadrature, _ladderMissF, _ladderWRe, _ladderWIm, fullDouble: false);

        RotateByStep(pick);
        tau += Ladder[pick];

        // The fine measurement: a carrier votes only while its decided point could not have been pushed across a boundary by an error of the size still in doubt.
        for (int stage = 0; stage < Doubts.Length; stage++)
        {
            double doubt = Doubts[stage];
            double num = 0;
            double den = 0;
            int votes = 0;
            for (int c = first; c < end; c++)
            {
                double rr;
                double ri;
                if (isKnown)
                {
                    rr = _knownRe[row + c];
                    ri = _knownIm[row + c];
                }
                else
                {
                    if (!_isSteady[c])
                    {
                        continue;
                    }

                    double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
                    double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
                    Nearest(zr, zi, scale, niM1, nqM1, quadrature, out rr, out ri);
                    double mag = Math.Sqrt((rr * rr) + (ri * ri));
                    if (!(mag * ((TwoPiF[c] * doubt) + 0.01) < 0.5 * scale))
                    {
                        continue;
                    }
                }

                // angle of y times the conjugate of (h times the reference)
                double pr = (_hRe[c] * rr) - (_hIm[c] * ri);
                double pi = (_hRe[c] * ri) + (_hIm[c] * rr);
                double ang = Math.Atan2((_yIm[c] * pr) - (_yRe[c] * pi), (_yRe[c] * pr) + (_yIm[c] * pi));
                if (!(Math.Abs(ang) < 0.35))
                {
                    continue;
                }

                double w = _w0[c] * ((rr * rr) + (ri * ri));
                if (w != 0)
                {
                    votes++;
                }

                num += w * ang * Freq[c];
                den += w * Freq[c] * Freq[c];
            }

            if (votes < 12)
            {
                continue;
            }

            double step = -num / den / (2 * Math.PI);
            Rotate(step);
            tau += step;
        }

        for (int c = 0; c < Carriers; c++)
        {
            _corrRe[row + c] = _yRe[c];
            _corrIm[row + c] = _yIm[c];
        }

        double missSum = 0;
        for (int j = 0; j < listed; j++)
        {
            int c = _steady[j];
            double zr = (_yRe[c] * _hinvRe[c]) - (_yIm[c] * _hinvIm[c]);
            double zi = (_yRe[c] * _hinvIm[c]) + (_yIm[c] * _hinvRe[c]);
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

        _miss[k] = missSum / Math.Max(1, steadyCount);
        if (k > whole)
        {
            double move = tau - _taus[k - 1];
            _drift = k == whole + 1 ? move : (0.8 * _drift) + (0.2 * move);
        }

        _taus[k] = tau;
    }
    // Turns the working symbol's carriers by a delay: carrier c by 2 pi f delay.
    private void Rotate(double delay)
    {
        for (int c = 0; c < Carriers; c++)
        {
            double th = TwoPiF[c] * delay;
            (double sn, double cs) = Math.SinCos(th);
            double r = (_yRe[c] * cs) - (_yIm[c] * sn);
            _yIm[c] = (_yRe[c] * sn) + (_yIm[c] * cs);
            _yRe[c] = r;
        }
    }

    // Rotate(Ladder[step]) from the ladder's table, which holds the same cosines and sines (computed from the same products) as Rotate would.
    private void RotateByStep(int step)
    {
        for (int c = 0; c < Carriers; c++)
        {
            double cs = TurnRe[(c * LadderStride) + step];
            double sn = TurnIm[(c * LadderStride) + step];
            double r = (_yRe[c] * cs) - (_yIm[c] * sn);
            _yIm[c] = (_yRe[c] * sn) + (_yIm[c] * cs);
            _yRe[c] = r;
        }
    }

    // Measures the path against the burst as the sender's peak limit left it: the decoded payload re-encoded, the opening, the limit, then
    // the channel and the noise on every carrier.
    private void Measure(FormatSpec spec, PayloadCode code, ReadOnlySpan<byte> info, int known, int n, int nb, int symbols, int perSymbol, int coded)
    {
        _measureCalls++;
        _owner?.CountMeasure();
        Span<byte> reCoded = _guess.AsSpan(0, coded);
        code.Encode(info, reCoded, _byteScratch);
        Span<byte> tx = _tx.AsSpan(0, coded);
        _interleaver.Interleave<byte>(reCoded, tx);
        _knownRe.AsSpan(0, known * Carriers).CopyTo(_refRe);
        _knownIm.AsSpan(0, known * Carriers).CopyTo(_refIm);
        if (BlockDecodePool.HelpersAvailable(symbols))
        {
            _mapJob.Owner = this;
            _mapJob.Bits = _tx;
            _mapJob.OutRe = _refRe;
            _mapJob.OutIm = _refIm;
            _mapJob.Base = known * Carriers;
            _mapJob.PerSymbol = perSymbol;
            BlockDecodePool.Run(_mapJob, symbols);
        }
        else
        {
            for (int s = 0; s < symbols; s++)
            {
                int at = (known + s) * Carriers;
                Constellation.MapSymbol(tx.Slice(s * perSymbol, perSymbol), _loading, _refRe.AsSpan(at, Carriers), _refIm.AsSpan(at, Carriers));
            }
        }

        Limit(_refRe, _refIm, n, spec.DriveDb);
        FormatOpening opening = spec.Opening;
        ReadOnlySpan<double> corrRe = _corrRe.AsSpan(0, n * Carriers);
        ReadOnlySpan<double> corrIm = _corrIm.AsSpan(0, n * Carriers);

        // Every symbol that arrived is now a pilot: the channel from all of them (as it is, no smoothing), the noise as it is. A start that was cut off is left out, as it was for the read.
        Channel(corrRe, corrIm, _refRe, _refIm, _firstWhole, n, nb, null, _h2Re, _h2Im);
        Noise(corrRe, corrIm, _refRe, _refIm, _firstWhole, n, nb, _h2Re, _h2Im, null, _v2);

        // The first four tones of each low edge by themselves, from the opening's symbols: the channel unsmoothed, so that a strong tone beside a cut does not lend them anything.
        int arrived = known - _firstWhole;
        Channel(corrRe, corrIm, _refRe, _refIm, _firstWhole, known, nb, null, _hkRe, _hkIm);
        Noise(corrRe, corrIm, _refRe, _refIm, _firstWhole, known, nb, _hkRe, _hkIm, null, _vk);
        for (int low = 0; low < _openingLow.Length; low++)
        {
            double power = 0;
            double noise = 0;
            for (int c = 4 * low; c < 4 * (low + 1); c++)
            {
                power += (_hkRe[c] * _hkRe[c]) + (_hkIm[c] * _hkIm[c]);
                noise += _vk[c];
            }

            // the scatter of so many symbols about their own mean is short by one symbol's share, and the mean itself holds that much noise
            // (one symbol alone has no scatter, and says nothing)
            noise = Math.Max(noise * arrived / Math.Max(arrived - 1, 1), VarianceFloor);
            _openingLow[low] = arrived < 2 ? double.NaN : Math.Max(power - (noise / arrived), 0) / noise;
        }

        // The carriers outside the format's (above its last tone, or below its first): the channel from the opening's symbols alone, smoothed across 7, the noise a running median across 13.
        Channel(corrRe, corrIm, _refRe, _refIm, _firstWhole, known, nb, _smooth3[(int)opening], _hkRe, _hkIm);
        Noise(corrRe, corrIm, _refRe, _refIm, _firstWhole, known, nb, _hkRe, _hkIm, _median6, _vk);
        for (int c = 0; c < Carriers; c++)
        {
            if (c >= spec.FirstCarrier && c < spec.FirstCarrier + spec.Carriers)
            {
                double h2 = (_h2Re[c] * _h2Re[c]) + (_h2Im[c] * _h2Im[c]);
                _measured[c] = h2 / Math.Max(_v2[c], VarianceFloor);
            }
            else
            {
                double h2 = (_hkRe[c] * _hkRe[c]) + (_hkIm[c] * _hkIm[c]);
                _measured[c] = h2 / Math.Max(_vk[c], VarianceFloor);
            }
        }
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

    private sealed class DemapJob : PoolJob
    {
        internal PayloadPass Owner = null!;
        internal int Known;
        internal int PerSymbol;

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            int s = index;
            int at = (Known + s) * Carriers;
            int o = s * Carriers;
            for (int c = 0; c < Carriers; c++)
            {
                double yr = Owner._corrRe[at + c];
                double yi = Owner._corrIm[at + c];
                Owner._zRe[o + c] = (yr * Owner._hinvRe[c]) - (yi * Owner._hinvIm[c]);
                Owner._zIm[o + c] = (yr * Owner._hinvIm[c]) + (yi * Owner._hinvRe[c]);
            }

            Demapper.DemapSymbol(Owner._zRe.AsSpan(o, Carriers), Owner._zIm.AsSpan(o, Carriers), Owner._noise, Owner._loading, Owner._llr.AsSpan(s * PerSymbol, PerSymbol));
        }
    }

    private sealed class MapJob : PoolJob
    {
        internal PayloadPass Owner = null!;
        internal byte[] Bits = [];
        internal double[] OutRe = [];
        internal double[] OutIm = [];
        internal int Base;
        internal int PerSymbol;

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            int at = Base + (index * Carriers);
            Constellation.MapSymbol(Bits.AsSpan(index * PerSymbol, PerSymbol), Owner._loading, OutRe.AsSpan(at, Carriers), OutIm.AsSpan(at, Carriers));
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
