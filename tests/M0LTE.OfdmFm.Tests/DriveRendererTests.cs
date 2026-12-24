using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The rendering of an advised drive offset: zero is byte for byte the burst every earlier version sent; above zero is the peak
/// lab's clip and filter on the opening and the payload alike, so the average level rises while the occupied band stays the one
/// the opening already uses. A report, identification or sounding is never driven by it.
/// </summary>
public class DriveRendererTests
{
    private static (BurstHeader Header, byte[] Payload, int Length, int Symbols, int Known) Burst(int format, int symbols = 16)
    {
        byte[] datagram = Enumerable.Range(0, 8).Select(i => (byte)((i * 13) + 7)).ToArray();
        byte[] packed = new byte[100_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
        BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
        FormatSpec spec = StandardFormats.Describe(format);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        return (header, packed, length, symbols, known);
    }

    private static float[] Render(int format, double offset, double? maxDrive = null, int symbols = 16)
    {
        (BurstHeader header, byte[] payload, int length, _, _) = Burst(format, symbols);
        var renderer = new BurstRenderer { DriveOffsetDb = offset, MaxDriveDb = maxDrive };
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, payload.AsSpan(0, length), audio);
        return audio;
    }

    [Theory]
    [InlineData(188)] // was 124 in the first list
    [InlineData(382)] // was 190 in the first list
    [InlineData(122)] // was 90 in the first list
    [InlineData(31)]
    public void An_Offset_Of_Zero_Is_Byte_For_Byte_What_The_Station_Sent_Before(int format)
    {
        float[] before = Render(format, 0);
        (BurstHeader header, byte[] payload, int length, _, _) = Burst(format);
        var renderer = new BurstRenderer();
        float[] after = new float[renderer.SamplesFor(format, 16)];
        renderer.RenderData(header, payload.AsSpan(0, length), after);
        after.Should().Equal(before);
    }

    [Theory]
    [InlineData(188, 1)] // was 124 in the first list
    [InlineData(188, 2)] // was 124 in the first list
    [InlineData(188, 3)] // was 124 in the first list
    [InlineData(382, 2)] // was 190 in the first list
    [InlineData(31, 2)]
    public void A_Positive_Offset_Raises_The_Average_And_Keeps_The_Peak(int format, double offset)
    {
        (BurstHeader header, _, _, int symbols, int known) = Burst(format);
        float[] before = Render(format, 0, symbols: symbols);
        float[] after = Render(format, offset, symbols: symbols);
        int payloadAt = BurstRenderer.DefaultLeadSamples + (known * BurstRenderer.SymbolSamples);
        double gain = 20 * Math.Log10(Rms(after.AsSpan(payloadAt)) / Rms(before.AsSpan(payloadAt)));
        gain.Should().BeGreaterThan(offset * 0.7, "the clip and filter spends the peak headroom on average level");
        gain.Should().BeLessThan(offset + 0.2);
        after.Should().OnlyContain(v => Math.Abs(v) <= BurstRenderer.PeakLimit + 1e-6, "the peak stays where the sound card has room");
    }

    [Theory]
    [InlineData(188, 2)] // was 124 in the first list
    [InlineData(382, 2)] // was 190 in the first list
    [InlineData(122, 2)] // was 90 in the first list
    [InlineData(31, 1)]
    public void A_Driven_Burst_Still_Reads_And_Receives(int format, double offset)
    {
        (BurstHeader header, _, _, int symbols, _) = Burst(format);
        float[] audio = Render(format, offset, symbols: symbols);
        FormatOpening opening = StandardFormats.Describe(format).Opening;
        var reader = new HeaderReader();
        reader.TryRead(audio, BurstRenderer.DefaultLeadSamples, opening, out BurstHeader read).Should().BeTrue();
        read.Should().Be(header);

        var receiver = new PayloadReceiver();
        byte[] received = new byte[PayloadReceiver.PayloadRoom(read)];
        PayloadReceiveResult result = receiver.Receive(audio, BurstRenderer.DefaultLeadSamples, read, reader.Bits, received);
        result.Accepted.Should().BeTrue();
        result.CheckPassed.Should().BeTrue();
    }

    [Fact]
    public void The_Cap_Still_Clamps_The_Total_Drive()
    {
        // The 4 kHz band's top rungs are at the format's drive; a cap limit of 0 leaves no room.
        float[] free = Render(FirstList.Old(124), 2);
        float[] capped = Render(FirstList.Old(124), 2, maxDrive: 0);
        Rms(capped.AsSpan(BurstRenderer.DefaultLeadSamples)).Should().BeLessThan(Rms(free.AsSpan(BurstRenderer.DefaultLeadSamples)));
        capped.Should().OnlyContain(v => Math.Abs(v) <= BurstRenderer.PeakLimit + 1e-6);
    }

    [Fact]
    public void A_Report_Is_Unchanged_At_Any_Offset()
    {
        var before = new BurstRenderer();
        var after = new BurstRenderer { DriveOffsetDb = 3 };
        BurstHeader header = BurstHeader.Report(1, 2, FirstList.Old(124), failed: false);
        float[] a = new float[before.ReportSamples(FormatOpening.Full)];
        float[] b = new float[a.Length];
        before.RenderReport(header, FormatOpening.Full, 0.0, a);
        after.RenderReport(header, FormatOpening.Full, 0.0, b);
        b.Should().Equal(a);
    }

    [Fact]
    public void An_Identification_Burst_Is_Unchanged_At_Any_Offset()
    {
        byte[] payload = new byte[64];
        int length = PayloadCodec.PackIdentification("M0LTE"u8, 0x0003, default, payload);
        BurstHeader header = BurstHeader.Identification(1, StandardFormats.FirstContact, PayloadCodec.SymbolsFor(StandardFormats.FirstContact, length)!.Value, 0);
        var before = new BurstRenderer();
        var after = new BurstRenderer { DriveOffsetDb = 3 };
        int total = before.SamplesFor(header.Format, header.PayloadSymbols);
        float[] a = new float[total];
        float[] b = new float[total];
        before.RenderData(header, payload.AsSpan(0, length), a);
        after.RenderData(header, payload.AsSpan(0, length), b);
        b.Should().Equal(a, "the offset belongs to a data burst to one station, never to an identification");
    }

    private static double Rms(ReadOnlySpan<float> x)
    {
        double sum = 0;
        for (int i = 0; i < x.Length; i++)
        {
            sum += (double)x[i] * x[i];
        }

        return Math.Sqrt(sum / Math.Max(1, x.Length));
    }
}
