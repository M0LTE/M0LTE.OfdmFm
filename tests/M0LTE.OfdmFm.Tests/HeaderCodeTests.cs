using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The burst header's code against the prototype's <c>modem.layout_code(layout, 3).encode(bits)</c> (Vectors/header_code_vectors.json). The prototype's
/// header is version 0's, 51 bits; the same code carries version 1's 55 with four fewer filler bits, which <see cref="HeaderVersion1Tests"/> covers.
/// </summary>
public class HeaderCodeTests
{
    private const int V0 = BurstHeaderCodec.Version0HeaderBits;
    private static readonly OpeningLayout Old = PrototypeOpening.Layout;

    private static readonly Lazy<JsonDocument> Doc = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Vectors", "header_code_vectors.json"))));

    public static IEnumerable<object[]> Openings() =>
        Enum.GetValues<FormatOpening>().Select(o => new object[] { o });

    private static JsonElement Entry(FormatOpening opening) =>
        Doc.Value.RootElement.GetProperty("openings").EnumerateArray().First(e => e.GetProperty("opening").GetString() == opening.ToString());

    [Theory]
    [MemberData(nameof(Openings))]
    public void The_Coded_Bit_Counts_And_Plan_Match_The_Prototype(FormatOpening opening)
    {
        JsonElement e = Entry(opening);
        Old.HeaderCodedBits(opening).Should().Be(e.GetProperty("codedBits").GetInt32());
        HeaderCode.TransmitOrder(opening, V0, Old).ToArray().Should().Equal(CodeVectorFile.Ints(e.GetProperty("transmitOrder")), "transmit order");
        HeaderCode.CheckRows(opening, V0, Old).Should().Be(e.GetProperty("rows").GetInt32(), "check rows kept");
        e.GetProperty("z").GetInt32().Should().Be(9);
        e.GetProperty("fillers").GetArrayLength().Should().Be(39);
        HeaderCode.EncoderKind(opening, V0, Old).Should().Be(e.GetProperty("encoderKind").GetString());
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
            byte[] header = CodeVectorFile.Bits(h.GetProperty("header").GetString()!, V0);
            byte[] expected = CodeVectorFile.Bits(h.GetProperty("coded").GetString()!, n);
            var coded = new byte[n];
            HeaderCode.Encode(opening, header, coded, Old);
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
            byte[] header = CodeVectorFile.Bits(h.GetProperty("header").GetString()!, V0);
            var word = new byte[HeaderCode.CodewordLength(opening, V0, Old)];
            HeaderCode.EncodeCodeword(opening, header, word, Old);
            HeaderCode.SyndromeIsZero(opening, word, V0, Old).Should().BeTrue();
            word[^1] ^= 1;
            HeaderCode.SyndromeIsZero(opening, word, V0, Old).Should().BeFalse();
        }
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public void Encoding_Allocates_Nothing_After_First_Use(FormatOpening opening)
    {
        var header = new byte[BurstHeaderCodec.HeaderBits];
        header[3] = 1;
        var coded = new byte[HeaderCode.CodedBits(opening, OpeningLayout.Current)];
        HeaderCode.Encode(opening, header, coded, OpeningLayout.Current);
        AllocationMeasure.Minimum(() => HeaderCode.Encode(opening, header, coded, OpeningLayout.Current)).Should().Be(0);
    }

    [Fact]
    public void The_Three_Openings_Take_666_480_And_448_Coded_Bits()
    {
        HeaderCode.CodedBits(FormatOpening.Full, OpeningLayout.Current).Should().Be(666);
        HeaderCode.CodedBits(FormatOpening.UpTo3000Hz, OpeningLayout.Current).Should().Be(480);
        HeaderCode.CodedBits(FormatOpening.UpTo1500Hz, OpeningLayout.Current).Should().Be(448);
    }

    [Fact]
    public void A_Wrong_Length_Input_Or_Output_Is_Refused()
    {
        var ok = new byte[BurstHeaderCodec.HeaderBits];
        var coded = new byte[666];
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[50], coded, OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[52], coded, OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[54], coded, OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, new byte[56], coded, OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.Full, ok, new byte[665], OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.Encode(FormatOpening.UpTo1500Hz, ok, coded, OpeningLayout.Current))).Should().Throw<ArgumentException>();
        ((Action)(() => HeaderCode.CodedBits((FormatOpening)7, OpeningLayout.Current))).Should().Throw<ArgumentOutOfRangeException>();
    }
}
