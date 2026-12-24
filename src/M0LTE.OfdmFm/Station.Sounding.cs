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

    /// <summary>How long a measured figure is kept before it counts as unknown again: 24 hours, the design's memory for calibration.</summary>
    internal const long CalibrationMaxAgeSamples = 24L * 60L * 60L * SampleRate;

    /// <summary>A calibration item is accepted only from a station this one sounded this recently, samples: 5 minutes.</summary>
    internal const long CalibrationAcceptSamples = 5L * 60L * SampleRate;

    /// <summary>A drift in a neighbour's bursts may invalidate its figure at most this often: one hour.</summary>
    internal const long DriftLimitSamples = 60L * 60L * SampleRate;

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
    private readonly byte[] _calibrationValue = new byte[CalibrationCodec.CalibrationBytes];
    private double? _receiveUnitsPerKhz;
    private int _receiveAnchorClass = CalibrationCodec.AnchorNone;
    private int _receiveAnchorHops;
    private double? _ownDeviationKhz;
    private int _ownAnchorClass = CalibrationCodec.AnchorNone;
    private int _ownAnchorHops;
    private double? _ownOnsetDbfs;
    private long _ownDeviationAt = long.MinValue;
    private long _calibrationMaxAge = CalibrationMaxAgeSamples;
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

        /// <summary>When the due time was set, so that a just-heard station is not pruned before its link record is written.</summary>
        public long MarkedAt = long.MinValue / 2;

        /// <summary>A sounding was due and none fits the cap.</summary>
        public bool HeldBack;

        /// <summary>A sounding has gone to them since the station got its identity.</summary>
        public bool Sounded;

        /// <summary>Their advertised peak deviation at full scale and how they are anchored, from their Transmit item.</summary>
        public double? TheirDeviationKhz;
        public int TheirAnchorClass;
        public int TheirAnchorHops;

        /// <summary>The level an ordinary burst from them is expected to be, in the receiver's units: the reference a drift is measured against.</summary>
        public double? ReferenceLevel;

        /// <summary>The format the reference was taken at; a burst at another format, drive or opening is not comparable.</summary>
        public int ReferenceFormat = -1;

        /// <summary>When this station last put a sounding to them, and when their last Calibration item for it arrived.</summary>
        public long LastSoundingSentAt = long.MinValue;
        public long LastCalibrationAt = long.MinValue;

        /// <summary>Soundings sent without a Calibration coming back since, for the retry backoff.</summary>
        public int Attempts;

        /// <summary>When a drift last invalidated their figure, for the rate limit.</summary>
        public long DriftAt = long.MinValue / 2;

    }

    private sealed record OwnDeviation(int Station, double Khz, int AnchorClass, int Hops, double? OnsetDbfs, long At);

    /// <summary>A Calibration item waiting for the next burst to its sender, or for a burst of its own if none goes.</summary>
    private sealed class OwedCalibration
    {
        public byte[] Value = [];
        public long Due;
    }

    /// <summary>The age at which a measured figure counts as unknown, samples. A test's seam: it is 24 hours and a test sets it shorter.</summary>
    internal long CalibrationMaxAge
    {
        get => _calibrationMaxAge;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _calibrationMaxAge = value;
        }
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

    /// <summary>The station's own peak deviation at full scale in kHz, when a neighbour has measured it and it is not older than the design's 24 hours. It ages between bursts, never while one is being built (<see cref="KeepWithinCap"/>).</summary>
    internal double? OwnDeviationKhz => _ownDeviationKhz;

    /// <summary>How many soundings have gone on air.</summary>
    internal long SoundingsSent => _soundingsSent;

    /// <summary>The steps the last sounding was built with, for a test.</summary>
    internal int LastSoundingSteps { get; private set; }

    /// <summary>This station's receiver scale, for a test.</summary>
    internal double? ReceiveUnitsForTest => _receiveUnitsPerKhz;

    /// <summary>Gives this station a measured figure for its own deviation, as a Calibration item would, for a test.</summary>
    internal void TellOwnDeviationForTest(int measurer, double khz, int anchorClass = CalibrationCodec.AnchorDemodulator, int hops = 0, double? onsetDbfs = null) =>
        NoteOwnDeviation(measurer, khz, anchorClass, hops, onsetDbfs, SampleCount);

    /// <summary>Gives this station a neighbour's advertised deviation, as its Transmit item would, for a test.</summary>
    internal void TellNeighbourDeviationForTest(int station, double khz, int anchorClass = CalibrationCodec.AnchorDemodulator, int hops = 0)
    {
        NeighbourSounding n = Neighbour(station);
        n.Measures = true;
        n.TheirDeviationKhz = khz;
        n.TheirAnchorClass = anchorClass;
        n.TheirAnchorHops = hops;
    }

    /// <summary>Notes a capability word as a prelude or identification would, for a test.</summary>
    internal void NoteCapabilityForTest(int station, int capability)
    {
        if (SoundingsSuspended)
        {
            return;
        }

        NoteCapability(station, capability);
    }

    /// <summary>A level check as a decoded burst would make, for a test.</summary>
    internal void NoteBurstLevelForTest(int station, BurstKind kind, int format, double openingRms) =>
        NoteBurstLevel(station, kind, format, openingRms);

    /// <summary>True when a sounding to a neighbour is due now, for a test.</summary>
    internal bool SoundingDueForTest(int station) =>
        _soundings.TryGetValue(station, out NeighbourSounding? n) && n.Measures && n.DueAt <= SampleCount;

    /// <summary>When this station last sounded a neighbour, for a test.</summary>
    internal long LastSoundingSentAtForTest(int station) =>
        _soundings.TryGetValue(station, out NeighbourSounding? n) ? n.LastSoundingSentAt : long.MinValue;

    /// <summary>When a neighbour's last Calibration item for this station arrived, for a test.</summary>
    internal long LastCalibrationAtForTest(int station) =>
        _soundings.TryGetValue(station, out NeighbourSounding? n) ? n.LastCalibrationAt : long.MinValue;

    /// <summary>When a sounding to a neighbour is due, for a test; <see cref="long.MaxValue"/> when none is.</summary>
    internal long SoundingDueAtForTest(int station) =>
        _soundings.TryGetValue(station, out NeighbourSounding? n) ? n.DueAt : long.MaxValue;

    /// <summary>The retry delay after a sounding got no answer, for a test.</summary>
    internal static long RetryDelayForTest(int attempts) => RetryDelay(attempts);

    /// <summary>Sets the receiver anchor as a sounding or an opening would, for a test.</summary>
    internal bool AnchorForTest(double unitsPerKhz, int hops, bool fromSounding) => TryAnchor(unitsPerKhz, hops, fromSounding);

    /// <summary>Owes a Calibration item to a station, as a measured sounding would, for a test of a burst's room.</summary>
    internal void OweCalibrationForTest(int station) =>
        _calibrationOwed[station] = new OwedCalibration { Value = [0, 0, 0, 0], Due = SampleCount };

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

    /// <summary>The capability word's flags this station advertises by default: it measures soundings. The tuning flag is added by <c>CapabilitySent</c> while the drive is on.</summary>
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
                    if (khz > 0 && anchorClass is CalibrationCodec.AnchorDemodulator or CalibrationCodec.AnchorTransmitter)
                    {
                        n.TheirDeviationKhz = khz;
                    }
                }
            }
            else if (tag == CalibrationCodec.CalibrationTag && addressedToUs)
            {
                if (CalibrationCodec.TryReadCalibration(value, out double khz, out int anchorClass, out int hops, out double? onsetDbfs, out _, out _))
                {
                    _calibrationsReceived++;
                    NeighbourSounding n = Neighbour(sender);
                    bool invited = n.LastSoundingSentAt != long.MinValue && burstEnd - n.LastSoundingSentAt <= CalibrationAcceptSamples;
                    if (invited && khz > 0 && anchorClass is CalibrationCodec.AnchorDemodulator or CalibrationCodec.AnchorTransmitter)
                    {
                        n.LastCalibrationAt = burstEnd;
                        NoteOwnDeviation(sender, khz, anchorClass, hops, onsetDbfs, burstEnd);
                    }
                }
            }
        }
    }

    /// <summary>Records a measurer's figure for this station's own deviation, keeping at most two and preferring the highest (which the design says wins).</summary>
    private void NoteOwnDeviation(int measurer, double khz, int anchorClass, int hops, double? onsetDbfs, long at)
    {
        for (int i = _ownDeviations.Count - 1; i >= 0; i--)
        {
            if (_ownDeviations[i].Station == measurer)
            {
                _ownDeviations.RemoveAt(i);
            }
        }

        _ownDeviations.Add(new OwnDeviation(measurer, khz, anchorClass, hops, onsetDbfs, at));
        PruneOwnDeviations(at);
        OwnDeviation best = _ownDeviations[0];
        _ownDeviationKhz = best.Khz;
        _ownAnchorClass = best.AnchorClass;
        _ownAnchorHops = best.Hops;
        _ownOnsetDbfs = BestOnset();
        _ownDeviationAt = best.At;
        if (_soundings.TryGetValue(measurer, out NeighbourSounding? n))
        {
            n.Attempts = 0;
        }

        AfterCalibration();
        DiscardBuiltBursts(cappedOnly: true);
    }

    /// <summary>Drops measured figures older than the design's 24 hours, and recomputes the highest that is left.</summary>
    private void PruneOwnDeviations(long now)
    {
        for (int i = _ownDeviations.Count - 1; i >= 0; i--)
        {
            if (now - _ownDeviations[i].At > _calibrationMaxAge)
            {
                _ownDeviations.RemoveAt(i);
            }
        }

        if (_ownDeviations.Count == 0)
        {
            _ownDeviationKhz = null;
            _ownAnchorClass = CalibrationCodec.AnchorNone;
            _ownAnchorHops = 0;
            _ownOnsetDbfs = null;
            _ownDeviationAt = long.MinValue;
            AfterCalibration();
            return;
        }

        _ownDeviations.Sort((a, b) => b.Khz.CompareTo(a.Khz));
        if (_ownDeviations.Count > 2)
        {
            _ownDeviations.RemoveRange(2, _ownDeviations.Count - 2);
        }

        OwnDeviation best = _ownDeviations[0];
        _ownDeviationKhz = best.Khz;
        _ownAnchorClass = best.AnchorClass;
        _ownAnchorHops = best.Hops;
        _ownOnsetDbfs = BestOnset();
        _ownDeviationAt = best.At;
        AfterCalibration();
    }

    /// <summary>The onset of limiting the figures in hand measured: the most limiting one, so a single limiter is not overlooked. Null when none measured one.</summary>
    private double? BestOnset()
    {
        double? best = null;
        foreach (OwnDeviation own in _ownDeviations)
        {
            if (own.OnsetDbfs is double onset && (best is null || onset < best.Value))
            {
                best = onset;
            }
        }

        return best;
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
        // lets an unanchored receiver anchor itself: the sounding's line at full scale, in audio units, over their known
        // kHz is this receiver's own units per kHz. The line is used, not a single step, so one step's noise or a
        // collided edge cannot set a wrong scale.
        if ((_receiveUnitsPerKhz is null || _receiveAnchorClass != CalibrationCodec.AnchorDemodulator)
            && n.TheirDeviationKhz is { } theirKhz && theirKhz > 0 && measurement.AudioAtFullScale > 0)
        {
            if (TryAnchor(measurement.AudioAtFullScale / theirKhz, Math.Min(15, n.TheirAnchorHops + 1), fromSounding: true))
            {
                measurement = SoundingMeasurement.Measure(ReceiveLayout, CaptureOf(job), job.Pre, steps, _receiveUnitsPerKhz);
            }
        }

        if (measurement.PeakDeviationKhz is { } measured)
        {
            n.TheirDeviationKhz = measured;
            n.TheirAnchorClass = _receiveAnchorClass;
            n.TheirAnchorHops = _receiveAnchorHops;
        }

        n.ReferenceLevel = null;
        _link.NoteDriveOnset(sender, measurement.OnsetDbfs);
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
    private void NoteBurstLevel(int sender, BurstKind kind, int format, double openingRms, int driveOffsetDb = 0)
    {
        if (sender == 0 || sender == _number || openingRms <= 0 || !_soundings.TryGetValue(sender, out NeighbourSounding? n))
        {
            return;
        }

        if (kind is not (BurstKind.Data or BurstKind.Identification)
            || n.TheirDeviationKhz is not { } theirKhz || theirKhz <= 0
            || n.TheirAnchorClass is not (CalibrationCodec.AnchorDemodulator or CalibrationCodec.AnchorTransmitter))
        {
            return;
        }

        double driveDb = StandardFormats.Describe(format).DriveDb + driveOffsetDb;
        if (_link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null && nb.TransmitLimits.Known)
        {
            byte limit = nb.TransmitLimits.MaxDrive(StandardFormats.Describe(format).Top);
            if (limit == TransmitLimits.NotUsed)
            {
                // Sent below drive 0 by an amount that is not announced: its level says nothing about their deviation.
                return;
            }

            if (limit < driveDb)
            {
                driveDb = limit;
            }
        }

        double drive = Math.Pow(10, driveDb / 20.0);
        double expectedDeviation = theirKhz * BurstRenderer.RmsFull * drive;
        if (_receiveUnitsPerKhz is null)
        {
            // An opening's absolute level is not a safe anchor: it depends on the format's drive, the receiver's
            // filtering and the burst's own clipping. A receiver anchors from the fitted ladder of a sounding, whose
            // line and linearity are its own check; ordinary bursts are only a level check once it is anchored.
            return;
        }

        double expected = expectedDeviation * _receiveUnitsPerKhz.Value;
        if (expected <= 0)
        {
            return;
        }

        if (n.ReferenceLevel is not { } reference || n.ReferenceFormat != format)
        {
            n.ReferenceLevel = openingRms / expected;
            n.ReferenceFormat = format;
            return;
        }

        double drift = 20.0 * Math.Log10((openingRms / expected) / reference);
        if (Math.Abs(drift) > SoundingDriftDb && SampleCount - n.DriftAt > DriftLimitSamples)
        {
            // The level of their bursts moved. That says nothing about this station's transmitter, so this station does
            // not sound anyone; the figure held for them is no longer trusted and their next sounding will replace it.
            // An hour's limit keeps a link that changes format or drive from invalidating a figure on every burst.
            n.ReferenceLevel = null;
            n.TheirDeviationKhz = null;
            n.DriftAt = SampleCount;
            for (int i = _ownDeviations.Count - 1; i >= 0; i--)
            {
                if (_ownDeviations[i].Station == sender)
                {
                    _ownDeviations.RemoveAt(i);
                }
            }

            PruneOwnDeviations(SampleCount);
        }
    }

    /// <summary>
    /// Anchors this receiver's scale from a known transmitter: class 2, with one more hop than the figure it came from.
    /// A host-given class 1 anchor is never replaced; a class 2 one is only replaced by one with fewer hops.
    /// </summary>
    private bool TryAnchor(double unitsPerKhz, int hops, bool fromSounding = false)
    {
        if (!(unitsPerKhz > 0) || double.IsInfinity(unitsPerKhz))
        {
            return false;
        }

        if (_receiveUnitsPerKhz is { } current)
        {
            if (_receiveAnchorClass == CalibrationCodec.AnchorDemodulator)
            {
                return false;
            }

            if (hops > _receiveAnchorHops)
            {
                return false;
            }

            // An equal-hop scale is replaced only by a sounding's verified ladder, and only when it differs by more
            // than 1 dB: a receiver volume changed under a class 2 anchor is then corrected, while burst-to-burst
            // scatter is not.
            if (hops == _receiveAnchorHops)
            {
                double change = Math.Abs(20.0 * Math.Log10(unitsPerKhz / current));
                if (!fromSounding || change <= 1.0)
                {
                    return false;
                }
            }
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
        if (n.Sounded || n.DueAt != long.MaxValue)
        {
            return;
        }

        PruneOwnDeviations(SampleCount);
        if (_ownDeviations.Any(o => o.Station == sender))
        {
            // We already hold a figure from this measurer: first contact is covered, and the daily refresh is a day away.
            n.Sounded = true;
            n.DueAt = SampleCount + _soundingInterval;
            return;
        }

        if (_ownDeviations.Count >= 2)
        {
            // At most two measurers: a third neighbour is not asked while two fresh figures are held. An expired figure
            // drops out above, and then a new neighbour is asked.
            return;
        }

        MarkSoundingDue(sender, SampleCount);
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
        if (!_soundings.TryGetValue(number, out NeighbourSounding? n) || !n.Measures)
        {
            return;
        }

        if (at < n.DueAt)
        {
            n.DueAt = at;
        }

        n.MarkedAt = SampleCount;
        ScheduleSoundingCheck();
    }

    private void ScheduleSoundingCheck()
    {
        long now = SampleCount;
        PruneSoundings();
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

    /// <summary>
    /// Drops the sounding state of neighbours the link has forgotten: ten minutes unheard, as for every other thing the
    /// station knew of them, so a station does not keep a daily sounding going to someone long gone.
    /// </summary>
    private void PruneSoundings()
    {
        if (_soundings.Count == 0)
        {
            return;
        }

        double now = ClockSeconds(SampleCount);
        List<int>? gone = null;
        foreach (KeyValuePair<int, NeighbourSounding> kv in _soundings)
        {
            if (SampleCount - kv.Value.MarkedAt <= 5L * SampleRate)
            {
                continue; // just heard and marked; its link record may not have been written yet
            }

            if (!_link.TryGetNeighbour(kv.Key, out LinkNeighbour? nb) || nb?.LastHeard is not double heard || now - heard > LinkAdaptation.ForgetSeconds)
            {
                (gone ??= []).Add(kv.Key);
            }
        }

        if (gone is not null)
        {
            foreach (int who in gone)
            {
                _soundings.Remove(who);
            }
        }
    }

    /// <summary>Keeps the one request that stands for the soundings owed, made when one is due and the channel has been clear for 30 s with nothing of the host's queued.</summary>
    private void EnsureSoundingRequest()
    {
        long now = SampleCount;
        PruneSoundings();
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

        if (SoundingStepsWithinCap() == 0)
        {
            HoldSoundingBack(target);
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

    /// <summary>The request has been granted and the channel is clear, with nothing queued: build the first sounding, five steps to -6 dBFS or fewer under a tight cap. The full seven wait for the cap join.</summary>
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

        // Five steps, to -6 dBFS, or as many as the cap has room for: the sixth and seventh wait for the cap join, which is what says full scale fits.
        int steps = SoundingStepsWithinCap();
        if (steps == 0)
        {
            HoldSoundingBack(_soundingTarget);
            return false;
        }

        LastSoundingSteps = steps;
        BurstHeader header = BurstHeader.SoundingBurst(_number, _soundingTarget, steps);
        _renderer ??= NewRenderer();
        _renderer.LeadSamples = BurstRenderer.DefaultLeadSamples;
        int total = _renderer.SoundingSamples(steps);
        float[] audio = RentAudio(total);
        ClampRenderer(StandardFormats.FirstContact, out _soundingHeldTo);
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
            n.LastSoundingSentAt = SampleCount;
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
            // A sounding that got no Calibration back is tried again sooner, 5, 20 and 60 minutes, then daily. A
            // station with no figure therefore does not run unverified for a day after one collision.
            long started = Math.Max(SampleCount, _soundingStartedAt);
            bool answered = n.LastCalibrationAt >= _soundingStartedAt;
            if (answered)
            {
                n.Attempts = 0;
                n.DueAt = started + _soundingInterval;
            }
            else
            {
                n.Attempts++;
                n.DueAt = started + RetryDelay(n.Attempts);
            }

            n.ReferenceLevel = null;
        }

        _soundingTarget = 0;
        EnsureSoundingRequest();
        ScheduleSoundingCheck();
    }

    /// <summary>How long to wait for a sounding that got no Calibration back: 5, 20 and 60 minutes, then the daily interval.</summary>
    private static long RetryDelay(int attempts) => attempts switch
    {
        <= 1 => 5L * 60L * SampleRate,
        2 => 20L * 60L * SampleRate,
        3 => 60L * 60L * SampleRate,
        _ => SoundingIntervalSamples,
    };

    /// <summary>Takes back a sounding that was built and not put on air (the station's number or its limits changed): it is built again when the rules grant it.</summary>
    private void DiscardSounding(AccessCause cause)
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
        _access.TakeBack(request, cause);
        if (_soundings.TryGetValue(_soundingTarget, out NeighbourSounding? n))
        {
            n.DueAt = Math.Min(n.DueAt, SampleCount);
        }

        EnsureSoundingRequest();
    }

    /// <summary>
    /// The ladder steps a sounding may carry under the cap: the most, up to five, whose tone and multitone fit it on their own at the deviation the cap assumes, or 0 when none does. The
    /// opening is held to the cap apart, so the whole sounding then fits too. Five with no cap.
    /// </summary>
    private int SoundingStepsWithinCap()
    {
        if (_occupiedBandwidthKhz is not double cap || TransmitLimitsIgnored)
        {
            return Sounding.FirstSoundingSteps;
        }

        int steps = Sounding.FirstSoundingSteps;
        while (steps > 0 && OccupiedBandwidth.SoundingToneKhz(steps, PeakDeviationKhz) > cap)
        {
            steps--;
        }

        return steps;
    }

    /// <summary>No sounding fits the cap: say so, and look again in a day or when the cap or the deviation changes (<see cref="ReviewHeldSoundings"/>).</summary>
    private void HoldSoundingBack(int target)
    {
        if (_soundings.TryGetValue(target, out NeighbourSounding? n))
        {
            n.HeldBack = true;
            n.DueAt = SampleCount + _soundingInterval;
        }

        if (WantsFlow() && _occupiedBandwidthKhz is double cap)
        {
            Flow(TraceText.SoundingDoesNotFit(StationName(target), cap, PeakDeviationKhz));
        }

        ScheduleSoundingCheck();
    }

    /// <summary>The cap or the deviation it assumes changed: the soundings held back may fit now.</summary>
    private void ReviewHeldSoundings()
    {
        bool any = false;
        foreach (NeighbourSounding n in _soundings.Values)
        {
            if (n.HeldBack)
            {
                n.HeldBack = false;
                n.DueAt = SampleCount;
                any = true;
            }
        }

        if (any)
        {
            ScheduleSoundingCheck();
        }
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
        if (TryWriteTransmit(out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.TransmitTag, _transmitItemValue);
        }

        _addressItems[itemCount++] = new ExtensionItem(CalibrationCodec.CalibrationTag, owed.Value.AsMemory());
        if (TryWriteTune(_calibrationDest, 0, choice.Format, out _))
        {
            _addressItems[itemCount++] = new ExtensionItem(DriveTuningCodec.TuneTag, _tuneItemValue);
        }

        var prelude = new PayloadPrelude(false, _link.ReportFor(_calibrationDest), false, CapabilitySent);
        int length = PayloadCodec.Pack(prelude, _addressItems.AsSpan(0, itemCount), default, _payload);
        int symbols = PayloadCodec.SymbolsFor(choice.Format, length)!.Value;
        int number = _burstNumber;
        _burstNumber = (_burstNumber + 1) & 15;
        _renderer ??= NewRenderer();
        _renderer.LeadSamples = LeadFor(_calibrationDest);
        int total = _renderer.SamplesFor(choice.Format, symbols);
        float[] audio = RentAudio(total);
        _renderer.DriveOffsetDb = 0;
        ClampRenderer(choice.Format, out _calibrationHeldTo);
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

    private void DiscardCalibration(AccessCause cause)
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
        _access.TakeBack(request, cause);
        EnsureCalibrationRequest();
    }
}
