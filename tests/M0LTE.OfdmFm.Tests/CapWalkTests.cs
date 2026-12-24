using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied-bandwidth cap over a random walk of everything a station can send (M0LTE.OfdmFm#158, #164): any of the 2048 formats the cap allows at any length, with and without an
/// advised drive offset, reports on every opening, identifications, soundings, and the probe behind each of them. The drives come from the functions the station uses, and each
/// transmission is judged as the cap is defined: over the whole of it and over its opening, by the FM model at the transmitter's true deviation.
/// </summary>
public class CapWalkTests
{
    internal static readonly double[] Caps = [8.5, 9, 10, 11, 12.5, 14, 16, 20, 25];
    internal static readonly double[] DeviationsKhz = [2, 3, 4.5, 5.85, 7, 7.7, 8.5, 9.5, 10, 11.4, OccupiedBandwidth.HighestDeviationKhz];

    [Theory]
    [InlineData(8.5, 12.75)]
    [InlineData(11, 5.85)]
    [InlineData(11, 7.7)]
    [InlineData(12.5, 10)]
    [InlineData(14, 8.5)]
    [InlineData(16, 7.7)]
    [InlineData(16, 10)]
    [InlineData(16, 12.75)]
    [InlineData(25, 12.75)]
    public void Nothing_in_a_short_walk_is_wider_than_the_cap(double cap, double deviation) => Judge(CapWalk.Run(cap, deviation, 1, 40), cap, deviation);

    // M0LTE.OfdmFm#164: the drives the first table allowed under a 16 kHz cap at these deviations, which put the bursts over it, and what the table allows now.
    [Theory]
    [InlineData(7.5, 7, 6)]
    [InlineData(8.0, 7, 5)]
    [InlineData(8.0, 11, 5)]
    [InlineData(8.0, 13, 9)]
    [InlineData(8.0, 15, 9)]
    [InlineData(10.0, 7, 3)]
    [InlineData(10.0, 13, 6)]
    public void The_bursts_that_were_over_a_16_kHz_cap_are_inside_it(double deviation, int top, int driveBefore)
    {
        int format = StandardFormats.Number(0, top, 31);
        double Khz(double drive) => CapWalk.Width(CapDeviationLabTests.Burst(format, drive, 64, 1, 0), deviation, CapWalk.OpeningSamples(format));
        Khz(driveBefore).Should().BeGreaterThan(16.0);
        double now = OccupiedBandwidth.LimitsFor(16.0, deviation).MaxDrive(top);
        now.Should().BeLessThan(driveBefore);
        Khz(now).Should().BeLessThanOrEqualTo(16.0 - OccupiedBandwidth.GuardKhz, "the bench guard is still in hand at {0} dB", now);
    }

    internal static void Judge(CapWalk.Result result, double cap, double deviation)
    {
        Hostile.Say(FormattableString.Invariant($"CAPWALK cap={cap} deviation={deviation} sent={result.Sent} widest={result.Widest:F2} by={result.By} over={result.OverGuard} kinds={string.Join(' ', result.Kinds.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}:{k.Value:F2}"))}"));
        result.Widest.Should().BeInRange(1.0, cap, "{0} at {1} kHz deviation", result.By, deviation);
    }
}

/// <summary>The gated walk: every cap at every deviation, seeds 1 to 8 (<c>SM_MASK_GATE=1</c>; <c>SM_CAP_WALK</c> names one cap, to run the caps apart).</summary>
public class CapWalkProofTests
{
    public static TheoryData<double> Caps() => [.. CapWalkTests.Caps];

