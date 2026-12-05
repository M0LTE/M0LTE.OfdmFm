using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied-bandwidth cap of packet-net/pdn-soundmodem#887, slice 1: the table, the per-band limits, the Transmit item on the air and read
/// back, the recommender that honours it, and the clamp that keeps every burst inside the cap. Unit tests: no seeds and no simulated traffic.
/// </summary>
public class OccupiedBandwidthCapTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;
    private const double PeakDeviationKhz = OccupiedBandwidth.AssumedPeakDeviationKhz;

    [Fact]
    public void The_table_rises_with_deviation_in_every_band()
    {
        for (int band = 0; band < 8; band++)
        {
            double last = 0;
            for (double rms = 0.1; rms <= 3.0; rms += 0.1)
            {
                double khz = OccupiedBandwidth.KhzAt(band, rms);
                khz.Should().BeGreaterThan(last, "band {0} at {1} kHz rms deviation", band, rms);
                last = khz;
            }
        }
    }

    [Fact]
    public void The_table_is_the_lab_model_plus_the_guard()
    {
        // The measured 4 kHz format at its own drive and at +2: 8.9 and 10.5 kHz in the peak lab, plus the 0.7 kHz bench guard and 0.35 kHz format spread.
        OccupiedBandwidth.KhzAt(3, OccupiedBandwidth.RmsDeviationKhz(0, PeakDeviationKhz)).Should().BeApproximately(9.9, 0.1);
        OccupiedBandwidth.KhzAt(3, OccupiedBandwidth.RmsDeviationKhz(2, PeakDeviationKhz)).Should().BeApproximately(11.6, 0.1);
    }

    [Fact]
    public void Eleven_kHz_leaves_the_wide_bands_unused_and_the_narrow_ones_with_some_room()
    {
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);

        limits.MaxDrive(0).Should().Be(TransmitLimits.NotUsed, "the 8 kHz band does not fit at drive 0");
        limits.MaxDrive(1).Should().Be(TransmitLimits.NotUsed, "the 6.5 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(2).Should().Be(TransmitLimits.NotUsed, "the 5 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(3).Should().Be(TransmitLimits.NotUsed, "the 4 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(4).Should().Be(2, "the 3 kHz band has two");
        limits.MaxDrive(5).Should().Be(2, "the 2 kHz band opens on 3 kHz and has two");
        limits.MaxDrive(6).Should().Be(2, "the 1.5 kHz band has two");
        limits.MaxDrive(7).Should().Be(2, "the 1 kHz band opens on 1.5 kHz and has two");

        PinTheLimit(limits, 11.0);
    }

    [Fact]
    public void Sixteen_kHz_fits_every_band_at_two_decibels()
    {
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(16.0, PeakDeviationKhz);

        limits.MaxDrive(0).Should().Be(3);
        limits.MaxDrive(1).Should().Be(3, "the 6.5 kHz band's opening is on 8 kHz");
        limits.MaxDrive(2).Should().Be(3, "the 5 kHz band's opening is on 8 kHz");
        limits.MaxDrive(3).Should().Be(3, "the 4 kHz band's opening is on 8 kHz");
        limits.MaxDrive(4).Should().Be(9);
        limits.MaxDrive(5).Should().Be(9);
        limits.MaxDrive(6).Should().Be(9);
        limits.MaxDrive(7).Should().Be(9);
        for (int band = 0; band < 8; band++)
        {
            limits.MaxDrive(band).Should().BeGreaterThanOrEqualTo(2, "the design says every band fits at +2 under 16 kHz");
        }

        PinTheLimit(limits, 16.0);
    }

    /// <summary>The limit is the highest whole drive that fits, and the next decibel does not (or the band is not used).</summary>
    private static void PinTheLimit(TransmitLimits limits, double capKhz)
    {
        for (int band = 0; band < 8; band++)
        {
            int limit = limits.MaxDrive(band);
            if (limit == TransmitLimits.NotUsed)
            {
                OccupiedBandwidth.BurstKhzAt(band, 0, PeakDeviationKhz).Should().BeGreaterThan(capKhz, "band {0} fits neither its payload nor its opening at drive 0", band);
                continue;
            }

            OccupiedBandwidth.BurstKhzAt(band, limit, PeakDeviationKhz).Should().BeLessThanOrEqualTo(capKhz + 1e-9, "band {0} fits both windows at its limit", band);
            if (limit < TransmitLimits.Highest)
            {
                OccupiedBandwidth.BurstKhzAt(band, limit + 1, PeakDeviationKhz).Should().BeGreaterThan(capKhz, "band {0} does not fit both windows one decibel higher", band);
            }
        }
    }

    [Fact]
    public void The_opening_band_is_the_one_the_renderer_uses()
    {
        for (int band = 0; band < 8; band++)
        {
            int expected = band <= 3 ? 0 : band <= 5 ? 4 : 6;
            OccupiedBandwidth.OpeningBand(band).Should().Be(expected, "band {0}", band);
        }

        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec spec = StandardFormats.Describe(n);
            int fromOpening = spec.Opening switch
            {
                FormatOpening.Full => 0,
                FormatOpening.UpTo3000Hz => 4,
                _ => 6,
            };
            OccupiedBandwidth.OpeningBand(spec.Band).Should().Be(fromOpening, "format {0}'s opening band", n);
            StandardFormats.OpeningSymbols(n).Should().Be(spec.Opening switch
            {
                FormatOpening.Full => 2,
                FormatOpening.UpTo3000Hz => 5,
                _ => 9,
            }, "format {0}'s training and header symbols", n);
        }
    }

    [Fact]
    public void A_burst_at_its_bands_limit_holds_the_cap_over_its_opening()
    {
        foreach (double cap in new[] { 11.0, 16.0 })
        {
            TransmitLimits limits = OccupiedBandwidth.LimitsFor(cap, PeakDeviationKhz);
            for (int band = 0; band < 8; band++)
            {
                byte limit = limits.MaxDrive(band);
                if (limit == TransmitLimits.NotUsed)
                {
                    continue;
                }

                int format = band * StandardFormats.Rungs;
                var renderer = new BurstRenderer { MaxDriveDb = limit };
                byte[] datagram = SimRig.Datagram(1, 30);
                byte[] packed = new byte[200_000];
                int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
                BurstHeader header = BurstHeader.Data(1, 2, format, 64, 0);
                float[] audio = new float[renderer.SamplesFor(format, 64)];
                renderer.RenderData(header, packed.AsSpan(0, length), audio);

                int lead = renderer.LeadSamples;
                var body = new double[audio.Length - lead];
                for (int i = 0; i < body.Length; i++)
                {
                    body[i] = audio[lead + i];
                }

                int openingSamples = StandardFormats.OpeningSymbols(format) * BurstRenderer.SymbolSamples;
                double opening = PeakHandlingLab.FmOccupiedKhz(body, PeakDeviationKhz * 1000.0, 0, openingSamples);
                double whole = PeakHandlingLab.FmOccupiedKhz(body, PeakDeviationKhz * 1000.0);
                Hostile.Say($"CAPWINDOW cap={cap:F0} band={band} limit={limit} fmt={format} opening={opening:F2} whole={whole:F2}");
                opening.Should().BeLessThanOrEqualTo(cap + 0.25, "cap {0} kHz, band {1}: the opening window is inside it", cap, band);
                whole.Should().BeLessThanOrEqualTo(cap + 0.25, "cap {0} kHz, band {1}: the whole burst is inside it", cap, band);
            }
        }
    }

    [Fact]
    public void The_item_carries_band_zero_in_the_top_nibble_of_the_first_byte()
    {
        var limits = TransmitLimits.FromBytes([0x12, 0x34, 0x56, 0x78]);
        for (int band = 0; band < 8; band++)
        {
            limits.MaxDrive(band).Should().Be((byte)(band + 1));
        }

        Span<byte> written = stackalloc byte[4];
        limits.WriteBytes(written);
        written.ToArray().Should().Equal(0x12, 0x34, 0x56, 0x78);
    }

    [Fact]
    public void A_station_without_a_cap_announces_nothing_and_constrains_nothing()
    {
        var station = new Station(new Random(1));
        station.OccupiedBandwidthKhz.Should().BeNull();
        station.OwnTransmitLimits.Known.Should().BeFalse("no cap leaves every band and every format alone");
        StandardFormats.Rate(station.Adaptation.Choose(2, 0).Format).Should().Be(StandardFormats.Rate(StandardFormats.FirstContact), "with nothing heard, a station without a cap chooses as it always did");
    }

    [Fact]
    public void A_capped_station_holds_its_limits()
    {
        var station = new Station(new Random(1)) { OccupiedBandwidthKhz = 11.0 };
        station.OccupiedBandwidthKhz.Should().Be(11.0);
        station.OwnTransmitLimits.MaxDrive(0).Should().Be(TransmitLimits.NotUsed);
        station.OwnTransmitLimits.MaxDrive(5).Should().Be(2);
    }

    [Fact]
    public void A_cap_below_the_narrowest_burst_is_refused()
    {
        var station = new Station(new Random(1));
        double least = OccupiedBandwidth.MinimumCapKhz;
        Action below = () => station.OccupiedBandwidthKhz = least - 0.1;
        below.Should().Throw<ArgumentOutOfRangeException>();
        Action negative = () => station.OccupiedBandwidthKhz = -1;
        negative.Should().Throw<ArgumentOutOfRangeException>();
        station.OccupiedBandwidthKhz.Should().BeNull("a refused setting changes nothing");
    }

    [Fact]
    public void The_item_round_trips_through_a_prelude()
    {
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);
        Span<byte> value = stackalloc byte[TransmitLimits.BandBytes + CalibrationCodec.DeviationBytes];
        limits.WriteBytes(value[..TransmitLimits.BandBytes]);
        value[TransmitLimits.BandBytes..].Clear();
        var extensions = new[] { new ExtensionItem(CalibrationCodec.TransmitTag, value.ToArray()) };
        byte[] packed = new byte[200];
        int length = PayloadCodec.Pack(new PayloadPrelude(true, null, false, 0), extensions, default, packed);

        PayloadCodec.TryUnpack(packed.AsSpan(0, length), toEveryone: false, out _, out ExtensionReader items, out _).Should().BeTrue();
        bool found = false;
        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> itemValue))
        {
            if (tag == CalibrationCodec.TransmitTag)
            {
                found = true;
                TransmitLimits.FromBytes(itemValue).MaxDrive(5).Should().Be(limits.MaxDrive(5));
            }
        }

        found.Should().BeTrue("the item is in the extension block");
    }

    [Fact]
    public void A_calibrated_deviation_moves_the_caps_limits_and_rides_in_the_same_item()
    {
        var station = new Station(new Random(1)) { OccupiedBandwidthKhz = 11.0 };
        TransmitLimits atAssumed = station.OwnTransmitLimits;
        station.TellOwnDeviationForTest(2, 8.0);
        station.OwnTransmitLimits.MaxDrive(5).Should().Be(OccupiedBandwidth.LimitsFor(11.0, 8.0, payloadBand: true).MaxDrive(5), "the cap uses the calibrated figure");
        station.OwnTransmitLimits.MaxDrive(5).Should().NotBe(atAssumed.MaxDrive(5), "8 kHz peak deviation is not the assumed 5.85");

        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        rig.Stations[0].TellOwnDeviationForTest(2, 8.0);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.RunTo(30);

        rig.Stations[1].Adaptation.TryGetNeighbour(rig.Stations[0].StationNumber, out LinkNeighbour? heard).Should().BeTrue();
        heard!.TransmitLimits.MaxDrive(5).Should().Be(OccupiedBandwidth.LimitsFor(11.0, 8.0, payloadBand: true).MaxDrive(5), "the limits in the item are the calibrated ones");
        rig.Stations[1].DeviationOf(rig.Stations[0].StationNumber).Should().Be(8.0, "the calibration figure rides in the same item");
    }

    [Fact]
    public void A_capped_station_radiates_nothing_wider_than_its_cap()
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        foreach (SimNode node in rig.Nodes)
        {
            node.CapMeterPeakDeviationKhz = PeakDeviationKhz;
        }

        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.RunTo(30);

        rig.Nodes[0].PeakOccupiedBandwidthKhz.Should().BeGreaterThan(0, "the station transmitted");
        rig.Nodes[0].PeakOccupiedBandwidthKhz.Should().BeLessThanOrEqualTo(11.0, "no burst may be wider than the cap");
        rig.Nodes[1].PeakOccupiedBandwidthKhz.Should().BeLessThanOrEqualTo(11.0, "a report from a capped station is inside it too");
        rig.Nodes[0].PeakOccupiedWindowKhz.Should().BeLessThanOrEqualTo(11.0, "no window of a burst, the opening included, may be wider than the cap");
        rig.Nodes[1].PeakOccupiedWindowKhz.Should().BeLessThanOrEqualTo(11.0, "a report's opening is inside the cap too");
    }

    [Fact]
    public void A_capped_station_is_heard_with_its_limits()
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.RunTo(30);

        rig.Stations[1].Adaptation.TryGetNeighbour(rig.Stations[0].StationNumber, out LinkNeighbour? heard).Should().BeTrue();
        heard!.TransmitLimits.Known.Should().BeTrue("the burst carried the item");
        heard.TransmitLimits.MaxDrive(0).Should().Be(TransmitLimits.NotUsed);
        heard.TransmitLimits.MaxDrive(5).Should().Be(2);
    }

    [Fact]
    public void An_older_station_neither_announces_nor_reads_the_item()
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0, ignoresTransmitLimits: i => i == 1);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.RunTo(30);

        rig.Stations[1].Adaptation.TryGetNeighbour(rig.Stations[0].StationNumber, out LinkNeighbour? heard).Should().BeTrue();
        heard!.TransmitLimits.Known.Should().BeFalse("an older station does not send the item");
    }

    [Fact]
    public void A_recommendation_in_a_band_the_cap_does_not_use_steps_to_the_fastest_usable_band_and_never_faster()
    {
        var link = new LinkAdaptation(1);
        link.OwnTransmitLimits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);
        link.HeardReport(2, 31, failed: false, now: 0);

        LinkChoice choice = link.Choose(2, 0);
        StandardFormats.Describe(choice.Format).Band.Should().Be(4, "the 3 kHz band is the widest an 11 kHz cap uses");
        StandardFormats.Rate(choice.Format).Should().BeLessThanOrEqualTo(StandardFormats.Rate(31), "never faster than what it was told");
        choice.Format.Should().NotBe(StandardFormats.FirstContact, "the slowest format is not a substitute for a band the cap does not use");
    }

    [Fact]
    public void The_recommender_honours_a_neighbours_limits()
    {
        var station = new LinkAdaptation(1);
        double[] quality = Enumerable.Repeat(Math.Pow(10, 30.0 / 10.0), Carriers).ToArray();
        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);
        station.HeardData(2, 1, 31, decoded: true, quality, now: 10);
        station.HeardData(2, 1, 31, decoded: true, quality, now: 20);
        int before = station.ReportFor(2)!.Value;
        StandardFormats.Describe(before).Band.Should().Be(0, "a 30 dB path carries the widest band's fastest rungs");

        TransmitLimits limits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);
        station.HeardTransmitLimits(2, limits, 25);
        int after = station.ReportFor(2)!.Value;
        limits.BandUsable(StandardFormats.Describe(after).Band).Should().BeTrue("the 8 and 6.5 kHz bands are not used under 11 kHz");
        StandardFormats.Describe(after).Band.Should().BeGreaterThanOrEqualTo(4, "the 8, 6.5, 5 and 4 kHz bands are not used under 11 kHz");
        int band = StandardFormats.Describe(after).Band;
        limits.EffectiveDrive(after).Should().BeLessThanOrEqualTo(limits.MaxDrive(band), "the sender will render it at no more than the band's limit");
    }
}
