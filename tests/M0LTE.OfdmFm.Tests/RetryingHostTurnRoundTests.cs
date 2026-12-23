using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Story 2.2 with a host that really retries: its timer is the upper figure the burst carried plus the airtime of an acknowledgement, and when it expires the host sends the datagram again. A peer whose T2 puts its answer after
/// that timer is retried against every time until the figure covers it. A turn with a retry is measured when the reply could not have answered the retry, so the figure rises to cover the peer and the retries stop.
/// Gated; every seed is printed, and only what holds on every seed is asserted.
/// </summary>
public class RetryingHostTurnRoundTests
{
    private const double Rate = 48000;
    private const int WarmUpCycles = 8;
    private const int CountedCycles = 40;
    private const int MaxRetries = 3;

    private static int Seeds => int.TryParse(Environment.GetEnvironmentVariable("SM_TURN_SEEDS"), out int n) && n > 0 ? n : 30;

    /// <summary>The peer's decode per second of airtime, the Pi 4 figures of 0.6.2 (the densest format 1.339, a slow one 0.267), kept as a peer slower than the current measurement. Not the library's figure.</summary>
    private static double PeerDecode(int format) => format == FirstList.Old(192) ? 0.267 : 1.339;

    internal sealed record Cycle(int Retries, double Upper, double Typical, double Airtime, double ReplyWait, bool Answered);

    /// <summary>
    /// A peer whose answer always starts after the host's timer (its figure is the constant, 4.398 s at the densest format, and the peer takes about 4.5 s): the host retries the first turn. The reply began before the retry ended, so it cannot answer the retry: it is measured from the original burst, the figure rises to cover the peer and the retries mostly stop. Ungated, one seed, no real time.
    /// </summary>
    [Fact]
    public void A_host_that_retries_every_turn_learns_a_peer_that_answers_after_its_timer()
    {
        var jitter = new Random(5);
        List<Cycle> cycles = Run(1, () => 4.0 + (jitter.NextDouble() * 0.2), SendPriority.Ordinary, 31, cyclesToRun: 12);
        cycles.Should().HaveCount(12);
        cycles.Should().OnlyContain(c => c.Answered);
        cycles[0].Retries.Should().BeGreaterThan(0, "the constant is shorter than the peer, so the first turn is retried");
        cycles[0].Upper.Should().BeApproximately(3.905 + (1.40 * cycles[0].Airtime), 2e-3);
        cycles.Skip(4).Sum(c => c.Retries).Should().BeLessThanOrEqualTo(3, "once the figure covers the peer the host mostly stops retrying: only the odd reply that lands after the timer is retried");
        cycles[^1].Upper.Should().BeGreaterThan(cycles[0].Upper + 1.0, "the figure rose to cover the peer");
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYLEARN retries={string.Join(",", cycles.Select(c => c.Retries))} upper={string.Join(",", cycles.Select(c => c.Upper.ToString("F2", CultureInfo.InvariantCulture)))}"));
    }

    /// <summary>
    /// The original is lost (the peer never hears it) and the peer, which decodes far faster than the Pi 4 estimate (a tenth of 1.339 per second, and no T2: an AX.25 poll is answered at once), answers the retry quickly. The reply
    /// is to the retry, so the gap from the original is a lost cycle and must not be learned: the next figure is the constant, not inflated. Ungated, one seed, no real time.
    /// </summary>
    [Fact]
    public void A_fast_peer_answering_the_retry_after_a_lost_original_does_not_inflate_the_figure()
    {
        List<Cycle> cycles = Run(1, () => 0.0, SendPriority.Ordinary, 31, cyclesToRun: 8, loseOriginal: true, peerDecodeFactor: 0.134);
        cycles.Should().HaveCount(8);
        cycles.Should().OnlyContain(c => c.Answered && c.Retries >= 1, "every original was lost, so every turn was retried and answered");
        cycles.Should().OnlyContain(c => Math.Abs(c.Upper - (3.905 + (1.40 * c.Airtime))) < 2e-3, "the lost cycle was not learned: every figure is the constant for its burst");
    }

