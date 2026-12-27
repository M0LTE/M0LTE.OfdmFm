namespace M0LTE.OfdmFm;

// Step 6 of docs/station-design.md: the stations tell each other what the path supports, and the host is told when a burst it sent was heard and not decoded.
//
// What a verdict leaves behind. For each neighbour the station holds at most one report it owes and has not built yet (a slot, the newest verdict replacing the one before it), of one of three kinds:
//   Failed  a payload addressed to this station did not decode. Goes alone, as soon as the channel has been clear for the first slot's time, however late the verdict is (decoding takes time). Never cancelled by data.
//   Drop    a burst addressed to this station decoded and the recommendation for its sender fell below what the sender was last told. Rides on the host's answer when the host has one in the reply turn
//           (HoldDropReport), and goes alone when it has not; cancelled if data to that station carrying a recommendation goes first.
//   Asked   the burst decoded and its prelude said "report wanted". The recommendation rides on whatever the host sends back to that station; if nothing has gone by AskedReportWaitSamples after the burst's end, it goes alone.
// Nothing is owed for a burst addressed to everyone or to another station: the rules return no report for those and the station asks for none.
//
// One transmit request with the channel-access rules (class Report) stands for every owed report that is ready to go. When it is granted, the station picks the oldest ready one, decides what goes (the same moment a data burst's prelude
// is fixed, so ReportFor is called there, and for an asked report only there), renders it and hands it over. Like a data burst, a report once built is kept: if the request is withdrawn it is handed over again unchanged.

public sealed partial class Station
{
    /// <summary>
    /// How long a requested report ("report wanted" on a burst that decoded) waits for data going back to that station to ride on, from the end of the burst it answers: 1.5 s, in samples. The prototype's figure, kept fixed (the protocol says
    /// only "once the first slot has passed"; ordinary data goes 0.8 s after the channel was last busy, so it has the better part of a second to take the report). The wait is from the burst's end, not from the verdict, which is later by the decode time.
    /// </summary>
    internal const int AskedReportWaitSamples = 72000;

    private enum OwedKind : byte
    {
        Failed,
        Drop,
        Asked,

        /// <summary>A query: a report header with "report wanted" set, sent after a burst went unanswered.</summary>
        Query,

        /// <summary>The answer to a query: a report header with "report wanted" clear, carrying the recommendation.</summary>
        QueryAnswer,
    }

    private struct OwedSlot
    {
        public bool Active;
        public OwedKind Kind;
        public int? Format;
        public long BurstEnd;
        public long Due;
        public long Sequence;

        /// <summary>For a query: how many queries have been sent to this neighbour, so the next wait can double.</summary>
        public int Attempt;

        /// <summary>For a failed report: whether the failure is not held against the path.</summary>
        public bool NotHeld;

        /// <summary>For the trace: how the station was named when the report fell owed, so that every line about this report names it the same way.</summary>
        public string? Name;
    }

    /// <summary>The lone report the station has built and not finished with: handed to the audio layer, on air, or withdrawn and waiting to be handed over again.</summary>
    private sealed class BuiltReport
    {
        public bool Built;
        public bool Started;
        public int Dest;

        /// <summary>A probe follows it.</summary>
        public bool Probe;
        public OwedKind Kind;
        public int Recommended;
        public long Since;

        /// <summary>For a query: how many queries have been sent to this neighbour.</summary>
        public int Attempt;

        /// <summary>For the trace: the name the report was owed under.</summary>
        public string? Name;

        /// <summary>True when the burst is an announcement (a data burst with no datagrams), not a lone report.</summary>
        public bool Announcement;

        /// <summary>The station its Calibration item is for, when it carries one; 0 otherwise.</summary>
        public int CalibrationStation;

        /// <summary>For an announcement: the key of the address it tells.</summary>
        public uint AnnounceKey;
        public float[]? Audio;
        public int Length;
    }

    /// <summary>The latest burst sent to a station: the address it was for, the tags of its datagrams and the sample it ended at (the audio layer's report). What a "failed" report from that station can be about.</summary>
    private sealed class SentRecord
    {
        public LinkAddress Address;
        public readonly List<HostTag> Tags = [];
        public long EndedAt = -1;
    }

    private readonly OwedSlot[] _owedSlots = new OwedSlot[64];
    private readonly BuiltReport _report = new();
    private readonly SentRecord?[] _sent = new SentRecord?[64];
    private ChannelAccess.Request? _reportRequest;
    private Action _onAskedTimer = null!;
    private TimerHandle _askedTimer;
    private long _askedTimerAt = -1;
    private long _owedSequence;

    /// <summary>Per neighbour: how many queries have been sent since it was last heard. Zero means no query is in progress.</summary>
    private readonly int[] _queryAttempt = new int[64];

    /// <summary>Per neighbour: whether a query has actually gone on air since it was last heard.</summary>
    private readonly bool[] _querySent = new bool[64];

    /// <summary>Per neighbour: a query is owed as soon as the failed or drop report already owed to it has gone, so that neither is lost.</summary>
    private readonly bool[] _queryPending = new bool[64];

