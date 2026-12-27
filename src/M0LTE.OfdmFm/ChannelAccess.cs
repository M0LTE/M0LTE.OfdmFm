namespace M0LTE.OfdmFm;

/// <summary>Which wait a transmission needs before it may go (docs/station-design.md F). Lower is more urgent.</summary>
internal enum TransmitClass
{
    /// <summary>A lone report, or the identification the station owes: the first slot.</summary>
    Report = 0,

    /// <summary>An expedited datagram: the first slot.</summary>
    Expedited = 1,

    /// <summary>Ordinary traffic: the channel clear for the first-slot time, then a drawn number of slots.</summary>
    Ordinary = 2,
}

/// <summary>What happened to an access request.</summary>
internal enum AccessStage
{
    /// <summary>Handed to the audio layer.</summary>
    Granted,

    /// <summary>Taken back from the audio layer before it was keyed, and queued again.</summary>
    Withdrawn,

    /// <summary>The audio layer keyed it.</summary>
    Started,

    /// <summary>It finished.</summary>
    Ended,
}

/// <summary>A change in an access request, on the sample clock.</summary>
/// <param name="Id">The id <see cref="Station.Enqueue"/> returned.</param>
/// <param name="Stage">What happened.</param>
/// <param name="Sample">The clock when it did (for started and ended, the index the audio layer reported).</param>
internal readonly record struct AccessEvent(long Id, AccessStage Stage, long Sample);

/// <summary>What a note from the channel-access rules is about (for the station's trace: nothing else reads it).</summary>
internal enum AccessNoteKind
{
    /// <summary>A request was queued.</summary>
    Requested,

    /// <summary>The random wait for ordinary traffic was drawn: <see cref="AccessNote.A"/> is the draw, <see cref="AccessNote.B"/> the number of slots it was drawn from (-1 for the single delay, where the draw is samples).</summary>
    Drawn,

    /// <summary>The head of the queue will be granted at <see cref="AccessNote.Sample"/> if the channel stays clear.</summary>
    Scheduled,

    /// <summary>A request was handed to the audio layer.</summary>
    Granted,

    /// <summary>A request handed over and not keyed was taken back; <see cref="AccessNote.Cause"/> says why.</summary>
    Withdrawn,
}

/// <summary>Why the channel is busy, or why a request was taken back. One cause: the most telling.</summary>
internal enum AccessCause
{
    /// <summary>None.</summary>
    None,

    /// <summary>The station's own transmission, or its tail.</summary>
    OwnTransmission,

    /// <summary>The host's carrier indication.</summary>
    Carrier,

    /// <summary>A burst (or an unreadable candidate) heard from another station.</summary>
    HeardBurst,

    /// <summary>A carrier the station heard in the receiver's own audio, by the hiss going quiet, with nothing decoded under it yet.</summary>
    CarrierSense,

    /// <summary>A candidate waiting for its header to be judged.</summary>
    Judging,

    ReplyTurn,

    /// <summary>The station's number changed, so what was built is built again.</summary>
    NumberChanged,

    /// <summary>The cap now allows what was built less, so it is built again.</summary>
    CapTightened,

    /// <summary>The audio layer would not key it.</summary>
    Refused,

    /// <summary>Another station's identification burst announced that it goes on sending (its callsign in Morse) after the burst: nothing goes until that time has run.</summary>
    Identifying,
}

/// <summary>A note from the channel-access rules to the station's trace. A value, so that making one allocates nothing.</summary>
/// <param name="Kind">What it is about.</param>
/// <param name="Request">The request it concerns.</param>
/// <param name="Sample">The sample it concerns (see <see cref="AccessNoteKind"/>), or the clock.</param>
/// <param name="A">See <see cref="AccessNoteKind.Drawn"/>.</param>
/// <param name="B">See <see cref="AccessNoteKind.Drawn"/>.</param>
/// <param name="Cause">For a withdrawal.</param>
internal readonly record struct AccessNote(AccessNoteKind Kind, ChannelAccess.Request Request, long Sample, long A = 0, long B = 0, AccessCause Cause = AccessCause.None);

/// <summary>How the channel-access logic reads and uses the sample clock. A station supplies its own; a test supplies a bare one.</summary>
internal interface IChannelClock
{
    /// <summary>The sample clock.</summary>
    long Now { get; }

    /// <summary>Runs <paramref name="action"/> when the clock reaches <paramref name="sample"/>.</summary>
    TimerHandle ScheduleAt(long sample, Action action);

    /// <summary>Cancels a timer; false if it has run.</summary>
    bool CancelTimer(TimerHandle handle);
}

/// <summary>Which rule an ordinary request uses for its random wait. Slotted is the station's; the single delay is the design's first proposal, kept so that a test can compare the two.</summary>
internal enum AccessMode
{
    /// <summary>A whole number of the station's own time-to-notice-a-carrier, drawn from a small window.</summary>
    Slotted,

    /// <summary>One delay drawn uniformly from 0 to 0.4 s, in samples. For tests only.</summary>
    SingleDelay,
}

/// <summary>
/// The channel as the station sees it, and when it may transmit (docs/station-design.md E and F). Busy is the union of causes, each of which ends on the sample clock; waiting requests are
/// granted when the channel has been clear for their class's time. Everything is measured in samples on a clock the owner supplies; nothing here reads time, sleeps or starts a thread.
/// Not thread-safe: one thread, the audio thread's.
/// </summary>
internal sealed class ChannelAccess
{
    /// <summary>Clear for this long after a burst, in samples (50 ms): the first slot, for a lone report or an expedited datagram. The design's.</summary>
    internal const int FirstSlotClear = 2400;

    /// <summary>Clear for this long before ordinary traffic draws its slots, in samples (0.8 s). The design's starting value (its T101); the protocol sets no figure.</summary>
    internal const int OrdinaryClear = 38400;

    /// <summary>The single delay's spread, in samples (0.4 s): the design's original random delay, used by <see cref="AccessMode.SingleDelay"/> only.</summary>
    internal const int SingleDelaySpread = 19200;

    /// <summary>Busy for this long after an external indication drops, in samples (100 ms). The design's (E).</summary>
    internal const int ExternalHold = 4800;

