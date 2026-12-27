using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace M0LTE.OfdmFm;

// Step 3 of docs/station-design.md: reception. Audio in, datagrams and adaptation calls out.
//
// Who touches what. The audio thread (whoever calls Push, Skip or DeliverResults) owns everything not under _gate: the ring's writes, the detector, the candidate list, the burst table,
// the adaptation rules and every event. For a streaming burst it copies arriving audio into the burst job's capture buffer; workers (RunOne) do every receive step in bounded slices,
// feeding that buffer to their receiver as it fills. Workers touch only what is under _gate, the ring's reads (checked after the copy), their own receivers and the burst job they were handed.
//
// Why the pipeline looks as it does. The same audio must give the same events and the same adaptation state however the audio is cut into blocks and however fast the jobs run, so:
//  * the detector works in frames, whatever the block size, and the station feeds it in pieces that end at each frame's end; candidates are taken after each frame;
//  * a candidate becomes eligible for a header read only at a frame end (_boundary), once its opening is in the ring; reads go one at a time in the order candidates came, so that
//    the decision "this candidate lies inside a burst already known, so ignore it" is made with every earlier candidate settled;
//  * the threshold estimate is paused over a burst when its header read has been taken in, which is before the next frame is correlated unless a worker is starved for a frame's worth of audio
//    (docs/station-design.md, "Step 3 as built"); everything else the station does is a function of the audio alone;
//  * results are applied in the order bursts started, when no earlier candidate or burst can still turn up (the detector's CandidateFloor), with the burst's end as the time.
public sealed partial class Station
{
    /// <summary>Samples the ring keeps: 16.4 s, the longest burst (261 symbols, 11.5 s) with its lead-in and the wait for a candidate to come out of the detector, and 4 s over.</summary>
    internal const int RingSamples = 786432;

    /// <summary>More bursts than this waiting for a worker, and the oldest is dropped.</summary>
    internal const int MaxQueuedBursts = 4;

    /// <summary>
    /// Candidates kept waiting for a header read. A station whose workers do not run must not grow without bound: past this the oldest are dropped, unread. A strong 11.5 s burst gives about 300,
    /// nearly all of them ignored unread once its header is in, so a station whose workers keep up never comes near this.
    /// </summary>
    internal const int MaxCandidatesWaiting = 256;

    /// <summary>Samples before a burst's first one that are copied with it: the receiver's lead-in.</summary>
    internal const int PrePadSamples = BurstRenderer.DefaultLeadSamples;

    /// <summary>Samples after a burst's last one that are copied with it, for the resampler's reach.</summary>
    internal const int PostPadSamples = 512;

    /// <summary>Symbol cells a worker feeds in one streaming receive slice; a bounded step keeps header reads and the audio thread moving.</summary>
    internal const int StreamStepSymbols = 4;

    private static readonly int DefaultWorkerCount = Math.Clamp(Environment.ProcessorCount - 1, 2, 3);

    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Frame = StreamingBurstDetector.TransformSize;

    /// <summary>
    /// The unit of how long the station remembers its bursts and its own transmissions for late candidates, and how long the carrier sense's floor waits for one: 32768 samples (0.68 s), the detector frame
    /// up to 0.8.2. A candidate now comes out within a reference, a symbol and a frame step of the start it names (12672, 2112, and 2689 with the band-pass's 512), well inside it.
    /// </summary>
    private const int CandidateReach = 32768;
    private const int HeaderBitCount = BurstHeaderCodec.HeaderBits;
    private const int Carriers = BurstRenderer.Carriers;
    private const int MaxNoted = 64;

    /// <summary>The overhead a datagram has in a burst to one station: the largest prelude (4 bytes), the block of items with one run in its From (9 bytes) and the datagram's own length (2 bytes).</summary>
    private const int DatagramOverhead = 4 + 9 + 2;

    private readonly bool _inline;
    private readonly object _gate = new();
    private readonly float[] _ring = new float[RingSamples];
    private readonly float[] _silence = new float[4096];
    private StreamingBurstDetector _detector = new();
    private LinkAdaptation _link = null!;
    private readonly StationShown[] _stationShown = new StationShown[64];
    private readonly AddressTable _table = new();
    private readonly List<Candidate> _candidates = [];
    private readonly List<BurstRecord> _bursts = [];
    private readonly List<Extent> _extents = [];
    private readonly List<NotedHeader> _noted = [];
    private readonly Stack<BurstJob> _freeJobs = new();
    private readonly Stack<BurstRecord> _freeRecords = new();
    private readonly List<BurstRecord> _jobQueue = [];
    private readonly Stack<WorkerContext> _freeContexts = new();
    private readonly List<BurstRecord> _capturing = [];
    private readonly List<BurstRecord> _streams = [];
    private HeaderReader _headerReader = new();

    /// <summary>
    /// A test's seam for recordings made before an opening or the header changed: how the openings the station receives divide. It still sends
    /// today's. Set when the station is made, before any audio. Not for a host, and nothing heard sets it.
    /// </summary>
    internal OpeningLayout ReceiveLayout
    {
        get => _headerReader.Layout;
        init
        {
            _headerReader = new HeaderReader { Layout = value };
            _headerOpening.Layout = value;
            _detector = new StreamingBurstDetector(value);
        }
    }

    private readonly float[] _headerScratch = new float[ReceiveWindow.Furthest + HeaderReader.OpeningSamples(FormatOpening.UpTo1500Hz)];
    private readonly OpeningMeasurer _headerOpening = new();
    private readonly double[] _headerQuality = new double[Carriers];
    private int _workerCount = DefaultWorkerCount;
    private int _contextsCreated;
    private int _peakContexts;
    private int _streamingCount;
    private long _streamedBursts;

    private long _ringEnd;
    private long _framesSeen;
    private long _boundary;
    private long _lastMark;
    private long _burstSequence;
    private bool _notify;

    // Under _gate: the one header job in flight.
    private HeaderPhase _headerPhase;
    private Candidate _headerCandidate;
    private HeaderStatus _headerStatus;
    private BurstHeader _headerRead;
    private readonly byte[] _headerBits = new byte[HeaderBitCount];

    /// <summary>Samples before the found start that the header job chose to read the burst from (see <see cref="ReceiveWindow"/>).</summary>
    private int _headerBack = ReceiveWindow.Slack;

    /// <summary>The first training symbol that arrived whole in the opening the header job read, and how much of the opening was missing, samples (see <see cref="OpeningStart"/>).</summary>
    private int _headerFirstWhole;
    private int _headerCutSamples;

    /// <summary>Bursts read since the station started whose opening arrived with its start cut off. For tests.</summary>
    internal int CutOpenings { get; private set; }

    /// <summary>Bursts read since the station started whose opening was short at the start but not as a key-up leaves it. For tests.</summary>
    internal int ShortStarts { get; private set; }

    private long _candidatesSeen;
    private long _candidatesIgnored;
    private long _candidatesDropped;
    private long _headerReads;
    private long _headersLost;
    private long _burstsDropped;
    private long _burstsLost;
    private long _burstsApplied;
    private long _burstsMerged;
    private long _pausedSamples;

    private enum HeaderPhase
    {
        Idle,
        Released,
        Running,
        Done,
    }

    private enum HeaderStatus
    {
        Unreadable,
        Read,
        Lost,
    }

    private enum BurstState
    {
        /// <summary>Header read; the burst's last sample is not in yet.</summary>
        Known,

        /// <summary>Copied; waiting for a worker.</summary>
        Queued,

        /// <summary>A worker has it.</summary>
        Running,

        /// <summary>Received (decoded or not).</summary>
        Done,

        /// <summary>Taken off the queue because more than four were waiting.</summary>
        Dropped,

        /// <summary>The ring had overwritten its start before its header was read or before it was copied.</summary>
        Lost,

        /// <summary>A report with no probe: nothing to receive.</summary>
        Report,
    }

    /// <summary>A burst start the detector gave: its first sample, its opening, its correlation peak, whether the peak stood at least <see cref="ClearOfNoise"/> times the threshold, and whether the opening's estimate was warm when it was found (until then the threshold is only the start-up floor, not a measure of the noise).</summary>
    private readonly record struct Candidate(long Index, FormatOpening Opening, double Peak, bool Strong = false, bool Warm = false);

    private readonly record struct Extent(long Start, long End, BurstHeader Header);

    /// <summary>Whether a station has been announced through <see cref="LinkState"/> (some address of the host's lives at it) and whether it has been forgotten since.</summary>
    private record struct StationShown(bool Shown, bool Gone);

    private sealed class BurstRecord
    {
        public long Sequence;
        public long Start;
        public long End;
        public BurstHeader Header;
        public byte[] Bits = new byte[HeaderBitCount];
        public FormatOpening Opening;

        /// <summary>Samples before <see cref="Start"/> that the burst is read from.</summary>
        public int ReadBack = ReceiveWindow.Slack;

        /// <summary>The first training symbol of the opening that arrived whole, 0 for a whole opening, and how much of the opening was missing, samples.</summary>
        public int FirstWhole;
        public int CutSamples;

        /// <summary>The start was cut as a key-up cuts it, and so was the burst before from the same sender: it is left out of what the burst says about the path.</summary>
        public bool CutSteady;
        public LinkAddress From;
        public bool Finished;
        public volatile BurstState State;
        public BurstJob? Job;
        public bool Streaming;
        public bool StreamStarted;
        public bool StreamBusy;
        public int StreamSlices;
    }

    /// <summary>A burst's audio and the room for its result. Pooled: the arrays only grow.</summary>
    private sealed class BurstJob
    {
        public float[] Samples = [];
        public byte[] Payload = [];
        public readonly double[] Quality = new double[Carriers];
        public readonly double[] OpeningQuality = new double[Carriers];
        public readonly double[] OpeningLow = new double[StandardFormats.Lows];
        public readonly double[] ProbeQuality = new double[Carriers];
        public readonly double[] ProbeBound = new double[Carriers];
        public readonly double[] Miss = new double[StandardFormats.MaxSymbols + StandardFormats.MaxOpeningSymbols];
        public int Length;
        public int Pre;
        public bool Decoded;
        public int PayloadBytes;
        public bool Sudden;
        public bool HasQuality;
        public bool HasOpeningQuality;

        /// <summary>A probe followed the burst and was measured.</summary>
        public bool HasProbe;
        public int Known;
        public int MissLength;
        public double OpeningRms;
        public SoundingMeasurement? Sounding;

        // Streaming capture: samples from CaptureFrom to CaptureFrom + Length are written by the audio thread and
        // published with AudioFilled; the worker feeds them in order, bounded by WorkerFed.
        public long CaptureFrom;
        public int AudioFilled;
        public int WorkerFed;
        public int Began;
        public int NeedStep;
        public int CaptureComplete;
        public int Abandoned;
        public int StreamFinished;
        public WorkerContext? StreamContext;
    }

    /// <summary>One receiver and its pass pool. At most <see cref="WorkerCount"/> exist; streams and one-shot jobs rent them and return them.</summary>
    private sealed class WorkerContext
    {
        public WorkerContext(OpeningLayout layout) => Tracked.Layout = layout;

        public readonly TrackedReceiver Tracked = new();

        /// <summary>Made when the first probe comes.</summary>
        public ProbeMeasurer Probe => _probe ??= new ProbeMeasurer();

        private ProbeMeasurer? _probe;
    }

    /// <summary>Why a header that read was noted and not acted on.</summary>
    internal enum NoteReason
    {
        /// <summary>A version this code does not know: nothing else of the header means anything.</summary>
        UnknownVersion,

        /// <summary>A version 1 burst type this code does not receive (one of the spare types).</summary>
        UnsupportedKind,

        /// <summary>A header that cannot describe a burst: sender 0, or a data burst the receiver cannot read.</summary>
        Invalid,
    }

    /// <summary>A header whose check passed and that the station took no further action on (step 4 reads these for busy detection).</summary>
    internal readonly record struct NotedHeader(long Index, FormatOpening Opening, BurstHeader Header, NoteReason Reason);

    /// <summary>A report this station owes a neighbour, from the rules, that has not yet gone on air (step 6 sends it: see <c>Station.Reports.cs</c>).</summary>
    /// <param name="Station">The neighbour's number.</param>
    /// <param name="Report">The report: "failed" or "drop".</param>
    /// <param name="SinceSample">The sample the burst that caused it ended at.</param>
    internal readonly record struct OwedReport(int Station, LinkReport Report, long SinceSample);

    /// <summary>A job a worker is about to run, for a test's hook.</summary>
    /// <param name="IsHeader">True for a header read, false for a burst's receive.</param>
    /// <param name="Start">The candidate's index or the burst's first sample.</param>
    /// <param name="IsStream">True when it is a streaming receive.</param>
    internal readonly record struct JobStart(bool IsHeader, long Start, bool IsStream = false);

    /// <summary>One call into the adaptation rules, as made, for a test's hook.</summary>
    internal readonly record struct AdaptationCall(bool IsReport, int Sender, int Dest, int Format, bool Decoded, double[] Quality, double Now, double? FootingDb, bool Sudden, LinkReport? TheirReport, int? Capability, LinkReport? Returned, LossClass Loss = LossClass.Unknown);

    /// <summary>A test's hook, called by a worker just before it runs a job (it may block, to hold the job until the test lets it go).</summary>
    internal Action<JobStart>? JobStarting { get; set; }

    /// <summary>A test's hook, called on the audio thread just after a known burst's receive job has been copied and queued; the argument is the burst's first sample.</summary>
    internal Action<long>? BurstQueued { get; set; }

