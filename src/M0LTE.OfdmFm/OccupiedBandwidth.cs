namespace M0LTE.OfdmFm;

/// <summary>
/// A station's per-band transmit limits, as the Transmit item carries them: for each of the eight standard bands, the highest total drive in
/// decibels the station will use there, or <see cref="NotUsed"/> when it will not use that band at all. Total drive is a format's own drive
/// plus any advised offset, so a band's limit is what the occupied-bandwidth cap leaves it.
/// </summary>
internal readonly struct TransmitLimits
{
    /// <summary>The four bytes of band limits at the front of the Transmit item's value: a nibble for each standard band.</summary>
    public const int BandBytes = 4;

    /// <summary>The nibble that says a band is not used.</summary>
    public const byte NotUsed = 15;

    /// <summary>The highest total drive the design allows: a 6 dB format and a 3 dB advised offset.</summary>
    public const byte Highest = 9;

    private readonly uint _packed;

    private TransmitLimits(uint packed, bool known)
    {
        _packed = packed;
        Known = known;
    }

    /// <summary>False when nothing has been announced: every band is allowed at its format's own drive, which is always safe.</summary>
    public bool Known { get; }

    /// <summary>Nothing announced: no band and no drive is excluded.</summary>
    public static TransmitLimits Unknown => default;

    /// <summary>Every band at <paramref name="driveDb"/>: what a station with no cap announces.</summary>
    public static TransmitLimits AllBands(byte driveDb)
    {
        uint packed = 0;
        for (int band = 0; band < 8; band++)
        {
            packed = (packed << 4) | driveDb;
        }

        return new TransmitLimits(packed, true);
    }

    /// <summary>The limits from their four on-air bytes: band 0 in the top nibble of the first byte, band 7 in the bottom nibble of the fourth.</summary>
    public static TransmitLimits FromBytes(ReadOnlySpan<byte> value)
    {
        uint packed = 0;
        for (int i = 0; i < BandBytes; i++)
        {
            packed = (packed << 8) | value[i];
        }

        return new TransmitLimits(packed, true);
    }

    /// <summary>The four bytes that carry these limits.</summary>
    public void WriteBytes(Span<byte> destination)
    {
        destination[0] = (byte)(_packed >> 24);
        destination[1] = (byte)(_packed >> 16);
        destination[2] = (byte)(_packed >> 8);
        destination[3] = (byte)_packed;
    }

    /// <summary>The highest total drive in decibels this station will use in <paramref name="band"/>, or <see cref="NotUsed"/>.</summary>
    public byte MaxDrive(int band) => (byte)((_packed >> ((7 - band) * 4)) & 0x0F);

    /// <summary>Whether the band is used at all. A band whose limit is below drive 0 is not.</summary>
    public bool BandUsable(int band) => !Known || MaxDrive(band) != NotUsed;

    /// <summary>The drive a burst of <paramref name="format"/> is rendered at: its own, clamped to what the band allows. Null when the band is not used.</summary>
    public double? DriveFor(int format)
    {
        if (!Known)
        {
            return null;
        }

        FormatSpec spec = StandardFormats.Describe(format);
        if (!BandUsable(spec.Band))
        {
            return null;
        }

        return Math.Min(spec.DriveDb, MaxDrive(spec.Band));
    }

    /// <summary>The drive a format is judged at when it is recommended: its own with no announcement, otherwise its own clamped to the band's limit, or null when the band is not used.</summary>
    public double? EffectiveDrive(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        if (!Known)
        {
            return spec.DriveDb;
        }

        return BandUsable(spec.Band) ? Math.Min(spec.DriveDb, MaxDrive(spec.Band)) : null;
    }
}

/// <summary>
/// The occupied-bandwidth table and the cap arithmetic: the 99 percent power bandwidth of a burst against its standard band and its root mean
/// square deviation, from an FM model over the whole burst with the opening included, plus a guard for how far the model read under the bench.
/// A burst is also measured over its opening on its own band, because the cap must hold over every window and the opening is the widest one.
/// <para>
/// The table's points are measured at 5.85 kHz of full-scale peak deviation, which is the figure the model was checked against. A station that
/// has not calibrated its transmitter assumes that figure and the trace says the cap is unverified. The bandwidth grows with the root mean
/// square deviation, so a calibrated peak deviation moves the lookup along the same curve. The drive points are one decibel apart, because the
/// peak limit makes the root mean square level less than the nominal one at the higher drives.
/// </para>
/// </summary>
internal static class OccupiedBandwidth
{
    /// <summary>How far the model read under the bench, added to every figure, kHz.</summary>
    public const double GuardKhz = 0.7;