    /// <summary>The time to notice a carrier while the host supplies an external indication, in samples (100 ms): the same figure as the hold, the design's.</summary>
    internal const int ExternalNotice = 4800;

    /// <summary>Busy for this long after the station's own transmission ends, in samples (100 ms). A starting value; how long a radio takes to hear again is #883 item 8.</summary>
    internal const int OwnTail = 4800;

    /// <summary>A candidate that stood clear of the noise and whose header will not read holds the channel for its opening and this much more, in samples (1 s). The design's (Choice 4), for such candidates only since 28 November 2026.</summary>
    internal const int UnconfirmedHold = 48000;

    /// <summary>A header of a version the station does not know holds the channel for this long, again and again while candidates keep arriving, in samples (1 s). The protocol says busy for as long as signal is heard; the design's step.</summary>
    internal const int UnknownVersionHold = 48000;

    /// <summary>The channel occupancy is reported at this interval, in samples: 10 s, a fixed interval and not a setting.</summary>
    internal const int OccupancyReportSamples = 10 * 48000;

    /// <summary>The occupancy is kept in one-second buckets, and the longest window is 600 of them.</summary>
    private const int OccupancyBucketSamples = 48000;
    private const int OccupancyBuckets = 600;

    /// <summary>
    /// The station just spoken to answers without the random wait if its next datagram to the sender is ready within this long of the burst's last sample, in samples (1 s): the same second a report's sender is
    /// given, long enough to cover applying the burst's result (up to a detector frame step, 56 ms) and the host's next turn on the audio thread. Afterwards the sender has stopped being the one just spoken to, and the
    /// random wait applies as to everyone else.
    /// </summary>
    /// <remarks>For a burst longer than <see cref="AnswerWindowBurst"/> it is longer: see <see cref="AnswerWindowFor"/>.</remarks>
    internal const int AnswerWindow = 48000;

    /// <summary>
    /// The longest burst <see cref="AnswerWindow"/> covers, in samples (2.5 s). An answer cannot be made before the burst is decoded, and the decode grows with the burst. Two handhelds on Raspberry Pi 4s answered bursts of
    /// about 2.5 s in 0.64 s in the middle case and all but one of 114 inside the turn, but took over 1.1 s for 60 of 124 bursts of 4 to 5 s, and both stations then keyed together (M0LTE.OfdmFm#214).
    /// This is a measured figure of its own: it does not follow the station's burst ceiling if that changes.
    /// </summary>
    internal const int AnswerWindowBurst = 120000;

    /// <summary>
    /// How long the station a burst was for has to answer it, in samples from the burst's last: <see cref="AnswerWindow"/>, and for a burst longer than <see cref="AnswerWindowBurst"/> the time a Raspberry Pi 4 takes to decode
    /// the rest. The burst's header gives its format and length, so its sender, the station it was for and everyone who read the header all work from the same figure.
    /// </summary>
    internal static int AnswerWindowFor(int format, long burstSamples) =>
        AnswerWindow + (int)(ReplyWait.MeasuredDecodeSeconds(format, (burstSamples - AnswerWindowBurst) / (double)BurstRenderer.SampleRate) * BurstRenderer.SampleRate);

    /// <summary>
    /// The most a host may put in front of a burst, samples (300 ms). The lead-in a station learns for a neighbour beyond the renderer's default (at most 212 ms, <see cref="Station.LeadMaxSamples"/>) counts against it:
    /// a host using the learned lead-in puts no lead of its own in front, so the notice and reply arithmetic below holds unchanged.
    /// </summary>
    internal const int MaxHostLead = 14400;

    // At most one turn per station number, including turns overheard on a shared channel.
    // End is the last sample of the burst that gave the turn, Until the last sample an answer may be ready at (the notice time follows it).
    private readonly Dictionary<int, (long End, long Until)> _replyTurns = [];
    private bool _audioNoticeReady;

    private int ReplyNotice => _externalSupplied || _audioNoticeReady ? ExternalNotice : MaxHostLead + DetectionLatency;

    /// <summary>Whether a burst the station knows of is on the air now.</summary>
    public bool BurstOnAir => _clock.Now < _holdUntil;

    public void SetAudioNoticeReady(bool ready)
    {
        if (_audioNoticeReady != ready)
        {
            ExpireReplyTurns();
            _audioNoticeReady = ready;
            Update();
        }
    }

    // A validated header identifies the speaker. Carrier or a candidate alone holds the
    // channel busy as usual but cannot give somebody else's reserved turn away.
    public void HeardHeader(int sender, long start, long end, int reserveFor, int window = AnswerWindow)
    {
        if (_replyTurns.TryGetValue(sender, out (long End, long Until) previous) && start >= previous.End)
        {
            _replyTurns.Remove(sender);
        }

        ReserveReply(reserveFor, end, window);
        HoldUntil(end);
    }

    /// <summary>Gives station <paramref name="peer"/> the turn after a burst or report for it that ended at <paramref name="end"/>: nothing else goes until it is heard, or <paramref name="window"/> and the time to notice it have passed.</summary>
    public void ReserveReply(int peer, long end, int window = AnswerWindow)
    {
        if (peer != 0)
        {
            (long previousEnd, long previousUntil) = _replyTurns.GetValueOrDefault(peer);
            _replyTurns[peer] = (Math.Max(end, previousEnd), Math.Max(end + window, previousUntil));
        }
    }

    private void ExpireReplyTurns()
    {
        long cutoff = _clock.Now - ReplyNotice;
        foreach ((int peer, (_, long until)) in _replyTurns)
        {
            if (until <= cutoff)
            {
                _replyTurns.Remove(peer);
            }
        }
    }

    private long ReplyDeadline()
    {
        if (_replyTurns.Count == 0)
        {
            return 0;
        }

        long last = 0;
        foreach ((_, long until) in _replyTurns.Values)
        {
            last = Math.Max(last, until);
        }

        return last + ReplyNotice;
    }

    /// <summary>The station does not transmit before this sample, 5 s: the threshold's start-up floor applies until then (design C).</summary>
    internal const int StartUpListen = 240000;

