namespace M0LTE.OfdmFm;

// Slice 2 of docs/self-tuning-design.md: a neighbour measures this station's deviation from a sounding, and the figure
// travels back in a Calibration item; a station that has a figure announces it in the Transmit item so that others can
// anchor to it. The measurement itself is in Sounding.cs; this file holds the station's side: its own receiver scale,
// what it knows of each neighbour's deviation, the soundings it owes, and what it puts in the two items.
//
// What a station knows, in the design's terms: each transmitter has one unknown (its peak deviation at full scale) and
// each receiver one (its audio level per kHz). A pair that hears each other fixes the product. The host can give a
// receiver its own scale when its audio layer is its own FM demodulator on IQ (anchor class 1); every other station
// anchors by hearing a transmitter whose deviation it has been told (class 2), and each hop adds half a decibel to the
// figure's guard. A station with no anchor measures ratios only and reports 0 for the absolute figure.

public sealed partial class Station
{
    /// <summary>Thirty seconds of the sample clock, in samples: how long the channel must have been clear before a sounding goes.</summary>
    internal const long SoundingClearSamples = 30L * SampleRate;

    /// <summary>The default interval between soundings to one neighbour: a day.</summary>
    internal const long SoundingIntervalSamples = 24L * 60L * 60L * SampleRate;

    /// <summary>A shift in an ordinary burst's level against the calibration, in dB, that asks for a new sounding.</summary>
    internal const double SoundingDriftDb = 1.0;

    private readonly Dictionary<int, NeighbourSounding> _soundings = [];
    private readonly List<OwnDeviation> _ownDeviations = [];
    private readonly Dictionary<int, OwedCalibration> _calibrationOwed = [];
    private ChannelAccess.Request? _calibrationRequest;
    private int _calibrationDest;
    private float[]? _calibrationAudio;
    private bool _calibrationBuilt;
    private TimerHandle _calibrationTimer;
    private long _calibrationTimerAt = -1;
    private readonly byte[] _deviationValue = new byte[CalibrationCodec.DeviationBytes];
    private readonly byte[] _calibrationValue = new byte[CalibrationCodec.CalibrationBytes];
    private double? _receiveUnitsPerKhz;
    private int _receiveAnchorClass = CalibrationCodec.AnchorNone;
    private int _receiveAnchorHops;
    private double? _ownDeviationKhz;
    private int _ownAnchorClass = CalibrationCodec.AnchorNone;
    private int _ownAnchorHops;
    private bool _fullLadder;
    private long _soundingInterval = SoundingIntervalSamples;
    private ChannelAccess.Request? _soundingRequest;
    private int _soundingTarget;
    private float[]? _soundingAudio;
    private bool _soundingBuilt;
    private long _soundingStartedAt = -1;
    private TimerHandle _soundingTimer;
    private long _soundingTimerAt = -1;
    private long _soundingsSent;
    private long _calibrationsMeasured;
    private long _calibrationsReceived;

    /// <summary>What this station knows about one neighbour's soundings and its own deviation.</summary>
    private sealed class NeighbourSounding
    {
        /// <summary>They have shown the "measures soundings" flag.</summary>
        public bool Measures;

        /// <summary>When a sounding to them is due on the sample clock; <see cref="long.MaxValue"/> when none is.</summary>
        public long DueAt = long.MaxValue;

        /// <summary>A sounding has gone to them since the station got its identity.</summary>
        public bool Sounded;

        /// <summary>Their advertised peak deviation at full scale and how they are anchored, from their Transmit item.</summary>
        public double? TheirDeviationKhz;
        public int TheirAnchorClass;
        public int TheirAnchorHops;

        /// <summary>The level an ordinary burst from them is expected to be, in the receiver's units: the reference a drift is measured against.</summary>
        public double? ReferenceLevel;
    }

    private sealed record OwnDeviation(int Station, double Khz, int AnchorClass, int Hops, long At);

