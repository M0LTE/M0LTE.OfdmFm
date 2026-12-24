using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The header of version 1 (docs/dev/on-air-change-158.md, "The header, version 1"): 55 bits, the format 11 of them, a "probe follows" bit sent as 0,
/// and the check over the 39 bits before it. The layout is checked against a packer written here from the design's table, with its own check sum, and
/// against vectors this library generated and froze (Vectors/headers_v1.json: the prototype never had this header, so there is nothing of its to pin to).
/// </summary>
public class HeaderVersion1Tests
{
    private static readonly Lazy<JsonElement> Frozen = new(() => LinkVectorFile.Load("headers_v1.json"));

    // The design's table, in order: version 2, burst type 3, sender 6, destination 6, format 11, probe follows 1, length 6 (payload symbols in fours),
    // burst number 4, then the check, 16, over the 39 bits before it.
    private static byte[] Pack(int version, int kind, int sender, int destination, int format, int probe, int symbols, int burst)
    {
        var bits = new List<byte>();
        void Put(int value, int width)
        {
            for (int i = width - 1; i >= 0; i--)
            {
                bits.Add((byte)((value >> i) & 1));
            }
        }

        Put(version, 2);
        Put(kind, 3);
        Put(sender, 6);
        Put(destination, 6);
        Put(format, 11);
        Put(probe, 1);
        Put(symbols / 4, 6);
        Put(burst, 4);
        bits.Count.Should().Be(39);
        Put(Crc16(bits), 16);
        bits.Count.Should().Be(55);
        return [.. bits];
    }

    // CRC-16, polynomial 0x1021, started at all ones, most significant bit first, nothing reflected or inverted: the protocol document's header check.
    private static int Crc16(IEnumerable<byte> bits)
    {
        int reg = 0xFFFF;
        foreach (byte b in bits)
        {
            int top = (reg >> 15) & 1;
            reg = (reg << 1) & 0xFFFF;
            if ((top ^ b) != 0)
            {
                reg ^= 0x1021;
            }
        }

        return reg;
    }

    private static IEnumerable<BurstHeader> Sample()
    {
        var rng = new Random(158);
        yield return BurstHeader.Data(1, 2, 0, 4, 0);
        yield return BurstHeader.Data(63, 63, 2047, 252, 15);
        yield return BurstHeader.Data(1, 0, StandardFormats.FirstContact, 20, 3);
        yield return BurstHeader.Report(5, 6, 2047, true, notHeld: true);
        yield return BurstHeader.Identification(7, StandardFormats.FirstContact, 12, 9);
        yield return BurstHeader.SoundingBurst(3, 4, 5);
        for (int i = 0; i < 400; i++)
        {
            yield return new BurstHeader(1, (BurstKind)rng.Next(8), rng.Next(64), rng.Next(64), rng.Next(2048), 4 * rng.Next(64), rng.Next(16));
        }
    }

    [Fact]
    public void The_Header_Is_55_Bits_Laid_Out_As_The_Designs_Table()
    {
        BurstHeaderCodec.HeaderBits.Should().Be(55);
        BurstHeader.CurrentVersion.Should().Be(1);
        var bits = new byte[55];
        foreach (BurstHeader h in Sample())
        {
            BurstHeaderCodec.Write(h, bits);
            bits.Should().Equal(Pack(1, (int)h.Kind, h.Sender, h.Destination, h.Format, 0, h.PayloadSymbols, h.BurstNumber), h.ToString());
            BurstHeaderCodec.TryRead(bits, out BurstHeader back).Should().BeTrue();
            back.Should().Be(h);
            back.IsKnownVersion.Should().BeTrue();
        }
    }

    [Fact]
    public void Every_Format_Number_Goes_Through_The_Header()
    {
        var bits = new byte[55];
        for (int format = 0; format < StandardFormats.Count; format++)
        {
            BurstHeaderCodec.Write(BurstHeader.Report(9, 4, format, false), bits);
            BurstHeaderCodec.TryRead(bits, out BurstHeader back).Should().BeTrue();
            back.RecommendedFormat.Should().Be(format);
        }
    }

    [Fact]
    public void Probe_Follows_Is_The_Bit_After_The_Format()
    {
        BurstHeader h = BurstHeader.Data(9, 4, 1234, 88, 11);
        var sent = new byte[55];
        BurstHeaderCodec.Write(h, sent);
        sent[28].Should().Be(0, "bit 28 is probe follows: after version 2, type 3, sender 6, destination 6 and format 11");

        byte[] probed = Pack(1, (int)h.Kind, h.Sender, h.Destination, h.Format, 1, h.PayloadSymbols, h.BurstNumber);
        probed[28].Should().Be(1);
        BurstHeaderCodec.TryRead(probed, out BurstHeader back).Should().BeTrue();
        back.Should().Be(h with { ProbeFollows = true });
        var written = new byte[55];
        BurstHeaderCodec.Write(back, written);
        written.Should().Equal(probed);

        // Flipping the bit without redoing the check is an error like any other.
        sent[28] = 1;
        BurstHeaderCodec.TryRead(sent, out _).Should().BeFalse();
    }

