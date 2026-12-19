using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// M0LTE.OfdmFm#135: a format that failed, held against the path, is not offered again at the same measured quality two bursts later. The cap after a failure waits for two decoded bursts, as it
/// always has; each further failure with the path measuring no clearly better (by <see cref="LinkAdaptation.DropDb"/>) doubles the wait, to <see cref="LinkAdaptation.CapWaitMax"/>; a path that
/// measures clearly better lifts it after the usual two.
/// </summary>
public class FailedFormatRetryTests
{
    private const int Sender = 2;

    [Fact]
    public void The_Wait_Starts_At_Two_And_Doubles_To_Sixty_Four()
    {
        Enumerable.Range(0, 9).Select(LinkAdaptation.CapWait).Should().Equal(2, 2, 4, 8, 16, 32, 64, 64, 64);
        LinkAdaptation.CapWait(int.MaxValue).Should().Be(LinkAdaptation.CapWaitMax);
    }

    [Fact]
    public void A_Format_That_Fails_Again_At_The_Same_Quality_Waits_Twice_As_Long_Each_Time()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;

        var waits = new List<int>();
        for (int failure = 1; failure <= 4; failure++)
        {
            t = Fail(station, fast, good, t);
            nb.Cap.Should().NotBeNull("failure {0} is held against the path", failure);
            StandardFormats.Rate(nb.Recommended!.Value).Should().BeLessThan(StandardFormats.Rate(fast), "failure {0} steps the recommendation down at once", failure);
            (int bursts, t) = DecodeUntilBackAt(station, nb, fast, good, t);
            waits.Add(bursts);
        }

        // The first failure is let back as it always was; each repeat at the same quality waits at least the doubled wait.
        for (int i = 0; i < waits.Count; i++)
        {
            waits[i].Should().BeGreaterThanOrEqualTo(LinkAdaptation.CapWait(i + 1), "the wait after failure {0} ({1})", i + 1, string.Join(",", waits));
        }

