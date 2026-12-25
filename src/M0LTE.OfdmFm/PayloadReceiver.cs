using System.Numerics;
using System.Runtime.CompilerServices;

namespace M0LTE.OfdmFm;

/// <summary>What a call to <see cref="PayloadReceiver.Receive"/> came to. The rest of what it found stays readable on the receiver until its next call.</summary>
public readonly struct PayloadReceiveResult
{
    internal PayloadReceiveResult(bool accepted, bool allBlocksSatisfied, bool checkPassed, int payloadBytes, int guardedCarriers)
    {
        Accepted = accepted;
        AllBlocksSatisfied = allBlocksSatisfied;
        CheckPassed = checkPassed;
        PayloadBytes = payloadBytes;
        GuardedCarriers = guardedCarriers;
    }

    /// <summary>False when the call was refused (not a data burst this code reads, or the capture does not hold the burst): nothing was computed.</summary>
    public bool Accepted { get; }

    /// <summary>Whether every code block was satisfied (the prototype's <c>converged</c>).</summary>
    public bool AllBlocksSatisfied { get; }

    /// <summary>Whether the payload's 32-bit check passed. The decoder's blocks can all be satisfied and the check still fail, and the check can pass with a block unsatisfied; the check is what decides.</summary>
    public bool CheckPassed { get; }

    /// <summary>The payload bytes written (the burst's whole room, padding included) when the check passed; 0 otherwise.</summary>
    public int PayloadBytes { get; }

    /// <summary>The carriers the tone guard raised the noise estimate on, counted over all 333.</summary>
    public int GuardedCarriers { get; }
}

/// <summary>
/// Receives the payload of a burst whose position and header are known, and measures the path it came over: the receive
/// side of the payload of the adaptive OFDM-FM modem, pinned to the prototype's <c>modem.receive(aligned, design, None)</c>
/// as the station calls it (<c>passes=1</c>, <c>guard=2.0</c>, <c>dd=0</c>, <c>prior=None</c>, <c>track=True</c>,
/// <c>gain=False</c>; the design is <c>formats.from_header</c>'s), with <c>modem.opening_quality</c>. Two things are this library's
/// own, not the prototype's: the judgement that a burst's quality collapsed part-way (<see cref="Sudden"/>, not <c>modem.sudden</c>),
/// and the timing of BPSK and QPSK payloads, which a filter on the far clock follows in place of the prototype's <c>follow</c>.
/// </summary>
/// <remarks>
/// <para>The burst's symbols are taken one at a time as the header reader takes the opening's (bins 9 to 341 of the 2048-point
/// transform after the 64-sample prefix). The opening, rebuilt as known symbols (the header's from its bits as read, all at the
/// level gain of the format), gives the channel (smoothed across 11 carriers) and the noise (a running median across 25).
/// Each symbol's own delay is then found from the symbol itself and taken out. On payloads of 16-QAM and denser, as the prototype
/// does it: a ladder of 81 delays of a quarter of a microsecond, about where the last symbol and the running drift put it, keeping
/// the one that leaves the carriers whose noise rarely moves a point across a boundary nearest their constellation points, then
/// three refinements from the phase slope. On BPSK and QPSK payloads, which work where most tones' decisions would be wrong, a
/// filter holds the far clock's delay and rate instead: each symbol is measured from soft decisions, the filter moves by what the
/// measurement is worth, and when the burst is complete the delays are read again backwards so the later symbols correct the
/// earlier ones (<c>PayloadPass.Clock.cs</c>; M0LTE.OfdmFm#158). The equalised symbols are demapped, the tone guard raises the noise estimate on carriers whose scatter stands out, the
/// code blocks are decoded and the payload's check is tried. When it passes, the burst is rebuilt as it left the sender's
/// peak limit and the path is measured against it on every carrier.</para>
/// <para>One instance per receiver; not thread-safe. Every buffer for the longest burst is allocated by the constructor, so a
/// receive allocates nothing once the code plan for the burst's shape and the opening's are cached (the first burst of a new
/// shape builds them). What a call found is kept for later stages and tests, readable until the next call; the accessors
/// say what they hold and when. The prototype's path computes no gain (<c>gain=False</c>), so there is none here.</para>
/// </remarks>
public sealed class PayloadReceiver
{
    /// <summary>Delays tried for each symbol: -10 to +10 microseconds in quarter-microsecond steps.</summary>
    internal const int LadderSteps = 81;

