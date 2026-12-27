using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Before and after packet-net/pdn-soundmodem#966 on the open receiver: burst detection alone against detection with the carrier heard in the receiver's own audio. Every figure is printed for every seed; the
/// tests assert only what holds on all eight. The scenarios are the two-station collision constructed for the brief, the three-station scenario and the soak, all with the bench's hiss and its quieting.
/// </summary>
internal static class CarrierSenseComparison
{
    /// <summary>The bench's open receivers: about -21 dBFS rms hiss, quieting to a low residual while a carrier is present.</summary>
    public static readonly OpenReceiverModel Open = new(0.092, 0.003, 9000);

    /// <summary>A handheld's speaker audio (M0LTE.OfdmFm#205): about -23 dBFS of hiss, nothing above 5 kHz but the sound card's noise.</summary>
    public static readonly OpenReceiverModel Handheld = new(0.075, 0.0006, 3500, Handheld: true);

    private const long Second = 48000;

    /// <summary>
    /// The time from each transmission's first sample to the first moment another station read the channel busy for it, for the receivers that were clear when it began. The median and the longest, how many
    /// transmissions were not noticed before they ended, and how many were counted.
    /// </summary>
    public static (double Median, double Longest, int Missed, int Count) Notice(SimChannel channel)
    {
        var times = new List<double>();
        int missed = 0;
        foreach (SimNode rx in channel.Nodes)
        {
            foreach (SimNode tx in channel.Nodes)
            {
                if (tx == rx)
                {
                    continue;
                }

                foreach (SimTransmission t in tx.Transmissions)
                {
                    bool busy = false;
                    foreach ((long at, bool b) in rx.BusyChanges)
                    {
                        if (at >= t.Start)
                        {
                            break;
                        }

                        busy = b;
                    }

                    if (busy)
                    {
                        continue;
                    }

                    (long At, bool Busy) first = rx.BusyChanges.FirstOrDefault(c => c.At >= t.Start);
                    if (first.Busy && first.At <= t.Start + t.Length)
                    {
                        times.Add((first.At - t.Start) / (double)Second);
                    }
                    else
                    {
                        missed++;
                    }
                }
            }
        }

        times.Sort();
        double median = times.Count == 0 ? -1 : times[times.Count / 2];
        double longest = times.Count == 0 ? -1 : times[^1];
        return (median, longest, missed, times.Count);
    }

    public static string Figures(double seconds) => seconds < 0 ? "never" : (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms";

    /// <summary>Two stations on open receivers: A expedited at 6 s, B expedited 0.2 s later, both with a datagram, so without the sense B keys inside the time detection takes.</summary>
    public static (int Delivered, int Overlaps, double Median, double Longest, int Missed, int Count) TwoStation(int seed, bool carrierSense, OpenReceiverModel? open = null)
    {
        var rig = new SimRig(2, 4800, seed, connect: false);
        foreach (SimNode n in rig.Nodes)
        {
            n.OpenReceiver = open ?? Open;
            n.Station.CarrierSenseEnabled = carrierSense;
        }

        HostileScenarios.Pair(rig, 1, 2, 1.0);
        rig.RunTo(6);
        rig.Send(1, 2, 100, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.RunTo(6.2);
        rig.Send(2, 1, 200, priority: SendPriority.Expedited).Should().Be(SendResult.Accepted);
        rig.RunTo(45);

        int overlaps = rig.Nodes[0].Transmissions.Any(x => rig.Nodes[1].Transmissions.Any(y => x.Start < y.Start + y.Length && y.Start < x.Start + x.Length)) ? 1 : 0;
        int delivered = rig.Nodes.Sum(n => n.Received.Count);
        (double median, double longest, int missed, int count) = Notice(rig.Channel);
        return (delivered, overlaps, median, longest, missed, count);
    }

    public static void Report(string label, int seed, (int Delivered, int Overlaps, double Median, double Longest, int Missed, int Count) r) =>
        Hostile.Say($"{label}, seed {seed}: delivered {r.Delivered}/2, overlapping transmissions {r.Overlaps}, notice median {Figures(r.Median)} longest {Figures(r.Longest)} ({r.Count} counted, {r.Missed} not noticed before the burst ended)");

    public static void ReportThree(string label, int seed, HostileScenarios.ThreeAll r)
    {
        (double median, double longest, int missed, int count) = Notice(r.Channel);
        Hostile.Say($"{label}, seed {seed}: delivered {r.Delivered}/{r.Items} (first try {r.DeliveredFirstTry}), collided bursts {r.CollidedBursts} of {r.Bursts}, notice median {Figures(median)} longest {Figures(longest)} ({count} counted, {missed} not noticed before the burst ended)");
    }

    public static void ReportSoak(string label, int seed, HostileScenarios.Soak r)
    {
        (double median, double longest, int missed, int count) = Notice(r.Channel);
        Hostile.Say($"{label}, seed {seed}: delivered {r.Delivered}, lost {r.Lost} of which overlapped {r.LostOverlapped}, bursts {r.Bursts}, collided {r.CollidedBursts}, notice median {Figures(median)} longest {Figures(longest)} ({count} counted, {missed} not noticed before the burst ended)");
    }
}

public class CarrierSenseComparisonTests
{
    /// <summary>The seeds to run. A measurement seam: SM_CS_SEEDS="1,2" lets the eight-seed comparison be split across processes; unset, all eight.</summary>
    private static readonly int[] Seeds = Environment.GetEnvironmentVariable("SM_CS_SEEDS") is { Length: > 0 } list
        ? [.. list.Split(',').Select(int.Parse)]
        : [1, 2, 3, 4, 5, 6, 7, 8];

    private static void Gate() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: eight seeds of the two-station, three-station and soak scenarios on the bench's open receivers");

    [Fact]
    public void Two_stations_twenty_ms_apart_on_an_open_receiver()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = CarrierSenseComparison.TwoStation(seed, carrierSense: false);
            CarrierSenseComparison.Report("two stations, detection alone", seed, before);
            before.Overlaps.Should().Be(1, $"seed {seed}: without the carrier sense the second station keys inside the detection time and the two overlap");
            before.Delivered.Should().BeLessThan(2, $"seed {seed}: the overlap costs a datagram");

            var after = CarrierSenseComparison.TwoStation(seed, carrierSense: true);
            CarrierSenseComparison.Report("two stations, carrier sense", seed, after);
            after.Overlaps.Should().Be(0, $"seed {seed}: the second station hears the carrier and waits");
            after.Delivered.Should().Be(2, $"seed {seed}: both datagrams arrive");
            after.Median.Should().BeLessThan(0.05, $"seed {seed}: the carrier is read within the quieting's few milliseconds");
        }
    }

