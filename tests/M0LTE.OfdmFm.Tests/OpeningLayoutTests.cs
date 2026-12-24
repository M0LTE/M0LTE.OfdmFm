using System.Reflection;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The 1.5 kHz opening of six training and four header symbols (M0LTE.OfdmFm#158), and that the six and three it replaced cannot be met on the air: only a
/// test makes that layout and only a test hands it over.
/// </summary>
public class OpeningLayoutTests
{
    [Fact]
    public void The_1500_Hz_Opening_Has_Six_Training_And_Four_Header_Symbols()
    {
        OpeningLayout now = OpeningLayout.Current;
        (int, int, int) Counts(OpeningLayout l, FormatOpening o) => (l.TrainingSymbols(o), l.HeaderSymbols(o), l.HeaderCodedBits(o));
        Counts(now, FormatOpening.Full).Should().Be((1, 1, 666));
        Counts(now, FormatOpening.UpTo3000Hz).Should().Be((3, 2, 480));
        Counts(now, FormatOpening.UpTo1500Hz).Should().Be((6, 4, 448));
        Counts(PrototypeOpening.Layout, FormatOpening.UpTo1500Hz).Should().Be((6, 3, 336));
        StandardFormats.OpeningSymbols(StandardFormats.FirstContact).Should().Be(10);
        PrototypeOpening.Layout.OpeningSymbols(FormatOpening.UpTo1500Hz).Should().Be(9);
        PrototypeOpening.Layout.OpeningSamples(FormatOpening.UpTo1500Hz).Should().Be(9 * BurstRenderer.SymbolSamples);
        Station.CeilingSymbolsFor(StandardFormats.FirstContact).Should().Be(44, "a full burst at first contact carries what it did");
        ((Action)(() => _ = new OpeningLayout([1, 3, 7], [1, 2, 4]))).Should().Throw<ArgumentException>("buffers are sized for today's opening");
    }

    [Theory]
    [InlineData(FormatOpening.Full)]
    [InlineData(FormatOpening.UpTo3000Hz)]
    [InlineData(FormatOpening.UpTo1500Hz)]
    public void An_Opening_Is_Measured_Whatever_Its_Number_Of_Header_Symbols(FormatOpening opening)
    {
        // What a failed payload is judged by, and what the receive window is chosen by: once for each header symbol, then again from the kept delays.
        BurstHeader sent = BurstHeader.Report(5, 6, StandardFormats.FirstContact, false);
        foreach (OpeningLayout layout in new[] { OpeningLayout.Current, PrototypeOpening.Layout })
        {
            var renderer = new BurstRenderer { Layout = layout };
            var audio = new float[renderer.ReportSamples(opening)];
            BurstHeader header = layout.Version0Headers ? sent.Version0() : sent;
            renderer.RenderReport(header, opening, 0, audio);
            var reader = new HeaderReader { Layout = layout };
            reader.TryRead(audio, renderer.LeadSamples, opening, out _).Should().BeTrue();
            var measurer = new OpeningMeasurer { Layout = layout };
            var quality = new double[StandardFormats.FullBandCarriers];
            measurer.Prepare(opening, 0, reader.Bits);
            for (int early = 0; early <= 20; early += 20)
            {
                measurer.MeasurePrepared(audio, renderer.LeadSamples - early, quality).Should().BeTrue();
                quality.Take(StandardFormats.OpeningCarriers(opening)).Min().Should().BeGreaterThan(1000, "a clean opening reads over 30 dB on every tone");
            }
        }
    }

    [Fact]
    public void The_Library_Holds_One_Layout_And_A_Station_Uses_It()
    {
        var held = typeof(OpeningLayout).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(f => !f.DeclaringType!.ContainsGenericParameters && f.FieldType == typeof(OpeningLayout))
            .Select(f => f.GetValue(null));
        held.Should().ContainSingle().Which.Should().BeSameAs(OpeningLayout.Current);
        OpeningLayout.Current.Version0Headers.Should().BeFalse();
        new Station(new Random(1)).ReceiveLayout.Should().BeSameAs(OpeningLayout.Current);
        new HeaderReader().Layout.Should().BeSameAs(OpeningLayout.Current);
        new TrackedReceiver().Layout.Should().BeSameAs(OpeningLayout.Current);
        new BurstRenderer().Layout.Should().BeSameAs(OpeningLayout.Current);
    }

    [Fact]
    public void A_Station_Makes_Nothing_Of_A_Burst_In_The_Old_Layout_And_A_Recordings_Reader_Reads_It()
    {
        BurstHeader sent = BurstHeader.Report(5, 6, StandardFormats.FirstContact, false).Version0();
        var renderer = new BurstRenderer { Layout = PrototypeOpening.Layout };
        var audio = new float[renderer.ReportSamples(FormatOpening.UpTo1500Hz)];
        renderer.RenderReport(sent, FormatOpening.UpTo1500Hz, 0, audio);
        new HeaderReader().TryRead(audio, renderer.LeadSamples, FormatOpening.UpTo1500Hz, out _).Should().BeFalse();
        new HeaderReader { Layout = PrototypeOpening.Layout }.TryRead(audio, renderer.LeadSamples, FormatOpening.UpTo1500Hz, out BurstHeader got).Should().BeTrue();
        got.Should().Be(sent);
    }
}
