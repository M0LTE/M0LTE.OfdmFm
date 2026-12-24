using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Step 8, scenario 2: a hidden station. A and C cannot hear each other; both hear and are heard by B; both send B a first-contact datagram. Their bursts overlap at B, which behaves as an FM receiver does under the capture model
/// (default parameters, assumed). Each case is one round with the exact start of each burst known: the ordinary random wait is fixed at no extra slots (packet-net/pdn-soundmodem#899), so A starts 0.8 s after its datagram
/// and C 0.8 s after its own, and the offset in the name is the offset on the air. A datagram that goes unanswered is followed by a query, which B can hear after the overlap: the hidden station is then heard, and B answers it.
/// </summary>
public class HostileHiddenStationTests
{
    private static HostileScenarios.HiddenRound Round(double aDb, double cDb, double offset, string name)
    {
        HostileScenarios.HiddenRound r = HostileScenarios.HiddenOne(HostileScenarios.Default, 1, aDb, cDb, offset, name);
        Hostile.Say(HostileScenarios.Describe(r));
        return r;
    }

    [Fact]
    public void When_A_Is_Much_Stronger_At_B_A_Gets_Through_And_C_Is_Heard_Only_When_It_Queries_Whether_It_Starts_Together_Or_Later()
    {
        foreach (double offset in new[] { 0.0, 0.5 })
        {
            HostileScenarios.HiddenRound r = Round(0, -20, offset, $"A 20 dB stronger, C starts {offset} s later");
            r.ADelivered.Should().BeTrue();
            r.CDelivered.Should().BeFalse();
            r.BHeard.Should().StartWith("from 1 ").And.Contain("from 3", "C's query is heard after its data burst goes unanswered");
            r.ReportsToA.Should().Be(1, "A asked for a report and its burst decoded");
            r.ReportsToC.Should().Be(1, "B heard C's query and answers it");
            (r.HintsAtA, r.HintsAtC).Should().Be((0, 0));
            r.MarginForA.Should().BeLessThan(3.0, "a decoded burst lowers the margin; nothing was held against A");
            r.MarginForC.Should().Be(3.0, "B heard C's query and measured it");
            r.QueriesC.Should().Be(1L, "C's data burst went unanswered and it asked with a query");
        }
    }

    [Fact]
    public void When_C_Is_Much_Stronger_And_Starts_Together_C_Gets_Through_And_A_Is_Heard_Only_When_It_Queries()
    {
        HostileScenarios.HiddenRound r = Round(-20, 0, 0, "C 20 dB stronger, same start");
        r.CDelivered.Should().BeTrue();
        r.ADelivered.Should().BeFalse();
        r.BHeard.Should().StartWith("from 3 ").And.Contain("from 1", "A's query is heard after its data burst goes unanswered");
        r.ReportsToC.Should().Be(1);
        r.ReportsToA.Should().Be(1, "B heard A's query and answers it");
        (r.HintsAtA, r.HintsAtC).Should().Be((0, 0));
        r.QueriesA.Should().Be(1L, "A's data burst went unanswered and it asked with a query");
    }

