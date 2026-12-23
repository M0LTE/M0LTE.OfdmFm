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

    // The top edge that one of the eight bands of the first list became. The table was measured for those eight; the tests below that name a band are
    // about them, as they were. The sixteen tops are covered by the tests that loop over StandardFormats.Tops.
    private static int Top(int band) => FirstList.TopOfBand[band];

    [Fact]
    public void The_table_rises_with_deviation_in_every_band()
    {
        for (int band = 0; band < 8; band++)
        {
            double last = 0;
            for (double rms = 0.1; rms <= 3.0; rms += 0.1)
            {
                double khz = OccupiedBandwidth.KhzAt(Top(band), rms);
                khz.Should().BeGreaterThan(last, "band {0} at {1} kHz rms deviation", band, rms);
                last = khz;
            }
        }
    }

    [Fact]
    public void The_table_is_the_lab_model_plus_the_guard()
    {
        // The measured 4 kHz format at its own drive and at +2: 8.9 and 10.5 kHz in the peak lab, plus the 0.7 kHz bench guard and 0.35 kHz format spread.
        OccupiedBandwidth.KhzAt(Top(3), OccupiedBandwidth.RmsDeviationKhz(0, PeakDeviationKhz)).Should().BeApproximately(9.9, 0.1);
        OccupiedBandwidth.KhzAt(Top(3), OccupiedBandwidth.RmsDeviationKhz(2, PeakDeviationKhz)).Should().BeApproximately(11.6, 0.1);
    }

    [Fact]
    public void Eleven_kHz_leaves_the_wide_bands_unused_and_the_narrow_ones_with_some_room()
    {
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);

        limits.MaxDrive(Top(0)).Should().Be(TransmitLimits.NotUsed, "the 8 kHz band does not fit at drive 0");
        limits.MaxDrive(Top(1)).Should().Be(TransmitLimits.NotUsed, "the 6.5 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(Top(2)).Should().Be(TransmitLimits.NotUsed, "the 5 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(Top(3)).Should().Be(TransmitLimits.NotUsed, "the 4 kHz band's opening is on 8 kHz, which does not fit");
        limits.MaxDrive(Top(4)).Should().Be(2, "the 3 kHz band has two");
        limits.MaxDrive(Top(5)).Should().Be(2, "the 2 kHz band opens on 3 kHz and has two");
        limits.MaxDrive(Top(6)).Should().Be(2, "the 1.5 kHz band has two");
        limits.MaxDrive(Top(7)).Should().Be(2, "the 1 kHz band opens on 1.5 kHz and has two");

        PinTheLimit(limits, 11.0);
    }

    [Fact]
    public void Sixteen_kHz_fits_every_band_at_two_decibels()
    {
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(16.0, PeakDeviationKhz);

        limits.MaxDrive(Top(0)).Should().Be(3);
        limits.MaxDrive(Top(1)).Should().Be(3, "the 6.5 kHz band's opening is on 8 kHz");
        limits.MaxDrive(Top(2)).Should().Be(3, "the 5 kHz band's opening is on 8 kHz");
        limits.MaxDrive(Top(3)).Should().Be(3, "the 4 kHz band's opening is on 8 kHz");
        limits.MaxDrive(Top(4)).Should().Be(9);
        limits.MaxDrive(Top(5)).Should().Be(9);
        limits.MaxDrive(Top(6)).Should().Be(9);
        limits.MaxDrive(Top(7)).Should().Be(9);
        for (int band = 0; band < 8; band++)
        {
            limits.MaxDrive(Top(band)).Should().BeGreaterThanOrEqualTo(2, "the design says every band fits at +2 under 16 kHz");
        }

        PinTheLimit(limits, 16.0);
    }

    /// <summary>The limit is the highest whole drive that fits, and the next decibel does not (or the top is not used). Every one of the sixteen tops.</summary>
    private static void PinTheLimit(TransmitLimits limits, double capKhz)
    {
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            int limit = limits.MaxDrive(top);
            if (limit == TransmitLimits.NotUsed)
            {
                OccupiedBandwidth.BurstKhzAt(top, 0, PeakDeviationKhz).Should().BeGreaterThan(capKhz, "top {0} fits neither its payload nor its opening at drive 0", top);
                continue;
            }

            OccupiedBandwidth.BurstKhzAt(top, limit, PeakDeviationKhz).Should().BeLessThanOrEqualTo(capKhz + 1e-9, "top {0} fits both windows at its limit", top);
            if (limit < TransmitLimits.Highest)
            {
                OccupiedBandwidth.BurstKhzAt(top, limit + 1, PeakDeviationKhz).Should().BeGreaterThan(capKhz, "top {0} does not fit both windows one decibel higher", top);
            }
        }
    }

    [Fact]
    public void The_opening_band_is_the_one_the_renderer_uses()
    {
        for (int band = 0; band < 8; band++)
        {
            int expected = band <= 3 ? 0 : band <= 5 ? 4 : 6;
            OccupiedBandwidth.OpeningTop(Top(band)).Should().Be(Top(expected), "band {0}", band);
        }

        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec spec = StandardFormats.Describe(n);
            int fromOpening = spec.Opening switch
            {
                FormatOpening.Full => 0,
                FormatOpening.UpTo3000Hz => 7,
                _ => 13,
            };
            OccupiedBandwidth.OpeningTop(spec.Top).Should().Be(fromOpening, "format {0}'s opening band", n);
            StandardFormats.Describe(StandardFormats.Number(0, fromOpening, 0)).Carriers.Should().Be(HeaderReader.OpeningCarriers(spec.Opening), "the opening's band is that top's own tones");
            StandardFormats.OpeningSymbols(n).Should().Be(spec.Opening switch
            {
                FormatOpening.Full => 2,
                FormatOpening.UpTo3000Hz => 5,
                _ => 9,
            }, "format {0}'s training and header symbols", n);
        }
    }

    // Provisional, 23 December 2026 (M0LTE.OfdmFm#158): the occupied-bandwidth table has measured rows for the eight tops of the first list only. Each
    // of the other eight reads the row of the next wider measured top until the lab method is run for it, which this pins so the borrowing cannot change
    // unnoticed. It is the cautious side: a narrower band occupies no more than a wider one at the same drive, for every drive the limits use.
    [Fact]
    public void A_top_with_no_measured_row_has_the_limit_of_the_next_wider_measured_top()
    {
        int[] nextWider = [0, 1, 1, 3, 3, 5, 5, 7, 7, 7, 7, 11, 11, 13, 13, 15];
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            OccupiedBandwidth.IsMeasured(top).Should().Be(nextWider[top] == top, "top {0}", top);
            OccupiedBandwidth.IsMeasured(top).Should().Be(Array.IndexOf(FirstList.TopOfBand, top) >= 0, "top {0}: the measured tops are the first list's", top);
            OccupiedBandwidth.MeasuredRow(top).Should().Be(Array.IndexOf(FirstList.TopOfBand, nextWider[top]), "top {0}", top);
            for (double rms = 0.1; rms <= 3.0; rms += 0.1)
            {
                OccupiedBandwidth.KhzAt(top, rms).Should().Be(OccupiedBandwidth.KhzAt(nextWider[top], rms), "top {0} at {1} kHz rms deviation", top, rms);
            }
        }

        foreach (double cap in new[] { 9.0, 11.0, 12.5, 14.0, 16.0, 20.0 })
        {
            TransmitLimits limits = OccupiedBandwidth.LimitsFor(cap, PeakDeviationKhz);
            for (int top = 0; top < StandardFormats.Tops; top++)
            {
                // The limit also looks at the opening's band, which a narrower top can change (the 1.75 kHz top opens on 3 kHz where the 2 kHz one does
                // too, but the 3.5 kHz top opens on the full band where the 3 kHz one does not). So a new top is never allowed more than the next wider
                // measured top with the same opening, and never more than its own narrower measured neighbour.
                if (!OccupiedBandwidth.IsMeasured(top))
                {
                    int wider = nextWider[top];
                    if (OccupiedBandwidth.OpeningTop(wider) == OccupiedBandwidth.OpeningTop(top))
                    {
                        limits.MaxDrive(top).Should().Be(limits.MaxDrive(wider), "cap {0}, top {1}", cap, top);
                    }
                }
            }

            PinTheLimit(limits, cap);
        }
    }

    [Fact]
    public void The_minimum_cap_is_still_the_first_contact_formats_at_drive_0()
    {
        // The 1.5 kHz top is top edge 13 and the measured table's row 6: 7.371 kHz at drive 0 plus the 1.05 kHz of guards. Indexing the table by the old
        // band number 6 as a top edge would read the 3.5 kHz top instead and raise the minimum to 9.6 kHz.
        StandardFormats.Describe(StandardFormats.FirstContact).Top.Should().Be(13);
        OccupiedBandwidth.MeasuredRow(13).Should().Be(6);
        OccupiedBandwidth.MinimumCapKhz.Should().BeApproximately(8.42, 0.005);
        Station.MinimumOccupiedBandwidthKhz.Should().Be(OccupiedBandwidth.MinimumCapKhz);
    }

    [Fact]
    public void The_table_never_narrows_as_the_top_widens_at_the_drives_the_limits_use()
    {
        for (int drive = 0; drive <= TransmitLimits.Highest; drive++)
        {
            for (int top = 1; top < StandardFormats.Tops; top++)
            {
                OccupiedBandwidth.BurstKhzAt(top, drive, PeakDeviationKhz).Should().BeLessThanOrEqualTo(OccupiedBandwidth.BurstKhzAt(top - 1, drive, PeakDeviationKhz) + 1e-9, "drive {0}, top {1}", drive, top);
            }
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
                byte limit = limits.MaxDrive(Top(band));
                if (limit == TransmitLimits.NotUsed)
                {
                    continue;
                }

                int format = FirstList.Of(band, 0);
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
    public void The_item_carries_top_zero_in_the_top_nibble_of_the_first_byte()
    {
        TransmitLimits.TopBytes.Should().Be(8, "sixteen nibbles, one for each top edge");
        var limits = TransmitLimits.FromBytes([0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0]);
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            limits.MaxDrive(top).Should().Be((byte)((top + 1) & 15));
        }

        Span<byte> written = stackalloc byte[8];
        limits.WriteBytes(written);
        written.ToArray().Should().Equal(0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0);
        ((Action)(() => TransmitLimits.Unknown.MaxDrive(16))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => TransmitLimits.Unknown.MaxDrive(-1))).Should().Throw<ArgumentOutOfRangeException>();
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
        station.OwnTransmitLimits.MaxDrive(Top(0)).Should().Be(TransmitLimits.NotUsed);
        station.OwnTransmitLimits.MaxDrive(Top(5)).Should().Be(2);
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
        Span<byte> value = stackalloc byte[TransmitLimits.TopBytes + CalibrationCodec.DeviationBytes];
        limits.WriteBytes(value[..TransmitLimits.TopBytes]);
        value[TransmitLimits.TopBytes..].Clear();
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
                TransmitLimits.FromBytes(itemValue).MaxDrive(Top(5)).Should().Be(limits.MaxDrive(Top(5)));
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
        station.OwnTransmitLimits.MaxDrive(Top(5)).Should().Be(OccupiedBandwidth.LimitsFor(11.0, 8.0).MaxDrive(Top(5)), "the cap uses the calibrated figure");
        station.OwnTransmitLimits.MaxDrive(Top(5)).Should().NotBe(atAssumed.MaxDrive(Top(5)), "8 kHz peak deviation is not the assumed 5.85");

        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        rig.Stations[0].TellOwnDeviationForTest(2, 8.0);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        rig.RunTo(30);

        rig.Stations[1].Adaptation.TryGetNeighbour(rig.Stations[0].StationNumber, out LinkNeighbour? heard).Should().BeTrue();
        heard!.TransmitLimits.MaxDrive(Top(5)).Should().Be(OccupiedBandwidth.LimitsFor(11.0, 8.0).MaxDrive(Top(5)), "the limits in the item are the calibrated ones");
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

    // M0LTE.OfdmFm#160 measured a payload with a raised low edge up to 0.25 kHz over the table, about 0.1 more than the format spread allows for.
    [Fact]
    public void A_raised_low_edge_is_held_to_the_drive_its_own_figure_fits()
    {
        OccupiedBandwidth.RaisedLowEdgeKhz.Should().Be(0.25);
        int lowered = 0;
        foreach (double cap in new[] { OccupiedBandwidth.MinimumCapKhz, 9.0, 11.0, 12.5, 14.0, 16.0, 20.0 })
        {
            foreach (double peak in new[] { 3.0, PeakDeviationKhz, 7.0 })
            {
                TransmitLimits limits = OccupiedBandwidth.LimitsFor(cap, peak);
                for (int n = 0; n < StandardFormats.Count; n++)
                {
                    FormatSpec spec = StandardFormats.Describe(n);
                    double? drive = OccupiedBandwidth.DriveLimit(n, limits, cap, peak);
                    if (spec.Low == 0 && (n != StandardFormats.MostRobust || limits.TopUsable(spec.Top)))
                    {
                        drive.Should().Be(limits.DriveFor(n), "format {0} starts at the first tone: its top's limit is its own", n);
                        continue;
                    }

                    double most = limits.DriveFor(n) ?? 0.0;
                    drive.Should().NotBeNull();
                    drive!.Value.Should().BeLessThanOrEqualTo(most, "format {0} never goes harder than its top's limit", n);
                    double rms = OccupiedBandwidth.RmsDeviationKhz(drive.Value, peak);
                    (OccupiedBandwidth.KhzAt(spec.Top, rms) + 0.25).Should().BeLessThanOrEqualTo(cap, "format {0}'s payload, the measured excess included, is inside {1} kHz", n, cap);
                    OccupiedBandwidth.KhzAt(OccupiedBandwidth.OpeningTop(spec.Top), rms).Should().BeLessThanOrEqualTo(cap, "format {0}'s opening is inside {1} kHz", n, cap);
                    if (drive.Value < most)
                    {
                        lowered++;
                        OccupiedBandwidth.BurstKhzAt(spec.Top, drive.Value + 1, peak, spec.Low).Should().BeGreaterThan(cap, "format {0} is held no lower than it must be", n);
                    }
                }
            }
        }

        lowered.Should().BeGreaterThan(0, "some raised low edges do not fit at their top's limit");
    }

    // A host can name any format, so a capped station can be asked for a raised low edge today although the rules never choose one.
    [Theory]
    [InlineData(null, 13, 0, -1.0)] // the least cap allowed, which the 1.5 kHz top only just fits from the first tone
    [InlineData(11.0, 7, 0, 1.0)] // the 3 kHz top is allowed 2 dB from the first tone
    [InlineData(11.0, 7, 31, 0.0)]
    [InlineData(11.0, 0, 0, -4.0)] // a top the cap does not use at all
    [InlineData(16.0, 7, 0, 6.0)]
    public void A_capped_station_told_to_send_a_raised_low_edge_stays_inside_its_cap(double? capKhz, int top, int rung, double driveDb)
    {
        double cap = capKhz ?? OccupiedBandwidth.MinimumCapKhz;
        for (int low = 1; low < StandardFormats.Lows; low++)
        {
            int format = StandardFormats.Number(low, top, rung);
            var rig = new SimRig(2, occupiedBandwidthKhz: cap);
            rig.Nodes[0].CapMeterPeakDeviationKhz = PeakDeviationKhz;
            rig.Stations[0].Send(SimRig.Datagram(1, 30), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1), format: format).Should().Be(SendResult.Accepted);
            rig.Run(30);

            rig.Nodes[0].Transmitted.Should().ContainSingle(t => t.Event.Format == format, "the burst went at the format the host named");
            OccupiedBandwidth.DriveLimit(format, rig.Stations[0].OwnTransmitLimits, cap, PeakDeviationKhz).Should().Be(driveDb);
            rig.Nodes[0].PeakOccupiedBandwidthKhz.Should().BeInRange(1.0, cap, "format {0} under {1} kHz", format, cap);
            rig.Nodes[0].PeakOccupiedWindowKhz.Should().BeInRange(1.0, cap, "format {0}'s every window under {1} kHz", format, cap);
        }
    }

    // The cap is checked against the assumed deviation when it is set. A calibrated one above it can leave no top at all, and the station then still sends the
    // most robust format: first contacts, reports, queries, identifications and whatever it is told to send faster.
    [Fact]
    public void A_capped_station_whose_deviation_leaves_no_top_sends_everything_below_drive_0()
    {
        const double Cap = 9.0;
        const double Deviation = 8.5;
        var rig = new SimRig(2, occupiedBandwidthKhz: Cap);
        var lines = new List<string>();
        for (int i = 0; i < 2; i++)
        {
            rig.Nodes[i].CapMeterPeakDeviationKhz = Deviation;
            rig.Stations[i].TellOwnDeviationForTest(2, Deviation);
            rig.Stations[i].TraceLevel = TraceLevel.Detail;
            rig.Stations[i].Trace += e => lines.Add(e.Text);
        }

        Enumerable.Range(0, StandardFormats.Tops).Should().OnlyContain(top => !rig.Stations[0].OwnTransmitLimits.TopUsable(top));
        rig.Stations[0].Adaptation.HeardReport(2, 31, failed: false, now: 0);
        for (int k = 0; k < 4; k++)
        {
            rig.RunTo(6 + (k * 20));
            rig.Send(1, 2, k, reportWanted: true);
            rig.RunTo(16 + (k * 20));
            rig.Send(2, 1, 50 + k, reportWanted: true);
        }

        rig.RunTo(120);
        foreach (SimNode node in rig.Nodes)
        {
            node.ModemSent.Select(m => m.Kind).Should().Contain(ModemSentKind.Identification);
            node.ModemSent.Select(m => m.Format).Should().OnlyContain(f => f == StandardFormats.MostRobust, "no other format fits");
            node.Transmitted.Should().NotBeEmpty();
            node.PeakOccupiedBandwidthKhz.Should().BeInRange(1.0, Cap);
            node.PeakOccupiedWindowKhz.Should().BeInRange(1.0, Cap);
        }

        rig.Nodes.Should().Contain(n => n.ModemSent.Any(m => m.Kind == ModemSentKind.Report), "a lone report is among them");
        lines.Where(l => l.StartsWith("Drive ", StringComparison.Ordinal)).Should().NotBeEmpty().And.OnlyContain(l => l.Contains("clamped to -", StringComparison.Ordinal));
    }

    [Fact]
    public void A_capped_stations_sounding_opens_inside_the_cap()
    {
        const double Cap = 11.0;
        var renderer = new BurstRenderer(0) { MaxDriveDb = OccupiedBandwidth.LimitsFor(Cap, PeakDeviationKhz).DriveFor(StandardFormats.FirstContact) };
        var audio = new float[renderer.SoundingSamples(Sounding.FirstSoundingSteps)];
        renderer.RenderSounding(BurstHeader.SoundingBurst(1, 2, Sounding.FirstSoundingSteps), audio);
        renderer.LastDriveDb.Should().Be(2.0, "the first contact's own 6 dB held to what the cap leaves");

        // The station's own, over the air.
        var rig = new SimRig(2, occupiedBandwidthKhz: Cap);
        Station b = rig.Stations[1];
        b.SoundingsSuspended = false;
        rig.Nodes[1].CapMeterPeakDeviationKhz = PeakDeviationKhz;
        rig.Send(1, 2, 1, reportWanted: true);
        rig.Run(120);
        rig.Nodes[1].ModemSent.Select(m => m.Kind).Should().Contain(ModemSentKind.Sounding);
        rig.Nodes[1].PeakOccupiedWindowKhz.Should().BeInRange(1.0, Cap, "every window of what it sent, the sounding's opening included");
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
        heard.TransmitLimits.MaxDrive(Top(0)).Should().Be(TransmitLimits.NotUsed);
        heard.TransmitLimits.MaxDrive(Top(5)).Should().Be(2);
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
        StandardFormats.Describe(choice.Format).FirstListBand.Should().Be(4, "the 3 kHz band is the widest an 11 kHz cap uses");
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
        StandardFormats.Describe(before).FirstListBand.Should().Be(0, "a 30 dB path carries the widest band's fastest rungs");

        TransmitLimits limits = OccupiedBandwidth.LimitsFor(11.0, PeakDeviationKhz);
        station.HeardTransmitLimits(2, limits, 25);
        int after = station.ReportFor(2)!.Value;
        limits.TopUsable(StandardFormats.Describe(after).Top).Should().BeTrue("the 8 and 6.5 kHz bands are not used under 11 kHz");
        StandardFormats.Describe(after).FirstListBand.Should().BeGreaterThanOrEqualTo(4, "the 8, 6.5, 5 and 4 kHz bands are not used under 11 kHz");
        int top = StandardFormats.Describe(after).Top;
        limits.EffectiveDrive(after).Should().BeLessThanOrEqualTo(limits.MaxDrive(top), "the sender will render it at no more than the band's limit");
    }
}
