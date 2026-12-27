namespace M0LTE.OfdmFm;

// Step 4 of docs/station-design.md: the station knows when the channel is busy and decides when it may transmit.
// The rules are in ChannelAccess; this file joins them to the station's clock, receive path and audio-layer handshake.

public sealed partial class Station
{
    /// <summary>
    /// Candidates whose first sample lies from this many samples before a transmission's start (a symbol) are ignored: the audio is muted or full of the station's own signal.
    /// The design's "a pad before"; the figure is a starting value.
    /// </summary>
    internal const int MuteBeforeOwnTransmission = BurstRenderer.SymbolSamples;

    /// <summary>
    /// Candidates up to this many samples after a transmission ends (100 ms) are ignored, as above: the same figure as the tail the channel stays busy after the station's own transmission, <see cref="ChannelAccess.OwnTail"/>,
    /// so that the two are one figure. It must be shorter than the first slot's clear time plus the shortest lead-in a station uses (<see cref="ChannelAccess.FirstSlotClear"/> and <see cref="LeadFloorSamples"/>: 2400 + 3456, 122 ms;
    /// the default lead-in, 4224, gives 138 ms): a reply in the first slot has its first training sample that long after the end of the burst it answers, and a longer mute makes the station deaf to exactly the replies the slot
    /// exists for. The margin is 22 ms at the floor, 38 ms at the default.
    /// Step 4 had the design's 0.25 s here, which step 5 found to be that fault. How long a real radio takes to hear again is packet-net/pdn-soundmodem#891's question.
    /// </summary>
    internal const int MuteAfterOwnTransmission = ChannelAccess.OwnTail;

    private ChannelAccess _access = null!;
    private readonly List<(long Start, long End)> _ownWindows = [];
    private readonly Dictionary<long, ChannelAccess.Request> _byHandshake = [];
    private long _candidatesMuted;
    private Action _onOccupancyTimer = null!;
    private TimerHandle _occupancyTimer;
    private long _occupancyTimerAt = -1;

    // Whether the estimate is paused for the station's own transmission now (from TransmitStarted until TransmitEnded closes it), and where that pause began.
    private bool _ownEstimatePaused;
    private long _ownPauseFrom;

    // Candidates whose header would not read, or read as nothing a burst can be.
    private long _candidatesCameToNothing;

    // Strong candidates that came to nothing, held back until every candidate waiting has been judged (see SettleUnconfirmed).
    private readonly List<(long Index, long Until)> _unconfirmed = [];

    /// <summary>A change in an access request: granted, withdrawn and queued again, started, ended. Raised on the audio thread. Step 5 reads it; tests do now.</summary>
    internal event Action<AccessEvent>? AccessChanged;

    /// <summary>A burst or hold the station learned of: what the rules decided (a test's hook, called as a header is taken in).</summary>
    internal Action<long, long>? BurstKnown { get; set; }

    /// <summary>A candidate's header read came back (a test's hook): the candidate's first sample, its opening, whether the header read, and the sample clock when it was taken in.</summary>
    internal Action<long, FormatOpening, bool, long>? CandidateJudged { get; set; }

    /// <summary>A candidate the detector gave (a test's hook): its first sample, its opening and its correlation peak.</summary>
    internal Action<long, FormatOpening, double>? CandidateFound { get; set; }

    /// <summary>The detector's threshold for an opening now.</summary>
    internal double DetectorThreshold(FormatOpening opening) => _detector.ThresholdOf(opening);

    /// <summary>Candidates whose header would not read, or read as nothing a burst can be: they held the channel only while they were being judged.</summary>
    internal long CandidatesCameToNothing => _candidatesCameToNothing;

    /// <summary>Candidates ignored because they fell in the window of the station's own transmission.</summary>
    internal long CandidatesMuted => _candidatesMuted;

    /// <summary>The union of the causes: true while the channel is busy, as of the last event.</summary>
    internal bool IsChannelBusy => _access.Busy;

    /// <summary>The sample the channel was last busy until, which the waits are counted from (the 5 s start-up listen counted in).</summary>
    internal long ClearSince => _access.ClearSince;

    /// <summary>How many requests are waiting, for a test.</summary>
    internal int RequestsPending => _access.WaitingCount;

    /// <summary>The station's own time to notice a carrier, in samples: one slot of the random wait.</summary>
    internal int NoticeSamples => _access.NoticeSamples;

