using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The open-squelch fault of packet-net/pdn-soundmodem#961 on the simulated channel: two cold stations on unsquelched FM receivers (loud hiss with no carrier, quieting while one is keyed), each holding the key after its identification for a Morse transmission of its own.
/// The receiver model is <see cref="OpenReceiverModel"/>; its levels are the bench recordings' (about -21 dBFS rms hiss) and its hiss gives the recordings' false-candidate rate. What the channel reads busy with nothing on the air is measured
/// against the sim's own record of every transmission (the lead-in and the Morse included), so it is ground truth, not what a station decoded.
/// <para>
/// The fault: the estimate of the noise was paused over the station's own transmission only for the burst's samples and a short mute, but the host keeps the transmitter keyed after an identification burst for its callsign in Morse, and the
/// receiver is muted the whole time. That muted Morse (near silence) went into the estimate and pulled the threshold under the hiss, which then gave a storm of candidates; on a processor that cannot judge them as fast as they arrive, the channel
/// read busy for tens of seconds with nothing on the air. The fix pauses the estimate until the transmission really ends, and does not hold a candidate as clear of the noise until the estimate is warm (the start-up floor is not a measure of the noise).
/// </para>
/// </summary>
public class OpenReceiverTests
{
    private const long Second = 48000;
    private const double TailSeconds = 6;

    /// <summary>The bench's open receivers: about -21 dBFS rms hiss, quieting to a low residual while a carrier is present, the hiss band-limited as the receiver's audio path limits it.</summary>
    private static readonly OpenReceiverModel Open = new(0.092, 0.003, 9000);

    /// <summary>
    /// Noise alone may hold the channel for at most this share of the time outside real bursts. At a healthy threshold the hiss gives a few candidates a minute, each held only while it is judged (a fraction of a second); a storm at a collapsed
    /// threshold gives several a second and holds the channel most of the time. The bound is loose enough for any receiver's hiss level, since it is the rate relative to the threshold that matters, not the level.
    /// </summary>
    private const double MostBusyShare = 0.05;

    /// <summary>
    /// Noise alone may hold the channel for at most this long in one spell outside real bursts: a detector frame (77 ms; 0.42 s up to 0.8.2) and the reads of the candidates it gave. A collapsed threshold made spells of tens of seconds. The bound is under a second,
    /// the figure the bench sets for a spell with nothing on the air.
    /// </summary>
    private const double LongestSpellSeconds = 1.0;

    /// <summary>
    /// At start-up a single false candidate may still be held while it is judged, and on a slow processor it waits behind the candidates the start-up floor gave. The bound is the bench's "a second or two": the storm of weak candidates is gone,
    /// and what remains is one candidate's read, not a spell of tens of seconds.
    /// </summary>
    private const double StartUpLongestSpellSeconds = 2.0;

    /// <summary>The threshold must stay at least this far above the start-up floor (0.1) once warm: a healthy estimate of the bench's hiss stands at about 0.16. A collapsed estimate sits at the floor.</summary>
    private const double HealthyThreshold = 0.12;

