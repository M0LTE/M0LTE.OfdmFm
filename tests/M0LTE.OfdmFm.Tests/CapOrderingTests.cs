using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied-bandwidth cap through every order of events (M0LTE.OfdmFm#176): the cap or the deviation set, tightened, loosened, aged and cleared, before a burst
/// is built, while it waits, and while the audio layer holds it. A burst goes on the air held to the tightest of what holds when it starts.
/// </summary>
public class CapOrderingTests
{
    private const int Second = 48000;

    /// <summary>What happens to a burst between its building and its going on the air.</summary>
    public enum Change
    {
        CapSet, CapLowered, CapRaised, CapRemoved,
        FirstFigure, FigureRises, FigureFalls, LowFigureAges, HighFigureAges, AgesThenALowerOneThanAssumed,
    }

    public static TheoryData<string, bool, Change, bool> Cases()
    {
        var data = new TheoryData<string, bool, Change, bool>();
        foreach (string what in new[] { "datagrams", "identification" })
        {
            foreach (bool withAudioLayer in new[] { false, true })
            {
                foreach (Change change in Enum.GetValues<Change>())
                {
                    data.Add(what, withAudioLayer, change, change is Change.CapSet or Change.CapLowered or Change.FirstFigure or Change.FigureRises or Change.LowFigureAges or Change.AgesThenALowerOneThanAssumed);
                }
            }
        }

        return data;
    }

    [Fact]
    public void A_handler_may_not_send_from_an_event_that_setting_the_cap_raises()
    {
        // A burst at a named format is with the audio layer when the cap is lowered under that format: it is taken back, and building again drops its datagram, all inside the setter.
        var rig = new SimRig(2, block: 480, occupiedBandwidthKhz: 11);
        Station station = rig.Stations[0];
        rig.Nodes[0].StartLatencySamples = Second / 4;
        bool setting = false;
        var dropped = new List<HostTag>();
        var refusals = new List<Exception?>();
        station.Dropped += e =>
        {
            if (setting)
            {
                dropped.Add(e.Tag);
                refusals.Add(Record.Exception(() => rig.Send(1, 2, 3)));
            }
        };
        bool requested = false;
        station.TransmitRequest += _ => requested = true;
        rig.RunTo(6);
        station.Send(SimRig.Datagram(1, 30), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1), format: StandardFormats.Number(0, 7, 0)).Should().Be(SendResult.Accepted);
        for (int k = 0; k < 2000 && !requested; k++)
        {
            rig.Run(0.01);
        }

        requested.Should().BeTrue();
        rig.Nodes[0].Transmissions.Should().BeEmpty("the burst is built and not on the air");
        setting = true;
        station.OccupiedBandwidthKhz = 9;
        setting = false;
        dropped.Should().Equal([new HostTag(1)], "the drop is raised inside the setter");
        refusals.Should().ContainSingle().Which.Should().BeOfType<InvalidOperationException>("a handler may not call the station");
        rig.Send(1, 2, 2).Should().Be(SendResult.Accepted, "the station takes calls again once the setter has returned");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_built_burst_is_built_again_when_and_only_when_it_may_be_too_wide(string what, bool withAudioLayer, Change change, bool rebuilt)
    {
        // The cap and the deviation figure before (none: the assumed 5.85 kHz), chosen so that the first-contact format's drive really differs either side of each change.
        (double? Cap, double? Figure) start = change switch
        {
            Change.CapSet => (null, null),
            Change.CapLowered or Change.CapRemoved => (16.0, null),
            Change.CapRaised => (11.0, null),
            Change.FirstFigure => (9.0, null),
            Change.FigureRises or Change.LowFigureAges or Change.AgesThenALowerOneThanAssumed => (11.0, 3.0),
            _ => (9.0, 7.0),
        };
        var rig = new SimRig(2, block: 480);
        SimNode node = rig.Nodes[0];
        Station station = rig.Stations[0];
        var lines = new List<string>();
        station.TraceLevel = TraceLevel.Detail;
        station.Trace += e => lines.Add(e.Text);
        station.IdentificationSuspended = what != "identification";
        station.OccupiedBandwidthKhz = start.Cap;
        if (start.Figure is double khz)
        {
            station.TellOwnDeviationForTest(63, khz);
        }

        bool Built() => lines.Any(l => l.StartsWith($"Clear to send {what}", StringComparison.Ordinal));
        bool refused = false;
        if (withAudioLayer)
        {
            node.StartLatencySamples = Second / 4;
        }
        else
        {
            node.RefuseRequest = _ => !refused && (refused = Built());
        }

        rig.RunTo(6);
        rig.Send(1, 2, 1, reportWanted: true).Should().Be(SendResult.Accepted);
        for (int k = 0; k < 2000 && !(withAudioLayer ? Built() : refused); k++)
        {
            rig.Run(0.01);
        }

        node.Transmissions.Should().BeEmpty("the burst is built and not on the air");
        int before = lines.Count;
        switch (change)
        {
            case Change.CapSet: station.OccupiedBandwidthKhz = 9.0; break;
            case Change.CapLowered: station.OccupiedBandwidthKhz = 11.0; break;
            case Change.CapRaised: station.OccupiedBandwidthKhz = 16.0; break;
            case Change.CapRemoved: station.OccupiedBandwidthKhz = null; break;
            case Change.FirstFigure or Change.FigureRises: station.TellOwnDeviationForTest(63, 7.0); break;
            case Change.FigureFalls: station.TellOwnDeviationForTest(63, 3.0); break;
            default:
                station.CalibrationMaxAge = 1;
                rig.Run(0.02);
                station.OwnDeviationKhz.Should().BeNull("the figure aged");
                station.CalibrationMaxAge = 24L * 3600 * Second;
                if (change == Change.AgesThenALowerOneThanAssumed)
                {
                    station.TellOwnDeviationForTest(63, 5.5);
                }

                break;
        }

        node.CapMeterPeakDeviationKhz = station.CapDeviationKhz;
        rig.Run(4);
        bool again = lines.Skip(before).Any(l => l == $"Built {(what == "datagrams" ? "burst" : what)} discarded: the cap now allows it less, building it again");
        again.Should().Be(rebuilt);
        lines.Skip(before).Should().NotContain(l => l.Contains("station number changed", StringComparison.Ordinal), "the number did not change");
        node.Transmissions.Should().NotBeEmpty("it went");
        if (station.OccupiedBandwidthKhz is double now)
        {
            node.PeakOccupiedBandwidthKhz.Should().BeInRange(1.0, now);
            node.PeakOccupiedWindowKhz.Should().BeInRange(1.0, now);
        }
    }

    [Theory]
    [InlineData(9.0, 7.0)]
    [InlineData(11.0, 7.0)]
    [InlineData(11.0, 8.5)]
    [InlineData(11.0, 10.0)]
    [InlineData(11.0, 3.0)]
    public void A_calibration_grown_old_never_lowers_what_the_cap_assumes(double cap, double deviation)
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: cap);
        Station station = rig.Stations[0];
        var lines = new List<string>();
        station.Trace += e => lines.Add(e.Text);
        rig.Nodes[0].CapMeterPeakDeviationKhz = deviation;
        station.CalibrationMaxAge = 30 * Second;
        rig.RunTo(2);
        station.TellOwnDeviationForTest(63, deviation);
        rig.RunTo(6);
        rig.Send(1, 2, 1);
        rig.RunTo(28);
        rig.Nodes[0].PeakOccupiedWindowKhz.Should().BeInRange(1.0, cap, "fresh");
        station.CapDeviationKhz.Should().Be(deviation);

        rig.RunTo(40);
        station.OwnDeviationKhz.Should().BeNull("the figure is too old to trust, and is not announced");
        station.CapDeviationKhz.Should().Be(Math.Max(deviation, 5.85));
        rig.Send(1, 2, 2);
        rig.RunTo(60);
        rig.Nodes[0].Transmitted.Should().HaveCount(2);
        rig.Nodes[0].PeakOccupiedWindowKhz.Should().BeInRange(1.0, cap, "and old");
        lines.Should().Contain(l => l.Contains("is unverified: assuming", StringComparison.Ordinal) && l.Contains(deviation > 5.85 ? $"{deviation:0.##} kHz peak" : "5.85 kHz peak", StringComparison.Ordinal));

        // A newer figure is believed, up or down; one that goes away for another reason leaves the last.
        station.TellOwnDeviationForTest(63, 4.0);
        station.CapDeviationKhz.Should().Be(4.0);
    }

    [Fact]
    public void A_restarted_station_assumes_the_designs_figure_until_it_is_measured()
    {
        // The library keeps nothing on disk: the last figure goes with the station, and the trace says what is assumed instead.
        var station = new Station(new Random(1)) { OccupiedBandwidthKhz = 11.0 };
        station.TellOwnDeviationForTest(63, 8.5);
        station.CapDeviationKhz.Should().Be(8.5);
        new Station(new Random(1)) { OccupiedBandwidthKhz = 11.0 }.CapDeviationKhz.Should().Be(5.85);
    }

    [Fact]
    public void Forgetting_the_neighbour_that_measured_it_does_not_lower_what_the_cap_assumes()
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        rig.RunTo(2);
        rig.Stations[0].TellOwnDeviationForTest(2, 7.0);
        rig.Send(2, 1, 1);
        rig.RunTo(12 * 60);
        rig.Stations[0].CapDeviationKhz.Should().Be(7.0);
    }

    // The steps by the tone's own spectrum: for each cap the deviations at which one fewer is sent, and none.
    [Theory]
    [InlineData(8.5, 5.85, 5)]
    [InlineData(8.5, 7.0, 4)]
    [InlineData(8.5, 10.0, 3)]
    [InlineData(8.5, 12.0, 0)]
    [InlineData(9.0, 7.0, 5)]
    [InlineData(9.0, 8.5, 4)]
    [InlineData(11.0, 10.0, 5)]
    [InlineData(11.0, 12.0, 4)]
    public void A_whole_sounding_fits_the_cap_by_carrying_fewer_steps(double cap, double deviation, int steps)
    {
        var rig = new SimRig(2, occupiedBandwidthKhz: cap);
        Station station = rig.Stations[0];
        var lines = new List<string>();
        station.Trace += e => lines.Add(e.Text);
        rig.Nodes[0].CapMeterPeakDeviationKhz = deviation;
        rig.Stations[1].SetReceiveScale(1000);
        rig.Nodes[1].ReceiveUnitsPerKhz = 1000;
        rig.Nodes[0].TransmitPeakDeviationKhz = deviation;
        station.SoundingsSuspended = false;
        station.TellOwnDeviationForTest(63, deviation);
        rig.RunTo(4);
        rig.Send(2, 1, 1, reportWanted: true);
        rig.RunTo(90);
        station.SoundingsSent.Should().Be(steps == 0 ? 0 : 1);
        string said = $"No sounding to {station.StationName(2)}: it does not fit the {cap:0.##} kHz cap at {deviation:0.##} kHz deviation";
        lines.Count(l => l == said).Should().Be(steps == 0 ? 1 : 0, "said once, not every time it is looked at");
        if (steps == 0)
        {
            // Room for it now: it goes without waiting a day.
            station.OccupiedBandwidthKhz = 11.0;
            rig.RunTo(180);
            station.SoundingsSent.Should().Be(1);
            station.LastSoundingSteps.Should().BeLessThan(5);
            return;
        }

        station.LastSoundingSteps.Should().Be(steps);
        rig.Nodes[0].PeakOccupiedBandwidthKhz.Should().BeInRange(1.0, cap, "every burst, the whole sounding included");
        rig.Nodes[0].PeakOccupiedWindowKhz.Should().BeInRange(1.0, cap);
        rig.Stations[1].DeviationOf(station.StationNumber).Should().NotBeNull();
        rig.Stations[1].DeviationOf(station.StationNumber)!.Value.Should().BeApproximately(deviation, 0.02 * deviation, "a shorter sounding measures the same transmitter");

        // The tone and multitone alone fit too, by the meter the bursts are held to.
        var body = new double[Sounding.ToneSamples(steps)];
        Sounding.WriteTone(body, steps);
        PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000.0).Should().BeLessThanOrEqualTo(cap);
    }

    [Theory]
    [InlineData(-5.0)]
    [InlineData(-2.0)]
    [InlineData(6.0)]
    public void The_drive_limit_is_a_ceiling_whatever_offset_is_asked_for(double limit)
    {
        static float[] Render(double limit, double offset)
        {
            var renderer = new BurstRenderer(0) { MaxDriveDb = limit, DriveOffsetDb = offset };
            BurstHeader header = BurstHeader.Data(1, 2, StandardFormats.FirstContact, 24, 0);
            var audio = new float[renderer.SamplesFor(header.Format, 24)];
            renderer.RenderData(header, new byte[8], audio);
            return audio;
        }

        Render(limit, 3.0).Should().Equal(Render(limit, 0.0));
    }
}