    /// <summary>The longest burst detection takes to notice a burst's start, in samples, from the detector's sizes (0.947 s).</summary>
    internal static int DetectionLatencySamples => ChannelAccess.DetectionLatency;

    /// <summary>The rule for ordinary traffic's random wait. The station's is slotted; a test can set the design's original single delay to compare.</summary>
    internal AccessMode AccessMode
    {
        get => _access.Mode;
        set => _access.Mode = value;
    }

    /// <summary>The draw for the request at the head of the queue (slots, or samples for the single delay), or -1 before one is made.</summary>
    internal int AccessDraw => _access.Draw;

    /// <summary>For a test that needs the slot draw fixed, so that a burst starts at a time the test chose: the value used in place of the seeded draw. Null: the seeded draw.</summary>
    internal int? AccessDrawOverride
    {
        get => _access.DrawOverride;
        set => _access.DrawOverride = value;
    }

    /// <summary>Requests waiting for their turn.</summary>
    internal int AccessWaiting => _access.WaitingCount;

    /// <summary>
    /// The host's carrier indication (a radio's squelch or busy line) changed: the channel is busy while it is set and for 100 ms after it drops. The first call with a value, set or clear, tells the station the host supplies one,
    /// so that its slot for the random wait becomes 100 ms and not the detection latency (see the class's documentation). Null says the indication is no longer available (the radio stopped answering): the station forgets it had one,
    /// the channel is no longer held busy by it (it counts as busy up to this moment, no further), and the slot is the detection latency again until a value arrives. Audio thread, serialised with <see cref="Push"/>; the change takes effect at the clock's present sample.
    /// </summary>
    /// <param name="busy">True: carrier present. False: none. Null: no indication available.</param>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public void SetExternalBusy(bool? busy)
    {
        EnsureNotAdvancing();
        _advancing = true;
        try
        {
            if (WantsDetail())
            {
                Detail(TraceText.CarrierFromRadio(busy));
            }

            _access.SetExternal(busy);

            // The first sign of the carrier wins: an indication that arrives while the audio has already gone quiet leaves the earlier edge alone.
            if (busy == true)
            {
                CarrierArrived(SampleCount);
            }
            else
            {
                CarrierGone(SampleCount);
            }
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>
    /// The audio layer will not transmit request <paramref name="id"/>, which it was handed by <see cref="TransmitRequest"/> and has not keyed (a failed key-up, a dead sound device, the transmitter given to something else in the gap).
    /// The station keeps what it built, exactly as after its own <see cref="WithdrawRequest"/> (no event is raised: the layer already knows), and the request goes back to waiting. The refusal counts as the channel having been busy up to now,
    /// so the request is handed over again, unchanged, only after the usual clear time for its class and slots: a layer that keeps refusing is asked once for each wait, not in a loop.
    /// An id that is not the request outstanding is ignored and changes nothing: one never issued or already forgotten, one that has started or ended, one the station has withdrawn or that was refused already, and one handed over
    /// again since (an older id of the same burst). A request refused and then keyed anyway is treated as a withdrawn one that started (the tolerated race). Audio thread, serialised with <see cref="Push"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    public void TransmitRefused(long id)
    {
        EnsureNotAdvancing();
        if (!_requests.TryGetValue(id, out Request? handshake) || handshake.State != TransmitState.Requested)
        {
            return;
        }

        if (!_byHandshake.TryGetValue(id, out ChannelAccess.Request? request) || request.HandshakeId != id || !ReferenceEquals(_access.Active, request))
        {
            return;
        }

        handshake.State = TransmitState.Withdrawn;
        _advancing = true;
        try
        {
            _access.Refused(request);
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>
    /// Asks to transmit <paramref name="samples"/> as <paramref name="cls"/> when the rules allow, and returns the request's id. The station raises <see cref="TransmitRequest"/> when it grants it, and <see cref="AccessChanged"/> for each
    /// change (granted, withdrawn and queued again, started, ended). Audio thread, serialised with <see cref="Push"/>; the request may be granted before this returns.
    /// </summary>
    /// <param name="samples">What to play.</param>
    /// <param name="cls">The wait it needs.</param>
    /// <param name="modem">For a burst the host did not ask for: the <see cref="ModemSent"/> event raised when it goes on air. Steps 6 and 7 use it.</param>
    /// <exception cref="ArgumentException">No samples.</exception>
    /// <exception cref="InvalidOperationException">Called from inside an event handler or a timer action.</exception>
    internal long Enqueue(ReadOnlyMemory<float> samples, TransmitClass cls, ModemSentEvent? modem = null)
    {
        EnsureNotAdvancing();
        if (samples.IsEmpty)
        {
            throw new ArgumentException("A transmission needs samples.", nameof(samples));
        }

        _advancing = true;
        try
        {
            return _access.Enqueue(samples, cls, modem).Id;
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>Takes in a burst the station knows of, as a header read does: busy to <paramref name="end"/>, which may already be past. For tests that need a burst without the audio.</summary>
    internal void NoteBurst(long end)
    {
        EnsureNotAdvancing();
        _advancing = true;
        try
        {
            BurstKnown?.Invoke(SampleCount, end);
            _access.HoldUntil(end);
        }
        finally
        {
            _advancing = false;
        }
    }

    private sealed class AccessClock(Station station) : IChannelClock
    {
        public long Now => station.SampleCount;

        public TimerHandle ScheduleAt(long sample, Action action) => station.ScheduleAt(sample, action);

        public bool CancelTimer(TimerHandle handle) => station.CancelTimer(handle);
    }

    private void InitialiseAccess()
    {
        _access = new ChannelAccess(
            new AccessClock(this),
            _random,
            OnChannelBusy,
            GrantRequest,
            request => WithdrawTransmit(request.HandshakeId),
            e => AccessChanged?.Invoke(e));
        _access.Note = OnAccessNote;
        _access.Gate = GateForIdentification;
        _access.Urgent = IsLoneReport;
        _onOccupancyTimer = OnOccupancyTimer;
        InitialiseSend();
        ScheduleOccupancy();
    }

    /// <summary>
    /// The channel occupancy over the last minute and the last ten minutes, at the station's clock now. The same figures as <see cref="ChannelOccupancyReported"/>, for a host sampling the station rather than
    /// waiting for the interval.
    /// </summary>
    public ChannelOccupancySnapshot ChannelOccupancy => _access.OccupancyAt(SampleCount);

    private void ScheduleOccupancy()
    {
        long due = SampleCount + ChannelAccess.OccupancyReportSamples;
        if (_occupancyTimerAt == due)
        {
            return;
        }

        if (_occupancyTimerAt >= 0)
        {
            CancelTimer(_occupancyTimer);
        }

        _occupancyTimer = ScheduleAt(due, _onOccupancyTimer);
        _occupancyTimerAt = due;
    }

    private void OnOccupancyTimer()
    {
        _occupancyTimerAt = -1;
        ChannelOccupancySnapshot snapshot = _access.OccupancyAt(SampleCount);
        if (WantsDetail())
        {
            Detail(TraceText.Occupancy(snapshot.LastMinute, snapshot.LastTenMinutes));
        }

        ChannelOccupancyReported?.Invoke(new ChannelOccupancyEvent(snapshot.TimeSeconds, snapshot.LastMinute, snapshot.LastTenMinutes));
        ScheduleOccupancy();
    }

    private void OnChannelBusy(bool busy)
    {
        TurnBusyChanged(busy);
        ChannelBusy?.Invoke(new ChannelBusyEvent(busy));
        TraceChannel(busy);
        if (!busy)
        {
            ResolveSpokenTo();
            ScheduleSoundingCheck();
        }
    }

    private void GrantRequest(ChannelAccess.Request request)
    {
        request.HandshakeId = RequestTransmit(request.Samples, SampleCount, request.Modem is { Kind: ModemSentKind.Identification });
        _byHandshake[request.HandshakeId] = request;
    }

    // ---- what the audio layer's reports mean for the channel ----

    private void OnTransmitStarted(long id, Request handshake, long sampleIndex)
    {
        if (!_byHandshake.TryGetValue(id, out ChannelAccess.Request? request))
        {
            return;
        }

        bool late = handshake.WithdrawnBeforeStart;
        if (WantsDetail())
        {
            // Keyed: the station is sending now (a request the audio layer refuses never says so).
            Detail(TraceText.ChannelBusy(TraceText.CauseText(AccessCause.OwnTransmission)));
        }

        _transmittedYet = true;
        int ownDest = ReferenceEquals(request, _data) && _burst.Built ? _burst.Dest
            : ReferenceEquals(request, _reportRequest) && !_report.Announcement ? _report.Dest
            : 0;
        NoteOwnTransmission(ownDest, ReferenceEquals(request, _reportRequest));
        if (!ReferenceEquals(request, _identRequest) && !ReferenceEquals(request, _reportRequest))
        {
            _straightOnAfterIdent = false; // it was for the transmission that has now gone
        }

        if (ReferenceEquals(request, _identRequest))
        {
            OnIdentificationBurstStarted(sampleIndex);
        }

        if (ReferenceEquals(request, _data))
        {
            OnDataBurstStarted(sampleIndex);
        }
        else if (ReferenceEquals(request, _reportRequest))
        {
            OnReportBurstStarted();
        }
        else if (ReferenceEquals(request, _clashRequest))
        {
            OnClashBurstStarted();
        }
        else if (ReferenceEquals(request, _soundingRequest))
        {
            OnSoundingStarted();
        }
        else if (ReferenceEquals(request, _calibrationRequest))
        {
            OnCalibrationStarted();
        }

        if (request.Modem is { } modem)
        {
            ModemSentTo = ReferenceEquals(request, _reportRequest) ? _report.Dest
                : ReferenceEquals(request, _soundingRequest) ? _soundingTarget
                : ReferenceEquals(request, _calibrationRequest) ? _calibrationDest
                : 0;
            ModemSentSince = ReferenceEquals(request, _reportRequest) && !_report.Announcement ? _report.Since : 0;
            ModemSent?.Invoke(modem);
        }

        _ownWindows.Add((sampleIndex - MuteBeforeOwnTransmission, long.MaxValue));
        PauseEstimateForOwnTransmission(sampleIndex);
        CarrierSenseOwnTransmissionStarted(sampleIndex);

        _advancing = true;
        try
        {
            if (late && request.State == ChannelAccess.RequestState.Granted && request.HandshakeId != id && StateOf(request.HandshakeId) == TransmitState.Requested)
            {
                // It was withdrawn and granted again, and the first hand-over started anyway: the second is not wanted.
                WithdrawTransmit(request.HandshakeId);
            }

            request.HandshakeId = id;
            _access.Started(request, sampleIndex, late);
        }
        finally
        {
            _advancing = false;
        }
    }

    private void OnTransmitEnded(long id, long sampleIndex)
    {
        if (!_byHandshake.TryGetValue(id, out ChannelAccess.Request? request))
        {
            return;
        }

        for (int i = _ownWindows.Count - 1; i >= 0; i--)
        {
            if (_ownWindows[i].End == long.MaxValue)
            {
                _ownWindows[i] = (_ownWindows[i].Start, sampleIndex + MuteAfterOwnTransmission);
                break;
            }
        }

        ResumeEstimateAfterOwnTransmission(sampleIndex + MuteAfterOwnTransmission);
        CarrierSenseOwnTransmissionEnded(sampleIndex);

        _forget.Clear();
        foreach (KeyValuePair<long, ChannelAccess.Request> kv in _byHandshake)
        {
            if (ReferenceEquals(kv.Value, request))
            {
                _forget.Add(kv.Key);
            }
        }

        foreach (long key in _forget)
        {
            _byHandshake.Remove(key);
        }

        _advancing = true;
        try
        {
            if (ReferenceEquals(request, _data) && _burst.Built)
            {
                _access.ReserveReply(_burst.Dest, sampleIndex, ChannelAccess.AnswerWindowFor(_burst.Format, sampleIndex - _burst.StartedAt));
            }
            else if (ReferenceEquals(request, _reportRequest) && !_report.Announcement)
            {
                // A lone report is addressed to one station: the turn after it is that station's, as after a data burst to it.
                _access.ReserveReply(_report.Dest, sampleIndex);
            }

            _access.Ended(request, sampleIndex);
            if (ReferenceEquals(request, _data))
            {
                OnDataBurstEnded(sampleIndex);
            }
            else if (ReferenceEquals(request, _reportRequest))
            {
                OnReportBurstEnded(sampleIndex);
            }
            else if (ReferenceEquals(request, _identRequest))
            {
                OnIdentificationBurstEnded();
            }
            else if (ReferenceEquals(request, _clashRequest))
            {
                OnClashBurstEnded();
            }
            else if (ReferenceEquals(request, _soundingRequest))
            {
                OnSoundingEnded();
            }
            else if (ReferenceEquals(request, _calibrationRequest))
            {
                OnCalibrationEnded();
            }

            if (ReferenceEquals(request, _reportRequest) && !_report.Announcement)
            {
                OnLoneReportEnded(sampleIndex);
            }
        }
        finally
        {
            _advancing = false;
        }
    }

    /// <summary>True if a candidate whose first sample is <paramref name="index"/> lies in the window of one of the station's own transmissions.</summary>
    private bool InOwnWindow(long index)
    {
        foreach ((long start, long end) in _ownWindows)
        {
            if (index >= start && index < end)
            {
                return true;
            }
        }

        return false;
    }

    private void ForgetOldWindows()
    {
        long keepFrom = SampleCount - (4L * CandidateReach);
        for (int i = _ownWindows.Count - 1; i >= 0; i--)
        {
            if (_ownWindows[i].End < keepFrom)
            {
                _ownWindows.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// True while a candidate is waiting for its header to be judged (in the list, or being read). A candidate the station already has an explanation for (inside a burst it knows, or within a symbol of its start:
    /// the same burst under another opening) is not waited for. A candidate found before its opening's estimate was warm is held only if it stood clear of the noise (<see cref="Candidate.Strong"/>): at the start-up floor the noise gives a stream of
    /// weak candidates, and holding each would read the channel busy for the whole start-up; a real burst stands well over the floor and is still held. A warm candidate is held while its peak still exceeds the threshold (once the threshold rises past a
    /// start-up noise peak, that peak is no longer a signal). A real burst is in any case held from the header read that knows it.
    /// </summary>
    private bool CandidatePending()
    {
        foreach (Candidate c in _candidates)
        {
            if (!IsExplained(c.Index) && (c.Warm ? c.Peak >= _detector.ThresholdOf(c.Opening) : c.Strong))
            {
                return true;
            }
        }

        lock (_gate)
        {
            return _headerPhase != HeaderPhase.Idle && !IsExplained(_headerCandidate.Index)
                && (_headerCandidate.Warm ? _headerCandidate.Peak >= _detector.ThresholdOf(_headerCandidate.Opening) : _headerCandidate.Strong);
        }
    }

    private bool IsExplained(long index) => InsideKnownBurst(index) || IsShadow(index);

    private bool IsShadow(long index)
    {
        foreach (Extent e in _extents)
        {
            if (Math.Abs(e.Start - index) <= Sym)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True while an identification burst of another station is known and its result has not been applied: busy until it is, so that the channel is not free between the end of the burst and the moment the station reads whether it
    /// announced a tail (the result is applied up to a frame after the burst's last sample).
    /// </summary>
    private bool IdentificationUndecided()
    {
        foreach (BurstRecord r in _bursts)
        {
            if (r.Header.Kind == BurstKind.Identification && r.State is BurstState.Known or BurstState.Queued or BurstState.Running or BurstState.Done)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Tells the channel whether a candidate is waiting for its header to be judged, or an identification burst for its result: busy while one is.</summary>
    private void RefreshPending()
    {
        _access.SetPending(CandidatePending() || _unconfirmed.Count > 0);
        _access.SetUndecided(IdentificationUndecided());
    }

    // ---- what a header read means for the channel (E) ----

    /// <summary>
    /// A candidate whose peak stood at least this many times the detector's threshold is clear of the noise: if its header will not read it is taken for a burst all the same (two bursts that collided, or one too weak to
    /// read) and holds the channel for its opening and <see cref="ChannelAccess.UnconfirmedHold"/> more.
    /// </summary>
    /// <remarks>
    /// <para>Chosen again on 2026-12-23, when the search began to be taken through each opening's own band (M0LTE.OfdmFm#158), since the threshold then means something else: it is at least 0.18, so this is a
    /// value of at least 0.36, which for the first-contact opening is a burst about 3 dB weaker than one whose header reads half the time. Measured with one listening station and one distant station sending
    /// first-contact bursts 31% of the time, seeds 1 to 8, at factors of 2, 2.5 and 3 and with no hold at all (<c>DetectorClearOfNoiseBench</c>):</para>
    /// <para>At 2, bursts from 1 to 3 dB too weak to read hold the channel (FM-shaped noise: 9, 37 and 55% of them at 3, 2 and 1 dB under the half-read level; white noise: 19, 66 and 93%), and the channel then
    /// reads busy up to 24% of the time where it would read 3 to 12%. The hold ends within a fifth of a second of the burst (0.0 to 0.1% of the time is busy beyond that), and the mean wait for the
    /// channel at a random moment rises by at most 0.12 s. A station with a datagram of its own to send then takes at most 0.25 s longer on average to key (1.64 s against 1.39 s, one decibel under the half-read level; 1.22 s
    /// with nobody there), which is no longer than it takes when the distant bursts do read (1.70 s). At 2.5 the hold covers only the last decibel before the header reads; at 3 almost nothing is held that is not read.</para>
    /// <para>On twenty kinds of audio that are not bursts (hiss giving way to carriers, tone bursts in and out of band, sub-audible tones, hum, AFSK, 9600 baud, speech, Morse, digital silence; <c>DetectorNoiseShapeTests</c>)
    /// no candidate reached twice the threshold in eight minutes of each. So 2 costs nothing in false holds, and what it adds is deference to real bursts a little too weak to read, whose own listener may be
    /// nearer this station than their sender is. It stays at 2.</para>
    /// </remarks>
    internal const double ClearOfNoise = 2.0;

    /// <summary>The factor in use: <see cref="ClearOfNoise"/>, unless a measurement sets another to compare them. Not a setting.</summary>
    internal double ClearOfNoiseFactor { get; set; } = ClearOfNoise;

    /// <summary>
    /// A header that would not read, or read as nothing a burst can be. A candidate that stood clear of the noise (<see cref="Candidate.Strong"/>) holds the channel for its opening and a second more from its first sample, unless
    /// the host supplies a carrier indication (the radio then says whether anything is on the air); the hold is kept back until every candidate waiting has been judged, so that one that is the shadow of a burst read under
    /// another opening holds nothing. Any other candidate held the channel only while it waited to be judged, and holds nothing more: open-channel noise gives a stream of them, more on a receiver whose noise is loud or not
    /// white, and a hold for each added up to a channel that read busy for much of the time.
    /// </summary>
    private void NothingCameOf(Candidate c)
    {
        _candidatesCameToNothing++;
        if (!c.Strong || _access.ExternalSupplied)
        {
            return;
        }

        if (_unconfirmed.Count == 64)
        {
            _unconfirmed.RemoveAt(0);
        }

        _unconfirmed.Add((c.Index, c.Index + ReceiveLayout.OpeningSamples(c.Opening) + ChannelAccess.UnconfirmedHold));
    }

    /// <summary>Applies the holds of the strong candidates that came to nothing, once none is left to judge, except those that are the shadow of a burst that read.</summary>
    private void SettleUnconfirmed()
    {
        if (_unconfirmed.Count == 0 || CandidatePending())
        {
            return;
        }

        long floor = _detector.CandidateFloor;
        for (int i = 0; i < _unconfirmed.Count;)
        {
            (long index, long until) = _unconfirmed[i];
            if (floor <= index + Sym)
            {
                i++;
                continue;
            }

            if (!IsShadow(index))
            {
                BurstKnown?.Invoke(SampleCount, until);
                _access.HoldUnreadableUntil(until);
            }

            _unconfirmed.RemoveAt(i);
        }
    }

    /// <summary>A header of a version this station does not know: busy a second from now; the next candidate that reads the same adds another. A candidate found before the estimate was warm is not held: at the start-up floor the noise itself reads false headers.</summary>
    private void HoldForUnknownVersion(bool warm)
    {
        if (!warm)
        {
            return;
        }

        long until = SampleCount + ChannelAccess.UnknownVersionHold;
        BurstKnown?.Invoke(SampleCount, until);
        _access.HoldUnreadableUntil(until);
    }

    /// <summary>A station's identification burst, ending at <paramref name="from"/>, said it goes on sending until <paramref name="until"/>: busy until then, whatever else is waiting.</summary>
    private void HoldForTail(int sender, long from, long until)
    {
        BurstKnown?.Invoke(SampleCount, until);
        if (WantsDetail() && until > SampleCount)
        {
            Detail(TraceText.HoldingForIdentification(StationName(sender), ClockSeconds(until)));
        }

        // What follows the burst is the station's carrier with its callsign in Morse, not open-channel noise: it must not pull down the detector's estimate of the noise, which would then put the threshold
        // under the noise for the next 30 s.
        PauseEstimateOver(from, until);
        _access.HoldForTail(until);
    }

    /// <summary>A burst the station knows the length of: busy to its last sample.</summary>
    private void HoldForBurst(long end)
    {
        BurstKnown?.Invoke(SampleCount, end);
        _access.HoldUntil(end);
    }
}
