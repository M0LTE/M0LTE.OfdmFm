namespace M0LTE.OfdmFm;

/// <summary>
/// A station's transmit limits for each top edge, as the Transmit item carries them: for each of the sixteen top edges of the standard formats, the
/// highest total drive in decibels the station will use there, or <see cref="NotUsed"/> when it will not use that top at all. Total drive is a
/// format's own drive plus any advised offset, so a top's limit is what the occupied-bandwidth cap leaves it. A limit is for a
/// payload that starts at the first tone. One that starts higher is a little wider, so its sender may hold it lower still (<see cref="OccupiedBandwidth.DriveLimit"/>).
/// </summary>
internal readonly struct TransmitLimits
{
    /// <summary>The eight bytes of limits at the front of the Transmit item's value: a nibble for each top edge.</summary>
    public const int TopBytes = StandardFormats.Tops / 2;

    /// <summary>The nibble that says a top edge is not used.</summary>
    public const byte NotUsed = 15;

    /// <summary>The highest total drive the design allows: a 6 dB format and a 3 dB advised offset.</summary>
    public const byte Highest = 9;

    private readonly ulong _packed;

    private TransmitLimits(ulong packed, bool known)
    {
        _packed = packed;
        Known = known;
    }

    /// <summary>False when nothing has been announced: every top is allowed at its format's own drive, which is always safe.</summary>
    public bool Known { get; }

    /// <summary>Nothing announced: no top and no drive is excluded.</summary>
    public static TransmitLimits Unknown => default;

    /// <summary>Every top at <paramref name="driveDb"/>: what a station with no cap announces.</summary>
    public static TransmitLimits AllTops(byte driveDb)
    {
        ulong packed = 0;
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            packed = (packed << 4) | driveDb;
        }

        return new TransmitLimits(packed, true);
    }

    /// <summary>The limits from a nibble for each top edge, top 0 first.</summary>
    public static TransmitLimits FromNibbles(ReadOnlySpan<byte> nibbles)
    {
        if (nibbles.Length != StandardFormats.Tops)
        {
            throw new ArgumentException("Need a nibble for each of the sixteen top edges.", nameof(nibbles));
        }

        ulong packed = 0;
        foreach (byte nibble in nibbles)
        {
            packed = (packed << 4) | (uint)(nibble & 0x0F);
        }

        return new TransmitLimits(packed, true);
    }

    /// <summary>The limits from their eight on-air bytes: top 0 in the top nibble of the first byte, top 15 in the bottom nibble of the eighth.</summary>
    public static TransmitLimits FromBytes(ReadOnlySpan<byte> value)
    {
        ulong packed = 0;
        for (int i = 0; i < TopBytes; i++)
        {
            packed = (packed << 8) | value[i];
        }

        return new TransmitLimits(packed, true);
    }

    /// <summary>The eight bytes that carry these limits.</summary>
    public void WriteBytes(Span<byte> destination)
    {
        for (int i = 0; i < TopBytes; i++)
        {
            destination[i] = (byte)(_packed >> (8 * (TopBytes - 1 - i)));
        }
    }

    /// <summary>The highest total drive in decibels this station will use at top edge <paramref name="top"/> (0 to 15), or <see cref="NotUsed"/>.</summary>
    public byte MaxDrive(int top)
    {
        if ((uint)top >= StandardFormats.Tops)
        {
            throw new ArgumentOutOfRangeException(nameof(top));
        }

        return (byte)((_packed >> ((StandardFormats.Tops - 1 - top) * 4)) & 0x0F);
    }

    /// <summary>Whether the top edge is used at all. A top whose limit is below drive 0 is not.</summary>
    public bool TopUsable(int top) => !Known || MaxDrive(top) != NotUsed;

    /// <summary>The drive a burst of <paramref name="format"/> is rendered at: its own, clamped to what its top allows. Null when the top is not used.</summary>
    public double? DriveFor(int format)
    {
        if (!Known)
        {
            return null;
        }

        FormatSpec spec = StandardFormats.Describe(format);
        if (!TopUsable(spec.Top))
        {
            return null;
        }

        return Math.Min(spec.DriveDb, MaxDrive(spec.Top));
    }

    /// <summary>The drive a format is judged at when it is recommended: its own with no announcement, otherwise its own clamped to its top's limit, or null when the top is not used.</summary>
    public double? EffectiveDrive(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        if (!Known)
        {
            return spec.DriveDb;
        }

        return TopUsable(spec.Top) ? Math.Min(spec.DriveDb, MaxDrive(spec.Top)) : null;
    }
}