        waits[0].Should().BeLessThanOrEqualTo(LinkAdaptation.CapWait(1) + 1, "a single failure costs what it always did");
        waits.Should().BeInAscendingOrder();
        waits[^1].Should().BeGreaterThan(waits[0]);
    }

    [Fact]
    public void A_Path_That_Measures_Clearly_Better_Lifts_The_Cap_After_The_Usual_Two_Bursts()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        for (int failure = 1; failure <= 3; failure++)
        {
            t = Fail(station, fast, good, t);
            if (failure < 3)
            {
                (_, t) = DecodeUntilBackAt(station, nb, fast, good, t);
            }
        }

        nb.FailedRepeats.Should().Be(3);

        // The path comes up 4 dB: halfway there on the first burst, past the 2 dB on the second.
        double[] better = good.Select(v => v * Math.Pow(10, 0.4)).ToArray();
        int fmt = nb.Recommended!.Value;
        station.HeardDataClassified(Sender, 1, fmt, true, better, t += 1, LinkAdaptation.Footing(fmt), false, null, null, LossClass.Decoded);
        nb.Cap.Should().NotBeNull("one burst is not two");
        station.HeardDataClassified(Sender, 1, fmt, true, better, t += 1, LinkAdaptation.Footing(fmt), false, null, null, LossClass.Decoded);
        nb.Cap.Should().BeNull("two decoded bursts on a path measuring clearly better than at the failure lift the cap, however often it failed before");
    }

    [Fact]
    public void A_Path_That_Weakens_Steps_Down_At_Once_With_Failures_Remembered()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        t = Fail(station, fast, good, t);
        (_, t) = DecodeUntilBackAt(station, nb, fast, good, t);
        t = Fail(station, fast, good, t);
        int capped = nb.Recommended!.Value;

        // 30 dB down, decoded: the recommendation falls on that burst.
        double[] weaker = Flat(20);
        station.HeardDataClassified(Sender, 1, capped, true, weaker, t + 1, LinkAdaptation.Footing(capped), false, null, null, LossClass.Decoded);
        StandardFormats.Rate(nb.Recommended!.Value).Should().BeLessThan(StandardFormats.Rate(capped), "a weaker path is believed at once");
    }

    [Fact]
    public void The_Failures_Are_Forgotten_Once_The_Rate_Has_Carried_For_As_Long_As_It_Was_Kept_From_It()
    {
        var station = new LinkAdaptation(1);
        double[] good = Flat(50);
        double t = Settle(station, good);
        station.TryGetNeighbour(Sender, out LinkNeighbour? nb).Should().BeTrue();
        int fast = nb!.Recommended!.Value;
        t = Fail(station, fast, good, t);
        (_, t) = DecodeUntilBackAt(station, nb, fast, good, t);
        t = Fail(station, fast, good, t);
        (_, t) = DecodeUntilBackAt(station, nb, fast, good, t);
        nb.FailedRepeats.Should().Be(2);

        // Four decoded at the rate that failed, as many as the cap waited: forgotten, and the next failure is a first one again.
        for (int i = 0; i < LinkAdaptation.CapWait(2); i++)
        {
            station.HeardDataClassified(Sender, 1, fast, true, good, t += 1, LinkAdaptation.Footing(fast), false, null, null, LossClass.Decoded);
        }

        nb.FailedRepeats.Should().Be(0);
        t = Fail(station, fast, good, t);
        nb.FailedRepeats.Should().Be(1);
        (int bursts, _) = DecodeUntilBackAt(station, nb, fast, good, t);
        bursts.Should().BeLessThanOrEqualTo(LinkAdaptation.CapWait(1) + 1);
    }

    /// <summary>The same quality on every carrier, dB: 50 dB puts the recommendation at the fastest format, so the margin never keeps it out and only the cap does.</summary>
    private static double[] Flat(double db) => Enumerable.Repeat(Math.Pow(10, db / 10), StandardFormats.FullBandCarriers).ToArray();

    private static double Settle(LinkAdaptation station, double[] quality)
    {
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            int f = station.TryGetNeighbour(Sender, out LinkNeighbour? n) && n!.Recommended is int r ? r : 20;
            station.HeardDataClassified(Sender, 1, f, true, quality, t += 1, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
        }

        return t;
    }

    /// <summary>A failure at <paramref name="format"/> put down to the path being too ambitious, measured no worse than the estimate.</summary>
    private static double Fail(LinkAdaptation station, int format, double[] quality, double t)
    {
        t += 1;
        station.HeardDataClassified(Sender, 1, format, false, quality, t, LinkAdaptation.Footing(format, opening: true), false, null, null, LossClass.TooAmbitious);
        return t;
    }

    /// <summary>Decoded bursts at the recommendation, at the same quality, until it is back at <paramref name="format"/>'s rate: how many it took.</summary>
    private static (int Bursts, double T) DecodeUntilBackAt(LinkAdaptation station, LinkNeighbour nb, int format, double[] quality, double t)
    {
        for (int n = 1; n <= 200; n++)
        {
            int f = nb.Recommended!.Value;
            station.HeardDataClassified(Sender, 1, f, true, quality, t += 1, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded);
            if (StandardFormats.Rate(nb.Recommended!.Value) >= StandardFormats.Rate(format))
            {
                return (n, t);
            }
        }

        throw new InvalidOperationException("the recommendation never came back");
    }
}

/// <summary>What one direction of a <see cref="RetryScenarios"/> run did.</summary>
/// <param name="Bursts">Data bursts sent.</param>
/// <param name="Failed">Of them, those whose datagrams did not arrive.</param>
/// <param name="FailedFaster">Of those, the ones sent at a rate faster than the last burst in that direction that arrived: a faster format tried and failed.</param>
/// <param name="DeliveredBytes">Bytes the far host received, each datagram once.</param>
/// <param name="WindowBytes">The same, of datagrams first sent inside the scenario's window.</param>
/// <param name="MeanRate">The mean rate of the bursts that arrived, kbit/s.</param>
internal sealed record RetryDirection(int Bursts, int Failed, int FailedFaster, long DeliveredBytes, long WindowBytes, double MeanRate);

/// <summary>One scenario of <see cref="RetryScenarios"/>.</summary>
internal sealed record RetrySpec(string Id, string Title, Action<SimRig> Paths, (double From, double Until)? Window = null, double TrafficSeconds = RetryScenarios.TrafficSeconds);

/// <summary>
/// Two stations with steady traffic both ways (100 byte datagrams, exponential gaps of 4 s mean each way, for five minutes, fifteen on the uneven path, and a minute to drain) and a host that resends what the far station
/// reports it could not decode, as a link layer would. Each burst is one try at a format, so a failed try costs the burst and the resend. Run over the eight seeds the other comparisons use.
/// </summary>
internal static class RetryScenarios
{
    public const double TrafficSeconds = 300;
    public const double DrainSeconds = 60;
    public const double GapSeconds = 4;
    public const int DatagramBytes = 100;

