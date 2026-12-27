namespace M0LTE.OfdmFm;

// Step 5 of docs/station-design.md: the host's side of the interface (Send, Cancel, Snapshot) and the bursts that carry what it sends.
//
// The shape: datagrams wait in one queue per link address they are for (two first-in-first-out lists in it, expedited and ordinary). While anything is queued the station keeps one transmit request with the channel-access rules,
// of the class its most urgent datagram needs. The request carries no audio until the rules grant it: at that moment (the channel is free) the station picks a destination, asks the adaptation rules
// what format to use (Choose), takes datagrams for it, writes the prelude and the From item, packs, renders and hands the samples over. An address the station has not located goes in a burst to everyone with a For item. A burst is built once: if the channel turns busy and the request is withdrawn, the burst keeps
// what it was built with and is handed over again unchanged (see "Withdrawal" in docs/station-design.md, "Step 5 as built").

public sealed partial class Station
{
    /// <summary>
    /// How much airtime a destination's queue may hold, in seconds at the format in use: 30 s. At least the longest burst (11.5 s) twice over, so that the channel is not left idle waiting for the host between bursts at the bottom
    /// of the ladder, and no more than a link layer's retry timer could be expected to wait at that rate. A starting value, fixed. The queue is full when a datagram accepted takes it to this; a datagram that fits one burst is
    /// always accepted into an empty queue.
    /// </summary>
    internal const double QueueLimitSeconds = 30.0;

    /// <summary>A full queue is writable again once its airtime is below this fraction of <see cref="QueueLimitSeconds"/>, so that it does not flap with every burst: half.</summary>
    internal const double QueueResumeFraction = 0.5;

    /// <summary>A burst of several datagrams is filled to this much airtime, lead-in and opening included, in samples (2.5 s): the prototype's. One datagram that needs longer still goes whole.</summary>
    internal const int BurstCeilingSamples = 120000;

    /// <summary>The fixed part of the answer wait, in samples (3 s): the design's Choice 2.</summary>
    internal const int AnswerWaitBaseSamples = 3 * SampleRate;

    /// <summary>
    /// After a burst that asked for a report, nothing heard from the station within this many samples of the burst's end means no answer: 3 s plus twice the burst's airtime (its opening and payload, not its lead-in).
    /// The far station cannot answer, or report a failure, before it has finished receiving, and a Raspberry Pi 4 takes up to about 1.55 times a dense burst's airtime to do that (3.7 s for a 2.4 s burst), so a fixed 3 s would count
    /// a silence against a station still decoding. A starting value, to be replaced when stations can tell each other how fast they decode (packet-net/pdn-soundmodem#883).
    /// </summary>
    internal static int AnswerWaitSamples(int audioSamples) => AnswerWaitBaseSamples + (2 * Math.Max(0, audioSamples - BurstRenderer.DefaultLeadSamples));

    /// <summary>The first query's wait, in samples (2 s): the design's "a query is repeated after 2, 4, 8 seconds and so on".</summary>
    internal const int QueryWaitBaseSamples = 2 * SampleRate;

    /// <summary>The longest a query waits before asking again, in samples (60 s): the design's "up to a minute".</summary>
    internal const int QueryWaitCeilingSamples = 60 * SampleRate;

    /// <summary>How soon a query's wait is looked at again when it ran out while a data burst from the station to this one was still being decoded, in samples (0.1 s).</summary>
    private const int QueryRecheckSamples = SampleRate / 10;

    /// <summary>The most a query's retry is spread beyond its doubling, in samples (1 s): two stations that fall silent together would otherwise ask again in step, and every query would collide.</summary>
    internal const int QuerySpreadSamples = SampleRate;

    /// <summary>
    /// The spread added to a query's retry, in samples, up to <see cref="QuerySpreadSamples"/>: a hash of this station, the destination and the attempt, so that two stations that fall silent together do not keep asking in step.
    /// It is not drawn from the station's random source, so a run that never has a query collision keeps exactly the timing it had.
    /// </summary>
    private int QuerySpread(int dest, int attempt)
    {
        uint x = unchecked(((uint)_number * 0x9E3779B1u) ^ ((uint)dest * 0x85EBCA6Bu) ^ ((uint)attempt * 0xC2B2AE35u));
        x ^= x >> 16;
        x *= 0x7FEB352D;
        x ^= x >> 15;
        x *= 0x846CA68B;
        x ^= x >> 16;
        return (int)(x % (uint)(QuerySpreadSamples + 1));
    }

    /// <summary>
    /// How long a query waits for an answer before asking again, in samples: 2 s, doubling each time, capped at <see cref="QueryWaitCeilingSamples"/>. <paramref name="attempt"/> is 1 for the first query.
    /// The wait used adds a spread of up to <see cref="QuerySpreadSamples"/> from <see cref="QuerySpread"/>; the doubling is the nominal figure.
    /// The first wait is longer than a header's round trip and shorter than the 30 s a datagram may wait in the queue, so a live path is found again before its traffic expires.
    /// </summary>
    internal static int QueryWaitSamples(int attempt)
    {
        long wait = QueryWaitBaseSamples;
        for (int i = 1; i < attempt && wait < QueryWaitCeilingSamples; i++)
        {
            wait *= 2;
        }

        return (int)Math.Min(wait, QueryWaitCeilingSamples);
    }

    /// <summary>The capability word this station advertises: revision 0 of the format list in the top four bits, and the "measures soundings" flag. Sent in the prelude whenever "report wanted" is, and in every identification burst.</summary>
    internal const int CapabilityWord = CapabilityFlags;

    /// <summary>A test's seam: the word to send instead of <see cref="CapabilityWord"/>, for a station built before a flag existed. Null by default.</summary>
    internal int? CapabilityWordOverride { get; set; }

    /// <summary>
    /// The capability word actually sent: the override a test gave, or this station's own, with the tuning flag only while the
    /// drive is on. Off, the word is exactly the one 0.5.7 sent, so the air is unchanged.
    /// </summary>
    private int CapabilitySent => CapabilityWordOverride ?? (CapabilityWord | (DriveEnabled ? CalibrationCodec.FeatureTuning : 0));

    /// <summary>
    /// The capability word a data prelude carries. It never advertises tuning: the Tune item
    /// announces itself when the lower station number starts the exchange, and a prelude whose bits differ from a station
    /// without tuning changed the codeword of every report-requesting burst on a marginal path, which cost delivered data
    /// for no gain. Identification and calibration still carry the station's own word, with the flag, because they are not
    /// per path and are what tells a listener that this station can tune at all.
    /// </summary>
    private int CapabilityForPrelude => CapabilityWordOverride ?? CapabilityWord;

    /// <summary>The prelude's largest size: two bytes and the capability word.</summary>
    private const int PreludeBytes = 4;

    /// <summary>The largest the Transmit item takes in the extension block: its tag and length, the limits and the deviation, present beside the capability word.</summary>
    private const int TransmitItemBytes = 2 + TransmitLimits.TopBytes + CalibrationCodec.DeviationBytes;

    /// <summary>The length that precedes each datagram in a payload.</summary>
    private const int LengthBytes = 2;

    private static readonly int MaxPayloadBytes = ComputeMaxPayloadBytes();

    /// <summary>The most runs one burst's From item carries (an item's value is at most 253 bytes, 42 runs; this leaves room for the For item in the same block).</summary>
    internal const int MaxRuns = 40;

    private sealed class Pending
    {
        public byte[] Data = [];
        public int Length;
        public HostTag Tag;
        public bool ReportWanted;
        public bool Expedited;

        /// <summary>The key of the address the host sent it from.</summary>
        public uint From;

        /// <summary>Its protocol byte.</summary>
        public byte Protocol;

        /// <summary>The format the host named for it, or null for the rules' choice.</summary>
        public int? Format;
    }

    /// <summary>What is waiting for one link address (or for everyone), and what the host was last told of the address.</summary>
    private sealed class AddressQueue
    {
        public AddressQueue(LinkAddress address)
        {
            Address = address;
            Key = address.IsEveryone ? 0 : address.Key;
        }

        public readonly LinkAddress Address;

        /// <summary>The address's key (0 for everyone, which has none).</summary>
        public readonly uint Key;

        public readonly List<Pending> Expedited = [];
        public readonly List<Pending> Ordinary = [];

        /// <summary>Bits queued, each datagram counted with its two-byte length.</summary>
        public long Bits;

        public bool Full;

        /// <summary>When the address was last given a burst, on a counter; the smallest goes next (the fair rule).</summary>
        public long LastServed;

        /// <summary>When the host last sent to the address, on the trace's use counter: how a station known by several addresses is named.</summary>
        public long UsedAt;

        /// <summary>True once the station has located the address and then forgotten it, until it is located again.</summary>
        public bool Forgotten;

