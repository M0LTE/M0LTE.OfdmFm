using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Story 2.2 of the link-tuneables design (packet-net/pdn-soundmodem#1036): the reply wait becomes the measured gap per neighbour, median and high over recent turns, never below the fixed constants, with time other
/// stations held the channel taken out.
/// <para>
/// The simulated peer models itself: when its host has decoded a datagram it answers at the origin burst's end plus the T2 the test names plus a decode time from the measured Pi 4 table of M0LTE.OfdmFm#71, and it
/// never reads the library's reply-wait figure. The figure under test is the one the origin burst carried, so the test would fail if the figure were still the worst-case decode estimate or ignored the peer's delay.
/// </para>
/// </summary>
public class MeasuredTurnRoundTests
{
    private const double Rate = 48000;
    private const int WarmUpSends = 8;
    private const int CountedSends = 40;

    /// <summary>The grid's seeds (30 unless SM_TURN_SEEDS says otherwise, for a smoke run) and its counted sends per seed (40 unless SM_TURN_SENDS says otherwise).</summary>
    private static int GridSeeds => int.TryParse(Environment.GetEnvironmentVariable("SM_TURN_SEEDS"), out int n) && n > 0 ? n : 30;

    private static int GridSends => int.TryParse(Environment.GetEnvironmentVariable("SM_TURN_SENDS"), out int n) && n > 0 ? n : CountedSends;

    /// <summary>The peer's receive time from a burst's end, per second of airtime: the Pi 4 figures of M0LTE.OfdmFm#71 (0.6.2), kept as a peer slower than the current measurement so that these tests still exercise a peer as slow as the old constants. Never the library's own figure.</summary>
    private static double MeasuredDecode(int format)
    {
        if (format == StandardFormats.FirstContact)
        {
            return 0.088;
        }

        return format switch
        {
            20 => 0.654,
            27 => 1.126,
            31 => 1.339,
            _ => StandardFormats.Rate(format) < 5.0 ? 0.267 : 1.339,
        };
    }

    private sealed record PeerReply(double WaitSeconds, double RawSeconds, double UpperSeconds, double TypicalSeconds, double ConstantSeconds, double LegacySeconds, bool Counted, double AirtimeSeconds = 0);

    /// <summary>
    /// A case of the grid: a peer host that waits <paramref name="t2"/> after its own decode, plus a seeded jitter of up to 0.2 s so the seeds really differ, before it answers, at the named priority, with or without a third station holding the channel. Gated; every seed is printed.
    /// The warm-up sends learn the peer; the counted send's replies are the grid.
    /// </summary>
    [Theory]
    [InlineData(0.0, true, false, 15, 0)]
    [InlineData(1.0, true, false, 60, 0)]
    [InlineData(3.0, true, false, 275, 0)]
    [InlineData(0.0, false, false, 15, 31)]
    [InlineData(1.0, false, false, 275, 416)] // the first-contact format: 192 in the first list
    [InlineData(3.0, false, false, 275, 0)]
    [InlineData(0.0, true, true, 60, 0)]
    [InlineData(1.0, true, true, 275, 0)]
    [InlineData(3.0, true, true, 15, 416)]
    [InlineData(0.0, false, true, 275, 0)]
    [InlineData(1.0, false, true, 60, 31)]
    [InlineData(3.0, false, true, 275, 0)]
    public void A_peer_answering_with_a_known_delay_stays_inside_the_measured_upper_figure(double t2, bool expedited, bool third, int length, int forcedFormat)
    {
        Hostile.Gate();
        SendPriority priority = expedited ? SendPriority.Expedited : SendPriority.Ordinary;
        int all = 0;
        int inside = 0;
        int legacyAll = 0;
        int legacyInside = 0;
        int firstAll = 0;
        int firstInside = 0;
        int warmAll = 0;
        int warmInside = 0;
        int coldAll = 0;
        int coldInside = 0;
        double highest = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        for (int seed = 1; seed <= GridSeeds; seed++)
        {
            // A real host's response varies by a fraction of a second; the seeded jitter makes every seed's turn-rounds really differ (the grid asserts that they do).
            var jitter = new Random((seed * 7919) + 31);
            List<PeerReply> replies = Run(seed, _ => t2 + (jitter.NextDouble() * 0.2), priority, third, length, GridSends, WarmUpSends, forcedFormat: forcedFormat);
            List<PeerReply> counted = replies.Where(r => r.Counted).ToList();
            int good = counted.Count(r => r.WaitSeconds <= r.UpperSeconds + 1e-9);
            List<PeerReply> cold = replies.Where(r => !r.Counted).ToList();
            int coldGood = cold.Count(r => r.WaitSeconds <= r.UpperSeconds + 1e-9);
            PeerReply? first = cold.FirstOrDefault();
            List<PeerReply> warm = cold.Skip(1).ToList();
            int warmGood = warm.Count(r => r.WaitSeconds <= r.UpperSeconds + 1e-9);
            int legacyGood = counted.Count(r => r.WaitSeconds <= r.LegacySeconds + 1e-9);
            all += counted.Count;
            inside += good;
            legacyAll += counted.Count;
            legacyInside += legacyGood;
            firstAll += first is null ? 0 : 1;
            firstInside += first is not null && first.WaitSeconds <= first.UpperSeconds + 1e-9 ? 1 : 0;
            warmAll += warm.Count;
            warmInside += warmGood;
            coldAll += cold.Count;
            coldInside += coldGood;
            highest = Math.Max(highest, counted.Select(r => r.UpperSeconds).DefaultIfEmpty(0).Max());
            double percent = counted.Count == 0 ? 100 : 100.0 * good / counted.Count;
            double coldPercent = cold.Count == 0 ? 100 : 100.0 * coldGood / cold.Count;
            double legacyPercent = counted.Count == 0 ? 100 : 100.0 * legacyGood / counted.Count;
            if (Environment.GetEnvironmentVariable("SM_TURN_TRACE") == "1")
            {
                foreach (PeerReply r in counted)
                {
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNTRACE t2={t2:F0} prio={priority} third={third} seed={seed} wait={r.WaitSeconds:F3} upper={r.UpperSeconds:F3} constant={r.ConstantSeconds:F3} legacy={r.LegacySeconds:F3} inside={r.WaitSeconds <= r.UpperSeconds + 1e-9}"));
                }
            }
            distinct.Add(string.Create(CultureInfo.InvariantCulture, $"{counted.Count}:{good}:{counted.Sum(r => r.WaitSeconds):F9}"));
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNROUND t2={t2:F0} prio={priority} third={third} len={length} forced={forcedFormat} seed={seed} inside={good} replies={counted.Count} percent={percent:F2} legacy_inside={legacyGood} legacy_percent={legacyPercent:F2} first_inside={(first is not null && first.WaitSeconds <= first.UpperSeconds + 1e-9 ? 1 : 0)} warmup_inside={warmGood} warmup_all={warm.Count} cold_inside={coldGood} all={replies.Count} cold_percent={coldPercent:F2} upper_high={highest:F3}"));
        }

        double total = all == 0 ? 0 : 100.0 * inside / all;
        double coldTotal = coldAll == 0 ? 0 : 100.0 * coldInside / coldAll;
        double legacyTotal = legacyAll == 0 ? 0 : 100.0 * legacyInside / legacyAll;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNROUND t2={t2:F0} prio={priority} third={third} len={length} forced={forcedFormat} total inside={inside} replies={all} percent={total:F2} legacy_inside={legacyInside} legacy_percent={legacyTotal:F2} first_inside={firstInside} first_all={firstAll} warmup_inside={warmInside} warmup_all={warmAll} cold_inside={coldInside} cold_all={coldAll} cold_percent={coldTotal:F2}"));
        all.Should().BeGreaterThan(0);
        if (GridSeeds > 1)
        {
            distinct.Count.Should().BeGreaterThan(1, "the seeds must really differ, or the grid proves nothing about chance");
        }
        total.Should().BeGreaterThanOrEqualTo(99.0, "at least 99 percent of replies that came start inside the upper figure, the agreed target");
        if (t2 >= 3.0 && !expedited && !third)
        {
            // The case the note on #1002 measured: an ordinary reply with a 3 s T2, the constant short once the format has climbed. The slow-format and third-party cases are reported instead: their constants cover the 3 s there.
            legacyTotal.Should().BeLessThan(99.0, "the 0.7.1 constant figure fails at a 3 s T2 on the quiet ordinary case; the measured figure is the reason for this story");
        }
    }

    /// <summary>The grid for a peer learned on short bursts and then sent long ones: every seed, every reply of the long bursts must carry at least the 1.2 constant for its own burst, and 99 percent must start inside the figure. Gated; every seed is printed.</summary>
    [Theory]
    [InlineData(0.0, true)]
    [InlineData(1.0, false)]
    [InlineData(3.0, true)]
    [InlineData(3.0, false)]
    public void A_peer_learned_on_short_bursts_stays_inside_the_figure_for_long_ones(double t2, bool expedited)
    {
        Hostile.Gate();
        SendPriority priority = expedited ? SendPriority.Expedited : SendPriority.Ordinary;
        int all = 0;
        int inside = 0;
        int belowFloor = 0;
        for (int seed = 1; seed <= GridSeeds; seed++)
        {
            var jitter = new Random((seed * 7919) + 31);
            List<PeerReply> replies = Run(seed, _ => t2 + (jitter.NextDouble() * 0.2), priority, third: false, length: 15, GridSends, WarmUpSends, lengthFor: cycle => cycle < WarmUpSends ? 15 : 275);
            List<PeerReply> counted = replies.Where(r => r.Counted).ToList();
            int good = counted.Count(r => r.WaitSeconds <= r.UpperSeconds + 1e-9);
            int low = counted.Count(r => r.UpperSeconds < r.LegacySeconds - 1e-9);
            all += counted.Count;
            inside += good;
            belowFloor += low;
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNSHORTLONG t2={t2:F0} prio={priority} seed={seed} inside={good} replies={counted.Count} below_floor={low}"));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNSHORTLONG t2={t2:F0} prio={priority} total inside={inside} replies={all} below_floor={belowFloor}"));
        all.Should().BeGreaterThan(0);
        belowFloor.Should().Be(0, "no figure is ever below the 1.2 constant for the burst sent");
        (100.0 * inside / all).Should().BeGreaterThanOrEqualTo(99.0);
    }

    /// <summary>A peer that answers 8 s after the burst raises the next burst's upper figure above the constant that covered only the 1 s T2: the measurement is used, and the test could fail without it.</summary>
    [Fact]
    public void A_peer_taking_eight_seconds_raises_the_next_figure()
    {
        List<PeerReply> replies = Run(seed: 3, _ => 8.0, SendPriority.Expedited, third: false, length: 15, sends: 3, warmUp: 0);
        replies.Should().HaveCountGreaterThanOrEqualTo(3);
        replies[0].UpperSeconds.Should().BeApproximately(replies[0].ConstantSeconds, 1e-9, "the first burst carried the per-format constant, which covers the 1 s T2 and not this peer");
        replies[1].UpperSeconds.Should().BeGreaterThan(7.5, "the second burst carried the upper figure raised by the measured 8 s turn-round");
        replies[1].UpperSeconds.Should().BeGreaterThan(replies[1].ConstantSeconds, "the figure is no longer the constant for the burst");
        replies[1].UpperSeconds.Should().BeGreaterThan(replies[0].UpperSeconds, "a slow peer must raise the figure");
        replies[1].TypicalSeconds.Should().BeGreaterThanOrEqualTo(7.5, "the median of one 8 s turn is 8 s, and it is the typical figure too");
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNRISES first_upper={replies[0].UpperSeconds:F3} next_upper={replies[1].UpperSeconds:F3} next_typical={replies[1].TypicalSeconds:F3}"));
    }

    /// <summary>Three fast turns, one late answer, then fast again: the high holds the late answer, so adding it never drives the figure down, and later fast turns keep it until sixteen newer turns have arrived.</summary>
    [Fact]
    public void A_late_answering_peer_never_drives_the_figure_down()
    {
        List<PeerReply> replies = Run(seed: 11, turn => turn == 3 ? 8.0 : 0.3, SendPriority.Expedited, third: false, length: 15, sends: 22, warmUp: 0);
        replies.Should().HaveCountGreaterThanOrEqualTo(21);
        double before = replies[3].UpperSeconds;
        replies[4].UpperSeconds.Should().BeGreaterThanOrEqualTo(before, "the late answer may only raise the high");
        replies[4].TypicalSeconds.Should().BeGreaterThanOrEqualTo(replies[3].TypicalSeconds, "the late answer may only raise the median");
        replies[5].UpperSeconds.Should().BeGreaterThanOrEqualTo(replies[4].UpperSeconds, "a fast answer after a late one keeps the late one in the recent window");
        replies[20].UpperSeconds.Should().BeLessThan(replies[4].UpperSeconds, "after sixteen further turns the late answer has left the window and the high falls back");
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNLATE before={before:F3} late={replies[4].UpperSeconds:F3} after_fast={replies[5].UpperSeconds:F3} aged={replies[20].UpperSeconds:F3}"));
    }

    /// <summary>A third party's eight seconds on the channel between the burst and the reply are not part of the turn-round: the measured figure is the fixed floor, not the raw 8 s gap.</summary>
    [Fact]
    public void Busy_time_is_not_counted_in_the_turn_round()
    {
        List<PeerReply> replies = Run(seed: 5, _ => 1.0, SendPriority.Expedited, third: false, length: 15, sends: 2, warmUp: 0, busyFor: 8.0);
        replies.Should().HaveCountGreaterThanOrEqualTo(2);
        replies[0].RawSeconds.Should().BeGreaterThan(7.5, "the reply itself was held by eight seconds of busy channel");
        replies[0].WaitSeconds.Should().BeLessThan(1.5, "with the busy time taken out the turn-round is a second or so");
        replies[1].UpperSeconds.Should().BeLessThan(4.5, "so the next upper figure is the fixed floor, not 8 s plus the constant");
        replies[1].UpperSeconds.Should().BeGreaterThanOrEqualTo(3.9, "and never below the fixed constants");
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNBUSY raw={replies[0].RawSeconds:F3} clear={replies[0].WaitSeconds:F3} next_upper={replies[1].UpperSeconds:F3}"));
    }

    /// <summary>The window keeps the latest sixteen turns; the median is their median and the high their largest. Adding a late turn cannot lower either, and a turn ages out only when sixteen newer ones have arrived.</summary>
    [Fact]
    public void The_window_is_sixteen_turns_and_its_median_and_high_are_what_the_figures_use()
    {
        var neighbour = new LinkNeighbour();
        foreach (double turn in new[] { 1.0, 2.0, 3.0, 4.0 })
        {
            neighbour.AddTurn(turn);
        }

        neighbour.TurnMedianSeconds.Should().Be(2.5);
        neighbour.TurnHighSeconds.Should().Be(4.0);
        neighbour.AddTurn(9.0);
        neighbour.TurnMedianSeconds.Should().Be(3.0);
        neighbour.TurnHighSeconds.Should().Be(9.0);
        for (int i = 0; i < 44; i++)
        {
            neighbour.AddTurn(1.0);
        }

        neighbour.TurnMedianSeconds.Should().Be(1.0, "after sixteen newer turns the old ones are gone");
        neighbour.TurnHighSeconds.Should().Be(1.0);
        neighbour.TurnCount.Should().Be(16);
    }

    /// <summary>
    /// The upper figure at first contact and after a fast peer has been learned, at the fastest format and the slowest, for a 275-byte burst: the constants of 0.7.0 at first contact, the measured turn-round
    /// afterwards. The peer's decode in this report is the measured slow-burst figure 0.267 per second of airtime (M0LTE.OfdmFm#71's 252-symbol low-rate case) and the dense-format 1.339 at format 31.
    /// </summary>
    [Fact]
    public void The_upper_figure_at_first_contact_and_after_a_fast_peer_at_the_fastest_and_slowest_format()
    {
        foreach ((int format, double decodeFactor) in new[] { (31, 1.339), (StandardFormats.FirstContact, 0.267) })
        {
            (double first, double learned, double firstLink, double learnedLink, double legacy) = FastPeerReport(format, decodeFactor);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNFIG format={format} first_upper={first:F3} learned_upper={learned:F3} first_link={firstLink:F3} learned_link={learnedLink:F3} legacy_upper={legacy:F3}"));
            learned.Should().BeGreaterThanOrEqualTo(3.993 - 1e-9, "the measured figure is never below the fixed upper constant");
            learned.Should().BeGreaterThanOrEqualTo(first - 1e-9, "the measured figure is never below the 1.2 constant for the burst sent");
            first.Should().BeApproximately(legacy, 1e-9, "before anything is measured the figure is the 0.7.x constant for the burst sent, at every format");
        }
    }

    private static (double First, double Learned, double FirstLink, double LearnedLink, double Legacy) FastPeerReport(int format, double decodeFactor)
    {
        var rig = new SimRig(2, seed: 7, gain: 1.0, queries: false);
        foreach (Station s in rig.Stations)
        {
            s.ProbesSuspended = true; // the first burst would carry one and the second not, and it is the two bursts' figures that are compared
        }

        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        var transmitted = new List<TransmittedEvent>();
        var links = new List<LinkStateEvent>();
        var answered = new List<long>();
        long nextTag = 20000;
        a.Station.Transmitted += e =>
        {
            // Only the two data bursts the test sends: a burst of the station's own (a report, say) is not one of them.
            if (e.Tag.Value is 300 or 301)
            {
                transmitted.Add(e);
            }
        };
        a.Station.LinkState += e =>
        {
            if (e.Address == SimRig.Address(2))
            {
                links.Add(e);
            }
        };
        b.Station.Received += e =>
        {
            if (e.Protocol != LinkProtocol.Ax25Frame || e.From?.Key != SimRig.Address(1).Key)
            {
                return;
            }

            TransmittedEvent origin = a.Transmitted.Last(t => t.Event.Address == SimRig.Address(2)).Event;
            long tag = nextTag++;
            long at = (long)((origin.TimeOutSeconds + (decodeFactor * origin.AirtimeSeconds)) * Rate);
            rig.Channel.ScheduleAt(Math.Max(at, b.Station.SampleCount), () => b.Station.Send(SimRig.Datagram((int)tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false, SendPriority.Ordinary));
            answered.Add(tag);
        };

        rig.RunTo(6);
        for (int i = 0; i < 2; i++)
        {
            a.Station.Adaptation.HeardReport(2, format, failed: false, now: a.Station.Seconds);
            int before = transmitted.Count;
            a.Station.Send(SimRig.Datagram(300 + i, 275), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(300 + i), reportWanted: false).Should().Be(SendResult.Accepted);
            double deadline = a.Station.Seconds + 40;
            while (transmitted.Count == before && a.Station.Seconds < deadline)
            {
                rig.Run(1);
            }

            if (i == 0)
            {
                // Wait for the peer's answer to the first burst before the second, so the second figure is the learned one.
                double replyDeadline = a.Station.Seconds + 30;
                while (!b.Transmitted.Any(t => answered.Contains(t.Event.Tag.Value)) && a.Station.Seconds < replyDeadline)
                {
                    rig.Run(1);
                }
            }
        }

        transmitted.Should().HaveCountGreaterThanOrEqualTo(2);
        links.Should().NotBeEmpty();
        TransmittedEvent firstBurst = transmitted[0];
        TransmittedEvent secondBurst = transmitted[1];
        LinkStateEvent firstState = links.First();
        LinkStateEvent lastState = links.Last();
        return (firstBurst.ReplyWaitUpperSeconds, secondBurst.ReplyWaitUpperSeconds,
            firstState.ReplyWaitUpperSeconds!.Value, lastState.ReplyWaitUpperSeconds!.Value, ReplyWait.Upper(firstBurst.AirtimeSeconds));
    }

    /// <summary>
    /// One lost reply must not raise the figure. The peer ignores the first datagram (its reply is lost), the host retries 5 s after the first burst and the peer answers the retry promptly. The gap from the first burst to that
    /// reply holds the whole lost cycle, so it is not a turn-round: the next burst's upper figure is the 1.2 constant for that burst, exactly.
    /// </summary>
    [Fact]
    public void One_lost_reply_does_not_raise_the_figure()
    {
        List<TransmittedEvent> sent = RetryScenario(lostFirst: true, retryAfter: 5.0, peerDelay: 0.3);
        sent.Should().HaveCountGreaterThanOrEqualTo(3);
        (sent[1].TimeOutSeconds - sent[0].TimeOutSeconds).Should().BeGreaterThan(4.5, "the retry left after the lost cycle");
        sent[2].ReplyWaitUpperSeconds.Should().BeApproximately(3.993 + (1.40 * sent[2].AirtimeSeconds), 2e-3, "the figure is the 1.2 constant for the burst sent: the lost cycle was not learned");
        sent[2].ReplyWaitTypicalSeconds.Should().BeApproximately(1.607 + (1.40 * sent[2].AirtimeSeconds), 2e-3);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"TURNLOST retry_gap={sent[1].TimeOutSeconds - sent[0].TimeOutSeconds:F3} next_upper={sent[2].ReplyWaitUpperSeconds:F3}"));
    }

    /// <summary>A reply that comes after a retry may answer either burst, so its gap is not measured: a peer slower than the retry leaves the figure on the constant rather than on a gap that could be a lost cycle.</summary>
    [Fact]
    public void A_reply_after_a_retry_is_not_measured()
    {
        List<TransmittedEvent> sent = RetryScenario(lostFirst: false, retryAfter: 3.0, peerDelay: 8.0);
        sent.Should().HaveCountGreaterThanOrEqualTo(3);
        sent[2].ReplyWaitUpperSeconds.Should().BeApproximately(3.993 + (1.40 * sent[2].AirtimeSeconds), 2e-3);
    }

    private static List<TransmittedEvent> RetryScenario(bool lostFirst, double retryAfter, double peerDelay)
    {
        var rig = new SimRig(2, seed: 13, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        var sent = new List<TransmittedEvent>();
        var replies = new List<long>();
        a.Station.Transmitted += e => sent.Add(e);
        long nextTag = 10000;
        int received = 0;
        b.Station.Received += e =>
        {
            if (e.Protocol != LinkProtocol.Ax25Frame || e.From?.Key != SimRig.Address(1).Key)
            {
                return;
            }

            if (lostFirst && received++ == 0)
            {
                return;
            }

            TransmittedEvent origin = a.Transmitted.Last(t => t.Event.Address == SimRig.Address(2)).Event;
            long tag = nextTag++;
            replies.Add(tag);
            long at = (long)((origin.TimeOutSeconds + peerDelay + (1.339 * origin.AirtimeSeconds)) * Rate);
            rig.Channel.ScheduleAt(Math.Max(at, b.Station.SampleCount), () => b.Station.Send(SimRig.Datagram((int)tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false, SendPriority.Expedited));
        };

        rig.RunTo(6);
        a.Station.Send(SimRig.Datagram(1, 15), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(1), reportWanted: false).Should().Be(SendResult.Accepted);
        double deadline = a.Station.Seconds + 30;
        while (sent.Count == 0 && a.Station.Seconds < deadline)
        {
            rig.Run(0.1);
        }

        sent.Should().NotBeEmpty();
        long retryAt = (long)((sent[0].TimeOutSeconds + retryAfter) * Rate);
        rig.Channel.ScheduleAt(retryAt, () => a.Station.Send(SimRig.Datagram(2, 15), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(2), reportWanted: false));

        double replyDeadline = a.Station.Seconds + 40;
        while (!b.Transmitted.Any(t => t.Event.Tag.Value == 10000) && a.Station.Seconds < replyDeadline)
        {
            rig.Run(0.1);
        }

        b.Transmitted.Should().Contain(t => t.Event.Tag.Value == 10000, "the peer answered");
        rig.Run(3);
        a.Station.Send(SimRig.Datagram(3, 15), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(3), reportWanted: false).Should().Be(SendResult.Accepted);
        deadline = a.Station.Seconds + 40;
        while (sent.Count < 3 && a.Station.Seconds < deadline)
        {
            rig.Run(0.1);
        }

        return sent;
    }

    /// <summary>
    /// A burst from the neighbour that started before this station's burst ended, or sooner after it than the peer could have decoded the payload and keyed a first slot, is not an answer: the turn stays open for the real one.
    /// The peer here sends an unrelated datagram the moment the host's long burst ends (long before its decode could be done) and answers the burst at its decode time plus 0.3 s. The real reply must still be measured.
    /// </summary>
    [Fact]
    public void A_burst_too_soon_after_ours_leaves_the_turn_open_for_the_real_reply()
    {
        var rig = new SimRig(2, seed: 21, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        a.Station.Adaptation.HeardReport(2, FirstList.Old(192), failed: false, now: 6);
        bool queued = false;
        TransmittedEvent? origin = null;
        a.Station.Transmitted += e =>
        {
            if (e.Tag.Value != 1 || queued)
            {
                return;
            }

            queued = true;
            origin = e;
            long endAt = (long)(e.TimeOutSeconds * Rate);
            rig.Channel.ScheduleAt(endAt, () => b.Station.Send(SimRig.Datagram(7001, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(7001), reportWanted: false, SendPriority.Expedited));
            long realAt = (long)((e.TimeOutSeconds + (1.339 * e.AirtimeSeconds) + 0.3) * Rate);
            rig.Channel.ScheduleAt(realAt, () => b.Station.Send(SimRig.Datagram(7002, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(7002), reportWanted: false, SendPriority.Expedited));
        };

        rig.RunTo(6);
        a.Station.Send(SimRig.Datagram(1, 275), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(1), reportWanted: false).Should().Be(SendResult.Accepted);
        double deadline = a.Station.Seconds + 60;
        while (a.Station.Seconds < deadline && !b.Transmitted.Any(t => t.Event.Tag.Value == 7002))
        {
            rig.Run(0.25);
        }

        origin.Should().NotBeNull();
        b.Transmitted.Should().Contain(t => t.Event.Tag.Value == 7001).And.Contain(t => t.Event.Tag.Value == 7002);
        TransmittedEvent early = b.Transmitted.First(t => t.Event.Tag.Value == 7001).Event;
        (early.TimeOutSeconds - early.AirtimeSeconds - origin!.Value.TimeOutSeconds).Should().BeLessThan(1.339 * origin.Value.AirtimeSeconds, "the first burst really was too soon to answer the long one");
        rig.Run(3);
        a.Station.Adaptation.TryGetNeighbour(2, out LinkNeighbour? neighbour).Should().BeTrue();
        neighbour!.TurnCount.Should().Be(1, "the early burst left the turn open and the real reply was measured");
    }

    /// <summary>
    /// A peer slow enough to sit above the constants (it answers 18 s after its decode) is learned on short bursts at the slowest format and then sent a long one: the figure for the long burst carries the long burst's own decode,
    /// so it is larger than the short burst's by the per-format decode difference (0.21 per second of airtime at that format, written here, not read from the code under test). With the figure on the constants the difference would be
    /// 1.40 per second, and with the carry-over broken it would be nothing, so the test fails either way.
    /// </summary>
    [Fact]
    public void A_peer_learned_on_short_bursts_then_sent_a_long_one_gets_a_figure_with_the_long_bursts_decode()
    {
        List<PeerReply> replies = Run(seed: 3, _ => 18.0, SendPriority.Expedited, third: false, length: 15, sends: 3, warmUp: 8, forcedFormat: FirstList.Old(192), lengthFor: cycle => cycle < 8 ? 15 : 275);
        replies.Should().HaveCountGreaterThanOrEqualTo(10);
        // The station may move off the forced format between sends; the pair compared is the last long burst and the last short one that was also sent at the slowest format (a burst of 1 to 3 s of airtime, against 9 s or more for the long one).
        PeerReply firstLong = replies.Last(r => r.AirtimeSeconds > 5);
        PeerReply lastShort = replies.Last(r => r.AirtimeSeconds is > 1.0 and < 3.0);
        firstLong.AirtimeSeconds.Should().BeGreaterThan(lastShort.AirtimeSeconds + 1.0, "the second burst is the long one");
        lastShort.UpperSeconds.Should().BeGreaterThan(3.993 + (1.40 * lastShort.AirtimeSeconds) + 5, "the short burst's figure is the learned one, above the constants");
        firstLong.UpperSeconds.Should().BeGreaterThan(3.993 + (1.40 * firstLong.AirtimeSeconds) + 0.5, "so is the long burst's");
        double decodeDifference = 0.21 * (firstLong.AirtimeSeconds - lastShort.AirtimeSeconds);
        (firstLong.UpperSeconds - lastShort.UpperSeconds).Should().BeApproximately(decodeDifference, 0.1, "the long burst's figure carries the long burst's decode over the learned excess");
        (firstLong.TypicalSeconds - lastShort.TypicalSeconds).Should().BeApproximately(decodeDifference, 0.1, "the median of the turns moves a little when the long burst's own turn joins it");
    }

    /// <summary>The turn-round window uses the timed neighbour lookup, so a station unheard for ten minutes starts a new window rather than carrying turns from before the silence.</summary>
    [Fact]
    public void Ten_minutes_of_silence_starts_a_new_turn_round_window()
    {
        var link = new LinkAdaptation(1);
        link.HeardReport(2, 31, failed: false, now: 100);
        link.NoteTurnRound(2, 1.0, now: 110);
        link.TryGetNeighbour(2, out LinkNeighbour? neighbour);
        neighbour!.TurnCount.Should().Be(1);
        link.NoteTurnRound(2, 2.0, now: 500);
        neighbour.TurnCount.Should().Be(2, "inside ten minutes the turns accumulate");
        link.HeardReport(2, 31, failed: false, now: 500);
        link.NoteTurnRound(2, 3.0, now: 1200);
        link.TryGetNeighbour(2, out neighbour);
        neighbour!.TurnCount.Should().Be(1, "ten minutes after the last hearing, the old turns are gone");
        neighbour.TurnMedianSeconds.Should().Be(3.0);
    }

    /// <summary>
    /// One run of <paramref name="warmUp"/> sends to learn the peer and <paramref name="sends"/> counted sends of <paramref name="length"/> bytes away from station 1 at <paramref name="priority"/>, one at a time
    /// (so no turn is superseded by the next burst). The peer answers each decoded datagram at the origin burst's end plus <paramref name="delayForTurn"/> plus its own measured decode. <paramref name="third"/> adds
    /// a third party holding the channel for 2 s after each of station 1's bursts (the host's carrier indication), so the peer loses its straight-on turn and pays the clear wait; collisions are not modelled. <paramref name="busyFor"/> holds the channel with the host's carrier indication for that many seconds after
    /// the first burst instead (a third party the test controls exactly).
    /// </summary>
    private static List<PeerReply> Run(int seed, Func<int, double> delayForTurn, SendPriority priority, bool third, int length, int sends, int warmUp, double busyFor = 0, int forcedFormat = 0, Func<int, int>? lengthFor = null)
    {
        var rig = new SimRig(2, seed: seed, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        var sentBursts = new Dictionary<long, TransmittedEvent>();
        var deferred = new Dictionary<long, (long Tag, double Delay, bool Counted)>();
        var origins = new Dictionary<long, (TransmittedEvent Event, bool Counted)>();
        var replies = new List<PeerReply>();
        var holds = new List<(double Start, double End)>();
        long nextTag = 10000;
        int turn = 0;
        bool busySet = false;

        void ScheduleReply(TransmittedEvent origin, long tag, double delay, bool counted)
        {
            origins[tag] = (origin, counted);
            double due = origin.TimeOutSeconds + delay + (MeasuredDecode(origin.Format!.Value) * origin.AirtimeSeconds);
            long at = Math.Max(b.Station.SampleCount, (long)(due * Rate));
            rig.Channel.ScheduleAt(at, () => b.Station.Send(SimRig.Datagram((int)tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false, priority));
            if (busyFor > 0 && !busySet)
            {
                busySet = true;

                // After station 1's own tail: busy that begins inside it is station 1's own time and is not counted (station 2 now hears the burst within that tail).
                long busyAt = Math.Max(b.Station.SampleCount, (long)(origin.TimeOutSeconds * Rate) + ChannelAccess.OwnTail);
                holds.Add((busyAt / Rate, (busyAt + (long)(busyFor * Rate)) / Rate));
                rig.Channel.ScheduleAt(busyAt, () =>
                {
                    a.Station.SetExternalBusy(true);
                    b.Station.SetExternalBusy(true);
                });
                rig.Channel.ScheduleAt(busyAt + (long)(busyFor * Rate), () =>
                {
                    a.Station.SetExternalBusy(false);
                    b.Station.SetExternalBusy(false);
                });
            }

            if (third)
            {
                // A third party holds the channel for about 2 s after this burst (a seeded variation so the seeds differ): the peer loses its straight-on turn and pays the clear wait and a slot again, the case the note on #1002 describes.
                double hold = 2.0 + (((turn * 7919) + (seed * 104729)) % 1000 / 1000.0 * 0.3);
                long busyAt = Math.Max(b.Station.SampleCount, (long)(origin.TimeOutSeconds * Rate));
                holds.Add((busyAt / Rate, (busyAt + (long)(hold * Rate)) / Rate));
                rig.Channel.ScheduleAt(busyAt, () =>
                {
                    a.Station.SetExternalBusy(true);
                    b.Station.SetExternalBusy(true);
                });
                rig.Channel.ScheduleAt(busyAt + (long)(hold * Rate), () =>
                {
                    a.Station.SetExternalBusy(false);
                    b.Station.SetExternalBusy(false);
                });
            }
        }

        a.Station.Transmitted += e =>
        {
            sentBursts[e.Tag.Value] = e;
            if (deferred.Remove(e.Tag.Value, out (long Tag, double Delay, bool Counted) d))
            {
                ScheduleReply(e, d.Tag, d.Delay, d.Counted);
            }
        };

        b.Station.Received += e =>
        {
            if (e.Protocol != LinkProtocol.Ax25Frame || e.From?.Key != SimRig.Address(1).Key || e.Datagram.Length == 0)
            {
                return;
            }

            // The datagram from station 1 carries its tag; the origin is the burst that tag was sent in, which the audio may report after this handed the payload up.
            int low = ((e.Datagram.Span[0] - 5) * 241) & 0xFF;
            long tag = 100 + ((low - 100 + 256) % 256);
            bool counted = (tag - 100) >= warmUp;
            double delay = delayForTurn(turn++);
            long replyTag = nextTag++;
            if (sentBursts.TryGetValue(tag, out TransmittedEvent origin))
            {
                ScheduleReply(origin, replyTag, delay, counted);
            }
            else
            {
                deferred[tag] = (replyTag, delay, counted);
            }
        };

        b.Station.Transmitted += e =>
        {
            if (!origins.Remove(e.Tag.Value, out (TransmittedEvent Event, bool Counted) origin))
            {
                return;
            }

            double start = e.TimeOutSeconds - e.AirtimeSeconds;
            double raw = start - origin.Event.TimeOutSeconds;
            double busy = BusyFromAir(rig, holds, origin.Event.TimeOutSeconds, start);
            replies.Add(new PeerReply(raw - busy, raw, origin.Event.ReplyWaitUpperSeconds, origin.Event.ReplyWaitTypicalSeconds,
                ReplyWait.Upper(origin.Event.AirtimeSeconds), ReplyWait.Upper(origin.Event.AirtimeSeconds), origin.Counted, origin.Event.AirtimeSeconds));
        };

        rig.RunTo(6);
        for (int cycle = 0; cycle < warmUp + sends; cycle++)
        {
            int before = replies.Count;
            int attempts = 0;
            if (forcedFormat != 0)
            {
                a.Station.Adaptation.HeardReport(2, forcedFormat, failed: false, now: a.Station.Seconds);
            }

            // The format is named on the datagram as well: the burst is built after the peer's last reply has been heard, and that reply's report would move the forced format first (M0LTE.OfdmFm#106).
            while (a.Station.Send(SimRig.Datagram(100 + cycle, lengthFor?.Invoke(cycle) ?? length), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(100 + cycle), reportWanted: false, SendPriority.Ordinary, forcedFormat != 0 ? forcedFormat : null) != SendResult.Accepted)
            {
                rig.Run(1);
                attempts++;
                if (attempts > 30)
                {
                    break;
                }
            }

            if (attempts > 30)
            {
                break;
            }

            double deadline = a.Station.Seconds + 45;
            while (replies.Count == before && a.Station.Seconds < deadline)
            {
                rig.Run(0.25);
            }
        }

        return replies;
    }

    /// <summary>The busy time from the simulated air within [from, to], seconds: every transmission of every node and every third-party hold the test scheduled, not the station's own ChannelBusy events.</summary>
    private static double BusyFromAir(SimRig rig, List<(double Start, double End)> holds, double from, double to)
    {
        double total = 0;
        foreach (SimNode n in rig.Nodes)
        {
            foreach (SimTransmission t in n.Transmissions)
            {
                double began = t.Start / Rate;
                double ended = (t.Start + t.Length) / Rate;
                total += Math.Max(0, Math.Min(to, ended) - Math.Max(from, began));
            }
        }

        foreach ((double began, double ended) in holds)
        {
            total += Math.Max(0, Math.Min(to, ended) - Math.Max(from, began));
        }

        return total;
    }

}