    /// <summary>
    /// The stronger direction of the uneven path: -50 dB. Probed on the rules before #135 at seeds 1 and 2: at -48 dB the format one rung up was seldom tried and failed; at -50 dB it was tried, failed as too
    /// ambitious, and tried again about ten bursts later, again and again, as on the bench; at -52 dB the weaker direction, 10 dB down, has no working path at all.
    /// </summary>
    public const double UnevenStrongDb = -50;

    /// <summary>The uneven path runs for fifteen minutes of traffic: a failed try comes back every ten bursts or so, so a five-minute run holds too few of them to show a wait that doubles.</summary>
    public const double UnevenTrafficSeconds = 900;

    /// <summary>How much weaker the other direction is, dB: as on the bench, where one direction was about 10 dB worse.</summary>
    public const double UnevenDb = 10;

    public static IReadOnlyList<RetrySpec> All() =>
    [
        new RetrySpec("uneven", "Uneven: 1 to 2 at -50 dB, 2 to 1 10 dB weaker, for 15 minutes", rig =>
        {
            double strong = double.TryParse(Environment.GetEnvironmentVariable("SM_RETRY_STRONG_DB"), NumberStyles.Float, CultureInfo.InvariantCulture, out double db) ? db : UnevenStrongDb;
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(strong));
            rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).Gain = SimChannel.Db(strong - UnevenDb);
        }, TrafficSeconds: UnevenTrafficSeconds),
        new RetrySpec("rising", "Rising: both ways from -66 dB, up 1 dB every 10 s from 60 s to 180 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-66));
            Ramp(rig, +1);
        }, (60, 240)),
        new RetrySpec("falling", "Falling: both ways from -48 dB, down 1 dB every 10 s from 60 s to 180 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-48));
            Ramp(rig, -1);
        }, (60, 240)),
        new RetrySpec("step", "Step: both ways at -48 dB, 12 dB lost at 90 s and back at 150 s", rig =>
        {
            HostileScenarios.Pair(rig, 1, 2, SimChannel.Db(-48));
            foreach ((SimNode a, SimNode b) in new[] { (rig.Nodes[0], rig.Nodes[1]), (rig.Nodes[1], rig.Nodes[0]) })
            {
                rig.Channel.StepPath(a, b, 90 * 48000L, -12);
                rig.Channel.StepPath(a, b, 150 * 48000L, +12);
            }
        }, (150, 240)),
    ];

    private static void Ramp(SimRig rig, double db)
    {
        for (int k = 0; k < 12; k++)
        {
            long at = (60 + (10 * k)) * 48000L;
            rig.Channel.StepPath(rig.Nodes[0], rig.Nodes[1], at, db);
            rig.Channel.StepPath(rig.Nodes[1], rig.Nodes[0], at, db);
        }
    }

    public static (RetryDirection OneToTwo, RetryDirection TwoToOne) Run(RetrySpec spec, int seed)
    {
        using SimRig rig = HostileScenarios.Make(2, seed, HostileScenarios.Default, false);
        spec.Paths(rig);
        var ledger = new Ledger(rig, seed);
        var rng = new Random(unchecked((seed * 4001) + 13));
        var plan = new List<Ledger.Plan>();
        foreach ((int from, int to) in new[] { (1, 2), (2, 1) })
        {
            double t = 6 + (-Math.Log(1 - rng.NextDouble()) * GapSeconds);
            while (t < spec.TrafficSeconds)
            {
                plan.Add(new Ledger.Plan((long)(t * 48000), from, to, DatagramBytes));
                t += -Math.Log(1 - rng.NextDouble()) * GapSeconds;
            }
        }

        plan.Sort((a, b) => a.Clock.CompareTo(b.Clock));
        // SM_RETRY_DETAIL=1 prints each receiver's verdicts in order: the rate heard, then + decoded or the failure's row.
        bool detail = Environment.GetEnvironmentVariable("SM_RETRY_DETAIL") == "1";
        var calls = new List<string>[2] { [], [] };
        for (int i = 0; i < 2 && detail; i++)
        {
            List<string> mine = calls[i];
            rig.Stations[i].AdaptationCalled = c =>
            {
                if (!c.IsReport)
                {
                    mine.Add(string.Create(CultureInfo.InvariantCulture, $"{StandardFormats.Rate(c.Format):F1}{(c.Decoded ? "+" : "x" + (int)c.Loss)}"));
                }
            };
        }

        ledger.RunWithHost(spec.TrafficSeconds + DrainSeconds, 0.5, plan);
        for (int i = 0; i < 2 && detail; i++)
        {
            Hostile.Say($"RETRYDETAIL id={spec.Id} seed={seed} at=S{i + 1} {string.Join(" ", calls[i])}");
        }
        return (Direction(rig, ledger, spec, 0, 1), Direction(rig, ledger, spec, 1, 0));
    }

    private static RetryDirection Direction(SimRig rig, Ledger ledger, RetrySpec spec, int fromIndex, int toIndex)
    {
        SimNode x = rig.Nodes[fromIndex];
        var received = rig.Nodes[toIndex].Received.Where(r => r.Data.Length >= 4).Select(r => Ledger.Identify(r.Data)).ToHashSet();
        int bursts = 0;
        int failed = 0;
        int failedFaster = 0;
        double rateSum = 0;
        int decodedBursts = 0;
        double? lastDecodedRate = null;
        foreach (IGrouping<long, (long Clock, TransmittedEvent Event)> burst in x.Transmitted.Where(t => t.Event.Address == SimRig.Address(toIndex + 1)).GroupBy(t => t.Clock).OrderBy(g => g.Key))
        {
            double rate = StandardFormats.Rate(burst.First().Event.Format!.Value);
            bool decoded = false;
            foreach ((long _, TransmittedEvent e) in burst)
            {
                SentItem? item = ledger.ItemOf(e.Tag.Value);
                if (item is not null && received.Contains((item.From, item.Seq, (int)(e.Tag.Value % 100))))
                {
                    decoded = true;
                }
            }

            bursts++;
            if (decoded)
            {
                decodedBursts++;
                rateSum += rate;
                lastDecodedRate = rate;
            }
            else
            {
                failed++;
                if (lastDecodedRate is double last && rate > last)
                {
                    failedFaster++;
                }
            }
        }

        IEnumerable<SentItem> mine = ledger.Items.Where(i => i.From == fromIndex + 1 && ledger.Delivered(i));
        long bytes = mine.Sum(i => (long)i.Length);
        long window = spec.Window is { } w ? mine.Where(i => i.FirstSentClock >= w.From * 48000 && i.FirstSentClock < w.Until * 48000).Sum(i => (long)i.Length) : 0;
        return new RetryDirection(bursts, failed, failedFaster, bytes, window, decodedBursts == 0 ? 0 : rateSum / decodedBursts);
    }

    public static string Line(string id, int seed, string direction, RetryDirection d) =>
        string.Create(CultureInfo.InvariantCulture,
            $"RETRY id={id} seed={seed} dir={direction} bursts={d.Bursts} failed={d.Failed} failedfaster={d.FailedFaster} bytes={d.DeliveredBytes} winbytes={d.WindowBytes} meanrate={d.MeanRate:F2}");
}

