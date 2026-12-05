using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/pdn-soundmodem#991 review, finding 1: a burst's header must read only under the opening it was sent on. The new
/// openings reuse the same training rows and carrier order, so without an opening-specific check a 4, 5 or 6.5 kHz header also
/// reads under the full-band opening (and an older full-band burst under the new one), and the receiver accepts the wrong burst.
/// </summary>
public class OpeningIsolationTests
{
    private static readonly FormatOpening[] Openings =
    [
        FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1000Hz,
        FormatOpening.UpTo2000Hz, FormatOpening.UpTo4000Hz, FormatOpening.UpTo5000Hz, FormatOpening.UpTo6500Hz,
    ];

    [Fact]
    public void Every_report_reads_only_on_the_opening_it_was_sent_with()
    {
        foreach (FormatOpening sent in Openings)
        {
            var renderer = new BurstRenderer();
            float[] audio = new float[renderer.ReportSamples(sent)];
            renderer.RenderReport(BurstHeader.Report(1, 2, 100, false), sent, 0.0, audio);

            // Pad to the longest opening, as the receiver's capture is: a wider opening read from here finds the header's
            // symbols where it expects training, which is the cross-read this test exists to reject.
            float[] capture = new float[renderer.ReportSamples(FormatOpening.UpTo1000Hz)];
            audio.CopyTo(capture, 0);

            foreach (FormatOpening read in Openings)
            {
                var reader = new HeaderReader();
                bool ok = reader.TryRead(capture, renderer.LeadSamples, read, out BurstHeader header);
                if (read == sent)
                {
                    ok.Should().BeTrue("{0} report read on its own opening", sent);
                    header.Format.Should().Be(100, "{0}", sent);
                }
                else
                {
                    ok.Should().BeFalse("{0} report must not read on the {1} opening", sent, read);
                }
            }
        }
    }

    [Fact]
    public void Every_data_burst_reads_only_on_the_opening_it_was_sent_with()
    {
        for (int band = 0; band < 8; band++)
        {
            int format = (band * StandardFormats.Rungs) + 15;
            FormatOpening sent = StandardFormats.PayloadBandOpening(format);
            byte[] datagram = SimRig.Datagram(200 + band, 30);
            byte[] packed = new byte[4096];
            int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), new[] { new ReadOnlyMemory<byte>(datagram) }, packed);
            int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
            var header = BurstHeader.Data(1, 2, format, symbols, 0);
            var renderer = new BurstRenderer();
            float[] audio = new float[renderer.SamplesFor(format, symbols, sent)];
            renderer.RenderData(header, packed.AsSpan(0, length), audio, sent);

            // Pad to the opening with the most symbols and this payload, so every cross read has room to try.
            int longest = 9 + symbols;
            float[] capture = new float[renderer.LeadSamples + (longest * BurstRenderer.SymbolSamples)];
            audio.CopyTo(capture, 0);

