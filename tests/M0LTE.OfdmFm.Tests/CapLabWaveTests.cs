using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The cap lab's own rendering gives the library's samples for the library's formats, so its figures for other tone ranges are comparable.</summary>
public class CapLabWaveTests
{
    [Theory]
    [InlineData(0, 31, 0, false)]
    [InlineData(1, 0, 6, false)]
    [InlineData(2, 31, 9, false)]
    [InlineData(3, 12, 3, false)]
    [InlineData(4, 31, -12, false)]
    [InlineData(5, 20, 6, false)]
    [InlineData(6, 0, 6, false)]
    [InlineData(7, 31, 0, false)]
    [InlineData(0, 31, 2, true)]
    [InlineData(3, 0, 8, true)]
    [InlineData(5, 31, 1, true)]
    [InlineData(7, 8, 7, true)]
    public void The_lab_renders_the_library_formats_sample_for_sample(int band, int rung, int drive, bool clipFilter)
    {
        int format = (band * StandardFormats.Rungs) + rung;
        FormatSpec spec = StandardFormats.Describe(format);
        var renderer = new BurstRenderer();
        if (clipFilter)
        {
            // The station's path for a drive offset: the offset over the format's own drive, then the clip filter.
            renderer.DriveOffsetDb = drive - spec.DriveDb;
            renderer.DriveOffsetDb.Should().BeGreaterThan(0);
        }
        else
        {
            renderer.ExtraDriveDb = drive - spec.DriveDb;
        }

        const int Symbols = 16;
        var packed = new byte[200_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(TestBurst.Datagram(3, 30))], packed);
        length = Math.Min(length, PayloadCodec.Capacity(format, Symbols));
        var audio = new float[renderer.SamplesFor(format, Symbols)];
        renderer.RenderData(BurstHeader.Data(1, 2, format, Symbols, 5), packed.AsSpan(0, length), audio);

        int lastBin = CapLabWave.TopLastBins[CapLabWave.OldBandTop[band]];
        (lastBin - CapLabWave.FirstBin + 1).Should().Be(spec.Carriers);
        CapLabWave.OpeningOf(lastBin).Should().Be(spec.Opening);
        double[] body = new CapLabWave().Burst(CapLabWave.FirstBin, lastBin, rung, drive, Symbols, 3, 5, format, clipFilter);

        body.Should().Equal(audio.Skip(renderer.LeadSamples).Select(v => (double)v));
    }
}