    /// <summary>
    /// How many slots ordinary traffic draws from while the host supplies a carrier indication (slot 100 ms): the draw is 0 to 3 slots, 0.3 s at most, as near the design's 0.4 s of spread as a whole number of slots gets.
    /// With four, two waiting stations share a slot one time in four; a station one slot behind the other has time to hear it.
    /// </summary>
    internal const int SlotsWithCarrierIndication = 4;

    /// <summary>
    /// How many slots ordinary traffic draws from with burst detection alone (slot about 0.9 s): 0 or 1 slot. Each slot costs most of a second of dead air, so two keeps the average extra wait to about 0.4 s,
    /// the design's 0.4 s of spread, and a pair sharing a slot half the time is the price. Making this follow the stations heard and the collisions seen is packet-net/pdn-soundmodem#892.
    /// </summary>
    internal const int SlotsWithDetectionOnly = 2;

    /// <summary>
    /// The longest a station can take to notice another station's transmission from burst detection alone, in samples from the first sample of the audio it started: the renderer's lead-in (silence before the
    /// first training sample), then for each opening the later of the reference plus a symbol (the correlation value and the symbol after it that settles the peak) and the opening that the header read needs,
    /// then <see cref="DetectorStepAllowance"/> for the wait for the next frame to be correlated. The slowest opening is the 1.5 kHz one: 4224 plus 21120 plus 20097, 45441 samples (0.947 s).
    /// Step 2 measured 0.24 to 0.46 s after the opening ends, which this bounds. A slot at least this long means a station one slot behind another always hears it before its own turn.
    /// </summary>
    internal static readonly int DetectionLatency = ComputeDetectionLatency();

    /// <summary>
    /// The wait for the next detector frame that the slots, the reply notice and the reply waits allow: 20097 samples (0.419 s), the step of the detector's 32768-sample frames up to 0.8.2. The detector now steps
    /// <see cref="StreamingBurstDetector.Hop"/> (56 ms), so these allowances are generous; they are kept so that channel sharing and the waits a host sets are unchanged. Shortening them is a channel-sharing change of its own
    /// and requires <c>A_learned_lead_in_never_outgrows_the_slots_detection_allowance</c> in ChannelAccessTests to still hold, because it is what keeps a third station relying on detection alone from colliding with a station using a long learned lead-in.
    /// </summary>
    internal const int DetectorStepAllowance = 20097;

    private readonly IChannelClock _clock;
    private readonly Random _random;
    private readonly Action<bool> _busyChanged;
    private readonly Action<Request> _grant;
    private readonly Action<Request> _withdraw;
    private readonly Action<AccessEvent>? _raise;
    private readonly Action _onHorizon;
    private readonly Action _onAccessTimer;
    private readonly List<Request> _waiting = [];

    private Request? _active;
    private long _nextId = 1;
    private long _nextSequence;
    private bool _updating;
    private bool _again;
    private bool _busy;
    private bool _pending;
    private bool _undecided;
    private bool _onlyJudging;

    // The channel is busy, and has been for the whole of this spell only because candidates were being judged: the draws of the waiting requests stand until one of them turns out to be something.
    private bool _drawsStand;
    private bool _externalSet;
    private bool _externalSupplied;
    private bool _carrierSense;
    private long _holdUntil;
    private long _externalUntil;
    private long _carrierSenseUntil;
    private long _ownUntil;
    private long _tailUntil;
    private long _unreadableUntil;
    private long _straightOnFrom = -1;
    private TimerHandle _horizonTimer;
    private long _horizonAt = -1;
    private TimerHandle _accessTimer;
    private long _accessAt = -1;

    // Occupancy: one-second buckets over the last ten minutes, split three ways. The category is the cause that holds the channel now (0 none or only a candidate being judged, 1 own, 2 another station's read burst, 3 unreadable).
    private readonly int[] _occupancyOwn = new int[OccupancyBuckets];
    private readonly int[] _occupancyOthers = new int[OccupancyBuckets];
    private readonly int[] _occupancyUnreadable = new int[OccupancyBuckets];
    private readonly int[] _occupancyEpoch = new int[OccupancyBuckets];
    private long _occupancyAt;
    private int _occupancyCategory;
    private long _judgingFrom = -1;

    /// <summary>One transmission waiting, granted or on air.</summary>
    internal sealed class Request
    {
        /// <summary>The id the caller was given.</summary>
        public long Id;

        /// <summary>The wait it needs.</summary>
        public TransmitClass Class;

        /// <summary>What to play.</summary>
        public ReadOnlyMemory<float> Samples;

        /// <summary>Arrival order, for first in first out within a class.</summary>
        public long Sequence;

        /// <summary>The clock when it last joined the queue (queued, or queued again after a withdrawal), for the trace.</summary>
        public long QueuedAt;

        /// <summary>
        /// The clock when it became ready to go: when it was queued. The ordinary wait is counted from the later of this and the time the channel was last busy, so that a station always waits its
        /// drawn number of slots after deciding to send, even on a channel that has been idle (packet-net/pdn-soundmodem#899).
        /// </summary>
        public long ReadyAt;

        /// <summary>The draw for this request, or -1 before one is made: slots in <see cref="AccessMode.Slotted"/>, samples in <see cref="AccessMode.SingleDelay"/>.</summary>
        public int Draw = -1;

        /// <summary>Where it stands.</summary>
        public RequestState State;

        /// <summary>The audio layer's id for the latest hand-over (the owner keeps it).</summary>
        public long HandshakeId;

        /// <summary>For a burst the host did not ask for (a lone report, an identification): what to tell the host when it starts. Null for the host's own datagrams.</summary>
        public ModemSentEvent? Modem;

        /// <summary>True: the request goes ahead of every other waiting request, whatever its class (the station's own identification).</summary>
        public bool First;
    }

    /// <summary>Where a request stands.</summary>
    internal enum RequestState
    {
        /// <summary>Waiting for its turn.</summary>
        Waiting,

        /// <summary>Handed to the audio layer, not keyed.</summary>
        Granted,

        /// <summary>On air.</summary>
        Started,

