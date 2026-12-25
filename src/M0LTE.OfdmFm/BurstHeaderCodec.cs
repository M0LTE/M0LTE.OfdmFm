namespace M0LTE.OfdmFm;

/// <summary>
/// The 55-bit burst header, version 1: version 2, burst type 3, sender 6, destination 6, format 11, "probe follows" 1,
/// payload symbols in fours 6, burst number 4, then a CRC-16 over those 39 bits. Bits are held one to a byte (0 or 1), the
/// first bit sent first.
/// </summary>
/// <remarks>
/// "Probe follows" says that six known symbols come straight after the burst's last one, for the receiver to measure the path with (M0LTE.OfdmFm#158). Version 0 was 51 bits with an 8-bit format and no probe bit. It is not sent or read on the air;
/// its layout is kept internally only so that recordings and the prototype's vectors made before version 1 stay usable as
/// test inputs.
/// </remarks>
public static class BurstHeaderCodec
{
    /// <summary>Bits in a header.</summary>
    public const int HeaderBits = 55;

    /// <summary>Bits in a version 0 header: the retired layout.</summary>
    internal const int Version0HeaderBits = 51;

    private const int CheckedBits = 39;
    private const int Version0CheckedBits = 35;

    /// <summary>Writes the header's 55 bits into <paramref name="bits"/>.</summary>
    /// <remarks>
    /// The version is 1, 2 or 3 (version 0 is the retired 51-bit layout, which this does not write), the kind 0 to 7,
    /// sender and destination 0 to 63, the format 0 to 2047 and the payload symbols a multiple of four, 0 to 252;
    /// anything else throws. The burst number is reduced to its low four bits.
    /// </remarks>
    public static void Write(in BurstHeader header, Span<byte> bits)
    {
        if (bits.Length < HeaderBits)
        {
            throw new ArgumentException("Need 55 bits of room.", nameof(bits));
        }

        int kind = (int)header.Kind;
        if (header.Version is < 1 or > 3 || kind is < 0 or > 7 || header.Sender is < 0 or > 63 || header.Destination is < 0 or > 63
            || header.Format is < 0 or >= StandardFormats.Count || header.PayloadSymbols < 0 || header.PayloadSymbols % 4 != 0 || header.PayloadSymbols / 4 > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(header), "A header field is out of range.");
        }

