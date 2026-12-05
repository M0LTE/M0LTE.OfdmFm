namespace M0LTE.OfdmFm;

/// <summary>
/// The 51-bit burst header: version 2, burst type 3, sender 6, destination 6, format 8, payload symbols in fours 6,
/// burst number 4, then a CRC-16 over those 35 bits. Bits are held one to a byte (0 or 1), the first bit sent first.
/// </summary>
/// <remarks>
/// The five payload-band openings XOR a fixed nonzero mask into the check, distinct for each, so a header reads only on
/// the opening it was sent with; the three older openings use mask 0 and are unchanged on air. The public writer and
/// reader are the full-band (mask 0) form; the renderer, the reader and the station use the opening-aware forms.
/// </remarks>
public static class BurstHeaderCodec
{
    /// <summary>Bits in a header.</summary>
    public const int HeaderBits = 51;

    private const int CheckedBits = 35;

    /// <summary>Writes the header's 51 bits into <paramref name="bits"/>.</summary>
    /// <remarks>
    /// As the prototype: the version is 0, 1 or 2, the kind 0 to 7, sender and destination 0 to 63, the format 0 to
    /// 255 and the payload symbols a multiple of four, 0 to 252; anything else throws. The burst number is reduced
    /// to its low four bits.
    /// </remarks>
    public static void Write(in BurstHeader header, Span<byte> bits) => Write(header, bits, (ushort)0);

    private static void Write(in BurstHeader header, Span<byte> bits, ushort mask)
    {
        if (bits.Length < HeaderBits)
        {
            throw new ArgumentException("Need 51 bits of room.", nameof(bits));
        }

        int kind = (int)header.Kind;
        if (header.Version is < 0 or > 2 || kind is < 0 or > 7 || header.Sender is < 0 or > 63 || header.Destination is < 0 or > 63
            || header.Format is < 0 or > 255 || header.PayloadSymbols < 0 || header.PayloadSymbols % 4 != 0 || header.PayloadSymbols / 4 > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(header), "A header field is out of range.");
        }

        int p = 0;
        Put(bits, ref p, header.Version, 2);
        Put(bits, ref p, kind, 3);
        Put(bits, ref p, header.Sender, 6);
        Put(bits, ref p, header.Destination, 6);
        Put(bits, ref p, header.Format, 8);
        Put(bits, ref p, header.PayloadSymbols / 4, 6);
        Put(bits, ref p, header.BurstNumber & 15, 4);
        uint crc = BitCrc.Crc16(bits[..CheckedBits]) ^ mask;
        Put(bits, ref p, (int)crc, 16);
    }

    // The check mask each opening's headers carry, by FormatOpening. The three older openings keep 0, so their headers are
    // bit-identical to every station built before the payload-band openings. The five new openings have distinct nonzero
    // masks: one opening's header cannot satisfy another opening's check, whatever the header code makes of the soft values.
    private static readonly ushort[] Masks = [0x0000, 0x0000, 0x0000, 0xC3A5, 0x5A96, 0x96C3, 0xA53C, 0x3C69];

    /// <summary>Writes a header whose check is masked for <paramref name="opening"/>, so that it reads only on that opening.</summary>
    internal static void Write(in BurstHeader header, Span<byte> bits, FormatOpening opening) =>
        Write(header, bits, CrcMask(opening));

    /// <summary>The check mask an opening's headers carry: zero for the three older openings, distinct nonzero values for the five new ones.</summary>
    internal static ushort CrcMask(FormatOpening opening)
    {
        if ((uint)opening >= (uint)Masks.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(opening));
        }

        return Masks[(int)opening];
    }

    /// <summary>Reads a header whose check is masked for <paramref name="opening"/>.</summary>
    internal static bool TryRead(ReadOnlySpan<byte> bits, FormatOpening opening, out BurstHeader header) =>
        TryRead(bits, CrcMask(opening), out header);

    /// <summary>The format field of 51 decoded bits, whether or not their check passed: 0 when there are too few bits.</summary>
    internal static int PeekFormat(ReadOnlySpan<byte> bits) => bits.Length >= 25 ? Take(bits, 17, 8) : 0;

    /// <summary>Reads a header from its 51 bits.</summary>
    /// <remarks>
    /// Returns false when the check fails (or fewer than 51 bits are given). When the check passes and the version is
    /// not 0, returns true with only <see cref="BurstHeader.Version"/> set (the other fields are zero and mean nothing,
    /// as the prototype reads nothing more of such a burst); test <see cref="BurstHeader.IsKnownVersion"/>. For
    /// version 0 every field is returned as sent, and a burst type the code does not know (3 to 7) is returned as that
    /// number, with the sender and destination readable, as the prototype does.
    /// </remarks>
    public static bool TryRead(ReadOnlySpan<byte> bits, out BurstHeader header) => TryRead(bits, (ushort)0, out header);

    private static bool TryRead(ReadOnlySpan<byte> bits, ushort mask, out BurstHeader header)
    {
        header = default;
        if (bits.Length < HeaderBits)
        {
            return false;
        }

        if (BitCrc.Crc16(bits[..CheckedBits]) != ((uint)Take(bits, CheckedBits, 16) ^ mask))
        {
            return false;
        }

        int version = Take(bits, 0, 2);
        if (version != 0)
        {
            header = new BurstHeader(version, BurstKind.Data, 0, 0, 0, 0, 0);
            return true;
        }

        header = new BurstHeader(0, (BurstKind)Take(bits, 2, 3), Take(bits, 5, 6), Take(bits, 11, 6), Take(bits, 17, 8), 4 * Take(bits, 25, 6), Take(bits, 31, 4));
        return true;
    }

    private static void Put(Span<byte> bits, ref int p, int value, int width)
    {
        for (int i = 0; i < width; i++)
        {
            bits[p++] = (byte)((value >> (width - 1 - i)) & 1);
        }
    }

    private static int Take(ReadOnlySpan<byte> bits, int from, int width)
    {
        int v = 0;
        for (int i = 0; i < width; i++)
        {
            v = (v << 1) | (bits[from + i] & 1);
        }

        return v;
    }
}
