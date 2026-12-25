using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The receiver's side of the adaptive drive: two trials that each gain raise the advice, two that do not bar that drive for
/// ten minutes and double on a repeat, and any failure held against the path takes one decibel back. No
/// audio and no clock: the rules take seconds from the test, as the rest of <see cref="LinkAdaptation"/> does.
/// </summary>
public class DriveAdaptationTests
{
    private const int Peer = 2;
    private const int Format = 188; // the 4 kHz top, rung 28: number 124 before the format number gained its edges (M0LTE.OfdmFm#158)
    private const double Now = 100.0;

    private static LinkAdaptation NewRules() => new(1);

    private static void Normal(LinkAdaptation rules, double mean = 20, double at = Now, int offset = 0) =>
        rules.NoteDriveBurst(Peer, Format, true, offset, mean, at);

    private static void Trial(LinkAdaptation rules, double mean, double at = Now, int offset = 1) =>
        rules.NoteDriveBurst(Peer, Format, true, offset, mean, at);

    private static void Raise(LinkAdaptation rules)
    {
        Normal(rules);
        for (int i = 0; i < 2; i++)
        {
            Trial(rules, 21);
            Normal(rules, 20);
        }
    }

    [Fact]
    public void Two_Trials_That_Each_Gain_Raise_The_Advice_By_One_Decibel()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Trial(rules, 21);
        Normal(rules, 20);
        rules.DriveAdviceFor(Peer).Should().Be(0, "one trial is not proof");