/// <summary>A capped pair whose transmitters are off the assumed deviation, calibrated over the air by soundings and by figures that age, seeds 1 to 8. Gated with the rest of the cap's proof.</summary>
public class CapProofCalibratedTests
{
    [Theory]
    [InlineData(9.0, 7.0)]
    [InlineData(11.0, 3.0)]
    [InlineData(11.0, 7.0)]
    [InlineData(11.0, 8.5)]
    [InlineData(16.0, 7.0)]
    public void A_station_calibrated_by_soundings_stays_inside_its_cap(double cap, double deviation)
    {
        CapProof.Gate();
        for (int seed = 1; seed <= 8; seed++)
        {
            var rig = new SimRig(2, seed: seed, occupiedBandwidthKhz: cap);
            for (int i = 0; i < 2; i++)
            {
                rig.Nodes[i].TransmitPeakDeviationKhz = deviation;
                rig.Nodes[i].ReceiveUnitsPerKhz = 1000;
                rig.Stations[i].SetReceiveScale(1000);
                rig.Stations[i].SoundingsSuspended = false;
                rig.Stations[i].IdentificationSuspended = false;
                rig.Stations[i].SoundingInterval = 200 * 48000;
                rig.Stations[i].CalibrationMaxAge = 150 * 48000;
            }

            int tag = 0;
            void Traffic(double until)
            {
                while (rig.Channel.Clock < until * 48000)
                {
                    rig.Send(1 + (tag % 2), 2 - (tag % 2), tag, reportWanted: tag % 3 == 0);
                    tag++;
                    rig.Run(19 + (tag % 4 == 0 ? 45 : 0));
                }
            }

            // Until both know their own deviation the cap is unverified and the assumed figure holds; from there on, fresh or old, nothing may be wider than the cap.
            for (int k = 0; k < 40 && rig.Stations.Any(s => s.CalibrationsReceived == 0); k++)
            {
                Traffic((rig.Channel.Clock / 48000.0) + 30);
            }

            rig.Stations.Should().OnlyContain(s => s.CalibrationsReceived > 0, $"seed {seed}: both were measured, though a figure may have grown old again since");
            foreach (SimNode node in rig.Nodes)
            {
                node.CapMeterPeakDeviationKhz = deviation;
            }

            int aged = 0;
            double end = (rig.Channel.Clock / 48000.0) + 1200;
            while (rig.Channel.Clock < end * 48000)
            {
                Traffic((rig.Channel.Clock / 48000.0) + 20);
                aged += rig.Stations.Count(s => s.OwnDeviationKhz is null);
            }

            aged.Should().BeGreaterThan(0, $"seed {seed}: some of it was sent on a figure grown old");
            foreach (SimNode node in rig.Nodes)
            {
                Hostile.Say($"CAPPROOF calibrated cap={cap} deviation={deviation} seed={seed} station={node.Index} soundings={node.Station.SoundingsSent} steps={node.Station.LastSoundingSteps} aged={aged} sent={node.Transmissions.Count} whole={node.PeakOccupiedBandwidthKhz:F2} window={node.PeakOccupiedWindowKhz:F2}");
                node.PeakOccupiedBandwidthKhz.Should().BeInRange(1.0, cap + 0.01, $"seed {seed}");
                node.PeakOccupiedWindowKhz.Should().BeInRange(1.0, cap + 0.01, $"seed {seed}");
            }
        }
    }
}

