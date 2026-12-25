namespace M0LTE.OfdmFm;

/// <summary>
/// A station's transmit limits for each top edge, as the Transmit item carries them: for each of the sixteen top edges of the standard formats, the
/// highest total drive in decibels the station will use there, or <see cref="NotUsed"/> when it will not use that top at all. Total drive is a
/// format's own drive plus any advised offset, so a top's limit is what the occupied-bandwidth cap leaves it. A limit is for a
/// payload that starts at the first tone. One that starts higher can be a little wider, so its sender may hold it lower still (<see cref="OccupiedBandwidth.DriveLimit"/>).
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
/// The occupied-bandwidth tables and the cap arithmetic: the 99 percent power bandwidth of a burst for each low edge, top edge, total drive and
/// peak deviation of the transmitter, from an FM model over the whole burst with the opening included, plus a guard for how far the model read under the bench.
/// The cap is defined over the whole burst and over its opening, not over every short slice of them, which scatter above the long figure. A burst
/// is therefore also measured over its opening on its own band, the widest part of it.
/// <para>
/// A burst's width depends on its drive and on the transmitter's deviation separately, not only on their product: above drive 0 the peak limit cuts the
/// burst's peaks, so a transmitter with more deviation reaches the same root mean square with taller peaks and a wider signal (M0LTE.OfdmFm#164). So the table
/// is measured at every whole drive and at sixteen deviations up to <see cref="HighestDeviationKhz"/>, the most a calibration can carry. Below drive 0 nothing is cut, and
/// a burst is as wide as one at drive 0 from a transmitter with that much less deviation. A station that has not calibrated its transmitter assumes
/// <see cref="AssumedPeakDeviationKhz"/>, the figure the model was checked against, and the trace says the cap is unverified.
/// </para>
/// </summary>
internal static class OccupiedBandwidth
{
    /// <summary>How far the model read under the bench, added to every figure, kHz.</summary>
    public const double GuardKhz = 0.7;

    /// <summary>
    /// The spread between bursts at one format's edges and drive: the table is the largest of eight bursts, and another payload, rung, length or header can read a little wider. The cap
    /// proof found up to 0.33 kHz in the simulator, with the measured audio responses of a pair of radios, so the table carries 0.35 kHz for it on top of the bench guard. That is at
    /// <see cref="AssumedPeakDeviationKhz"/> and below; above it the allowance grows as the deviation does, as the whole signal does. It is
    /// not a bound: the openings of a few bursts in the cap walk read further over the table, by 0.6 kHz at 3 kHz of deviation and 1.1 at 12.75, and are covered by the bench guard.
    /// </summary>
    public const double FormatSpreadKhz = 0.35;

    /// <summary>The guard and the format spread together, kHz.</summary>
    public const double TotalGuardKhz = GuardKhz + FormatSpreadKhz;

    /// <summary>The full-scale peak deviation a station without a calibration assumes, kHz.</summary>
    public const double AssumedPeakDeviationKhz = 5.85;

    /// <summary>The highest peak deviation a calibration can carry, kHz: a neighbour that measures more sends this. A figure this high therefore means "this or more".</summary>
    public const double HighestDeviationKhz = 12.75;

    /// <summary>Whole drives the table has a row for: 0 to 9 dB.</summary>
    private const int Drives = TransmitLimits.Highest + 1;

    // The deviations the table has a column for, kHz.
    private static readonly double[] Deviations = [1, 2, 3, 4, 5, 5.85, 6.5, 7, 7.5, 8, 8.5, 9, 10, 11, 12, HighestDeviationKhz];

    // kHz without the guard, [low edge, top edge, drive, deviation]: the largest of eight bursts of 64 symbols (CapDeviationLabTests).
    private static readonly Lazy<float[]> Bursts = new(() => Load("link-bandwidth.txt", StandardFormats.Lows * StandardFormats.Tops * Drives), LazyThreadSafetyMode.ExecutionAndPublication);

