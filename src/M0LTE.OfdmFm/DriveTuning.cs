namespace M0LTE.OfdmFm;

/// <summary>
/// The Tune item of docs/self-tuning-design.md section 1: one byte in the extension block of a data burst to one station.
/// The low nibble is the drive offset this burst used over its format's own drive (0 to 3 dB); the high nibble is the
/// offset advised for the other direction (0 to 3, or <see cref="NoAdvice"/> for none). A reader takes the bytes it knows
/// and ignores any after, as for every item.
/// </summary>
internal static class DriveTuningCodec
{
    /// <summary>The Tune item's tag. Tags 1 to 5 are From, For, Station id, Transmit and Calibration.</summary>
    public const byte TuneTag = 6;

    /// <summary>The Tune item's value: one byte.</summary>
    public const int ValueBytes = 1;

    /// <summary>The most drive the design allows over a format's own drive, in decibels.</summary>
    public const int MaxOffsetDb = 3;

    /// <summary>The high nibble value that means no advice is given.</summary>
    public const int NoAdvice = 15;

    /// <summary>
    /// One byte: low nibble this burst's offset; high nibble the advice for the other direction, 0 to 3, or 4 to 7 for
    /// the same advice with "no trials" set because the sender's failures are at the opening, or 15 for none.
    /// </summary>
    public static byte Encode(int usedOffsetDb, int advisedOffsetDb, bool trialsBarred = false)
    {
        int used = Math.Clamp(usedOffsetDb, 0, MaxOffsetDb);
        int advised = advisedOffsetDb is >= 0 and <= MaxOffsetDb ? advisedOffsetDb : NoAdvice;
        int high = advised == NoAdvice ? (trialsBarred ? 4 : NoAdvice) : advised + (trialsBarred ? 4 : 0);
        return (byte)(used | (high << 4));
    }

    /// <summary>
    /// Reads the one byte. A low nibble outside 0 to 3 is read as no extra drive; a high nibble 0 to 3 is advice, 4 to 7
    /// the same advice with "no trials", 15 none, and anything else is ignored, which is always safe.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> value, out int usedOffsetDb, out int? advisedOffsetDb, out bool trialsBarred)
    {
        usedOffsetDb = 0;
        advisedOffsetDb = null;
        trialsBarred = false;
        if (value.Length < ValueBytes)
        {
            return false;
        }

        int used = value[0] & 15;
        int high = value[0] >> 4;
        usedOffsetDb = used <= MaxOffsetDb ? used : 0;
        if (high <= MaxOffsetDb)
        {
            advisedOffsetDb = high;
        }
        else if (high is >= 4 and <= 7)
        {
            advisedOffsetDb = high - 4;
            trialsBarred = true;
        }

        return true;
    }
}