    /// <summary>The lost original and the fast peer, over every seed, at both format extremes: the figure is the constant for its burst on every seed and every turn. Gated; every seed is printed.</summary>
    [Theory]
    [InlineData(31)]
    [InlineData(416)] // the first-contact format: 192 in the first list
    public void A_lost_original_and_a_fast_peer_never_inflate_the_figure(int format)
    {
        Hostile.Gate();
        int cyclesTotal = 0;
        int inflated = 0;
        int retried = 0;
        double highest = 0;
        for (int seed = 1; seed <= Seeds; seed++)
        {
            List<Cycle> cycles = Run(seed, () => 0.0, SendPriority.Ordinary, format, cyclesToRun: 12, loseOriginal: true, peerDecodeFactor: 0.1 * PeerDecode(format));
            int bad = cycles.Count(c => c.Upper > (3.905 + (1.40 * c.Airtime)) + 2e-3);
            cyclesTotal += cycles.Count;
            inflated += bad;
            retried += cycles.Count(c => c.Retries >= 1);
            highest = Math.Max(highest, cycles.Select(c => c.Upper - (3.905 + (1.40 * c.Airtime))).DefaultIfEmpty(0).Max());
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYLOST format={format} seed={seed} cycles={cycles.Count} inflated={bad} retried={cycles.Count(c => c.Retries >= 1)} answered={cycles.Count(c => c.Answered)}"));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYLOST format={format} total cycles={cyclesTotal} inflated={inflated} retried={retried} highest_excess_over_constant={highest:F3}"));
        cyclesTotal.Should().BeGreaterThan(0);
        retried.Should().Be(cyclesTotal, "every original was lost");
        inflated.Should().Be(0, "no figure rose above the constant for its burst, on any seed");
    }

    [Theory]
    [InlineData(1.0, true, 31)]
    [InlineData(3.0, true, 31)]
    [InlineData(1.0, false, 31)]
    [InlineData(3.0, false, 31)]
    [InlineData(1.0, true, 416)] // the first-contact format: 192 in the first list
    [InlineData(3.0, true, 416)]
    [InlineData(1.0, false, 416)]
    [InlineData(3.0, false, 416)]
    public void A_retrying_host_learns_a_slow_peer_and_stops_retrying(double t2, bool expedited, int format)
    {
        Hostile.Gate();
        SendPriority priority = expedited ? SendPriority.Expedited : SendPriority.Ordinary;
        if (Environment.GetEnvironmentVariable("SM_RETRY_ONLY") is { Length: > 0 } only && only != string.Create(CultureInfo.InvariantCulture, $"{t2:F0},{priority},{format}"))
        {
            return;
        }

        int warmRetries = 0;
        int warmCycles = 0;
        int countedRetries = 0;
        int countedCycles = 0;
        int unanswered = 0;
        int belowConstant = 0;
        double warmUpper = 0;
        double countedUpper = 0;
        double maxWait = 0;
        int countedOver = 0;
        for (int seed = 1; seed <= Seeds; seed++)
        {
            var jitter = new Random((seed * 7919) + 31);
            List<Cycle> cycles = Run(seed, () => t2 + (jitter.NextDouble() * 0.2), priority, format);
            List<Cycle> warm = cycles.Take(WarmUpCycles).ToList();
            List<Cycle> counted = cycles.Skip(WarmUpCycles).ToList();
            int wr = warm.Sum(c => c.Retries);
            int cr = counted.Sum(c => c.Retries);
            warmRetries += wr;
            warmCycles += warm.Count;
            countedRetries += cr;
            countedCycles += counted.Count;
            unanswered += cycles.Count(c => !c.Answered);
            belowConstant += cycles.Count(c => c.Upper < 3.905 + (1.40 * c.Airtime) - 1e-9);
            warmUpper += warm.Sum(c => c.Upper);
            countedUpper += counted.Sum(c => c.Upper);
            maxWait = Math.Max(maxWait, counted.Select(c => c.ReplyWait).DefaultIfEmpty(0).Max());
            countedOver += counted.Count(c => c.ReplyWait > c.Upper + 1e-9);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYGRID t2={t2:F0} prio={priority} format={format} seed={seed} warm_retries={wr}/{warm.Count} counted_retries={cr}/{counted.Count} first_upper={cycles[0].Upper:F3} last_upper={cycles[^1].Upper:F3} constant={3.905 + (1.40 * cycles[0].Airtime):F3}"));
        }

        double warmRate = warmCycles == 0 ? 0 : (double)warmRetries / warmCycles;
        double countedRate = countedCycles == 0 ? 0 : (double)countedRetries / countedCycles;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYGRID t2={t2:F0} prio={priority} format={format} total warm_retries={warmRetries}/{warmCycles} counted_retries={countedRetries}/{countedCycles} warm_mean_upper={warmUpper / Math.Max(1, warmCycles):F3} counted_mean_upper={countedUpper / Math.Max(1, countedCycles):F3} longest_wait={maxWait:F3} counted_wait_over_upper={countedOver} unanswered={unanswered} below_constant={belowConstant}"));
        countedCycles.Should().BeGreaterThan(0);
        unanswered.Should().Be(0, "every datagram is answered in the end, on every seed");
        belowConstant.Should().Be(0, "no figure is ever below the constant for its burst");
        countedRate.Should().BeLessThanOrEqualTo(warmRate + 1e-9, "retries never rise after learning");
        if (t2 >= 3.0 && !expedited && format == 31)
        {
            // The case the final review found: the 3 s peer answers after the host's timer at the densest format, so the host retries until the figure has learned the peer.
            warmRetries.Should().BeGreaterThan(0, "the constant is too short for this peer, so the host retries while it learns");
            countedRate.Should().BeLessThan(warmRate, "the retries fall once the figure covers the peer");
            (countedUpper / countedCycles).Should().BeGreaterThan(3.905 + (1.40 * 0.352) + 0.5, "the figure rose above the constant to cover the peer");
        }
    }

    internal static List<Cycle> Run(int seed, Func<double> delay, SendPriority priority, int format, int cyclesToRun = WarmUpCycles + CountedCycles, bool loseOriginal = false, double peerDecodeFactor = -1)
    {
        var rig = new SimRig(2, seed: seed, gain: 1.0, queries: false);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.Channel.Link(a, b).Gain = 1.0;
        rig.Channel.Link(b, a).Gain = 1.0;
        var sentBursts = new Dictionary<long, TransmittedEvent>();
        var deferred = new Dictionary<long, (int Cycle, double Delay)>();
        var replyOrigin = new Dictionary<long, TransmittedEvent>();
        long nextTag = 10000;
        double ack = 1.0;
        bool got = false;

        void ScheduleReply(TransmittedEvent origin, int cycle, double d)
        {
            long tag = nextTag++;
            replyOrigin[tag] = origin;
            double due = origin.TimeOutSeconds + d + ((peerDecodeFactor >= 0 ? peerDecodeFactor : PeerDecode(format)) * origin.AirtimeSeconds);
            long at = Math.Max(b.Station.SampleCount, (long)(due * Rate));
            rig.Channel.ScheduleAt(at, () => b.Station.Send(SimRig.Datagram((int)tag, 15), SimRig.Address(1), SimRig.Address(2), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false, priority));
        }

        a.Station.Transmitted += e =>
        {
            sentBursts[e.Tag.Value] = e;
            if (deferred.Remove(e.Tag.Value, out (int Cycle, double Delay) d))
            {
                ScheduleReply(e, d.Cycle, d.Delay);
            }
        };

        b.Station.Transmitted += e =>
        {
            if (replyOrigin.ContainsKey(e.Tag.Value))
            {
                ack = e.AirtimeSeconds;
            }
        };

        a.Station.Received += e =>
        {
            if (e.Protocol == LinkProtocol.Ax25Frame && e.From?.Key == SimRig.Address(2).Key)
            {
                got = true;
            }
        };

        b.Station.Received += e =>
        {
            if (e.Protocol != LinkProtocol.Ax25Frame || e.From?.Key != SimRig.Address(1).Key || e.Datagram.Length == 0)
            {
                return;
            }

            int low = ((e.Datagram.Span[0] - 5) * 241) & 0xFF;
            long tag = 100 + ((low - 100 + 256) % 256);
            int cycle = (int)(tag < 200 ? tag - 100 : tag - 200);
            if (loseOriginal && tag < 200)
            {
                return;
            }

            double d = delay();
            if (sentBursts.TryGetValue(tag, out TransmittedEvent origin))
            {
                ScheduleReply(origin, cycle, d);
            }
            else
            {
                deferred[tag] = (cycle, d);
            }
        };

        var results = new List<Cycle>();
        rig.RunTo(6);
        for (int cycle = 0; cycle < cyclesToRun; cycle++)
        {
            got = false;
            a.Station.Adaptation.HeardReport(2, format, failed: false, now: a.Station.Seconds);
            var tags = new List<long>();
            bool Send(long tag)
            {
                for (int attempts = 0; attempts < 30; attempts++)
                {
                    if (a.Station.Send(SimRig.Datagram((int)tag, 275), SimRig.Address(2), SimRig.Address(1), LinkProtocol.Ax25Frame, new HostTag(tag), reportWanted: false) == SendResult.Accepted)
                    {
                        tags.Add(tag);
                        return true;
                    }

                    rig.Run(1);
                }

                return false;
            }

            if (!Send(100 + cycle))
            {
                break;
            }

            int retries = 0;
            double deadline = a.Station.Seconds + 150;
            while (!got && a.Station.Seconds < deadline)
            {
                rig.Run(0.1);
                if (got || tags.Count == 0 || !tags.All(t => sentBursts.ContainsKey(t)))
                {
                    continue;
                }

                TransmittedEvent last = sentBursts[tags[^1]];
                double t1 = last.TimeOutSeconds + last.ReplyWaitUpperSeconds + ack;
                if (a.Station.Seconds >= t1 && retries < MaxRetries)
                {
                    retries++;
                    bool ok = Send(200 + cycle);
                    if (Environment.GetEnvironmentVariable("SM_TURN_TRACE") == "1")
                    {
                        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYSEND seed={seed} cycle={cycle} now={a.Station.Seconds:F2} t1={t1:F2} ok={ok} tags={tags.Count}"));
                    }
                }
            }

            TransmittedEvent first = sentBursts.TryGetValue(100 + cycle, out TransmittedEvent f) ? f : default;
            if (Environment.GetEnvironmentVariable("SM_TURN_TRACE") == "1")
            {
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RETRYTRACE seed={seed} cycle={cycle} retries={retries} got={got} sent={string.Join(",", tags.Where(sentBursts.ContainsKey).Select(t => $"{t}@{sentBursts[t].TimeOutSeconds - sentBursts[t].AirtimeSeconds:F2}-{sentBursts[t].TimeOutSeconds:F2}/up{sentBursts[t].ReplyWaitUpperSeconds:F2}"))} peer={string.Join(",", b.Transmissions.Select(x => $"{x.Start / Rate:F2}-{(x.Start + x.Length) / Rate:F2}").TakeLast(6))} ack={ack:F2}"));
            }

            results.Add(new Cycle(retries, first.ReplyWaitUpperSeconds, first.ReplyWaitTypicalSeconds, first.AirtimeSeconds, a.Station.Seconds - first.TimeOutSeconds, got));
            // A peer answers every datagram it decodes, a retry too: let the second answer go by before the next cycle.
            rig.Run(retries > 0 ? 16.0 : 1.0);
        }

        return results;
    }
}