    [Fact]
    public void A_Stronger_Station_Starting_Inside_A_Burst_B_Is_Already_Receiving_Spoils_That_Burst_And_Is_Not_Itself_Received()
    {
        // A starts, B reads its header; C, 20 dB stronger, starts 0.474 s later, so that its signal (after its lead-in) arrives under one symbol into A's payload. B's audio becomes C's. A's payload fails, and C's burst,
        // which began inside a burst B knows of, is ignored unread: neither datagram arrives. B reports "failed" to A (and the host is hinted at which datagram), and reads the failure as the path's: the margin goes up and the cap is set, though the path is fine.
        // #898: 0.474 s, not 0.544 s, and not to dodge that fault. At 0.544 s C's signal arrives two symbols into the payload, the receiver now rightly judges the collision sudden, and a sudden failure from a station
        // B has no estimate for yet owes no report: A is told nothing and counts a silence (A_Collision_Two_Symbols_Into_A_First_Contact_Payload_Is_Judged_Sudden...). This test is about the report and the hint, so it keeps the
        // collision where the payload begins.
        HostileScenarios.HiddenRound r = Round(-20, 0, 0.474, "C 20 dB stronger, starts 0.474 s later");
        r.ADelivered.Should().BeFalse();
        r.CDelivered.Should().BeFalse("it is ignored: a candidate inside a burst already known is not read");
        r.BHeard.Should().StartWith("from 1 fmt 416 decoded False").And.Contain("from 3", "C's query is heard after its data burst goes unanswered");
        r.ReportsToA.Should().Be(1);
        r.FailedReportAtA.Should().BeTrue();
        r.HintsAtA.Should().Be(1, "A is told which datagram was in the burst that was heard and not decoded");
        r.ReportsToC.Should().Be(1, "B heard C's query and answers it");
        r.FailedReportAtC.Should().BeFalse();
        r.SilencesC.Should().Be(0, "the station no longer counts silences");
        r.QueriesC.Should().Be(1L, "C's data burst went unanswered and it asked with a query");
    }