        /// <summary>Over.</summary>
        Done,
    }

    /// <summary>Makes the logic.</summary>
    /// <param name="clock">The sample clock and its timers.</param>
    /// <param name="random">The seeded source the draws come from.</param>
    /// <param name="busyChanged">Called on each change of the union, never twice running with the same value.</param>
    /// <param name="grant">Called to hand a request to the audio layer; sets its handshake id.</param>
    /// <param name="withdraw">Called to take a granted request back before it is keyed.</param>
    /// <param name="raise">Called for each change of a request.</param>
    public ChannelAccess(IChannelClock clock, Random random, Action<bool> busyChanged, Action<Request> grant, Action<Request> withdraw, Action<AccessEvent>? raise = null)
    {
        _clock = clock;
        _random = random;
        _busyChanged = busyChanged;
        _grant = grant;
        _withdraw = withdraw;
        _raise = raise;
        _onHorizon = () =>
        {
            _horizonAt = -1;
            Update();
        };
        _onAccessTimer = () =>
        {
            _accessAt = -1;
            Update();
        };
        Array.Fill(_occupancyEpoch, -1);
    }

    /// <summary>
    /// Called when a request is about to be granted, before the grant is handed over, so that what it carries can be decided once the channel is free (the design's Choice 6). Sets <see cref="Request.Samples"/>.
    /// If it returns false there is nothing to send after all: the request is finished and not handed over. Null: requests carry their samples from <see cref="Enqueue(ReadOnlyMemory{float}, TransmitClass, ModemSentEvent?)"/>.
    /// </summary>
    public Func<Request, bool>? Prepare { get; set; }

    /// <summary>
    /// Called when the head of the queue may go, before it is handed over. If it returns true the owner has put something ahead of it (queued a request with <see cref="Request.First"/> set), and the head is left waiting: the rules run again,
    /// and the new request goes first. Null: nothing is put ahead.
    /// </summary>
    public Func<Request, bool>? Gate { get; set; }

    /// <summary>
    /// Asked for each waiting request when the queue is put in order: true for a request that goes ahead even of one marked <see cref="Request.First"/> (a lone report, which the station it is for is waiting for, never waits behind the
    /// station's own identification). It may change while a request waits, so the order is worked out again at each step. Null: none.
    /// </summary>
    public Func<Request, bool>? Urgent { get; set; }

    /// <summary>
    /// Asked for the head of the queue when its time is worked out: the earliest sample it may be granted at, whatever the rules say (0 or a sample already past: no limit). The owner uses it to hold a reply for the host to
    /// finish handing over what it wants to send. It may change while a request waits; the owner calls <see cref="Update"/> when it does. Null: no limit.
    /// </summary>
    public Func<Request, long>? NotBefore { get; set; }

    /// <summary>Told of what the rules decide, for the station's trace. Null: nothing is told. Called with a value and nothing built; the listener decides whether anyone wants it.</summary>
    public Action<AccessNote>? Note { get; set; }

    /// <summary>The rule for the random wait. Tests set it; the station uses <see cref="AccessMode.Slotted"/>.</summary>
    public AccessMode Mode { get; set; } = AccessMode.Slotted;

    /// <summary>
    /// For a test that needs the draw fixed, so that two bursts start at times the test chose: the value used in place of the seeded draw. Null (the default): the seeded draw.
    /// </summary>
    public int? DrawOverride { get; set; }

    /// <summary>The union of the causes, as of the last update.</summary>
    public bool Busy => _busy;


    /// <summary>True once the host has called for an external indication at all.</summary>
    public bool ExternalSupplied => _externalSupplied;

    /// <summary>Requests waiting for their turn.</summary>
    public int WaitingCount => _waiting.Count;

    /// <summary>The draw for the request at the head of the queue, or -1 before one is made: slots in <see cref="AccessMode.Slotted"/>, samples in <see cref="AccessMode.SingleDelay"/>.</summary>
    public int Draw => _waiting.Count > 0 && _waiting[0].Class == TransmitClass.Ordinary ? _waiting[0].Draw : -1;

    /// <summary>The request on air or handed to the audio layer, if any.</summary>
    public Request? Active => _active;

    /// <summary>
    /// The station's own time to notice a carrier: short while the host supplies an external indication, otherwise the detection latency of the slowest opening. One slot of the random wait.
    /// </summary>
    public int NoticeSamples => _externalSupplied ? ExternalNotice : DetectionLatency;

    /// <summary>
    /// How many slots the draw is made from now. The seam for packet-net/pdn-soundmodem#892: the window will follow the stations heard sending and the collisions seen; until then it is fixed.
    /// </summary>
    public int SlotWindow() => _externalSupplied ? SlotsWithCarrierIndication : SlotsWithDetectionOnly;

    /// <summary>The sample at which the channel last turned clear (0 before it first has).</summary>
    public long ClearedAt { get; private set; }

    /// <summary>The sample the channel was last busy until: when the clear time of the waits is counted from (the start-up listen counted in).</summary>
    public long ClearSince => Math.Max(Math.Max(Math.Max(_holdUntil, _tailUntil), _externalUntil), Math.Max(Math.Max(_ownUntil, _carrierSenseUntil), StartUpListen));

    /// <summary>Queues a transmission and returns it. It may be granted before this returns.</summary>
    public Request Enqueue(ReadOnlyMemory<float> samples, TransmitClass cls, ModemSentEvent? modem = null)
    {
        var request = new Request { Id = _nextId++, Class = cls, Samples = samples, Sequence = _nextSequence++, State = RequestState.Waiting, Modem = modem, ReadyAt = _clock.Now };
        Insert(request);
        Note?.Invoke(new AccessNote(AccessNoteKind.Requested, request, _clock.Now));
        Update();
        return request;
    }

    /// <summary>
    /// Queues a request the owner keeps and reuses (its samples come from <see cref="Prepare"/>), in <paramref name="cls"/>. The request must be new or <see cref="RequestState.Done"/>. It may be granted before this returns.
    /// </summary>
    public Request Enqueue(Request request, TransmitClass cls, bool first = false)
    {
        request.Id = _nextId++;
        request.Class = cls;
        request.First = first;
        request.Samples = default;
        request.Sequence = _nextSequence++;
        request.State = RequestState.Waiting;
        request.Modem = null;
        request.ReadyAt = _clock.Now;
        request.Draw = -1;
        Insert(request);
        Note?.Invoke(new AccessNote(AccessNoteKind.Requested, request, _clock.Now));
        Update();
        return request;
    }