    [Fact]
    public void Another_Version_Is_Read_Back_With_Only_Its_Version()
    {
        foreach (int version in new[] { 0, 2, 3 })
        {
            byte[] bits = Pack(version, 2, 33, 44, 1555, 0, 64, 7);
            BurstHeaderCodec.TryRead(bits, out BurstHeader h).Should().BeTrue();
            h.Should().Be(new BurstHeader(version, BurstKind.Data, 0, 0, 0, 0, 0));
            h.IsKnownVersion.Should().BeFalse();
        }
    }

    [Fact]
    public void A_Version_0_Burst_Is_Not_A_Version_1_Header_And_The_Other_Way_About()
    {
        // Neither layout can be taken for the other, even if the header code let the bits through (it does not: the two send different coded bits).
        // The 51 bits of a version 0 header followed by four zeros do pass version 1's check, always: the check over a message and the first four bits
        // of its own check is the rest of that check and four zeros. They then read as version 0, which a version 1 station does not know, and it
        // takes no field from them. A version 1 header's first 51 bits fail version 0's check fifteen times in sixteen, and the sixteenth reads as
        // version 1, which a reader of version 0 does not know either. The version field is what keeps the two apart.
        var old = new byte[55];
        var now = new byte[55];
        int tried = 0;
        int passedOld = 0;
        foreach (BurstHeader h in Sample().Where(h => FirstList.Has(h.Format)))
        {
            Array.Clear(old);
            BurstHeaderCodec.WriteVersion0(h.Version0(), old);
            BurstHeaderCodec.Write(h, now);
            BurstHeaderCodec.TryRead(old, out BurstHeader asNew).Should().BeTrue();
            asNew.Should().Be(new BurstHeader(0, BurstKind.Data, 0, 0, 0, 0, 0));
            asNew.IsKnownVersion.Should().BeFalse();
            if (BurstHeaderCodec.TryReadVersion0(now.AsSpan(0, 51), out BurstHeader asOld))
            {
                // One in sixteen pass (when the burst number's four bits are the top four of the check over the 35 before them); they read as version 1.
                asOld.Should().Be(new BurstHeader(1, BurstKind.Data, 0, 0, 0, 0, 0));
                passedOld++;
            }

            tried++;
        }

        tried.Should().BeGreaterThan(30);
        passedOld.Should().BeLessThan(tried / 4);
    }

    [Theory]
    [InlineData(FormatOpening.Full)]
    [InlineData(FormatOpening.UpTo3000Hz)]
    [InlineData(FormatOpening.UpTo1500Hz)]
    public void The_Header_Code_Carries_55_Bits_With_35_Fillers(FormatOpening opening)
    {
        // The same code as version 0 (5G NR base graph 2, lifting size 9: 90 information bits, the first 18 never sent), four fewer fillers.
        int[] order = HeaderCode.TransmitOrder(opening, 55, OpeningLayout.Current).ToArray();
        order.Length.Should().Be(HeaderCode.CodedBits(opening, OpeningLayout.Current));
        order.Should().OnlyContain(p => p >= 18 && !(p >= 55 && p < 90), "the punctured systematic bits and the 35 fillers are never sent");
        order.Take(37).Should().Equal(Enumerable.Range(18, 37), "the header's own bits from the 19th are sent first, in order");
        order[37].Should().Be(90, "then parity, from the first bit after the fillers");
        int[] old = HeaderCode.TransmitOrder(opening, BurstHeaderCodec.Version0HeaderBits, OpeningLayout.Current).ToArray();
        old.Length.Should().Be(order.Length, "the header's symbols carry the same number of coded bits as before");

        var rng = new Random(55 + (int)opening);
        var header = new byte[55];
        var word = new byte[HeaderCode.CodewordLength(opening, 55, OpeningLayout.Current)];
        var coded = new byte[HeaderCode.CodedBits(opening, OpeningLayout.Current)];
        var soft = new float[coded.Length];
        var decoded = new byte[55];
        for (int i = 0; i < 100; i++)
        {
            for (int b = 0; b < 55; b++)
            {
                header[b] = (byte)rng.Next(2);
            }

            HeaderCode.EncodeCodeword(opening, header, word, OpeningLayout.Current);
            HeaderCode.SyndromeIsZero(opening, word, 55, OpeningLayout.Current).Should().BeTrue();
            word.AsSpan(0, 55).SequenceEqual(header).Should().BeTrue();
            word.AsSpan(55, 35).ToArray().Should().OnlyContain(b => b == 0);
            HeaderCode.Encode(opening, header, coded, OpeningLayout.Current);
            for (int j = 0; j < coded.Length; j++)
            {
                coded[j].Should().Be(word[order[j]]);
                soft[j] = coded[j] == 0 ? 4f : -4f;
            }

            // A fifth of the coded bits erased and a few wrong: the code still gives the header back.
            for (int j = 0; j < coded.Length; j += 5)
            {
                soft[j] = 0;
            }

            for (int j = 2; j < coded.Length; j += 41)
            {
                soft[j] = -soft[j] / 4;
            }

            HeaderCode.TryDecode(opening, soft, decoded, OpeningLayout.Current).Should().BeTrue();
            decoded.Should().Equal(header);
        }
    }

