namespace M0LTE.OfdmFm;

// Step 7 of docs/station-design.md: the station identifies itself, and learns the callsigns of the stations that do.
//
// The rule (it is the host program's existing Morse ident's rule, with the order turned round so that the answer to a first burst finds a quiet channel): an identification is due when the station is about to make a transmission of its own accord
// (a data burst, an announcement, a notice about a station number) and either it has never identified or fifteen minutes have passed since its last identification burst started. Nothing else makes one due: there is no timer, and an idle station
// never keys to identify. The default is the design's "about once per 15 minutes of active operation"; a host that answers to a licence which says otherwise sets IdentificationIntervalSeconds before the first transmission.
//   - About to transmit of its own accord, and an identification is due: the identification goes first, at once and without a fresh wait, and the transmission that made it due follows it without a random wait (one continuous turn).
//     IdentificationDue is raised at that moment, once.
//   - A lone report ends and an identification is due: the report went first, because the other station is waiting for exactly that; the identification follows it in the first slot, ahead of anybody's ordinary traffic. A report never waits for an identification.
//   - About to transmit and the last identification started within the interval: nothing is owed. The transmission is covered by that identification.
// "Last identification" is when its burst started on the air (TransmitStarted), not when it fell due, so a long wait for the channel does not shorten the next interval. A host that restarts says how long ago it was (SetLastIdentification).
// An identification owed stays owed, however long the channel is busy, until its burst starts: IdentificationDue is raised once.
// No Morse tail: the burst is the whole identification. A host whose licence needs audible Morse sends it as a transmission of its own, at most once an hour, where the host's policy says so. The retired Tail item is still honoured if an older station sends one.

public sealed partial class Station
{
    /// <summary>
    /// Fifteen minutes of the sample clock, in samples: the design's "about once per 15 minutes of active operation". A host answers for its licence with
    /// <see cref="IdentificationIntervalSeconds"/>; this is the default it starts from.
    /// </summary>
    internal const long IdentificationIntervalSamples = 900L * SampleRate;

    /// <summary>The longest interval a host may set: a day.</summary>
    internal const double MaxIdentificationIntervalSeconds = 24 * 3600;

    /// <summary>A station number's announced tail is honoured at most once in this long, 60 s in samples.</summary>
    internal const long TailHonourSamples = 60L * SampleRate;

    private readonly long[] _tailHonouredAt = CreateTailTimes();
    private long _lastIdentStart = long.MinValue;
    private bool _identOwed;
    private bool _identFirst;
    private bool _straightOnAfterIdent;
    private bool _transmittedYet;
    private ChannelAccess.Request? _identRequest;
    private float[]? _identAudio;
    private bool _identBuilt;
    private long _identificationsDue;
    private long _identificationsSent;
    private long _identificationInterval = IdentificationIntervalSamples;

    /// <summary>
    /// The interval between in-band identification bursts, seconds, counted on the sample clock from the start of the last one. The default is fifteen minutes, the design's
    /// "about once per 15 minutes of active operation". A host supplies the policy where its licence requires something else (for example ten minutes); this is identification
    /// policy, not a tuning knob. Set it before the first transmission: a value given after the station has transmitted is refused.
    /// <para>
    /// Nothing keys an idle station. The interval only decides whether a transmission the station was going to make anyway is preceded by an identification.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Not a finite number of seconds, or outside 1 s to a day.</exception>
    /// <exception cref="InvalidOperationException">The station has transmitted or an identification has fallen due, or the call is from inside an event handler or a timer action.</exception>
    public double IdentificationIntervalSeconds
    {
        get => _identificationInterval / (double)SampleRate;
        set
        {
            EnsureNotAdvancing();
            if (!double.IsFinite(value) || value < 1 || value > MaxIdentificationIntervalSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The identification interval is 1 second to a day.");
            }

            if (_transmittedYet || _identificationsDue > 0)
            {
                throw new InvalidOperationException("The station has transmitted or an identification has fallen due already: set the interval before the first transmission.");
            }

            _identificationInterval = (long)Math.Round(value * SampleRate);
        }
    }

