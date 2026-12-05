using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The Tune item's one byte: low nibble the offset used, high nibble the advice or none.</summary>
public class DriveTuningCodecTests
{
    [Theory]
    [InlineData(0, 0, 0x00)]
    [InlineData(1, 0, 0x01)]
    [InlineData(3, 2, 0x23)]
    [InlineData(0, 15, 0xF0)]
    [InlineData(2, 15, 0xF2)]
    public void The_Byte_Is_The_Two_Nibbles(int used, int advised, byte expected)
    {
        DriveTuningCodec.Encode(used, advised).Should().Be(expected);
        DriveTuningCodec.TryRead([expected], out int readUsed, out int? readAdvised, out _).Should().BeTrue();
        readUsed.Should().Be(used);
        readAdvised.Should().Be(advised == 15 ? null : advised);
    }

    [Fact]
    public void A_Barred_Trial_Keeps_The_Advice_And_Says_No_Trials()
    {
        DriveTuningCodec.Encode(0, 2, trialsBarred: true).Should().Be(0x60);
        DriveTuningCodec.TryRead([0x60], out int used, out int? advised, out bool barred).Should().BeTrue();
        used.Should().Be(0);
        advised.Should().Be(2);
        barred.Should().BeTrue();

        DriveTuningCodec.Encode(0, -1, trialsBarred: true).Should().Be(0x40);
        DriveTuningCodec.TryRead([0x40], out _, out int? none, out bool barredNone).Should().BeTrue();
        none.Should().Be(0);
        barredNone.Should().BeTrue();
    }

    [Fact]
    public void A_Value_This_Version_Does_Not_Define_Is_Ignored_Not_Guessed()
    {
        DriveTuningCodec.TryRead([0x8F], out int used, out int? advised, out bool barred).Should().BeTrue();
        barred.Should().BeFalse();
        used.Should().Be(0, "a low nibble outside 0 to 3 is no extra drive");
        advised.Should().BeNull("a high nibble outside 0 to 3 and 15 is no advice");
    }

    [Fact]
    public void An_Item_With_No_Byte_Is_Not_Read()
    {
        DriveTuningCodec.TryRead([], out _, out _, out _).Should().BeFalse();
    }
}
