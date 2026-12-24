namespace M0LTE.OfdmFm;

/// <summary>
/// What the quality read from an opening alone (<see cref="OpeningMeasurer"/>, for a burst whose payload failed) is worth against a decoded payload's: it reads high, by an amount that depends on how the
/// burst opens and how hard it is driven, and there is a most it can read however good the path. Measured by OpeningReadLab in the tests, which prints both tables.
/// </summary>
internal static class OpeningReading
{
    // Rows: full band, up to 3 kHz, up to 1.5 kHz. Columns: 0, 3 and 6 dB of drive.
    // OPENING_TABLE
    private static readonly double[,] High = { { 3.2, 3.2, 3.2 }, { 1.4, 1.4, 1.4 }, { 1.2, 1.2, 1.2 } };
    private static readonly double[,] Ceiling = { { 60.0, 48.0, 26.0 }, { 60.0, 48.0, 28.0 }, { 60.0, 48.0, 27.0 } };

    /// <summary>A reading this near the most an opening can read may be of any path at least that good, dB.</summary>
    public const double CeilingWithinDb = 3.0;

    /// <summary>How much an opening reads over the path, dB.</summary>
    public static double HighDb(FormatOpening opening, double driveDb) => High[(int)opening, Column(driveDb)];

    /// <summary>The most an opening reads on any path, dB, as it reads it: at its own power on its own tones.</summary>
    public static double CeilingDb(FormatOpening opening, double driveDb) => Ceiling[(int)opening, Column(driveDb)];

    // An extra decibel or two of drive is not a table of its own.
    private static int Column(double driveDb) => driveDb >= 4.5 ? 2 : driveDb >= 1.5 ? 1 : 0;
}

/// <summary>
/// A probe as measured (<see cref="ProbeMeasurer"/>): for each of the 333 tones the quality a full-band burst at full drive would show, 0 where the probe was not detected, and the most a tone could be and
/// go undetected. Empty when there was none, or it was not measured.
/// </summary>
internal readonly ref struct ProbeReading(ReadOnlySpan<double> quality, ReadOnlySpan<double> bound)
{
    public readonly ReadOnlySpan<double> Quality = quality;

    public readonly ReadOnlySpan<double> Bound = bound;

    public bool IsEmpty => Quality.IsEmpty;
}