    /// <summary>
    /// The interval the identification rule uses, in samples. A test's seam: it is <see cref="IdentificationIntervalSamples"/> and a test sets a shorter one so that a run does not push fifteen minutes of audio. Sound because the interval is read in one place only
    /// (when a transmission is about to go) and enters nothing but one comparison; set it before the station first transmits. Not for a host, which uses <see cref="IdentificationIntervalSeconds"/>.
    /// </summary>
    internal long IdentificationInterval
    {
        get => _identificationInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _identificationInterval = value;
        }
    }

    /// <summary>
    /// A test's seam: while set, nothing transmitted makes an identification owed, so that a test of something else (access, sending, reports) sees only the bursts it is about. Not for a host, which cannot switch identification off.
    /// Set before the station first transmits.
    /// </summary>
    internal bool IdentificationSuspended { get; set; }

    /// <summary>True from the sample an identification falls due until its burst goes on air.</summary>
    internal bool IdentificationOwed => _identOwed;

    /// <summary>The sample the last identification burst started at (a negative one if the host said it was before the clock started), or null if none has.</summary>
    internal long? LastIdentificationStart => _lastIdentStart != long.MinValue ? _lastIdentStart : null;

    /// <summary>The longest "last identified" age the host can give, in seconds: a year.</summary>
    public const double MaxLastIdentificationAge = 365.0 * 86400.0;

    /// <summary>
    /// Tells the station that it last identified <paramref name="secondsAgo"/> seconds ago, for a host that was stopped and started again (the host keeps the time of each identification; the library keeps no time and does no I/O).
    /// Within the interval nothing is due until it has run from that moment; longer ago, an identification is due at the first transmission, as for a station that never has. Call it before the first <see cref="Send"/> or transmission (a refusal follows a transmission, or an identification that has fallen due and not gone yet); it
    /// can be called again until then and the last call counts. The host learns when an identification went out from <see cref="ModemSent"/> with kind <see cref="ModemSentKind.Identification"/>, raised as the burst goes on air: that is the moment to write down.
    /// (<see cref="IdentificationDue"/> says only that one is owed.)
    /// </summary>
    /// <param name="secondsAgo">0 to <see cref="MaxLastIdentificationAge"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">Negative, not a number, or over <see cref="MaxLastIdentificationAge"/>.</exception>
    /// <exception cref="InvalidOperationException">The station has transmitted already or an identification has fallen due, or the call is from inside an event handler or a timer action.</exception>
    public void SetLastIdentification(double secondsAgo)
    {
        EnsureNotAdvancing();
        if (double.IsNaN(secondsAgo) || secondsAgo < 0 || secondsAgo > MaxLastIdentificationAge)
        {
            throw new ArgumentOutOfRangeException(nameof(secondsAgo), secondsAgo, "The age is 0 seconds to a year.");
        }

        if (_transmittedYet || _identificationsDue > 0)
        {
            throw new InvalidOperationException("The station has transmitted or an identification has fallen due already: it knows when it last identified.");
        }

        _lastIdentStart = SampleCount - (long)Math.Round(secondsAgo * SampleRate);
        if (WantsFlow())
        {
            Flow(TraceText.LastIdentificationTold(secondsAgo));
        }
    }

    /// <summary>How many times an identification has fallen due.</summary>
    internal long IdentificationsDue => _identificationsDue;

    /// <summary>How many identification bursts have gone on air.</summary>
    internal long IdentificationsSent => _identificationsSent;

    /// <summary>True when an identification would fall due now: the station has never identified, or the interval has run out since the last one started.</summary>
    private bool IdentificationFallsDue(long sampleIndex) =>
        !_identOwed && !IdentificationSuspended && Callsign is not null && (_lastIdentStart == long.MinValue || sampleIndex >= _lastIdentStart + _identificationInterval);

    /// <summary>
    /// A lone report has ended at <paramref name="sampleIndex"/>: the report went first, so an identification that is due follows it, in the first slot. Data, an announcement or a notice owes nothing when it ends:
    /// it was preceded by the identification, if one was due (see <see cref="GateForIdentification"/>).
    /// </summary>
    private void OnLoneReportEnded(long sampleIndex)
    {
        if (_identOwed)
        {
            return;
        }

        if (!IdentificationFallsDue(sampleIndex))
        {
            _straightOnAfterIdent = false;
            return;
        }

        if (WantsDetail())
        {
            Detail(TraceText.IdentificationDue(_lastIdentStart == long.MinValue ? TraceWords.DueFirst : TraceWords.DueInterval));
        }

        _identOwed = true;
        _identFirst = false;
        RaiseIdentificationDue();
    }

    /// <summary>
    /// The channel-access rules are about to hand over the head of the queue. If it is a transmission of the station's own accord (data, an announcement, a notice) and an identification is due, the identification is queued ahead of it and the head waits:
    /// true. The identification is granted at once (it needs only the first slot, which the head's own wait has covered), and when it has ended the head goes straight on.
    /// </summary>
    private bool GateForIdentification(ChannelAccess.Request head)
    {
        if (!IdentificationFallsDue(SampleCount) || !OfItsOwnAccord(head))
        {
            return false;
        }

        if (WantsDetail())
        {
            Detail(TraceText.IdentificationDue(_lastIdentStart == long.MinValue ? TraceWords.DueFirst : TraceWords.DueInterval));
            Detail(TraceText.IdentifyingFirst(SubjectOf(head)));
        }

        _identOwed = true;
        _identFirst = true;
        RaiseIdentificationDue();
        return true;
    }

    /// <summary>True for the request that stands for a lone report that is ready or built: it goes ahead of the station's own identification, however that came to wait.</summary>
    private bool IsLoneReport(ChannelAccess.Request request) =>
        ReferenceEquals(request, _reportRequest) && (_report.Built ? !_report.Announcement : NextReady() >= 0);

    /// <summary>True for a request that is the station's own choice to transmit: data, a notice about a number, or an announcement. Not a lone report, which answers a station that is waiting for it, and not the identification.</summary>
    private bool OfItsOwnAccord(ChannelAccess.Request request)
    {
        if (ReferenceEquals(request, _data) || ReferenceEquals(request, _clashRequest))
        {
            return true;
        }

        if (!ReferenceEquals(request, _reportRequest))
        {
            return false;
        }

        return _report.Built ? _report.Announcement : NextReady() < 0 && NextAnnouncement() >= 0;
    }

    private static long[] CreateTailTimes()
    {
        var times = new long[64];
        Array.Fill(times, long.MinValue / 2);
        return times;
    }

    private void RaiseIdentificationDue()
    {
        _identificationsDue++;
        IdentificationDue?.Invoke(new IdentificationDueEvent(Seconds));
        _identRequest ??= new ChannelAccess.Request();
        _access.Enqueue(_identRequest, TransmitClass.Report, first: true);
    }

    /// <summary>
    /// The request has been granted and the channel is free: build the identification burst, at the first-contact format (the most robust, as for any burst to everyone), unless it was built already and is being handed over again after a withdrawal.
    /// The burst number is the station's own count, so that each identification is a different waveform.
    /// </summary>
    private bool PrepareIdentification(ChannelAccess.Request request)
    {
        if (_identBuilt)
        {
            return true;
        }

        int format = StandardFormats.FirstContact;
        _renderer ??= NewRenderer();
        NoteCapOnce();
        PayloadCodec.WriteKey(_stationId, _idItemValue);
        _identItems[0] = new ExtensionItem(PayloadCodec.StationIdTag, _idItemValue);
        int items = 1;
        if (TryWriteTransmit(out _))
        {
            _identItems[items++] = new ExtensionItem(CalibrationCodec.TransmitTag, _transmitItemValue);
        }

        int length = PayloadCodec.PackIdentification(System.Text.Encoding.ASCII.GetBytes(Callsign!), CapabilitySent, _identItems.AsSpan(0, items), _payload);
        IdentificationPayloadBuilt?.Invoke(_payload.AsSpan(0, length).ToArray());
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        _renderer.LeadSamples = BurstRenderer.DefaultLeadSamples;
        bool probe = SetProbe();
        int total = _renderer.SamplesFor(format, symbols, probe);
        float[] audio = RentAudio(total);
        ClampRenderer(format, out _identHeldTo);
        _renderer.DriveOffsetDb = 0;
        _identProbe = probe;
        _renderer.RenderData(BurstHeader.Identification(_number, format, symbols, number) with { ProbeFollows = probe }, _payload.AsSpan(0, length), audio);
        _identAudio = audio;
        _identBuilt = true;
        request.Samples = audio.AsMemory(0, total);
        request.Modem = new ModemSentEvent(ModemSentKind.Identification, format);
        return true;
    }

    private bool _identProbe;

    /// <summary>The identification burst is on air: it is the last identification, and nothing has been sent since it.</summary>
    private void OnIdentificationBurstStarted(long sampleIndex)
    {
        _lastIdentStart = sampleIndex;
        _identOwed = false;
        _identificationsSent++;
        if (_identProbe)
        {
            _link.ProbeSentToEveryone(ClockSeconds(sampleIndex));
        }

        if (WantsFlow())
        {
            Flow(TraceText.SentIdentification(Callsign!, (_identRequest?.Samples.Length ?? 0) / (double)SampleRate));
        }
    }

    private void OnIdentificationBurstEnded()
    {
        if (_identAudio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _identAudio = null;
        _identBuilt = false;

        // The identification went first, or came after a report that the station's own data follows straight on: the turn goes on, without a fresh wait, while the channel is still the station's to use.
        if ((_identFirst || _straightOnAfterIdent) && _access.WaitingCount > 0)
        {
            if (WantsDetail())
            {
                Detail(TraceText.GoingStraightOnAfterIdentification());
            }

            _access.GoStraightOn();
        }

        _identFirst = false;
        _straightOnAfterIdent = false;
    }

    // ---- receiving an identification ----

    /// <summary>
    /// The items of an identification burst that concern station numbers: the sender's station id (the first item with tag 1 and four bytes of value), which is checked against the id last heard on that number, and each Clash (tag 2, five bytes).
    /// The id is looked at before the Clashes, and before the burst is measured, so that a station found to be new at a number is measured afresh. An item of another length, or another tag, is skipped.
    /// </summary>
    private void ReadNumberItems(int sender, ExtensionReader items, long end, double now)
    {
        ExtensionReader again = items;
        bool haveId = false;
        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == PayloadCodec.StationIdTag && value.Length == PayloadCodec.KeyBytes && !haveId)
            {
                haveId = true;
                NoteStationId(sender, PayloadCodec.ReadKey(value), end, now);
            }
        }

        ExtensionReader tail = again;
        bool notice = false;
        while (again.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == PayloadCodec.ClashTag && value.Length == PayloadCodec.ClashBytes && value[0] is >= 1 and <= 63)
            {
                notice = true;
                HeardClash(value[0], PayloadCodec.ReadKey(value[1..]));
            }
        }

        // A Tail item is no longer sent. One from an older station is still honoured, from an identification burst proper and not from a notice about a station number, and from one number at most once in a minute: a station that keeps sending the item cannot keep the channel closed.
        while (!notice && tail.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == PayloadCodec.TailTag && value.Length == PayloadCodec.TailBytes && value[0] != 0)
            {
                if (end - _tailHonouredAt[sender] >= TailHonourSamples)
                {
                    _tailHonouredAt[sender] = end;
                    HoldForTail(sender, end, end + (value[0] * (long)(SampleRate / 10)));
                }

                break;
            }
        }
    }

    private void ApplyIdentification(BurstRecord r)
    {
        BurstJob job = r.Job!;
        BurstHeader h = r.Header;
        double now = ClockSeconds(r.End);
        int sender = h.Sender;
        bool decoded = job.Decoded;
        ReadOnlySpan<double> quality = job.HasQuality ? job.Quality : default;
        ReadOnlySpan<byte> callsign = default;
        int capability = 0;
        ExtensionReader items = default;
        bool read = decoded && PayloadCodec.TryUnpackIdentification(job.Payload.AsSpan(0, job.PayloadBytes), out callsign, out capability, out items);
        double signal = double.NaN;
        if (WantsFlow())
        {
            signal = job.HasQuality ? MeanQualityDb(job.Quality, StandardFormats.Describe(h.Format)) : double.NaN;
            string who = StationName(sender);
            Flow(!decoded ? TraceText.HeardNotDecoded(who)
                : !read ? TraceText.HeardUnreadable(who)
                : TraceText.HeardIdentified(who, System.Text.Encoding.ASCII.GetString(callsign), signal));
            if (job.Sudden)
            {
                Flow(TraceText.LandedOn(who));
            }
        }

        if (read)
        {
            ReadNumberItems(sender, items, r.End, now);
            ReadCalibrationItems(items, sender, r.End, addressedToUs: false);
            HeardTransmitLimits(sender, items, now);
            if (!SoundingsSuspended)
            {
                NoteCapability(sender, capability);
            }

            NoteBurstLevel(sender, h.Kind, h.Format, job.OpeningRms);
        }

        double footing = ReceivedFooting(sender, h.Format, opening: !decoded);

        // A burst to everyone, measured like any other from that station; nothing is owed for it.
        int? word = read ? capability : null;
        NeighbourBefore before = Trace is not null ? CaptureNeighbour(sender) : default;
        LossClass loss = _link.Classify(sender, h.Format, decoded, quality, job.Miss.AsSpan(0, job.MissLength), job.Known, job.Sudden, now);
        LinkReport? owed = _link.HeardDataClassified(sender, 0, h.Format, decoded, quality, now, footing, job.Sudden, null, word, loss, job.HasOpeningQuality ? job.OpeningQuality : default, job.HasOpeningQuality ? job.OpeningLow : default, ProbeOf(job));
        AdaptationCalled?.Invoke(new AdaptationCall(false, sender, 0, h.Format, decoded, quality.ToArray(), now, footing, job.Sudden, null, word, owed, loss));
        if (Trace is not null)
        {
            TraceProbe(sender, job);
            TraceMeasured(sender, h.Format, decoded, signal, before);
        }

        if (!read)
        {
            RaiseLinkState(sender, now);
            return;
        }

        HearingSender = sender;
        Identified?.Invoke(new IdentifiedEvent(System.Text.Encoding.ASCII.GetString(callsign), capability));
        RaiseLinkState(sender, now);
    }
}

