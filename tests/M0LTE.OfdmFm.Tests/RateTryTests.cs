using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// #124: a rate not sent at since the last failure, or the first rate after one, is tried with a short burst before a window goes at it. The short burst carries what is expedited, and the
/// ordinary datagrams only if all of them fit, so that a path that has just got worse costs no window and leaves no gap in a host's sequence. Every test steps the simulated channel; none waits.
/// </summary>
public class RateTryTests
{
    private const long Second = Station.SampleRate;

    /// <summary>Datagrams of this length, so that twenty fill more than a short burst at any format the rig reaches and fit one full burst at the fastest.</summary>
    private const int Length = 250;

    /// <summary>The data bursts <paramref name="node"/> put on air from <paramref name="since"/>, by end sample, each with the datagrams it carried (none for a burst that carried none).</summary>
    private static List<(long End, int Datagrams)> DataBursts(SimNode node, long since)
    {
        var bursts = new List<(long End, int Datagrams)>();
        foreach ((long end, _, _, _) in node.BurstsSent)
        {
            if (end >= since)
            {
                bursts.Add((end, node.Transmitted.Count(t => t.Clock == end)));
            }
        }

        return bursts;
    }

    private static void RunUntil(SimRig rig, Func<bool> done, double limit = 60)
    {
        for (double t = 0; t < limit && !done(); t += 0.25)
        {
            rig.Run(0.25);
        }

        done().Should().BeTrue("the condition was met within the time allowed");
    }