    [Theory]
    [MemberData(nameof(Caps))]
    public void Nothing_in_a_long_walk_is_wider_than_the_cap(double cap)
    {
        CapProof.Gate();
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_WALK") is { } only && only != cap.ToString(System.Globalization.CultureInfo.InvariantCulture), "SM_CAP_WALK names another cap");
        foreach (double deviation in CapWalkTests.DeviationsKhz)
        {
            var results = new CapWalk.Result[8];
            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => results[s] = CapWalk.Run(cap, deviation, s + 1, 150));
            foreach (CapWalk.Result result in results)
            {
                CapWalkTests.Judge(result, cap, deviation);
            }
        }
    }

    /// <summary>The same by two real stations told their deviation, sending datagrams at formats a host names from those the cap allows, with their own reports, identifications, soundings and calibrations between.</summary>
    [Theory]
    [MemberData(nameof(Caps))]
    public void Two_stations_on_a_walk_of_named_formats_stay_inside_the_cap(double cap)
    {
        CapProof.Gate();
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_WALK") is { } only && only != cap.ToString(System.Globalization.CultureInfo.InvariantCulture), "SM_CAP_WALK names another cap");
        double[] deviations = [5.85, 7.7, 8.5, 10, OccupiedBandwidth.HighestDeviationKhz];
        Parallel.For(0, deviations.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            double deviation = deviations[i];
            for (int seed = 1; seed <= 8; seed++)
            {
                Walk(cap, deviation, seed);
            }
        });
    }

    private static void Walk(double cap, double deviation, int seed)
    {
        var random = new Random(seed);
        var rig = new SimRig(2, seed: seed, occupiedBandwidthKhz: cap);
        for (int i = 0; i < 2; i++)
        {
            rig.Nodes[i].CapMeterPeakDeviationKhz = deviation;
            rig.Stations[i].SoundingsSuspended = false;
            rig.Stations[i].IdentificationSuspended = false;
        }

        rig.RunTo(2);
        foreach (Station station in rig.Stations)
        {
            station.TellOwnDeviationForTest(63, deviation);
        }

        int[] allowed = [.. Enumerable.Range(0, StandardFormats.Count).Where(n => OccupiedBandwidth.DriveLimit(n, rig.Stations[0].OwnTransmitLimits, cap, deviation) is not null)];
        for (int k = 0; k < 16; k++)
        {
            int from = 1 + (k % 2);
            rig.RunTo(6 + (k * 15));
            int format = allowed[random.Next(allowed.Length)];
            rig.Stations[from - 1].Send(SimRig.Datagram(k, 30 + random.Next(200)), SimRig.Address(3 - from), SimRig.Address(from), LinkProtocol.NoLayer3, new HostTag(k), k % 3 == 0, format: format);
        }

        rig.RunTo(300);
        double widest = rig.Nodes.Max(n => n.PeakOccupiedWindowKhz);
        string kinds = string.Join(' ', rig.Nodes.SelectMany(n => n.ModemSent).Select(m => m.Kind).Distinct().Order());
        Hostile.Say(FormattableString.Invariant($"CAPSTATIONS cap={cap} deviation={deviation} seed={seed} sent={rig.Nodes.Sum(n => n.Transmitted.Count + n.ModemSent.Count)} widest={widest:F2} kinds={kinds}"));
        widest.Should().BeInRange(1.0, cap, "at {0} kHz deviation, seed {1}", deviation, seed);
    }
}

/// <summary>One random walk of transmissions held to a cap as the station holds them.</summary>
internal static class CapWalk
{
    /// <summary>What a walk saw: transmissions, the widest and what it was, how many read past the cap less the bench guard, and the widest of each kind.</summary>
    internal sealed record Result(int Sent, double Widest, string By, int OverGuard, IReadOnlyDictionary<string, double> Kinds);