    internal const int Carriers = BurstRenderer.Carriers;
    internal const int SymbolSamples = BurstRenderer.SymbolSamples;
    internal static readonly int MaxSymbols = StandardFormats.MaxOpeningSymbols + StandardFormats.MaxSymbols;
    internal const int QualityLadderSteps = 321;
    internal const double VarianceFloor = 1e-30;
    internal const double Guard = 2.0;

    /// <summary>
    /// How much more power the opening's header symbols may carry than its training symbols before the difference is taken for the
    /// receiver's attack rather than the path, dB. A receiver coming out of its quieting ramps the first few symbols of every burst;
    /// a path that fades inside an opening is the other way round, and is left alone.
    /// </summary>
    internal const double AttackPowerDb = 2.0;

    // The ladder's steps are searched a vector at a time: its tables and sums are laid out with this many steps to a carrier (the 81 padded with zeros).
    internal static readonly int LadderStride = (LadderSteps + Vector<double>.Count - 1) / Vector<double>.Count * Vector<double>.Count;
    internal static readonly int LadderStrideF = (LadderSteps + Vector<float>.Count - 1) / Vector<float>.Count * Vector<float>.Count;

    internal static readonly double[] Freq = BuildFreq();
    internal static readonly double[] TwoPiF = BuildTwoPiF();
    internal static readonly double[] Ladder = BuildLadder(-10e-6, LadderSteps);
    internal static readonly double[] QualityLadder = BuildLadder(-40e-6, QualityLadderSteps);
    internal static readonly double[] TurnRe = BuildTurn(false);
    internal static readonly double[] TurnIm = BuildTurn(true);
    internal static readonly float[] TurnReF = BuildTurnF(false);
    internal static readonly float[] TurnImF = BuildTurnF(true);
    internal static readonly double[] Doubts = [0.5e-6, 0.15e-6, 0.15e-6];

    private readonly PayloadPass _main;
    private readonly OpeningMeasurer _opening = new();

    /// <summary>How the openings it receives divide: the one on the air unless a test sets another.</summary>
    internal OpeningLayout Layout
    {
        get => _opening.Layout;
        set => _opening.Layout = value;
    }

    /// <summary>The opening measurer, for <see cref="ReceiveWindow"/>.</summary>
    internal OpeningMeasurer Opening => _opening;
    private readonly Stack<PayloadPass> _pool = new();
    private PayloadPass _current;
    private long[]? _stageTicks;
    private int _measureCalls;
    private int _createdPasses = 1;
    private bool _mainLent;

    /// <summary>Makes a receiver, with every buffer for the longest burst.</summary>
    public PayloadReceiver()
    {
        _main = new PayloadPass(this);
        _current = _main;
    }

    /// <summary>Makes a separate pass over a burst, with its own buffers, for feeding symbols while another pass is alive.</summary>
    internal PayloadPass CreatePass() => Track(new PayloadPass(this));

    /// <summary>Passes sitting idle in the pool, for tests that check abandoned receives return their passes.</summary>
    internal int PoolCount => _pool.Count;

    /// <summary>Passes made by this receiver, including the main pass and pooled ones, for the pass-leak tests.</summary>
    internal int CreatedPasses => _createdPasses;

    /// <summary>Takes a pass for a symbol-loop step: the main pass when it is free (so one-shot uses only it), else a pooled one.</summary>
    internal PayloadPass RentPass()
    {
        if (!_mainLent)
        {
            _mainLent = true;
            _main.StageTicks = _stageTicks;
            return _main;
        }

        PayloadPass pass;
        if (_pool.Count > 0)
        {
            pass = _pool.Pop();
        }
        else
        {
            pass = Track(new PayloadPass(this));
            _createdPasses++;
        }

        pass.StageTicks = _stageTicks;
        return pass;
    }

    /// <summary>Returns a pass to the receiver's pool for re-use by a later burst.</summary>
    internal void ReturnPass(PayloadPass pass)
    {
        if (ReferenceEquals(pass, _main))
        {
            _mainLent = false;
            return;
        }

        if (ReferenceEquals(_current, pass))
        {
            _current = _main;
        }

        _pool.Push(pass);
    }

    /// <summary>Whether <paramref name="pass"/> is the receiver's main pass.</summary>
    internal bool IsMainPass(PayloadPass pass) => ReferenceEquals(pass, _main);

