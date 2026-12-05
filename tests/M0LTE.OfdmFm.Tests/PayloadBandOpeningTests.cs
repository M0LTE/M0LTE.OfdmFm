using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/pdn-soundmodem#991's payload-band openings: the five new shapes, their header codes, the detector, the
/// receiver's use of the opening it heard, and the capability bit that keeps a neighbour without it on the older openings.
/// </summary>
public class PayloadBandOpeningTests
{
    private static readonly (FormatOpening Opening, int Carriers, int Training, int Header)[] Shapes =
    [
        (FormatOpening.UpTo1000Hz, 34, 6, 3),
        (FormatOpening.UpTo2000Hz, 77, 3, 2),
        (FormatOpening.UpTo4000Hz, 162, 1, 2),
        (FormatOpening.UpTo5000Hz, 205, 1, 2),
        (FormatOpening.UpTo6500Hz, 269, 1, 2),
    ];

    [Fact]
    public void Each_payload_band_opening_has_the_carriers_and_symbols_the_issue_gives()
    {
        foreach ((FormatOpening opening, int carriers, int training, int header) in Shapes)
        {
            HeaderReader.OpeningCarriers(opening).Should().Be(carriers, "{0}", opening);
            HeaderReader.TrainingSymbolCount(opening).Should().Be(training, "{0}", opening);
            HeaderReader.HeaderSymbolCount(opening).Should().Be(header, "{0}", opening);
            HeaderReader.OpeningSamples(opening).Should().Be((training + header) * BurstRenderer.SymbolSamples, "{0}", opening);
            BurstFinder.TrainingSymbolCount(opening).Should().Be(training, "{0}", opening);
            HeaderCode.CodedBits(opening).Should().Be(2 * carriers * header, "{0}", opening);
        }
    }

    [Fact]
    public void Each_band_maps_to_its_own_payload_band_opening_and_keeps_its_older_one()
    {
        FormatOpening[] payloadBand =
        [
            FormatOpening.Full, FormatOpening.UpTo6500Hz, FormatOpening.UpTo5000Hz, FormatOpening.UpTo4000Hz,
            FormatOpening.UpTo3000Hz, FormatOpening.UpTo2000Hz, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1000Hz,
        ];
        FormatOpening[] older =
        [
            FormatOpening.Full, FormatOpening.Full, FormatOpening.Full, FormatOpening.Full,
            FormatOpening.UpTo3000Hz, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1500Hz,
        ];
        for (int band = 0; band < 8; band++)
        {
            int format = (band * StandardFormats.Rungs) + 15;
            StandardFormats.PayloadBandOpening(format).Should().Be(payloadBand[band], "band {0}", band);
            StandardFormats.Describe(format).Opening.Should().Be(older[band], "band {0}", band);
        }
    }

    [Fact]
    public void Every_band_round_trips_with_its_payload_band_opening()
    {
        for (int band = 0; band < 8; band++)
        {
            int format = (band * StandardFormats.Rungs) + 15;
            FormatOpening opening = StandardFormats.PayloadBandOpening(format);
            byte[] datagram = SimRig.Datagram(100 + band, 30);
            byte[] packed = new byte[4096];
            int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), new[] { new ReadOnlyMemory<byte>(datagram) }, packed);
            int symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
            var header = BurstHeader.Data(1, 2, format, symbols, 0);
            var renderer = new BurstRenderer();
            float[] audio = new float[renderer.SamplesFor(format, symbols, opening)];
            renderer.RenderData(header, packed.AsSpan(0, length), audio, opening);

            var reader = new HeaderReader();
            reader.TryRead(audio, renderer.LeadSamples, opening, out BurstHeader read).Should().BeTrue("band {0}", band);
            read.Format.Should().Be(format, "band {0}", band);
            read.PayloadSymbols.Should().Be(symbols, "band {0}", band);

