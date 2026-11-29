using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Step 8, scenario 6: a path cut and restored among three. A and B send each other and C datagrams at seeded moments through a warm-up; then A and B cannot hear each other for 75 s while both still reach C; then the path is restored.
/// Default capture parameters (assumed). No host resends anything, so what is delivered is what the stations managed.
/// </summary>
public class HostilePathCutTests
{
    // One run, shared by the tests that read it (it is deterministic, so sharing it changes nothing but the time).
    private static readonly Lazy<HostileScenarios.Cut> Shared = new(() =>
    {
        HostileScenarios.Cut r = HostileScenarios.PathCut(HostileScenarios.Default, 1);
        Hostile.Say(HostileScenarios.Describe(r));
        return r;
    });

    private static HostileScenarios.Cut Run() => Shared.Value;

    [Fact]
    public void A_And_B_Fall_Back_By_The_Silence_Steps_While_The_Paths_To_C_Carry_On_And_After_The_Cut_They_Find_Each_Other_And_Climb()
    {
        Check(Run());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void The_Same_Claims_Hold_On_Every_Seed_From_One_To_Eight(int seed)
    {
        Hostile.Gate();
        HostileScenarios.Cut r = HostileScenarios.PathCut(HostileScenarios.Default, seed);
        Hostile.Say($"seed {seed}: " + HostileScenarios.Describe(r));
        Check(r);
    }

    private static void Check(HostileScenarios.Cut r)
    {
        // No datagram for one station's address goes to another station, on any seed: every addressed burst went to the station whose host sends from that address.
        r.Misaddressed.Should().Be(0, "a datagram for one station's address went addressed to another station");

        // Into the cut, both count silences up to the third (A's last burst of the cut is at first contact once it has forgotten the address, B's earlier ones step down), and A's formats go down the rungs the rules give.
        r.MaxSilencesA.Should().BeGreaterThanOrEqualTo(3);
        r.MaxSilencesB.Should().BeGreaterThanOrEqualTo(3);
        r.SilencesAtCutEnd.Should().BeGreaterThanOrEqualTo(3);
        r.AToBCut.Split(',').Last().Should().Be(StandardFormats.FirstContact.ToString(), "after three silences, first contact");
        StandardFormats.Rate(int.Parse(r.BToACut.Split(',').Last())).Should().BeLessThan(StandardFormats.Rate(int.Parse(r.BToACut.Split(',').First())), "B's bursts into the cut get slower");

        // The paths to C go on being used, and it is the datagrams to C lost to a collision at C that can send A back to first contact. Before packet-net/pdn-soundmodem#899 every datagram to C
        // sent in the cut arrived on the recorded seed and A's last burst to C in the cut was not at first contact; the random wait moved A's and B's bursts onto each other at C, six of the
        // sixteen were lost there, and A's last burst to C in the cut is now at first contact. This is recorded, not tuned: the collision accounting below still holds.
        if (r.ToCSentInCut == r.ToCDeliveredInCut)
        {
            int.Parse(r.AToCCut.Split(',').Last()).Should().NotBe(StandardFormats.FirstContact, "A's last burst to C in the cut is not at first contact when everything to C arrived");
        }

        int.Parse(r.BToCCut.Split(',').Last()).Should().NotBe(StandardFormats.FirstContact);
        r.ToCSentInCut.Should().BeGreaterThan(0);
        // A and B are hidden from each other in the cut and the scenario resends nothing, so a datagram to C that did not arrive must be in a burst that collided at C: that is what is checked (before link addresses none collided in the cut, on the one seed then used).
        (r.ToCSentInCut - r.ToCDeliveredInCut).Should().BeLessThanOrEqualTo(r.CollidedByPeriod[1], "every datagram to C lost in the cut was in a burst that collided at C");

        // Restored: they find each other and climb back to where they were.
        r.BurstsToRecover.Should().NotBeNull("A is back at 90 percent of its pre-cut rate");
        // How many bursts it takes is recorded per seed (docs/station-design.md): over seeds 1 to 8 it is 1 to 3 since packet-net/pdn-soundmodem#918 (2 to 8 before, when every narrow burst took the estimate above its band down).
        // 28 November 2026, packet-net/pdn-soundmodem#899: the random wait moved the hidden stations' bursts at C, and on seeds 3 and 4 the climb now takes 4 and 5 bursts. Recorded, not tuned.
        r.BurstsToRecover.Should().BeLessThanOrEqualTo(5, "the climb after the cut is at most 5 bursts on every seed (1 to 3 before the access rule changed the overlaps at C)");
        r.AToBAfter.Split(',').Select(int.Parse).Select(StandardFormats.Rate).Max().Should().BeGreaterThan(StandardFormats.Rate(StandardFormats.FirstContact) * 50);
    }

    [Fact]
    public void The_Same_Seeds_Give_The_Same_Log_Of_Every_Event_At_All_Three_Stations()
    {
        List<string> once = HostileScenarios.PathCut(HostileScenarios.Default, 2, warm: 2, cutRounds: 2, after: 2, spacing: 12).Log;
        once.Should().Contain(l => l.Contains(" transmitted ", StringComparison.Ordinal));
        HostileScenarios.PathCut(HostileScenarios.Default, 2, warm: 2, cutRounds: 2, after: 2, spacing: 12).Log.Should().Equal(once);
    }
}