    /// <summary>Makes <paramref name="pass"/> the pass whose results the receiver's accessors read.</summary>
    internal void AdoptPass(PayloadPass pass) => _current = pass;

    private PayloadPass Track(PayloadPass pass)
    {
        pass.StageTicks = _stageTicks;
        return pass;
    }

    internal void CountMeasure() => _measureCalls++;

    /// <summary>
    /// The samples a burst with this header needs, counted from its first training sample (the start index of
    /// <see cref="Receive"/>): the opening's symbols and the payload's, 2112 samples each. -1 when the header is not one this
    /// receiver reads (a data or identification burst of version 1 with payload symbols, 4 to 252).
    /// </summary>
    public static int SamplesNeeded(in BurstHeader header) => SamplesNeededIf(header, OpeningLayout.Current);

    internal static int SamplesNeededIf(in BurstHeader header, OpeningLayout layout)
    {
        if (!Readable(header, layout))
        {
            return -1;
        }

        FormatOpening opening = StandardFormats.Describe(header.Format).Opening;
        return layout.OpeningSamples(opening) + (header.PayloadSymbols * SymbolSamples);
    }

    /// <summary>The bytes of payload room a burst with this header has (what <see cref="Receive"/> needs a payload span of); -1 when the header is not one this receiver reads.</summary>
    public static int PayloadRoom(in BurstHeader header) => PayloadRoomIf(header, OpeningLayout.Current);

    internal static int PayloadRoomIf(in BurstHeader header, OpeningLayout layout) =>
        Readable(header, layout) ? PayloadCodec.Capacity(header.Format, header.PayloadSymbols) : -1;

    /// <summary>Whether the last call computed anything (it was accepted).</summary>
    public bool HasResult => _current.HasResult;

    /// <summary>Symbols the opening has (training and header) for the last burst: the first payload symbol's index in <see cref="Delays"/> and <see cref="Miss"/>.</summary>
    public int KnownSymbols => _current.KnownSymbols;

    /// <summary>The first training symbol of the last burst's opening that arrived whole: 0 for a whole opening (see <see cref="OpeningStart"/>).</summary>
    internal int FirstWholeSymbol => _current.FirstWholeSymbol;

    /// <summary>How much of the last burst's opening did not arrive, samples; 0 for a whole opening.</summary>
    internal int CutSamples => _current.CutSamples;

    /// <summary>
    /// Whether a start that did not arrive is left out of what the next receive and opening measurement learn (the default). A station turns it off for a burst whose shortfall does not
    /// agree with the burst before from the same sender: a transmitter slow to key cuts every start by the same amount, and a start that is short once is a fade or a hit, which is the
    /// path's own and stays in the figures.
    /// </summary>
    internal bool LeaveOutCutStart { get; set; } = true;

    /// <summary>The delay found for each symbol of the last burst, the opening's first, in seconds: what was left in the symbol as the capture gave it, and was taken out. On 16-QAM and denser, the accumulated delay after that symbol's ladder search and refinements (the next symbol starts from it plus the running drift); on BPSK and QPSK, the clock filter's delay for the symbol once the whole burst has been read. A positive value means the symbol's carriers were turned forward by that much to meet the channel.</summary>
    internal ReadOnlySpan<double> Delays => _current.Delays;

    /// <summary>The delay found for each symbol, as <see cref="Delays"/>, once <see cref="Prepare"/> has run (before <see cref="Finish"/>, and after it). On BPSK and QPSK payloads the values before Finish are the clock filter's as it went; Finish reads them again from the whole burst.</summary>
    internal ReadOnlySpan<double> FollowedDelays => _current.FollowedDelays;

    /// <summary>Each symbol's mean squared miss from its constellation points (the opening's from the known symbols), in units of the noise expected, over the carriers whose noise rarely moves a point across a boundary: the prototype's <c>follow.last_miss</c>.</summary>
    internal ReadOnlySpan<double> Miss => _current.Miss;

    /// <summary>The carriers the tone guard raised the noise estimate on in the last burst (over all 333, as the prototype counts).</summary>
    public int GuardedCarriers => _current.GuardedCarriers;

    /// <summary>The decided symbols of the last burst: the carriers rebuilt from the decoder's best guess at every coded bit (a code block that was satisfied, re-encoded; the soft values' own signs where it was not), payload symbols times 333, real parts. A later stage rebuilds the burst from them.</summary>
    internal ReadOnlySpan<double> DecidedReal => _current.DecidedReal;