    public static IEnumerable<int> Seeds => [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>A ("M0AAA") and B ("M0BBB"), both cold, on open receivers, each holding the key <paramref name="tail"/> seconds after its identification for a Morse transmission of its own. A locates B. <paramref name="inline"/>: jobs run inside Push (false: a worker pump runs them).</summary>
    private static (SimChannel Channel, SimNode A, SimNode B) Pair(int seed, bool inline, double tail = TailSeconds, bool open = true)
    {
        var channel = new SimChannel(4800, seed);
        var a = new Station(1, new Random((seed * 10) + 1), runJobsInline: inline).WithIdentity("M0AAA");
        var b = new Station(2, new Random((seed * 10) + 2), runJobsInline: inline).WithIdentity("M0BBB");
        SimNode na = channel.Add(a, "A");
        SimNode nb = channel.Add(b, "B");
        na.IdentificationTailSamples = (int)(tail * Second);
        nb.IdentificationTailSamples = (int)(tail * Second);
        if (open)
        {
            na.OpenReceiver = Open;
            nb.OpenReceiver = Open;
        }

        channel.Connect(na, nb, 1.0, open ? 0.0 : 0.004);
        a.Locate(LinkAddress.FromAscii("HOSTB"), 2);
        return (channel, na, nb);
    }

    private static void SendFirst(SimNode a) =>
        a.Station.Send(TestBurst.Datagram(1, 20), LinkAddress.FromAscii("HOSTB"), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(1), reportWanted: true).Should().Be(SendResult.Accepted);

    /// <summary>
    /// Runs the channel to <paramref name="until"/>, sending A's first datagram at 6 s, and pumping one decode job per station every <paramref name="decodeEvery"/> samples. A decode that keeps up with a few candidates a minute but not a storm
    /// (10/s here): the bench's processor judging the noise's candidates slower than they arrive at a collapsed threshold.
    /// </summary>
    private static void RunWithDecode(SimChannel channel, SimNode a, SimNode b, long until, int decodeEvery)
    {
        long nextDecode = 6 * Second;
        bool sent = false;
        while (channel.Clock < until)
        {
            if (!sent && channel.Clock >= 6 * Second)
            {
                SendFirst(a);
                sent = true;
            }

            long target = Math.Min(channel.Clock + 4800, until);
            if (nextDecode > channel.Clock && nextDecode < target)
            {
                target = nextDecode;
            }

            channel.Run(target);
            if (channel.Clock >= nextDecode)
            {
                a.Station.RunOne();
                b.Station.RunOne();
                nextDecode = channel.Clock + decodeEvery;
            }
        }
    }

    /// <summary>The busy spells of a station from its ChannelBusy events: start, end (the run's end if still busy).</summary>
    private static List<(long Start, long End)> Spells(SimNode n, long until)
    {
        var spells = new List<(long, long)>();
        long? start = null;
        foreach ((long at, bool busy) in n.BusyChanges)
        {
            if (busy && start is null)
            {
                start = at;
            }
            else if (!busy && start is { } s)
            {
                spells.Add((s, at));
                start = null;
            }
        }

        if (start is { } open)
        {
            spells.Add((open, until));
        }

        return spells;
    }

    /// <summary>The merged windows in which any station was on the air (every transmission, the lead-in and the Morse tail included): ground truth for "something on the air".</summary>
    private static List<(long Start, long End)> Air(SimChannel channel)
    {
        var all = new List<(long, long)>();
        foreach (SimNode n in channel.Nodes)
        {
            foreach (SimTransmission t in n.Transmissions)
            {
                all.Add((t.Start, t.Start + t.Length));
            }
        }

        all.Sort();
        var merged = new List<(long, long)>();
        foreach ((long s, long e) in all)
        {
            if (merged.Count > 0 && s <= merged[^1].Item2)
            {
                merged[^1] = (merged[^1].Item1, Math.Max(merged[^1].Item2, e));
            }
            else
            {
                merged.Add((s, e));
            }
        }

        return merged;
    }

    /// <summary>The samples in [from, to) the station read busy with nothing on the air, and the longest unbroken run of them.</summary>
    private static (long Total, long Longest) FalseBusy(SimNode n, List<(long Start, long End)> air, long from, long to)
    {
        long total = 0;
        long longest = 0;
        foreach ((long s, long e) in Spells(n, to))
        {
            long a = Math.Max(s, from);
            long b = Math.Min(e, to);
            if (b <= a)
            {
                continue;
            }

            long cur = a;
            long run = 0;
            foreach ((long ws, long we) in air)
            {
                if (we <= cur)
                {
                    continue;
                }

                if (ws >= b)
                {
                    break;
                }

                if (ws > cur)
                {
                    long gap = Math.Min(ws, b) - cur;
                    total += gap;
                    run += gap;
                    longest = Math.Max(longest, run);
                }

                cur = Math.Max(cur, we);
                run = 0;
                if (cur >= b)
                {
                    break;
                }
            }

            if (cur < b)
            {
                long gap = b - cur;
                total += gap;
                run += gap;
                longest = Math.Max(longest, run);
            }
        }

        return (total, longest);
    }

    private static string S(long x) => (x / (double)Second).ToString("0.00", CultureInfo.InvariantCulture);

    [Theory]
    [MemberData(nameof(SeedData))]
    public void After_an_identification_and_its_Morse_the_noise_does_not_hold_the_channel_on_either_station(int seed)
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(seed, inline: false);
        RunWithDecode(channel, a, b, 55 * Second, 4800);
        List<(long Start, long End)> air = Air(channel);
        (long ta, long la) = FalseBusy(a, air, 25 * Second, 55 * Second);
        (long tb, long lb) = FalseBusy(b, air, 25 * Second, 55 * Second);
        Hostile.Say($"open receiver, after identification, seed {seed}: false busy A {S(ta)} s longest {S(la)} s; B {S(tb)} s longest {S(lb)} s");
        (la / (double)Second).Should().BeLessThan(LongestSpellSeconds, $"seed {seed}: A's longest spell with nothing on the air");
        (lb / (double)Second).Should().BeLessThan(LongestSpellSeconds, $"seed {seed}: B's longest spell with nothing on the air");
        ((double)ta / (30 * Second)).Should().BeLessThan(MostBusyShare, $"seed {seed}: A's busy share");
        ((double)tb / (30 * Second)).Should().BeLessThan(MostBusyShare, $"seed {seed}: B's busy share");
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void After_an_identification_and_its_Morse_the_threshold_stays_above_the_noise(int seed)
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(seed, inline: true);
        channel.Run(6 * Second);
        SendFirst(a);
        channel.Run(30 * Second);
        double ta = a.Station.DetectorThreshold(FormatOpening.Full);
        double tb = b.Station.DetectorThreshold(FormatOpening.Full);
        Hostile.Say($"open receiver, threshold at 30 s, seed {seed}: A {ta:0.000} B {tb:0.000}");
        ta.Should().BeGreaterThan(HealthyThreshold, $"seed {seed}: A's estimate must not be pulled under the noise by its own muted Morse");
        tb.Should().BeGreaterThan(HealthyThreshold, $"seed {seed}: B's estimate must not be pulled under the noise by its own muted Morse");
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void At_start_up_the_noise_does_not_hold_the_channel(int seed)
    {
        // A cold listener on an open receiver: the start-up floor (0.1) is below the hiss's peaks, so the noise gives a storm of candidates until the estimate warms. On a processor that judges them slower than they arrive they would hold the channel
        // as a signal being checked for the whole start-up. The weak ones (the noise) must not hold; a real burst, which stands well over the floor, still does. What remains is at most a single false candidate held while it is judged.
        (long _, long longest, long _) = StartUp(seed);
        (longest / (double)Second).Should().BeLessThan(StartUpLongestSpellSeconds, $"seed {seed}: the start-up noise must not hold the channel in one long spell");
    }

    // 2026-12-24 (#165): the share of the time is judged on the mean over the seeds. One seed's share rests on how many candidates its noise
    // happens to give: over 64 seeds some pass 5 percent with either training table, so seed by seed it held by chance.
    [Fact]
    public void At_start_up_the_noise_holds_the_channel_for_a_small_share_of_the_time_over_the_seeds()
    {
        double mean = Seeds.Average(seed =>
        {
            (long total, long _, long until) = StartUp(seed);
            return (double)total / until;
        });
        Hostile.Say($"open receiver, start-up, mean busy share over the seeds: {mean:P2}");
        mean.Should().BeLessThan(MostBusyShare, "the start-up noise must not hold the channel for much of the time");
    }

    private static (long Total, long Longest, long Until) StartUp(int seed)
    {
        var channel = new SimChannel(4800, seed);
        var s = new Station(new Random(seed), runJobsInline: false);
        SimNode n = channel.Add(s, "L");
        n.OpenReceiver = Open;
        long until = 35 * Second;
        long nextDecode = 0;
        while (channel.Clock < until)
        {
            long target = Math.Min(channel.Clock + 4800, until);
            if (nextDecode > channel.Clock && nextDecode < target)
            {
                target = nextDecode;
            }

            channel.Run(target);
            if (channel.Clock >= nextDecode)
            {
                s.RunOne();
                nextDecode = channel.Clock + 4800;
            }
        }

        List<(long Start, long End)> air = Air(channel);
        (long total, long longest) = FalseBusy(n, air, 0, until);
        Hostile.Say($"open receiver, start-up, seed {seed}: false busy {S(total)} s longest {S(longest)} s");
        return (total, longest, until);
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void At_rest_the_noise_holds_the_channel_for_a_small_share_of_the_time(int seed)
    {
        var channel = new SimChannel(4800, seed);
        var s = new Station(new Random(seed), runJobsInline: true);
        SimNode n = channel.Add(s, "L");
        n.OpenReceiver = Open;
        channel.Run(35 * Second);
        List<(long Start, long End)> air = Air(channel);
        (long total, long longest) = FalseBusy(n, air, 5 * Second, 35 * Second);
        Hostile.Say($"open receiver, at rest, seed {seed}: false busy {S(total)} s longest {S(longest)} s");
        ((double)total / (30 * Second)).Should().BeLessThan(MostBusyShare, $"seed {seed}");
        (longest / (double)Second).Should().BeLessThan(LongestSpellSeconds, $"seed {seed}");
    }

    [Fact]
    public void The_model_hiss_gives_the_recorded_false_candidate_rate()
    {
        // The model's hiss, at rest (warm), gives a few candidates a minute as the bench's open receivers did (4 to 13), and its threshold stands where the median of flat noise puts it.
        // Eight seeds together: at five a minute, half a minute of one seed holds none about one time in twelve, and did for seed 1 when the search began to be taken through each opening's band (2026-12-23).
        long rest = 0;
        double lowest = double.MaxValue;
        for (int seed = 1; seed <= 8; seed++)
        {
            var channel = new SimChannel(4800, seed);
            var s = new Station(new Random(seed), runJobsInline: true);
            SimNode n = channel.Add(s, "L");
            n.OpenReceiver = Open;
            channel.Run(5 * Second);
            long atWarm = s.CandidatesSeen;
            channel.Run(35 * Second);
            rest += s.CandidatesSeen - atWarm;
            lowest = Math.Min(lowest, s.DetectorThreshold(FormatOpening.Full));
        }

        double ratePerMinute = rest / 4.0;
        Hostile.Say($"model hiss at rest: {ratePerMinute:0.0} candidates a minute over seeds 1 to 8, lowest threshold {lowest:0.000}");
        ratePerMinute.Should().BeInRange(1, 30, "the model's hiss is the bench's: a few candidates a minute at rest");
        lowest.Should().BeGreaterThan(HealthyThreshold, "the model's hiss warms the estimate to the recordings' threshold");
    }

    [Fact]
    public void Real_bursts_on_an_open_receiver_are_found_decoded_and_busy_from_their_start()
    {
        (SimChannel channel, SimNode a, SimNode b) = Pair(1, inline: true);
        channel.Run(6 * Second);
        SendFirst(a);
        channel.Run(40 * Second);

        // B heard A's identification and its datagram, and A heard B's report and identification: the bursts decoded despite the hiss.
        b.Received.Should().NotBeEmpty("B decoded A's datagram through the hiss");
        b.Identified.Should().NotBeEmpty("B decoded A's identification");
        a.Identified.Should().NotBeEmpty("A decoded B's identification");

        // Each station's channel was busy from no later than the detection latency after each burst it heard started, to that burst's end (the identification's Morse included).
        foreach (SimNode n in new[] { a, b })
        {
            List<(long Start, long End)> spells = Spells(n, channel.Clock);
            foreach (SimNode other in new[] { a, b })
            {
                if (other == n)
                {
                    continue;
                }

                foreach (SimTransmission t in other.Transmissions)
                {
                    spells.Should().Contain(s => s.Start <= t.Start + Station.DetectionLatencySamples && s.End >= t.Start + t.Length,
                        $"{n.Name} was busy from the start of {other.Name}'s burst at {S(t.Start)} to its end");
                }
            }
        }
    }

    [Fact]
    public void A_squelched_receiver_still_finds_bursts_and_does_not_read_busy_on_its_quiet()
    {
        // A squelched receiver: near silence with no carrier (the sim's own quiet link noise), no hiss. The fix must not stop it finding bursts, nor make its quiet read busy.
        (SimChannel channel, SimNode a, SimNode b) = Pair(1, inline: true, open: false);
        channel.Run(6 * Second);
        SendFirst(a);
        channel.Run(40 * Second);
        b.Received.Should().NotBeEmpty("B decoded A's datagram on a quiet receiver");
        b.Identified.Should().NotBeEmpty("B decoded A's identification on a quiet receiver");
        List<(long Start, long End)> air = Air(channel);
        (long total, long longest) = FalseBusy(b, air, 5 * Second, 40 * Second);
        Hostile.Say($"squelched receiver: false busy {S(total)} s longest {S(longest)} s");
        (longest / (double)Second).Should().BeLessThan(LongestSpellSeconds);
    }

    public static IEnumerable<object[]> SeedData => Seeds.Select(s => new object[] { s });

}