        // What the host was last told by <see cref="LinkState"/>.
        public bool Shown;
        public bool ShownLocated;
        public bool ShownGone;
        public int ShownFormat;
        public int ShownRoom;
        public int ShownBurstRoom;
        public LinkPathState? ShownPathState;
        public LinkKnowledge ShownKnowledge;
        public double? ShownTold;
        public double? ShownReplyTypical;
        public double? ShownReplyUpper;

        public int Count => Expedited.Count + Ordinary.Count;

        /// <summary>The runs the From item of a burst carrying everything queued would need, in the order the datagrams would go (expedited first).</summary>
        public int Runs()
        {
            int runs = 0;
            int length = 0;
            Pending? last = null;
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (Pending p in pass == 0 ? Expedited : Ordinary)
                {
                    if (last is null || last.From != p.From || last.Protocol != p.Protocol || length == 255)
                    {
                        runs++;
                        length = 0;
                    }

                    length++;
                    last = p;
                }
            }

            return runs;
        }
    }

    /// <summary>The burst the station has built and not finished with: handed to the audio layer, on air, or withdrawn and waiting to be handed over again.</summary>
    private sealed class Burst
    {
        public bool Built;

        /// <summary>The station it goes to, or 0 for everyone.</summary>
        public int Dest;

        /// <summary>The address the datagrams are for.</summary>
        public AddressQueue? Queue;
        public int Format;
        public int BurstNumber;
        public bool AskedReport;

        /// <summary>A probe follows it.</summary>
        public bool Probe;
        public bool Started;
        public long StartedAt;
        public float[]? Audio;
        public int Length;

        /// <summary>The station a Calibration item in this burst is for, cleared when the burst goes on air; 0 when it carries none.</summary>
        public int CalibrationStation;

        public readonly List<Pending> Items = [];
    }

    private readonly Dictionary<uint, AddressQueue> _byKey = [];
    private AddressQueue? _everyoneQueue;
    private readonly List<AddressQueue> _queueList = [];
    private readonly List<AddressQueue> _affected = [];
    private readonly byte[] _fromValue = new byte[MaxRuns * PayloadCodec.RunBytes];
    private readonly byte[] _forValue = new byte[PayloadCodec.KeyBytes];
    private readonly ExtensionItem[] _addressItems = new ExtensionItem[6];
    private readonly Stack<Pending> _freePending = new();
    private readonly Stack<float[]> _freeAudio = new();
    private readonly Burst _burst = new();
    private readonly long[] _answeredAt = new long[64];

    /// <summary>The sample another station's data burst addressed to this one ended at, by sender, for the answer that goes without the random wait (packet-net/pdn-soundmodem#899).</summary>
    private readonly long[] _spokenToAt = new long[64];

    /// <summary>For each sender in <see cref="_spokenToAt"/>: how long after that sample an answer still has the turn, in samples (<see cref="ChannelAccess.AnswerWindowFor"/>).</summary>
    private readonly int[] _spokenToWindow = new int[64];

    /// <summary>The clear-period stamp (the channel's last busy sample, as the rules saw it when the burst was applied, or when the channel next cleared: see <see cref="ClearPending"/>) for each sender in <see cref="_spokenToAt"/>.</summary>
    private readonly long[] _spokenToClear = new long[64];
    /// <summary>For each sender in <see cref="_spokenToAt"/>: true when it was a report that spoke to this station, false when it was a data burst addressed to it. For the trace line.</summary>
    private readonly bool[] _spokenToReport = new bool[64];

    /// <summary>For each sender whose stamp is <see cref="ClearPending"/>: the reply hold its delivery set going (0 for none) and the one a Send set going (0 for none), applied when the channel clears.</summary>
    private readonly long[] _pendingDeliverySettle = new long[64];
    private readonly long[] _pendingSendSettle = new long[64];
    private int _pendingSpokenTo;

    /// <summary>
    /// A stamp in <see cref="_spokenToClear"/> not known yet: the burst was applied while its own carrier tail or hold still kept the channel busy, so the clear period after it had not begun and
    /// <see cref="ChannelAccess.ClearSince"/> was not yet its stamp. The stamp is taken, and an answer already queued goes straight on, when the channel clears (<see cref="ResolveSpokenTo"/>).
    /// </summary>
    private const long ClearPending = -1;
    private readonly List<AnswerCheck> _answerChecks = [];

    /// <summary>An answer wait: the burst that asked for a report ended at <see cref="Ended"/>, a report or a burst addressed to this station would end the wait, and other bursts from the station extend <see cref="Due"/> up to <see cref="Limit"/>. <see cref="Attempt"/> is how many queries have been sent (0 for the burst itself).</summary>
    private struct AnswerCheck
    {
        public long Due;
        public int Dest;
        public long Ended;
        public long Limit;
        public int Attempt;
    }
    private readonly byte[] _payload = new byte[MaxPayloadBytes];

    /// <summary>For the trace: the recommendation built into a burst for a station that its sender has not yet said it told, until the burst is on air.</summary>
    private readonly int?[] _unsaidTold = new int?[64];
    private ReadOnlyMemory<byte>[] _pack = new ReadOnlyMemory<byte>[16];
    private BurstRenderer? _renderer;

    /// <summary>Extra decibels over the format's drive for every burst this station renders: a test seam for the crest-factor measurements, 0 by default.</summary>
    internal double RenderExtraDriveDb { get; set; }

    /// <summary>How the station holds the peaks of a burst it renders above its nominal drive: a test seam, <see cref="TransmitPeakHandling.None"/> by default.</summary>
    internal TransmitPeakHandling RenderPeakHandling { get; set; }

    private BurstRenderer NewRenderer() => new() { ExtraDriveDb = RenderExtraDriveDb, PeakHandling = RenderPeakHandling };
    private ChannelAccess.Request? _data;
    private Action _onAnswerTimer = null!;
    private TimerHandle _answerTimer;
    private long _answerTimerAt = -1;
    private int _queuedCount;
    private int _expeditedCount;
    private long _served;
    private int _burstNumber;

    /// <summary>How long after delivering datagrams to the host, with more already queued for the sender, the answer is held for the host to add to them: 250 ms (#106).</summary>
    internal const int ReplySettleAfterDelivery = 12000;

    /// <summary>How long after the first datagram the host sends in a reply turn the answer is held for the rest of what its stack hands over: 150 ms (#106).</summary>
    internal const int ReplySettleAfterSend = 7200;

    /// <summary>The sample before which a data burst that goes straight on in a reply turn is not built, so that the host can finish handing over what it wants to send (#106). Valid while <see cref="_settleClear"/> is the channel's current clear stamp.</summary>
    private long _settleUntil;

    /// <summary>The clear-period stamp the hold belongs to: when the channel has been busy since, the hold has lapsed.</summary>
    private long _settleClear = -1;

    /// <summary>True once a Send in this turn has set the hold: later Sends of the turn do not move it.</summary>
    private bool _settleSendSeen;

    /// <summary>The station the hold is for.</summary>
    private int _settleStation;

    private void InitialiseSend()
    {
        _onAnswerTimer = OnAnswerTimer;
        _access.Prepare = PrepareBurst;
        _access.NotBefore = ReplyHoldFor;
        InitialiseReports();
    }

    private static int ComputeMaxPayloadBytes()
    {
        int most = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            most = Math.Max(most, PayloadCodec.Capacity(n, StandardFormats.MaxSymbols));
        }

        return most;
    }

    // ---- the host's operations ----

    /// <summary>
    /// Queues a datagram for a link address, or for everyone, and says whether it was taken. The datagram's bytes are copied: the caller's buffer is its own again when this returns.
    /// Each accepted datagram ends in exactly one <see cref="Transmitted"/> or one <see cref="Dropped"/>. Audio thread, serialised with <see cref="Push"/>; it may raise <see cref="TransmitRequest"/>, <see cref="LinkState"/> and <see cref="Congestion"/> before it returns.
    /// <para>
    /// The result: <see cref="SendResult.NoIdentity"/> (checked first) when the station has no identity yet (see <see cref="SetIdentity"/>); <see cref="SendResult.TooLarge"/> when the datagram is larger than one burst to the address carries at the format the station
    /// would use now, which is the longest burst's payload at that format (252 symbols) less what the burst needs besides the datagram (the prelude when the address is located, the block of items with one From key, a For key when it is not) and the datagram's own length (2 bytes),
    /// the figure <see cref="LinkStateEvent.DatagramRoom"/> gives; <see cref="SendResult.QueueFull"/> when the address's queue holds 30 s of airtime at that format (see <see cref="Congestion"/>).
    /// A datagram accepted can still be dropped later with <see cref="DropReason.NoLongerFits"/> if the format falls, or the address is forgotten, before it goes.
    /// </para>
    /// <para>
    /// Where it goes: the queue is for the address. When a burst is built the station looks up where the address lives. If it has located it, the burst goes to that station, at the format the adaptation rules give, with a prelude (and a report if the rules or the host want one).
    /// If not, the burst goes to everyone at the first-contact format with a For item and no prelude: "report wanted" has no effect and no answer is waited for. A datagram for everyone goes the same way with no For. The station that
    /// the address lives at can change between Send and the burst, and the datagram follows it.
    /// </para>
    /// <para>
    /// Order: first in first out, expedited ahead of ordinary ones to the same address, and an expedited datagram goes in the first slot after a burst. Several addresses take turns, the one served longest ago first,
    /// expedited traffic before ordinary. A burst carries datagrams for one address and from any of the host's: the From item lists the distinct addresses they were sent from.
    /// </para>
    /// <para>
    /// Allocation: the copy goes into a buffer taken from the station's own pool, which grows to the largest datagram seen and is refilled when the datagram has gone or been dropped, so a steady flow of datagrams to addresses already sent to allocates nothing.
    /// </para>
    /// </summary>
    /// <param name="datagram">The datagram, 1 to 65535 bytes.</param>
    /// <param name="to">The link address it is for, or <see cref="LinkAddress.Everyone"/>. An address made with <see cref="LinkAddress.FromKey"/> does as well as the full one: a host answering a datagram whose sender it knows only by key sends to that.</param>
    /// <param name="from">The link address it is sent from: one of the host's own, not <see cref="LinkAddress.Everyone"/>. Its key goes in a run of the burst's From item.</param>
    /// <param name="protocol">The datagram's protocol byte (see <see cref="LinkProtocol"/>), carried in its run and given to the receiving host. The modem does nothing else with it.</param>
    /// <param name="tag">The host's tag, returned in <see cref="Transmitted"/> and <see cref="Dropped"/> and used by <see cref="Cancel(HostTag)"/>. Several datagrams may share one.</param>
    /// <param name="reportWanted">Ask the station the address lives at to answer with a report on the path: set in the prelude of the burst this datagram goes in. For a host with no acknowledgements of its own. No effect while the address is not located.</param>
    /// <param name="priority">Expedited for an acknowledgement or response.</param>
    /// <param name="format">The standard format this datagram's burst is sent at, whatever the rules would choose, or null for the rules. A burst carries only datagrams that name the same format, or only ones that name none when the burst is not named; a datagram that names another format waits for a burst of its own. A named burst is measured and reported like any other, so the rules see what the path did with it. It must fit <see cref="OccupiedBandwidthKhz"/>; one that stops fitting while its datagram waits is dropped with <see cref="DropReason.NoLongerFits"/>. What fits can change between two calls: a neighbour's calibration may show the transmitter deviates more than assumed, and this then throws for a format it accepted a moment earlier.</param>
    /// <exception cref="ArgumentException">The datagram is empty or over 65535 bytes, <paramref name="to"/> is empty, <paramref name="from"/> is empty or everyone, or <paramref name="format"/> does not fit the occupied-bandwidth cap (the message says what does).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a standard format number, 0 to 2047.</exception>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public SendResult Send(ReadOnlyMemory<byte> datagram, LinkAddress to, LinkAddress from, byte protocol, HostTag tag, bool reportWanted = false, SendPriority priority = SendPriority.Ordinary, int? format = null)
    {
        EnsureNotAdvancing();
        if (format is int named)
        {
            StandardFormats.Describe(named);
            if (OutsideCap(named))
            {
                throw new ArgumentException(OutsideCapText(named), nameof(format));
            }
        }

        if (datagram.IsEmpty || datagram.Length > 65535)
        {
            throw new ArgumentException("A datagram is 1 to 65535 bytes.", nameof(datagram));
        }

        if (to.IsEmpty)
        {
            throw new ArgumentException("A datagram needs an address to go to.", nameof(to));
        }

        if (from.IsEmpty || from.IsEveryone)
        {
            throw new ArgumentException("A datagram needs one of the host's own addresses to be sent from.", nameof(from));
        }

        if (Callsign is null)
        {
            if (WantsFlow())
            {
                Flow(TraceText.RefusedNoCallsign(DestText(to)));
            }

            return SendResult.NoIdentity;
        }

        _advancing = true;
        try
        {
            double now = ClockSeconds(SampleCount);
            AddressQueue? q = FindQueue(to);
            uint toKey = to.IsEveryone ? 0 : to.Key;
            int number = to.IsEveryone ? 0 : LocatedAt(toKey, now);
            int chosenFormat = format ?? FormatFor(number, now);
            int room = RoomFor(chosenFormat, number != 0, number == 0 && !to.IsEveryone);
            if (datagram.Length > room)
            {
                if (WantsFlow())
                {
                    Flow(TraceText.RefusedTooLarge(DestText(to), datagram.Length, room, StandardFormats.Rate(chosenFormat)));
                }

                return SendResult.TooLarge;
            }

            if (q is { Full: true })
            {
                if (WantsFlow())
                {
                    Flow(TraceText.RefusedFull(DestText(to), AirtimeOf(q, number, chosenFormat)));
                }

                return SendResult.QueueFull;
            }

            if (q is null)
            {
                q = new AddressQueue(to);
                if (to.IsEveryone)
                {
                    _everyoneQueue = q;
                }
                else
                {
                    _byKey[toKey] = q;
                }

                _queueList.Add(q);
                if (!to.IsEveryone)
                {
                    RefreshAddress(q, now);
                }
            }

            Pending p = _freePending.Count > 0 ? _freePending.Pop() : new Pending();
            if (p.Data.Length < datagram.Length)
            {
                p.Data = new byte[Math.Max(datagram.Length, 64)];
            }

            datagram.Span.CopyTo(p.Data);
            p.Length = datagram.Length;
            p.Tag = tag;
            p.ReportWanted = reportWanted;
            p.Expedited = priority == SendPriority.Expedited;
            p.Format = format;
            p.From = from.Key;
            p.Protocol = protocol;
            _ownKeys.Add(p.From);
            NoteHostAddress(from);
            q.UsedAt = ++_useCounter;
            (p.Expedited ? q.Expedited : q.Ordinary).Add(p);
            q.Bits += (datagram.Length + LengthBytes) * 8L;
            _queuedCount++;
            if (p.Expedited)
            {
                _expeditedCount++;
            }

            if (WantsDetail())
            {
                Detail(TraceText.Queued(datagram.Length, DestText(to), q.Count));
            }

            if (AirtimeOf(q, number, chosenFormat) >= QueueLimitSeconds)
            {
                q.Full = true;
                Congestion?.Invoke(new CongestionEvent(q.Address, false));
                if (WantsDetail())
                {
                    Detail(TraceText.QueueFull(DestText(q.Address), AirtimeOf(q, number, chosenFormat)));
                }
            }

            GoStraightOnIfAnswering(number);
            EnsureDataRequest();
            return SendResult.Accepted;
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>The interface's <see cref="IPacketModem.Send"/>: <see cref="Send"/> with no format forced.</summary>
    SendResult IPacketModem.Send(ReadOnlyMemory<byte> datagram, LinkAddress to, LinkAddress from, byte protocol, HostTag tag, bool reportWanted, SendPriority priority) =>
        Send(datagram, to, from, protocol, tag, reportWanted, priority, format: null);

    /// <summary>
    /// Drops every queued datagram with this tag and raises <see cref="Dropped"/> (<see cref="DropReason.Cancelled"/>) for each, and returns how many. A datagram already in a burst that has been built, whether handed to the audio layer,
    /// on air, or taken back and waiting to be handed over again, is not recalled. Audio thread, serialised with <see cref="Push"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public int Cancel(HostTag tag)
    {
        EnsureNotAdvancing();
        _advancing = true;
        try
        {
            int count = 0;
            for (int n = 0; n < _queueList.Count; n++)
            {
                AddressQueue q = _queueList[n];
                if (q.Count == 0)
                {
                    continue;
                }

                int before = count;
                count += CancelWhere(q, tag, null);
                if (count != before)
                {
                    AfterRemoval(q);
                }
            }

            if (count > 0)
            {
                EnsureDataRequest();
            }

            return count;
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>As <see cref="Cancel(HostTag)"/> for everything queued for a link address (or for everyone), in the order it would have gone; returns how many. An address nothing was sent to drops nothing.</summary>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public int Cancel(LinkAddress address)
    {
        EnsureNotAdvancing();
        _advancing = true;
        try
        {
            AddressQueue? q = FindQueue(address);
            if (q is null || q.Count == 0)
            {
                return 0;
            }

            int count = CancelWhere(q, default, true);
            AfterRemoval(q);
            EnsureDataRequest();
            return count;
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>
    /// What the station knows of every link address the host has sent to, in the order they were first sent to, as <see cref="LinkStateEvent"/> values taken now: an address not located has <see cref="LinkStateEvent.Located"/> false
    /// (and <see cref="LinkStateEvent.Gone"/> set when it was located and has been forgotten). Audio thread, serialised with <see cref="Push"/>. Allocates the list.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public IReadOnlyList<LinkStateEvent> Snapshot()
    {
        EnsureNotAdvancing();
        double now = ClockSeconds(SampleCount);
        var list = new List<LinkStateEvent>();
        foreach (AddressQueue q in _queueList)
        {
            if (!q.Address.IsEveryone)
            {
                list.Add(DescribeAddress(q, now, out _));
            }
        }

        return list;
    }

    /// <summary>
    /// A test's way of putting an address where a conversation would have told the station it lives, so that a scenario can start from stations that know each other. Not a host operation: a host never says where an address lives.
    /// </summary>
    internal void Locate(LinkAddress address, int number)
    {
        double now = ClockSeconds(SampleCount);
        _table.Learn(address.Key, number, now);
        if (FindQueue(address) is { } q)
        {
            RefreshAddress(q, now);
        }
    }

    /// <summary>Where the station has the address, or 0 (for a test).</summary>
    internal int LocatedNow(LinkAddress address) => address.IsEveryone ? 0 : LocatedAt(address.Key, ClockSeconds(SampleCount));

    /// <summary>The learning table, for a test.</summary>
    internal AddressTable LearnedAddresses => _table;

    // ---- queues ----

    /// <summary>The keys of the host's own addresses, declared with <see cref="AddOwnAddress"/> or sent from: the addresses this station answers for (a burst to everyone for one of them is answered with an announcement).</summary>
    private readonly HashSet<uint> _ownKeys = [];

    /// <summary>The queue for an address (by key, so an address made from its key alone finds the same one), or null if the host has not sent to it.</summary>
    private AddressQueue? FindQueue(LinkAddress address) =>
        address.IsEveryone ? _everyoneQueue : _byKey.TryGetValue(address.Key, out AddressQueue? q) ? q : null;

    /// <summary>The format a burst to station <paramref name="number"/> would go at now (everyone: first contact).</summary>
    private int FormatFor(int number, double now) => number == 0 ? StandardFormats.FirstContact : _link.Choose(number, now).Format;

    /// <summary>
    /// The largest datagram one burst carries: the longest burst's payload at the format, less the datagram's length and what the burst needs besides: a prelude and a block with one From key when it goes to a station,
    /// a block with one From key (and a For key when <paramref name="withFor"/>) when it goes to everyone.
    /// </summary>
    private static int RoomFor(int format, bool located, bool withFor) =>
        Math.Max(0, PayloadCodec.Capacity(format, StandardFormats.MaxSymbols) - LengthBytes - (located ? PreludeBytes : 0) - PayloadCodec.AddressBlockSize(1, !located && withFor));

    /// <summary>Airtime of what is queued for an address at the format in use, the block of items one burst needs for the From keys queued included. Bursts to the address that carry a prelude are not counted for it.</summary>
    private static double AirtimeOf(AddressQueue q, int number, int format)
    {
        long bits = q.Bits + (8L * PayloadCodec.AddressBlockSize(q.Runs(), number == 0 && !q.Address.IsEveryone));
        return bits / (StandardFormats.Rate(format) * 1000.0);
    }

    /// <summary>Called after datagrams left a queue: a full queue that has drained below the resume mark is writable again, and the totals the data request depends on are brought up to date by the caller.</summary>
    private void AfterRemoval(AddressQueue q)
    {
        if (!q.Full)
        {
            return;
        }

        double now = ClockSeconds(SampleCount);
        int number = q.Address.IsEveryone ? 0 : LocatedAt(q.Key, now);
        if (AirtimeOf(q, number, FormatFor(number, now)) < QueueLimitSeconds * QueueResumeFraction)
        {
            q.Full = false;
            Congestion?.Invoke(new CongestionEvent(q.Address, true));
            if (WantsDetail())
            {
                Detail(TraceText.QueueWritable(DestText(q.Address)));
            }
        }
    }

    private void Release(Pending p) => _freePending.Push(p);

    private void Unqueue(AddressQueue q, Pending p)
    {
        q.Bits -= (p.Length + LengthBytes) * 8L;
        _queuedCount--;
        if (p.Expedited)
        {
            _expeditedCount--;
        }
    }

    /// <summary>Drops what matches (a tag, or everything when <paramref name="all"/> is set), expedited first, raising <see cref="Dropped"/> for each. Returns how many.</summary>
    private int CancelWhere(AddressQueue q, HostTag tag, bool? all)
    {
        int count = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            List<Pending> list = pass == 0 ? q.Expedited : q.Ordinary;
            for (int i = 0; i < list.Count;)
            {
                Pending p = list[i];
                if (all == true || p.Tag == tag)
                {
                    list.RemoveAt(i);
                    Unqueue(q, p);
                    Dropped?.Invoke(new DroppedEvent(p.Tag, DropReason.Cancelled));
                    Release(p);
                    count++;
                }
                else
                {
                    i++;
                }
            }
        }

        if (count > 0 && WantsFlow())
        {
            Flow(TraceText.DroppedCancelled(DestText(q.Address), count));
        }

        return count;
    }

    /// <summary>
    /// A datagram is about to be queued for station <paramref name="number"/> within the answer window (<see cref="ChannelAccess.AnswerWindowFor"/>) of a data burst from it addressed to this station, or of a report for it, and the
    /// channel has not been busy since that burst or report ended: the station was just spoken to, so its answer goes in the first slot without the ordinary wait (packet-net/pdn-soundmodem#899). The mechanism
    /// is the same <see cref="ChannelAccess.GoStraightOn"/> the identification uses.
    /// </summary>
    private void GoStraightOnIfAnswering(int number)
    {
        if (number == 0)
        {
            return;
        }

        long end = _spokenToAt[number];
        long clearAt = _spokenToClear[number];
        long now = SampleCount;
        if (clearAt == ClearPending)
        {
            // The burst's own tail still holds the channel: the answer goes straight on when it clears, with the hold this Send sets.
            if (_pendingSendSettle[number] == 0)
            {
                _pendingSendSettle[number] = now + ReplySettleAfterSend;
            }

            LeaveReportToReply(number);
            return;
        }

        if (end == 0 || clearAt == 0 || now < end || now - end > _spokenToWindow[number] || _access.ClearSince != clearAt)
        {
            return;
        }

        if (WantsDetail())
        {
            Detail(_spokenToReport[number] ? TraceText.GoingStraightOn(StationName(number)) : TraceText.GoingStraightOnAfterData(StationName(number)));
        }

        HoldReply(number, end, now + ReplySettleAfterSend, fromSend: true);
        LeaveReportToReply(number);
        _access.GoStraightOn();
    }

    /// <summary>The host has answered within the reply turn: a drop report still waiting for station <paramref name="number"/> rides on the answer, even one that was about to go in the first slot.</summary>
    private void LeaveReportToReply(int number)
    {
        if (KeepDropReportForReply(number))
        {
            EnsureReportRequest();
        }
    }

    /// <summary>The last sample an answer to what station <paramref name="number"/> last sent this one may go in the reply turn.</summary>
    private long ReplyTurnEnd(int number) => _spokenToAt[number] + _spokenToWindow[number];

    /// <summary>
    /// Takes the stamp of the burst or report just applied for <paramref name="number"/>: <see cref="ClearPending"/> while the channel has stayed busy since the burst ended, its own carrier tail or
    /// hold (an external indication holds 0.1 s past the carrier, and a result can now be applied sooner than that), else the clear period the channel is in. True when the stamp is known now.
    /// </summary>
    private bool StampSpokenTo(int number, BurstRecord burst, bool report)
    {
        long end = burst.End;
        _spokenToAt[number] = end;
        _spokenToWindow[number] = AnswerWindowAfter(burst);
        _spokenToReport[number] = report;
        if (_access.Busy && _access.ClearedAt < end)
        {
            if (_spokenToClear[number] != ClearPending)
            {
                _pendingSpokenTo++;
            }

            _spokenToClear[number] = ClearPending;
            _pendingDeliverySettle[number] = HasQueuedAt(number, expeditedOnly: false) ? SampleCount + ReplySettleAfterDelivery : 0;
            _pendingSendSettle[number] = 0;
            return false;
        }

        if (_spokenToClear[number] == ClearPending)
        {
            _pendingSpokenTo--;
        }

        _spokenToClear[number] = _access.ClearSince;
        return true;
    }

    /// <summary>How long the station a burst or report was for has to answer it, in samples. A report is answered from its header, so only a data burst's length counts.</summary>
    private static int AnswerWindowAfter(BurstRecord burst) =>
        burst.Header.Kind == BurstKind.Data ? ChannelAccess.AnswerWindowFor(burst.Header.Format, burst.End - burst.Start) : ChannelAccess.AnswerWindow;

    /// <summary>The channel has just turned clear: the stamps waiting for it are taken, and an answer queued to a station that spoke to this one goes straight on in this clear period, as it would have had the burst been applied now.</summary>
    private void ResolveSpokenTo()
    {
        for (int number = 1; number < _spokenToClear.Length && _pendingSpokenTo > 0; number++)
        {
            if (_spokenToClear[number] != ClearPending)
            {
                continue;
            }

            _pendingSpokenTo--;
            _spokenToClear[number] = _access.ClearSince;
            long end = _spokenToAt[number];
            if (SampleCount - end > _spokenToWindow[number] || !HasQueuedAt(number, expeditedOnly: false))
            {
                continue;
            }

            if (WantsDetail())
            {
                Detail(_spokenToReport[number] ? TraceText.GoingStraightOn(StationName(number)) : TraceText.GoingStraightOnAfterData(StationName(number)));
            }

            if (_pendingDeliverySettle[number] > 0)
            {
                HoldReply(number, end, _pendingDeliverySettle[number], fromSend: false);
            }

            if (_pendingSendSettle[number] > 0)
            {
                HoldReply(number, end, _pendingSendSettle[number], fromSend: true);
            }

            _access.GoStraightOn();
        }
    }

    /// <summary>
    /// Holds the data burst of a reply turn until <paramref name="settle"/>, never past the end of the answer window that began at <paramref name="spokenEnd"/>, so that what the host hands over in one run of its stack
    /// goes in one burst (#106). The hold belongs to the clear period the channel is in; a new one starts afresh. A Send in the turn sets it once (<paramref name="fromSend"/>).
    /// </summary>
    private void HoldReply(int number, long spokenEnd, long settle, bool fromSend)
    {
        long clear = _access.ClearSince;
        if (_settleClear != clear)
        {
            _settleClear = clear;
            _settleUntil = 0;
            _settleSendSeen = false;
        }

        if (fromSend)
        {
            if (_settleSendSeen)
            {
                return;
            }

            _settleSendSeen = true;
        }

        _settleStation = number;

        long until = Math.Max(_settleUntil, Math.Min(settle, spokenEnd + _spokenToWindow[number]));
        if (until > _settleUntil && until > SampleCount && WantsDetail())
        {
            Detail(TraceText.HoldingReply(StationName(number), (until - SampleCount) / (double)SampleRate));
        }

        _settleUntil = until;
    }

    /// <summary>The earliest sample the data request may be granted at: the reply hold, while it applies (see <see cref="HoldReply"/>), else 0. No hold for an expedited datagram, for a burst already built, or once the channel has been busy.</summary>
    private long ReplyHoldFor(ChannelAccess.Request request)
    {
        if (!ReferenceEquals(request, _data) || _burst.Built || _expeditedCount > 0 || _settleClear != _access.ClearSince || !_access.StraightOn)
        {
            return 0;
        }

        // Nothing to wait for once the queue for the station fills a burst: more datagrams would not go in it.
        return _settleUntil <= SampleCount || QueueFillsBurst(_settleStation) ? 0 : _settleUntil;
    }

    /// <summary>True when the datagrams queued for addresses at station <paramref name="number"/> fill the room of one burst at the format the next burst to it would use (the one the first datagram names, else the link's choice).</summary>
    private bool QueueFillsBurst(int number)
    {
        double now = ClockSeconds(SampleCount);
        if (number == 0 || !_link.TryGetNeighbour(number, out LinkNeighbour? _))
        {
            return false;
        }

        int chosen = -1;
        for (int i = 0; i < _queueList.Count; i++)
        {
            AddressQueue q = _queueList[i];
            if (q.Address.IsEveryone || q.Count == 0 || LocatedAt(q.Key, now) != number)
            {
                continue;
            }

            Pending head = q.Expedited.Count > 0 ? q.Expedited[0] : q.Ordinary[0];
            if (head.Format is null && chosen < 0)
            {
                chosen = _link.Choose(number, now).Format;
            }

            if (q.Bits / 8 >= BurstRoomFor(head.Format ?? chosen, located: true, withFor: false, LeadFor(number)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when anything is queued for an address that lives at station <paramref name="number"/> now (expedited only, when <paramref name="expeditedOnly"/>) and may go to it: nothing does while a query to it is in progress,
    /// so a report is not counted as covered by data that the query holds back (packet-net/pdn-soundmodem#998).
    /// </summary>
    private bool HasQueuedAt(int number, bool expeditedOnly)
    {
        if (_queryAttempt[number] > 0)
        {
            return false;
        }

        double now = ClockSeconds(SampleCount);
        for (int i = 0; i < _queueList.Count; i++)
        {
            AddressQueue q = _queueList[i];
            if ((expeditedOnly ? q.Expedited.Count : q.Count) > 0 && !q.Address.IsEveryone && LocatedAt(q.Key, now) == number)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Keeps the one transmit request that asks for a burst: made when something is queued and none is outstanding, in the class of the most urgent datagram (reclassified while it waits unbuilt, so that an expedited datagram
    /// sent after an ordinary one takes the first slot), and taken away when nothing is left to send. Must run with the station's busy flag set.
    /// </summary>
    private void EnsureDataRequest()
    {
        TransmitClass cls = _expeditedCount > 0 ? TransmitClass.Expedited : TransmitClass.Ordinary;
        double now = ClockSeconds(SampleCount);
        ChannelAccess.Request? request = _data;
        if (request is null || request.State == ChannelAccess.RequestState.Done)
        {
            if (_queuedCount > 0 && HasSendableQueue(now))
            {
                _data ??= new ChannelAccess.Request();
                _access.Enqueue(_data, cls);
            }

            return;
        }

        if (request.State == ChannelAccess.RequestState.Waiting && !_burst.Built)
        {
            if (_queuedCount == 0 || !HasSendableQueue(now))
            {
                _access.Remove(request);
            }
            else
            {
                _access.Reclassify(request, cls);
                _access.Update();
            }
        }
    }

    /// <summary>True when a datagram is queued for an address whose station is not waiting for a query's answer.</summary>
    private bool HasSendableQueue(double now)
    {
        for (int n = 0; n < _queueList.Count; n++)
        {
            AddressQueue q = _queueList[n];
            if (q.Count > 0 && (q.Address.IsEveryone || _queryAttempt[LocatedAt(q.Key, now)] == 0))
            {
                return true;
            }
        }

        return false;
    }

    // ---- building a burst (called by the channel-access rules when it grants the request) ----

    /// <summary>
    /// The request has been granted and the channel is free: decide what goes. Returns true with the samples set, or false when nothing is left to send (every datagram queued turned out too large for the format now).
    /// A burst already built (the request was withdrawn and granted again) is left as it is.
    /// </summary>
    private bool PrepareBurst(ChannelAccess.Request request)
    {
        if (ReferenceEquals(request, _reportRequest))
        {
            return PrepareReport(request);
        }

        if (ReferenceEquals(request, _identRequest))
        {
            return PrepareIdentification(request);
        }

        if (ReferenceEquals(request, _clashRequest))
        {
            return PrepareClash(request);
        }

        if (ReferenceEquals(request, _soundingRequest))
        {
            return PrepareSounding(request);
        }

        if (ReferenceEquals(request, _calibrationRequest))
        {
            return PrepareCalibration(request);
        }

        if (!ReferenceEquals(request, _data))
        {
            // A burst that carries its samples already.
            return true;
        }

        if (_burst.Built)
        {
            return true;
        }

        double now = ClockSeconds(SampleCount);
        while (_queuedCount > 0)
        {
            AddressQueue? q = PickQueue(request.Class, now);
            if (q is null)
            {
                break;
            }

            if (TryBuild(q, request, now))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The fair rule: among the addresses with something queued of the granted class (expedited, for an expedited grant), the one served longest ago, and the one sent to first on a tie. A grant of ordinary traffic
    /// that finds only expedited datagrams, or the other way round, takes whoever has anything.
    /// </summary>
    private AddressQueue? PickQueue(TransmitClass cls, double now)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            AddressQueue? best = null;
            for (int n = 0; n < _queueList.Count; n++)
            {
                AddressQueue q = _queueList[n];
                if (q.Count == 0 || (pass == 0 && cls == TransmitClass.Expedited && q.Expedited.Count == 0))
                {
                    continue;
                }

                // Nothing long goes to a station while a query waits for its answer: its datagrams wait in the queue and expire there.
                if (!q.Address.IsEveryone && _queryAttempt[LocatedAt(q.Key, now)] > 0)
                {
                    continue;
                }

                if (best is null || q.LastServed < best.LastServed)
                {
                    best = q;
                }
            }

            if (best is not null)
            {
                return best;
            }
        }

        return null;
    }

    /// <summary>The most payload symbols a burst of several datagrams may have at this format: the airtime ceiling, at least 4.</summary>
    private int CeilingSymbols(int format, int dest) => CeilingSymbolsFor(format, LeadFor(dest));

    /// <summary>
    /// The most payload symbols a burst of several datagrams may have at this format, computed without a renderer so that <see cref="LinkStateEvent.BurstRoom"/> can be given when nothing is being sent: the airtime ceiling, at least 4.
    /// <paramref name="leadSamples"/> is the lead-in the burst goes with (the one learned for its station), so that a longer lead-in does not take the burst past the ceiling.
    /// </summary>
    internal static int CeilingSymbolsFor(int format, int leadSamples = BurstRenderer.DefaultLeadSamples)
    {
        int opening = StandardFormats.OpeningSymbols(format);
        int symbols = 4;
        for (int s = 8; s <= StandardFormats.MaxSymbols; s += 4)
        {
            if (leadSamples + ((opening + s) * BurstRenderer.SymbolSamples) > BurstCeilingSamples)
            {
                break;
            }

            symbols = s;
        }

        return symbols;
    }

    /// <summary>The airtime of a full burst at <paramref name="format"/>: its lead-in and opening and the payload symbols the ceiling allows, seconds. The link's reply-wait figure is built for this burst, which changes only when the format does.</summary>
    internal static double FullBurstAirtimeSeconds(int format, int leadSamples = BurstRenderer.DefaultLeadSamples) =>
        (leadSamples + ((StandardFormats.OpeningSymbols(format) + CeilingSymbolsFor(format, leadSamples)) * BurstRenderer.SymbolSamples)) / (double)SampleRate;

    private bool TryBuild(AddressQueue q, ChannelAccess.Request request, double now)
    {
        int dest = q.Address.IsEveryone ? 0 : LocatedAt(q.Key, now);
        bool everyone = dest == 0;
        bool withFor = everyone && !q.Address.IsEveryone;
        _renderer ??= NewRenderer();
        NoteCapOnce();
        LinkChoice choice = everyone ? new LinkChoice(StandardFormats.FirstContact, false) : _link.Choose(dest, now);
        bool wanted = !everyone && (choice.ReportWanted || q.Expedited.Any(p => p.ReportWanted) || q.Ordinary.Any(p => p.ReportWanted));
        bool includeTransmit = !everyone && AnnouncesTransmit;
        bool includeCalibration = !everyone && OwesCalibration(dest);
        bool tuning = !everyone && CanTune(dest);
        bool canTune = tuning || (!everyone && TuneShutdownDue(dest));
        int overhead = everyone ? 0 : PreludeBytes;
        byte? leadDue = everyone ? null : LeadDue(dest);
        bool includeLead = leadDue is not null;
        int extraItems = (includeTransmit ? TransmitItemBytes : 0)
            + (includeCalibration ? 2 + CalibrationCodec.CalibrationBytes : 0)
            + (canTune ? TuneItemBytes : 0)
            + (includeLead ? LeadItemBytes : 0);

        // A datagram accepted when the link was faster, or the address located, may not fit one burst now: it is dropped, and the host sees the new room in LinkState. A datagram the host named a format for is judged at that format.
        int aloneBlock = PayloadCodec.AddressBlockSize(1, withFor) + extraItems;
        for (;;)
        {
            Pending? head = q.Expedited.Count > 0 ? q.Expedited[0] : q.Ordinary.Count > 0 ? q.Ordinary[0] : null;
            if (head is null)
            {
                break;
            }

            int headFormat = head.Format ?? choice.Format;
            bool outsideCap = head.Format is int named && OutsideCap(named);
            int largest = PayloadCodec.Capacity(headFormat, StandardFormats.MaxSymbols);
            if (!outsideCap && head.Length + LengthBytes + overhead + aloneBlock > largest && extraItems > 0)
            {
                // Host data is not dropped for a Transmit item or a calibration item: leave both out of this burst.
                // The Calibration item goes on its own burst after its wait, and the Transmit item on a later one.
                includeTransmit = false;
                includeCalibration = false;
                canTune = false;
                includeLead = false;
                extraItems = 0;
                aloneBlock = PayloadCodec.AddressBlockSize(1, withFor);
            }

            if (!outsideCap && head.Length + LengthBytes + overhead + aloneBlock <= largest)
            {
                break;
            }

            (head.Expedited ? q.Expedited : q.Ordinary).RemoveAt(0);
            Unqueue(q, head);
            Dropped?.Invoke(new DroppedEvent(head.Tag, DropReason.NoLongerFits));
            if (WantsFlow())
            {
                Flow(outsideCap
                    ? TraceText.DroppedOutsideCap(DestText(q.Address), headFormat, _occupiedBandwidthKhz ?? 0.0)
                    : TraceText.DroppedNoLongerFits(DestText(q.Address), StandardFormats.Rate(headFormat)));
            }

            Release(head);
        }

        if (q.Count == 0)
        {
            AfterRemoval(q);
            return false;
        }

        int? namedFormat = (q.Expedited.Count > 0 ? q.Expedited[0] : q.Ordinary[0]).Format;
        int format = namedFormat ?? choice.Format;
        int maxOffset = MaxDriveOffsetFor(format);
        LinkAdaptation.DriveDecision drive = tuning ? _link.DriveFor(dest, format, now, maxOffset, _access.StraightOn) : default;
        int actualOffset = tuning ? ActualDriveOffset(format, drive.OffsetDb) : 0;
        bool trial = drive.Trial && actualOffset == drive.OffsetDb;
        if (WantsDetail())
        {
            Detail(TraceText.Chose(StandardFormats.Rate(format), DestText(q.Address), format, q.Address.IsEveryone ? TraceWords.ChoseEveryone : everyone ? TraceWords.ChoseNotLocated : namedFormat is not null ? TraceWords.ChoseNamed : ChoiceReason(dest, choice, now)));
            if (actualOffset > 0)
            {
                Detail(TraceText.Driving(actualOffset, DestText(q.Address), trial));
            }
        }

        if (trial)
        {
            return BuildTrial(q, request, dest, format, actualOffset, now);
        }

        int ceiling = PayloadCodec.Capacity(format, CeilingSymbols(format, dest));
        int datagramBytes = 0;
        _burst.Items.Clear();
        int runs = 0;
        int runLength = 0;
        Pending? previous = null;
        bool full = false;
        for (int pass = 0; pass < 2 && !full; pass++)
        {
            List<Pending> list = pass == 0 ? q.Expedited : q.Ordinary;
            int taken = 0;
            while (taken < list.Count)
            {
                Pending p = list[taken];
                if (p.Format != namedFormat)
                {
                    // A burst carries only datagrams that name its format, or only unnamed ones when it has none.
                    full = true;
                    break;
                }

                bool newRun = previous is null || previous.From != p.From || previous.Protocol != p.Protocol || runLength == 255;
                int nextRuns = runs + (newRun ? 1 : 0);
                int need = overhead + PayloadCodec.AddressBlockSize(nextRuns, withFor) + extraItems + datagramBytes + LengthBytes + p.Length;
                if (need > ceiling && extraItems > 0)
                {
                    includeTransmit = false;
                    includeCalibration = false;
                    canTune = false;
                    includeLead = false;
                    extraItems = 0;
                    need = overhead + PayloadCodec.AddressBlockSize(nextRuns, withFor) + datagramBytes + LengthBytes + p.Length;
                }

                if (_burst.Items.Count > 0 && (need > ceiling || nextRuns > MaxRuns))
                {
                    full = true;
                    break;
                }

                _burst.Items.Add(p);
                runs = nextRuns;
                runLength = newRun ? 1 : runLength + 1;
                previous = p;

                datagramBytes += LengthBytes + p.Length;
                wanted |= !everyone && p.ReportWanted;
                taken++;
            }

            list.RemoveRange(0, taken);
        }

        if (_pack.Length < _burst.Items.Count)
        {
            _pack = new ReadOnlyMemory<byte>[Math.Max(_pack.Length * 2, _burst.Items.Count)];
        }

        for (int i = 0; i < _burst.Items.Count; i++)
        {
            Pending p = _burst.Items[i];
            _pack[i] = p.Data.AsMemory(0, p.Length);
            Unqueue(q, p);
        }

        if (dest != 0)
        {
            CoverAnnouncements(dest);
        }

        // The block of items every data burst carries: From, the runs of datagrams in order (the address they were sent from, their protocol, how many), and For when the burst is for one address the station has not located.
        int written = 0;
        for (int i = 0; i < _burst.Items.Count;)
        {
            Pending first = _burst.Items[i];
            int count = 1;
            while (i + count < _burst.Items.Count && count < 255 && _burst.Items[i + count].From == first.From && _burst.Items[i + count].Protocol == first.Protocol)
            {
                count++;
            }

            PayloadCodec.WriteRun(first.From, first.Protocol, count, _fromValue.AsSpan(written));
            written += PayloadCodec.RunBytes;
            i += count;
        }

        int itemCount = 0;
        _addressItems[itemCount++] = new ExtensionItem(PayloadCodec.FromTag, _fromValue.AsMemory(0, written));
        if (withFor)
        {
            PayloadCodec.WriteKey(q.Key, _forValue);
            _addressItems[itemCount++] = new ExtensionItem(PayloadCodec.ForTag, _forValue);
        }

        _burst.CalibrationStation = 0;
        if (includeTransmit && TryWriteTransmit(out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.TransmitTag, _transmitItemValue);
        }

        if (includeCalibration && OwesCalibration(dest))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.CalibrationTag, _calibrationOwed[dest].Value.AsMemory());
            _burst.CalibrationStation = dest;
        }

        if (canTune && TryWriteTune(dest, actualOffset, format, out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(DriveTuningCodec.TuneTag, _tuneItemValue);
        }

        if (includeLead && leadDue is byte lead)
        {
            WriteLead(dest, lead);
            _addressItems[itemCount++] = new ExtensionItem(LeadTag, _leadItemValue);
        }

        int? toldBefore = null;
        if (!everyone && Trace is not null && _link.TryGetNeighbour(dest, out LinkNeighbour? toldNeighbour) && toldNeighbour is not null)
        {
            toldBefore = toldNeighbour.Told;
        }

        PayloadPrelude? prelude = everyone ? null : new PayloadPrelude(wanted, _link.ReportFor(dest), false, wanted ? CapabilityForPrelude : null);
        if (prelude is { Recommended: int recommendedNow } && Trace is not null && (recommendedNow != toldBefore || _unsaidTold[dest] is not null || _owedSlots[dest] is { Active: true, Kind: OwedKind.Drop }))
        {
            // Said when the burst goes on air, not now: a burst built and then taken back has told nobody anything.
            // The rules count a station as told the moment a drop falls owed, so one that rides here is news too.
            _unsaidTold[dest] = recommendedNow;
        }

        if (prelude is { Recommended: not null })
        {
            // The recommendation rides on this burst, so the station has told them: a lone report owed for a drop or a request is not needed (a failed one always goes alone).
            DropCoveredReport(dest);
        }

        if (!everyone)
        {
            RaiseLinkState(dest, now); // what this station has told them may have changed
        }

        int length = PayloadCodec.Pack(prelude, _addressItems.AsSpan(0, itemCount), _pack.AsSpan(0, _burst.Items.Count), _payload);
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        if (trial && symbols > DriveTrialMaxSymbols)
        {
            // A trial is one short burst: a long one would put host data at an untested drive and meet more of the path.
            actualOffset = 0;
            trial = false;
            if (canTune && _link.TryGetNeighbour(dest, out LinkNeighbour? tuned) && tuned is not null)
            {
                int? advised = _link.DriveAdviceFor(dest);
                _tuneItemValue[0] = DriveTuningCodec.Encode(0, advised ?? DriveTuningCodec.NoAdvice);
                tuned.TuneSentAdvice = advised ?? -1;
                tuned.TuneBurstsSinceSent = 0;
            }
        }

        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        bool probe = !everyone && SetProbe(dest, now);
        BurstHeader header = BurstHeader.Data(_number, dest, format, symbols, number) with { ProbeFollows = probe };
        _renderer.LeadSamples = LeadFor(dest);
        int total = _renderer.SamplesFor(format, symbols, probe);
        float[] audio = RentAudio(total);
        _renderer.DriveOffsetDb = actualOffset;
        ClampRenderer(format, out _burstHeldTo);
        _renderer.RenderData(header, _payload.AsSpan(0, length), audio);
        Array.Clear(_pack, 0, _burst.Items.Count);
        if (dest != 0)
        {
            _lastDriveOffset[dest] = actualOffset;
            if (canTune)
            {
                _link.NoteSent(dest, format, actualOffset, trial, now);
            }
        }

        _burst.Built = true;
        _burst.Dest = dest;
        _burst.Queue = q;
        _burst.Format = format;
        _burst.BurstNumber = number;
        _burst.AskedReport = !everyone && wanted;
        _burst.Probe = probe;
        _burst.Started = false;
        _burst.Audio = audio;
        _burst.Length = total;
        request.Samples = audio.AsMemory(0, total);
        _served++;
        q.LastServed = _served;
        AfterRemoval(q);
        return true;
    }

    /// <summary>
    /// Builds a drive trial: a data burst to one station with no datagrams, an announcement-like block naming the
    /// address it is for, and the Tune item. It is the existing burst kind that already carries the Tune item and a
    /// prelude, so no on-air addition is needed; a failed trial costs airtime, never a datagram. The queue is left for
    /// the next grant.
    /// </summary>
    private bool BuildTrial(AddressQueue q, ChannelAccess.Request request, int dest, int format, int actualOffset, double now)
    {
        bool wanted = false;
        PayloadCodec.WriteRun(q.Key, 0, 0, _fromValue);
        int itemCount = 0;
        _addressItems[itemCount++] = new ExtensionItem(PayloadCodec.FromTag, _fromValue.AsMemory(0, PayloadCodec.RunBytes));
        if (TryWriteTune(dest, actualOffset, format, out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(DriveTuningCodec.TuneTag, _tuneItemValue);
        }

        var prelude = new PayloadPrelude(wanted, _link.ReportFor(dest), false, wanted ? CapabilityForPrelude : null);
        int length = PayloadCodec.Pack(prelude, _addressItems.AsSpan(0, itemCount), default, _payload);
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        var header = BurstHeader.Data(_number, dest, format, symbols, number);
        _renderer!.LeadSamples = LeadFor(dest);
        int total = _renderer.SamplesFor(format, symbols);
        float[] audio = RentAudio(total);
        _renderer.DriveOffsetDb = actualOffset;
        ClampRenderer(format, out _burstHeldTo);
        _renderer.RenderData(header, _payload.AsSpan(0, length), audio);

        _burst.Built = true;
        _burst.Dest = dest;
        _burst.Queue = q;
        _burst.Format = format;
        _burst.BurstNumber = number;
        _burst.AskedReport = false;
        _burst.Probe = false;
        _burst.Started = false;
        _burst.CalibrationStation = 0;
        _burst.Items.Clear();
        _burst.Audio = audio;
        _burst.Length = total;
        request.Samples = audio.AsMemory(0, total);
        _lastDriveOffset[dest] = actualOffset;
        TrialBursts++;
        _link.NoteSent(dest, format, actualOffset, true, now);
        return true;
    }


    private float[] RentAudio(int samples)
    {
        if (_freeAudio.Count > 0)
        {
            float[] audio = _freeAudio.Pop();
            if (audio.Length >= samples)
            {
                return audio;
            }
        }

        return new float[Math.Max(samples, 32768)];
    }

    // ---- bookkeeping when the audio layer starts and ends the burst ----

    private void OnDataBurstStarted(long sampleIndex)
    {
        if (!_burst.Built || _burst.Started)
        {
            return;
        }

        _burst.Started = true;
        _burst.StartedAt = sampleIndex;
        if (_burst.CalibrationStation != 0)
        {
            // The Calibration item is on the air: the sender no longer owes it.
            _calibrationOwed.Remove(_burst.CalibrationStation);
            _burst.CalibrationStation = 0;
            EnsureCalibrationRequest();
        }

        if (_burst.Dest != 0 && _unsaidTold[_burst.Dest] is int unsaid)
        {
            _unsaidTold[_burst.Dest] = null;
            if (WantsFlow())
            {
                Flow(TraceText.Told(StationName(_burst.Dest), StandardFormats.Rate(unsaid), false));
            }
        }

        if (WantsFlow())
        {
            AddressQueue sentTo = _burst.Queue!;
            string where = _burst.Dest != 0 ? StationName(_burst.Dest) : sentTo.Address.IsEveryone ? "everyone" : TraceText.EveryoneFor(DestText(sentTo.Address));
            Flow(TraceText.Sent(_burst.Items.Count, where, StandardFormats.Rate(_burst.Format), _burst.Length / (double)SampleRate, _burst.AskedReport));
        }

        if (_burst.Dest != 0)
        {
            if (_burst.Probe)
            {
                _link.ProbeSent(_burst.Dest, ClockSeconds(sampleIndex));
            }

            _link.Sent(_burst.Dest);
            NoteLeadBurstSent(_burst.Dest);
        }
    }

    private void OnDataBurstEnded(long sampleIndex)
    {
        if (!_burst.Built)
        {
            return;
        }

        NoteSentForLead(_burst.Dest, sampleIndex);

        if (_burst.Dest != 0)
        {
            RememberBurst(_burst.Dest, _burst.Queue!.Address, sampleIndex);
        }

        DataBurstSent?.Invoke(_burst.Dest, _burst.AskedReport, sampleIndex, _burst.Queue!.Address);
        double timeOut = ClockSeconds(sampleIndex);
        double airtime = (sampleIndex - _burst.StartedAt) / (double)SampleRate;
        if (_burst.Dest != 0)
        {
            ArmTurn(_burst.Dest, sampleIndex, _burst.Format, airtime);
        }

        (double waitTypical, double waitUpper) = ReplyWaitsForBurst(_burst.Dest, _burst.Format, airtime);
        double rate = StandardFormats.Rate(_burst.Format) * 1000.0;
        LinkAddress address = _burst.Queue!.Address;
        foreach (Pending p in _burst.Items)
        {
            Transmitted?.Invoke(new TransmittedEvent(p.Tag, address, _burst.BurstNumber, _burst.Format, rate, airtime, timeOut, waitTypical, waitUpper));
            Release(p);
        }

        _burst.Items.Clear();
        if (_burst.Audio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        if (_burst.AskedReport)
        {
            long wait = AnswerWaitSamples(_burst.Length);
            AddAnswerCheck(sampleIndex + wait, _burst.Dest, sampleIndex, 0, sampleIndex + (2 * wait));
            if (WantsDetail())
            {
                Detail(TraceText.AnswerWait(StationName(_burst.Dest), wait / (double)SampleRate));
            }
        }

        if (_burst.Dest != 0 && _queryPending[_burst.Dest])
        {
            // A failed or drop report was covered by this burst's prelude; the query that was waiting behind it follows, unless this burst asked for a report itself.
            _queryPending[_burst.Dest] = false;
            if (!_burst.AskedReport)
            {
                OweQuery(_burst.Dest, sampleIndex, _queryAttempt[_burst.Dest]);
            }
        }

        _burst.Audio = null;
        _burst.Built = false;
        _burst.Started = false;
        EnsureDataRequest();
    }

    /// <summary>A data burst has ended on air: the station number it went to (0 for everyone), whether it asked for a report, the sample it ended at and the address its datagrams were for. For tests: no host sees it.</summary>
    internal event Action<int, bool, long, LinkAddress>? DataBurstSent;

    /// <summary>A query was owed to a station: its number and the query number (1 for the first). For tests; the name is kept for the measurement scenarios that count unanswered events.</summary>
    internal event Action<int, int>? SilenceCounted;

    /// <summary>
    /// A header was read from <paramref name="sender"/>: a report for this station or a data burst addressed to it answers the wait for a report and clears any query owed; any other burst from it extends the wait, because the neighbour
    /// is busy and cannot answer yet. The extension is that burst's airtime, and a wait is never extended beyond twice what it was; a neighbour busy for as long again as the whole wait cannot answer, and the query is owed again.
    /// </summary>
    private void NoteHeardFrom(int sender, BurstKind kind, int destination, int airtime)
    {
        // Any header from the station is word from it: a path reported gone after its last query gave up is up again from this moment.
        if (_pathGone[sender])
        {
            _pathGone[sender] = false;
            RaiseLinkState(sender, ClockSeconds(SampleCount));
        }

        if (destination == _number && kind is BurstKind.Data or BurstKind.Report)
        {
            _answeredAt[sender] = SampleCount;
            if (kind == BurstKind.Report)
            {
                // A report answers a query. A data burst does only once its prelude is read and gives a recommendation (ApplyData): one that gives none, or does not decode, is word from the station but not a report.
                ClearQuery(sender);
            }

            return;
        }

        for (int i = 0; i < _answerChecks.Count; i++)
        {
            AnswerCheck check = _answerChecks[i];
            if (check.Dest != sender || _answeredAt[sender] > check.Ended)
            {
                continue;
            }

            long due = Math.Min(check.Due + airtime, check.Limit);
            if (due <= check.Due)
            {
                continue;
            }

            _answerChecks.RemoveAt(i);
            check.Due = due;
            int at = i;
            while (at > 0 && _answerChecks[at - 1].Due > due)
            {
                at--;
            }

            while (at < _answerChecks.Count && _answerChecks[at].Due <= due)
            {
                at++;
            }

            _answerChecks.Insert(at, check);
            RescheduleAnswerTimer();
            return;
        }
    }

    /// <summary>Adds an answer check in due order, so the timer can take the head.</summary>
    private void AddAnswerCheck(long due, int dest, long ended, int attempt, long limit)
    {
        int at = _answerChecks.Count;
        while (at > 0 && _answerChecks[at - 1].Due > due)
        {
            at--;
        }

        _answerChecks.Insert(at, new AnswerCheck { Due = due, Dest = dest, Ended = ended, Attempt = attempt, Limit = limit });
        RescheduleAnswerTimer();
    }

    private void RescheduleAnswerTimer()
    {
        if (_answerChecks.Count == 0)
        {
            return;
        }

        long due = _answerChecks[0].Due;
        if (_answerTimerAt == due)
        {
            return;
        }

        if (_answerTimerAt >= 0)
        {
            CancelTimer(_answerTimer);
        }

        _answerTimer = ScheduleAt(due, _onAnswerTimer);
        _answerTimerAt = due;
    }

    /// <summary>
    /// A burst that asked for a report ended one answer wait ago (<see cref="AnswerWaitSamples"/>), or a query ended one query wait ago: if no report for this station and no burst addressed to it was read since it ended, the station sends a query.
    /// "Read" is the clock at the header read, which is a frame boundary of the detector, so the same audio gives the same answer however it is cut into blocks. A query's wait doubles each time, up to <see cref="QueryWaitCeilingSamples"/>, with a spread of up to <see cref="QuerySpreadSamples"/>.
    /// </summary>
    private void OnAnswerTimer()
    {
        _answerTimerAt = -1;
        while (_answerChecks.Count > 0 && _answerChecks[0].Due <= SampleCount)
        {
            AnswerCheck check = _answerChecks[0];
            long due = check.Due;
            int dest = check.Dest;
            long ended = check.Ended;
            int attempt = check.Attempt;
            _answerChecks.RemoveAt(0);

            // A burst's wait is answered by any header addressed to this station; a query's only by a report, which clears the query and its wait with it.
            if (attempt == 0 ? _answeredAt[dest] > ended : _queryAttempt[dest] == 0)
            {
                if (WantsDetail())
                {
                    Detail(TraceText.AnswerInTime(StationName(dest)));
                }

                if (attempt > 0)
                {
                    ClearQuery(dest);
                }
            }
            else if (attempt > 0 && _answeredAt[dest] > ended && BurstUnappliedFrom(dest))
            {
                // A data burst from the station to this one has been read and not yet decoded: its prelude may be the answer. Look again shortly rather than ask over it.
                AddAnswerCheck(SampleCount + QueryRecheckSamples, dest, ended, attempt, Math.Max(check.Limit, SampleCount + QueryRecheckSamples));
            }
            else if (attempt >= QueryAttemptsMax)
            {
                // The query whose wait reached the ceiling went unanswered too: stop asking, and let the traffic held for the station go again.
                GiveUpQuery(dest);
                RaiseLinkState(dest, ClockSeconds(due));
            }
            else if (!QueriesSuspended)
            {
                // Nothing came back: ask with a query. The next wait doubles; nothing long goes to that station until it answers.
                if (attempt >= QueriesBeforeNarrowing)
                {
                    // A slow-keying neighbour's lead-in, which grows on lost answers, has had its chance: if this station asked the neighbour for an
                    // opening that has not been arriving, the last query recommends a narrower one.
                    NoteAnswersNotHeard(dest, ClockSeconds(due), null);
                }

                OweQuery(dest, due, attempt + 1);
                SilenceCounted?.Invoke(dest, attempt + 1);
                if (WantsFlow())
                {
                    Flow(TraceText.QueryUnanswered(StationName(dest), attempt + 1));
                }

                RaiseLinkState(dest, ClockSeconds(due));
            }
        }

        RescheduleAnswerTimer();
    }

    // ---- what the tests read ----

    /// <summary>Datagrams queued for a link address, not counting those in a burst.</summary>
    internal int QueuedFor(LinkAddress address) => FindQueue(address)?.Count ?? 0;

    /// <summary>Datagrams queued for every address, not counting those in a burst.</summary>
    internal int QueuedTotal => _queuedCount;

    /// <summary>The address's queue's airtime now at the format in use, seconds.</summary>
    internal double QueuedAirtimeFor(LinkAddress address)
    {
        if (FindQueue(address) is not { } q)
        {
            return 0;
        }

        double now = ClockSeconds(SampleCount);
        int number = address.IsEveryone ? 0 : LocatedAt(q.Key, now);
        return AirtimeOf(q, number, FormatFor(number, now));
    }

    /// <summary>True while a burst has been built and not finished: handed to the audio layer, on air, or withdrawn and waiting.</summary>
    internal bool BurstBuilt => _burst.Built;

    /// <summary>The next burst number the station will use.</summary>
    internal int NextBurstNumber => _burstNumber;

    /// <summary>The sample the earliest timer is due at, or null; the simulated channel cuts its blocks there.</summary>
    internal long? NextTimerDue => _timers.NextDue;

    /// <summary>Samples until the detector completes its next frame; the simulated channel cuts its blocks there.</summary>
    internal int SamplesToNextFrame => _detector.SamplesToNextFrame;
}
