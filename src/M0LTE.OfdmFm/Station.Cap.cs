namespace M0LTE.OfdmFm;

// The occupied-bandwidth cap (#887, slice 1): the one setting the station has, the per-band transmit limits it leaves, and the clamp that
// holds every burst to them. The band limits are worked out from the occupied-bandwidth table in OccupiedBandwidth from the station's
// assumed peak deviation; until calibration exists the trace says the cap is unverified.
//
// The limits are held for each of the sixteen top edges of the standard formats, for payloads that start at the first tone. A raised low edge can be a little wider and
// has figures of its own, so the station holds such a burst lower where that matters (OwnDriveLimit), below drive 0 if it must. The announcement does not say so: a
// receiver judges the burst at its top's limit and reads the path as that much worse, the safe side.
//
// The station announces its limits in a Transmit item in every identification burst and, beside the capability word, in the extension block
// of a burst to one station. A receiver keeps what a neighbour announces, leaves out a band the neighbour does not use, and judges every other
// format at the drive the limit leaves it, which is what the neighbour renders it at. An
// older station skips the item and is treated as having none, which is always safe: it may recommend a format the capped station renders
// at a lower drive, and it decodes that burst and reads the path as worse by up to the reduction.

public sealed partial class Station
{
    private double? _occupiedBandwidthKhz;
    private TransmitLimits _ownTransmitLimits = TransmitLimits.Unknown;
    private bool _capLineSaid;
    private readonly byte[] _transmitItemValue = new byte[TransmitLimits.TopBytes + CalibrationCodec.DeviationBytes];
    private double? _capPeakDeviationKhz;
    private bool _capVerified;
    private double _lastDeviationKhz;
    private readonly Dictionary<double, double> _toneLevels = [];
    private (double CapKhz, double DeviationKhz) _toneLevelsFor;
    private HeldTo _burstHeldTo;
    private HeldTo _reportHeldTo;
    private HeldTo _identHeldTo;
    private HeldTo _clashHeldTo;
    private HeldTo _soundingHeldTo;
    private HeldTo _calibrationHeldTo;

    /// <summary>The cap and the deviation a built burst was held to; no cap when there was none.</summary>
    private readonly record struct HeldTo(double? CapKhz, double DeviationKhz);