        Trial(rules, 21);
        Normal(rules, 20);
        rules.DriveAdviceFor(Peer).Should().Be(1);
    }

    [Fact]
    public void One_Trial_That_Gains_And_One_That_Does_Not_Moves_Nothing()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Trial(rules, 21);
        Normal(rules, 20);
        Trial(rules, 20.2);
        Normal(rules, 20);
        rules.DriveAdviceFor(Peer).Should().Be(0);
    }

    [Fact]
    public void Two_Gains_With_A_Miss_Between_Them_Still_Raise_The_Advice()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Trial(rules, 21);
        Normal(rules, 20);
        Trial(rules, 20.2);
        Normal(rules, 20);
        Trial(rules, 21);
        Normal(rules, 20);
        rules.DriveAdviceFor(Peer).Should().Be(1, "a miss between two gains is not a bar");
    }

    [Fact]
    public void Two_Trials_That_Do_Not_Gain_Bar_That_Drive_For_Ten_Minutes_And_Double_On_A_Repeat()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        for (int i = 0; i < 2; i++)
        {
            Trial(rules, 20.2);
            Normal(rules, 20);
        }

        rules.DriveAdviceFor(Peer).Should().Be(0, "the trials did not gain");
        LinkNeighbour nb = Neighbour(rules);
        nb.DriveBarUntil[LinkAdaptation.DriveGroup(Format)].Should().BeApproximately(Now + 600, 0.001);
        nb.DriveBarCount[LinkAdaptation.DriveGroup(Format)].Should().Be(1);

        // After the bar runs out, two more misses double it.
        double later = Now + 601;
        Normal(rules, at: later);
        for (int i = 0; i < 2; i++)
        {
            Trial(rules, 20.2, later + i);
            Normal(rules, 20, later + i + 0.1);
        }

        nb.DriveBarUntil[LinkAdaptation.DriveGroup(Format)].Should().BeApproximately(later + 1.1 + 1200, 0.001);
        nb.DriveBarCount[LinkAdaptation.DriveGroup(Format)].Should().Be(2);
    }

    [Fact]
    public void A_Failure_Held_Against_The_Path_Drops_The_Advice_To_Zero()
    {
        LinkAdaptation rules = NewRules();
        Raise(rules);
        rules.DriveAdviceFor(Peer).Should().Be(1);

        Normal(rules);
        rules.NoteDriveHeldFailure(Peer, Format, Now);
        rules.DriveAdviceFor(Peer).Should().Be(0, "one step back from +1 is no extra drive");
    }

    [Fact]
    public void A_Failure_Long_After_A_Rise_Does_Not_Move_The_Drive()
    {
        LinkAdaptation rules = NewRules();
        Raise(rules);
        for (int i = 0; i < 20; i++)
        {
            Normal(rules);
        }

        rules.NoteDriveHeldFailure(Peer, Format, Now);
        rules.DriveAdviceFor(Peer).Should().Be(1, "a level step long after the rise is not the rise's business");
    }

    [Fact]
    public void The_Fastest_Format_Is_Not_Probed_While_The_Link_Is_Clean()
    {
        LinkAdaptation rules = NewRules();
        rules.NoteDriveBurst(Peer, 31, true, 0, 20, Now);
        rules.HeardDriveAdvice(Peer, 0, false, Now);
        for (int i = 0; i < 13; i++)
        {
            rules.NoteSent(Peer, 31, 0, false, Now + i);
        }

        rules.DriveFor(Peer, 31, Now + 13, 3).Trial.Should().BeFalse("there is no faster rung, the link is clean, and every such trial measured a loss");
        rules.HeardReport(Peer, 31, failed: true, Now + 14);
        rules.DriveFor(Peer, 31, Now + 15, 3).Trial.Should().BeTrue("a failed burst opens the fastest format to a trial again");
    }

    [Fact]
    public void A_Trial_Waits_For_A_Turn_The_Station_Already_Owns()
    {
        LinkAdaptation rules = NewRules();
        rules.NoteDriveBurst(Peer, Format, true, 0, 20, Now);
        rules.HeardDriveAdvice(Peer, 0, false, Now);
        for (int i = 0; i < 13; i++)
        {
            rules.NoteSent(Peer, Format, 0, false, Now + i);
        }

        rules.DriveFor(Peer, Format, Now + 13, 3, inTurn: false).Trial.Should().BeFalse("after a random draw a trial could land on another station's burst");
        rules.DriveFor(Peer, Format, Now + 13, 3, inTurn: true).Trial.Should().BeTrue("in the turn the station already owns it can go");
    }

    [Fact]
    public void A_Failure_Takes_One_Step_From_A_Higher_Advice()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).DriveAdvice = 2;
        rules.NoteDriveHeldFailure(Peer, Format, Now);
        rules.DriveAdviceFor(Peer).Should().Be(1, "one decibel at a time, not all of it at once");
    }

    [Fact]
    public void The_Advice_Is_Not_Raised_Past_What_The_Senders_Limits_Leave()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).TransmitLimits = TransmitLimits.AllTops(6);
        int robust = FirstList.Of(4, 0); // the 3 kHz band's bottom rung, driven 6 dB
        StandardFormats.Describe(robust).DriveDb.Should().Be(6);
        rules.NoteDriveBurst(Peer, robust, true, 0, 20, Now);
        for (int i = 0; i < 2; i++)
        {
            rules.NoteDriveBurst(Peer, robust, true, 1, 21, Now + i);
            rules.NoteDriveBurst(Peer, robust, true, 0, 20, Now + i + 0.1);
        }

        rules.DriveAdviceFor(Peer).Should().Be(0, "the band is at its format's drive already");
    }

    [Fact]
    public void The_Advice_Is_Not_Raised_Past_A_Measured_Onset_Of_Limiting()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).MeasuredOnsetDbfs = -3;
        Normal(rules);
        for (int i = 0; i < 2; i++)
        {
            Trial(rules, 21, Now + i);
            Normal(rules, 20, Now + i + 0.1);
        }

        rules.DriveAdviceFor(Peer).Should().Be(0, "a transmitter that limits below full scale gets no extra drive");
    }

    [Fact]
    public void No_Trial_Is_Sent_Before_The_Neighbour_Has_Advised_Anything()
    {
        LinkAdaptation rules = NewRules();
        for (int i = 0; i < 40; i++)
        {
            rules.NoteSent(Peer, Format, 0, false, Now + i);
        }

        rules.DriveFor(Peer, Format, Now + 40, 3).Trial.Should().BeFalse("a station that has told us nothing is not probed");
        rules.AdvisedDriveFor(Peer).Should().BeNull();
    }

    [Fact]
    public void A_Trial_Is_Not_Started_Until_The_Format_Has_Held_Ten_Bursts()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).AdvisedDriveOffset = 0;
        for (int i = 0; i < 9; i++)
        {
            rules.NoteSent(Peer, Format, 0, false, Now + i);
            rules.DriveFor(Peer, Format, Now + i, 3).Trial.Should().BeFalse();
        }

        rules.NoteSent(Peer, Format, 0, false, Now + 9);
        rules.DriveFor(Peer, Format, Now + 9, 3).Trial.Should().BeFalse("the tenth burst starts the settling window");
        for (int i = 10; i < 13; i++)
        {
            rules.NoteSent(Peer, Format, 0, false, Now + i);
        }

        rules.DriveFor(Peer, Format, Now + 13, 3).Trial.Should().BeTrue("the fourth burst after settling is a trial");
    }

    [Fact]
    public void A_Format_Change_Starts_The_Ten_Bursts_Again()
    {
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).AdvisedDriveOffset = 0;
        for (int i = 0; i < 12; i++)
        {
            rules.NoteSent(Peer, Format, 0, false, Now + i);
        }

        int another = Enumerable.Range(0, StandardFormats.Count).First(n => LinkAdaptation.DriveGroup(n) != LinkAdaptation.DriveGroup(Format));
        rules.NoteSent(Peer, another, 0, false, Now + 12);
        rules.DriveFor(Peer, another, Now + 12, 3).Trial.Should().BeFalse();
    }

    [Fact]
    public void A_Format_That_Opens_The_Same_Way_At_The_Same_Drive_Carries_The_Ten_Bursts_On()
    {
        // Formats are a quarter of a percent apart and move with the path; the opening, which is what a trial measures, is the same.
        LinkAdaptation rules = NewRules();
        Normal(rules);
        Neighbour(rules).AdvisedDriveOffset = 0;
        int[] alike = [.. Enumerable.Range(0, StandardFormats.Count).Where(n => LinkAdaptation.DriveGroup(n) == LinkAdaptation.DriveGroup(Format)).Take(20)];
        bool trial = false;
        for (int i = 0; i < 20; i++)
        {
            rules.NoteSent(Peer, alike[i], 0, false, Now + i);
            trial |= rules.DriveFor(Peer, alike[(i + 1) % 20], Now + i, 3).Trial;
        }

        trial.Should().BeTrue();
    }

    [Fact]
    public void A_New_Neighbour_Gets_No_Advice_And_No_Trial_At_First_Contact()
    {
        LinkAdaptation rules = NewRules();
        rules.DriveAdviceFor(Peer).Should().BeNull();
        rules.DriveFor(Peer, StandardFormats.FirstContact, Now, 3).Should().Be(new LinkAdaptation.DriveDecision(0, false));
    }

    private static LinkNeighbour Neighbour(LinkAdaptation rules)
    {
        rules.TryGetNeighbour(Peer, out LinkNeighbour? nb).Should().BeTrue();
        return nb!;
    }
}