            foreach (FormatOpening read in Openings)
            {
                var reader = new HeaderReader();
                bool ok = reader.TryRead(capture, renderer.LeadSamples, read, out BurstHeader got);
                if (read == sent)
                {
                    ok.Should().BeTrue("band {0} data burst read on its own opening {1}", band, sent);
                    got.Format.Should().Be(format, "band {0}", band);
                }
                else
                {
                    ok.Should().BeFalse("band {0} data burst on {1} must not read on the {2} opening", band, sent, read);
                }
            }
        }
    }

    [Fact]
    public void A_four_kHz_burst_is_rejected_on_the_full_opening_before_its_own()
    {
        int format = (3 * StandardFormats.Rungs) + 15;
        FormatOpening sent = FormatOpening.UpTo4000Hz;
        byte[] datagram = SimRig.Datagram(301, 30);
        byte[] packed = new byte[4096];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), new[] { new ReadOnlyMemory<byte>(datagram) }, packed);
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        var header = BurstHeader.Data(1, 2, format, symbols, 3);
        var renderer = new BurstRenderer();
        float[] audio = new float[renderer.SamplesFor(format, symbols, sent)];
        renderer.RenderData(header, packed.AsSpan(0, length), audio, sent);

        var reader = new HeaderReader();
        reader.TryRead(audio, renderer.LeadSamples, FormatOpening.Full, out _)
            .Should().BeFalse("the full-band opening must not accept a 4 kHz burst's header");
        reader.TryRead(audio, renderer.LeadSamples, sent, out BurstHeader got)
            .Should().BeTrue("the 4 kHz opening reads it");
        got.Format.Should().Be(format);
    }

    [Fact]
    public void A_four_kHz_header_that_decodes_under_the_full_opening_is_identified_by_its_own_check()
    {
        int format = (3 * StandardFormats.Rungs) + 15;
        FormatOpening sent = FormatOpening.UpTo4000Hz;
        byte[] datagram = SimRig.Datagram(302, 30);
        byte[] packed = new byte[4096];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), new[] { new ReadOnlyMemory<byte>(datagram) }, packed);
        int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        var header = BurstHeader.Data(1, 2, format, symbols, 4);
        var renderer = new BurstRenderer();
        float[] audio = new float[renderer.SamplesFor(format, symbols, sent)];
        renderer.RenderData(header, packed.AsSpan(0, length), audio, sent);

        // The full-band read fails its check but decodes the 51 bits: the format field names the 4 kHz band, and the check
        // under that band's other opening, the 4 kHz one, passes. The station uses that opening for the rest of the burst.
        var reader = new HeaderReader();
        reader.TryRead(audio, renderer.LeadSamples, FormatOpening.Full, out _).Should().BeFalse();
        reader.HasResult.Should().BeTrue("the full-band opening still decoded the header's bits");
        int peeked = BurstHeaderCodec.PeekFormat(reader.Bits);
        peeked.Should().Be(format, "the decoded format field is the one sent");
        StandardFormats.OtherOpening(peeked, FormatOpening.Full).Should().Be(sent);
        BurstHeaderCodec.TryRead(reader.Bits, sent, out BurstHeader read).Should().BeTrue("the check under the 4 kHz opening passes");
        read.Format.Should().Be(format);
        read.BurstNumber.Should().Be(4);

        var receiver = new PayloadReceiver();
        byte[] payload = new byte[PayloadReceiver.PayloadRoom(read)];
        PayloadReceiveResult result = receiver.Receive(audio, renderer.LeadSamples, read, reader.Bits, payload, sent);
        result.Accepted.Should().BeTrue("the payload reads on the 4 kHz opening the header identified");
        result.CheckPassed.Should().BeTrue();
    }

    [Fact]
    public void The_older_openings_keep_mask_zero_and_the_new_ones_have_distinct_masks()
    {
        BurstHeaderCodec.CrcMask(FormatOpening.Full).Should().Be(0);
        BurstHeaderCodec.CrcMask(FormatOpening.UpTo3000Hz).Should().Be(0);
        BurstHeaderCodec.CrcMask(FormatOpening.UpTo1500Hz).Should().Be(0);

        var masks = new HashSet<ushort>();
        foreach (FormatOpening opening in new[]
                 {
                     FormatOpening.UpTo1000Hz, FormatOpening.UpTo2000Hz, FormatOpening.UpTo4000Hz,
                     FormatOpening.UpTo5000Hz, FormatOpening.UpTo6500Hz,
                 })
        {
            ushort mask = BurstHeaderCodec.CrcMask(opening);
            mask.Should().NotBe(0, "{0}", opening);
            masks.Add(mask).Should().BeTrue("{0} has a mask of its own", opening);
        }

        // The older openings' bits are unchanged: the public writer is the full-band one, mask 0.
        var header = BurstHeader.Data(1, 2, 100, 4, 7);
        var plain = new byte[BurstHeaderCodec.HeaderBits];
        var opened = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(header, plain);
        BurstHeaderCodec.Write(header, opened, FormatOpening.Full);
        opened.Should().Equal(plain);
    }
}