    /// <summary>A test's hook, called on the worker just after a burst's receive job has finished (its result stored); the argument is the burst's first sample.</summary>
    internal Action<long>? ReceiveDone { get; set; }

    /// <summary>A test's hook, called by a worker just after it has run a job to completion (before the next job is taken).</summary>
    internal Action<JobStart>? JobFinished { get; set; }

    /// <summary>A test's hook, called on the audio thread as a burst's result is applied (before its datagrams are raised), with the burst's first sample, its end, its header and whether its streaming receive ran; the clock is <see cref="SampleCount"/>.</summary>
    internal Action<long, long, BurstHeader, bool>? BurstApplied { get; set; }

    /// <summary>
    /// A test's seam: while set, no burst's receive job is taken (header reads still are), so that a verdict can be made to arrive as late as the test likes without any real time passing. Setting it back and calling
    /// <see cref="DeliverResults"/> (or pushing) lets the held receives run, inline or on a worker. Audio thread.
    /// </summary>
    internal bool ReceivesHeld
    {
        get => _receivesHeld;
        set => _receivesHeld = value;
    }

    private volatile bool _receivesHeld;

    /// <summary>A test's hook, called just after each call into the adaptation rules.</summary>
    internal Action<AdaptationCall>? AdaptationCalled { get; set; }

    /// <summary>A test's hook, called on the audio thread when a burst becomes known: its first sample and how many samples before it the burst will be read from (see <see cref="ReceiveWindow"/>).</summary>
    internal Action<long, int>? WindowChosen { get; set; }

    /// <summary>The adaptation rules this station drives.</summary>
    internal LinkAdaptation Adaptation => _link;

    /// <summary>Headers that read and were not acted on, oldest first, the latest 64.</summary>
    internal IReadOnlyList<NotedHeader> NotedHeaders => _noted;

    /// <summary>Candidates the detector gave the station.</summary>
    internal long CandidatesSeen => Volatile.Read(ref _candidatesSeen);

    /// <summary>Candidates dropped without a header read because they lay inside a burst already known.</summary>
    internal long CandidatesIgnored => Volatile.Read(ref _candidatesIgnored);

    /// <summary>How many candidates may wait for a header read: <see cref="MaxCandidatesWaiting"/>, lower for a test.</summary>
    internal int CandidateLimit { get; set; } = MaxCandidatesWaiting;

    /// <summary>Candidates dropped unread because more than <see cref="MaxCandidatesWaiting"/> were waiting.</summary>
    internal long CandidatesDropped => Volatile.Read(ref _candidatesDropped);

    /// <summary>Candidates waiting for a header read, and the one being read.</summary>
    internal int CandidatesWaiting => _candidates.Count;

    /// <summary>Header reads begun.</summary>
    internal long HeaderReads => Volatile.Read(ref _headerReads);

    /// <summary>Candidates whose opening the ring had overwritten before a worker could read it.</summary>
    internal long HeadersLost => Volatile.Read(ref _headersLost);

    /// <summary>
    /// How many bursts the station has dropped, ever, because more than four were waiting for a worker: decoding is falling behind the audio, as on a processor too slow for the traffic. A dropped burst is not decoded and carries nothing up,
    /// but its <see cref="Receiving"/> is closed by a <see cref="BurstFinished"/> saying it did not decode; its datagrams are lost and the far station will count a silence. A host should report it whenever the count rises (a log line, say), so that its operator knows the computer is too slow.
    /// </summary>
    public long BurstsDropped => Volatile.Read(ref _burstsDropped);

    /// <summary>Bursts whose start the ring had overwritten before they could be copied.</summary>
    internal long BurstsLost => Volatile.Read(ref _burstsLost);

    /// <summary>Bursts whose result has been applied.</summary>
    internal long BurstsApplied => Volatile.Read(ref _burstsApplied);

    /// <summary>Candidates that read a header already known for a burst starting within a symbol, and so were the same burst.</summary>
    internal long BurstsMerged => Volatile.Read(ref _burstsMerged);

    /// <summary>Samples the detector's threshold estimate has been told to ignore: the length of each burst known, less what overlapped one before it.</summary>
    internal long PausedSamples => _pausedSamples;

    /// <summary>Takes a header read from candidate <paramref name="index"/> of <paramref name="opening"/> in as if a worker had read it. For a test of what a header the audio cannot show does (an unknown version).</summary>
    internal void TakeInHeader(long index, FormatOpening opening, BurstHeader header, ReadOnlySpan<byte> bits)
    {
        bits[..Math.Min(bits.Length, HeaderBitCount)].CopyTo(_headerBits);
        _headerBack = ReceiveWindow.Slack;
        _headerFirstWhole = 0;
        _headerCutSamples = 0;
        HandleHeader(new Candidate(index, opening, 1.0, false, true), HeaderStatus.Read, header);
    }

    /// <summary>Bursts known and not yet applied.</summary>
    internal int BurstsInFlight => _bursts.Count;

    /// <summary>True while a header read is released, running or finished and not yet taken in.</summary>
    internal bool HeaderJobPending
    {
        get
        {
            lock (_gate)
            {
                return _headerPhase != HeaderPhase.Idle;
            }
        }
    }

    /// <summary>Bursts waiting for a worker now.</summary>
    internal int BurstsQueued
    {
        get
        {
            lock (_gate)
            {
                return _jobQueue.Count;
            }
        }
    }