    /// <summary>
    /// The occupied bandwidth the station's radio signal may not exceed, kHz: the ITU's 99 percent power bandwidth (Radio Regulations 1.153),
    /// measured over the whole burst and over its opening, which is the widest window of a burst and is sent on a wider band than the payload for most
    /// formats. Absent (the default) is no cap, as the station has always been. It is not a channel
    /// spacing: on 12.5 kHz channel spacing an emission is normally 11 kHz wide (11K0), and on 25 kHz spacing 16 kHz (16K0), so an operator on
    /// 12.5 kHz sets 11, not 12.5.
    /// <para>
    /// The station holds every burst it renders to the limit the cap leaves its band, and the limit is the lower of what the payload band and the
    /// opening band fit: a band that does not fit even at drive 0 is not chosen, and a band that does is used with the format's own drive clamped to what
    /// fits. The limits are announced to neighbours in the Transmit item, so a
    /// station that knows them judges formats at the drive they leave and leaves out a band they do not use. The figure is unverified until the transmitter's deviation is calibrated: the table is
    /// read for a transmitter whose full scale is <see cref="AssumedPeakDeviationKhz"/> of peak deviation, and the trace says so.
    /// </para>
    /// When no band fits at drive 0, which a deviation above the assumed one can bring about, the station still sends its most robust format, below drive 0 by as much as the cap needs.
    /// It may be changed at any time: a burst built and not yet on the air is built again when the new cap allows it less, and <see cref="TransmitRequest"/> and <see cref="Dropped"/> may be raised before the setter returns. Audio thread, serialised with
    /// <see cref="Push"/>; throws from an event handler or a timer action.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Not a finite number of kilohertz, below what the narrowest burst occupies, or negative.</exception>
    public double? OccupiedBandwidthKhz
    {
        get => _occupiedBandwidthKhz;
        set
        {
            EnsureNotAdvancing();
            TransmitLimits limits = TransmitLimits.Unknown;
            if (value is double khz)
            {
                if (!double.IsFinite(khz) || khz <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), khz, "The occupied bandwidth is a positive number of kilohertz.");
                }

                double least = MinimumOccupiedBandwidthKhz;
                if (khz < least)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        khz,
                        $"A cap of {least.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} kHz or more is needed: the narrowest burst occupies that much at drive 0.");
                }

                _capPeakDeviationKhz = PeakDeviationKhz;
                _capVerified = _ownDeviationKhz is not null;
                limits = OccupiedBandwidth.LimitsFor(khz, PeakDeviationKhz);
            }

            _occupiedBandwidthKhz = value;
            _ownTransmitLimits = limits;
            _link.OwnTransmitLimits = limits;
            _capLineSaid = false;
            _advancing = true;
            try
            {
                if (WantsFlow())
                {
                    Flow(value is double set ? TraceText.CapSet(set) : TraceText.CapRemoved());
                }

                // This can take a burst back and build it again at once, which raises events: a handler may not call the station.
                DiscardBuiltBursts(cappedOnly: true);
                ReviewHeldSoundings();
            }
            finally
            {
                _advancing = false;
            }
        }
    }

    /// <summary>The peak deviation the table assumes until a calibration says otherwise, kHz. Slice 1 assumes the figure the model was checked against and says the cap is unverified.</summary>
    internal static double AssumedPeakDeviationKhz => OccupiedBandwidth.AssumedPeakDeviationKhz;

    /// <summary>
    /// The narrowest occupied bandwidth any burst can have, kHz: the 1.5 kHz band's first-contact format at drive 0, with the table's guard. A cap
    /// below it cannot be met by any burst the station can send, so <see cref="OccupiedBandwidthKhz"/> refuses one.
    /// </summary>
    public static double MinimumOccupiedBandwidthKhz => OccupiedBandwidth.MinimumCapKhz;

    /// <summary>
    /// The loudest a host may send a tone of its own, such as its Morse identification, and stay inside <see cref="OccupiedBandwidthKhz"/>: the tone's peak level in decibels to full scale, never
    /// over 0, and 0 with no cap. Full scale is that of the samples in <see cref="TransmitRequest"/>, so a gain the host puts on those goes on the tone too. Keying does not matter if its edges are
    /// shaped over a few milliseconds.
    /// <para>
    /// Ask just before each send: the answer moves when the cap is set and when a calibration arrives or grows old, and nothing is raised for it. It assumes a transmitter as sensitive at the tone's
    /// frequency as at 1 kHz, where a calibration measures it, and 5.85 kHz of peak deviation until there is one. Audio thread, or serialised with it; it may be called from an event handler.
    /// </para>
    /// </summary>
    /// <param name="toneHz">The tone's frequency, 100 to 8000 Hz.</param>
    /// <exception cref="ArgumentOutOfRangeException">The frequency is outside that range.</exception>
    public double LoudestToneDbfs(double toneHz)
    {
        if (!(toneHz is >= 100 and <= 8000))
        {
            throw new ArgumentOutOfRangeException(nameof(toneHz), toneHz, "A tone is 100 to 8000 Hz.");
        }

        if (_occupiedBandwidthKhz is not double cap)
        {
            return 0.0;
        }

        // Working one out takes milliseconds, and hosts ask on the audio thread: each is kept until the cap or the deviation is another.
        (double, double) heldTo = (cap, PeakDeviationKhz);
        if (_toneLevelsFor != heldTo || _toneLevels.Count >= 16)
        {
            _toneLevels.Clear();
            _toneLevelsFor = heldTo;
        }

        if (!_toneLevels.TryGetValue(toneHz, out double level))
        {
            level = OccupiedBandwidth.LoudestToneDbfs(toneHz, cap, PeakDeviationKhz);
            _toneLevels.Add(toneHz, level);
            ToneLevelsWorkedOut++;
        }

        return level;
    }

    /// <summary>How many times <see cref="LoudestToneDbfs"/> had to work its answer out, for tests.</summary>
    internal int ToneLevelsWorkedOut { get; private set; }

    /// <summary>The limits the station's own cap leaves, for tests and the trace.</summary>
    internal TransmitLimits OwnTransmitLimits => _ownTransmitLimits;

    /// <summary>
    /// A test's seam that makes the station behave as one built before the Transmit item: it neither sends nor reads the item, so it neither
    /// announces its limits nor honours a neighbour's. Such a station is the "older station" the design says must still interoperate. Not for a host.
    /// </summary>
    internal bool TransmitLimitsIgnored { get; set; }

    /// <summary>
    /// True when this station says anything in the Transmit item: a cap it must hold to, or a calibrated deviation for neighbours to anchor on. An
    /// older station shows nothing and is treated as having none.
    /// </summary>
    private bool AnnouncesTransmit => !TransmitLimitsIgnored && (_occupiedBandwidthKhz is not null || OwnDeviationKhz is not null);

    /// <summary>
    /// The ten bytes of the Transmit item's value: sixteen nibbles, the limit for each top edge (eight bytes), then the calibrated peak deviation at full
    /// scale and its anchor (0 and none when unknown). A reader takes the bytes it knows and skips the rest.
    /// </summary>
    private bool TryWriteTransmit(out ReadOnlySpan<byte> value)
    {
        if (!AnnouncesTransmit)
        {
            value = default;
            return false;
        }

        // A station with a figure but no cap announces every band at the highest drive: the receiver must not read the
        // item's zero (from an unknown set of limits) as a limit of drive 0.
        TransmitLimits limits = _ownTransmitLimits.Known ? _ownTransmitLimits : TransmitLimits.AllTops(TransmitLimits.Highest);
        limits.WriteBytes(_transmitItemValue.AsSpan(0, TransmitLimits.TopBytes));
        Span<byte> tail = _transmitItemValue.AsSpan(TransmitLimits.TopBytes);
        if (OwnDeviationKhz is { } khz)
        {
            CalibrationCodec.WriteDeviation(tail, khz, _ownAnchorClass, _ownAnchorHops);
        }
        else
        {
            tail.Clear();
        }

        value = _transmitItemValue;
        return true;
    }

    /// <summary>
    /// Holds the renderer to the drive the cap leaves <paramref name="format"/>'s band before the burst is rendered, and says in the detail trace when
    /// that is below the format's own drive. Nothing is rendered outside the cap: the station's format choice never picks a band the cap does not use, <see cref="Send"/> refuses one a host names, and
    /// the most robust format, the last resort, goes as far below drive 0 as the cap needs.
    /// </summary>
    /// <param name="format">The burst's format.</param>
    /// <param name="heldTo">What it is held to, kept with the burst so that it is built again if that tightens before it goes on the air.</param>
    private void ClampRenderer(int format, out HeldTo heldTo)
    {
        heldTo = new HeldTo(TransmitLimitsIgnored ? null : _occupiedBandwidthKhz, PeakDeviationKhz);
        _renderer ??= NewRenderer();
        if (!_ownTransmitLimits.Known || TransmitLimitsIgnored)
        {
            _renderer.MaxDriveDb = null;
            return;
        }

        FormatSpec spec = StandardFormats.Describe(format);
        double to = _occupiedBandwidthKhz is double most ? OccupiedBandwidth.SendDrive(format, _ownTransmitLimits, most, PeakDeviationKhz) : OwnDriveLimit(format) ?? 0.0;
        _renderer.MaxDriveDb = to;
        if (to + 1e-9 < spec.DriveDb && WantsDetail() && _occupiedBandwidthKhz is double cap)
        {
            Detail(TraceText.DriveClamped(spec.DriveDb, to, spec.Top, cap));
        }
    }

    /// <summary>
    /// Whether the burst about to be rendered for station <paramref name="dest"/> carries a probe, with the renderer set to the tones the cap permits one. A cap that permits no probe at all means none is sent.
    /// </summary>
    private bool SetProbe(int dest, double now) => _link.ProbeDue(dest, now, _pathGone[dest]) && SetProbe();

    /// <summary>The same for an identification, which always does.</summary>
    private bool SetProbe()
    {
        if (ProbesSuspended)
        {
            return false;
        }

        int? top = _occupiedBandwidthKhz is double cap && !TransmitLimitsIgnored ? OccupiedBandwidth.WidestProbe(cap, PeakDeviationKhz) : 0;
        if (top is not int widest)
        {
            return false;
        }

        _renderer ??= NewRenderer();
        _renderer.ProbeTones = StandardFormats.Describe(StandardFormats.Number(0, widest, 0)).Carriers;
        return true;
    }

    /// <summary>A test's seam: no probe is sent, for a test about something else that pins what a burst holds. Not for a host.</summary>
    internal bool ProbesSuspended { get; set; }

    /// <summary>The highest drive this station's cap leaves <paramref name="format"/>, its low edge counted, or null when its top is not used. Only with a cap set.</summary>
    private double? OwnDriveLimit(int format) =>
        _occupiedBandwidthKhz is double cap ? OccupiedBandwidth.DriveLimit(format, _ownTransmitLimits, cap, PeakDeviationKhz) : _ownTransmitLimits.DriveFor(format);

    /// <summary>True when the cap leaves a format named by the host nothing to be sent at. The most robust format always goes: the station itself falls back to it.</summary>
    private bool OutsideCap(int format) =>
        _occupiedBandwidthKhz is not null && !TransmitLimitsIgnored && OwnDriveLimit(format) is null;

    /// <summary>Why a format named by the host is refused, and what to name instead.</summary>
    private string OutsideCapText(int format)
    {
        int widest = 0;
        while (widest < StandardFormats.Tops && !_ownTransmitLimits.TopUsable(widest))
        {
            widest++;
        }

        return TraceText.FormatOutsideCap(format, StandardFormats.Describe(format).Top, _occupiedBandwidthKhz ?? 0.0, widest < StandardFormats.Tops ? widest : null);
    }

    /// <summary>The first time a burst is built under a cap with no calibration: say that the cap is in force and that its figure is assumed.</summary>
    private void NoteCapOnce()
    {
        if (_capLineSaid || _occupiedBandwidthKhz is not double cap || OwnDeviationKhz is not null || !WantsFlow())
        {
            return;
        }

        _capLineSaid = true;
        Flow(TraceText.CapUnverified(cap, PeakDeviationKhz));
    }

    /// <summary>
    /// The peak deviation the cap assumes: the station's calibrated figure while it is fresh. Once it is too old to trust, the larger of it and the design's assumed figure: age
    /// makes a figure uncertain, not the transmitter narrower. It is not kept over a restart, after which the design's figure is assumed until a neighbour measures again.
    /// </summary>
    private double PeakDeviationKhz => _ownDeviationKhz ?? Math.Max(_lastDeviationKhz, OccupiedBandwidth.AssumedPeakDeviationKhz);

    /// <summary>The peak deviation the cap assumes, for tests.</summary>
    internal double CapDeviationKhz => PeakDeviationKhz;

    /// <summary>True when a burst held to <paramref name="held"/> may now be too wide: the cap is lower or new, or the deviation assumed is higher.</summary>
    private bool CapTighterThan(in HeldTo held) =>
        _occupiedBandwidthKhz is double cap && !TransmitLimitsIgnored
        && (held.CapKhz is not double was || cap < was - 1e-9 || PeakDeviationKhz > held.DeviationKhz + 1e-9);

    /// <summary>
    /// Between bursts, before each piece of audio: drops a calibration that has grown too old, and takes back anything built for a looser cap. Ageing is judged here and nowhere else, so
    /// the figures cannot change while a burst is being built.
    /// </summary>
    private void KeepWithinCap()
    {
        if (_ownDeviations.Count != 0)
        {
            PruneOwnDeviations(SampleCount);
        }

        if (_occupiedBandwidthKhz is not null)
        {
            DiscardBuiltBursts(cappedOnly: true);
        }
    }

    /// <summary>
    /// A calibration arrived, was dropped or grew old: work the cap's limits out again against the figure now in hand, announce them, and say so. A cap set before
    /// the calibration was unverified; one now uses measured kHz. A figure that ages out makes it unverified again.
    /// </summary>
    private void AfterCalibration()
    {
        if (_ownDeviationKhz is double fresh)
        {
            _lastDeviationKhz = fresh;
        }

        if (_occupiedBandwidthKhz is not double cap)
        {
            return;
        }

        double peak = PeakDeviationKhz;
        bool verified = _ownDeviationKhz is not null;
        bool moved = _capPeakDeviationKhz is not double was || Math.Abs(was - peak) >= 1e-9;
        if (!moved && verified == _capVerified)
        {
            return;
        }

        _capVerified = verified;
        _capLineSaid = verified;
        if (moved)
        {
            _capPeakDeviationKhz = peak;
            _ownTransmitLimits = OccupiedBandwidth.LimitsFor(cap, peak);
            _link.OwnTransmitLimits = _ownTransmitLimits;
            ReviewHeldSoundings();
        }

        if (verified && WantsFlow())
        {
            Flow(peak >= OccupiedBandwidth.HighestDeviationKhz - 1e-9 ? TraceText.CapNotHeld(cap, peak) : TraceText.CapMeasured(cap, peak));
        }
    }

    /// <summary>
    /// The footing a received burst is measured against: what a full-band burst at full drive would show on each carrier, allowing for the drive the
    /// sender actually used. A station that announced a band limit below a format's own drive rendered it at the limit, and the receiver that heard the
    /// announcement measures against the lower drive rather than reading the clamp as a worse path. A receiver that has not heard it reads the burst as
    /// worse by up to the reduction, which is the safe side and is all an older station can do.
    /// </summary>
    private double ReceivedFooting(int sender, int format, bool opening, int usedOffsetDb = 0)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double drive = spec.DriveDb + usedOffsetDb;
        if (!TransmitLimitsIgnored && _link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null && nb.TransmitLimits.Known)
        {
            byte limit = nb.TransmitLimits.MaxDrive(spec.Top);
            if (limit == TransmitLimits.NotUsed)
            {
                // Sent all the same, so at drive 0 or below (see ClampRenderer). How far below is not announced: the path then reads worse by that much, the safe side.
                drive = Math.Min(drive, 0.0);
            }
            else if (limit < drive)
            {
                drive = limit;
            }
        }

        return LinkAdaptation.Footing(format, opening) - (spec.DriveDb - drive);
    }

    /// <summary>What a neighbour last announced in its Transmit item, for tests.</summary>
    internal TransmitLimits TransmitLimitsOf(int station) =>
        _link.TryGetNeighbour(station, out LinkNeighbour? nb) && nb is not null ? nb.TransmitLimits : TransmitLimits.Unknown;

    /// <summary>A neighbour announced its transmit limits: keep them, and bring the recommendation for it within them.</summary>
    private void HeardTransmitLimits(int sender, ExtensionReader items, double now)
    {
        if (TransmitLimitsIgnored)
        {
            return;
        }

        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == CalibrationCodec.TransmitTag && value.Length >= TransmitLimits.TopBytes)
            {
                TransmitLimits limits = TransmitLimits.FromBytes(value);
                _link.HeardTransmitLimits(sender, limits, now);
                return;
            }
        }
    }
}
