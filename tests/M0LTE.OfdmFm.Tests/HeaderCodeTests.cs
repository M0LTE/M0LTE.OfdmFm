using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The burst header's code against the prototype's <c>modem.layout_code(layout, 3).encode(bits)</c> (Vectors/header_code_vectors.json).</summary>
public class HeaderCodeTests
{
    private static readonly Lazy<JsonDocument> Doc = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Vectors", "header_code_vectors.json"))));

    /// <summary>The three openings the prototype's vectors cover. #991's five are this code's own and are proved by round trip.</summary>
    public static IEnumerable<object[]> Openings() =>
        new[] { FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz }.Select(o => new object[] { o });

    private static JsonElement Entry(FormatOpening opening) =>
        Doc.Value.RootElement.GetProperty("openings").EnumerateArray().First(e => e.GetProperty("opening").GetString() == opening.ToString());

    [Theory]
    [MemberData(nameof(Openings))]
    public void The_Coded_Bit_Counts_And_Plan_Match_The_Prototype(FormatOpening opening)
    {
        JsonElement e = Entry(opening);
        HeaderCode.CodedBits(opening).Should().Be(e.GetProperty("codedBits").GetInt32());
        HeaderCode.TransmitOrder(opening).ToArray().Should().Equal(CodeVectorFile.Ints(e.GetProperty("transmitOrder")), "transmit order");
        HeaderCode.CheckRows(opening).Should().Be(e.GetProperty("rows").GetInt32(), "check rows kept");
        e.GetProperty("z").GetInt32().Should().Be(9);
        e.GetProperty("fillers").GetArrayLength().Should().Be(39);
        HeaderCode.EncoderKind(opening).Should().Be(e.GetProperty("encoderKind").GetString());
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Every_Vector_Matches_The_Prototype_Bit_For_Bit(FormatOpening opening)
    {
        JsonElement e = Entry(opening);
        int n = e.GetProperty("codedBits").GetInt32();
        int count = 0;
        foreach (JsonElement h in e.GetProperty("headers").EnumerateArray())
        {
            byte[] header = CodeVectorFile.Bits(h.GetProperty("header").GetString()!, BurstHeaderCodec.HeaderBits);
            byte[] expected = CodeVectorFile.Bits(h.GetProperty("coded").GetString()!, n);
            var coded = new byte[n];
            HeaderCode.Encode(opening, header, coded);
            coded.AsSpan().CommonPrefixLength(expected).Should().Be(n, $"{opening} header {count}: first differing coded bit");
            count++;
        }

        count.Should().Be(200);
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Every_Full_Codeword_Has_A_Zero_Syndrome(FormatOpening opening)
    {
        foreach (JsonElement h in Entry(opening).GetProperty("headers").EnumerateArray())
        {
            byte[] header = CodeVectorFile.Bits(h.GetProperty("header").GetString()!, BurstHeaderCodec.HeaderBits);
            var word = new byte[HeaderCode.CodewordLength(opening)];
            HeaderCode.EncodeCodeword(opening, header, word);
            HeaderCode.SyndromeIsZero(opening, word).Should().BeTrue();
            word[^1] ^= 1;
            HeaderCode.SyndromeIsZero(opening, word).Should().BeFalse();
        }
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Encoding_Allocates_Nothing_After_First_Use(FormatOpening opening)
    {
        var header = new byte[BurstHeaderCodec.HeaderBits];
        header[3] = 1;
        var coded = new byte[HeaderCode.CodedBits(opening)];
        HeaderCode.Encode(opening, header, coded);
        AllocationMeasure.Minimum(() => HeaderCode.Encode(opening, header, coded)).Should().Be(0);
    }

    [Fact]
    public void The_Three_Openings_Take_666_480_And_336_Coded_Bits()
    {
        HeaderCode.CodedBits(FormatOpening.Full).Should().Be(666);
        HeaderCode.CodedBits(FormatOpening.UpTo3000Hz).Should().Be(480);
        HeaderCode.CodedBits(FormatOpening.UpTo1500Hz).Should().Be(336);
    }

    [Fact]
    public void A_Wrong_Length_Input_Or_Output_Is_Refused()
    {
        var ok = new byte[BurstHeaderCodec.HeaderBits];
        var coded = new byte[666];
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[50], coded))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[52], coded))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, ok, new byte[665]))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.UpTo1500Hz, ok, coded))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.CodedBits((FormatOpening)8))).Should().Throw<ArgumentOutOfRangeException>();
    }
}