    /// <summary>The decided symbols' imaginary parts, laid out as <see cref="DecidedReal"/>.</summary>
    internal ReadOnlySpan<double> DecidedImaginary => _current.DecidedImaginary;

    /// <summary>
    /// The measured quality of the path on each of the 333 carriers (a power ratio), when the last burst's check passed;
    /// empty otherwise. As the prototype's <c>measured_snr</c>: on the format's own carriers from the whole burst as it left the
    /// sender's peak limit, on every other carrier (the unused ones of the opening's band, 1.0 beyond it) from the opening alone.
    /// </summary>
    public ReadOnlySpan<double> Quality => _current.Quality;

    /// <summary>See <see cref="PayloadPass.OpeningLowQuality"/>.</summary>
    internal ReadOnlySpan<double> OpeningLowQuality => _current.OpeningLowQuality;

    /// <summary>Whether the last burst's quality collapsed part-way (see <see cref="IsSudden"/>).</summary>
    public bool Sudden => _current.Sudden;

    /// <summary>When set (by the benchmark or a round dump), each stage of <see cref="Prepare"/> and <see cref="Finish"/> adds its stopwatch ticks to this array at <see cref="ReceiveStage"/> indices plus <see cref="StageContext"/>'s base. Null (the default) times nothing.</summary>
    internal long[]? StageTicks
    {
        get => _stageTicks;
        set
        {
            _stageTicks = value;
            _main.StageTicks = value;
        }
    }

    /// <summary>Which receive context the stage ticks go to: 0 symbol loop's first attempt, 1 recovery or its rerun, 2 fine round.</summary>
    internal int StageContext
    {
        set => _main.StageContext = value;
    }

    /// <summary>The blocks the last decode left unsatisfied.</summary>
    internal int LastUnsatisfiedBlocks => _current.LastUnsatisfiedBlocks;

    /// <summary>How much of the payload the last receive's soft values hold (see <see cref="PayloadPass.InformationHeld"/>).</summary>
    internal double InformationHeld(in BurstHeader header) => _current.InformationHeld(header);

    /// <summary>Path measurements run since this receiver was made, for tests of the measure-once path.</summary>
    internal int MeasureCalls => _measureCalls;

    /// <summary>
    /// Receives the payload of the burst whose first training sample is <paramref name="start"/> in the capture, its header
    /// (<paramref name="header"/>) and the header's 55 bits as read (<paramref name="headerBits"/>: the opening's second known
    /// symbol is rebuilt from them). The unscrambled payload bytes are written to <paramref name="payload"/> when the check
    /// passes (see <see cref="PayloadRoom"/>; <see cref="PayloadCodec.TryUnpack(ReadOnlySpan{byte}, bool, out PayloadPrelude, out DatagramReader)"/> reads them). The result's
    /// <see cref="PayloadReceiveResult.Accepted"/> is false, and nothing is computed, when the header is not a data burst of
    /// version 1 with payload symbols or the capture does not hold <see cref="SamplesNeeded"/> samples from the start.
    /// </summary>
    /// <exception cref="ArgumentException">The header's bits are fewer than 55, or the payload span is smaller than <see cref="PayloadRoom"/>.</exception>
    public PayloadReceiveResult Receive(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload) =>
        ReceiveCore(capture, start, header, headerBits, payload, deferMeasure: false);

    // As Receive, but leaves the path measurement pending for the caller to run once on the receive it keeps.
    internal PayloadReceiveResult ReceiveDeferred(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload) =>
        ReceiveCore(capture, start, header, headerBits, payload, deferMeasure: true);

    private PayloadReceiveResult ReceiveCore(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<byte> payload, bool deferMeasure)
    {
        if (!Prepare(capture, start, header, headerBits, payload.Length))
        {
            return default;
        }

        return deferMeasure ? FinishDeferred(header, payload) : Finish(header, payload);
    }