    [Fact]
    public void A_Rendered_Burst_Of_Each_Opening_Is_Read_Back_With_Any_Format()
    {
        var renderer = new BurstRenderer(0);
        var reader = new HeaderReader();
        var old = new HeaderReader { Layout = PrototypeOpening.Layout };
        var samples = new float[22_000];
        var rng = new Random(11);
        foreach (FormatOpening opening in Enum.GetValues<FormatOpening>())
        {
            for (int i = 0; i < 12; i++)
            {
                BurstHeader sent = BurstHeader.Report(1 + rng.Next(63), 1 + rng.Next(63), rng.Next(2048), failed: i % 2 == 0);
                int n = renderer.RenderReport(sent, opening, 3.0, samples);
                reader.TryRead(samples.AsSpan(0, n), 0, opening, out BurstHeader got).Should().BeTrue();
                got.Should().Be(sent);
                reader.Converged.Should().BeTrue();
                reader.Bits.Length.Should().Be(55);

                // A reader set for the retired header makes nothing of it.
                old.TryRead(samples.AsSpan(0, n), 0, opening, out _).Should().BeFalse();
            }
        }
    }

    [Fact]
    public void A_Version_0_Header_Is_Rendered_Only_When_A_Test_Asks_For_It()
    {
        var renderer = new BurstRenderer(0);
        var samples = new float[22_000];
        BurstHeader old = BurstHeader.Report(1, 2, 416, false).Version0();
        ((Action)(() => renderer.RenderReport(old, FormatOpening.Full, 0, samples))).Should().Throw<ArgumentException>();
        renderer.Layout = PrototypeOpening.Layout;
        int n = renderer.RenderReport(old, FormatOpening.Full, 0, samples);
        new HeaderReader().TryRead(samples.AsSpan(0, n), 0, FormatOpening.Full, out _).Should().BeFalse("a station reads version 1 only");
        new HeaderReader { Layout = PrototypeOpening.Layout }.TryRead(samples.AsSpan(0, n), 0, FormatOpening.Full, out BurstHeader got).Should().BeTrue();
        got.Should().Be(old);
    }