    [Fact]
    public void Records_Present_Behaviour_A_Collision_Where_The_Payload_Begins_Is_Read_As_The_Path_Failing()
    {
        // Poor behaviour, recorded, not tuned. The collision begins as the payload does, so there is no clean early part and the failure is not judged sudden (the test needs two clean symbols first): by the rules it is a failure of
        // the path, so the margin goes up by half a dB and the cap is set. At the most robust format the cap changes nothing, the margin is what is left of it; at any other format the recommendation would have fallen.
        // #898: C starts 0.474 s after A, not 0.544 s, and not to dodge that fault: C's signal then arrives under one symbol into A's payload. At 0.544 s it arrives two symbols in, which the receiver now rightly judges
        // sudden (the next test), so 0.544 s no longer puts the collision where the payload begins.
        HostileScenarios.HiddenRound r = Round(0, 0, 0.474, "equal strength, C starts 0.474 s later");
        r.BHeard.Should().Contain("decoded False sudden False");
        r.MarginForA.Should().BeApproximately(3.5, 1e-9);
        r.CapForA.Should().Be(StandardFormats.FirstContact);
        r.ADelivered.Should().BeFalse();
        r.CDelivered.Should().BeFalse();
        r.ReportsToA.Should().Be(1);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-20.0)]
    public void A_Collision_Two_Symbols_Into_A_First_Contact_Payload_Is_Judged_Sudden_And_The_Rules_State_Is_Left_Alone(double cDb)
    {
        // C starts 0.544 s after A (0.5 s until the opening grew a symbol, 24 December 2026; the other starts here moved with it): after its lead-in its signal arrives two symbols into A's payload. Until packet-net/pdn-soundmodem#898 was fixed the receiver judged this a failure of the path (poor behaviour 2 of step 8).
        // It is judged sudden: B's margin for A stays at 3.00 and no cap is set. B has no estimate for A yet (first contact), so its answer to A's query carries no recommendation; A hears the answer and knows the path is there.
        // C's own burst is not decoded either, and C asks with a query too, so B does hear C's later queries (the "from 3" lines) but not its datagram.
        HostileScenarios.HiddenRound r = Round(cDb, 0, 0.544, cDb == 0 ? "equal strength, C starts 0.544 s later" : "C 20 dB stronger, starts 0.544 s later");
        r.ADelivered.Should().BeFalse();
        r.CDelivered.Should().BeFalse();
        r.BHeard.Should().StartWith("from 1 fmt 416 decoded False sudden True");
        r.MarginForA.Should().BeApproximately(3.0, 1e-9, "a sudden failure leaves the margin alone");
        r.CapForA.Should().BeNull("and sets no cap");
        (r.ReportsToA, r.HintsAtA).Should().Be((1, 0), "B answers A's query with a report, but has no hint to give");
        r.SilencesA.Should().Be(0, "the station no longer counts silences");
        r.QueriesA.Should().BeGreaterThan(0, "the datagram is lost, and A asks with a query");
    }

    [Fact]
    public void Equal_Strength_Starting_Together_Both_Datagrams_Are_Lost_And_Both_Ask_With_A_Query_That_B_Answers()
    {
        // Equal strength, same start: both data bursts are lost at B. Both stations ask with a query; the first two collide, and the spread sends the retries at different moments, so B hears one from each and answers it.
        HostileScenarios.HiddenRound r = Round(0, 0, 0, "equal strength, same start");
        r.ADelivered.Should().BeFalse();
        r.CDelivered.Should().BeFalse();
        r.BHeard.Should().Contain("from 3", "C's query is heard after its data burst is lost").And.Contain("from 1", "A's query is heard after its data burst is lost");
        (r.ReportsToA, r.ReportsToC).Should().Be((1, 1), "B answers both queries");
        (r.HintsAtA, r.HintsAtC).Should().Be((0, 0));
        (r.SilencesA, r.SilencesC).Should().Be((0, 0), "the station no longer counts silences");
        r.QueriesA.Should().BeGreaterThan(1, "the first query collided and was asked again");
        r.QueriesC.Should().BeGreaterThan(1, "the first query collided and was asked again");
        (r.MarginForA, r.MarginForC).Should().Be((3.0, 3.0), "B heard the queries and measured them");
    }

    [Fact]
    public void A_Query_Is_Still_Owed_When_The_Only_Thing_Heard_From_The_Neighbour_Is_Its_Report_To_Another_Station()
    {
        // Changed deliberately for packet-net/pdn-soundmodem#901. C's burst is lost without a trace (A is 20 dB stronger at B). C asked for a report; B sends A a lone report in the same 40 s, and C hears it.
        // That report is for A, not for C, so it does not answer C; it extends C's wait by its airtime, and C still owes a query. Before #901 any header from B counted as an answer, so C believed it was being
        // heard and stayed at its format. In the case where B says nothing at all (both lost), C asks as well.
        HostileScenarios.HiddenRound heard = Round(0, -20, 0.5, "A 20 dB stronger, C starts 0.5 s later");
        heard.CDelivered.Should().BeFalse();
        heard.SilencesC.Should().Be(0, "the station no longer counts silences");
        heard.QueriesC.Should().BeGreaterThan(0, "B's report to A is not an answer to C, so C asks");
        HostileScenarios.HiddenRound quiet = Round(0, 0, 0, "equal strength, same start");
        quiet.SilencesC.Should().Be(0, "the station no longer counts silences");
        quiet.QueriesC.Should().BeGreaterThan(0, "B said nothing, so C asks");
    }

    [Fact]
    public void The_Old_Additive_Channel_Is_Still_There_And_Gives_The_Same_Answer_For_A_Weak_Interferer()
    {
        HostileScenarios.HiddenRound adder = HostileScenarios.HiddenOne(null, 1, 0, -20, 0.5, "additive: A 20 dB stronger, C starts 0.5 s later");
        Hostile.Say(HostileScenarios.Describe(adder));
        adder.ADelivered.Should().BeTrue();
        adder.CDelivered.Should().BeFalse();
    }

    [Fact]
    public void The_Same_Seeds_Give_The_Same_Log_Of_Every_Event_At_All_Three_Stations()
    {
        // #898: C starts 0.474 s after A, not 0.544 s, and not to dodge that fault: the log must hold a hint, and at 0.544 s the collision is judged sudden and owes no report (see above).
        List<string> once = HostileScenarios.HiddenOne(HostileScenarios.Default, 2, 0, 0, 0.474, "x").Log;
        once.Should().Contain(l => l.Contains("notdecoded", StringComparison.Ordinal));
        HostileScenarios.HiddenOne(HostileScenarios.Default, 2, 0, 0, 0.474, "x").Log.Should().Equal(once);
    }
}