    /// <summary>Per neighbour: the last query gave up unanswered, so the path is reported gone until the station is heard again. Cleared when a header from it is read and when what is known of it is forgotten.</summary>
    private readonly bool[] _pathGone = new bool[64];

    /// <summary>
    /// The most queries sent to a neighbour in a row before the station stops asking and sends its traffic again (packet-net/pdn-soundmodem#998): 6, the query whose wait first reaches the 60 s ceiling (2, 4, 8, 16, 32, then 60 s).
    /// The design makes the ceiling what keeps a path that has gone from being queried for ever, so the ceiling's wait is the last. A dead path costs six header-only bursts over about two minutes and then nothing until the host sends again;
    /// an older station that ignores the query bit has its traffic held for those two minutes and not until its address is forgotten.
    /// </summary>
    internal const int QueryAttemptsMax = 6;

    /// <summary>
    /// How many queries in a row go unanswered before an opening that has not been arriving is given up; the query after them opens a step narrower. The whole of that choice is this number
    /// (M0LTE.OfdmFm#152, #166). It is every query but the last, because lost answers are also how a neighbour whose radio keys up slowly learns to lengthen its lead-in, and that is to be tried first.
    /// </summary>
    internal const int QueriesBeforeNarrowing = QueryAttemptsMax - 1;

    /// <summary>For a test: whether a query to station <paramref name="who"/> is in progress, which holds the datagrams for it in the queue.</summary>
    internal bool QueryOutstanding(int who) => _queryAttempt[who] > 0;

    /// <summary>
    /// A test's seam: while set, a burst that goes unanswered owes no query and counts no silence, so that a test of sending or access is not disturbed by the adaptation. Not for a host, which cannot switch the query off.
    /// </summary>
    internal bool QueriesSuspended { get; set; }

    /// <summary>
    /// A test's seam: an older receiver that does not know the query bit reads a query as an ordinary report, ignores the bit and does not answer it. Not for a host: a host runs the station's own code, which knows it.
    /// </summary>
    internal bool IgnoresQueries { get; set; }

    /// <summary>Queries sent and answered, for the tests.</summary>
    internal long QueriesSent { get; private set; }

    internal long QueriesAnswered { get; private set; }

    /// <summary>The on-air number of the station the burst whose <see cref="ModemSent"/> is being raised is for (0 for everyone). For tests: no host sees it.</summary>
    internal int ModemSentTo { get; private set; }

    /// <summary>For a report, the end of the burst it answers, in samples read from that burst's header; 0 for any other burst. For tests: no host sees it.</summary>
    internal long ModemSentSince { get; private set; }

    private void InitialiseReports() => _onAskedTimer = OnAskedTimer;

    /// <summary>An announcement owed: the station that sent a burst to everyone for one of this station's own addresses, the key of that address, and when it goes alone if nothing carries it first.</summary>
    private readonly record struct Announcement(int Station, uint Key, long Due);

    private readonly List<Announcement> _announcements = [];

    /// <summary>
    /// A burst to everyone for one of this station's own addresses has been decoded (it ended at <paramref name="burstEnd"/>): owe its sender an announcement of where the address lives, a data burst with no datagrams and a From run of count 0.
    /// It rides on data if it can: a data burst built for that station within <see cref="AskedReportWaitSamples"/> whose From runs include the key covers it. Otherwise it goes alone when that wait runs out. One is owed for each (station, key), and a later burst asking again does not put the wait back.
    /// </summary>
    private void OweAnnouncement(int station, uint key, long burstEnd)
    {
        var owed = new Announcement(station, key, burstEnd + AskedReportWaitSamples);
        for (int i = 0; i < _announcements.Count; i++)
        {
            if (_announcements[i].Station == station && _announcements[i].Key == key)
            {
                // The wait runs from the first burst that asked. Starting it again on every one would hold the announcement back for as long as a sender has datagrams queued, since its next burst can start inside the wait.
                _announcements[i] = owed with { Due = Math.Min(_announcements[i].Due, owed.Due) };
                RequestReportCheck();
                return;
            }
        }

        _announcements.Add(owed);
        RequestReportCheck();
    }

    /// <summary>A data burst is being built for station <paramref name="dest"/>: an announcement owed to it whose key is in the burst's From runs is covered and is not sent.</summary>
    private void CoverAnnouncements(int dest)
    {
        for (int i = _announcements.Count - 1; i >= 0; i--)
        {
            if (_announcements[i].Station != dest)
            {
                continue;
            }

            foreach (Pending p in _burst.Items)
            {
                if (p.From == _announcements[i].Key)
                {
                    if (WantsDetail())
                    {
                        Detail(TraceText.AnnouncementCovered(AddressText(_announcements[i].Key), StationName(dest)));
                    }

                    _announcements.RemoveAt(i);
                    ReportsCovered++;
                    break;
                }
            }
        }
    }