    // kHz without the guard, [top edge, deviation]: the probe's own, the widest of its whole and of every one symbol, two symbol and 50 ms window (CapProbeLabTests).
    private static readonly Lazy<float[]> Probes = new(() => Load("link-probe-bandwidth.txt", StandardFormats.Tops), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The full-scale peak deviations the tables have a column for, kHz.</summary>
    internal static ReadOnlySpan<double> DeviationsKhz => Deviations;

    /// <summary>The narrowest occupied bandwidth any burst can have, kHz: the 1.5 kHz band's first-contact format at drive 0, with the guard. A cap below it cannot be met.</summary>
    public static double MinimumCapKhz => KhzAt(StandardFormats.Describe(StandardFormats.FirstContact).Top, 0.0, AssumedPeakDeviationKhz);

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
    /// (<paramref name="low"/> over 0) has rows of its own; its opening still starts at the first tone.
    /// </summary>
    public static double BurstKhzAt(int top, double driveDb, double peakDeviationKhz, int low = 0) =>
        Math.Max(KhzAt(top, driveDb, peakDeviationKhz, low), KhzAt(OpeningTop(top), driveDb, peakDeviationKhz));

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

    /// <summary>
    /// The drive a capped station holds a burst of <paramref name="format"/> to, whoever chose the format: <see cref="DriveLimit"/>, or, for a format whose top is not used and which nothing
    /// should have chosen, the highest whole drive from 0 down at which it fits.
    /// </summary>
    public static double SendDrive(int format, in TransmitLimits limits, double capKhz, double peakDeviationKhz) =>
        DriveLimit(format, limits, capKhz, peakDeviationKhz) ?? DriveWithin(format, 0.0, capKhz, peakDeviationKhz);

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

    /// <summary>The 99 percent occupied bandwidth of a payload from low edge <paramref name="low"/> to top edge <paramref name="top"/> at a total drive, for a transmitter with this full-scale peak deviation, with the guard and the spread, kHz.</summary>
    public static double KhzAt(int top, double driveDb, double peakDeviationKhz, int low = 0)
    {
        // Less drive below 0 is the same as less deviation, for the spread as for the width.
        double deviation = peakDeviationKhz * Math.Pow(10, Math.Min(driveDb, 0.0) / 20);
        return MeasuredKhzAt(top, driveDb, peakDeviationKhz, low) + GuardKhz + (FormatSpreadKhz * Math.Max(1.0, deviation / AssumedPeakDeviationKhz));
    }

    /// <summary>The table's own figure, without the guard or the spread, kHz.</summary>
    internal static double MeasuredKhzAt(int top, double driveDb, double peakDeviationKhz, int low = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)top, (uint)StandardFormats.Tops, nameof(top));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)low, (uint)StandardFormats.Lows, nameof(low));
        if (driveDb < 0)
        {
            peakDeviationKhz *= Math.Pow(10, driveDb / 20);
            driveDb = 0;
        }

        int drive = Math.Min((int)driveDb, Drives - 1);
        int row = (((low * StandardFormats.Tops) + top) * Drives) + drive;
        double khz = At(Bursts.Value, row, peakDeviationKhz);
        double part = driveDb - drive;
        return part > 0 && drive < Drives - 1 ? khz + (part * (At(Bursts.Value, row + 1, peakDeviationKhz) - khz)) : khz;
    }

    /// <summary>
    /// The 99 percent occupied bandwidth of a probe on the tones up to top edge <paramref name="top"/>, for a transmitter with this full-scale peak deviation, with the guard, kHz: the widest of
    /// the whole probe and of any short window of it. A payload's row is not a bound on a probe, whose level is fixed for each tone.
    /// </summary>
    public static double ProbeKhzAt(int top, double peakDeviationKhz)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)top, (uint)StandardFormats.Tops, nameof(top));
        return At(Probes.Value, top, peakDeviationKhz) + TotalGuardKhz;
    }

    /// <summary>
    /// The widest top edge a probe may reach under a cap, or null when none fits and no probe is to be sent. A probe behind a burst is judged with it as one transmission, which is
    /// no wider than the wider of the two, so this is the limit behind any burst.
    /// </summary>
    public static int? WidestProbe(double capKhz, double peakDeviationKhz)
    {
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            if (ProbeKhzAt(top, peakDeviationKhz) <= capKhz)
            {
                return top;
            }
        }

        return null;
    }

    // A row of a table at a deviation: straight lines between the columns, to zero below the first, and on along the last line above the last.
    private static double At(float[] table, int row, double deviationKhz)
    {
        ReadOnlySpan<float> khz = table.AsSpan(row * Deviations.Length, Deviations.Length);
        if (deviationKhz <= Deviations[0])
        {
            return khz[0] * Math.Max(0.0, deviationKhz) / Deviations[0];
        }

        int i = 0;
        while (i < Deviations.Length - 2 && Deviations[i + 1] < deviationKhz)
        {
            i++;
        }

        double f = (deviationKhz - Deviations[i]) / (Deviations[i + 1] - Deviations[i]);
        return khz[i] + (f * (khz[i + 1] - khz[i]));
    }

    // Lines of figures in table order, one for each row; lines that start with # are notes.
    private static float[] Load(string name, int rows)
    {
        using Stream stream = typeof(OccupiedBandwidth).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The table {name} is missing.");
        using var reader = new StreamReader(stream);
        var khz = new float[rows * Deviations.Length];
        int n = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            foreach (string figure in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                khz[n++] = float.Parse(figure, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return n == khz.Length ? khz : throw new InvalidOperationException($"The table {name} has {n} figures, not {khz.Length}.");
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
    /// The highest peak level of a tone, decibels to full scale and never over 0, at which it fits a cap with <see cref="GuardKhz"/> in hand. A steady tone's spectrum is lines at multiples of its
    /// frequency, worked out exactly here. It is never cut at full scale, so its width follows level times deviation alone. Keying only adds carrier, which is narrower.
    /// </summary>
    public static double LoudestToneDbfs(double toneHz, double capKhz, double peakDeviationKhz)
    {
        double toneKhz = toneHz / 1000.0;
        double fullScale = peakDeviationKhz / toneKhz;
        int pairs = (int)Math.Min(Math.Max(0.0, capKhz - GuardKhz) / (2 * toneKhz), Math.Ceiling(fullScale) + 10);
        if (Inside(fullScale))
        {
            return 0.0;
        }

        // The power inside falls steadily as the index rises from 0 to one more than the pairs, where well over 1 percent is outside.
        double low = 0;
        double high = Math.Min(fullScale, pairs + 1.0);
        for (int i = 0; i < 24; i++)
        {
            double middle = (low + high) / 2;
            (low, high) = Inside(middle) ? (middle, high) : (low, middle);
        }

        return 20 * Math.Log10(low / fullScale);

        // Whether the carrier and this many pairs of lines hold 99 percent of the power at a modulation index: the sum of the squared Bessel functions.
        bool Inside(double index)
        {
            int points = (2 * (pairs + (int)Math.Ceiling(index))) + 64;
            double inside = 0;
            for (int line = 0; line <= pairs; line++)
            {
                double j = 0;
                for (int i = 0; i < points; i++)
                {
                    double at = 2 * Math.PI * i / points;
                    j += Math.Cos((line * at) - (index * Math.Sin(at)));
                }

                j /= points;
                inside += (line == 0 ? 1 : 2) * j * j;
            }

            // A hair over 99 percent, so that the answer does not sit on the edge where the next pair of lines counts.
            return inside >= 0.9905;
        }
    }

    /// <summary>The ladder steps a sounding may carry under a cap: the most, up to <paramref name="most"/>, whose tone and multitone fit it on their own, or 0 when none does.</summary>
    public static int SoundingSteps(int most, double capKhz, double peakDeviationKhz)
    {
        int steps = most;
        while (steps > 0 && SoundingToneKhz(steps, peakDeviationKhz) > capKhz)
        {
            steps--;
        }

        return steps;
    }

    /// <summary>
    /// The limits a cap leaves at a peak deviation: for each top edge the highest whole total drive whose occupied bandwidth, guard included,
    /// is no more than the cap, measured over the whole burst and over its opening, or <see cref="TransmitLimits.NotUsed"/> when even drive 0 does
    /// not fit. The opening is on a wider band than the payload for most tops, so it sets the limit there. They are for payloads that start at the first tone: see
    /// <see cref="DriveLimit"/> for the rest.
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