    /// <summary>Moves a waiting request to <paramref name="cls"/>, keeping its place in arrival order within the class. Does not run the rules: the caller follows it with <see cref="Update"/>, or is inside it.</summary>
    public void Reclassify(Request request, TransmitClass cls)
    {
        if (request.State != RequestState.Waiting || request.Class == cls)
        {
            return;
        }

        _waiting.Remove(request);
        request.Class = cls;
        Insert(request);
    }

    /// <summary>Takes a waiting request out of the queue and finishes it, then runs the rules. Nothing happens for a request that is granted, on air or done.</summary>
    public void Remove(Request request)
    {
        if (request.State != RequestState.Waiting)
        {
            return;
        }

        _waiting.Remove(request);
        request.State = RequestState.Done;
        Update();
    }

    /// <summary>A burst or hold the channel is busy for until <paramref name="until"/> (exclusive): clear from that sample. A past sample counts only for when the channel was last busy.</summary>
    public void HoldUntil(long until)
    {
        CandidateCameToSomething();
        _holdUntil = Math.Max(_holdUntil, until);
        Update();
    }

    /// <summary>
    /// Another station's identification burst said it goes on sending until <paramref name="until"/> (exclusive): busy until then, for everything including reports, and shown as its own cause. A past sample counts only for when the channel was last busy.
    /// </summary>
    public void HoldForTail(long until)
    {
        CandidateCameToSomething();
        _tailUntil = Math.Max(_tailUntil, until);
        Update();
    }

    /// <summary>
    /// True if the channel was busy, in its latest busy spell, only because candidates were waiting to be judged, and none of them turned out to be a burst (no hold was taken in the spell). Read as the channel turns clear: for the trace.
    /// </summary>
    public bool SpellWasJudgingAlone => _onlyJudging;

    /// <summary>
    /// Something is on the air after all: a spell that was only candidates being judged is a busy spell like any other from here, and the waiting requests draw afresh when it ends. Called for a hold whose end is already past too:
    /// a short burst can be over by the time it is read.
    /// </summary>
    private void CandidateCameToSomething()
    {
        _onlyJudging = false;
        if (_drawsStand)
        {
            _drawsStand = false;
            DropDraws();
        }
    }

    private void DropDraws()
    {
        foreach (Request waiting in _waiting)
        {
            waiting.Draw = -1;
        }
    }

    /// <summary>
    /// Whether a candidate is waiting for its header to be judged: nothing is sent while it is, unless the host supplies a carrier indication. With an indication the radio is the authority on whether anything is on the air, and a candidate
    /// with no carrier reported holds nothing (it is still read, and a header that reads holds the channel for its burst as ever). A real burst raises the indication within its notice time, well before the detector finds it.
    /// <para>Judging only holds transmission back. A candidate that comes to nothing leaves every waiting request's draw, the time the waits are counted from and a turn this station was given as they were, and a request whose time came
    /// while it was judged goes at once. Noise raises a few candidates a minute on any receiver, and a fresh draw for each would let a station that has waited its slots lose them to nothing, and stations that hear each other weakly
    /// meet more often. One that is a burst, or stood clear of the noise and could not be read, makes the spell a busy one like any other.</para>
    /// </summary>
    public void SetPending(bool pending)
    {
        if (_pending == pending)
        {
            return;
        }

        _pending = pending;
        Update();
    }

    /// <summary>Whether a burst known to be another station's identification is waiting for its result (whether a tail follows): busy while it is, whatever the carrier indication says.</summary>
    public void SetUndecided(bool undecided)
    {
        if (_undecided == undecided)
        {
            return;
        }

        _undecided = undecided;
        Update();
    }

    /// <summary>A candidate waiting to be judged holds the channel: there is one, and no carrier indication is supplied.</summary>
    private bool Judging => _pending && !_externalSupplied;

    /// <summary>
    /// The host's carrier indication changed. Busy while set and for <see cref="ExternalHold"/> after; the first call with a value, either way, says the host supplies one.
    /// Null says there is none (any more): the station forgets it had one, the channel is not held busy by it from now, and the slot goes back to the detection latency until a value arrives again.
    /// The channel counts as having been busy by the indication up to this moment, so that a wait counted from it is not cut short.
    /// </summary>
    public void SetExternal(bool? busy)
    {
        if (_externalSupplied != busy.HasValue)
        {
            ExpireReplyTurns();
        }

        if (busy is null)
        {
            _externalUntil = _externalSet ? _clock.Now : Math.Min(_externalUntil, _clock.Now);
            _externalSet = false;
            _externalSupplied = false;
            Update();
            return;
        }

        _externalSupplied = true;
        if (busy.Value)
        {
            _externalSet = true;
        }
        else if (_externalSet)
        {
            _externalSet = false;
            _externalUntil = Math.Max(_externalUntil, _clock.Now + ExternalHold);
        }

        // The radio is the authority from the first value it gives: a quieting the station heard in the audio no longer holds the channel.
        if (_carrierSense)
        {
            _carrierSense = false;
            _carrierSenseUntil = Math.Max(_carrierSenseUntil, _clock.Now);
        }

        Update();
    }

    /// <summary>
    /// The station heard a carrier in its receiver's own audio, by the hiss going quiet, or the quieting has ended: busy from the sample of the edge while it lasts. The station's measurement decides when that is
    /// (it is the one that bounds a quieting that never ends); this only joins the cause to the union. The station calls it with false when the host supplies a carrier indication, which is then the authority.
    /// The sample the quieting ended is when the waits are counted from, as for the host's indication.
    /// </summary>
    public void SetCarrierSense(bool present)
    {
        if (_carrierSense == present)
        {
            return;
        }

        _carrierSense = present;
        if (!present)
        {
            _carrierSenseUntil = Math.Max(_carrierSenseUntil, _clock.Now);
        }

        Update();
    }