    /// <summary>
    /// The first half of <see cref="Receive"/>: the transform, the channel and the noise from the opening, and each symbol's delay found and taken out
    /// (<see cref="FollowedDelays"/>, readable until the next call). False when the call was refused as <see cref="Receive"/> refuses it.
    /// <paramref name="applied"/> is the delay already taken out of each symbol when the capture was resampled along a curve (seconds, one a symbol); empty for none.
    /// <paramref name="follower"/> is what follows the timing of a BPSK or QPSK payload.
    /// </summary>
    internal bool Prepare(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, int payloadRoom, ReadOnlySpan<double> applied = default, PayloadFollower follower = PayloadFollower.Bank)
    {
        _current = _main;
        _main.Follower = follower;
        return _main.Prepare(capture, start, header, headerBits, payloadRoom, applied);
    }

    /// <summary>The second half of <see cref="Receive"/>, for the burst <see cref="Prepare"/> last took in: the payload read, decoded and checked, and the path measured.</summary>
    internal PayloadReceiveResult Finish(in BurstHeader header, Span<byte> payload) => _current.Finish(header, payload);

    // As Finish, leaving a passing check's path measurement to MeasurePending so a caller that receives several times measures only the receive it keeps.
    internal PayloadReceiveResult FinishDeferred(in BurstHeader header, Span<byte> payload) => _current.FinishDeferred(header, payload);

    /// <summary>Measures the path against the last receive when <see cref="FinishDeferred"/> passed; true when it did.</summary>
    internal bool MeasurePending() => _current.MeasurePending();

    /// <summary>
    /// The quality on each carrier from a burst's opening alone, for a burst whose payload failed: the prototype's
    /// <c>modem.opening_quality</c>. The opening's training gives the channel and the header, whose bits are known, gives what
    /// is left over on each carrier, smoothed across neighbouring carriers. Writes 333 values into <paramref name="quality"/>,
    /// NaN on carriers the opening does not use. The drive is the format's, and the opening is measured against what the sender's
    /// peak limit left of it. False, with nothing written, when the header names no format or the capture does not hold the opening.
    /// </summary>
    public bool MeasureOpening(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<double> quality) =>
        MeasureOpeningAs(capture, start, header, headerBits, quality);

    private bool MeasureOpeningAs(ReadOnlySpan<float> capture, int start, in BurstHeader header, ReadOnlySpan<byte> headerBits, Span<double> quality)
    {
        _opening.LeaveOutCutStart = LeaveOutCutStart;
        try
        {
            return _opening.MeasureOpening(capture, start, header, headerBits, quality);
        }
        finally
        {
            _opening.LeaveOutCutStart = true;
        }
    }

    /// <summary>As <see cref="MeasureOpening(ReadOnlySpan{float}, int, in BurstHeader, ReadOnlySpan{byte}, Span{double})"/> for an opening and a drive (decibels over full drive; NaN for none, the opening measured as sent).</summary>
    public bool MeasureOpening(ReadOnlySpan<float> capture, int start, FormatOpening opening, double driveDb, ReadOnlySpan<byte> headerBits, Span<double> quality) =>
        _opening.MeasureOpening(capture, start, opening, driveDb, headerBits, quality);

    /// <summary>
    /// Whether a burst's quality collapsed part-way: something else came on the channel. <paramref name="miss"/> is each
    /// symbol's miss (<see cref="Miss"/>), <paramref name="known"/> the symbols its opening has. True when some point splits the
    /// payload's symbols into an earlier part of at least two symbols and a later part of at least three whose median miss is
    /// more than three times the largest of: the earlier part's worst symbol, the opening's median miss, and 0.5. A path that is
    /// simply too poor is bad from the start; a clean burst's symbols scatter, but its later symbols are not all worse than the
    /// worst of its earlier ones.
    /// </summary>
    /// <remarks>
    /// Not the prototype's <c>modem.sudden</c>, which compared the earlier part's median with the opening's (under 1.5 times it
    /// plus 0.5) and the later part's median with three times the earlier part's. On a path quieter than the sender's own peak
    /// limit, a symbol's miss measures how hard the limit hit that symbol, which depends on its bits and scatters widely at the
    /// robust formats (+6 dB drive); that test then judged clean bursts sudden and missed real collisions
    /// (packet-net/pdn-soundmodem#898; docs/station-design.md, "The sudden judgement, as fixed").
    /// </remarks>
    internal static bool IsSudden(ReadOnlySpan<double> miss, int known)
    {
        if (known < 0 || known > miss.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(known));
        }

        ReadOnlySpan<double> m = miss[known..];
        if (m.Length < 6)
        {
            return false;
        }