            var receiver = new PayloadReceiver();
            byte[] payload = new byte[PayloadReceiver.PayloadRoom(read)];
            PayloadReceiveResult result = receiver.Receive(audio, renderer.LeadSamples, read, reader.Bits, payload, opening);
            result.Accepted.Should().BeTrue("band {0}", band);
            result.CheckPassed.Should().BeTrue("band {0}", band);
            PayloadCodec.TryUnpack(payload.AsSpan(0, result.PayloadBytes), toEveryone: false, out _, out DatagramReader datagrams).Should().BeTrue("band {0}", band);
            datagrams.TryNext(out ReadOnlySpan<byte> got).Should().BeTrue("band {0}", band);
            got.SequenceEqual(datagram).Should().BeTrue("band {0}", band);
        }
    }

    [Fact]
    public void Every_payload_band_header_code_round_trips()
    {
        foreach ((FormatOpening opening, _, _, _) in Shapes)
        {
            int n = HeaderCode.CodedBits(opening);
            var random = new Random((int)opening);
            var header = new byte[BurstHeaderCodec.HeaderBits];
            var coded = new byte[n];
            var word = new byte[HeaderCode.CodewordLength(opening)];
            var soft = new float[n];
            var decoded = new byte[BurstHeaderCodec.HeaderBits];
            for (int trial = 0; trial < 50; trial++)
            {
                random.NextBytes(header);
                for (int i = 0; i < header.Length; i++)
                {
                    header[i] &= 1;
                }

                HeaderCode.Encode(opening, header, coded);
                HeaderCode.EncodeCodeword(opening, header, word);
                HeaderCode.SyndromeIsZero(opening, word).Should().BeTrue("{0} trial {1}: the codeword checks", opening, trial);
                for (int i = 0; i < n; i++)
                {
                    soft[i] = coded[i] == 0 ? 4f : -4f;
                }

                HeaderCode.TryDecode(opening, soft, decoded).Should().BeTrue("{0} trial {1}: the clean soft values decode", opening, trial);
                decoded.Should().Equal(header, "{0} trial {1}", opening, trial);
            }
        }
    }

    [Fact]
    public void The_detector_finds_each_payload_band_opening()
    {
        foreach ((FormatOpening opening, _, _, _) in Shapes)
        {
            var renderer = new BurstRenderer();
            float[] audio = new float[renderer.ReportSamples(opening)];
            renderer.RenderReport(BurstHeader.Report(1, 2, 100, false), opening, 0.0, audio);

            List<BurstCandidate> found = BurstFinder.Find(audio, opening, out _, fixedThreshold: 0.2);
            found.Should().ContainSingle("{0}", opening);
            found[0].Index.Should().Be(renderer.LeadSamples, "{0}", opening);
        }
    }

    [Fact]
    public void The_capability_word_carries_the_payload_band_opening_bit()
    {
        (Station.CapabilityWord & CapabilityFlags.PayloadBandOpening).Should().NotBe(0);
        (Station.CapabilityWord & CapabilityFlags.MeasuresSoundings).Should().NotBe(0);
    }

    [Fact]
    public void Under_a_cap_the_payload_band_opening_fits_bands_the_older_one_cannot()
    {
        const double peak = OccupiedBandwidth.AssumedPeakDeviationKhz;
        TransmitLimits narrow = OccupiedBandwidth.LimitsFor(11.0, peak, payloadBand: true);
        narrow.MaxDrive(0).Should().Be(TransmitLimits.NotUsed, "the 8 kHz band still does not fit 11 kHz");
        narrow.MaxDrive(1).Should().Be(TransmitLimits.NotUsed, "the 6.5 kHz band still does not fit 11 kHz");
        narrow.MaxDrive(2).Should().Be(0, "the 5 kHz band fits at its own drive on its own opening");
        narrow.MaxDrive(3).Should().Be(1, "the 4 kHz band fits +1 on its own opening");
        narrow.MaxDrive(4).Should().Be(2);
        narrow.MaxDrive(5).Should().Be(2);
        narrow.MaxDrive(6).Should().Be(2);
        narrow.MaxDrive(7).Should().Be(3);

        TransmitLimits narrow16 = OccupiedBandwidth.LimitsFor(16.0, peak, payloadBand: true);
        narrow16.MaxDrive(0).Should().Be(3);
        narrow16.MaxDrive(1).Should().Be(5);
        narrow16.MaxDrive(2).Should().Be(6);
        narrow16.MaxDrive(3).Should().Be(7);
        for (int band = 4; band < 8; band++)
        {
            narrow16.MaxDrive(band).Should().Be(9, "band {0}", band);
        }

        TransmitLimits older = OccupiedBandwidth.LimitsFor(11.0, peak);
        older.MaxDrive(3).Should().Be(TransmitLimits.NotUsed, "the 4 kHz band's older opening is on 8 kHz");
        older.MaxDrive(2).Should().Be(TransmitLimits.NotUsed, "the 5 kHz band's older opening is on 8 kHz");

        for (int band = 0; band < 8; band++)
        {
            OccupiedBandwidth.BurstKhzAt(band, 2, peak, payloadBand: true)
                .Should().BeLessThanOrEqualTo(OccupiedBandwidth.BurstKhzAt(band, 2, peak) + 1e-9, "band {0}", band);
        }
    }

    [Fact]
    public void A_neighbour_that_does_not_advertise_the_bit_is_sent_the_older_openings()
    {
        List<FormatOpening> advertised = Exchange(unadvertised: false);
        advertised.Should().Contain(o => OpeningShapes.IsPayloadBand(o), "a neighbour with the bit is sent the payload-band openings");

        List<FormatOpening> hidden = Exchange(unadvertised: true);
        hidden.Should().NotContain(o => OpeningShapes.IsPayloadBand(o), "a neighbour without the bit is sent the older openings");
    }

    private static List<FormatOpening> Exchange(bool unadvertised)
    {
        var rig = new SimRig(2, seed: 1);
        rig.Nodes[1].ReceiveLowPassHz = 1500;
        rig.Stations[1].PayloadBandOpeningUnadvertised = unadvertised;
        var seen = new List<FormatOpening>();
        rig.Stations[1].CandidateJudged = (index, opening, read, at) =>
        {
            if (read)
            {
                seen.Add(opening);
            }
        };

        rig.RunTo(6);
        int tag = 0;
        for (int round = 0; round < 12; round++)
        {
            rig.RunTo(9 + (round * 6));
            rig.Send(1, 2, ++tag, reportWanted: true);
            rig.RunTo(12 + (round * 6));
            rig.Send(2, 1, ++tag, reportWanted: true);
        }

        rig.RunTo(100);
        return seen;
    }
}
