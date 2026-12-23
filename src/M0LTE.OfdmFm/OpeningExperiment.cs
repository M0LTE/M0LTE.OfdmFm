namespace M0LTE.OfdmFm;

/// <summary>
/// EXPERIMENT for the opening question (M0LTE.OfdmFm#158), not for merge: other shapes for the 1.5 kHz opening, read once from the environment so that the renderer, the header reader
/// and the payload receiver cannot disagree. With nothing set every value is the standing one.
/// </summary>
internal static class OpeningExperiment
{
    /// <summary>Bits through the header code: 51 (standing) or 55 (the design's version 1 header). The four extra bits are a fixed function of the 51 and are checked on receive, as a longer check would be.</summary>
    internal static readonly int HeaderBits = Int("REACH_HDR_BITS", BurstHeaderCodec.HeaderBits);

    /// <summary>Header symbols of the 1.5 kHz opening: 3 (standing).</summary>
    internal static readonly int HeaderSymbols = Int("REACH_HDR_SYMS", 3);

    /// <summary>Training symbols of the 1.5 kHz opening: 6 (standing).</summary>
    internal static readonly int Training = Int("REACH_TRAIN", 6);

    /// <summary>The first tone of the 1.5 kHz opening that its header symbols use: 0 (standing, 211 Hz), 4 is 305 Hz, 8 is 398 Hz. The tones below it are sent empty in the header symbols and their power goes to the rest.</summary>
    internal static readonly int HeaderFirstTone = Int("REACH_HDR_FIRST", 0);

    /// <summary>Training and header symbols of the 3 kHz opening (3 and 2 standing) and header symbols of the full-band opening (1 standing).</summary>
    internal static readonly int Training3k = Int("REACH_3K_TRAIN", 3);
    internal static readonly int HeaderSymbols3k = Int("REACH_3K_SYMS", 2);
    internal static readonly int HeaderSymbolsFull = Int("REACH_FULL_SYMS", 1);

    /// <summary>Whether any of it is on.</summary>
    internal static bool Any => HeaderBits != BurstHeaderCodec.HeaderBits || HeaderSymbols != 3 || Training != 6 || HeaderFirstTone != 0;

    /// <summary>The header's first tone for an opening.</summary>
    internal static int FirstToneOf(FormatOpening opening) => opening == FormatOpening.UpTo1500Hz ? HeaderFirstTone : 0;

    /// <summary>The extra bit <paramref name="i"/> for these header bits.</summary>
    internal static byte Extra(ReadOnlySpan<byte> headerBits, int i) => (byte)((headerBits[(i * 13) + 3] ^ headerBits[(i * 11) + 7] ^ i) & 1);

    private static int Int(string name, int standing) => int.TryParse(Environment.GetEnvironmentVariable(name), out int v) ? v : standing;
}