    [Fact]
    public void Three_stations_that_hear_each_other_on_open_receivers()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = HostileScenarios.ThreeHearAll(HostileScenarios.Default, indication: false, seed, seconds: 120, open: CarrierSenseComparison.Open, carrierSense: false);
            CarrierSenseComparison.ReportThree("three stations, detection alone", seed, before);
            var after = HostileScenarios.ThreeHearAll(HostileScenarios.Default, indication: false, seed, seconds: 120, open: CarrierSenseComparison.Open, carrierSense: true);
            CarrierSenseComparison.ReportThree("three stations, carrier sense", seed, after);

            after.Bursts.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void The_soak_on_open_receivers()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = HostileScenarios.Soaking(HostileScenarios.Default, seed, seconds: 240, drain: 90, meanGapSeconds: 9, indication: false, open: CarrierSenseComparison.Open, carrierSense: false);
            CarrierSenseComparison.ReportSoak("soak, detection alone", seed, before);
            var after = HostileScenarios.Soaking(HostileScenarios.Default, seed, seconds: 240, drain: 90, meanGapSeconds: 9, indication: false, open: CarrierSenseComparison.Open, carrierSense: true);
            CarrierSenseComparison.ReportSoak("soak, carrier sense", seed, after);

            after.Duplicates.Should().Be(0, $"seed {seed}: no datagram twice");
            after.Reordered.Should().Be(0, $"seed {seed}: no ordinary datagram out of order");
            after.ClocksBackwards.Should().Be(0, $"seed {seed}: no log clock going backwards");
            after.StillQueued.Should().Be(0, $"seed {seed}: no queue left after the drain");
            after.WrongHints.Should().Be(0, $"seed {seed}: no wrong hint");
        }
    }

    [Fact]
    public void Two_stations_twenty_ms_apart_on_handhelds()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = CarrierSenseComparison.TwoStation(seed, carrierSense: false, CarrierSenseComparison.Handheld);
            CarrierSenseComparison.Report("two handhelds, detection alone", seed, before);
            var after = CarrierSenseComparison.TwoStation(seed, carrierSense: true, CarrierSenseComparison.Handheld);
            CarrierSenseComparison.Report("two handhelds, carrier sense", seed, after);
            after.Overlaps.Should().Be(0, $"seed {seed}: the second station hears the carrier and waits");
            after.Delivered.Should().Be(2, $"seed {seed}: both datagrams arrive");
            after.Median.Should().BeLessThan(0.05, $"seed {seed}: the carrier is read within a few tens of milliseconds");
        }
    }

    [Fact]
    public void Three_handhelds_that_hear_each_other()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = HostileScenarios.ThreeHearAll(HostileScenarios.Default, indication: false, seed, seconds: 120, open: CarrierSenseComparison.Handheld, carrierSense: false);
            CarrierSenseComparison.ReportThree("three handhelds, detection alone", seed, before);
            var after = HostileScenarios.ThreeHearAll(HostileScenarios.Default, indication: false, seed, seconds: 120, open: CarrierSenseComparison.Handheld, carrierSense: true);
            CarrierSenseComparison.ReportThree("three handhelds, carrier sense", seed, after);
            after.Bursts.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void The_soak_on_handhelds()
    {
        Gate();
        foreach (int seed in Seeds)
        {
            var before = HostileScenarios.Soaking(HostileScenarios.Default, seed, seconds: 240, drain: 90, meanGapSeconds: 9, indication: false, open: CarrierSenseComparison.Handheld, carrierSense: false);
            CarrierSenseComparison.ReportSoak("handheld soak, detection alone", seed, before);
            var after = HostileScenarios.Soaking(HostileScenarios.Default, seed, seconds: 240, drain: 90, meanGapSeconds: 9, indication: false, open: CarrierSenseComparison.Handheld, carrierSense: true);
            CarrierSenseComparison.ReportSoak("handheld soak, carrier sense", seed, after);
            after.Duplicates.Should().Be(0, $"seed {seed}: no datagram twice");
            after.Reordered.Should().Be(0, $"seed {seed}: no ordinary datagram out of order");
            after.StillQueued.Should().Be(0, $"seed {seed}: no queue left after the drain");
        }
    }
}