    /// <summary>
    /// A signal that was heard and could not be read holds the channel until <paramref name="sample"/>: the same hold as a burst, but its time belongs to the unreadable share.
    /// </summary>
    public void HoldUnreadableUntil(long sample)
    {
        _unreadableUntil = Math.Max(_unreadableUntil, sample);
        HoldUntil(sample);
    }

    /// <summary>
    /// After a burst addressed to this station, or a report for it: its answer's ordinary traffic goes without the 0.8 s wait and the random draw, a first-slot time after the channel was clear. It holds for this clear
    /// period only: anything that turns the channel busy again moves <see cref="ClearSince"/> past the point recorded here and the ordinary wait applies once more.
    /// </summary>
    public void GoStraightOn()
    {
        _straightOnFrom = ClearSince;
        Update();
    }

    /// <summary>
    /// True while the channel is still clear since this station was given the first slot: a request granted now goes without the random draw, in the turn it already owns. A trial is sent only then, so it cannot land on another station's burst.
    /// </summary>
    internal bool StraightOn => _straightOnFrom >= 0 && ClearSince == _straightOnFrom;

    /// <summary>
    /// Takes back a request handed to the audio layer and not keyed, whatever the channel is doing, and queues it again: what it carries is stale (<paramref name="cause"/>: the station's number changed, or its cap tightened). The rules then run, and may hand it over again at once.
    /// Nothing happens for a request that is not granted.
    /// </summary>
    public void TakeBack(Request request, AccessCause cause = AccessCause.NumberChanged)
    {
        if (request.State != RequestState.Granted || !ReferenceEquals(_active, request))
        {
            return;
        }

        _active = null;
        request.State = RequestState.Waiting;
        Insert(request);
        _withdraw(request);
        _raise?.Invoke(new AccessEvent(request.Id, AccessStage.Withdrawn, _clock.Now));
        Note?.Invoke(new AccessNote(AccessNoteKind.Withdrawn, request, _clock.Now, Cause: cause));
        Update();
    }

    /// <summary>
    /// The audio layer says it will not play <paramref name="request"/>, which it was handed and has not keyed: it goes back to waiting, as after a withdrawal (its samples are kept), and the channel counts as having been busy up to now,
    /// so that it is handed over again only after the clear time of its class and slots. Nothing happens for a request that is not granted.
    /// </summary>
    public void Refused(Request request)
    {
        if (request.State != RequestState.Granted || !ReferenceEquals(_active, request))
        {
            return;
        }

        _holdUntil = Math.Max(_holdUntil, _clock.Now);
        _active = null;
        request.State = RequestState.Waiting;
        request.Draw = -1;
        Insert(request);
        _raise?.Invoke(new AccessEvent(request.Id, AccessStage.Withdrawn, _clock.Now));
        Note?.Invoke(new AccessNote(AccessNoteKind.Withdrawn, request, _clock.Now, Cause: AccessCause.Refused));
        Update();
    }

    /// <summary>The audio layer keyed <paramref name="request"/>. <paramref name="late"/>: it had been withdrawn and started anyway (the tolerated race).</summary>
    public void Started(Request request, long sample, bool late)
    {
        if (late)
        {
            // It is on air whatever the station thought: it leaves the queue, and a newer hand-over of it is the owner's to take back.
            _waiting.Remove(request);
            _active = request;
        }

        request.State = RequestState.Started;
        _raise?.Invoke(new AccessEvent(request.Id, AccessStage.Started, sample));
        Update();
    }

    /// <summary>The audio layer finished <paramref name="request"/> at <paramref name="sample"/>: busy for the tail after.</summary>
    public void Ended(Request request, long sample)
    {
        if (ReferenceEquals(_active, request))
        {
            _active = null;
        }

        request.State = RequestState.Done;
        _ownUntil = Math.Max(_ownUntil, sample + OwnTail);
        _raise?.Invoke(new AccessEvent(request.Id, AccessStage.Ended, sample));
        Update();
    }

    /// <summary>Works out the union, withdraws what must be, schedules the next change and grants what may go. Runs on every event and every timer; changes nothing when nothing changed.</summary>
    public void Update()
    {
        if (_updating)
        {
            _again = true;
            return;
        }

        _updating = true;
        try
        {
            do
            {
                _again = false;
                Step();
            }
            while (_again);
        }
        finally
        {
            _updating = false;
        }
    }