    /// <summary>The announcement that is due and has waited longest, or -1.</summary>
    private int NextAnnouncement()
    {
        int best = -1;
        for (int i = 0; i < _announcements.Count; i++)
        {
            if (_announcements[i].Due <= SampleCount && (best < 0 || _announcements[i].Due < _announcements[best].Due))
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>Announcements owed and not yet sent, for a test.</summary>
    internal int AnnouncementsOwed => _announcements.Count;

    /// <summary>
    /// Reports owed to neighbours that have not yet gone on air (a failure or a drop; a requested report is not listed), by neighbour, the newest for each, the one built and waiting for the audio layer included.
    /// </summary>
    internal IReadOnlyList<OwedReport> OwedReports
    {
        get
        {
            var list = new List<OwedReport>();
            for (int who = 1; who < _owedSlots.Length; who++)
            {
                OwedSlot slot = _owedSlots[who];
                if (slot.Active && slot.Kind != OwedKind.Asked)
                {
                    list.Add(new OwedReport(who, new LinkReport(slot.Format, slot.Kind == OwedKind.Failed), slot.BurstEnd));
                }
            }

            if (_report.Built && !_report.Started && !_report.Announcement && _report.Kind != OwedKind.Asked)
            {
                list.Add(new OwedReport(_report.Dest, new LinkReport(_report.Recommended, _report.Kind == OwedKind.Failed), _report.Since));
            }

            list.Sort((a, b) => a.Station.CompareTo(b.Station));
            return list;
        }
    }

    /// <summary>Requested reports waiting for data to ride on or for their time to run out.</summary>
    internal int AskedReportsOwed
    {
        get
        {
            int count = 0;
            foreach (OwedSlot slot in _owedSlots)
            {
                if (slot.Active && slot.Kind == OwedKind.Asked)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Lone reports built so far (each one handed to the audio layer at least once).</summary>
    internal long ReportsBuilt { get; private set; }

    /// <summary>How many reports of each kind a verdict has owed, for the tests: failed, drop, requested.</summary>
    internal (long Failed, long Drop, long Asked) ReportsOwedCount => (_owedFailed, _owedDrop, _owedAsked);

    /// <summary>Reports owed and then not sent alone because data going to that station carried the recommendation (drop or requested), or because the host's expedited datagram took the slot.</summary>
    internal long ReportsCovered { get; private set; }

    private long _owedFailed;
    private long _owedDrop;
    private long _owedAsked;
    private long _owedQuery;
    private long _owedQueryAnswer;

    // ---- what a verdict owes ----

    /// <summary>
    /// A burst addressed to this station has been judged. <paramref name="owed"/> is what the rules returned (a report "failed" or "drop"); <paramref name="asked"/> is true when the burst decoded and its prelude said "report wanted".
    /// A newer report owed replaces an unsent older one for the same station; a requested report is owed only if nothing else is. <paramref name="delivered"/>: the burst carried datagrams, which the host has just been handed.
    /// </summary>
    private void NoteVerdict(int sender, long burstEnd, LinkReport? owed, bool asked, bool decoded, bool delivered = false)
    {
        if (Callsign is null)
        {
            // A listener only: nothing is owed, so nothing stale goes out once an identity is set.
            return;
        }

        if (decoded && owed is null && _owedSlots[sender] is { Active: true, Kind: OwedKind.Failed })
        {
            // The failed bit says "your last burst reached me and I could not decode it". A later burst from the same station has now decoded, so the last one did not fail: the report that goes is the recommendation alone, as a drop is.
            // Sent as failed, the sender's hint would name the burst that arrived and not the one that did not.
            _owedSlots[sender].Kind = OwedKind.Drop;
            _owedFailed--;
            _owedDrop++;
            HoldDropReport(sender, delivered);
        }

        if (owed is { } report)
        {
            if (report.Format is null)
            {
                // The rules have nothing to recommend yet: "the modem sends nothing".
                return;
            }

            Put(sender, report.Failed ? OwedKind.Failed : OwedKind.Drop, report.Format, burstEnd, burstEnd);
            _owedSlots[sender].NotHeld = report.NotHeld;
            if (Trace is not null)
            {
                _owedSlots[sender].Name = StationName(sender);
                if (WantsDetail())
                {
                    Detail(TraceText.OwingReport(_owedSlots[sender].Name!, report.Failed ? TraceWords.OweFailed : TraceWords.OweWorse));
                }
            }

            if (!report.Failed)
            {
                HoldDropReport(sender, delivered);
            }
        }
        else if (asked && _link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb?.Recommended is not null)
        {
            // Peeked, not taken: ReportFor marks the station as told, which is for the moment the recommendation goes on the air.
            if (_owedSlots[sender].Active)
            {
                return;
            }

            Put(sender, OwedKind.Asked, null, burstEnd, burstEnd + AskedReportWaitSamples);
            if (Trace is not null)
            {
                _owedSlots[sender].Name = StationName(sender);
                if (WantsDetail())
                {
                    Detail(TraceText.OwingReport(_owedSlots[sender].Name!, TraceWords.OweAsked));
                }
            }
        }
        else
        {
            return;
        }

        RequestReportCheck();
    }

    /// <summary>
    /// A drop report has just fallen owed to <paramref name="who"/>. An answer in the reply turn carries the same news in its prelude, and a lone report in front of it costs that answer the turn, so the report waits for one: for the
    /// data already queued, or, when the host has just been handed datagrams (<paramref name="delivered"/>), for as long as an answer already queued would wait for the host to add to it. With neither it goes in the first slot.
    /// </summary>
    private void HoldDropReport(int who, bool delivered)
    {
        if (KeepDropReportForReply(who))
        {
            return;
        }

        ref OwedSlot slot = ref _owedSlots[who];
        slot.Due = delivered ? Math.Min(SampleCount + ReplySettleAfterDelivery, ReplyTurnEnd(who)) : SampleCount;
        if (slot.Due > SampleCount && WantsDetail())
        {
            Detail(TraceText.HoldingReply(slot.Name ?? StationName(who), (slot.Due - SampleCount) / (double)SampleRate));
        }
    }

    /// <summary>
    /// Leaves a drop report owed to <paramref name="who"/> to the data queued for that station while the reply turn lasts. The data goes straight on by the end of the turn at the latest; the report is due the sample after, for when
    /// something stopped it. False when there is no such report, no such data, or no turn left.
    /// </summary>
    private bool KeepDropReportForReply(int who)
    {
        ref OwedSlot slot = ref _owedSlots[who];
        if (slot is not { Active: true, Kind: OwedKind.Drop } || SampleCount > ReplyTurnEnd(who) || !HasQueuedAt(who, expeditedOnly: false))
        {
            return false;
        }

        slot.Due = ReplyTurnEnd(who) + 1;
        return true;
    }

    /// <summary>
    /// A burst that asked for a report went unanswered: owe a query to that station, a report header with "report wanted" set. <paramref name="attempt"/> counts the queries already sent, so the next wait doubles.
    /// A query replaces an older query owed to the same station. A failed or drop report already owed to it goes first (it is the hint the sender is owed), and the query follows it.
    /// </summary>
    private void OweQuery(int who, long burstEnd, int attempt)
    {
        if (QueriesSuspended)
        {
            return;
        }

        _queryAttempt[who] = attempt;
        if (_owedSlots[who] is { Active: true, Kind: OwedKind.Failed or OwedKind.Drop })
        {
            _queryPending[who] = true;
            RaiseLinkState(who, ClockSeconds(SampleCount));
            return;
        }

        _queryPending[who] = false;
        Put(who, OwedKind.Query, null, burstEnd, burstEnd, attempt);
        if (Trace is not null)
        {
            _owedSlots[who].Name = StationName(who);
            if (WantsDetail())
            {
                Detail(TraceText.OwingQuery(_owedSlots[who].Name!, attempt));
            }
        }

        RequestReportCheck();
        RaiseLinkState(who, ClockSeconds(SampleCount));
    }

    /// <summary>A query was received and addressed to this station: owe the sender a report in the first slot, as for any burst that asks for one.</summary>
    private void OweQueryAnswer(int who, long burstEnd)
    {
        if (_owedSlots[who] is { Active: true, Kind: OwedKind.Failed or OwedKind.Drop })
        {
            // A failed or drop report already owed says more than the answer would, and carries the recommendation. It answers the query itself.
            return;
        }

        Put(who, OwedKind.QueryAnswer, null, burstEnd, burstEnd);
        if (Trace is not null)
        {
            _owedSlots[who].Name = StationName(who);
            if (WantsDetail())
            {
                Detail(TraceText.OwingReport(_owedSlots[who].Name!, TraceWords.OweQueryAnswer));
            }
        }

        RequestReportCheck();
    }

    /// <summary>A report from the station was heard (a lone report, or a prelude that gave a recommendation): it has answered, so no query is owed and the next one starts from the first wait again.</summary>
    private void ClearQuery(int who)
    {
        if (_queryAttempt[who] == 0)
        {
            return;
        }

        bool sent = _querySent[who];
        ResetQuery(who);
        if (sent)
        {
            QueriesAnswered++;
            if (WantsFlow())
            {
                Flow(TraceText.QueryAnswered(StationName(who)));
            }
        }

        EnsureDataRequest();
        RaiseLinkState(who, ClockSeconds(SampleCount));
    }

    /// <summary>
    /// Ends any query to station <paramref name="who"/>: answered, given up after <see cref="QueryAttemptsMax"/>, or the station forgotten. Nothing more is owed or awaited for it, and the datagrams held for it may go again.
    /// </summary>
    private void ResetQuery(int who)
    {
        _queryAttempt[who] = 0;
        _queryPending[who] = false;
        _querySent[who] = false;
        _pathGone[who] = false;
        for (int i = _answerChecks.Count - 1; i >= 0; i--)
        {
            if (_answerChecks[i].Dest == who && _answerChecks[i].Attempt > 0)
            {
                _answerChecks.RemoveAt(i);
            }
        }

        if (_owedSlots[who] is { Active: true, Kind: OwedKind.Query })
        {
            _owedSlots[who].Active = false;
            EnsureReportRequest();
        }
    }

    /// <summary>The query to <paramref name="who"/> went unanswered <see cref="QueryAttemptsMax"/> times: stop asking and let its datagrams go again, at the format the rules choose.</summary>
    private void GiveUpQuery(int who)
    {
        ResetQuery(who);
        _pathGone[who] = true;
        if (WantsFlow())
        {
            Flow(TraceText.QueryGaveUp(StationName(who), QueryAttemptsMax));
        }

        EnsureDataRequest();
        RaiseLinkState(who, ClockSeconds(SampleCount));
    }

    private bool _applyingResults;
    private bool _reportCheckDeferred;

    /// <summary>
    /// A verdict has owed something. While results are being applied the request with the channel-access rules waits until all of them are: a channel that is clear grants it at once, the report would be built before the verdict of a later burst
    /// from the same station, and could not take that burst into account (a failed report about an older burst, sent when a newer one had decoded).
    /// </summary>
    private void RequestReportCheck()
    {
        if (_applyingResults)
        {
            _reportCheckDeferred = true;
        }
        else
        {
            EnsureReportRequest();
        }
    }

    private void Put(int who, OwedKind kind, int? format, long burstEnd, long due, int attempt = 0)
    {
        switch (kind)
        {
            case OwedKind.Failed:
                _owedFailed++;
                break;
            case OwedKind.Drop:
                _owedDrop++;
                break;
            case OwedKind.Query:
                _owedQuery++;
                break;
            case OwedKind.QueryAnswer:
                _owedQueryAnswer++;
                break;
            default:
                _owedAsked++;
                break;
        }

        _owedSlots[who] = new OwedSlot { Active = true, Kind = kind, Format = format, BurstEnd = burstEnd, Due = due, Sequence = _owedSequence++, Attempt = attempt };
    }

    /// <summary>A data burst to <paramref name="dest"/> carries the recommendation in its prelude: a report owed for a drop or a request is covered. A failed one is not (it always goes alone), and a query is not (it asks for a report, which a data burst may not do).</summary>
    private void DropCoveredReport(int dest)
    {
        if (_owedSlots[dest] is { Active: true, Kind: not (OwedKind.Failed or OwedKind.Query) })
        {
            _owedSlots[dest].Active = false;
            ReportsCovered++;
            if (WantsDetail())
            {
                Detail(TraceText.ReportCovered(_owedSlots[dest].Name ?? StationName(dest)));
            }
        }
    }

    /// <summary>
    /// Whether an owed report may go now. A failed report waits while a burst from the same station, known by its header, has not had its result applied: the failed bit says "your last burst reached me and I could not decode it",
    /// and if that later burst decodes the report must go as a drop (<see cref="NoteVerdict"/>). Sent before, the sender's hint would name the burst that arrived. The result is applied up to a frame after the burst's end.
    /// Every other kind waits until it is due; a failed one never waits for the host.
    /// </summary>
    private bool IsReady(int who, in OwedSlot slot) =>
        slot.Active
        && (slot.Kind == OwedKind.Failed || slot.Due <= SampleCount)
        && (slot.Kind != OwedKind.Failed || !BurstUnappliedFrom(who));

    /// <summary>True while a burst from station <paramref name="who"/> is known and its result not yet applied.</summary>
    private bool BurstUnappliedFrom(int who)
    {
        foreach (BurstRecord r in _bursts)
        {
            if (r.Header.Sender == who)
            {
                return true;
            }
        }

        return false;
    }

    private int NextReady()
    {
        int best = -1;
        for (int who = 1; who < _owedSlots.Length; who++)
        {
            if (IsReady(who, _owedSlots[who]) && (best < 0 || _owedSlots[who].Sequence < _owedSlots[best].Sequence))
            {
                best = who;
            }
        }

        return best;
    }

    // ---- the request with the channel-access rules ----

    /// <summary>Keeps the one request that stands for the reports ready to go: made when one is ready and none is outstanding, taken away if none is left, and the timer for the next requested or held report set.</summary>
    private void EnsureReportRequest()
    {
        bool ready = NextReady() >= 0 || NextAnnouncement() >= 0;
        ChannelAccess.Request? request = _reportRequest;
        if (request is null)
        {
            if (ready)
            {
                _reportRequest = new ChannelAccess.Request();
                _access.Enqueue(_reportRequest, TransmitClass.Report);
            }
        }
        else if (request.State == ChannelAccess.RequestState.Done)
        {
            if (ready)
            {
                _access.Enqueue(request, TransmitClass.Report);
            }
        }
        else if (request.State == ChannelAccess.RequestState.Waiting && !_report.Built && !ready)
        {
            _access.Remove(request);
        }

        ScheduleAskedTimer();
    }

    private void ScheduleAskedTimer()
    {
        long due = long.MaxValue;
        foreach (OwedSlot slot in _owedSlots)
        {
            if (slot is { Active: true, Kind: OwedKind.Asked or OwedKind.Drop } && slot.Due > SampleCount && slot.Due < due)
            {
                due = slot.Due;
            }
        }

        foreach (Announcement a in _announcements)
        {
            if (a.Due > SampleCount && a.Due < due)
            {
                due = a.Due;
            }
        }

        if (due == long.MaxValue)
        {
            if (_askedTimerAt >= 0)
            {
                CancelTimer(_askedTimer);
                _askedTimerAt = -1;
            }

            return;
        }

        if (_askedTimerAt == due)
        {
            return;
        }

        if (_askedTimerAt >= 0)
        {
            CancelTimer(_askedTimer);
        }

        _askedTimer = ScheduleAt(due, _onAskedTimer);
        _askedTimerAt = due;
    }

    private void OnAskedTimer()
    {
        _askedTimerAt = -1;
        EnsureReportRequest();
    }

    /// <summary>
    /// The request has been granted and the channel is free: decide which report goes and build it. A drop or a requested report is not sent alone if the host has an expedited datagram queued for that station, which goes in this slot
    /// and carries the recommendation in its prelude (the data goes first). Returns false when nothing is left to send.
    /// </summary>
    private bool PrepareReport(ChannelAccess.Request request)
    {
        if (_report.Built)
        {
            return true;
        }

        for (;;)
        {
            int dest = NextReady();
            if (dest < 0)
            {
                return BuildAnnouncement(request);
            }

            if (_owedSlots[dest].Kind is not (OwedKind.Failed or OwedKind.Query or OwedKind.QueryAnswer) && HasQueuedAt(dest, expeditedOnly: true))
            {
                _owedSlots[dest].Active = false;
                ReportsCovered++;
                if (WantsDetail())
                {
                    Detail(TraceText.ReportCovered(_owedSlots[dest].Name ?? StationName(dest)));
                }

                continue;
            }

            if (BuildReport(dest, request))
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Builds the lone report for <paramref name="dest"/>. It opens the way this station's own data to that station would and at the same drive: the format <c>Choose</c> gives now (it changes nothing but the forgetting of a neighbour
    /// unheard for ten minutes, and this one has just been heard), its opening and its drive. The recommendation is the one the rules returned with the verdict (they have recorded it as told), or for a requested report whatever
    /// <c>ReportFor</c> gives now, which is when it records the station as told.
    /// </summary>
    private bool BuildReport(int dest, ChannelAccess.Request request)
    {
        OwedSlot slot = _owedSlots[dest];
        _owedSlots[dest].Active = false;
        double now = ClockSeconds(SampleCount);
        LinkChoice choice = _link.Choose(dest, now);
        bool takesNow = slot.Kind is OwedKind.Asked or OwedKind.Query or OwedKind.QueryAnswer;
        int? recommended = takesNow ? _link.ReportFor(dest) : slot.Format;
        if (recommended is not int format)
        {
            if (slot.Kind is not (OwedKind.Query or OwedKind.QueryAnswer))
            {
                return false;
            }

            // A query or its answer must go out even when this station has nothing to recommend yet (it has never decoded a burst from the neighbour). The receiver takes the format field as a measurement, so it carries the
            // first-contact format, the most robust: the format this station would send at describes the other direction and nobody has measured this one (packet-net/pdn-soundmodem#998).
            format = StandardFormats.FirstContact;
        }

        RaiseLinkState(dest, now); // what this station has told them may have changed

        // The last query before giving up opens a step narrower: the neighbour may not be finding the opening the data uses (M0LTE.OfdmFm#152).
        int sendFormat = slot.Kind == OwedKind.Query ? _link.QueryFormat(choice.Format, slot.Attempt) : choice.Format;
        FormatSpec spec = StandardFormats.Describe(sendFormat);
        _renderer ??= NewRenderer();
        NoteCapOnce();
        byte? leadNotice = slot.Kind == OwedKind.Asked ? LeadNoticeDue(dest) : null;
        _renderer.LeadSamples = LeadFor(dest);
        bool probe = leadNotice is null && SetProbe(dest, now); // that one goes as a data burst
        int total = _renderer.ReportSamples(spec.Opening, probe);
        float[] audio = RentAudio(total);
        BurstHeader header = slot.Kind == OwedKind.Query
            ? BurstHeader.Query(_number, dest, format)
            : BurstHeader.Report(_number, dest, format, slot.Kind == OwedKind.Failed, slot.NotHeld);
        header = header with { ProbeFollows = probe };
        _report.Probe = probe;
        _renderer.DriveOffsetDb = 0;
        if (leadNotice is byte lead)
        {
            // The report they asked for goes as a data burst with no datagrams, so that it can carry the Lead item: the start of their bursts is not arriving and nothing of this
            // station's own is going their way to tell them (M0LTE.OfdmFm#133). The prelude carries the recommendation, as any data burst's does, so it is the report as well.
            WriteLead(dest, lead);
            _addressItems[0] = new ExtensionItem(LeadTag, _leadItemValue);
            int length = PayloadCodec.Pack(new PayloadPrelude(false, format, false, null), _addressItems.AsSpan(0, 1), default, _payload);
            int symbols = PayloadCodec.SymbolsFor(choice.Format, length)!.Value;
            int number = _burstNumber;
            _burstNumber = (_burstNumber + 1) & 15;
            total = _renderer.SamplesFor(choice.Format, symbols);
            _freeAudio.Push(audio);
            audio = RentAudio(total);
            ClampRenderer(choice.Format, out _reportHeldTo);
            _renderer.RenderData(BurstHeader.Data(_number, dest, choice.Format, symbols, number), _payload.AsSpan(0, length), audio);
            LeadNoticesSent++;
        }
        else
        {
            ClampRenderer(sendFormat, out _reportHeldTo);
            _renderer.RenderReport(header, spec.Opening, spec.DriveDb, audio);
        }

        _report.Built = true;
        _report.Started = false;
        _report.Announcement = false;
        _report.Dest = dest;
        _report.Kind = slot.Kind;
        _report.Recommended = format;
        _report.Since = slot.BurstEnd;
        _report.Name = slot.Name;
        _report.Attempt = slot.Attempt;
        _report.Audio = audio;
        _report.Length = total;
        ReportsBuilt++;
        request.Samples = audio.AsMemory(0, total);
        request.Modem = new ModemSentEvent(ModemSentKind.Report, sendFormat);
        return true;
    }

    /// <summary>
    /// Bursts from <paramref name="who"/> to this station are not arriving (queries of this station's went unanswered, or a narrowed one came from them, opening as <paramref name="queryOpening"/>).
    /// The rules bar the opening this station asked them for if it has not been found from them lately, and the trace says so.
    /// </summary>
    private void NoteAnswersNotHeard(int who, double now, FormatOpening? queryOpening)
    {
        if (!_link.AnswersNotHeard(who, now, queryOpening))
        {
            return;
        }

        if (WantsFlow() && _link.TryGetNeighbour(who, out LinkNeighbour? nb) && nb is { Recommended: int format })
        {
            Flow(TraceText.OpeningBarred(StationName(who), nb.OpeningsLeftOut == 1, StandardFormats.Rate(format)));
        }

        RaiseLinkState(who, now);
    }

    /// <summary>
    /// Builds the announcement that is due: a data burst to the station that asked, with the recommendation for it in the prelude if there is one, "report wanted" not set, a From item of one run with the address's key, a protocol byte of 0 and a count of 0,
    /// and no datagrams, at the format the rules choose for that station. Returns false when none is due after all.
    /// </summary>
    private bool BuildAnnouncement(ChannelAccess.Request request)
    {
        int i = NextAnnouncement();
        if (i < 0)
        {
            return false;
        }

        Announcement a = _announcements[i];
        _announcements.RemoveAt(i);
        double now = ClockSeconds(SampleCount);
        int format = _link.Choose(a.Station, now).Format;
        int? recommended = _link.ReportFor(a.Station);
        PayloadCodec.WriteRun(a.Key, 0, 0, _fromValue);
        int itemCount = 0;
        _addressItems[itemCount++] = new ExtensionItem(PayloadCodec.FromTag, _fromValue.AsMemory(0, PayloadCodec.RunBytes));
        if (TryWriteTransmit(out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.TransmitTag, _transmitItemValue);
        }

        _report.CalibrationStation = 0;
        if (OwesCalibration(a.Station))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.CalibrationTag, _calibrationOwed[a.Station].Value.AsMemory());
            _report.CalibrationStation = a.Station;
        }

        if (TryWriteTune(a.Station, 0, format, out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(DriveTuningCodec.TuneTag, _tuneItemValue);
        }

        int length = PayloadCodec.Pack(new PayloadPrelude(false, recommended, false, null), _addressItems.AsSpan(0, itemCount), default, _payload);
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        _renderer ??= NewRenderer();
        NoteCapOnce();
        _renderer.LeadSamples = LeadFor(a.Station);
        bool probe = SetProbe(a.Station, now);
        _report.Probe = probe;
        int total = _renderer.SamplesFor(format, symbols, probe);
        float[] audio = RentAudio(total);
        ClampRenderer(format, out _reportHeldTo);
        _renderer.DriveOffsetDb = 0;
        _renderer.RenderData(BurstHeader.Data(_number, a.Station, format, symbols, number) with { ProbeFollows = probe }, _payload.AsSpan(0, length), audio);
        _report.Built = true;
        _report.Started = false;
        _report.Announcement = true;
        _report.Name = null;
        _report.AnnounceKey = a.Key;
        _report.Dest = a.Station;
        _report.Kind = OwedKind.Drop;
        _report.Audio = audio;
        _report.Length = total;
        request.Samples = audio.AsMemory(0, total);
        request.Modem = new ModemSentEvent(ModemSentKind.Announcement, format);
        if (recommended is not null)
        {
            RaiseLinkState(a.Station, now);
        }

        return true;
    }

    private void OnReportBurstStarted()
    {
        _report.Started = true;
        if (_report.Probe)
        {
            _link.ProbeSent(_report.Dest, ClockSeconds(SampleCount));
        }

        if (_report.CalibrationStation != 0)
        {
            _calibrationOwed.Remove(_report.CalibrationStation);
            _report.CalibrationStation = 0;
        }

        if (_report.Kind == OwedKind.Query)
        {
            _querySent[_report.Dest] = true;
        }

        // Said when the report goes on air: one built and then taken back or built again has told nobody anything.
        if (WantsFlow())
        {
            string who = _report.Name ?? StationName(_report.Dest);
            if (_report.Announcement)
            {
                Flow(TraceText.ToldHere(who, AddressText(_report.AnnounceKey)));
            }
            else if (_report.Kind == OwedKind.Query)
            {
                Flow(TraceText.QuerySent(who));
            }
            else
            {
                Flow(TraceText.Told(who, StandardFormats.Rate(_report.Recommended), _report.Kind == OwedKind.Failed));
            }
        }
    }

    /// <summary>
    /// The report or announcement has ended. A lone report reserved the turn for the station it was for, as a data burst to that station does, so nothing of this station's follows it until that station has answered or
    /// the turn runs out. An announcement is addressed to everyone, which reserves no turn, so its own data may go straight on with the first slot in place of the ordinary wait.
    /// </summary>
    private void OnReportBurstEnded(long sampleIndex)
    {
        int dest = _report.Dest;
        NoteSentForLead(dest, sampleIndex);
        bool query = _report.Kind == OwedKind.Query;
        int attempt = _report.Attempt;
        if (_report.Audio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _report.Audio = null;
        _report.Built = false;
        _report.Started = false;
        _straightOnAfterIdent = false;
        if (query)
        {
            // A query went out: wait the doubling time for an answer, with a spread so that two stations that fell silent together do not keep asking in step. Nothing long is sent to that station meanwhile.
            QueriesSent++;
            long wait = QueryWaitSamples(attempt) + QuerySpread(dest, attempt);
            AddAnswerCheck(sampleIndex + wait, dest, sampleIndex, attempt, sampleIndex + (2 * wait));
            if (WantsDetail())
            {
                Detail(TraceText.QueryWait(StationName(dest), wait / (double)SampleRate));
            }
        }
        else if (HasQueuedAt(dest, expeditedOnly: false) && !AwaitingAnswerFrom(dest))
        {
            if (_report.Announcement)
            {
                if (WantsDetail())
                {
                    Detail(TraceText.GoingStraightOn(StationName(dest)));
                }

                _access.GoStraightOn();
            }
            else
            {
                // Only a lone report can be followed by an identification, and the data waits behind it: once the identification has gone, the data follows it without a fresh wait.
                _straightOnAfterIdent = true;
            }
        }

        if (!query && !_report.Announcement && _report.Kind is OwedKind.Failed or OwedKind.Drop && _queryPending[dest])
        {
            // The failed or drop report went first, as the hint it carries; the query that was waiting behind it follows.
            _queryPending[dest] = false;
            OweQuery(dest, sampleIndex, _queryAttempt[dest]);
        }

        EnsureReportRequest();
    }

    /// <summary>True while a burst of this station's to <paramref name="dest"/> that asked for a report has had no word from that station since it ended and its answer wait has not run out.</summary>
    internal bool AwaitingAnswerFrom(int dest)
    {
        foreach (AnswerCheck check in _answerChecks)
        {
            if (check.Dest == dest && _answeredAt[dest] <= check.Ended)
            {
                return true;
            }
        }

        return false;
    }

    // ---- what this station sent, for the hint ----

    private void RememberBurst(int dest, LinkAddress address, long endedAt)
    {
        SentRecord record = _sent[dest] ??= new SentRecord();
        record.Address = address;
        record.Tags.Clear();
        foreach (Pending p in _burst.Items)
        {
            record.Tags.Add(p.Tag);
        }

        record.EndedAt = endedAt;
    }

    /// <summary>
    /// A station reported "failed". If the latest burst this station sent to it ended before the report's first training sample, that is the burst it could not decode: <see cref="BurstNotDecoded"/> is raised with the tags of its datagrams,
    /// once. A report that began before the burst ended (or at its last sample) cannot be about it: the other station cannot have decoded, or failed to decode, a burst it had not finished receiving.
    /// </summary>
    private void RaiseNotDecoded(int station, long reportStart)
    {
        SentRecord? record = _sent[station];
        if (record is null || record.Tags.Count == 0 || record.EndedAt > reportStart)
        {
            return;
        }

        HostTag[] tags = [.. record.Tags];
        record.Tags.Clear();
        BurstNotDecoded?.Invoke(new BurstNotDecodedEvent(record.Address, tags));
        if (WantsDetail())
        {
            Detail(TraceText.HostToldNotDecoded(DestText(record.Address), tags.Length));
        }
    }
}