    /// <summary>A Calibration item waiting for the next burst to its sender, or for a burst of its own if none goes.</summary>
    private sealed class OwedCalibration
    {
        public byte[] Value = [];
        public long Due;
    }

    /// <summary>The interval between soundings to one neighbour, samples. A test's seam: it is a day and a test sets it shorter. Set before the station first transmits.</summary>
    internal long SoundingInterval
    {
        get => _soundingInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _soundingInterval = value;
        }
    }

    /// <summary>
    /// A test's seam: while set, a neighbour showing the measures flag makes no sounding due, so that a test of something
    /// else sees only the bursts it is about. Not for a host, which cannot switch calibration off.
    /// </summary>
    internal bool SoundingsSuspended { get; set; }

    /// <summary>True when the station knows its own receiver's audio level per kHz, so a sounding's figures are absolute.</summary>
    internal bool ReceiveAnchored => _receiveUnitsPerKhz is not null;

    /// <summary>The station's own peak deviation at full scale in kHz, when a neighbour has measured it.</summary>
    internal double? OwnDeviationKhz => _ownDeviationKhz;

    /// <summary>How many soundings have gone on air.</summary>
    internal long SoundingsSent => _soundingsSent;

    /// <summary>A test's hook: each sounding this station measured, before the quality gate, with the sender's number.</summary>
    internal Action<int, SoundingMeasurement>? SoundingMeasured { get; set; }

    /// <summary>How many sounding results have been measured for neighbours.</summary>
    internal long CalibrationsMeasured => _calibrationsMeasured;

    /// <summary>How many calibration items for this station have been read.</summary>
    internal long CalibrationsReceived => _calibrationsReceived;

    /// <summary>What this station believes a neighbour's peak deviation at full scale is, in kHz, when it has measured one.</summary>
    internal double? DeviationOf(int station) =>
        _soundings.TryGetValue(station, out NeighbourSounding? s) ? s.TheirDeviationKhz : null;

    /// <summary>The receiver anchor class this station reports for its measurements (0 none, 1 own demodulator, 2 calibrated transmitter).</summary>
    internal int ReceiveAnchorClass => _receiveAnchorClass;

    /// <summary>Hops between this station's anchor and the original figure.</summary>
    internal int ReceiveAnchorHops => _receiveAnchorHops;

    /// <summary>
    /// Tells the station the scale of its own receiver's audio: how many <see cref="Push"/> sample units one kHz of
    /// deviation produces when its audio layer is its own FM demodulator on IQ. That is a fact about the device, not a
    /// setting, and it makes the station an anchor (class 1) for the whole network it hears. Without it the station
    /// starts unanchored and anchors itself from a calibrated transmitter when it can.
    /// </summary>
    /// <param name="audioUnitsPerKhz">Positive and finite.</param>
    /// <exception cref="ArgumentOutOfRangeException">Not a positive finite number.</exception>
    public void SetReceiveScale(double audioUnitsPerKhz)
    {
        EnsureNotAdvancing();
        if (!(audioUnitsPerKhz > 0) || double.IsInfinity(audioUnitsPerKhz))
        {
            throw new ArgumentOutOfRangeException(nameof(audioUnitsPerKhz), audioUnitsPerKhz, "The scale must be a positive number of sample units per kHz.");
        }

        _receiveUnitsPerKhz = audioUnitsPerKhz;
        _receiveAnchorClass = CalibrationCodec.AnchorDemodulator;
        _receiveAnchorHops = 0;
        }

    /// <summary>The capability word's flags this station advertises: it measures soundings.</summary>
    internal const int CapabilityFlags = CalibrationCodec.FeatureMeasuresSoundings;

    // ---- reading the two items from a burst ----

    /// <summary>
    /// Reads the Transmit and Calibration items of a burst's extension block (a data burst) or identification payload.
    /// <paramref name="addressedToUs"/> is true for a burst to this station: only then is a Calibration item ours and
    /// news of our own deviation.
    /// </summary>
    private void ReadCalibrationItems(ExtensionReader items, int sender, long burstEnd, bool addressedToUs)
    {
        if (sender == 0 || sender == _number)
        {
            return;
        }

        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == CalibrationCodec.TransmitTag)
            {
                if (CalibrationCodec.TryReadDeviation(value, out double khz, out int anchorClass, out int hops))
                {
                    NeighbourSounding n = Neighbour(sender);
                    n.TheirAnchorClass = anchorClass;
                    n.TheirAnchorHops = hops;
                    if (khz > 0 && anchorClass != CalibrationCodec.AnchorNone)
                    {
                        n.TheirDeviationKhz = khz;
                    }
                }
            }
            else if (tag == CalibrationCodec.CalibrationTag && addressedToUs)
            {
                if (CalibrationCodec.TryReadCalibration(value, out double khz, out int anchorClass, out int hops, out _, out _, out _))
                {
                    _calibrationsReceived++;
                    if (khz > 0 && anchorClass != CalibrationCodec.AnchorNone)
                    {
                        NoteOwnDeviation(sender, khz, anchorClass, hops, burstEnd);
                    }
                }
            }
        }
    }

    /// <summary>Records a measurer's figure for this station's own deviation, keeping at most two and preferring the highest (which the design says wins).</summary>
    private void NoteOwnDeviation(int measurer, double khz, int anchorClass, int hops, long at)
    {
        _ownDeviations.RemoveAll(o => o.Station == measurer);
        _ownDeviations.Add(new OwnDeviation(measurer, khz, anchorClass, hops, at));
        _ownDeviations.Sort((a, b) => b.Khz.CompareTo(a.Khz));
        if (_ownDeviations.Count > 2)
        {
            _ownDeviations.RemoveAt(2);
        }

        OwnDeviation best = _ownDeviations[0];
        _ownDeviationKhz = best.Khz;
        _ownAnchorClass = best.AnchorClass;
        _ownAnchorHops = best.Hops;
        _fullLadder = true;
        }

    /// <summary>Writes the Transmit item's value for this station, or false when its deviation is unknown and it has nothing to say.</summary>
    private bool TryWriteDeviation(out ReadOnlySpan<byte> value)
    {
        if (_ownDeviationKhz is not { } khz)
        {
            value = default;
            return false;
        }

        CalibrationCodec.WriteDeviation(_deviationValue, khz, _ownAnchorClass, _ownAnchorHops);
        value = _deviationValue;
        return true;
    }

    /// <summary>True when this station owes <paramref name="station"/> a Calibration item, whether it may ride on a burst yet or not.</summary>
    private bool OwesCalibration(int station) => _calibrationOwed.ContainsKey(station);

    // ---- receiving a sounding ----

    /// <summary>Measures a sounding addressed to this station and owes its sender the Calibration item.</summary>
    private void ApplySounding(BurstRecord r)
    {
        BurstJob job = r.Job!;
        BurstHeader h = r.Header;
        int steps = h.BurstNumber;
        int sender = h.Sender;
        if (h.Destination != _number || _number == 0)
        {
            return;
        }

        if (job.Sounding is not { } measurement)
        {
            return;
        }

        SoundingMeasured?.Invoke(sender, measurement);
        if (measurement.LinearityDb > 0.5)
        {
            // Something else was on top of the sounding, or it was not the ladder at all: the figures would be wrong, so
            // no Calibration is sent and the sender will sound again. A clean ladder departs from its line by hundredths.
            return;
        }

        if (!_soundings.TryGetValue(sender, out NeighbourSounding? n))
        {
            n = Neighbour(sender);
            n.Measures = true;
        }

        // The result is what we measured, using our own scale if we have one. A neighbour's advertised deviation also
        // lets an unanchored receiver anchor itself: the sounding's steps are at known dBFS, so their absolute levels
        // give this receiver's own units per kHz from their known kHz.
        if (_receiveUnitsPerKhz is null && n.TheirDeviationKhz is { } theirKhz && theirKhz > 0)
        {
            double step1 = measurement.StepLevelsDb[0];
            double audio = Sounding.DbToAmplitude(step1);
            double khz = theirKhz * Sounding.DbToAmplitude(Sounding.LadderDbfs[0]);
            if (khz > 0 && audio > 0 && TryAnchor(audio / khz, Math.Min(15, n.TheirAnchorHops + 1)))
            {
                measurement = SoundingMeasurement.Measure(CaptureOf(job), job.Pre, steps, _receiveUnitsPerKhz);
            }
        }

        if (measurement.PeakDeviationKhz is { } measured)
        {
            n.TheirDeviationKhz = measured;
            n.TheirAnchorClass = _receiveAnchorClass;
            n.TheirAnchorHops = _receiveAnchorHops;
        }

        n.ReferenceLevel = null;
        CalibrationCodec.WriteCalibration(_calibrationValue, measurement, _receiveAnchorClass, _receiveAnchorHops);
        _calibrationOwed[sender] = new OwedCalibration { Value = [.. _calibrationValue], Due = r.End + AskedReportWaitSamples };
        _calibrationsMeasured++;
        EnsureCalibrationRequest();
        ScheduleCalibrationTimer();
    }

    private static ReadOnlySpan<float> CaptureOf(BurstJob job) => job.Samples.AsSpan(0, job.Length);

    // ---- what an ordinary burst says about a neighbour's level ----

    /// <summary>
    /// Measures a decoded data or identification burst's opening and compares it with the level the neighbour's
    /// advertised deviation and our own scale say it should have: a shift of more than 1 dB asks for a new sounding.
    /// Also anchors this receiver from that neighbour when it has a deviation but we have no scale.
    /// </summary>
    private void NoteBurstLevel(int sender, BurstKind kind, int format, double openingRms)
    {
        if (sender == 0 || sender == _number || openingRms <= 0 || !_soundings.TryGetValue(sender, out NeighbourSounding? n))
        {
            return;
        }

        if (kind is not (BurstKind.Data or BurstKind.Identification) || n.TheirDeviationKhz is not { } theirKhz || theirKhz <= 0)
        {
            return;
        }

        double drive = Math.Pow(10, StandardFormats.Describe(format).DriveDb / 20.0);
        double expectedDeviation = theirKhz * BurstRenderer.RmsFull * drive;
        if (_receiveUnitsPerKhz is null)
        {
            if (expectedDeviation > 0 && openingRms > 0)
            {
                TryAnchor(openingRms / expectedDeviation, Math.Min(15, n.TheirAnchorHops + 1));
            }

            return;
        }

        double expected = expectedDeviation * _receiveUnitsPerKhz.Value;
        if (expected <= 0)
        {
            return;
        }

        if (n.ReferenceLevel is not { } reference)
        {
            n.ReferenceLevel = openingRms / expected;
            return;
        }

        double drift = 20.0 * Math.Log10((openingRms / expected) / reference);
        if (Math.Abs(drift) > SoundingDriftDb)
        {
            n.ReferenceLevel = null;
            MarkSoundingDue(sender, SampleCount);
            }
    }

    /// <summary>
    /// Anchors this receiver's scale from a known transmitter: class 2, with one more hop than the figure it came from.
    /// A host-given class 1 anchor is never replaced; a class 2 one is only replaced by one with fewer hops.
    /// </summary>
    private bool TryAnchor(double unitsPerKhz, int hops)
    {
        if (!(unitsPerKhz > 0) || double.IsInfinity(unitsPerKhz))
        {
            return false;
        }

        if (_receiveUnitsPerKhz is not null && (_receiveAnchorClass == CalibrationCodec.AnchorDemodulator || (_receiveAnchorClass == CalibrationCodec.AnchorTransmitter && hops >= _receiveAnchorHops)))
        {
            return false;
        }

        _receiveUnitsPerKhz = unitsPerKhz;
        _receiveAnchorClass = CalibrationCodec.AnchorTransmitter;
        _receiveAnchorHops = hops;
        return true;
    }

    // ---- when soundings are due, and the transmission itself ----

    /// <summary>Notes that a neighbour has shown the "measures soundings" flag: first contact makes a sounding due when the channel is next idle, then daily.</summary>
    private void NoteCapability(int sender, int capability)
    {
        if (SoundingsSuspended || (capability & CalibrationCodec.FeatureMeasuresSoundings) == 0 || sender == 0 || sender == _number || _number == 0 || Callsign is null)
        {
            return;
        }

        NeighbourSounding n = Neighbour(sender);
        n.Measures = true;
        if (!n.Sounded && n.DueAt == long.MaxValue && n.TheirDeviationKhz is null)
        {
            // First contact. A neighbour whose sounding we have already measured needs no sounding from us; the daily
            // one starts a day from now.
            MarkSoundingDue(sender, SampleCount);
        }
    }

    private NeighbourSounding Neighbour(int number)
    {
        if (!_soundings.TryGetValue(number, out NeighbourSounding? n))
        {
            n = new NeighbourSounding();
            _soundings[number] = n;
        }

        return n;
    }

    /// <summary>Marks a sounding to one neighbour due at <paramref name="at"/> and wakes the scheduler.</summary>
    private void MarkSoundingDue(int number, long at)
    {
        NeighbourSounding n = Neighbour(number);
        n.Measures = true;
        if (at < n.DueAt)
        {
            n.DueAt = at;
        }

        ScheduleSoundingCheck();
    }

    private void ScheduleSoundingCheck()
    {
        long now = SampleCount;
        long at = long.MaxValue;
        foreach (NeighbourSounding n in _soundings.Values)
        {
            if (n.Measures && n.DueAt < at)
            {
                at = n.DueAt;
            }
        }

        if (at == long.MaxValue)
        {
            return;
        }

        if (_queuedCount != 0)
        {
            at = now + SampleRate;
        }
        else if (now - ClearSince < SoundingClearSamples)
        {
            at = Math.Max(now + 1, ClearSince + SoundingClearSamples);
        }

        if (at <= now)
        {
            at = now + 1;
        }

        if (_soundingTimerAt != -1)
        {
            if (at >= _soundingTimerAt)
            {
                return;
            }

            CancelTimer(_soundingTimer);
        }

        _soundingTimerAt = at;
        _soundingTimer = ScheduleAt(at, OnSoundingTimer);
    }

    private void OnSoundingTimer()
    {
        _soundingTimerAt = -1;
        EnsureSoundingRequest();
    }

    /// <summary>Keeps the one request that stands for the soundings owed, made when one is due and the channel has been clear for 30 s with nothing of the host's queued.</summary>
    private void EnsureSoundingRequest()
    {
        long now = SampleCount;
        int target = 0;
        long earliest = long.MaxValue;
        foreach (KeyValuePair<int, NeighbourSounding> kv in _soundings)
        {
            if (kv.Value.Measures && kv.Value.DueAt <= now && kv.Value.DueAt < earliest)
            {
                earliest = kv.Value.DueAt;
                target = kv.Key;
            }
        }

        ChannelAccess.Request? request = _soundingRequest;
        if (target == 0)
        {
            if (request is { State: ChannelAccess.RequestState.Waiting })
            {
                _access.Remove(request);
            }

            ScheduleSoundingCheck();
            return;
        }

        if (_soundingBuilt)
        {
            return;
        }

        if (_queuedCount != 0 || now - ClearSince < SoundingClearSamples || _number == 0 || Callsign is null)
        {
            ScheduleSoundingCheck();
            return;
        }

        _soundingTarget = target;
        if (request is null)
        {
            _soundingRequest = new ChannelAccess.Request();
            _access.Enqueue(_soundingRequest, TransmitClass.Ordinary);
        }
        else if (request.State == ChannelAccess.RequestState.Done)
        {
            _access.Enqueue(request, TransmitClass.Ordinary);
        }
    }

    /// <summary>The request has been granted and the channel is clear, with nothing queued: build the sounding, six steps the first time and seven once a result has come back.</summary>
    private bool PrepareSounding(ChannelAccess.Request request)
    {
        if (_soundingBuilt)
        {
            return true;
        }

        if (_queuedCount != 0 || SampleCount - ClearSince < SoundingClearSamples || _number == 0 || Callsign is null)
        {
            ScheduleSoundingCheck();
            return false;
        }

        int steps = _fullLadder ? 7 : 6;
        BurstHeader header = BurstHeader.SoundingBurst(_number, _soundingTarget, steps);
        _renderer ??= NewRenderer();
        int total = _renderer.SoundingSamples(steps);
        float[] audio = RentAudio(total);
        _renderer.RenderSounding(header, audio);
        _soundingAudio = audio;
        _soundingBuilt = true;
        request.Samples = audio.AsMemory(0, total);
        request.Modem = new ModemSentEvent(ModemSentKind.Sounding, StandardFormats.FirstContact);
        return true;
    }

    private void OnSoundingStarted()
    {
        _soundingsSent++;
        _soundingStartedAt = SampleCount;
        if (_soundings.TryGetValue(_soundingTarget, out NeighbourSounding? n))
        {
            n.Sounded = true;
        }

        }

    private void OnSoundingEnded()
    {
        if (_soundingAudio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _soundingAudio = null;
        _soundingBuilt = false;
        if (_soundings.TryGetValue(_soundingTarget, out NeighbourSounding? n))
        {
            n.DueAt = Math.Max(SampleCount, _soundingStartedAt) + _soundingInterval;
            n.ReferenceLevel = null;
        }

        _soundingTarget = 0;
        EnsureSoundingRequest();
        ScheduleSoundingCheck();
    }

    /// <summary>Takes back a sounding that was built and not put on air (the station's number changed): it is built again when the rules grant it.</summary>
    private void DiscardSounding()
    {
        if (!_soundingBuilt || _soundingRequest is not { State: not ChannelAccess.RequestState.Started } request)
        {
            return;
        }

        if (_soundingAudio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _soundingAudio = null;
        _soundingBuilt = false;
        _access.TakeBack(request);
        if (_soundings.TryGetValue(_soundingTarget, out NeighbourSounding? n))
        {
            n.DueAt = Math.Min(n.DueAt, SampleCount);
        }

        EnsureSoundingRequest();
    }

    /// <summary>A station forgotten, or a number with a new id: its sounding state goes with it.</summary>
    private void ForgetSounding(int number) => _soundings.Remove(number);
}

// ---- the Calibration item's own burst, when nothing else goes that way ----

public sealed partial class Station
{
    /// <summary>The calibration burst waits this long for a data burst to the same station to carry the item, as a requested report waits for data.</summary>
    private static long CalibrationWaitSamples => AskedReportWaitSamples;

    private void ScheduleCalibrationTimer()
    {
        long now = SampleCount;
        long due = long.MaxValue;
        foreach (OwedCalibration owed in _calibrationOwed.Values)
        {
            if (owed.Due > now && owed.Due < due)
            {
                due = owed.Due;
            }
        }

        if (due == long.MaxValue)
        {
            if (_calibrationTimerAt >= 0)
            {
                CancelTimer(_calibrationTimer);
                _calibrationTimerAt = -1;
            }

            return;
        }

        if (_calibrationTimerAt >= 0)
        {
            if (_calibrationTimerAt <= due)
            {
                return;
            }

            CancelTimer(_calibrationTimer);
        }

        _calibrationTimerAt = due;
        _calibrationTimer = ScheduleAt(due, OnCalibrationTimer);
    }

    private void OnCalibrationTimer()
    {
        _calibrationTimerAt = -1;
        EnsureCalibrationRequest();
    }

    /// <summary>Keeps the one request for a calibration burst that has waited for data and got none.</summary>
    private void EnsureCalibrationRequest()
    {
        long now = SampleCount;
        int dest = 0;
        long due = long.MaxValue;
        foreach (KeyValuePair<int, OwedCalibration> kv in _calibrationOwed)
        {
            if (kv.Value.Due <= now && kv.Value.Due < due)
            {
                due = kv.Value.Due;
                dest = kv.Key;
            }
        }

        ChannelAccess.Request? request = _calibrationRequest;
        if (dest == 0)
        {
            if (request is { State: ChannelAccess.RequestState.Waiting })
            {
                _access.Remove(request);
            }

            ScheduleCalibrationTimer();
            return;
        }

        if (_calibrationBuilt)
        {
            return;
        }

        _calibrationDest = dest;
        if (request is null)
        {
            _calibrationRequest = new ChannelAccess.Request();
            _access.Enqueue(_calibrationRequest, TransmitClass.Report);
        }
        else if (request.State == ChannelAccess.RequestState.Done)
        {
            _access.Enqueue(request, TransmitClass.Report);
        }

        ScheduleCalibrationTimer();
    }

    private bool PrepareCalibration(ChannelAccess.Request request)
    {
        if (_calibrationBuilt)
        {
            return true;
        }

        if (!_calibrationOwed.TryGetValue(_calibrationDest, out OwedCalibration? owed) || _calibrationDest == 0)
        {
            return false;
        }

        double now = ClockSeconds(SampleCount);
        LinkChoice choice = _link.Choose(_calibrationDest, now);
        int itemCount = 0;
        if (TryWriteDeviation(out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.TransmitTag, _deviationValue.AsMemory());
        }

        _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.CalibrationTag, owed.Value.AsMemory());
        var prelude = new PayloadPrelude(false, _link.ReportFor(_calibrationDest), false, CapabilityWord);
        int length = PayloadCodec.Pack(prelude, _addressItems.AsSpan(0, itemCount), default, _payload);
        int symbols = PayloadCodec.SymbolsFor(choice.Format, length)!.Value;
        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        _renderer ??= NewRenderer();
        int total = _renderer.SamplesFor(choice.Format, symbols);
        float[] audio = RentAudio(total);
        _renderer.RenderData(BurstHeader.Data(_number, _calibrationDest, choice.Format, symbols, number), _payload.AsSpan(0, length), audio);
        _calibrationAudio = audio;
        _calibrationBuilt = true;
        request.Samples = audio.AsMemory(0, total);
        request.Modem = new ModemSentEvent(ModemSentKind.Calibration, choice.Format);
        return true;
    }

    private void OnCalibrationStarted()
    {
        _calibrationOwed.Remove(_calibrationDest);
        EnsureCalibrationRequest();
    }

    private void OnCalibrationEnded()
    {
        if (_calibrationAudio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _calibrationAudio = null;
        _calibrationBuilt = false;
        _calibrationDest = 0;
        EnsureCalibrationRequest();
        ScheduleCalibrationTimer();
    }

    private void DiscardCalibration()
    {
        if (!_calibrationBuilt || _calibrationRequest is not { State: not ChannelAccess.RequestState.Started } request)
        {
            return;
        }

        if (_calibrationAudio is { } audio)
        {
            _freeAudio.Push(audio);
        }

        _calibrationAudio = null;
        _calibrationBuilt = false;
        _access.TakeBack(request);
        EnsureCalibrationRequest();
    }
}