    private void Step()
    {
        long now = _clock.Now;
        AccumulateOccupancy(now);
        bool heard = _undecided || _externalSet || _carrierSense || now < _holdUntil || now < _tailUntil || now < _externalUntil;
        bool foreign = Judging || heard;

        // Never transmit while busy: what is handed over and not keyed goes back if another station's signal, or the rule for ordinary traffic, says so.
        if (_active is { State: RequestState.Granted } granted && (foreign || now < ReplyDeadline()))
        {
            _active = null;
            granted.State = RequestState.Waiting;
            if (heard || now < ReplyDeadline())
            {
                granted.Draw = -1;
            }

            Insert(granted);
            _withdraw(granted);
            _raise?.Invoke(new AccessEvent(granted.Id, AccessStage.Withdrawn, now));
            AccessCause cause = foreign ? CauseNow() : AccessCause.ReplyTurn;
            Note?.Invoke(new AccessNote(AccessNoteKind.Withdrawn, granted, now, Cause: cause));
        }

        bool busy = foreign || _active is not null || now < _ownUntil;
        bool judgingAlone = Judging && !heard && _active is null && now >= _ownUntil;
        if (busy && !_busy)
        {
            _onlyJudging = judgingAlone;
        }
        else if (busy && !judgingAlone)
        {
            _onlyJudging = false;
        }

        if (busy != _busy)
        {
            _busy = busy;
            if (!busy)
            {
                ClearedAt = now;
            }

            // The draw is made afresh after the channel was last busy: each waiting request drops its draw, and makes a new one when the channel is clear. A spell in which candidates are only being judged
            // is not that, until one of them turns out to be something.
            _drawsStand = judgingAlone;
            if (busy && !judgingAlone)
            {
                DropDraws();
            }

            _busyChanged(busy);
        }
        else if (_drawsStand && !judgingAlone)
        {
            _drawsStand = false;
            DropDraws();
        }

        // The next sample at which a time-based cause lets go.
        long horizon = Math.Max(Math.Max(Math.Max(_holdUntil, _tailUntil), _externalUntil), _ownUntil);
        if (horizon > now)
        {
            if (_horizonAt != horizon)
            {
                if (_horizonAt >= 0)
                {
                    _clock.CancelTimer(_horizonTimer);
                }

                _horizonTimer = _clock.ScheduleAt(horizon, _onHorizon);
                _horizonAt = horizon;
            }
        }
        else if (_horizonAt >= 0)
        {
            _clock.CancelTimer(_horizonTimer);
            _horizonAt = -1;
        }

        Resort();
        if (!busy && _active is null && _waiting.Count > 0)
        {
            Request head = _waiting[0];
            long target = TargetFor(head);
            if (target <= now)
            {
                if (Gate is not null && Gate(head))
                {
                    _again = true;
                    UpdateOccupancy(now);
                    return;
                }

                Grant(head, now);
                _again = true;
                UpdateOccupancy(now);
                return;
            }

            if (_accessAt != target)
            {
                if (_accessAt >= 0)
                {
                    _clock.CancelTimer(_accessTimer);
                }

                _accessTimer = _clock.ScheduleAt(target, _onAccessTimer);
                _accessAt = target;
                Note?.Invoke(new AccessNote(AccessNoteKind.Scheduled, head, target));
            }
        }
        else if (_accessAt >= 0)
        {
            _clock.CancelTimer(_accessTimer);
            _accessAt = -1;
        }

        UpdateOccupancy(now);
    }

    /// <summary>
    /// The channel occupancy over the last minute and ten minutes, at <paramref name="now"/>: the share busy and its split into this station's own transmissions, other stations' bursts that were found and
    /// read, and the rest. A candidate that is still being judged and comes to nothing counts as none of them; if it becomes a burst, the time from its first sample is credited to the read share.
    /// </summary>
    internal ChannelOccupancySnapshot OccupancyAt(long now)
    {
        AccumulateOccupancy(now);
        return new ChannelOccupancySnapshot(now / 48000.0, Window(now, 60 * 48000), Window(now, 600 * 48000));
    }

    private ChannelOccupancyShare Window(long now, int length)
    {
        long start = Math.Max(0, now - length);
        long span = now - start;
        if (span <= 0)
        {
            return new ChannelOccupancyShare(0, 0, 0, 0);
        }

        long own = 0;
        long others = 0;
        long unreadable = 0;
        long firstBucket = start / OccupancyBucketSamples;
        long lastBucket = (now - 1) / OccupancyBucketSamples;
        for (long bucket = firstBucket; bucket <= lastBucket; bucket++)
        {
            int slot = (int)(bucket % OccupancyBuckets);
            if (_occupancyEpoch[slot] != (int)(bucket / OccupancyBuckets))
            {
                continue;
            }

            long bucketStart = bucket * OccupancyBucketSamples;
            long from = Math.Max(start, bucketStart);
            long to = Math.Min(now, bucketStart + OccupancyBucketSamples);
            if (to <= from)
            {
                continue;
            }

            if (from == bucketStart && to == bucketStart + OccupancyBucketSamples)
            {
                own += _occupancyOwn[slot];
                others += _occupancyOthers[slot];
                unreadable += _occupancyUnreadable[slot];
            }
            else
            {
                double part = (to - from) / (double)OccupancyBucketSamples;
                own += (long)Math.Round(_occupancyOwn[slot] * part);
                others += (long)Math.Round(_occupancyOthers[slot] * part);
                unreadable += (long)Math.Round(_occupancyUnreadable[slot] * part);
            }
        }

        double shares = span;
        return new ChannelOccupancyShare((own + others + unreadable) / shares, own / shares, others / shares, unreadable / shares);
    }

    private void AccumulateOccupancy(long now)
    {
        if (now <= _occupancyAt)
        {
            return;
        }

        long at = _occupancyAt;
        while (at < now)
        {
            long bucket = at / OccupancyBucketSamples;
            long to = Math.Min(now, (bucket + 1) * OccupancyBucketSamples);
            AddSamples(_occupancyCategory, at, to);
            at = to;
        }

        _occupancyAt = now;
    }

    private void AddSamples(int category, long from, long to)
    {
        while (from < to)
        {
            long bucket = from / OccupancyBucketSamples;
            long bucketEnd = (bucket + 1) * OccupancyBucketSamples;
            long partEnd = Math.Min(to, bucketEnd);
            int slot = (int)(bucket % OccupancyBuckets);
            int epoch = (int)(bucket / OccupancyBuckets);
            if (_occupancyEpoch[slot] != epoch)
            {
                _occupancyOwn[slot] = 0;
                _occupancyOthers[slot] = 0;
                _occupancyUnreadable[slot] = 0;
                _occupancyEpoch[slot] = epoch;
            }

            int count = (int)(partEnd - from);
            switch (category)
            {
                case 1:
                    _occupancyOwn[slot] += count;
                    break;
                case 2:
                    _occupancyOthers[slot] += count;
                    break;
                case 3:
                    _occupancyUnreadable[slot] += count;
                    break;
            }

            from = partEnd;
        }
    }

    private void UpdateOccupancy(long now)
    {
        bool judging = Judging && _busy;
        int next = ClassifyOccupancy(now);
        if (_judgingFrom >= 0 && next is 2 or 3)
        {
            // The candidate became a burst, or an unreadable one: the time it was being judged is part of that cause, not nothing.
            AddSamples(next, _judgingFrom, now);
            _judgingFrom = -1;
        }

        if (judging)
        {
            if (next != 0)
            {
                _judgingFrom = -1;
            }
            else if (_judgingFrom < 0)
            {
                _judgingFrom = now;
            }
        }
        else
        {
            _judgingFrom = -1;
        }

        _occupancyCategory = next;
    }