    [Fact]
    public void The_Prelude_Stays_Two_Bytes_And_Carries_An_11_Bit_Format()
    {
        var packed = new byte[16];
        for (int format = 0; format < StandardFormats.Count; format++)
        {
            foreach (bool wanted in new[] { false, true })
            {
                var prelude = new PayloadPrelude(wanted, format, !wanted, null);
                PayloadCodec.Pack(prelude, default, packed).Should().Be(2);
                (packed[0] & 7).Should().Be(format >> 8, "the flag byte's three low bits are the format's top three");
                packed[1].Should().Be((byte)format);
                (packed[0] & 0xF8).Should().Be((wanted ? 0x80 : 0) | 0x20 | (wanted ? 0 : 0x10));
                PayloadCodec.TryUnpack(packed.AsSpan(0, 2), false, out PayloadPrelude back, out _).Should().BeTrue();
                back.Should().Be(prelude);
            }
        }

        // No format given: the three bits are 0 and are not read.
        PayloadCodec.Pack(new PayloadPrelude(true, null, false, null), default, packed).Should().Be(2);
        packed[0].Should().Be(0x80);
        packed[0] |= 5;
        PayloadCodec.TryUnpack(packed.AsSpan(0, 2), false, out PayloadPrelude none, out _).Should().BeTrue();
        none.Recommended.Should().BeNull();
        ((Action)(() => PayloadCodec.Pack(new PayloadPrelude(false, 2048, false, null), default, new byte[8]))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_Frozen_Headers_Are_Written_And_Read_As_Frozen()
    {
        int n = 0;
        var bits = new byte[55];
        foreach (JsonElement c in Frozen.Value.GetProperty("headers").EnumerateArray())
        {
            int[] f = [.. c.GetProperty("fields").EnumerateArray().Select(x => x.GetInt32())];
            var h = new BurstHeader(f[0], (BurstKind)f[1], f[2], f[3], f[4], f[5], f[6]);
            BurstHeaderCodec.Write(h, bits);
            LinkVectorFile.Hex(bits).Should().Be(c.GetProperty("bits").GetString());
            BurstHeaderCodec.TryRead(LinkVectorFile.Bits(c.GetProperty("bits").GetString()!, 55), out BurstHeader back).Should().BeTrue();
            back.Should().Be(h);
            n++;
        }

        n.Should().BeGreaterThanOrEqualTo(400);
    }

    [Fact]
    public void The_Frozen_Coded_Headers_Are_Encoded_As_Frozen()
    {
        int n = 0;
        foreach (JsonElement o in Frozen.Value.GetProperty("coded").EnumerateArray())
        {
            FormatOpening opening = Enum.Parse<FormatOpening>(o.GetProperty("opening").GetString()!);
            HeaderCode.CheckRows(opening, 55, OpeningLayout.Current).Should().Be(o.GetProperty("rows").GetInt32());
            HeaderCode.TransmitOrder(opening, 55, OpeningLayout.Current).ToArray().Should().Equal(o.GetProperty("transmitOrder").EnumerateArray().Select(x => x.GetInt32()));
            int count = HeaderCode.CodedBits(opening, OpeningLayout.Current);
            var coded = new byte[count];
            foreach (JsonElement c in o.GetProperty("cases").EnumerateArray())
            {
                HeaderCode.Encode(opening, LinkVectorFile.Bits(c.GetProperty("header").GetString()!, 55), coded, OpeningLayout.Current);
                LinkVectorFile.Hex(coded).Should().Be(c.GetProperty("coded").GetString());
                n++;
            }
        }

        n.Should().Be(3 * 60);
    }

    /// <summary>
    /// Writes Vectors/headers_v1.json from this library, for freezing. Run once with SM_FREEZE_DIR naming a directory; the file is then committed and the
    /// two tests above hold the library to it.
    /// </summary>
    [Fact]
    public void Freeze_The_Version_1_Header_Vectors()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_FREEZE_DIR") is not { Length: > 0 }, "set SM_FREEZE_DIR to write the vectors to freeze");
        string dir = Environment.GetEnvironmentVariable("SM_FREEZE_DIR")!;
        var bits = new byte[55];
        var headers = new List<object>();
        foreach (BurstHeader h in Sample())
        {
            BurstHeaderCodec.Write(h, bits);
            headers.Add(new { fields = new[] { h.Version, (int)h.Kind, h.Sender, h.Destination, h.Format, h.PayloadSymbols, h.BurstNumber }, bits = LinkVectorFile.Hex(bits) });
        }

        var coded = new List<object>();
        var rng = new Random(1158);
        foreach (FormatOpening opening in Enum.GetValues<FormatOpening>())
        {
            var cases = new List<object>();
            var word = new byte[HeaderCode.CodedBits(opening, OpeningLayout.Current)];
            foreach (BurstHeader h in Sample().Take(40))
            {
                BurstHeaderCodec.Write(h, bits);
                HeaderCode.Encode(opening, bits, word, OpeningLayout.Current);
                cases.Add(new { header = LinkVectorFile.Hex(bits), coded = LinkVectorFile.Hex(word) });
            }

            for (int i = 0; i < 20; i++)
            {
                for (int b = 0; b < 55; b++)
                {
                    bits[b] = (byte)rng.Next(2);
                }

                HeaderCode.Encode(opening, bits, word, OpeningLayout.Current);
                cases.Add(new { header = LinkVectorFile.Hex(bits), coded = LinkVectorFile.Hex(word) });
            }

            coded.Add(new { opening = opening.ToString(), rows = HeaderCode.CheckRows(opening, 55, OpeningLayout.Current), transmitOrder = HeaderCode.TransmitOrder(opening, 55, OpeningLayout.Current).ToArray(), cases });
        }

        var doc = new
        {
            note = "Header version 1 (55 bits), generated by M0LTE.OfdmFm itself on 23 December 2026 and frozen (M0LTE.OfdmFm#158). Not from the prototype, which never had this header.",
            headers,
            coded,
        };
        File.WriteAllText(Path.Combine(dir, "headers_v1.json"), JsonSerializer.Serialize(doc));
    }
}
