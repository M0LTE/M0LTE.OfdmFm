using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The receive window's slack (M0LTE.OfdmFm#152): a burst is read from a little before where it was found, and stays where it was found for everything timed from it.
/// </summary>
public class ReceiveWindowTests
{
    [Fact]
    public void A_burst_is_read_from_the_slack_before_its_found_start()
    {
        ReceiveWindow.ReadFrom(4224).Should().Be(4224 - ReceiveWindow.Slack);
        ReceiveWindow.ReadFrom(4224L).Should().Be(4224L - ReceiveWindow.Slack);
    }

    [Fact]
    public void A_burst_found_nearer_the_first_sample_than_the_slack_is_read_from_the_first_sample()
    {
        ReceiveWindow.ReadFrom(ReceiveWindow.Slack - 1).Should().Be(0);
        ReceiveWindow.ReadFrom(0).Should().Be(0);
        ReceiveWindow.ReadFrom((long)ReceiveWindow.Slack - 1).Should().Be(0);
    }

    [Fact]
    public void A_start_that_names_no_sample_is_left_alone()
    {
        // The receivers refuse a negative start; the window must not turn one into a start they would accept.
        ReceiveWindow.ReadFrom(-1).Should().Be(-1);
        ReceiveWindow.ReadFrom(-1L).Should().Be(-1L);
    }

    [Fact]
    public void The_slack_stays_inside_the_cyclic_prefix_with_room_for_the_paths_ringing()
    {
        // An early start is free only inside the prefix, less what the path's own ringing takes of it. Half the prefix is left for that.
        ReceiveWindow.Slack.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(BurstRenderer.CyclicPrefix / 2);
        ReceiveWindow.Slack.Should().BeLessThanOrEqualTo(Station.PrePadSamples, "a burst's capture begins that far before its start");
    }

    [Theory]
    [InlineData(31, true)]
    [InlineData(26, true)]
    [InlineData(152, true)]
    [InlineData(216, true)]
    [InlineData(20, false)]
    [InlineData(144, false)]
    [InlineData(192, false)]
    public void The_window_is_chosen_only_where_the_opening_can_tell(int format, bool chosen)
    {
        // A format sent 6 dB over full drive has the sender's peak limit in its opening, which reads no higher than 24 to 29 dB whatever the signal: it keeps the slack.
        StandardFormats.Describe(format).DriveDb.Should().Be(chosen ? (format is 31 or 26 ? 0.0 : 3.0) : 6.0);
        ReceiveWindow.Chosen(format).Should().Be(chosen);
    }

    [Fact]
    public void A_format_that_is_no_format_keeps_the_slack()
    {
        ReceiveWindow.Chosen(-1).Should().BeFalse();
        ReceiveWindow.Chosen(StandardFormats.Count).Should().BeFalse();
    }

    [Fact]
    public void Every_candidate_is_within_the_copy_made_before_a_burst()
    {
        foreach (int candidate in ReceiveWindow.Candidates)
        {
            candidate.Should().BeInRange(0, ReceiveWindow.Furthest);
        }

        ReceiveWindow.Candidates.ToArray().Should().Contain(ReceiveWindow.Slack, "the slack is the start when no other candidate measures better");
        ReceiveWindow.Furthest.Should().BeLessThanOrEqualTo(BurstRenderer.CyclicPrefix / 2);
        ReceiveWindow.Furthest.Should().BeLessThanOrEqualTo(Station.PrePadSamples);
    }

    /// <summary>The median, in dB, of a decoded burst's measured quality between two frequencies.</summary>
    private static double MedianDb(double[] quality, double fromHz, double toHz)
    {
        var v = new List<double>();
        for (int i = 0; i < quality.Length; i++)
        {
            double hz = (BurstRenderer.FirstBin + i) * 48000.0 / BurstRenderer.FftSize;
            if (hz >= fromHz && hz <= toHz && !double.IsNaN(quality[i]))
            {
                v.Add(10 * Math.Log10(Math.Max(quality[i], 1e-30)));
            }
        }

        v.Sort();
        return v[v.Count / 2];
    }

