namespace M0LTE.OfdmFm;

// The occupied-bandwidth cap (#887, slice 1): the one setting the station has, the per-band transmit limits it leaves, and the clamp that
// holds every burst to them. The band limits are worked out from the occupied-bandwidth table in OccupiedBandwidth from the station's
// assumed peak deviation; until calibration exists the trace says the cap is unverified.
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
    private TransmitLimits _ownLegacyTransmitLimits = TransmitLimits.Unknown;
    private bool _capLineSaid;
    private readonly byte[] _transmitItemValue = new byte[TransmitLimits.BandBytes + CalibrationCodec.DeviationBytes];
    private double? _capPeakDeviationKhz;

    /// <summary>
    /// The occupied bandwidth the station's radio signal may not exceed, kHz: the ITU's 99 percent power bandwidth (Radio Regulations 1.153),
    /// measured over the whole burst and over its opening, which is the widest window of a burst. An older opening is sent on a wider band than the payload for most
    /// formats; a payload-band opening (#991) is on the payload's own band. Absent (the default) is no cap, as the station has always been. It is not a channel
    /// spacing: on 12.5 kHz channel spacing an emission is normally 11 kHz wide (11K0), and on 25 kHz spacing 16 kHz (16K0), so an operator on
    /// 12.5 kHz sets 11, not 12.5.
    /// <para>
    /// The station holds every burst it renders to the limit the cap leaves its band, and the limit is the lower of what the payload band and the
    /// opening band fit: a band that does not fit even at drive 0 is not used, and a band that does is used with the format's own drive clamped to what
    /// fits. The announced limits are worked out with the payload-band openings; a burst to a neighbour that has not shown that capability is held to the
    /// older openings' limits instead, which can leave a band the announcement says is usable unused towards it. The limits are announced to neighbours in
    /// the Transmit item, so a station that knows them judges formats at the drive they leave and leaves out a band they do not use. The figure is
    /// unverified until the transmitter's deviation is calibrated: the table is
    /// built for a transmitter whose full scale is <see cref="AssumedPeakDeviationKhz"/> of peak deviation, and the trace says so.
    /// </para>
    /// Set it before the first transmission; a burst already built keeps the audio and the drive it was built with. Audio thread, serialised with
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

                double peak = OwnDeviationKhz ?? OccupiedBandwidth.AssumedPeakDeviationKhz;
                limits = OccupiedBandwidth.LimitsFor(khz, peak, payloadBand: true);
                _ownLegacyTransmitLimits = OccupiedBandwidth.LimitsFor(khz, peak);
                _capPeakDeviationKhz = peak;
            }

            _occupiedBandwidthKhz = value;
            _ownTransmitLimits = limits;
            if (!limits.Known)
            {
                _ownLegacyTransmitLimits = TransmitLimits.Unknown;
            }

            _link.OwnTransmitLimits = limits;
            _link.OwnLegacyTransmitLimits = _ownLegacyTransmitLimits;
            _capLineSaid = false;
            if (WantsFlow())
            {
                Flow(value is double set ? TraceText.CapSet(set) : TraceText.CapRemoved());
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

    /// <summary>The limits the station's own cap leaves, for tests and the trace.</summary>
    internal TransmitLimits OwnTransmitLimits => _ownTransmitLimits;

    private bool _transmitLimitsIgnored;

    /// <summary>
    /// A test's seam that makes the station behave as one built before the Transmit item: it neither sends nor reads the item, so it neither
    /// announces its limits nor honours a neighbour's. Such a station is the "older station" the design says must still interoperate. It does not
    /// advertise or search the payload-band opening either, as a station of its age would not. Not for a host.
    /// </summary>
    internal bool TransmitLimitsIgnored
    {
        get => _transmitLimitsIgnored;
        set
        {
            _transmitLimitsIgnored = value;
            UpdatePayloadBandOpeningSearch();
        }
    }

    /// <summary>
    /// True when this station says anything in the Transmit item: a cap it must hold to, or a calibrated deviation for neighbours to anchor on. An
    /// older station shows nothing and is treated as having none.
    /// </summary>
    private bool AnnouncesTransmit => !TransmitLimitsIgnored && (_occupiedBandwidthKhz is not null || OwnDeviationKhz is not null);

    /// <summary>
    /// The six bytes of the Transmit item's value: the four band-limit nibbles, then the calibrated peak deviation at full scale and its anchor (0 and
    /// none when unknown). One item, as the design has it: slice 1's limits, extended by slice 2's figure. A reader takes the bytes it knows and skips the rest.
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
        TransmitLimits limits = _ownTransmitLimits.Known ? _ownTransmitLimits : TransmitLimits.AllBands(TransmitLimits.Highest);
        limits.WriteBytes(_transmitItemValue.AsSpan(0, TransmitLimits.BandBytes));
        Span<byte> tail = _transmitItemValue.AsSpan(TransmitLimits.BandBytes);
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
    /// that is below the format's own drive. A band the cap does not use is held to drive 0: the station's format choice never picks one, and a host
    /// that names a format does so as a bench override.
    /// </summary>
    private void ClampRenderer(int format) => ClampRenderer(format, StandardFormats.Describe(format).Opening);

    private void ClampRenderer(int format, FormatOpening opening)
    {
        _renderer ??= NewRenderer();
        TransmitLimits limits = OpeningShapes.IsPayloadBand(opening) ? _ownTransmitLimits : _ownLegacyTransmitLimits;
        if (!limits.Known || TransmitLimitsIgnored)
        {
            _renderer.MaxDriveDb = null;
            return;
        }

        FormatSpec spec = StandardFormats.Describe(format);
        double? drive = limits.DriveFor(format);
        _renderer.MaxDriveDb = drive ?? 0.0;
        if (drive is double to && to + 1e-9 < spec.DriveDb && WantsDetail() && _occupiedBandwidthKhz is double cap)
        {
            Detail(TraceText.DriveClamped(spec.DriveDb, to, spec.Band, cap));
        }
    }

    /// <summary>The first time a burst is built under a cap with no calibration: say that the cap is in force and that its figure is assumed.</summary>
    private void NoteCapOnce()
    {
        if (_capLineSaid || _occupiedBandwidthKhz is not double cap || OwnDeviationKhz is not null || !WantsFlow())
        {
            return;
        }

        _capLineSaid = true;
        Flow(TraceText.CapUnverified(cap, OccupiedBandwidth.AssumedPeakDeviationKhz));
    }

    /// <summary>The peak deviation the cap's table uses: the station's own calibrated figure when it has one, otherwise the design's assumed figure.</summary>
    private double PeakDeviationKhz => _ownDeviationKhz ?? OccupiedBandwidth.AssumedPeakDeviationKhz;

    /// <summary>
    /// A calibration arrived or aged out: work the cap's limits out again against the figure now in hand, announce them, and say so. A cap set before
    /// the calibration was unverified; one now uses measured kHz. A figure that ages out makes it unverified again.
    /// </summary>
    private void AfterCalibration()
    {
        if (_occupiedBandwidthKhz is not double cap)
        {
            return;
        }

        double peak = PeakDeviationKhz;
        if (_capPeakDeviationKhz is double was && Math.Abs(was - peak) < 1e-9)
        {
            return;
        }

        _capPeakDeviationKhz = peak;
        _ownTransmitLimits = OccupiedBandwidth.LimitsFor(cap, peak, payloadBand: true);
        _ownLegacyTransmitLimits = OccupiedBandwidth.LimitsFor(cap, peak);
        _link.OwnTransmitLimits = _ownTransmitLimits;
        _link.OwnLegacyTransmitLimits = _ownLegacyTransmitLimits;
        if (_ownDeviationKhz is not null)
        {
            _capLineSaid = true;
            if (WantsFlow())
            {
                Flow(TraceText.CapMeasured(cap, peak));
            }
        }
        else
        {
            _capLineSaid = false;
        }
    }

    /// <summary>
    /// The footing a received burst is measured against: what a full-band burst at full drive would show on each carrier, allowing for the drive the
    /// sender actually used. A station that announced a band limit below a format's own drive rendered it at the limit, and the receiver that heard the
    /// announcement measures against the lower drive rather than reading the clamp as a worse path. A receiver that has not heard it reads the burst as
    /// worse by up to the reduction, which is the safe side and is all an older station can do.
    /// </summary>
    private double ReceivedFooting(int sender, int format, FormatOpening? opening, int usedOffsetDb = 0)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double drive = spec.DriveDb + usedOffsetDb;
        if (!TransmitLimitsIgnored && _link.TryGetNeighbour(sender, out LinkNeighbour? nb) && nb is not null && nb.TransmitLimits.Known)
        {
            byte limit = nb.TransmitLimits.MaxDrive(spec.Band);
            if (limit != TransmitLimits.NotUsed && limit < drive)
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
            if (tag == CalibrationCodec.TransmitTag && value.Length >= TransmitLimits.BandBytes)
            {
                TransmitLimits limits = TransmitLimits.FromBytes(value);
                _link.HeardTransmitLimits(sender, limits, now);
                return;
            }
        }
    }
}