    /// <summary>
    /// The spread between formats at one band and drive: the table is measured with one burst of each band, and another format can read a little wider at
    /// the same drive. The proof found up to 0.33 kHz on a measured pair of radios, so the table carries 0.35 kHz for it on top of the bench guard.
    /// </summary>
    public const double FormatSpreadKhz = 0.35;

    /// <summary>The guard and the format spread together, kHz.</summary>
    public const double TotalGuardKhz = GuardKhz + FormatSpreadKhz;

    /// <summary>The full-scale peak deviation the table was measured at and a station without a calibration assumes, kHz.</summary>
    public const double AssumedPeakDeviationKhz = 5.85;

    /// <summary>The root mean square level of a burst at full drive before the peak limit, as a fraction of full scale: -12.8 dB.</summary>
    private static readonly double RmsAtFullDrive = Math.Pow(10, -12.8 / 20);

    /// <summary>The measured root mean square of a rendered burst at total drives 0 to 9: the same figure at every band to three places. Above drive 0 the peak limit takes it below the nominal level.</summary>
    private static readonly double[] RmsAtDrive =
    {
        0.229075, 0.256965, 0.288128, 0.322614, 0.360189, 0.400311, 0.442012, 0.484162, 0.525774, 0.565872,
    };

    // The body's root mean square, opening included, at the total drives the table was measured at (every decibel from 0 to 9, and every third
    // decibel below 0 over the format's own drive), and the 99 percent occupied bandwidth in kHz at 5.85 kHz peak deviation. The points are the
    // top rung of each band; the bottom rung of the same band agrees within 0.1 kHz. Measured by CapTableLabTests.
    private static readonly double[] Rms =
    {
        0.020417, 0.028840, 0.040738, 0.057544, 0.081283, 0.114815, 0.162181,
        0.229075, 0.256965, 0.288128, 0.322614, 0.360189, 0.400311, 0.442012, 0.484162, 0.525774, 0.565872,
    };

    private static readonly double[][] Khz =
    {
        [0.047, 0.691, 1.336, 2.484, 4.336, 6.902, 9.750, 12.352, 13.125, 13.852, 14.566, 15.293, 16.113, 17.016, 17.906, 18.762, 19.582],
        [0.434, 0.844, 1.605, 2.848, 4.688, 6.973, 9.211, 11.098, 11.695, 12.328, 13.066, 13.969, 14.930, 15.879, 16.770, 17.555, 18.246],
        [0.562, 1.055, 1.910, 3.223, 4.898, 6.668, 8.191, 9.645, 10.266, 11.109, 12.012, 12.996, 13.922, 14.801, 15.586, 16.219, 16.793],
        [0.680, 1.266, 2.180, 3.445, 4.840, 6.141, 7.289, 8.824, 9.609, 10.500, 11.449, 12.363, 13.254, 14.074, 14.777, 15.352, 15.844],
        [0.867, 1.535, 2.438, 3.480, 4.453, 5.309, 6.305, 8.203, 8.977, 9.844, 10.734, 11.648, 12.504, 13.242, 13.898, 14.391, 14.812],
        [1.125, 1.746, 2.449, 3.117, 3.680, 4.465, 5.777, 7.629, 8.402, 9.270, 10.184, 11.109, 11.918, 12.621, 13.137, 13.547, 13.863],
        [1.266, 1.781, 2.273, 2.695, 3.199, 4.160, 5.473, 7.371, 8.168, 9.059, 9.973, 10.852, 11.602, 12.211, 12.680, 13.031, 13.301],
        [1.277, 1.605, 1.875, 2.320, 2.953, 3.879, 5.227, 7.160, 7.992, 8.871, 9.832, 10.699, 11.402, 11.918, 12.281, 12.562, 12.785],
    };

    /// <summary>The narrowest occupied bandwidth any burst can have, kHz: the 1.5 kHz band's first-contact format at drive 0, with the guard. A cap below it cannot be met.</summary>
    public static double MinimumCapKhz => KhzAt(6, RmsDeviationKhz(0.0, AssumedPeakDeviationKhz));