/// <summary>What a calibration loses by carrying fewer ladder steps: the figure, and the onset of limiting (M0LTE.OfdmFm#176).</summary>
public class SoundingStepsTests
{
    [Fact]
    public void Fewer_steps_measure_the_deviation_as_well_and_see_limiting_only_as_far_up_as_they_go()
    {
        foreach (double noise in new[] { 0.004, 0.05, 0.2 })
        {
            for (int steps = 1; steps <= Sounding.FirstSoundingSteps; steps++)
            {
                var errors = new List<double>();
                int refused = 0;
                foreach (double khz in new[] { 3.0, 7.0, 10.0 })
                {
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        SoundingMeasurement m = SoundingMeasurement.Measure(SoundingTests.Receive(khz, null, 1000.0, seed, noise, steps), BurstRenderer.DefaultLeadSamples, steps, 1000.0);
                        if (m.LinearityDb > 0.5)
                        {
                            refused++;
                            continue;
                        }

                        errors.Add(20 * Math.Log10(m.PeakDeviationKhz!.Value / khz));
                    }
                }

                string onsets = string.Join(" ", new[] { 0.3, 0.2, 0.1 }.Select(limiter =>
                {
                    SoundingMeasurement m = SoundingMeasurement.Measure(SoundingTests.Receive(7.0, limiter, 1000.0, 1, noise, steps), BurstRenderer.DefaultLeadSamples, steps, 1000.0);
                    return $"limiter {limiter}: onset {(m.OnsetDbfs is double o ? $"{o:F0}" : "none")} read {m.PeakDeviationKhz:F2} of {7.0 * limiter:F2} linearity {m.LinearityDb:F2};";
                }));
                double worst = errors.Count == 0 ? double.NaN : errors.Max(Math.Abs);
                Hostile.Say($"STEPS noise={noise} steps={steps} measured={errors.Count} refused={refused} worst error={worst:F2} dB | {onsets}");
                if (noise <= 0.05)
                {
                    refused.Should().Be(0, $"{steps} steps, noise {noise}");
                    worst.Should().BeLessThan(0.5, $"{steps} steps, noise {noise}: the design's half decibel");
                }
            }
        }
    }
}