    /// <summary>Station 1 sends one datagram to station 2 at a format, through a high-pass at station 2's receiver: the quality station 2 measured on it, and the burst as station 2 timed it.</summary>
    private static (Station.AdaptationCall Call, long Found, long Start, long End, BurstHeader Header, int Early) OneBurst(int format, double? highPassHz, int seed)
    {
        using var rig = new SimRig(2, seed: seed);
        rig.Nodes[1].ReceiveHighPassHz = highPassHz;
        rig.Run(2);
        Station.AdaptationCall? call = null;
        long found = -1;
        long start = -1;
        long end = -1;
        BurstHeader header = default;
        FormatOpening opening = StandardFormats.Describe(format).Opening;
        var candidates = new List<long>();
        var windows = new Dictionary<long, int>();
        rig.Stations[1].WindowChosen = (index, early) => windows[index] = early;
        rig.Stations[1].CandidateFound = (index, o, _) =>
        {
            if (o == opening)
            {
                candidates.Add(index);
            }
        };
        rig.Stations[1].BurstApplied = (s, e, h, _) =>
        {
            if (h.Kind == BurstKind.Data && h.Sender == rig.Stations[0].StationNumber && start < 0)
            {
                start = s;
                end = e;
                header = h;
            }
        };
        rig.Stations[1].AdaptationCalled = c =>
        {
            if (!c.IsReport && c.Decoded && c.Format == format)
            {
                call ??= c;
            }
        };
        rig.Stations[0].Send(SimRig.Datagram(1, 40), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1), format: format).Should().Be(SendResult.Accepted);
        rig.Run(20);
        call.Should().NotBeNull("the burst decodes");
        foreach (long c in candidates)
        {
            if (c == start)
            {
                found = c;
            }
        }

        return (call!.Value, found, start, end, header, windows[start]);
    }

    [Theory]
    [InlineData(4 * StandardFormats.Rungs)]
    [InlineData(6 * StandardFormats.Rungs)]
    public void A_high_pass_at_the_receiver_no_longer_caps_a_strong_bursts_quality(int format)
    {
        // A 400 Hz fourth-order high-pass delays the tones next to it, which pulls the found start 9 samples late on the opening that reaches 3 kHz and 14 late on the one that reaches
        // 1.5 kHz. Read from the found start, the passband was capped near 28 dB on both however strong the burst (ReceiveWindowBench, single bursts, seeds 1 to 8); read from the window's
        // start it measures 38 and 39.6 dB here. The sims' own link is about 60 dB at 1 kHz; what is left is the filter's own ringing.
        for (int seed = 1; seed <= 8; seed++)
        {
            (Station.AdaptationCall call, _, _, _, _, int early) = OneBurst(format, 400, seed);
            early.Should().Be(ReceiveWindow.Slack, $"seed {seed}: a format at 6 dB over full drive keeps the slack");
            double passband = MedianDb(call.Quality, 600, 1400);
            Hostile.Say($"window: format {format} seed {seed} high-pass 400 Hz passband {Hostile.F(passband)} dB");
            passband.Should().BeGreaterThan(PassbandFloorDb, $"seed {seed}");
        }
    }

    // Measured 23 December 2026 on seeds 1 to 8: 37.9 to 38.0 dB (format 128) and 39.6 dB (format 192). The floor sits between that and the 28 dB of a read from the found start.
    private const double PassbandFloorDb = 34.0;

    [Fact]
    public void A_fast_full_band_burst_through_a_high_pass_is_read_from_nearer_its_found_start()
    {
        // On the full-band opening a high-pass does not pull the found start late, and its ringing makes an early start cost: 20 early, the passband of a strong burst measures about
        // 2 dB lower than from the found start. The top format is sent at full drive, so its opening reads true and the station chooses.
        for (int seed = 1; seed <= 8; seed++)
        {
            (Station.AdaptationCall call, _, _, _, _, int early) = OneBurst(31, 400, seed);
            double passband = MedianDb(call.Quality, 600, 1400);
            Hostile.Say($"window: format 31 seed {seed} high-pass 400 Hz read {early} early, passband {Hostile.F(passband)} dB");
            early.Should().BeLessThan(ReceiveWindow.Slack, $"seed {seed}");
        }
    }

    [Fact]
    public void A_fast_burst_on_a_flat_path_decodes_wherever_its_window_falls()
    {
        // On a flat path every candidate reads alike, so which is chosen is down to the noise, and none costs anything.
        for (int seed = 1; seed <= 8; seed++)
        {
            (Station.AdaptationCall call, _, _, _, _, int early) = OneBurst(31, null, seed);
            ReceiveWindow.Candidates.ToArray().Should().Contain(early);
            MedianDb(call.Quality, 600, 1400).Should().BeGreaterThan(45, $"seed {seed}: the sims' own link is about 60 dB at 1 kHz");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(400.0)]
    public void A_burst_is_still_timed_from_where_it_was_found(double? highPassHz)
    {
        // The slack moves the reading only. The burst's start, as the station records it for the burst's extent, the key-up lead, the reply turn and a sounding's steps, is the
        // detector's own index, and its end is the burst's length after that.
        int format = 4 * StandardFormats.Rungs;
        (_, long found, long start, long end, BurstHeader header, _) = OneBurst(format, highPassHz, seed: 3);
        start.Should().BeGreaterThan(0);
        found.Should().Be(start, "the burst starts at the index the detector gave, not at the sample it was read from");
        (end - start).Should().Be(PayloadReceiver.SamplesNeeded(header));
    }
}
