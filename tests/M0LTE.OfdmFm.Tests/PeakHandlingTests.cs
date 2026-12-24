using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The station's peak handling, on a bare renderer: the payload is driven above the format's level, held to the opening's band and
/// peak, and the opening itself is left exactly as it was, so the header and identification read as they always did.
/// </summary>
public class PeakHandlingTests
{
    private static (BurstHeader Header, byte[] Payload, int Length, int Symbols, int Known) Burst(int format, int symbols = 16)
    {
        byte[] datagram = Enumerable.Range(0, 8).Select(i => (byte)((i * 11) + 3)).ToArray();
        byte[] packed = new byte[100_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
        BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
        FormatSpec spec = StandardFormats.Describe(format);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        return (header, packed, length, symbols, known);
    }

    private static float[] Render(int format, TransmitPeakHandling handling, int symbols = 16)
    {
        (BurstHeader header, byte[] payload, int length, _, _) = Burst( format, symbols);
        var renderer = new BurstRenderer { PeakHandling = handling };
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, payload.AsSpan(0, length), audio);
        return audio;
    }

    [Theory]
    [InlineData(186)] // was 122 in the first list
    [InlineData(380)] // was 188 in the first list
    [InlineData(122)] // was 90 in the first list
    [InlineData(31)]
    public void The_Payload_Is_Louder_And_The_Peak_Is_Still_The_Limit(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        float[] before = Render(format, TransmitPeakHandling.None);
        float[] after = Render(format, TransmitPeakHandling.ClipFilterAll);
        int lead = BurstRenderer.DefaultLeadSamples;
        int payloadAt = lead + (known * BurstRenderer.SymbolSamples);

        double beforeRms = Rms(before.AsSpan(payloadAt));
        double afterRms = Rms(after.AsSpan(payloadAt));
        (20 * Math.Log10(afterRms / beforeRms)).Should().BeGreaterThan(1.4, "the payload uses the peak headroom");
        after.AsSpan().ToArray().Should().OnlyContain(v => Math.Abs(v) <= BurstRenderer.PeakLimit + 1e-6, "the peak stays at the limit the sound card has room for");
        beforeRms.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData(186)] // was 122 in the first list
    [InlineData(380)] // was 188 in the first list
    [InlineData(31)]
    public void Nothing_New_Leaves_The_Opening_Band(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        float[] before = Render(format, TransmitPeakHandling.None);
        float[] after = Render(format, TransmitPeakHandling.ClipFilterAll);
        double beforeOut = AboveBand(before, spec);
        double afterOut = AboveBand(after, spec);
        afterOut.Should().BeLessThanOrEqualTo(beforeOut + 1.0, "the payload is held to the band the opening already occupies");
    }

    [Theory]
    [InlineData(416)] // was 192 in the first list
    [InlineData(382)] // was 190 in the first list
    [InlineData(186)] // was 122 in the first list
    [InlineData(24)]
    public void A_Burst_Still_Reads_And_Receives(int format)
    {
        (BurstHeader header, byte[] payload, int length, int symbols, _) = Burst(format, symbols: 16);
        float[] audio = Render(format, TransmitPeakHandling.ClipFilterAll, symbols);
        FormatOpening opening = StandardFormats.Describe(format).Opening;
        int start = BurstRenderer.DefaultLeadSamples;
        var reader = new HeaderReader();
        reader.TryRead(audio, start, opening, out BurstHeader read).Should().BeTrue();
        read.Should().Be(header);

        var receiver = new PayloadReceiver();
        byte[] received = new byte[PayloadReceiver.PayloadRoom(read)];
        PayloadReceiveResult result = receiver.Receive(audio, start, read, reader.Bits, received);
        result.Accepted.Should().BeTrue();
        result.CheckPassed.Should().BeTrue();
    }

    [Fact]
    public void A_Report_Is_Unchanged()
    {
        var before = new BurstRenderer();
        var after = new BurstRenderer { PeakHandling = TransmitPeakHandling.ClipFilterAll };
        BurstHeader header = BurstHeader.Report(1, 2, FirstList.Old(122), failed: false);
        float[] a = new float[before.ReportSamples(FormatOpening.Full)];
        float[] b = new float[a.Length];
        before.RenderReport(header, FormatOpening.Full, 0.0, a);
        after.RenderReport(header, FormatOpening.Full, 0.0, b);
        b.Should().Equal(a, "a report is a header-only burst and keeps the level and shape it had");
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

    private static double AboveBand(float[] audio, FormatSpec spec)
    {
        double topHz = spec.Opening switch
        {
            FormatOpening.Full => 8000,
            FormatOpening.UpTo3000Hz => 3000,
            _ => 1500,
        };
        int size = 4096;
        var re = new double[size];
        var im = new double[size];
        var window = new double[size];
        for (int i = 0; i < size; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / size));
        }

        double inside = 0;
        double outside = 0;
        for (int start = BurstRenderer.DefaultLeadSamples; start + size <= audio.Length; start += size / 2)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int i = 0; i < size; i++)
            {
                re[i] = audio[start + i] * window[i];
            }

            RealFft.Forward(re, im);
            for (int k = 0; k < size / 2; k++)
            {
                double power = (re[k] * re[k]) + (im[k] * im[k]);
                if (k * (double)BurstRenderer.SampleRate / size <= topHz)
                {
                    inside += power;
                }
                else
                {
                    outside += power;
                }
            }
        }

        return 10 * Math.Log10((outside + 1e-30) / (inside + 1e-30));
    }
}