        int p = 0;
        Put(bits, ref p, header.Version, 2);
        Put(bits, ref p, kind, 3);
        Put(bits, ref p, header.Sender, 6);
        Put(bits, ref p, header.Destination, 6);
        Put(bits, ref p, header.Format, 11);
        Put(bits, ref p, header.ProbeFollows ? 1 : 0, 1);
        Put(bits, ref p, header.PayloadSymbols / 4, 6);
        Put(bits, ref p, header.BurstNumber & 15, 4);
        uint crc = BitCrc.Crc16(bits[..CheckedBits]);
        Put(bits, ref p, (int)crc, 16);
    }

    /// <summary>Reads a header from its 55 bits.</summary>
    /// <remarks>
    /// Returns false when the check fails (or fewer than 55 bits are given). When the check passes and the version is
    /// not 1, returns true with only <see cref="BurstHeader.Version"/> set (the other fields are zero and mean nothing:
    /// nothing more is read of such a burst); test <see cref="BurstHeader.IsKnownVersion"/>. For version 1 every field is
    /// returned as sent, and a burst type the code does not know (4 to 7) is returned as that number, with the sender and
    /// destination readable.
    /// </remarks>
    public static bool TryRead(ReadOnlySpan<byte> bits, out BurstHeader header)
    {
        header = default;
        if (bits.Length < HeaderBits)
        {
            return false;
        }

        if (BitCrc.Crc16(bits[..CheckedBits]) != (uint)Take(bits, CheckedBits, 16))
        {
            return false;
        }

        int version = Take(bits, 0, 2);
        if (version != BurstHeader.CurrentVersion)
        {
            header = new BurstHeader(version, BurstKind.Data, 0, 0, 0, 0, 0);
            return true;
        }

        header = new BurstHeader(version, (BurstKind)Take(bits, 2, 3), Take(bits, 5, 6), Take(bits, 11, 6), Take(bits, 17, 11), 4 * Take(bits, 29, 6), Take(bits, 35, 4)) { ProbeFollows = Take(bits, 28, 1) != 0 };
        return true;
    }

    /// <summary>The bits a header of this version takes: 51 for version 0 (the retired layout), 55 otherwise.</summary>
    internal static int BitCount(in BurstHeader header) => header.Version == 0 ? Version0HeaderBits : HeaderBits;

    /// <summary>Writes the header in its version's layout and returns the bits written: <see cref="WriteVersion0"/> for version 0, <see cref="Write"/> otherwise.</summary>
    internal static int WriteAny(in BurstHeader header, Span<byte> bits)
    {
        if (header.Version == 0)
        {
            WriteVersion0(header, bits);
            return Version0HeaderBits;
        }

        Write(header, bits);
        return HeaderBits;
    }

    /// <summary>The 8-bit number version 0 gave a format (32 x band + rung), or -1 for a format that list did not have.</summary>
    internal static int Version0Format(int format)
    {
        if ((uint)format >= StandardFormats.Count)
        {
            return -1;
        }

        FormatSpec s = StandardFormats.Describe(format);
        return s.FirstListBand < 0 ? -1 : (s.FirstListBand * StandardFormats.Rungs) + s.Rung;
    }

    /// <summary>The format a version 0 number (0 to 255) named, in today's numbering: low edge 0, the band's top, the same rung.</summary>
    internal static int FromVersion0Format(int number) =>
        StandardFormats.Number(0, StandardFormats.TopOfFirstListBand(number / StandardFormats.Rungs), number % StandardFormats.Rungs);

    /// <summary>
    /// Writes a version 0 header's 51 bits: version 2, burst type 3, sender 6, destination 6, format 8, payload symbols in
    /// fours 6, burst number 4, then a CRC-16 over those 35 bits. The header's format is in today's numbering and must be
    /// one version 0 had. The version field is written as given, 0 to 2, as the prototype wrote it (its vectors include versions it did not read).
    /// For tests against recordings and the prototype's vectors; no station sends it.
    /// </summary>
    internal static void WriteVersion0(in BurstHeader header, Span<byte> bits)
    {
        if (bits.Length < Version0HeaderBits)
        {
            throw new ArgumentException("Need 51 bits of room.", nameof(bits));
        }

        int kind = (int)header.Kind;
        int format = Version0Format(header.Format);
        if (header.Version is < 0 or > 2 || kind is < 0 or > 7 || header.Sender is < 0 or > 63 || header.Destination is < 0 or > 63
            || format < 0 || header.PayloadSymbols < 0 || header.PayloadSymbols % 4 != 0 || header.PayloadSymbols / 4 > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(header), "A header field is out of range for version 0.");
        }

        int p = 0;
        Put(bits, ref p, header.Version, 2);
        Put(bits, ref p, kind, 3);
        Put(bits, ref p, header.Sender, 6);
        Put(bits, ref p, header.Destination, 6);
        Put(bits, ref p, format, 8);
        Put(bits, ref p, header.PayloadSymbols / 4, 6);
        Put(bits, ref p, header.BurstNumber & 15, 4);
        uint crc = BitCrc.Crc16(bits[..Version0CheckedBits]);
        Put(bits, ref p, (int)crc, 16);
    }

    /// <summary>
    /// Reads a version 0 header from its 51 bits, its format given in today's numbering. False when the check fails; a
    /// version other than 0 is returned with only the version set, as <see cref="TryRead"/> does.
    /// </summary>
    internal static bool TryReadVersion0(ReadOnlySpan<byte> bits, out BurstHeader header)
    {
        header = default;
        if (bits.Length < Version0HeaderBits)
        {
            return false;
        }

        if (BitCrc.Crc16(bits[..Version0CheckedBits]) != (uint)Take(bits, Version0CheckedBits, 16))
        {
            return false;
        }

        int version = Take(bits, 0, 2);
        if (version != 0)
        {
            header = new BurstHeader(version, BurstKind.Data, 0, 0, 0, 0, 0);
            return true;
        }

        header = new BurstHeader(0, (BurstKind)Take(bits, 2, 3), Take(bits, 5, 6), Take(bits, 11, 6), FromVersion0Format(Take(bits, 17, 8)), 4 * Take(bits, 25, 6), Take(bits, 31, 4));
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
