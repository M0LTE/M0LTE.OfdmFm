using M0LTE.OfdmFm.Hosting;
using Packet.ModemHost;

namespace M0LTE.OfdmFm.Tests.Hosting;

public class LinkTunerMemoryTests
{
    private const int FrameBytes = 273;

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static readonly LinkAddress Peer = LinkAddress.FromAscii("G9XYZ");

    private static LinkStateEvent Known(double kbit = 26.1, double replyUpper = 2.203, LinkAddress? address = null) =>
        new(address ?? Peer, true, 20, kbit * 1000, kbit * 1000, 4096, LinkKnowledge.Report, 1, false, 7456, 1.5, replyUpper, LinkPathState.Up);

    private static LinkStateEvent Forgotten(LinkAddress? address = null) =>
        new(address ?? Peer, false, null, null, null, 200, LinkKnowledge.FirstContact, 0, true, 44, null, null, LinkPathState.Gone);

    private static TimeSpan Derived(LinkStateEvent known) =>
        LinkTuner.Timer(known.ReplyWaitUpperSeconds!.Value, known.RecommendedRateBitsPerSecond, FrameBytes) + LinkTunerMemory.ColdMargin;

    [Fact]
    public void A_peer_never_known_gets_the_first_contact_timer()
    {
        var memory = new LinkTunerMemory(new FakeClock());
        memory.Compute(Forgotten(), FrameBytes).Should().Be(new Tuning(1, LinkTuner.FirstContactT1));
        memory.Compute(Forgotten(LinkAddress.FromAscii("G9ABC")), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Complete_figures_give_the_ordinary_tuning()
    {
        var memory = new LinkTunerMemory(new FakeClock());
        LinkStateEvent known = Known();
        memory.Compute(known, FrameBytes).Should().Be(LinkTuner.Compute(known, FrameBytes));
    }

    [Fact]
    public void A_known_peer_after_an_idle_gap_gets_a_timer_from_its_figures_and_one_frame()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        LinkStateEvent known = Known();
        memory.Remember(known);
        clock.Advance(TimeSpan.FromMinutes(12));

        Tuning tuning = memory.Compute(Forgotten(), FrameBytes);
        tuning.K.Should().Be(1);
        tuning.T1V.Should().Be(Derived(known));
        tuning.T1V.Should().BeLessThan(LinkTuner.FirstContactT1, "the figures are known, so the blind value is not needed");
        tuning.T1V.Should().BeGreaterThan(LinkTuner.Timer(2.203, 26100, FrameBytes), "the cold margin is on top of the settled timer");
    }

    [Fact]
    public void Figures_are_remembered_from_a_state_when_no_session_asked_for_the_tuning()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        LinkStateEvent known = Known();
        memory.Remember(known);
        clock.Advance(TimeSpan.FromMinutes(30));
        memory.Compute(Forgotten(), FrameBytes).T1V.Should().Be(Derived(known));
    }

    [Fact]
    public void A_located_state_missing_a_figure_uses_the_remembered_ones_too()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        LinkStateEvent known = Known();
        memory.Remember(known);
        clock.Advance(TimeSpan.FromMinutes(2));
        LinkStateEvent partial = known with { RecommendedRateBitsPerSecond = null };
        memory.Compute(partial, FrameBytes).Should().Be(new Tuning(1, Derived(known)));
    }

    [Fact]
    public void Figures_older_than_an_hour_are_not_used()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        memory.Remember(Known());

        clock.Advance(LinkTunerMemory.MaxAge);
        memory.Compute(Forgotten(), FrameBytes).T1V.Should().NotBe(LinkTuner.FirstContactT1, "exactly the limit still counts");

        clock.Advance(TimeSpan.FromSeconds(1));
        memory.Compute(Forgotten(), FrameBytes).Should().Be(new Tuning(1, LinkTuner.FirstContactT1), "stale: the path may have changed");
    }

    [Fact]
    public void Fresh_figures_replace_old_ones_and_restart_the_age()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        memory.Remember(Known());
        clock.Advance(TimeSpan.FromMinutes(50));
        LinkStateEvent later = Known(kbit: 12.5, replyUpper: 4.0);
        memory.Remember(later);
        clock.Advance(TimeSpan.FromMinutes(50));
        memory.Compute(Forgotten(), FrameBytes).T1V.Should().Be(Derived(later));
    }

    [Fact]
    public void The_derived_timer_never_exceeds_the_first_contact_timer()
    {
        var clock = new FakeClock();
        var memory = new LinkTunerMemory(clock);
        memory.Remember(Known(kbit: 1.0, replyUpper: 60));
        memory.Compute(Forgotten(), FrameBytes).T1V.Should().Be(LinkTuner.FirstContactT1);
    }

    [Fact]
    public void Peers_are_remembered_apart_and_everyone_is_never_remembered()
    {
        var memory = new LinkTunerMemory(new FakeClock());
        memory.Remember(Known());
        memory.Compute(Forgotten(LinkAddress.FromAscii("G9ABC")), FrameBytes).T1V.Should().Be(LinkTuner.FirstContactT1);

        LinkStateEvent everyone = Known(address: LinkAddress.Everyone);
        memory.Remember(everyone);
        memory.Compute(Forgotten(LinkAddress.Everyone), FrameBytes).Should().Be(new Tuning(1, LinkTuner.FirstContactT1));
    }
}