    /// <summary>The root mean square deviation of a burst at <paramref name="driveDb"/> over full drive, kHz: the peak deviation times the burst's measured root mean square, which the peak limit takes below the nominal level above drive 0.</summary>
    public static double RmsDeviationKhz(double driveDb, double peakDeviationKhz)
    {
        double ratio;
        if (driveDb <= 0)
        {
            ratio = RmsAtFullDrive * Math.Pow(10, driveDb / 20);
        }
        else if (driveDb >= RmsAtDrive.Length - 1)
        {
            ratio = RmsAtDrive[^1];
        }
        else
        {
            int at = (int)Math.Floor(driveDb);
            double f = driveDb - at;
            ratio = RmsAtDrive[at] + (f * (RmsAtDrive[at + 1] - RmsAtDrive[at]));
        }

        return peakDeviationKhz * ratio;
    }

    /// <summary>
    /// The band a burst's opening is sent on. With <paramref name="payloadBand"/> false it is the older opening's band, which is wider than
    /// the payload's for every band but the 8 and 1.5 kHz ones (one training and one header symbol up to 8 kHz, three and two up to 3 kHz,
    /// six and three up to 1.5 kHz); the RF check found the opening of a 4 or 5 kHz burst measures the 8 kHz band's figure, not the payload
    /// band's. With it true the opening is #991's, on the payload's own carriers, so the band is the payload's.
    /// </summary>
    public static int OpeningBand(int band, bool payloadBand = false) =>
        payloadBand ? band : band switch
        {
            <= 3 => 0,
            <= 5 => 4,
            _ => 6,
        };

    /// <summary>
    /// The 99 percent occupied bandwidth of a burst in <paramref name="band"/> at a total drive, guard included, kHz: the larger of the payload band's
    /// figure and the figure for the band its opening is sent on. The cap must hold over every window of a burst, and the opening is the widest one;
    /// the whole-burst figure alone lets a full-band opening through under a narrower payload band.
    /// </summary>
    public static double BurstKhzAt(int band, double driveDb, double peakDeviationKhz, bool payloadBand = false)
    {
        double rms = RmsDeviationKhz(driveDb, peakDeviationKhz);
        return Math.Max(KhzAt(band, rms), KhzAt(OpeningBand(band, payloadBand), rms));
    }

    /// <summary>The 99 percent occupied bandwidth of a burst in <paramref name="band"/> at a root mean square deviation, with the guard, kHz.</summary>
    public static double KhzAt(int band, double rmsDeviationKhz)
    {
        double x = rmsDeviationKhz / AssumedPeakDeviationKhz;
        double[] points = Khz[band];
        if (x <= 0)
        {
            return TotalGuardKhz;
        }

        if (x <= Rms[0])
        {
            return (points[0] * x / Rms[0]) + TotalGuardKhz;
        }

        int last = Rms.Length - 1;
        if (x >= Rms[last])
        {
            double slope = (points[last] - points[last - 1]) / (Rms[last] - Rms[last - 1]);
            return points[last] + (slope * (x - Rms[last])) + TotalGuardKhz;
        }

        int i = 0;
        while (i < last && Rms[i + 1] < x)
        {
            i++;
        }

        double f = (x - Rms[i]) / (Rms[i + 1] - Rms[i]);
        return points[i] + (f * (points[i + 1] - points[i])) + TotalGuardKhz;
    }

    /// <summary>
    /// The per-band limits a cap leaves at a peak deviation: for each band the highest whole total drive whose occupied bandwidth, guard included,
    /// is no more than the cap, measured over the whole burst and over its opening, or <see cref="TransmitLimits.NotUsed"/> when even drive 0 does
    /// not fit. The opening is on a wider band than the payload for most bands, so it sets the limit there.
    /// </summary>
    public static TransmitLimits LimitsFor(double capKhz, double peakDeviationKhz, bool payloadBand = false)
    {
        uint packed = 0;
        for (int band = 0; band < 8; band++)
        {
            int limit = -1;
            for (int drive = TransmitLimits.Highest; drive >= 0; drive--)
            {
                if (BurstKhzAt(band, drive, peakDeviationKhz, payloadBand) <= capKhz)
                {
                    limit = drive;
                    break;
                }
            }

            byte nibble = limit < 0 ? TransmitLimits.NotUsed : (byte)Math.Min(limit, TransmitLimits.Highest);
            packed = (packed << 4) | nibble;
        }

        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = (byte)(packed >> 24);
        bytes[1] = (byte)(packed >> 16);
        bytes[2] = (byte)(packed >> 8);
        bytes[3] = (byte)packed;
        return TransmitLimits.FromBytes(bytes);
    }
}