    /// <summary>
    /// The number of worker threads the host runs for this station. Bounds how many bursts may stream at once and how many receiver
    /// contexts the worker pool may make (a streaming burst and a one-shot job each hold one). Set it before the first Push. The default
    /// is 3 on a multi-core host (2 on a small one).
    /// <para>
    /// Raising it while the station runs applies to later choices. Lowering it stops new streams and stops new contexts being made, but
    /// does not shrink the contexts already in the pool (the pool stays at the highest count it reached), so contexts already made are
    /// reused and the total context count can remain above the new value; set it before the first Push for the pool to match it.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int WorkerCount
    {
        get => Volatile.Read(ref _workerCount);
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            Volatile.Write(ref _workerCount, value);
        }
    }

    /// <summary>Test seam: false makes every burst take the one-shot receive path, for comparing the two paths. True by default.</summary>
    internal bool StreamBursts { get; set; } = true;

    /// <summary>Test seam: called on the audio thread where an inline station runs jobs, for a test's synchronised worker thread(s) to take them.</summary>
    internal Action? WorkerSynchronize { get; set; }

    /// <summary>Test seam: when it returns true for a burst's start, its receive throws after starting so the failure path is exercised.</summary>
    internal Func<long, bool>? ReceiveFault { get; set; }

    /// <summary>Test seam: when it returns true for a streaming burst's start, the audio thread does not mark its capture complete, so the stream waits for audio though all of it has arrived.</summary>
    internal Func<long, bool>? HoldCaptureOpen { get; set; }

    /// <summary>Test seam: called on the worker just before a streaming receive runs its final FinishStream, so a test can hold it there.</summary>
    internal Action<long>? StreamCompleting { get; set; }

    /// <summary>Test seam: when true, results are applied at a detector frame's end only, as an inline station does, so a foreground worker run can be compared with an inline one sample for sample.</summary>
    internal bool ApplyResultsAtFrameEnds { get; set; }

    /// <summary>Test seam: when positive, each streaming burst runs at most this many worker slices before being left behind until the seam is cleared.</summary>
    internal int StreamSliceHold { get; set; }

    /// <summary>Most worker receiver contexts ever made at once, for tests that the pool is bounded by <see cref="WorkerCount"/>.</summary>
    internal int PeakWorkerContexts
    {
        get
        {
            lock (_gate)
            {
                return _peakContexts;
            }
        }
    }

    /// <summary>Worker receiver contexts made so far, for tests of the bound.</summary>
    internal int WorkerContextsCreated
    {
        get
        {
            lock (_gate)
            {
                return _contextsCreated;
            }
        }
    }

    /// <summary>Bursts whose streaming receive has been taken by a worker, for tests that prove the streaming path ran.</summary>
    internal long StreamedBursts
    {
        get
        {
            lock (_gate)
            {
                return _streamedBursts;
            }
        }
    }

    /// <summary>Selected streaming bursts not yet finished, aborted or fallen back, for tests that no slot leaks.</summary>
    internal int StreamsInProgress
    {
        get
        {
            lock (_gate)
            {
                return _streamingCount;
            }
        }
    }

    /// <summary>Passes held in the receivers of idle worker contexts, for tests that streams return every pass.</summary>
    internal int IdleReceiverPooledPasses
    {
        get
        {
            lock (_gate)
            {
                int total = 0;
                foreach (WorkerContext context in _freeContexts)
                {
                    total += context.Tracked.PooledPasses;
                }

                return total;
            }
        }
    }

    /// <summary>Passes ever made by the receivers of idle worker contexts, for tests that streams do not leak passes.</summary>
    internal int IdleReceiverPassesCreated
    {
        get
        {
            lock (_gate)
            {
                int total = 0;
                foreach (WorkerContext context in _freeContexts)
                {
                    total += context.Tracked.PassesCreated;
                }

                return total;
            }
        }
    }


    /// <summary>The adaptation rules' time for a sample index: seconds on the sample clock.</summary>
    private static double ClockSeconds(long sample) => sample / (double)SampleRate;

    /// <summary>True when a job or a streaming slice waits for <see cref="RunOne"/>: a header read, a burst to receive, or a stream to start or advance. Always false for an inline station. Safe from any thread.</summary>
    public bool HasWork
    {
        get
        {
            lock (_gate)
            {
                if (_headerPhase == HeaderPhase.Released)
                {
                    return true;
                }

                if (_inline)
                {
                    return _jobQueue.Count > 0;
                }

                if (_receivesHeld)
                {
                    return _jobQueue.Count > 0;
                }

                bool freeContext = HasFreeContextLocked();
                if (_jobQueue.Count > 0 && freeContext)
                {
                    return true;
                }

                foreach (BurstRecord r in _streams)
                {
                    if (StreamPending(r, freeContext) || StreamActiveReady(r))
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    /// <summary>
    /// Runs one job or one bounded slice of a streaming receive if work is waiting and returns true; false if none was. A header read is taken before a stream slice, since a read is short and the pause of the threshold estimate waits on it;
    /// receives go oldest first. A streaming receive runs in slices of <see cref="StreamStepSymbols"/> symbols as the audio arrives, so it yields between slices; a one-shot receive cannot be interrupted, so a host should run at least two workers.
    /// Safe to call from any number of threads at the same time, the audio thread's included between its own calls. Receiver contexts come from a pool bounded by <see cref="WorkerCount"/>: a stream holds one for its burst and a one-shot job rents one while it runs, so streams and jobs together never exceed the configured workers; at most <see cref="WorkerCount"/>
    /// bursts stream at once and further bursts fall back to the one-shot queue after their end. Works oldest burst first across stream slices and queued receives. It raises no event and calls nothing outside the library; its result is applied by the audio thread (see <see cref="DeliverResults"/>).
    /// </summary>
    public bool RunOne() => RunJob();

    /// <summary>Runs jobs until none is waiting and returns how many ran. Safe from any number of threads at the same time.</summary>
    public int RunPending()
    {
        int count = 0;
        while (RunJob())
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Takes in the jobs finished since the last call and applies every result that is ready, in the order the bursts started: <see cref="Received"/>, <see cref="PathReport"/> and <see cref="LinkState"/> are raised on this thread, and the
    /// adaptation rules are called, each with the burst's end on the sample clock. <see cref="Push"/> and <see cref="Skip"/> do this before they return; call it from the audio thread after workers finish when no audio is coming. A result
    /// is held back until no earlier burst can still turn up, which is a fraction of a second of audio after a short burst ends; the clock moving on releases it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public void DeliverResults()
    {
        EnsureNotAdvancing();
        _advancing = true;
        try
        {
            Pump();
            ApplyReadyResults();
        }
        finally
        {
            _advancing = false;
        }
    }

    private void InitialiseReceive()
    {
        _link = new LinkAdaptation();
    }

    // ---- feeding audio ----

    /// <summary>Feeds <paramref name="count"/> samples of audio (silence if <paramref name="audio"/> is empty) to the ring and the detector, in pieces that end at each frame's end.</summary>
    private void FeedAudio(ReadOnlySpan<float> audio, int count)
    {
        if (audio.IsEmpty)
        {
            // Dropped audio passes as silence; it says nothing about the band, so the carrier sense waits for real audio again.
            CarrierSenseSkipped();
        }

        int done = 0;
        while (done < count)
        {
            KeepWithinCap();

            // Before the next samples: take in finished jobs and start the next header read, so that a pause is in before a frame that needs it.
            Pump();
            int n = Math.Min(count - done, _detector.SamplesToNextFrame);
            ReadOnlySpan<float> piece;
            if (audio.IsEmpty)
            {
                n = Math.Min(n, _silence.Length);
                piece = _silence.AsSpan(0, n);
            }
            else
            {
                piece = audio.Slice(done, n);
            }

            if (!audio.IsEmpty)
            {
                // The top of the band is measured before the audio goes in, so that a quieting is applied at the sample it began.
                int consume = MeasureCarrierSense(piece, SampleCount);
                if (consume < n)
                {
                    n = consume;
                    piece = piece[..n];
                }
            }

            long pieceStart = SampleCount;
            RingWrite(piece);
            _detector.Push(piece);
            SampleCount += n;
            AppendStreams(piece, pieceStart);
            done += n;
            ApplyCarrierSense();
            if (_detector.FramesProcessed != _framesSeen)
            {
                OnFrame();

                // The results that are ready now are applied now, at the frame's end, whatever the block size: what a result sets going (a lone report, step 6) then starts at a sample that is a function of the audio.
                Pump();
                ApplyReadyResults();
            }
        }
    }

    private void RingWrite(ReadOnlySpan<float> piece)
    {
        int head = (int)(SampleCount % RingSamples);
        int first = Math.Min(piece.Length, RingSamples - head);
        piece[..first].CopyTo(_ring.AsSpan(head));
        piece[first..].CopyTo(_ring);
        Volatile.Write(ref _ringEnd, SampleCount + piece.Length);
    }

    /// <summary>Copies the ring from absolute sample <paramref name="from"/> to <paramref name="destination"/>; the audio thread's own read, which nothing can overwrite.</summary>
    private void RingCopy(long from, Span<float> destination)
    {
        int at = (int)(from % RingSamples);
        int first = Math.Min(destination.Length, RingSamples - at);
        _ring.AsSpan(at, first).CopyTo(destination);
        _ring.AsSpan(0, destination.Length - first).CopyTo(destination[first..]);
    }

    /// <summary>Appends an audio block, at absolute sample <paramref name="absStart"/>, to every streaming capture whose range it overlaps.</summary>
    private void AppendStreams(ReadOnlySpan<float> piece, long absStart)
    {
        if (_capturing.Count == 0 || piece.IsEmpty)
        {
            return;
        }

        long absEnd = absStart + piece.Length;
        bool wrote = false;
        for (int i = _capturing.Count - 1; i >= 0; i--)
        {
            BurstRecord r = _capturing[i];
            BurstJob? job = r.Job;
            if (job is null || Volatile.Read(ref job.Abandoned) != 0)
            {
                continue;
            }

            if (Volatile.Read(ref job.AudioFilled) >= job.Length)
            {
                // Only a test's hold leaves a capture here, all audio in and not yet marked complete.
                if (HoldCaptureOpen?.Invoke(r.Start) != true)
                {
                    Volatile.Write(ref job.CaptureComplete, 1);
                    _capturing.RemoveAt(i);
                    wrote = true;
                }

                continue;
            }

            long from = job.CaptureFrom;
            long to = from + job.Length;
            long lo = Math.Max(absStart, from);
            long hi = Math.Min(absEnd, to);
            if (hi <= lo)
            {
                continue;
            }

            int dest = (int)(lo - from);
            if (dest != Volatile.Read(ref job.AudioFilled))
            {
                // Audio arrives in order; a gap would mean the initial ring copy missed a block, which must not happen.
                throw new InvalidOperationException("A streaming capture received audio out of order.");
            }

            int src = (int)(lo - absStart);
            int count = (int)(hi - lo);
            piece.Slice(src, count).CopyTo(job.Samples.AsSpan(dest, count));
            int filled = dest + count;
            Volatile.Write(ref job.AudioFilled, filled);
            if (filled >= job.Length && HoldCaptureOpen?.Invoke(r.Start) != true)
            {
                Volatile.Write(ref job.CaptureComplete, 1);
                _capturing.RemoveAt(i);
            }

            wrote = true;
        }

        if (wrote)
        {
            _notify = true;
        }
    }

    private void RemoveCapturing(BurstRecord r)
    {
        for (int i = _capturing.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_capturing[i], r))
            {
                _capturing.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// A worker's read of the ring. The audio thread keeps writing, up to one frame beyond what it has published, so the copy is good only if the start is still a frame's worth inside the ring afterwards.
    /// </summary>
    private bool TryRingCopy(long from, Span<float> destination)
    {
        long end = Volatile.Read(ref _ringEnd);
        if (from < 0 || from + destination.Length > end || end + Frame - from > RingSamples)
        {
            return false;
        }

        RingCopy(from, destination);
        Interlocked.MemoryBarrier();
        return Volatile.Read(ref _ringEnd) + Frame - from <= RingSamples;
    }

    /// <summary>A frame has just been correlated: take its candidates, move the boundary, and forget what can no longer matter.</summary>
    private void OnFrame()
    {
        _framesSeen = _detector.FramesProcessed;
        _boundary = SampleCount;

        // One frame's candidates go in by index (then opening), so that a burst's own start is read before the candidates other openings find inside it, which are then ignored unread.
        int first = _candidates.Count;
        while (_detector.TryTake(out DetectedBurst d))
        {
            _candidatesSeen++;
            CandidateFound?.Invoke(d.Index, d.Opening, d.Peak);
            if (InOwnWindow(d.Index))
            {
                // The audio is muted or full of this station's own signal: nothing to find there.
                _candidatesMuted++;
                continue;
            }

            bool warm = _detector.EstimateWarm(d.Opening);
            bool strong = d.Peak >= ClearOfNoiseFactor * _detector.ThresholdOf(d.Opening);
            if (strong)
            {
                CarrierSenseBurstOrCandidate(d.Index);
            }

            _candidates.Add(new Candidate(d.Index, d.Opening, d.Peak, strong, warm));
        }

        // (An insertion sort: a frame gives a handful, and List.Sort makes a delegate each time it runs.)
        for (int i = first + 1; i < _candidates.Count; i++)
        {
            Candidate c = _candidates[i];
            int j = i - 1;
            while (j >= first && (_candidates[j].Index > c.Index || (_candidates[j].Index == c.Index && _candidates[j].Opening > c.Opening)))
            {
                _candidates[j + 1] = _candidates[j];
                j--;
            }

            _candidates[j + 1] = c;
        }

        if (_candidates.Count > CandidateLimit)
        {
            int excess = _candidates.Count - CandidateLimit;
            _candidates.RemoveRange(0, excess);
            _candidatesDropped += excess;
        }

        // A candidate can come out up to two frames after the start it names, so a burst is remembered for that long past its end.
        long keepFrom = SampleCount - (4L * CandidateReach);
        for (int i = _extents.Count - 1; i >= 0; i--)
        {
            if (_extents[i].End < keepFrom)
            {
                _extents.RemoveAt(i);
            }
        }

        ForgetOldWindows();
        RefreshPending();
    }

    // ---- pumping: the audio thread takes in finished jobs and starts the next ----

    private void Pump()
    {
        for (;;)
        {
            if (ConsumeHeader())
            {
                continue;
            }

            if (ReleaseHeader())
            {
                if (_inline)
                {
                    RunJob();
                }
                else
                {
                    WorkerSynchronize?.Invoke();
                }

                continue;
            }

            break;
        }

        CompleteBursts();
        if (_inline)
        {
            while (RunJob())
            {
            }
        }
        else
        {
            WorkerSynchronize?.Invoke();
        }

        SettleUnconfirmed();
        RefreshPending();
        if (_notify)
        {
            _notify = false;
            if (!_inline)
            {
                WorkAvailable?.Invoke();
            }
        }
    }

    /// <summary>Takes in the finished header read, if there is one.</summary>
    private bool ConsumeHeader()
    {
        Candidate candidate;
        HeaderStatus status;
        BurstHeader header;
        lock (_gate)
        {
            if (_headerPhase != HeaderPhase.Done)
            {
                return false;
            }

            candidate = _headerCandidate;
            status = _headerStatus;
            header = _headerRead;
            _headerPhase = HeaderPhase.Idle;
        }

        HandleHeader(candidate, status, header);
        return true;
    }

    /// <summary>
    /// Starts the next candidate's header read if none is going: the first in line whose opening is in the ring as of the last frame's end. A candidate inside a burst already known is dropped here,
    /// unread. True if a read was started.
    /// </summary>
    private bool ReleaseHeader()
    {
        lock (_gate)
        {
            if (_headerPhase != HeaderPhase.Idle)
            {
                return false;
            }
        }

        while (_candidates.Count > 0)
        {
            Candidate c = _candidates[0];
            if (InOwnWindow(c.Index))
            {
                _candidates.RemoveAt(0);
                _candidatesMuted++;
                continue;
            }

            // A candidate inside a burst already known, or within a symbol of its start (the same burst found again under another opening, which can be a frame or two later), is not read: reading
            // it could only find the same burst again, and waiting for its opening would hold up the candidates behind it.
            if (IsExplained(c.Index))
            {
                _candidates.RemoveAt(0);
                _candidatesIgnored++;
                continue;
            }

            if (c.Index + ReceiveLayout.OpeningSamples(c.Opening) > _boundary)
            {
                return false;
            }

            _candidates.RemoveAt(0);

            lock (_gate)
            {
                _headerCandidate = c;
                _headerPhase = HeaderPhase.Released;
            }

            _notify = true;
            return true;
        }

        return false;
    }

    private bool InsideKnownBurst(long index)
    {
        foreach (Extent e in _extents)
        {
            if (index > e.Start + Sym && index < e.End)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A header read has come back: a new burst, the same as one already known, or something to note.</summary>
    private void HandleHeader(Candidate c, HeaderStatus status, BurstHeader header)
    {
        CandidateJudged?.Invoke(c.Index, c.Opening, status == HeaderStatus.Read, SampleCount);
        if (status == HeaderStatus.Read)
        {
            CarrierSenseBurstOrCandidate(c.Index);
        }

        if (status == HeaderStatus.Lost)
        {
            _headersLost++;
            NothingCameOf(c);
            return;
        }

        if (status != HeaderStatus.Read)
        {
            NothingCameOf(c);
            return;
        }

        if (!header.IsKnownVersion && !(ReceiveLayout.Version0Headers && header.Version == 0))
        {
            Note(c, header, NoteReason.UnknownVersion);
            HoldForUnknownVersion(c.Warm);
            return;
        }

        if (header.Kind is not (BurstKind.Data or BurstKind.Report or BurstKind.Identification or BurstKind.Sounding))
        {
            // An unknown type under a known version still carries its length: the opening and the payload symbols it names.
            Note(c, header, NoteReason.UnsupportedKind);
            HoldForBurst(c.Index + ReceiveLayout.OpeningSamples(c.Opening) + (header.PayloadSymbols * Sym) + BurstRenderer.ProbeSamples(header.ProbeFollows));
            return;
        }

        if (header.Sender == 0)
        {
            Note(c, header, NoteReason.Invalid);
            NothingCameOf(c);
            return;
        }

        bool sounding = header.Kind == BurstKind.Sounding;
        int length;
        if (sounding)
        {
            // A sounding: the first-contact opening and header, then the tone and multitone. Its burst number is the
            // number of ladder steps, which fixes the true length; the header's payload-symbol field only keeps a
            // station that does not know the type off the channel long enough.
            if (header.Destination == 0 || header.ProbeFollows || header.Format != StandardFormats.FirstContact
                || StandardFormats.Describe(header.Format).Opening != c.Opening || header.BurstNumber is < 1 or > Sounding.MaxSteps)
            {
                // A sounding header this version does not accept may be a later variant, so hold the channel for the
                // length it names, as for a burst type this version does not know, rather than talking over it.
                Note(c, header, NoteReason.Invalid);
                HoldForBurst(c.Index + ReceiveLayout.OpeningSamples(c.Opening) + (header.PayloadSymbols * Sym));
                return;
            }

            length = ReceiveLayout.OpeningSamples(c.Opening) + Sounding.ToneSamples(header.BurstNumber);
        }
        else if (header.Kind is BurstKind.Data or BurstKind.Identification)
        {
            length = PayloadReceiver.SamplesNeededIf(header, ReceiveLayout);
            if (length < 0 || StandardFormats.Describe(header.Format).Opening != c.Opening || (header.Kind == BurstKind.Identification && header.Destination != 0))
            {
                // A burst with a payload opens the way its format says (a read under another opening is not a burst), and an identification burst is for everyone.
                Note(c, header, NoteReason.Invalid);
                NothingCameOf(c);
                return;
            }
        }
        else
        {
            length = ReceiveLayout.OpeningSamples(c.Opening);
        }

        // The probe is part of the burst for everything timed from its extent.
        length += BurstRenderer.ProbeSamples(header.ProbeFollows);

        // A header with this station's own number, that it did not send, means another station holds it: this one moves (docs/station-numbers.md). Everything else is noted as heard from that number.
        NoteSenderOfHeader(header.Sender);
        if (header.Sender != _number)
        {
            // A report for this station or a burst addressed to it answers the wait for a report and clears any query owed; other bursts from it extend the wait.
            NoteTurnReply(header.Sender, header.Kind, header.Destination, c.Index, header.Failed);
            NoteHeardFrom(header.Sender, header.Kind, header.Destination, length);

            // Which openings get through from a station is learned from every header read from it (M0LTE.OfdmFm#152).
            _link.HeardOpening(header.Sender, c.Opening, ClockSeconds(SampleCount));
        }

        foreach (Extent e in _extents)
        {
            if (e.Header == header && Math.Abs(e.Start - c.Index) <= Sym)
            {
                _burstsMerged++;
                HoldForBurst(e.End);
                return;
            }
        }

        int leadFor = header.Kind == BurstKind.Data || header.Kind == BurstKind.Report ? header.Destination : -1;
        NoteKeyUpLead(c.Index, header.Sender, leadFor, _headerCutSamples);
        bool cutSteady = true;
        if (_headerCutSamples < 0)
        {
            ShortStarts++;
            _headerCutSamples = 0;
        }
        else if (header.Sender != _number && header.Sender is >= 1 and <= 63)
        {
            cutSteady = _link.HeardOpeningStart(header.Sender, _number != 0 && leadFor == _number, _headerCutSamples, ClockSeconds(SampleCount));
        }

        if (header.Kind is BurstKind.Data or BurstKind.Identification)
        {
            NoteBurstNumberForLead(header.Sender, header.BurstNumber);
        }

        BurstRecord record = _freeRecords.Count > 0 ? _freeRecords.Pop() : new BurstRecord();
        record.Sequence = _burstSequence++;
        record.Start = c.Index;
        record.End = c.Index + length;
        record.Header = header;
        record.Opening = c.Opening;
        record.Job = null;
        record.From = AddressOfSender(header.Sender);
        record.Finished = false;
        record.Streaming = false;
        record.StreamStarted = false;
        record.StreamBusy = false;
        record.StreamSlices = 0;
        _headerBits.AsSpan().CopyTo(record.Bits);
        record.ReadBack = _headerBack;
        // The receiver leaves a start out only on this verdict: a cut with a key-up's shape, on a burst whose predecessor was cut too. Left to itself it would judge each burst alone.
        record.CutSteady = cutSteady && _headerFirstWhole > 0;
        record.FirstWhole = record.CutSteady ? _headerFirstWhole : 0;
        record.CutSamples = _headerCutSamples;
        if (_headerFirstWhole > 0)
        {
            CutOpenings++;
            if (WantsDetail())
            {
                Detail(TraceText.CutStart(StationName(header.Sender), record.CutSamples / 48.0));
            }
        }
        WindowChosen?.Invoke(c.Index, _headerBack);
        record.State = header.Kind == BurstKind.Report && !header.ProbeFollows ? BurstState.Report : BurstState.Known;
        int at = _bursts.Count;
        while (at > 0 && _bursts[at - 1].Start > record.Start)
        {
            at--;
        }

        _bursts.Insert(at, record);
        _extents.Add(new Extent(record.Start, record.End, header));
        PauseEstimateOver(record.Start, record.End);
        BurstKnown?.Invoke(SampleCount, record.End);
        Receiving?.Invoke(new ReceivingEvent(record.From, ClockSeconds(record.End)));
        // A burst to one station, or a report for one, gives that station the turn to answer in; a burst to everyone reserves none.
        int reserveFor = (header.Kind is BurstKind.Data or BurstKind.Report) && header.Destination != _number ? header.Destination : 0;
        _access.HeardHeader(header.Sender, record.Start, record.End, reserveFor, AnswerWindowAfter(record));
        if (record.State == BurstState.Known)
        {
            TryStartStreaming(record);
        }
    }

    /// <summary>
    /// The link address station <paramref name="number"/> is known by, for the Receiving bracket: an address the host has sent to that lives at it (the lowest key when there are several), else an address learned
    /// from its traffic (the lowest key), else <c>default</c> (empty) when it is known by no address. Read once per burst, when the header is read, so that what a decode learns cannot move the value that closes the bracket.
    /// </summary>
    private LinkAddress AddressOfSender(int number)
    {
        uint lowest = 0;
        LinkAddress host = default;
        foreach (AddressQueue q in _queueList)
        {
            if (q.Address.IsEveryone || q.Key == 0 || !_table.TryGet(q.Key, out AddressTable.Entry entry) || entry.Number != number)
            {
                continue;
            }

            if (lowest == 0 || q.Key < lowest)
            {
                lowest = q.Key;
                host = q.Address;
            }
        }

        if (lowest != 0)
        {
            return host;
        }

        foreach (KeyValuePair<uint, AddressTable.Entry> pair in _table.Entries)
        {
            if (pair.Value.Number == number && (lowest == 0 || pair.Key < lowest))
            {
                lowest = pair.Key;
            }
        }

        return lowest == 0 ? default : LinkAddress.FromKey(lowest);
    }

    /// <summary>
    /// Closes a burst's bracket, once: <see cref="BurstFinished"/> is raised for every <see cref="Receiving"/> and for no other burst. Called after the burst's last datagram is handed up, or when it can carry nothing.
    /// </summary>
    private void FinishBurst(BurstRecord r, bool decoded)
    {
        if (r.Finished)
        {
            return;
        }

        r.Finished = true;
        BurstFinished?.Invoke(new BurstFinishedEvent(r.From, decoded));
    }

    private void Note(Candidate c, BurstHeader header, NoteReason reason)
    {
        if (_noted.Count == MaxNoted)
        {
            _noted.RemoveAt(0);
        }

        _noted.Add(new NotedHeader(c.Index, c.Opening, header, reason));
        if (WantsDetail())
        {
            Detail(TraceText.HeaderNotUsed(SafeKind(reason)));
        }
    }

    /// <summary>
    /// Keeps the detector's threshold estimate from taking values over a burst. Marks go in by sample index and must not go backwards, so a burst that starts inside one already marked
    /// is clipped to begin where the last mark ended.
    /// </summary>
    private void PauseEstimateOver(long start, long end)
    {
        // While the pause for the station's own transmission is open the estimate is paused already, and its end is not known. A pause asked for inside it (a burst that ran into the key-up and whose result is
        // applied now) must not resume the estimate at its own end: that would let the rest of the muted key-up in. The own pause covers it, and closes at TransmitEnded.
        if (_ownEstimatePaused)
        {
            return;
        }

        long from = Math.Max(start, _lastMark);
        if (end <= from || _detector.FreeMarks < 2)
        {
            return;
        }

        _detector.PauseEstimate(from);
        _detector.ResumeEstimate(end);
        _lastMark = end;
        _pausedSamples += end - from;
    }

    /// <summary>
    /// Pauses the estimate for the station's own transmission, from its start. The end is not known yet: the host may keep the transmitter keyed after the burst (its callsign in Morse), and the receiver is muted the whole time, so the pause is left
    /// open and closed at <see cref="TransmitEnded"/> (<see cref="ResumeEstimateAfterOwnTransmission"/>). Pausing only over the burst's own samples would let the muted Morse into the estimate and pull the threshold under the noise.
    /// </summary>
    private void PauseEstimateForOwnTransmission(long start)
    {
        long from = Math.Max(start, _lastMark);
        if (_detector.FreeMarks < 1)
        {
            _ownEstimatePaused = false;
            return;
        }

        _detector.PauseEstimate(from);
        _lastMark = from;
        _ownEstimatePaused = true;
        _ownPauseFrom = from;
    }

    /// <summary>Closes the pause opened for the station's own transmission, at the end the audio layer reported plus the mute.</summary>
    private void ResumeEstimateAfterOwnTransmission(long end)
    {
        if (!_ownEstimatePaused)
        {
            return;
        }

        _ownEstimatePaused = false;
        long from = Math.Max(end, _lastMark);
        if (from > _ownPauseFrom)
        {
            _pausedSamples += from - _ownPauseFrom;
        }

        if (_detector.FreeMarks < 1)
        {
            return;
        }

        _detector.ResumeEstimate(from);
        _lastMark = from;
    }

    private bool HasFreeContextLocked() => _freeContexts.Count > 0 || _contextsCreated < WorkerCount;

    private WorkerContext? RentContextLocked()
    {
        if (_freeContexts.Count > 0)
        {
            return _freeContexts.Pop();
        }

        if (_contextsCreated >= WorkerCount)
        {
            return null;
        }

        _contextsCreated++;
        if (_contextsCreated > _peakContexts)
        {
            _peakContexts = _contextsCreated;
        }

        return new WorkerContext(ReceiveLayout);
    }

    private void AddStreamLocked(BurstRecord r)
    {
        int at = 0;
        while (at < _streams.Count && (Older(_streams[at], r) || _streams[at].Sequence == r.Sequence))
        {
            at++;
        }

        _streams.Insert(at, r);
    }

    private void RemoveStreamLocked(BurstRecord r)
    {
        if (!r.Streaming)
        {
            return;
        }

        _streams.Remove(r);
        r.Streaming = false;
        _streamingCount--;
    }

    private static bool Older(BurstRecord a, BurstRecord b) =>
        a.Start < b.Start || (a.Start == b.Start && a.Sequence < b.Sequence);

    /// <summary>Makes a receive job of each known burst whose last sample (and its pad) is in the ring.</summary>
    private void CompleteBursts()
    {
        for (int i = 0; i < _bursts.Count; i++)
        {
            BurstRecord r = _bursts[i];
            if (r.State != BurstState.Known || SampleCount < r.End + PostPadSamples)
            {
                continue;
            }

            BurstJob? pendingJob = null;
            if (r.Streaming)
            {
                lock (_gate)
                {
                    if (r.State != BurstState.Known || r.StreamStarted)
                    {
                        // A worker took the stream before its end reached us; its receive continues.
                        continue;
                    }

                    // No worker took the stream before the burst ended: fall back to the one-shot queued path, as before.
                    r.StreamBusy = false;
                    RemoveStreamLocked(r);
                }

                pendingJob = r.Job;
                r.Job = null;
                RemoveCapturing(r);
            }

            long oldest = SampleCount - RingSamples;
            long from = Math.Max(Math.Max(0, r.Start - PrePadSamples), oldest);
            if (from > r.Start)
            {
                r.State = BurstState.Lost;
                _burstsLost++;
                if (pendingJob is not null)
                {
                    AbandonJobCapture(pendingJob);
                    ReturnJob(pendingJob);
                }

                if (WantsFlow())
                {
                    Flow(TraceText.LostBurst(StationName(r.Header.Sender)));
                }

                continue;
            }

            int total = (int)(r.End + PostPadSamples - from);
            int payloadRoom = r.Header.Kind is BurstKind.Sounding or BurstKind.Report ? 0 : PayloadReceiver.PayloadRoomIf(r.Header, ReceiveLayout);
            BurstJob job;
            if (pendingJob is not null)
            {
                job = pendingJob;
                ResetJob(job);
                if (job.Samples.Length < total)
                {
                    job.Samples = new float[total];
                }

                if (job.Payload.Length < payloadRoom)
                {
                    job.Payload = new byte[payloadRoom];
                }
            }
            else
            {
                job = RentJob(total, payloadRoom);
            }

            RingCopy(from, job.Samples.AsSpan(0, total));
            job.Length = total;
            job.Pre = (int)(r.Start - from);
            job.Decoded = false;
            job.PayloadBytes = 0;
            job.Sudden = false;
            job.HasQuality = false;
            job.HasProbe = false;
            r.Job = job;
            int droppedSender = 0;
            lock (_gate)
            {
                r.State = BurstState.Queued;
                _jobQueue.Add(r);
                while (_jobQueue.Count > MaxQueuedBursts)
                {
                    BurstRecord oldestQueued = _jobQueue[0];
                    _jobQueue.RemoveAt(0);
                    oldestQueued.State = BurstState.Dropped;
                    _burstsDropped++;
                    droppedSender = oldestQueued.Header.Sender;
                    AbandonStreamRecord(oldestQueued);
                    ReturnJob(oldestQueued.Job!);
                    oldestQueued.Job = null;
                }
            }

            BurstQueued?.Invoke(r.Start);
            if (droppedSender != 0 && WantsFlow())
            {
                Flow(TraceText.DroppedBurst(StationName(droppedSender)));
            }

            _notify = true;
        }
    }

    /// <summary>Gives a burst a streaming capture at its header read when a worker receiver is free to take it. A burst that is not taken by the time its end plus pad arrives falls back to the one-shot queue.</summary>
    private void TryStartStreaming(BurstRecord r)
    {
        if (!StreamBursts || _inline || _receivesHeld)
        {
            return;
        }

        if (r.Header.Kind is not (BurstKind.Data or BurstKind.Identification) || !PayloadReceiver.Readable(r.Header, ReceiveLayout))
        {
            return;
        }

        int need = PayloadReceiver.SamplesNeededIf(r.Header, ReceiveLayout);
        if (need < 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_streamingCount >= WorkerCount)
            {
                return;
            }
        }

        long oldest = SampleCount - RingSamples;
        long from = Math.Max(Math.Max(0, r.Start - PrePadSamples), oldest);
        if (from > r.Start)
        {
            return;
        }

        int total = (int)(r.End + PostPadSamples - from);
        int payloadRoom = PayloadReceiver.PayloadRoomIf(r.Header, ReceiveLayout);
        if (total <= 0 || payloadRoom < 0)
        {
            return;
        }

        BurstJob job = RentJob(total, payloadRoom);
        ResetJob(job);
        job.CaptureFrom = from;
        job.Length = total;
        job.Pre = (int)(r.Start - from);
        int initial = (int)Math.Clamp(SampleCount - from, 0, total);
        if (initial > 0)
        {
            RingCopy(from, job.Samples.AsSpan(0, initial));
        }

        job.AudioFilled = initial;
        job.WorkerFed = 0;
        job.Began = 0;
        job.NeedStep = 0;
        job.CaptureComplete = initial >= total ? 1 : 0;
        job.Abandoned = 0;
        job.StreamFinished = 0;
        job.StreamContext = null;

        bool accepted = false;
        lock (_gate)
        {
            if (StreamBursts && !_inline && !_receivesHeld && _streamingCount < WorkerCount && r.State == BurstState.Known && !r.Streaming)
            {
                r.Streaming = true;
                r.StreamStarted = false;
                r.StreamBusy = false;
                r.Job = job;
                _streamingCount++;
                AddStreamLocked(r);
                accepted = true;
            }
        }

        if (!accepted)
        {
            ReturnJob(job);
            return;
        }

        if (initial < total)
        {
            _capturing.Add(r);
        }

        _notify = true;
    }

    private BurstJob RentJob(int samples, int payloadRoom)
    {
        BurstJob job = _freeJobs.Count > 0 ? _freeJobs.Pop() : new BurstJob();
        if (job.Samples.Length < samples)
        {
            job.Samples = new float[samples];
        }

        if (job.Payload.Length < payloadRoom)
        {
            job.Payload = new byte[payloadRoom];
        }

        ResetJob(job);
        return job;
    }

    private static void ResetJob(BurstJob job)
    {
        job.Length = 0;
        job.Pre = 0;
        job.Decoded = false;
        job.PayloadBytes = 0;
        job.Sudden = false;
        job.HasQuality = false;
        job.HasOpeningQuality = false;
        job.HasProbe = false;
        job.Known = 0;
        job.MissLength = 0;
        job.OpeningRms = 0;
        job.Sounding = null;
        job.CaptureFrom = 0;
        job.AudioFilled = 0;
        job.WorkerFed = 0;
        job.Began = 0;
        job.NeedStep = 0;
        job.CaptureComplete = 0;
        job.Abandoned = 0;
        job.StreamFinished = 0;
        job.StreamContext = null;
    }

    private void ReturnJob(BurstJob job) => _freeJobs.Push(job);

    // ---- the jobs themselves, run by whoever calls RunOne (or Push, for an inline station) ----

    private readonly record struct StreamSliceResult(bool Progressed, bool Finished);

    private static bool ActiveStreamReady(BurstJob job)
    {
        if (Volatile.Read(ref job.StreamFinished) != 0 || Volatile.Read(ref job.Abandoned) != 0)
        {
            return false;
        }

        if (Volatile.Read(ref job.Began) == 0)
        {
            return true;
        }

        if (Volatile.Read(ref job.AudioFilled) > Volatile.Read(ref job.WorkerFed))
        {
            return true;
        }

        if (Volatile.Read(ref job.NeedStep) != 0)
        {
            return true;
        }

        return Volatile.Read(ref job.CaptureComplete) != 0;
    }

    /// <summary>A selected stream not yet begun that a worker could begin now. Caller holds the gate.</summary>
    private static bool StreamPending(BurstRecord r, bool freeContext) =>
        r.State == BurstState.Known && r.Streaming && !r.StreamStarted && !r.StreamBusy && freeContext;

    /// <summary>A begun stream, not with a worker, that has audio or a step ready (and is not held back by a test). Caller holds the gate.</summary>
    private bool StreamActiveReady(BurstRecord r) =>
        r.State == BurstState.Running && r.Streaming && r.StreamStarted && !r.StreamBusy && r.Job is { } job && ActiveStreamReady(job)
            && (StreamSliceHold <= 0 || r.StreamSlices < StreamSliceHold);

    /// <summary>Picks and runs one job. <paramref name="exclude"/> is a stream that has just had a slice with no progress: it is passed over, so that a newer ready stream (or a header read, or the queue) goes next, in the usual order.</summary>
    private bool RunJob(BurstRecord? exclude = null, bool afterNoProgress = false)
    {
        Candidate candidate = default;
        bool header = false;
        BurstRecord? queued = null;
        WorkerContext? queuedContext = null;
        BurstRecord? stream = null;
        WorkerContext? streamContext = null;
        bool streamStart = false;
        lock (_gate)
        {
            if (_headerPhase == HeaderPhase.Released)
            {
                _headerPhase = HeaderPhase.Running;
                candidate = _headerCandidate;
                header = true;
            }
            else if (_inline)
            {
                if (_jobQueue.Count == 0 || _receivesHeld)
                {
                    return false;
                }

                queued = _jobQueue[0];
                _jobQueue.RemoveAt(0);
                queued.State = BurstState.Running;
                queuedContext = RentContextLocked();
                if (queuedContext is null)
                {
                    queued.State = BurstState.Queued;
                    _jobQueue.Insert(0, queued);
                    return false;
                }
            }
            else if (!_receivesHeld)
            {
                bool free = HasFreeContextLocked();
                BurstRecord? queuedHead = _jobQueue.Count > 0 && free ? _jobQueue[0] : null;
                BurstRecord? best = null;
                bool bestPending = false;
                foreach (BurstRecord r in _streams)
                {
                    if (ReferenceEquals(r, exclude))
                    {
                        continue;
                    }

                    bool pending = StreamPending(r, free);
                    if (!pending && !StreamActiveReady(r))
                    {
                        continue;
                    }

                    if (best is null || Older(r, best))
                    {
                        best = r;
                        bestPending = pending;
                    }
                }

                if (queuedHead is not null && (best is null || Older(queuedHead, best)))
                {
                    queued = queuedHead;
                    _jobQueue.RemoveAt(0);
                    queued.State = BurstState.Running;
                    queuedContext = RentContextLocked();
                    if (queuedContext is null)
                    {
                        queued.State = BurstState.Queued;
                        _jobQueue.Insert(0, queued);
                        return false;
                    }
                }
                else if (best is not null)
                {
                    stream = best;
                    if (bestPending)
                    {
                        stream.State = BurstState.Running;
                        stream.StreamStarted = true;
                        stream.StreamBusy = true;
                        stream.Job!.StreamContext = RentContextLocked();
                        if (stream.Job.StreamContext is null)
                        {
                            stream.State = BurstState.Known;
                            stream.StreamStarted = false;
                            stream.StreamBusy = false;
                            return false;
                        }

                        streamContext = stream.Job.StreamContext;
                        streamStart = true;
                        _streamedBursts++;
                    }
                    else
                    {
                        stream.StreamBusy = true;
                        streamContext = stream.Job!.StreamContext;
                        streamStart = false;
                    }
                }
                else
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        if (header)
        {
            return RunHeaderJob(candidate);
        }

        if (queued is not null)
        {
            return RunQueuedJob(queued, queuedContext!);
        }

        return RunStreamJob(stream!, streamStart, streamContext!, afterNoProgress);
    }

    private bool RunHeaderJob(Candidate candidate)
    {
        try
        {
            var jobStart = new JobStart(true, candidate.Index);
            JobStarting?.Invoke(jobStart);
            RunHeaderRead(candidate);
            JobFinished?.Invoke(jobStart);
        }
        catch
        {
            // Settle the job as failed so that the audio thread is not left waiting for it, then let the caller see the fault.
            lock (_gate)
            {
                _headerStatus = HeaderStatus.Unreadable;
                _headerPhase = HeaderPhase.Done;
            }

            throw;
        }

        return true;
    }

    private bool RunQueuedJob(BurstRecord burst, WorkerContext context)
    {
        try
        {
            var jobStart = new JobStart(false, burst.Start);
            JobStarting?.Invoke(jobStart);
            RunReceive(context, burst);
            JobFinished?.Invoke(jobStart);
        }
        catch
        {
            lock (_gate)
            {
                burst.Job!.Decoded = false;
                burst.Job.HasQuality = false;
                burst.Job.HasProbe = false;
                burst.State = BurstState.Done;
            }

            throw;
        }
        finally
        {
            lock (_gate)
            {
                _freeContexts.Push(context);
            }
        }

        return true;
    }

    private bool RunStreamJob(BurstRecord stream, bool streamStart, WorkerContext context, bool afterNoProgress = false)
    {
        BurstJob job = stream.Job!;
        long streamStartSample = stream.Start;
        StreamSliceResult slice;
        try
        {
            var jobStart = new JobStart(false, streamStartSample, IsStream: true);
            if (streamStart)
            {
                JobStarting?.Invoke(jobStart);
            }

            slice = AdvanceStream(stream, job, context);
            if (slice.Finished)
            {
                JobFinished?.Invoke(jobStart);
                return true;
            }
        }
        catch
        {
            FailStream(stream, job, context);
            throw;
        }

        lock (_gate)
        {
            stream.StreamBusy = false;
            stream.StreamSlices++;
        }

        if (slice.Progressed)
        {
            return true;
        }

        if (!afterNoProgress)
        {
            // Nothing new for this stream: pick again without it, so that a newer ready stream is not left waiting for the next audio piece.
            return RunJob(stream, afterNoProgress: true);
        }

        BurstRecord? queued = null;
        WorkerContext? queuedContext = null;
        lock (_gate)
        {
            if (!_inline && !_receivesHeld && _jobQueue.Count > 0 && HasFreeContextLocked())
            {
                queued = _jobQueue[0];
                _jobQueue.RemoveAt(0);
                queued.State = BurstState.Running;
                queuedContext = RentContextLocked();
                if (queuedContext is null)
                {
                    queued.State = BurstState.Queued;
                    _jobQueue.Insert(0, queued);
                    return false;
                }
            }
        }

        return queued is null ? false : RunQueuedJob(queued, queuedContext!);
    }

    private StreamSliceResult AdvanceStream(BurstRecord r, BurstJob job, WorkerContext context)
    {
        bool progressed = false;
        BlockDecodePool.NoteWorker(1);
        try
        {
            if (Volatile.Read(ref job.Began) == 0)
            {
                context.Tracked.LeaveOutCutStart = r.CutSteady;
                context.Tracked.BeginStream(ReadAt(r, job), job.Length, r.Header, r.Bits, job.Payload.Length);
                Volatile.Write(ref job.Began, 1);
                progressed = true;
            }

            int available = Volatile.Read(ref job.AudioFilled);
            int fed = Volatile.Read(ref job.WorkerFed);
            if (available > fed)
            {
                context.Tracked.FeedCapture(job.Samples.AsSpan(fed, available - fed));
                fed = available;
                Volatile.Write(ref job.WorkerFed, fed);
                progressed = true;
            }

            bool stepped = context.Tracked.StepPipeline(StreamStepSymbols, null);
            Volatile.Write(ref job.NeedStep, stepped ? 1 : 0);
            if (stepped)
            {
                progressed = true;
            }

            bool complete = Volatile.Read(ref job.CaptureComplete) != 0;
            if (complete && fed >= job.Length && !stepped)
            {
                if (ReceiveFault?.Invoke(r.Start) == true)
                {
                    throw new InvalidOperationException("Injected receive fault.");
                }

                StreamCompleting?.Invoke(r.Start);
                PayloadReceiveResult result = context.Tracked.FinishStream(job.Payload);
                StoreReceiveResult(r, job, context, job.Samples.AsSpan(0, job.Length), result);
                CompleteStream(r, job, context);
                return new StreamSliceResult(true, true);
            }

            return new StreamSliceResult(progressed, false);
        }
        finally
        {
            BlockDecodePool.NoteWorker(-1);
        }
    }

    private void CompleteStream(BurstRecord r, BurstJob job, WorkerContext context)
    {
        long start = r.Start;
        lock (_gate)
        {
            Volatile.Write(ref job.StreamFinished, 1);
            job.StreamContext = null;
            r.StreamBusy = false;
            RemoveStreamLocked(r);
            r.State = BurstState.Done;
            _freeContexts.Push(context);
        }

        ReceiveDone?.Invoke(start);
    }

    private void FailStream(BurstRecord r, BurstJob job, WorkerContext context)
    {
        lock (_gate)
        {
            bool owned = ReferenceEquals(job.StreamContext, context);
            job.StreamContext = null;
            Volatile.Write(ref job.Abandoned, 1);
            Volatile.Write(ref job.StreamFinished, 1);
            RemoveStreamLocked(r);
            r.StreamBusy = false;
            r.State = BurstState.Done;
            if (owned)
            {
                job.Decoded = false;
                job.HasQuality = false;
                job.HasOpeningQuality = false;
                job.HasProbe = false;
                job.PayloadBytes = 0;
                job.Sudden = false;
                try
                {
                    context.Tracked.AbortStream();
                }
                finally
                {
                    _freeContexts.Push(context);
                }
            }
        }
    }

    private static void AbandonJobCapture(BurstJob job)
    {
        Volatile.Write(ref job.Abandoned, 1);
        Volatile.Write(ref job.StreamFinished, 1);
    }

    private void AbandonStreamRecord(BurstRecord r)
    {
        WorkerContext? context = null;
        lock (_gate)
        {
            if (r.Job is { } job)
            {
                AbandonJobCapture(job);
                context = job.StreamContext;
                job.StreamContext = null;
            }

            r.StreamBusy = false;
            RemoveStreamLocked(r);
        }

        if (context is not null)
        {
            context.Tracked.AbortStream();
            lock (_gate)
            {
                _freeContexts.Push(context);
            }
        }

        RemoveCapturing(r);
    }

    private void RunHeaderRead(Candidate c)
    {
        // The opening is copied with the samples before the found start that a window may reach; the candidate's index stays the burst's start for everything else.
        int n = ReceiveLayout.OpeningSamples(c.Opening);
        long from = Math.Max(0, c.Index - ReceiveWindow.Furthest);
        int found = (int)(c.Index - from);
        Span<float> opening = _headerScratch.AsSpan(0, found + n);
        HeaderStatus status;
        BurstHeader read = default;
        int firstWhole = 0;
        int cutSamples = 0;
        int at = ReceiveWindow.ReadFrom(found);
        if (!TryRingCopy(from, opening))
        {
            status = HeaderStatus.Lost;
        }
        else
        {
            Interlocked.Increment(ref _headerReads);
            status = _headerReader.TryRead(opening, at, c.Opening, out read) ? HeaderStatus.Read : HeaderStatus.Unreadable;
            if (status == HeaderStatus.Read)
            {
                // How much of the opening arrived, before the window is chosen: the choice prepares the measurer again for the format's drive.
                _headerOpening.FindStart(opening, at, c.Opening, _headerReader.Bits, out firstWhole, out cutSamples, out bool keyUp);
                if (firstWhole > 0 && !keyUp)
                {
                    // Short, but not as a key-up leaves a start: a fade, a receiver's attack, another station. It is the path's own, stays in what the burst says about the
                    // path, and says nothing either way about the sender's lead-in.
                    firstWhole = 0;
                    cutSamples = -1;
                }
            }

            if (status == HeaderStatus.Read && read.Kind is BurstKind.Data or BurstKind.Identification && (uint)read.Format < StandardFormats.Count && StandardFormats.Describe(read.Format).Opening == c.Opening)
            {
                at = ReceiveWindow.Choose(_headerOpening, opening, found, read, _headerReader.Bits, _headerQuality);
            }
        }

        int back = found - at;

        lock (_gate)
        {
            _headerStatus = status;
            _headerRead = read;
            if (status == HeaderStatus.Read)
            {
                _headerReader.Bits.CopyTo(_headerBits);
                _headerBack = back;
                _headerFirstWhole = firstWhole;
                _headerCutSamples = cutSamples;
            }

            _headerPhase = HeaderPhase.Done;
        }
    }

    private void RunReceive(WorkerContext context, BurstRecord r)
    {
        BurstJob job = r.Job!;
        ReadOnlySpan<float> capture = job.Samples.AsSpan(0, job.Length);
        if (r.Header.Kind == BurstKind.Sounding)
        {
            // Only the station a sounding is addressed to measures it; everyone else learns only its length and holds
            // the channel, so no receive path allocates for a sounding that is not theirs.
            if (_number != 0 && r.Header.Destination == _number)
            {
                job.Sounding = SoundingMeasurement.Measure(ReceiveLayout, capture, job.Pre, r.Header.BurstNumber, _receiveUnitsPerKhz);
            }

            job.Decoded = false;
            job.HasQuality = false;
            lock (_gate)
            {
                r.State = BurstState.Done;
            }

            ReceiveDone?.Invoke(r.Start);
            return;
        }

        if (r.Header.Kind == BurstKind.Report)
        {
            // Its header said everything but what the probe behind it measures, which is of use only to the station it is for.
            job.Decoded = true;
            job.HasQuality = false;
            if (_number != 0 && r.Header.Destination == _number)
            {
                MeasureProbe(job, context, capture, job.Pre + ReceiveLayout.OpeningSamples(r.Opening));
            }

            lock (_gate)
            {
                r.State = BurstState.Done;
            }

            ReceiveDone?.Invoke(r.Start);
            return;
        }

        if (ReceiveFault?.Invoke(r.Start) == true)
        {
            throw new InvalidOperationException("Injected receive fault.");
        }

        PayloadReceiveResult result;
        BlockDecodePool.NoteWorker(1);
        try
        {
            context.Tracked.LeaveOutCutStart = r.CutSteady;
            result = context.Tracked.Receive(capture, ReadAt(r, job), r.Header, r.Bits, job.Payload);

            // A failed payload is measured from its opening, which also uses the pool: still counted as a worker.
            StoreReceiveResult(r, job, context, capture, result);
        }
        finally
        {
            BlockDecodePool.NoteWorker(-1);
        }

        lock (_gate)
        {
            r.State = BurstState.Done;
        }

        ReceiveDone?.Invoke(r.Start);
    }

    /// <summary>Where in its capture a burst is read from: the window the header job chose, before the found start.</summary>
    private static int ReadAt(BurstRecord r, BurstJob job) => Math.Max(0, job.Pre - r.ReadBack);

    private static void StoreReceiveResult(BurstRecord r, BurstJob job, WorkerContext context, ReadOnlySpan<float> capture, PayloadReceiveResult result)
    {
        job.Sudden = context.Tracked.Sudden;
        job.Known = context.Tracked.KnownSymbols;
        ReadOnlySpan<double> miss = context.Tracked.Miss;
        job.MissLength = miss.Length;
        miss.CopyTo(job.Miss);
        if (r.Header.Kind is BurstKind.Data or BurstKind.Identification)
        {
            // The level of the training that arrived: a start that was cut off is no part of it, and with none of the training there the level is not known (0).
            int whole = Math.Max(0, context.Tracked.Layout.TrainingSymbols(r.Opening) - r.FirstWhole);
            int training = whole * BurstRenderer.SymbolSamples;
            double sum = 0;
            int from = job.Pre + (r.FirstWhole * BurstRenderer.SymbolSamples);
            int count = Math.Min(training, job.Length - from);
            for (int i = 0; i < count; i++)
            {
                sum += (double)capture[from + i] * capture[from + i];
            }

            job.OpeningRms = count > 0 ? Math.Sqrt(sum / count) : 0;
        }

        if (result.Accepted && result.CheckPassed)
        {
            job.Decoded = true;
            job.PayloadBytes = result.PayloadBytes;
            ReadOnlySpan<double> quality = context.Tracked.Quality;
            if (quality.Length == Carriers)
            {
                quality.CopyTo(job.Quality);
                FormatSpec heard = StandardFormats.Describe(r.Header.Format);
                MarkUnmeasured(job.Quality, heard.FirstCarrier, heard.Carriers);
                quality.CopyTo(job.OpeningQuality);
                MarkUnmeasured(job.OpeningQuality, 0, HeaderReader.OpeningCarriers(heard.Opening));
                context.Tracked.OpeningLowQuality.CopyTo(job.OpeningLow);
                job.HasQuality = true;
                job.HasOpeningQuality = true;
            }
        }
        else
        {
            job.Decoded = false;
            job.HasOpeningQuality = false;
            context.Tracked.LeaveOutCutStart = r.CutSteady;
            job.HasQuality = context.Tracked.MeasureOpening(capture, ReadAt(r, job), r.Header, r.Bits, job.Quality);
        }

        // The tracking's delays are against where the burst was read from, and the probe starts where they end: that far before the found start is put back first.
        if (r.Header.ProbeFollows && context.Tracked.TryTrackedEnd(out double delay, out double ppm) && Math.Abs(ppm) <= ProbeOffsetLimitPpm)
        {
            int symbols = context.Tracked.Layout.OpeningSymbols(r.Opening) + r.Header.PayloadSymbols;
            int readBack = job.Pre - ReadAt(r, job);
            MeasureProbe(job, context, capture, ReadAt(r, job) + readBack + (symbols * Sym) + (int)Math.Round(delay * SampleRate));
        }
    }

    /// <summary>
    /// The clock offset beyond which a probe is not measured, parts in a million. A payload's tracking ends in the wrong place when its clock runs away, and the probe would be looked for there. Sound cards
    /// are 100 or so apart; more is a radio whose clock is still settling after key-up.
    /// </summary>
    internal const double ProbeOffsetLimitPpm = 300.0;

    private static void MeasureProbe(BurstJob job, WorkerContext context, ReadOnlySpan<float> capture, int start) =>
        job.HasProbe = context.Probe.Measure(capture, start, ProbeRenderer.Symbols, job.ProbeQuality, job.ProbeBound);

    private static ProbeReading ProbeOf(BurstJob? job) => job is { HasProbe: true } ? new ProbeReading(job.ProbeQuality, job.ProbeBound) : default;

    /// <summary>
    /// Makes the quality of a decoded burst safe to give the adaptation rules: NaN on every carrier its payload did not use, those above
    /// its last tone and, for a payload that starts above the first tone, those below its first. The receiver holds 1.0 (0 dB) on the
    /// carriers above the opening's band, and the opening's own estimate on those of the opening's band outside the payload. Both are placeholders for "not measured by the payload" that the receiver's own results keep, but the
    /// rules read only NaN as "not measured" and would take them as figures, a burst at the first-contact format as -13.7 dB on 277
    /// carriers. A burst that failed is measured from its opening, which already leaves NaN outside the opening's carriers.
    /// </summary>
    private static void MarkUnmeasured(Span<double> quality, int firstCarrier, int payloadCarriers)
    {
        quality[..firstCarrier].Fill(double.NaN);
        int end = firstCarrier + payloadCarriers;
        if (end < quality.Length)
        {
            quality[end..].Fill(double.NaN);
        }
    }

    // ---- applying results, in order ----

    private bool UnsettledBefore(long start)
    {
        foreach (Candidate c in _candidates)
        {
            if (c.Index < start)
            {
                return true;
            }
        }

        lock (_gate)
        {
            return _headerPhase != HeaderPhase.Idle && _headerCandidate.Index < start;
        }
    }

    private void ApplyReadyResults()
    {
        if ((_inline || ApplyResultsAtFrameEnds) && SampleCount != _boundary)
        {
            // An inline station (and a test's frame-end comparison run) applies its results at a frame's end only, so that the same audio gives the same events at the same samples however it is cut into blocks (a station with workers applies them as they come).
            return;
        }

        long floor = _detector.CandidateFloor;
        int known = _bursts.Count;
        _applyingResults = true;
        try
        {
            ApplyBursts(floor);
        }
        finally
        {
            _applyingResults = false;
        }

        RefreshPending();

        // A failed report waits while a later burst from its station is unapplied (IsReady): once one has been applied, it may be ready.
        if (_reportCheckDeferred || _bursts.Count < known)
        {
            _reportCheckDeferred = false;
            EnsureReportRequest();
        }

        // With nothing earlier to come, a neighbour can be seen to have gone quiet for good.
        long safe = floor;
        if (_bursts.Count > 0)
        {
            safe = Math.Min(safe, _bursts[0].Start);
        }

        foreach (Candidate c in _candidates)
        {
            safe = Math.Min(safe, c.Index);
        }

        lock (_gate)
        {
            if (_headerPhase != HeaderPhase.Idle)
            {
                safe = Math.Min(safe, _headerCandidate.Index);
            }
        }

        CheckGone(ClockSeconds(Math.Min(safe, SampleCount)));
    }

    private void ApplyBursts(long floor)
    {
        while (_bursts.Count > 0)
        {
            BurstRecord r = _bursts[0];
            BurstState state = r.State;
            if (state is BurstState.Known or BurstState.Queued or BurstState.Running)
            {
                break;
            }

            if (floor < r.Start || UnsettledBefore(r.Start))
            {
                break;
            }

            _bursts.RemoveAt(0);
            _burstsApplied++;
            bool decoded = state switch
            {
                BurstState.Done => r.Header.Kind == BurstKind.Sounding || (r.Job?.Decoded ?? false),
                BurstState.Report => true,
                _ when r.Header.Kind == BurstKind.Report => true,
                _ => false,
            };
            BurstApplied?.Invoke(r.Start, r.End, r.Header, r.StreamStarted);
            try
            {
                CheckGone(ClockSeconds(r.End));
                switch (state)
                {
                    case var _ when r.Header.Kind == BurstKind.Report:
                        // With a probe that could not be received, too: the header said the rest.
                        ApplyReport(r);
                        break;
                    case BurstState.Done when r.Header.Kind == BurstKind.Identification:
                        ApplyIdentification(r);
                        break;
                    case BurstState.Done when r.Header.Kind == BurstKind.Sounding:
                        ApplySounding(r);
                        break;
                    case BurstState.Done:
                        ApplyData(r);
                        break;
                }
            }
            finally
            {
                // A host handler above can throw, and the burst has already left the list: close its bracket and return its record whatever the handler did, so a Receiving is still closed by exactly one BurstFinished.
                try
                {
                    // The bracket closes after the last datagram is handed up (or when there was none to hand up). A report and a sounding have no coded payload: their header reading is all there is to decode.
                    FinishBurst(r, decoded);
                }
                finally
                {
                    if (r.Job is { } job)
                    {
                        WorkerContext? streamContext;
                        lock (_gate)
                        {
                            streamContext = job.StreamContext;
                            job.StreamContext = null;
                            RemoveStreamLocked(r);
                        }

                        if (streamContext is not null)
                        {
                            streamContext.Tracked.AbortStream();
                            lock (_gate)
                            {
                                _freeContexts.Push(streamContext);
                            }
                        }

                        RemoveCapturing(r);
                        ReturnJob(job);
                        r.Job = null;
                    }
                    else
                    {
                        lock (_gate)
                        {
                            RemoveStreamLocked(r);
                        }

                        RemoveCapturing(r);
                    }

                    r.StreamStarted = false;
                    r.StreamBusy = false;
                    _freeRecords.Push(r);
                }
            }
        }
    }

    private void ApplyData(BurstRecord r)
    {
        BurstJob job = r.Job!;
        BurstHeader h = r.Header;
        double now = ClockSeconds(r.End);
        int sender = h.Sender;
        bool mine = _number != 0 && h.Destination == _number;
        bool everyone = h.Destination == 0;
        bool decoded = job.Decoded;
        ReadOnlySpan<double> quality = job.HasQuality ? job.Quality : default;
        LinkReport? their = null;
        int? capability = null;
        PayloadPrelude prelude = default;
        bool unpacked = false;
        int usedDriveOffsetDb = 0;
        int? advisedDriveOffsetDb = null;
        ReadOnlySpan<byte> payload = job.Payload.AsSpan(0, job.PayloadBytes);
        DatagramReader datagrams = default;
        ExtensionReader items = default;
        if (decoded)
        {
            // Every data burst is unpacked, whoever it is for: its From says where its sender's addresses live.
            unpacked = PayloadCodec.TryUnpack(payload, everyone, out prelude, out items, out datagrams);
            if (unpacked && h.Version == 0 && prelude.Recommended is int oldNumber)
            {
                // A recording from before header version 1 (the ReceiveLayout seam): its prelude names the format by its old 8-bit number.
                prelude = prelude with { Recommended = BurstHeaderCodec.FromVersion0Format(oldNumber & 255) };
            }
            if (unpacked && mine)
            {
                their = new LinkReport(prelude.Recommended, prelude.Failed);
                capability = prelude.Capability;
            }

            if (unpacked)
            {
                ReadCalibrationItems(items, sender, r.End, mine);
                ReadTuneItem(items, sender, now, mine, out usedDriveOffsetDb, out advisedDriveOffsetDb);
                if (mine)
                {
                    ReadLeadItem(items, sender, now);
                }
                if (!SoundingsSuspended && prelude.Capability is int word)
                {
                    NoteCapability(sender, word);
                }

                // The Transmit item is a fact about the sender, whoever the burst was for: keep it before the level check
                // and before the recommendation for that sender is worked out.
                HeardTransmitLimits(sender, items, now);
            }

            NoteBurstLevel(sender, h.Kind, h.Format, job.OpeningRms, usedDriveOffsetDb);
            _link.NoteDriveOpening(sender, KeyUpMedianSeconds(sender));
        }

        NeighbourBefore before = Trace is not null ? CaptureNeighbour(sender) : default;

        double footing = ReceivedFooting(sender, h.Format, opening: !decoded, usedDriveOffsetDb);
        LossClass loss = _link.Classify(sender, h.Format, decoded, quality, job.Miss.AsSpan(0, job.MissLength), job.Known, job.Sudden, now);
        ReadOnlySpan<double> openingQuality = job.HasOpeningQuality ? job.OpeningQuality : default;
        LinkReport? owed = _link.HeardDataClassified(sender, h.Destination, h.Format, decoded, quality, now, footing, job.Sudden, their, capability, loss, openingQuality, job.HasOpeningQuality ? job.OpeningLow : default, ProbeOf(job));
        AdaptationCalled?.Invoke(new AdaptationCall(false, sender, h.Destination, h.Format, decoded, quality.ToArray(), now, footing, job.Sudden, their, capability, owed, loss));

        // The drive trial's comparison, on the opening's mean quality, which every burst of a format measures the same way.
        if (mine && CanTune(sender))
        {
            int? adviceBefore = _link.DriveAdviceFor(sender);
            double openingMean = decoded && job.HasOpeningQuality
                ? MeanQualityDb(job.OpeningQuality, BurstRenderer.Carriers)
                : !decoded && job.HasQuality ? MeanQualityDb(job.Quality, BurstRenderer.Carriers) : double.NaN;
            LinkAdaptation.DriveUpdate drive = _link.NoteDriveBurst(sender, h.Format, decoded, usedDriveOffsetDb, openingMean, now);
            int? adviceAfter = _link.DriveAdviceFor(sender);
            if (Trace is not null)
            {
                if (drive.Finished && WantsDetail())
                {
                    Detail(TraceText.DriveTrial(StationName(sender), drive.OffsetDb, drive.GainDb));
                }

                if (drive.Raised && adviceAfter is int raised)
                {
                    Flow(TraceText.DriveRaised(StationName(sender), raised, drive.GainDb));
                }
                else if (drive.Lowered && adviceAfter is int lowered)
                {
                    Flow(TraceText.DriveLowered(StationName(sender), lowered));
                }
                else if (drive.Barred && WantsDetail())
                {
                    Detail(TraceText.DriveBarred(StationName(sender), drive.OffsetDb, drive.GainDb));
                }
                else if (adviceBefore != adviceAfter && adviceAfter is int held && WantsDetail())
                {
                    Detail(TraceText.DriveAdvice(StationName(sender), held));
                }
            }
        }
        bool valid = false;
        uint? forKey = null;
        ReadOnlySpan<byte> runs = default;
        int datagramCount = 0;
        if (unpacked)
        {
            // The block's From runs must add up to the datagrams: a burst whose do not (or that has none) is treated as malformed, and nothing is learned from it or delivered from it.
            valid = ReadAddressItems(items, datagrams, sender, now, out forKey, out runs, out datagramCount);
        }

        if (Trace is not null)
        {
            TraceHeardData(h, job, decoded, unpacked && valid, datagramCount, forKey, before, loss);
            if (unpacked && mine && prelude.Recommended is int toldFormat && (toldFormat != before.ReportFormat || prelude.Failed) && WantsFlow())
            {
                Flow(TraceText.ToldBy(StationName(sender), StandardFormats.Rate(toldFormat), prelude.Failed));
            }
        }

        if (unpacked)
        {
            if (mine && prelude.Recommended is int recommended)
            {
                RaisePathReport(sender, recommended, prelude.Failed, now);
                ClearQuery(sender); // a prelude that gives a recommendation is a report, and answers a query
            }

            if (valid && (mine || everyone))
            {
                if (mine)
                {
                    // This station was just spoken to: an answer it has ready within the answer window goes in the first slot (packet-net/pdn-soundmodem#899).
                    if (StampSpokenTo(sender, r, report: false) && SampleCount - r.End <= _spokenToWindow[sender] && HasQueuedAt(sender, expeditedOnly: false))
                    {
                        if (WantsDetail())
                        {
                            Detail(TraceText.GoingStraightOnAfterData(StationName(sender)));
                        }

                        // What is queued is not built before the host has had the time to add to it (#106): the burst's datagrams were only just handed over, and its stack answers a little later.
                        HoldReply(sender, r.End, SampleCount + ReplySettleAfterDelivery, fromSend: false);
                        _access.GoStraightOn();
                    }
                }

                HearingSender = sender;
                double db = MeanQualityDb(job.Quality, StandardFormats.Describe(h.Format));
                Addressing addressing = mine ? Addressing.ToThisStation : forKey is null ? Addressing.ToEveryone : Addressing.ForAddressNotYetLocated;
                LinkAddress? forAddress = forKey is uint askedKey ? LinkAddress.FromKey(askedKey) : null;
                int run = 0;
                int left = 0;
                uint fromKey = 0;
                byte protocol = 0;
                while (datagrams.TryNext(out ReadOnlySpan<byte> datagram))
                {
                    while (left == 0)
                    {
                        fromKey = PayloadCodec.ReadKey(runs[(run * PayloadCodec.RunBytes)..]);
                        protocol = runs[(run * PayloadCodec.RunBytes) + PayloadCodec.KeyBytes];
                        left = runs[(run * PayloadCodec.RunBytes) + PayloadCodec.KeyBytes + 1];
                        run++;
                    }

                    left--;
                    int offset = (int)Unsafe.ByteOffset(ref MemoryMarshal.GetReference(payload), ref MemoryMarshal.GetReference(datagram));
                    Received?.Invoke(new ReceivedEvent(job.Payload.AsMemory(offset, datagram.Length), LinkAddress.FromKey(fromKey), protocol, addressing, forAddress, db));
                }
            }

            if (valid && everyone && forKey is uint asked && _ownKeys.Contains(asked) && Callsign is not null)
            {
                // A burst to everyone for one of this station's own addresses: owe the sender an announcement of where the address lives (it rides on data going back, or goes alone after the requested-report wait).
                OweAnnouncement(sender, asked, r.End);
            }
        }

        if (mine)
        {
            if (decoded && unpacked && prelude.Wanted)
            {
                NoteAskForLead(sender, r.End);
            }

            NoteVerdict(sender, r.End, owed, decoded && unpacked && prelude.Wanted, decoded, delivered: valid && datagramCount > 0);
        }

        RaiseLinkState(sender, now);
    }

    /// <summary>The on-air number of the station whose burst is being reported to the host, while <see cref="Received"/> or <see cref="Identified"/> is raised. For tests: no host sees it.</summary>
    internal int HearingSender { get; private set; }

    /// <summary>
    /// Reads the items of a decoded data burst's block. The From item's runs must be whole runs (6 bytes each; a count of 0 is an announcement of an address, which belongs to no datagram) whose counts add up to the datagrams in the burst; if they do, each key lives at the sender from now (the latest
    /// burst heard wins) and true is returned, with the runs and the For key if there is one. If they do not (no From, a length that is not whole runs, counts that do not add up), nothing is learned and false is returned. Items with other tags are skipped, as is a For item
    /// of the wrong length, and only the first From counts. Allocates nothing once the addresses are known.
    /// </summary>
    private bool ReadAddressItems(ExtensionReader items, DatagramReader datagrams, int sender, double now, out uint? forKey, out ReadOnlySpan<byte> runs, out int count)
    {
        forKey = null;
        runs = default;
        count = 0;
        bool haveFrom = false;
        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == PayloadCodec.FromTag && !haveFrom)
            {
                haveFrom = true;
                runs = value;
            }
            else if (tag == PayloadCodec.ForTag && value.Length == PayloadCodec.KeyBytes)
            {
                forKey = PayloadCodec.ReadKey(value);
            }
        }

        while (datagrams.TryNext(out _))
        {
            count++;
        }

        if (!haveFrom && count == 0)
        {
            // Items and no datagrams, with nothing said about addresses: a burst that carries only what the modems tell each other (a Lead item sent in place of a report). Nothing to learn, nothing wrong.
            return true;
        }

        if (!haveFrom || runs.Length == 0 || runs.Length % PayloadCodec.RunBytes != 0)
        {
            return false;
        }

        int total = 0;
        for (int i = 0; i < runs.Length; i += PayloadCodec.RunBytes)
        {
            int n = runs[i + PayloadCodec.KeyBytes + 1];
            total += n;
        }

        if (total != count)
        {
            return false;
        }

        for (int i = 0; i < runs.Length; i += PayloadCodec.RunBytes)
        {
            uint key = PayloadCodec.ReadKey(runs[i..]);
            int was = _table.Learn(key, sender, now);
            if (was != sender)
            {
                TraceFound(key, sender, was);
            }
        }

        return true;
    }

    private void ApplyReport(BurstRecord r)
    {
        BurstHeader h = r.Header;
        if (_number == 0 || h.Destination != _number)
        {
            // A report for another station, or for everyone, is read and neither measured nor acted on.
            return;
        }

        double now = ClockSeconds(r.End);

        // This station was just spoken to by a report: an answer it queues within the answer window goes in the first slot, as after a data burst addressed to it (#899).
        bool stamped = StampSpokenTo(h.Sender, r, report: true);

        if (WantsFlow())
        {
            Flow(TraceText.ToldBy(StationName(h.Sender), StandardFormats.Rate(h.Format), h.Failed));
        }

        _link.HeardReport(h.Sender, h.Format, h.Failed, now, h.NotHeld);
        if (r.Job is { HasProbe: true } job)
        {
            NeighbourBefore before = Trace is not null ? CaptureNeighbour(h.Sender) : default;
            LinkReport? owed = _link.HeardProbe(h.Sender, ProbeOf(job), now);
            TraceProbe(h.Sender, job);
            // The line for what a burst measured gives its signal, and a report has none: only a change in the rate is said.
            TraceMeasured(h.Sender, h.Format, true, double.NaN, before with { Measures = _link.TryGetNeighbour(h.Sender, out LinkNeighbour? nb) && nb is not null ? nb.Measures : before.Measures });
            NoteVerdict(h.Sender, r.End, owed, asked: false, decoded: true);
        }

        if (h.ReportWanted && !IgnoresQueries)
        {
            // A query: the sender asked for a report. Answer in the first slot. An older receiver ignores the bit and reads an ordinary report.
            NoteQueryForLead(h.Sender, r.Start, r.End);

            // It asks because it heard no answer, and a query that opens a step narrower than it was told to use is its last before giving up. If this station asked it for an opening that has
            // not been arriving, the answer recommends a narrower one.
            NoteAnswersNotHeard(h.Sender, now, r.Opening);
            OweQueryAnswer(h.Sender, r.End);
        }
        else
        {
            // Any other report to this station is about something of this station's that it heard.
            NoteHeardByForLead(h.Sender);
        }

        AdaptationCalled?.Invoke(new AdaptationCall(true, h.Sender, h.Destination, h.Format, false, [], now, null, false, new LinkReport(h.Format, h.Failed), null, null));
        RaisePathReport(h.Sender, h.Format, h.Failed, now);

        // An answer already queued goes in the first slot now, with the rate this report brought; one the host queues on hearing the result goes through Send's own check while the channel has not been busy since.
        if (stamped && HasQueuedAt(h.Sender, expeditedOnly: false))
        {
            if (WantsDetail())
            {
                Detail(TraceText.GoingStraightOn(StationName(h.Sender)));
            }

            HoldReply(h.Sender, r.End, SampleCount + ReplySettleAfterDelivery, fromSend: false);
            _access.GoStraightOn();
        }

        if (h.Failed)
        {
            RaiseNotDecoded(h.Sender, r.Start);
        }

        RaiseLinkState(h.Sender, now);
    }

    // The mean over a format's own payload tones, from its first to its last.
    private static double MeanQualityDb(ReadOnlySpan<double> quality, FormatSpec spec)
    {
        int first = Math.Min(spec.FirstCarrier, quality.Length);
        return MeanQualityDb(quality[first..], spec.Carriers);
    }

    private static double MeanQualityDb(ReadOnlySpan<double> quality, int carriers)
    {
        double sum = 0;
        int count = 0;
        for (int c = 0; c < carriers && c < quality.Length; c++)
        {
            double q = quality[c];
            if (double.IsFinite(q))
            {
                sum += 10 * Math.Log10(Math.Max(q, 1e-12));
                count++;
            }
        }

        return count == 0 ? double.NaN : sum / count;
    }

    // ---- what the station knows of each address the host has sent to ----

    /// <summary>
    /// The largest datagram one burst to a station carries at this format: the longest burst's payload less the largest prelude, the block of items with one From key and the datagram's length. The Transmit, Calibration and Tune items are
    /// not counted: <see cref="Station.Send"/> leaves them out of a burst when a datagram would not otherwise fit, so they never make a datagram too large.
    /// </summary>
    internal static int DatagramRoomFor(int format) => Math.Max(0, PayloadCodec.Capacity(format, StandardFormats.MaxSymbols) - DatagramOverhead);

    /// <summary>
    /// The bytes one burst to an address carries within <see cref="BurstCeilingSamples"/>, at <paramref name="format"/>: the payload's room at the ceiling symbols, less the prelude when the burst is to a station and the block of items with
    /// one From run (and a For key when it goes to everyone for an address not located). Each datagram's two-byte length is part of the room. A burst of more than 255 datagrams from one address needs a further From run, which takes
    /// <see cref="PayloadCodec.RunBytes"/> more; the figure leaves that out, as the number of frames, and so the number of runs, is the host's.
    /// The Transmit, Calibration and Tune items are not counted: <see cref="Station.Send"/> leaves them out when a datagram would not otherwise fit.
    /// </summary>
    internal static int BurstRoomFor(int format, bool located, bool withFor, int leadSamples = BurstRenderer.DefaultLeadSamples)
    {
        int overhead = located ? PreludeBytes : 0;
        int block = PayloadCodec.AddressBlockSize(1, !located && withFor);
        return Math.Max(0, PayloadCodec.Capacity(format, CeilingSymbolsFor(format, leadSamples)) - overhead - block);
    }

    /// <summary>The reply waits, in seconds, for a full burst at <paramref name="format"/> before anything has been measured of the neighbour: the 1.2 constants. The link's figures do not depend on the burst the host last sent; <see cref="TransmittedEvent"/> carries the figure for the burst that just went.</summary>
    internal static (double Typical, double Upper) ReplyWaitsFor(int format, int leadSamples = BurstRenderer.DefaultLeadSamples)
    {
        double airtime = FullBurstAirtimeSeconds(format, leadSamples);
        return (ReplyWait.Typical(airtime), ReplyWait.Upper(airtime));
    }

    /// <summary>
    /// The reply waits for a full burst at <paramref name="format"/> to station <paramref name="who"/>: the measured turn-round's median and high excess over the decode, plus this full burst's decode estimate, never below the 1.2 constants (<see cref="ReplyWait.Typical"/> and <see cref="ReplyWait.Upper"/>)
    /// for the full burst; otherwise the constants of the full burst at that format.
    /// </summary>
    private (double Typical, double Upper) ReplyWaitsForFullBurst(int who, int format) =>
        MeasuredReplyWaits(who, format, FullBurstAirtimeSeconds(format, LeadFor(who))) ?? ReplyWaitsFor(format, LeadFor(who));

    /// <summary>
    /// The reply waits for a burst of <paramref name="airtimeSeconds"/> at <paramref name="format"/> to station <paramref name="who"/>: the measured turn-round's median and high excess over the decode, plus this burst's decode estimate,
    /// never below the 1.2 constants (<see cref="ReplyWait.Typical"/> and <see cref="ReplyWait.Upper"/>) for this burst; otherwise the constants. The measured excess carries a peer's T2 or longer access from the burst it answered to this burst's decode.
    /// </summary>
    private (double Typical, double Upper) ReplyWaitsForBurst(int who, int format, double airtimeSeconds) =>
        MeasuredReplyWaits(who, format, airtimeSeconds) ?? (ReplyWait.Typical(airtimeSeconds), ReplyWait.Upper(airtimeSeconds));

    /// <summary>
    /// The measured turn-round's figures for <paramref name="who"/> on a burst of <paramref name="airtimeSeconds"/> at <paramref name="format"/>: the median and the high excess over the decode estimate, plus this burst's decode, floored at
    /// the 1.2 constants (<see cref="ReplyWait.Typical"/> and <see cref="ReplyWait.Upper"/>) for this burst (the upper includes the ordinary access wait a reply that misses the first slot pays). Null before any turn has been measured or for a station never heard. The typical is never above the upper.
    /// </summary>
    private (double Typical, double Upper)? MeasuredReplyWaits(int who, int format, double airtimeSeconds)
    {
        if (who is < 1 or > 63 || !_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null || nb.TurnCount == 0)
        {
            return null;
        }

        double decode = ReplyWait.DecodeSeconds(format, airtimeSeconds);
        double upper = Math.Max(ReplyWait.Upper(airtimeSeconds), nb.TurnHighSeconds.GetValueOrDefault() + decode);
        double typical = Math.Max(ReplyWait.Typical(airtimeSeconds), nb.TurnMedianSeconds.GetValueOrDefault() + decode);
        return (Math.Min(typical, upper), upper);
    }

    /// <summary>The path state of a located station: gone after a query gave up until the station is heard again, being queried while one is in progress, otherwise up.</summary>
    private LinkPathState PathStateOf(int who) => _pathGone[who] ? LinkPathState.Gone : _queryAttempt[who] > 0 ? LinkPathState.BeingQueried : LinkPathState.Up;

    /// <summary>What the station knows of neighbour <paramref name="who"/>, with the format <c>Choose</c> gives now. False when the rules hold nothing about it.</summary>
    private bool DescribeStation(int who, double now, out int chosen, out LinkKnowledge knowledge, out double age, out int told)
    {
        told = -1;
        chosen = 0;
        knowledge = LinkKnowledge.FirstContact;
        age = 0;
        if (!_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null)
        {
            return false;
        }

        chosen = _link.Choose(who, now).Format;
        told = nb.Told ?? -1;
        if (nb.ReportFormat is not null)
        {
            knowledge = LinkKnowledge.Report;
            age = now - nb.ReportTime.GetValueOrDefault(now);
        }
        else if (nb.Recommended is not null || nb.Measures > 0)
        {
            knowledge = LinkKnowledge.OwnEstimate;
            age = now - (nb.MeasuredAt ?? nb.LastHeard ?? now);
        }

        return true;
    }

    /// <summary>The station an address lives at now, or 0 when the station has not located it, or has forgotten it (the station it was at has gone unheard for ten minutes).</summary>
    private int LocatedAt(uint key, double now)
    {
        if (!_table.TryGet(key, out AddressTable.Entry entry))
        {
            return 0;
        }

        if (_link.TryGetNeighbour(entry.Number, out LinkNeighbour? nb) && nb?.LastHeard is double heard && now - heard > LinkAdaptation.ForgetSeconds)
        {
            return 0;
        }

        return entry.Number;
    }

    /// <summary>What the host should know of an address it has sent to, as a <see cref="LinkStateEvent"/>, with the format <c>Choose</c> gives now (or -1 when it is not located).</summary>
    private LinkStateEvent DescribeAddress(AddressQueue q, double now, out int chosen)
    {
        int who = LocatedAt(q.Key, now);
        if (who == 0)
        {
            chosen = -1;
            return new LinkStateEvent(q.Address, false, null, null, null, RoomFor(StandardFormats.FirstContact, false, true), LinkKnowledge.FirstContact, 0, q.Forgotten,
                BurstRoomFor(StandardFormats.FirstContact, located: false, withFor: true), null, null, q.Forgotten ? LinkPathState.Gone : null);
        }

        LinkPathState path = PathStateOf(who);
        if (!DescribeStation(who, now, out chosen, out LinkKnowledge knowledge, out double age, out int told))
        {
            chosen = -1;
            (double Typical, double Upper) first = ReplyWaitsFor(StandardFormats.FirstContact);
            return new LinkStateEvent(q.Address, true, null, null, null, DatagramRoomFor(StandardFormats.FirstContact), LinkKnowledge.FirstContact, 0, false,
                BurstRoomFor(StandardFormats.FirstContact, located: true, withFor: false), first.Typical, first.Upper, path);
        }

        (double Typical, double Upper) waits = ReplyWaitsForFullBurst(who, chosen);

        bool known = knowledge != LinkKnowledge.FirstContact;
        return new LinkStateEvent(q.Address, true, known ? chosen : null, known ? StandardFormats.Rate(chosen) * 1000.0 : null, told >= 0 ? StandardFormats.Rate(told) * 1000.0 : null, DatagramRoomFor(chosen), knowledge, Math.Max(0, age), false,
            BurstRoomFor(chosen, located: true, withFor: false, LeadFor(who)), waits.Typical, waits.Upper, path);
    }

    /// <summary>How far a measured reply wait must move before the host is told again, seconds: the advice's dead band, so that a turn-by-turn jitter in the measurement does not chatter.</summary>
    internal const double ReplyWaitDeadBandSeconds = 0.1;

    /// <summary>True when a reply wait differs from the figure the host was last told, beyond the dead band (null against a figure, or the other way, always counts).</summary>
    private static bool ReplyWaitMoved(double? shown, double? now) =>
        shown is null || now is null ? shown != now : Math.Abs(now.Value - shown.Value) > ReplyWaitDeadBandSeconds;

    /// <summary>Raises <see cref="LinkState"/> for an address the host has sent to if what it would say differs from what it said last.</summary>
    private void RefreshAddress(AddressQueue q, double now)
    {
        LinkStateEvent link = DescribeAddress(q, now, out int chosen);
        if (link.Located)
        {
            q.Forgotten = false;
        }

        if (q.Shown && q.ShownLocated == link.Located && q.ShownGone == link.Gone && q.ShownFormat == chosen && q.ShownRoom == link.DatagramRoom && q.ShownBurstRoom == link.BurstRoom
            && q.ShownPathState == link.PathState && q.ShownKnowledge == link.Knowledge && q.ShownTold == link.RecommendedRateBitsPerSecond
            && !ReplyWaitMoved(q.ShownReplyTypical, link.ReplyWaitTypicalSeconds) && !ReplyWaitMoved(q.ShownReplyUpper, link.ReplyWaitUpperSeconds))
        {
            return;
        }

        q.Shown = true;
        q.ShownLocated = link.Located;
        q.ShownGone = link.Gone;
        q.ShownFormat = chosen;
        q.ShownRoom = link.DatagramRoom;
        q.ShownBurstRoom = link.BurstRoom;
        q.ShownPathState = link.PathState;
        q.ShownTold = link.RecommendedRateBitsPerSecond;
        q.ShownKnowledge = link.Knowledge;
        q.ShownReplyTypical = link.ReplyWaitTypicalSeconds;
        q.ShownReplyUpper = link.ReplyWaitUpperSeconds;
        LinkState?.Invoke(link);
    }

    /// <summary>Raises <see cref="LinkState"/> for each address the host has sent to that lives at station <paramref name="who"/>, when what it knows of them changed.</summary>
    private void RaiseLinkState(int who, double now)
    {
        if (!_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null)
        {
            return;
        }

        _stationShown[who] = new StationShown(true, false);
        for (int i = 0; i < _queueList.Count; i++)
        {
            AddressQueue q = _queueList[i];
            if (!q.Address.IsEveryone && LocatedAt(q.Key, now) == who)
            {
                RefreshAddress(q, now);
            }
        }
    }

    /// <summary>Why a station's addresses were forgotten, for the trace.</summary>
    private enum ForgetWhy
    {
        /// <summary>Ten minutes without a word.</summary>
        Unheard,

        /// <summary>Its number now belongs to another station.</summary>
        ChangedHands,

        /// <summary>Two stations hold its number.</summary>
        Clash,
    }

    /// <summary>Raises <see cref="PathReport"/> for each address the host has sent to that lives at station <paramref name="who"/>.</summary>
    private void RaisePathReport(int who, int? recommended, bool failed, double now)
    {
        for (int i = 0; i < _queueList.Count; i++)
        {
            AddressQueue q = _queueList[i];
            if (!q.Address.IsEveryone && LocatedAt(q.Key, now) == who)
            {
                PathReport?.Invoke(new PathReportEvent(q.Address, recommended, failed));
            }
        }
    }

    /// <summary>
    /// Forgets where every address at station <paramref name="who"/> lives: the station was unheard for ten minutes, or its number changed hands. Each address the host has sent to
    /// that lived there is told with <see cref="LinkState"/> (not located, <see cref="LinkStateEvent.Gone"/>); a datagram waiting for it goes to everyone from now on. The same for a number whose id changed.
    /// </summary>
    private void ForgetAddressesAt(int who, double now, ForgetWhy why)
    {
        ResetQuery(who);
        ForgetKeyUps(who);
        ForgetTurns(who);
        _affected.Clear();
        for (int i = 0; i < _queueList.Count; i++)
        {
            AddressQueue q = _queueList[i];
            if (!q.Address.IsEveryone && _table.TryGet(q.Key, out AddressTable.Entry entry) && entry.Number == who)
            {
                q.Forgotten = true;
                _affected.Add(q);
                if (WantsFlow())
                {
                    string address = DestText(q.Address);
                    Flow(why switch
                    {
                        ForgetWhy.Unheard => TraceText.LostUnheard(address),
                        ForgetWhy.Clash => TraceText.LostClash(address, who),
                        _ => TraceText.LostChangedHands(address, who),
                    });
                }
            }
        }

        if (_affected.Count == 0 && WantsDetail())
        {
            Detail(TraceText.ForgotStation(who, why switch
            {
                ForgetWhy.Unheard => TraceWords.ForgotUnheard,
                ForgetWhy.Clash => TraceWords.ForgotClash,
                _ => TraceWords.ForgotHands,
            }));
        }

        _table.ForgetStation(who);
        foreach (AddressQueue q in _affected)
        {
            RefreshAddress(q, now);
        }
    }

    /// <summary>Forgets what is known of each neighbour the rules forget by <paramref name="seconds"/>: ten minutes without a word. The rules drop the record themselves the next time they are given the time for it.</summary>
    private void CheckGone(double seconds)
    {
        for (int who = 1; who < _stationShown.Length; who++)
        {
            if (_stationShown[who].Shown && !_stationShown[who].Gone && _link.TryGetNeighbour(who, out LinkNeighbour? nb) && nb?.LastHeard is double heard
                && seconds - heard > LinkAdaptation.ForgetSeconds)
            {
                _stationShown[who] = _stationShown[who] with { Gone = true };
                ForgetAddressesAt(who, seconds, ForgetWhy.Unheard);
            }
        }
    }
}