    private int ClassifyOccupancy(long now)
    {
        if (_active is { State: RequestState.Started } || now < _ownUntil)
        {
            return 1;
        }

        if (_externalSet || now < _externalUntil || _carrierSense)
        {
            return 3;
        }

        if (now < _tailUntil)
        {
            return 2;
        }

        if (now < _holdUntil)
        {
            return now < _unreadableUntil ? 3 : 2;
        }

        if (_undecided)
        {
            return 2;
        }

        return 0;
    }

    /// <summary>The most telling reason the channel is busy now, or <see cref="AccessCause.None"/>: for the station's trace.</summary>
    public AccessCause CauseNow()
    {
        long now = _clock.Now;
        if (_active is not null || now < _ownUntil)
        {
            return AccessCause.OwnTransmission;
        }

        if (_externalSet || now < _externalUntil)
        {
            return AccessCause.Carrier;
        }

        if (_carrierSense)
        {
            return AccessCause.CarrierSense;
        }

        if (now < _tailUntil)
        {
            return AccessCause.Identifying;
        }

        if (now < _holdUntil)
        {
            return AccessCause.HeardBurst;
        }

        return Judging || _undecided ? AccessCause.Judging : AccessCause.None;
    }

    /// <summary>The sample at which the head of the queue may go, if the channel stays clear.</summary>
    private long TargetFor(Request request)
    {
        long target = RulesTargetFor(request);
        return NotBefore is null ? target : Math.Max(target, NotBefore(request));
    }

    private long RulesTargetFor(Request request)
    {
        long clear = ClearSince;
        long turnEnd = ReplyDeadline();
        if (request.Class != TransmitClass.Ordinary)
        {
            return Math.Max(clear + FirstSlotClear, turnEnd);
        }

        long release = turnEnd;
        if (_clock.Now < release)
        {
            // A draw made before another station got the turn cannot be spent during it.
            request.Draw = -1;
            return release;
        }

        if (_straightOnFrom >= 0 && clear == _straightOnFrom && release <= clear)
        {
            return clear + FirstSlotClear;
        }

        // The wait is counted from the later of the channel being clear and the request becoming ready: a station always waits its drawn slots after deciding to send, not from when the channel
        // was last busy, so an idle channel no longer means an ordinary datagram keys at once (packet-net/pdn-soundmodem#899).
        long from = Math.Max(clear, request.ReadyAt);
        long wait;
        if (Mode == AccessMode.Slotted)
        {
            if (request.Draw < 0)
            {
                int slots = SlotWindow();
                request.Draw = DrawOverride ?? _random.Next(slots);
                Note?.Invoke(new AccessNote(AccessNoteKind.Drawn, request, _clock.Now, request.Draw, slots));
            }

            wait = (long)request.Draw * NoticeSamples;
        }
        else
        {
            if (request.Draw < 0)
            {
                request.Draw = _random.Next(SingleDelaySpread + 1);
                Note?.Invoke(new AccessNote(AccessNoteKind.Drawn, request, _clock.Now, request.Draw, -1));
            }

            wait = request.Draw;
        }

        // Credit clear time already spent waiting, but count every drawn slot after release.
        return Math.Max(from + OrdinaryClear, release) + wait;
    }

    private void Grant(Request request, long now)
    {
        _waiting.Remove(request);
        request.State = RequestState.Granted;
        _active = request;
        if (Prepare is not null && !Prepare(request))
        {
            _active = null;
            request.State = RequestState.Done;
            return;
        }

        _grant(request);
        _raise?.Invoke(new AccessEvent(request.Id, AccessStage.Granted, now));
        Note?.Invoke(new AccessNote(AccessNoteKind.Granted, request, now));
    }

    private void Insert(Request request)
    {
        request.QueuedAt = _clock.Now;
        int at = _waiting.Count;
        while (at > 0 && Before(request, _waiting[at - 1]))
        {
            at--;
        }

        _waiting.Insert(at, request);
    }

    /// <summary>The order of the queue: a request <see cref="Urgent"/> first, then one marked first, then the rest; within each, the more urgent class, then the earlier arrival.</summary>
    private int Rank(Request r) => Urgent is not null && Urgent(r) ? 0 : r.First ? 1 : 2;

    /// <summary>True if <paramref name="a"/> goes ahead of <paramref name="b"/>.</summary>
    private bool Before(Request a, Request b)
    {
        int ra = Rank(a);
        int rb = Rank(b);
        if (ra != rb)
        {
            return ra < rb;
        }

        return a.Class < b.Class || (a.Class == b.Class && a.Sequence < b.Sequence);
    }

    /// <summary>Puts the waiting requests in order again (a stable insertion sort of a handful): what makes a request urgent can change while it waits.</summary>
    private void Resort()
    {
        for (int i = 1; i < _waiting.Count; i++)
        {
            Request x = _waiting[i];
            int j = i - 1;
            while (j >= 0 && Before(x, _waiting[j]))
            {
                _waiting[j + 1] = _waiting[j];
                j--;
            }

            _waiting[j + 1] = x;
        }
    }

    private static int ComputeDetectionLatency()
    {
        int worst = 0;
        foreach (FormatOpening opening in Enum.GetValues<FormatOpening>())
        {
            int reference = (HeaderReader.TrainingSymbolCount(opening) + 1) * BurstRenderer.SymbolSamples;
            worst = Math.Max(worst, Math.Max(reference, HeaderReader.OpeningSamples(opening)));
        }

        // The default lead-in. A lead-in learned for a slow key-up is longer only by the time that radio's carrier takes to come up and a margin: its opening could not be read sooner with any lead-in, so the slot is
        // not widened for it, as it is not for a host's lead (MaxHostLead). The slack between StreamingBurstDetector.Hop and DetectorStepAllowance covers the longest learned lead-in over the default; shortening the
        // allowance requires A_learned_lead_in_never_outgrows_the_slots_detection_allowance to still hold, because it is what keeps a third station relying on detection alone from colliding with a station using a long learned lead-in.
        // With a carrier indication, or the audio's own notice, the lead-in is carrier and is noticed at once.
        return BurstRenderer.DefaultLeadSamples + worst + DetectorStepAllowance;
    }
}