    [Fact]
    public void A_window_waits_for_a_short_burst_at_a_rate_not_sent_at_yet()
    {
        // The first burst goes at the station's own estimate, first contact here, and asks for a report; the report recommends far faster. Twenty datagrams then wait: the first burst at the new
        // rate carries none of them, and the next carries all twenty.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1, Length, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.PathReports.Count > 0);
        a.Transmitted.Should().ContainSingle().Which.Event.RateBitsPerSecond.Should().Be(SimRig.FirstContactRate);
        rig.Stations[0].RateTries.Should().Be(0, "the first burst to a station is not a try");

        long since = rig.Channel.Clock;
        for (int i = 0; i < 20; i++)
        {
            rig.Send(1, 2, 100 + i, Length).Should().Be(SendResult.Accepted);
        }

        RunUntil(rig, () => b.Received.Count == 21);
        List<(long End, int Datagrams)> bursts = DataBursts(a, since);
        Console.WriteLine($"rise: bursts {string.Join(" ", bursts.Select(x => x.Datagrams))}, rate {a.Transmitted[^1].Event.RateBitsPerSecond / 1000:F1} kbit/s");
        bursts.Select(x => x.Datagrams).Should().Equal(0, 20);
        rig.Stations[0].RateTries.Should().Be(1);
        long windowStart = a.Transmissions.First(t => t.Start >= bursts[0].End).Start;
        windowStart.Should().Be(
            bursts[0].End + ChannelAccess.AnswerWindow + rig.Stations[0].ReplyNoticeSamples,
            "the window waits out the turn the try gave away, the answer window and the notice time, for a failure report, then goes in the first slot, not after the 0.8 s wait and a random draw");
        a.Transmitted.Skip(1).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r > 10 * SimRig.FirstContactRate, "the window went at the new rate");
        b.Received.Skip(1).Select(r => Convert.ToHexString(r.Data)).Should().Equal(Enumerable.Range(100, 20).Select(t => Convert.ToHexString(SimRig.Datagram(t, Length))), "every datagram once, in order");
    }

    [Fact]
    public void An_empty_try_that_fails_brings_the_rate_down_and_the_window_goes_after_the_report_without_a_carrier_indication()
    {
        // No carrier indication and no receiver audio to sense: a burst is noticed only by detection, so the notice time is the long one. The path drops 20 dB after the report that recommended the
        // top rate: the empty try at it fails, the failure is reported, and the window goes at the slower rate the report gave, after the report and not over it.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1, Length, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.PathReports.Count > 0);
        rig.Stations[0].ReplyNoticeSamples.Should().Be(ChannelAccess.MaxHostLead + ChannelAccess.DetectionLatency, "the test runs with detection alone");
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-20);

        long since = rig.Channel.Clock;
        int bTransmissions = b.Transmissions.Count;
        for (int i = 0; i < 20; i++)
        {
            rig.Send(1, 2, 100 + i, Length).Should().Be(SendResult.Accepted);
        }

        RunUntil(rig, () => b.Received.Count == 21, limit: 120);
        List<(long End, int Datagrams)> bursts = DataBursts(a, since);
        Console.WriteLine($"failed try: bursts {string.Join(" ", bursts.Select(x => x.Datagrams))}, rates {string.Join(" ", a.Transmitted.Skip(1).Select(t => (t.Event.RateBitsPerSecond / 1000).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Distinct())}, failed reports {a.PathReports.Count(p => p.Failed)}");
        bursts[0].Datagrams.Should().Be(0, "the first burst at the new rate was the try");
        a.PathReports.Count(p => p.Failed).Should().BeGreaterThan(0, "the try was heard and reported failed");
        a.NotDecoded.Should().BeEmpty("no datagram was in a burst that failed");
        a.Transmitted.Skip(1).Select(t => t.Event.RateBitsPerSecond).Should().OnlyContain(r => r < 70000, "the window went at the slower rate");

        // Nothing station 1 sent overlapped anything station 2 sent after the try.
        foreach (SimTransmission mine in a.Transmissions.Where(t => t.Start >= since))
        {
            foreach (SimTransmission theirs in b.Transmissions.Skip(bTransmissions))
            {
                bool overlap = mine.Start < theirs.Start + theirs.Length && theirs.Start < mine.Start + mine.Length;
                overlap.Should().BeFalse($"station 1's burst at {mine.Start} and station 2's at {theirs.Start} do not overlap");
            }
        }

        b.Received.Skip(1).Select(r => Convert.ToHexString(r.Data)).Should().Equal(Enumerable.Range(100, 20).Select(t => Convert.ToHexString(SimRig.Datagram(t, Length))));
    }

    [Fact]
    public void A_datagram_too_long_for_the_try_waits_for_the_window()
    {
        // One ordinary datagram longer than eight symbols at the new rate: the try goes without it, and it goes alone in the next burst.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1, Length, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.PathReports.Count > 0);

        long since = rig.Channel.Clock;
        rig.Send(1, 2, 100, 4000).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Received.Count == 2);
        DataBursts(a, since).Select(x => x.Datagrams).Should().Equal(0, 1);
    }

    [Fact]
    public void After_a_failure_the_next_window_waits_for_a_short_burst_at_the_slower_rate()
    {
        // A settled link loses 10 dB: the next window fails and is reported. The host sends another window: the first burst after the report carries none of it, at the slower rate the report gave,
        // and the next carries all of it.
        SimRig rig = Settled();
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        long tries = rig.Stations[0].RateTries;
        double settled = a.Transmitted[^1].Event.RateBitsPerSecond;
        rig.Channel.Link(a, b).Gain *= SimChannel.Db(-10);
        int received = b.Received.Count;
        for (int i = 0; i < 20; i++)
        {
            rig.Send(1, 2, 300 + i, Length).Should().Be(SendResult.Accepted);
        }

        RunUntil(rig, () => a.NotDecoded.Count > 0);
        a.NotDecoded.Should().ContainSingle().Which.Tags.Should().Equal(Enumerable.Range(300, 20).Select(t => (long)t));
        b.Received.Count.Should().Be(received);

        long since = rig.Channel.Clock;
        for (int i = 0; i < 20; i++)
        {
            rig.Send(1, 2, 400 + i, Length).Should().Be(SendResult.Accepted);
        }

        RunUntil(rig, () => b.Received.Count == received + 20);
        List<(long End, int Datagrams)> bursts = DataBursts(a, since);
        double after = a.Transmitted[^1].Event.RateBitsPerSecond;
        Console.WriteLine($"failure: settled {settled / 1000:F1} kbit/s, then {after / 1000:F1} kbit/s, bursts {string.Join(" ", bursts.Select(x => x.Datagrams))}");
        bursts.Select(x => x.Datagrams).Should().Equal(0, 20);
        rig.Stations[0].RateTries.Should().Be(tries + 1);
        after.Should().BeLessThan(settled);
        a.NotDecoded.Should().ContainSingle("the try and the window decoded");
        b.Received.Skip(received).Select(r => Convert.ToHexString(r.Data)).Should().Equal(Enumerable.Range(400, 20).Select(t => Convert.ToHexString(SimRig.Datagram(t, Length))));
    }

    [Fact]
    public void A_try_carries_what_is_expedited_and_leaves_the_window_for_the_next_burst()
    {
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        rig.Send(1, 2, 1, Length, reportWanted: true).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => a.PathReports.Count > 0);

        long since = rig.Channel.Clock;
        for (int i = 0; i < 20; i++)
        {
            rig.Send(1, 2, 100 + i, Length).Should().Be(SendResult.Accepted);
        }

        rig.Send(1, 2, 99, 20, SendPriority.Expedited).Should().Be(SendResult.Accepted);
        RunUntil(rig, () => b.Received.Count == 22);
        List<(long End, int Datagrams)> bursts = DataBursts(a, since);
        bursts.Select(x => x.Datagrams).Should().Equal(1, 20);
        a.Transmitted.Single(t => t.Event.Tag.Value == 99).Clock.Should().Be(bursts[0].End, "the expedited datagram went in the try");
    }

    [Fact]
    public void A_try_carries_the_whole_queue_when_it_fits()
    {
        // One small datagram at a time, as typed lines would go: each burst carries it, and no burst goes empty, though the rate climbs.
        var rig = new SimRig(2);
        SimNode a = rig.Nodes[0];
        SimNode b = rig.Nodes[1];
        rig.RunTo(6);
        for (int i = 0; i < 6; i++)
        {
            rig.Send(1, 2, 100 + i, 30, reportWanted: true).Should().Be(SendResult.Accepted);
            RunUntil(rig, () => b.Received.Count == i + 1);
            rig.Run(4);
        }

        List<(long End, int Datagrams)> bursts = DataBursts(a, 0);
        Console.WriteLine($"small: bursts {string.Join(" ", bursts.Select(x => x.Datagrams))}, rates {string.Join(" ", a.Transmitted.Select(t => (t.Event.RateBitsPerSecond / 1000).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))}, tries {rig.Stations[0].RateTries}");
        rig.Stations[0].RateTries.Should().BeGreaterThan(0, "the rate climbed");
        bursts.Select(x => x.Datagrams).Should().OnlyContain(n => n == 1);
    }

    /// <summary>A path that carries about 30 kbit/s, settled by asking on every burst, as the report tests settle it.</summary>
    private static SimRig Settled()
    {
        var rig = new SimRig(2, gain: 0.1);
        rig.RunTo(6);
        for (int i = 0; i < 8; i++)
        {
            rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
            rig.Run(6);
        }

        return rig;
    }
}