/// <summary>The scenarios of M0LTE.OfdmFm#135 behind <c>SM_MASK_GATE=1</c>, every run printed as one line (SM_HOSTILE_OUT names a file to collect them).</summary>
public class FailedFormatRetryScenarioTests
{
    private static readonly int[] Seeds = Environment.GetEnvironmentVariable("SM_RETRY_SEEDS") is { Length: > 0 } list
        ? list.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray()
        : LossScenarios.Seeds;

    [Theory]
    [InlineData("uneven")]
    [InlineData("rising")]
    [InlineData("falling")]
    [InlineData("step")]
    public void Scenario(string id)
    {
        Hostile.Gate();
        if (Environment.GetEnvironmentVariable("SM_RETRY_ID") is { Length: > 0 } only && only != id)
        {
            return;
        }

        RetrySpec spec = RetryScenarios.All().Single(s => s.Id == id);
        Hostile.Say($"RETRYHEAD id={spec.Id} title={spec.Title}");
        foreach (int seed in Seeds)
        {
            (RetryDirection one, RetryDirection two) = RetryScenarios.Run(spec, seed);
            Hostile.Say(RetryScenarios.Line(id, seed, "1to2", one));
            Hostile.Say(RetryScenarios.Line(id, seed, "2to1", two));
            foreach (RetryDirection d in new[] { one, two })
            {
                d.Bursts.Should().BeGreaterThan(0, $"seed {seed}");
                d.FailedFaster.Should().BeLessThanOrEqualTo(d.Failed, $"seed {seed}");
                d.DeliveredBytes.Should().BeGreaterThan(0, $"seed {seed}");
            }
        }
    }
}
