using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

public class StandardFormatsTests
{
    private static readonly System.Text.Json.JsonElement Vectors = LinkVectorFile.Load("formats.json");

    // The prototype's table of the first list: its numbers are the old ones (32 x band + rung) and are read through FirstList.
    private static IEnumerable<System.Text.Json.JsonElement> Formats => Vectors.GetProperty("formats").EnumerateArray();

    [Fact]
    public void All_256_Formats_Of_The_First_List_Describe_Themselves_As_The_Prototype_Does()
    {
        int n = 0;
        foreach (var f in Formats)
        {
            int old = f.GetProperty("number").GetInt32();
            old.Should().Be(n);
            int number = FirstList.Old(old);
            FormatSpec s = StandardFormats.Describe(number);
            s.Number.Should().Be(number);
            s.Low.Should().Be(0);
            s.Top.Should().Be(FirstList.TopOfBand[f.GetProperty("band").GetInt32()]);
            s.FirstListBand.Should().Be(f.GetProperty("band").GetInt32());
            s.Rung.Should().Be(f.GetProperty("rung").GetInt32());
            s.TopHz.Should().Be(f.GetProperty("top_hz").GetDouble());
            s.FirstCarrier.Should().Be(0);
            s.Carriers.Should().Be(f.GetProperty("carriers").GetInt32());
            s.InfoBitsPerCarrier.Should().Be(f.GetProperty("eta").GetDouble());
            s.ConstellationBits.Should().Be(f.GetProperty("bits").GetInt32());
            s.CodeRate.Should().Be(f.GetProperty("code_rate").GetDouble());
            s.DriveDb.Should().Be(f.GetProperty("drive_db").GetDouble());
            s.Opening.Should().Be(f.GetProperty("layout").GetString() switch { "full" => FormatOpening.Full, "n3x" => FormatOpening.UpTo3000Hz, _ => FormatOpening.UpTo1500Hz });
            s.KbitPerSecond.Should().Be(f.GetProperty("kbit_s").GetDouble());
            StandardFormats.Rate(number).Should().Be(f.GetProperty("rate").GetDouble());
            n++;
        }

        n.Should().Be(256);
    }

    [Fact]
    public void Information_Bits_Match_For_Every_Format_Of_The_First_List_At_Every_Length()
    {
        int checkedCount = 0;
        foreach (var f in Formats)
        {
            int number = f.GetProperty("number").OldFormat();
            int symbols = 4;
            foreach (var expected in f.GetProperty("info").EnumerateArray())
            {
                StandardFormats.InfoBits(number, symbols).Should().Be(expected.GetInt32(), "format {0} at {1} symbols", number, symbols);
                symbols += 4;
                checkedCount++;
            }
        }

        checkedCount.Should().Be(256 * 63);
    }

    [Fact]
    public void Slower_Matches_For_Every_Format_Of_The_First_List_And_Every_Step()
    {
        foreach (var f in Formats)
        {
            int number = f.GetProperty("number").OldFormat();
            int rungs = 1;
            foreach (var expected in f.GetProperty("slower").EnumerateArray())
            {
                StandardFormats.Slower(number, rungs).Should().Be(expected.OldFormat(), "format {0} by {1}", number, rungs);
                rungs++;
            }
        }
    }

    [Fact]
    public void The_Most_Robust_And_First_Contact_Formats_Are_The_Prototypes()
    {
        StandardFormats.MostRobust.Should().Be(Vectors.GetProperty("most_robust").OldFormat());
        StandardFormats.FirstContact.Should().Be(Vectors.GetProperty("first_contact").OldFormat());
        StandardFormats.MostRobust.Should().Be(416, "it was 192: low edge 0, the 1.5 kHz top (13), rung 0");
        StandardFormats.MostRobust.Should().Be(FirstList.Old(192));
        StandardFormats.Describe(416).KbitPerSecond.Should().BeApproximately(0.25, 0.01);
    }

    [Fact]
    public void A_Step_Slower_Never_Lands_On_Something_Faster()
    {
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            for (int r = 0; r <= 8; r++)
            {
                StandardFormats.Rate(StandardFormats.Slower(n, r)).Should().BeLessThanOrEqualTo(StandardFormats.Rate(n));
            }
        }
    }

    [Fact]
    public void Numbers_Outside_The_List_Are_Refused()
    {
        ((Action)(() => StandardFormats.Describe(2048))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => StandardFormats.Describe(-1))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => StandardFormats.Slower(0, -1))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => StandardFormats.Number(4, 0, 0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => StandardFormats.Number(0, 16, 0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => StandardFormats.Number(0, 0, 32))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_Test_Mapping_And_The_Librarys_Agree_On_The_First_List()
    {
        var seen = new HashSet<int>();
        for (int old = 0; old < 256; old++)
        {
            int number = FirstList.Old(old);
            seen.Add(number).Should().BeTrue();
            BurstHeaderCodec.Version0Format(number).Should().Be(old);
            BurstHeaderCodec.FromVersion0Format(old).Should().Be(number);
            FirstList.ToOld(number).Should().Be(old);
            StandardFormats.Describe(number).FirstListBand.Should().Be(old / 32);
        }

        for (int n = 0; n < StandardFormats.Count; n++)
        {
            (StandardFormats.Describe(n).FirstListBand >= 0).Should().Be(seen.Contains(n), "format {0}", n);
            FirstList.Has(n).Should().Be(seen.Contains(n), "format {0}", n);
        }
    }
}