/// <summary>
/// The occupied-bandwidth table and the cap arithmetic: the 99 percent power bandwidth of a burst against its standard band and its root mean
/// square deviation, from an FM model over the whole burst with the opening included, plus a guard for how far the model read under the bench.
/// The cap is defined over the whole burst and over its opening, not over every short slice of them, which scatter above the long figure. A burst
/// is therefore also measured over its opening on its own band, the widest part of it.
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
    /// the same drive. The cap proof found up to 0.33 kHz in the simulator, with the measured audio responses of a pair of radios, so the table carries 0.35 kHz for it on top of the bench guard.
    /// </summary>
    public const double FormatSpreadKhz = 0.35;

    /// <summary>The guard and the format spread together, kHz.</summary>
    public const double TotalGuardKhz = GuardKhz + FormatSpreadKhz;

    /// <summary>
    /// What a raised low edge adds to the payload band's figure, kHz. PROVISIONAL (23 December 2026, M0LTE.OfdmFm#158): cutting tones off the bottom widens
    /// a burst a little, by 0.20 kHz on average and 0.25 at most over the table's own point in 96 trials a point (M0LTE.OfdmFm#160, simulation, a flat
    /// transmitter), where the format spread above leaves about 0.1 too little for it. The largest is added whole until measured tables are wired in.
    /// </summary>
    public const double RaisedLowEdgeKhz = 0.25;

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
    // top rung of each band; the bottom rung of the same band agrees within 0.1 kHz. Measured by CapTableLabTests. One row for each of the eight tops
    // the first list of formats had (8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz), which are the only tops measured so far.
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
    public static double MinimumCapKhz => KhzAt(StandardFormats.Describe(StandardFormats.FirstContact).Top, RmsDeviationKhz(0.0, AssumedPeakDeviationKhz));

    /// <summary>
    /// The row of the measured table a top edge reads. A top the first list had reads its own row. PROVISIONAL (23 December 2026, M0LTE.OfdmFm#158): the
    /// eight new tops (5.75, 4.5, 3.5, 2.75, 2.5, 2.25, 1.75 and 1.25 kHz) have not been through the lab method that produced the table, so each reads
    /// the row of the next wider measured top, which is the wider figure at every drive the limits are worked out for (0 dB and up). No station chooses a
    /// format at a new top yet. Replace with measured rows before one does.
    /// </summary>
    internal static int MeasuredRow(int top)
    {
        if ((uint)top >= StandardFormats.Tops)
        {
            throw new ArgumentOutOfRangeException(nameof(top));
        }

        int t = top;
        while (StandardFormats.FirstListBandOfTop(t) < 0)
        {
            t--;
        }

        return StandardFormats.FirstListBandOfTop(t);
    }

    /// <summary>Whether a top edge's occupied bandwidth is a measured row of its own, or borrowed from the next wider measured top (see <see cref="MeasuredRow"/>).</summary>
    internal static bool IsMeasured(int top) => StandardFormats.FirstListBandOfTop(top) >= 0;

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
    /// The top edge whose band a burst's opening is sent on: the opening shape's own carriers, which are wider than the payload's for every top but the 8, 3
    /// and 1.5 kHz ones. The renderer's shapes are the source of this mapping (one training and one header symbol up to 8 kHz, three and two up to 3 kHz, six
    /// and three up to 1.5 kHz); the RF check found the opening of a 4 or 5 kHz burst measures the 8 kHz band's figure, not the payload band's.
    /// </summary>
    public static int OpeningTop(int top) => StandardFormats.OpeningOfTop(top) switch
    {
        FormatOpening.Full => 0,
        FormatOpening.UpTo3000Hz => 7,
        _ => 13,
    };

    /// <summary>
    /// The 99 percent occupied bandwidth of a burst at top edge <paramref name="top"/> at a total drive, guard included, kHz: the larger of the payload band's
    /// figure and the figure for the band its opening is sent on. The cap is defined over the whole burst and over its opening, the widest part of it;
    /// the whole-burst figure alone lets a full-band opening through under a narrower payload band. A payload that starts above the first tone
    /// (<paramref name="low"/> over 0) has <see cref="RaisedLowEdgeKhz"/> added; its opening still starts at the first tone.
    /// </summary>
    public static double BurstKhzAt(int top, double driveDb, double peakDeviationKhz, int low = 0)
    {
        double rms = RmsDeviationKhz(driveDb, peakDeviationKhz);
        return Math.Max(KhzAt(top, rms) + (low > 0 ? RaisedLowEdgeKhz : 0.0), KhzAt(OpeningTop(top), rms));
    }

    /// <summary>
    /// The highest drive a capped station may render <paramref name="format"/> at: its own drive held to its top's limit in <paramref name="limits"/>, and
    /// for a raised low edge down from there in whole decibels, below 0 if it must, until its own figure fits the cap. The most robust format goes down the same way
    /// when no top fits at 0, which a calibrated deviation can bring about: it is what a station falls back to, and sends its reports and identifications at. Null for
    /// any other format whose top is not used: the station neither chooses it nor sends it for a host that names it.
    /// </summary>
    public static double? DriveLimit(int format, in TransmitLimits limits, double capKhz, double peakDeviationKhz)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double? limit = limits.DriveFor(format);
        if (limit is null ? format != StandardFormats.MostRobust : spec.Low == 0)
        {
            return limit;
        }

        return DriveWithin(format, limit ?? 0.0, capKhz, peakDeviationKhz);
    }

    /// <summary>The highest drive a whole number of decibels below <paramref name="driveDb"/>, or that drive itself, at which <paramref name="format"/>'s own figure fits the cap.</summary>
    public static double DriveWithin(int format, double driveDb, double capKhz, double peakDeviationKhz)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double drive = driveDb;
        while (BurstKhzAt(spec.Top, drive, peakDeviationKhz, spec.Low) > capKhz)
        {
            drive--;
        }

        return drive;
    }

    /// <summary>The 99 percent occupied bandwidth of a burst at top edge <paramref name="top"/> at a root mean square deviation, with the guard, kHz. A top with no measured row of its own reads the next wider one's (see <see cref="MeasuredRow"/>).</summary>
    public static double KhzAt(int top, double rmsDeviationKhz)
    {
        double x = rmsDeviationKhz / AssumedPeakDeviationKhz;
        double[] points = Khz[MeasuredRow(top)];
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
    /// The 99 percent occupied bandwidth of a sounding's tone and multitone, without its opening, with <see cref="GuardKhz"/>, kHz. Every part repeats each millisecond, so its
    /// spectrum is lines 1 kHz apart, worked out exactly from one period; the parts are weighted by how long they last.
    /// </summary>
    public static double SoundingToneKhz(int steps, double peakDeviationKhz)
    {
        const int Points = 256;
        Span<double> power = stackalloc double[(Points / 2) + 1];
        power.Clear();
        for (int step = 0; step < steps; step++)
        {
            AddLines([1], Sounding.DbToAmplitude(Sounding.LadderDbfs[step]), Sounding.StepSamples, power);
        }

        AddLines([1, 3, 8], Sounding.DbToAmplitude(Sounding.MultiToneDbfs) / Sounding.Multi.Length, Sounding.MultiToneSamples, power);
        double total = 0;
        foreach (double p in power)
        {
            total += p;
        }

        int k = 0;
        for (double inside = power[0]; inside < 0.99 * total; inside += power[k])
        {
            k++;
        }

        return (2.0 * k) + GuardKhz;

        // The power in each line of a carrier modulated by equal tones at these kilohertz, both sides of the carrier together, times how long it lasts.
        void AddLines(ReadOnlySpan<int> khz, double amplitude, int samples, Span<double> lines)
        {
            Span<double> phase = stackalloc double[Points];
            for (int i = 0; i < Points; i++)
            {
                double at = 0;
                foreach (int f in khz)
                {
                    at -= amplitude * peakDeviationKhz / f * Math.Cos(2 * Math.PI * f * i / Points);
                }

                phase[i] = at;
            }

            for (int line = -(Points / 2) + 1; line < Points / 2; line++)
            {
                double re = 0;
                double im = 0;
                for (int i = 0; i < Points; i++)
                {
                    double at = phase[i] - (2 * Math.PI * line * i / Points);
                    re += Math.Cos(at);
                    im += Math.Sin(at);
                }

                lines[Math.Abs(line)] += ((re * re) + (im * im)) * samples;
            }
        }
    }

    /// <summary>
    /// The widest top edge a probe may reach under a cap, or null when none fits and no probe is to be sent. A probe has the level of a full-band burst's tones on however many it is sent on.
    /// PROVISIONAL (24 December 2026, M0LTE.OfdmFm#158): read from the payload table's row at drive 0 with 0.7 kHz over it, the most the lab found a short window of a probe over that row. To be
    /// replaced by the probe's own table.
    /// </summary>
    public static int? WidestProbe(double capKhz, double peakDeviationKhz)
    {
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            if (KhzAt(top, RmsDeviationKhz(0.0, peakDeviationKhz)) + 0.7 <= capKhz)
            {
                return top;
            }
        }

        return null;
    }

    /// <summary>
    /// The limits a cap leaves at a peak deviation: for each top edge the highest whole total drive whose occupied bandwidth, guard included,
    /// is no more than the cap, measured over the whole burst and over its opening, or <see cref="TransmitLimits.NotUsed"/> when even drive 0 does
    /// not fit. The opening is on a wider band than the payload for most tops, so it sets the limit there. The eight tops with no measured row have the
    /// limit of the next wider measured top (see <see cref="MeasuredRow"/>). They are for payloads that start at the first tone: see <see cref="DriveLimit"/> for the rest.
    /// </summary>
    public static TransmitLimits LimitsFor(double capKhz, double peakDeviationKhz)
    {
        Span<byte> nibbles = stackalloc byte[StandardFormats.Tops];
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            int limit = -1;
            for (int drive = TransmitLimits.Highest; drive >= 0; drive--)
            {
                if (BurstKhzAt(top, drive, peakDeviationKhz) <= capKhz)
                {
                    limit = drive;
                    break;
                }
            }

            nibbles[top] = limit < 0 ? TransmitLimits.NotUsed : (byte)Math.Min(limit, TransmitLimits.Highest);
        }

        return TransmitLimits.FromNibbles(nibbles);
    }
}