        Span<double> scratch = miss.Length <= 512 ? stackalloc double[miss.Length] : new double[miss.Length];
        double floor = Math.Max(known != 0 ? Median(miss[..known], scratch) : 0.0, 0.5);
        double worst = Math.Max(m[0], m[1]);
        for (int cut = 2; cut <= m.Length - 3; cut++)
        {
            if (Median(m[cut..], scratch) > 3.0 * Math.Max(worst, floor))
            {
                return true;
            }

            worst = Math.Max(worst, m[cut]);
        }

        return false;
    }

    internal static bool Readable(in BurstHeader header, OpeningLayout layout) =>
        (header.Kind is BurstKind.Data or BurstKind.Identification) && (header.Version == BurstHeader.CurrentVersion || (layout.Version0Headers && header.Version == 0)) && header.PayloadSymbols > 0 && header.PayloadSymbols <= StandardFormats.MaxSymbols
        && (uint)header.Format < StandardFormats.Count && PayloadCodec.Capacity(header.Format, header.PayloadSymbols) >= 0;

    // numpy's median: the middle value, or the mean of the two middle ones. Sorts a copy in the scratch.
    internal static double Median(ReadOnlySpan<double> x, Span<double> scratch)
    {
        Span<double> s = scratch.Slice(0, x.Length);
        x.CopyTo(s);
        s.Sort();
        int m = s.Length;
        return (m & 1) == 1 ? s[m / 2] : (s[(m / 2) - 1] + s[m / 2]) / 2;
    }

    /// <summary>
    /// Chooses the ladder step: the float sums shortlist every step the double sums could prefer under the float error bound, and the
    /// double sums choose among them; with <paramref name="fullDouble"/> the double sums choose among all 81.
    /// </summary>
    internal static int ChooseLadderStep(
        ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> hInvRe, ReadOnlySpan<double> hInvIm,
        ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, ReadOnlySpan<double> sigma2, ReadOnlySpan<int> steady,
        int listed, bool isKnown, int row, double scale, double niM1, double nqM1, bool quadrature, float[] missF,
        Span<double> wRe, Span<double> wIm, bool fullDouble) =>
        ChooseLadderStepCore(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, listed, isKnown, row, scale, niM1, nqM1, quadrature, missF, wRe, wIm, fullDouble, oldMargin: false);

    /// <summary>The chooser as it was before the error bound, for the test that shows the guess margin fails: the float sums within a part in a thousand of the smallest.</summary>
    internal static int ChooseLadderStepOldMargin(
        ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> hInvRe, ReadOnlySpan<double> hInvIm,
        ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, ReadOnlySpan<double> sigma2, ReadOnlySpan<int> steady,
        int listed, bool isKnown, int row, double scale, double niM1, double nqM1, bool quadrature, float[] missF,
        Span<double> wRe, Span<double> wIm) =>
        ChooseLadderStepCore(yRe, yIm, hInvRe, hInvIm, knownRe, knownIm, sigma2, steady, listed, isKnown, row, scale, niM1, nqM1, quadrature, missF, wRe, wIm, fullDouble: false, oldMargin: true);

    private static int ChooseLadderStepCore(
        ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> hInvRe, ReadOnlySpan<double> hInvIm,
        ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, ReadOnlySpan<double> sigma2, ReadOnlySpan<int> steady,
        int listed, bool isKnown, int row, double scale, double niM1, double nqM1, bool quadrature, float[] missF,
        Span<double> wRe, Span<double> wIm, bool fullDouble, bool oldMargin)
    {
        for (int j = 0; j < listed; j++)
        {
            int c = steady[j];
            wRe[c] = (yRe[c] * hInvRe[c]) - (yIm[c] * hInvIm[c]);
            wIm[c] = (yRe[c] * hInvIm[c]) + (yIm[c] * hInvRe[c]);
        }

        if (fullDouble)
        {
            int bestStep = 0;
            double bestMiss = double.PositiveInfinity;
            for (int i = 0; i < LadderSteps; i++)
            {
                double m = DoubleLadderMiss(i, wRe, wIm, knownRe, knownIm, sigma2, steady, listed, isKnown, row, scale, niM1, nqM1, quadrature);
                if (m < bestMiss)
                {
                    bestMiss = m;
                    bestStep = i;
                }
            }

            return bestStep;
        }

        Array.Clear(missF, 0, LadderStrideF);
        float scaleF = (float)scale;
        float niM1F = (float)niM1;
        float nqM1F = (float)nqM1;
        double level = Math.Max(niM1, nqM1) * scale;
        double energy = 0;
        for (int j = 0; j < listed; j++)
        {
            int c = steady[j];
            double wrd = wRe[c];
            double wid = wIm[c];
            float wr = (float)wrd;
            float wi = (float)wid;
            double reach = Math.Abs(wrd) + Math.Abs(wid) + (2 * level);
            energy += (reach * reach) / sigma2[c];
            var vwr = new Vector<float>(wr);
            var vwi = new Vector<float>(wi);
            var vsigma2 = new Vector<float>((float)sigma2[c]);
            int t = c * LadderStrideF;
            if (isKnown)
            {
                var vrr = new Vector<float>((float)knownRe[row + c]);
                var vri = new Vector<float>((float)knownIm[row + c]);
                for (int i = 0; i < LadderStrideF; i += Vector<float>.Count)
                {
                    var tr = new Vector<float>(TurnReF, t + i);
                    var ti = new Vector<float>(TurnImF, t + i);
                    Vector<float> dr = ((vwr * tr) - (vwi * ti)) - vrr;
                    Vector<float> di = ((vwr * ti) + (vwi * tr)) - vri;
                    (new Vector<float>(missF, i) + ((((dr * dr) + (di * di))) / vsigma2)).CopyTo(missF, i);
                }
            }
            else
            {
                for (int i = 0; i < LadderStrideF; i += Vector<float>.Count)
                {
                    var tr = new Vector<float>(TurnReF, t + i);
                    var ti = new Vector<float>(TurnImF, t + i);
                    Vector<float> zr = (vwr * tr) - (vwi * ti);
                    Vector<float> zi = (vwr * ti) + (vwi * tr);
                    NearestVectorF(zr, zi, scaleF, niM1F, nqM1F, quadrature, out Vector<float> rr, out Vector<float> ri);
                    Vector<float> dr = zr - rr;
                    Vector<float> di = zi - ri;
                    (new Vector<float>(missF, i) + ((((dr * dr) + (di * di))) / vsigma2)).CopyTo(missF, i);
                }
            }
        }

        int pick = 0;
        float best = missF[0];
        bool finite = float.IsFinite(best);
        for (int i = 1; i < LadderSteps; i++)
        {
            if (missF[i] < best)
            {
                best = missF[i];
            }

            finite &= float.IsFinite(missF[i]);
        }

        // Every float step's sum is at most this far from its double sum. A carrier's squared miss moves by at most about
        // 2 eps |dr| |z| / sigma2 when the float sum's rounding moves dr by eps |z|; over the carriers that is at most
        // 2 eps sqrt(sum (dr^2/sigma2) sum (|z|^2/sigma2)) by Cauchy-Schwarz, plus the additions' and the level's roundings.
        const double Eps = 1.0 / (1 << 24);
        bool useAll;
        double limit;
        if (oldMargin)
        {
            useAll = false;
            limit = (best * 1.001f) + 1e-9f;
        }
        else
        {
            double bound = 16 * Eps * (listed + 2) * (best + Math.Sqrt(best * energy));
            useAll = !finite || !double.IsFinite(bound);
            limit = useAll ? double.PositiveInfinity : best + bound;
        }

        double exactBest = double.PositiveInfinity;
        for (int i = 0; i < LadderSteps; i++)
        {
            if (useAll || missF[i] <= limit)
            {
                double exact = DoubleLadderMiss(i, wRe, wIm, knownRe, knownIm, sigma2, steady, listed, isKnown, row, scale, niM1, nqM1, quadrature);
                if (exact < exactBest)
                {
                    exactBest = exact;
                    pick = i;
                }
            }
        }

        return pick;
    }

    // The double sum for one ladder step, over the same carriers in the same order.
    internal static double DoubleLadderMiss(
        int step, ReadOnlySpan<double> wRe, ReadOnlySpan<double> wIm, ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm,
        ReadOnlySpan<double> sigma2, ReadOnlySpan<int> steady, int listed, bool isKnown, int row, double scale, double niM1, double nqM1, bool quadrature)
    {
        double sum = 0;
        for (int j = 0; j < listed; j++)
        {
            int c = steady[j];
            double wr = wRe[c];
            double wi = wIm[c];
            int t = (c * LadderStride) + step;
            double tr = TurnRe[t];
            double ti = TurnIm[t];
            double zr = (wr * tr) - (wi * ti);
            double zi = (wr * ti) + (wi * tr);
            double dr;
            double di;
            if (isKnown)
            {
                dr = zr - knownRe[row + c];
                di = zi - knownIm[row + c];
            }
            else
            {
                Nearest(zr, zi, scale, niM1, nqM1, quadrature, out double rr, out double ri);
                dr = zr - rr;
                di = zi - ri;
            }

            sum += ((dr * dr) + (di * di)) / sigma2[c];
        }

        return sum;
    }

    // The prototype's nearest() for one carrier of a rectangular constellation (levels spaced 2, in units of scale).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Nearest(double zr, double zi, double scale, double niM1, double nqM1, bool quadrature, out double rr, out double ri)
    {
        double vr = zr / scale;
        double lr = Math.Min(Math.Max(Math.Round(((vr + (niM1 + 1)) - 1) / 2), 0), niM1);
        rr = ((2 * lr) - niM1) * scale;
        if (quadrature)
        {
            double vi = zi / scale;
            double lq = Math.Min(Math.Max(Math.Round(((vi + (nqM1 + 1)) - 1) / 2), 0), nqM1);
            ri = ((2 * lq) - nqM1) * scale;
        }
        else
        {
            ri = 0;
        }
    }

    // Nearest() for a vector of carriers at once, in single precision: the same operations, one carrier to a lane.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NearestVectorF(Vector<float> zr, Vector<float> zi, float scale, float niM1, float nqM1, bool quadrature, out Vector<float> rr, out Vector<float> ri)
    {
        var vscale = new Vector<float>(scale);
        rr = LevelF(zr / vscale, niM1) * vscale;
        ri = quadrature ? LevelF(zi / vscale, nqM1) * vscale : Vector<float>.Zero;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> LevelF(Vector<float> v, float nM1)
    {
        var top = new Vector<float>(nM1);
        Vector<float> l = Vector.Round(((v + new Vector<float>(nM1 + 1)) - Vector<float>.One) / new Vector<float>(2.0f));
        l = Vector.ConditionalSelect(Vector.LessThan(l, Vector<float>.Zero), Vector<float>.Zero, l);
        l = Vector.ConditionalSelect(Vector.GreaterThan(l, top), top, l);
        return (new Vector<float>(2.0f) * l) - top;
    }

    private static double[] BuildFreq()
    {
        var f = new double[Carriers];
        for (int c = 0; c < f.Length; c++)
        {
            f[c] = (BurstRenderer.FirstBin + c) * 48000.0 / BurstRenderer.FftSize;
        }

        return f;
    }

    private static double[] BuildTwoPiF()
    {
        var f = new double[Carriers];
        for (int c = 0; c < f.Length; c++)
        {
            f[c] = 2 * Math.PI * ((BurstRenderer.FirstBin + c) * 48000.0 / BurstRenderer.FftSize);
        }

        return f;
    }

    // numpy.arange(start, stop, 0.25e-6): start + i * delta, with delta the difference of the first two values.
    private static double[] BuildLadder(double start, int steps)
    {
        double delta = (start + 0.25e-6) - start;
        var ladder = new double[steps];
        for (int i = 0; i < steps; i++)
        {
            ladder[i] = start + (i * delta);
        }

        return ladder;
    }

    // The ladder's turns in single precision, padded to a float vector's width.
    private static float[] BuildTurnF(bool imaginary)
    {
        var t = new float[Carriers * LadderStrideF];
        for (int c = 0; c < Carriers; c++)
        {
            for (int i = 0; i < LadderSteps; i++)
            {
                double th = TwoPiF[c] * Ladder[i];
                t[(c * LadderStrideF) + i] = (float)(imaginary ? Math.Sin(th) : Math.Cos(th));
            }
        }

        return t;
    }

    // The ladder's turns for every carrier, carrier by carrier: [c * LadderStride + i] is exp(j 2 pi f delay_i) (zero in the padding).
    private static double[] BuildTurn(bool imaginary)
    {
        var t = new double[Carriers * LadderStride];
        for (int c = 0; c < Carriers; c++)
        {
            for (int i = 0; i < LadderSteps; i++)
            {
                double th = TwoPiF[c] * Ladder[i];
                t[(c * LadderStride) + i] = imaginary ? Math.Sin(th) : Math.Cos(th);
            }
        }

        return t;
    }
}