    public static Result Run(double cap, double deviation, int seed, int steps)
    {
        var random = new Random(seed);
        var renderer = new BurstRenderer(0);
        TransmitLimits limits = OccupiedBandwidth.LimitsFor(cap, deviation);
        int? probe = OccupiedBandwidth.WidestProbe(cap, deviation);
        int[] allowed = [.. Enumerable.Range(0, StandardFormats.Count).Where(n => OccupiedBandwidth.DriveLimit(n, limits, cap, deviation) is not null)];
        var kinds = new Dictionary<string, double>();
        double widest = 0;
        string by = "";
        int over = 0;
        int sent = 0;

        void Judge(string kind, string what, double[] body, int opening)
        {
            double khz = Width(body, deviation, opening);
            sent++;
            over += khz > cap - OccupiedBandwidth.GuardKhz ? 1 : 0;
            kinds[kind] = Math.Max(kinds.GetValueOrDefault(kind), khz);
            if (khz > widest)
            {
                widest = khz;
                by = $"{kind} {what}";
            }
        }

        for (int k = 0; k < steps; k++)
        {
            int format = allowed[random.Next(allowed.Length)];
            renderer.DriveOffsetDb = 0;
            string kind;
            float[] audio;
            switch (random.Next(8))
            {
                case 0:
                    // A report goes on the opening of the format chosen for it, at that format's drive.
                    kind = "report";
                    FormatSpec spec = StandardFormats.Describe(format);
                    renderer.MaxDriveDb = OccupiedBandwidth.SendDrive(format, limits, cap, deviation);
                    audio = new float[renderer.ReportSamples(spec.Opening)];
                    renderer.RenderReport(BurstHeader.Report(1 + random.Next(62), 1 + random.Next(62), random.Next(StandardFormats.Count), random.Next(2) == 1), spec.Opening, spec.DriveDb, audio);
                    break;
                case 1:
                    int steps1 = OccupiedBandwidth.SoundingSteps(Sounding.FirstSoundingSteps, cap, deviation);
                    if (steps1 == 0)
                    {
                        continue;
                    }

                    kind = "sounding";
                    format = StandardFormats.FirstContact;
                    renderer.MaxDriveDb = OccupiedBandwidth.SendDrive(format, limits, cap, deviation);
                    audio = new float[renderer.SoundingSamples(steps1)];
                    renderer.RenderSounding(BurstHeader.SoundingBurst(1 + random.Next(62), 1 + random.Next(62), steps1), audio);
                    break;
                case 2:
                    kind = "identification";
                    format = StandardFormats.MostRobust;
                    audio = Data(true, 4 * (2 + random.Next(6)));
                    break;
                default:
                    renderer.DriveOffsetDb = random.Next(4);
                    kind = renderer.DriveOffsetDb > 0 ? "offset" : "data";
                    // Short bursts scatter most, so half of them are short.
                    int symbols = 4 * (1 + random.Next(random.Next(2) == 0 ? 4 : StandardFormats.MaxSymbols / 4));
                    while (PayloadCodec.Capacity(format, symbols) < 1)
                    {
                        symbols += 4;
                    }

                    audio = Data(false, symbols);
                    break;
            }

            double[] body = Array.ConvertAll(audio, v => (double)v);
            string what = FormattableString.Invariant($"{format} drive {renderer.LastDriveDb} offset {renderer.DriveOffsetDb} symbols {body.Length / BurstRenderer.SymbolSamples}");
            Judge(kind, what, body, OpeningSamples(format));

            // The pair is one transmission, judged as a whole. A sounding never has a probe behind it.
            if (probe is int top && kind != "sounding")
            {
                double[] after = CapProbeLabTests.Probe(ProbeRenderer.Render, ProbeRenderer.Symbols, CapDeviationLabTests.ProbeTones(top));
                Judge("probe-pair", $"{kind} {what} probe top {top}", [.. body, .. after], OpeningSamples(format));
                if (k < 4)
                {
                    Judge("probe", $"top {top}", after, 0);
                }
            }

            float[] Data(bool identification, int symbols)
            {
                var payload = new byte[Math.Min(PayloadCodec.Capacity(format, symbols), 30 + random.Next(200))];
                random.NextBytes(payload);
                renderer.MaxDriveDb = OccupiedBandwidth.SendDrive(format, limits, cap, deviation);
                var samples = new float[renderer.SamplesFor(format, symbols)];
                int number = random.Next(16);
                renderer.RenderData(
                    identification ? BurstHeader.Identification(1 + random.Next(62), format, symbols, number) : BurstHeader.Data(1 + random.Next(62), 1 + random.Next(62), format, symbols, number),
                    payload,
                    samples);
                return samples;
            }
        }

        return new Result(sent, widest, by, over, kinds);
    }

    public static int OpeningSamples(int format) => StandardFormats.OpeningSymbols(format) * BurstRenderer.SymbolSamples;

    /// <summary>The wider of the whole transmission and its opening. A short one is also read as a single window, because the averaging frames leave out its end.</summary>
    public static double Width(double[] body, double deviation, int opening)
    {
        double khz = LabMeter.WholeKhz(body, deviation);
        if (body.Length < 3 * 8192)
        {
            khz = Math.Max(khz, PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000, 0, body.Length));
        }

        return opening > 0 ? Math.Max(khz, PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000, 0, Math.Min(opening, body.Length))) : khz;
    }
}
