using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The lead-in rules of M0LTE.OfdmFm#133 one at a time, on a station's own bookkeeping: how many lost answers grow the lead-in, and the trial on a long opening (started, kept, dropped, not repeated,
/// barred by a Lead item). No traffic runs; the station is fed the events its receive and send paths would give it.
/// </summary>
public class LeadInRuleTests
{
    private const int Peer = 2;
    private const int Default = BurstRenderer.DefaultLeadSamples;
    private const int LongOpening = 146;
    private const int FullOpening = 31;

    private static (Station Station, LinkNeighbour Nb) Fresh()
    {
        var rig = new SimRig(2);
        Station a = rig.Stations[0];
        LinkNeighbour nb = a.Adaptation.NeighbourAt(Peer, a.Seconds);
        nb.Recommended = FullOpening;
        return (a, nb);
    }

    private static void Fill(ref LeadLossWindow window, int bursts, int lost)
    {
        for (int i = 0; i < bursts; i++)
        {
            window.Add(lost: i < lost);
        }
    }

    [Fact]
    public void Lost_Answers_Needed_Follow_How_Often_Either_Way_Loses_A_Burst()
    {
        var nb = new LinkNeighbour();
        Station.LeadMissesNeeded(nb).Should().Be(int.MaxValue, "with nothing read from the neighbour there is no evidence its path is clean");

        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        Station.LeadMissesNeeded(nb).Should().Be(Station.LeadMissesToGrow, "a full window with nothing lost is at or below the one in fifty the margin settles at");

        var few = new LinkNeighbour();
        Fill(ref few.LeadLossFromThem, 10, 0);
        Station.LeadMissesNeeded(few).Should().Be(Station.LeadMissesToGrow, "ten read and none lost: the run's own reads are the rest of the evidence");
        Fill(ref few.LeadLossFromThem, 1, 1);
        Station.LeadMissesNeeded(few).Should().Be(5, "one lost in eleven");

        var lossy = new LinkNeighbour();
        Fill(ref lossy.LeadLossFromThem, 50, 5);
        Station.LeadMissesNeeded(lossy).Should().Be(6, "one in ten lost from the neighbour");

        var uneven = new LinkNeighbour();
        Fill(ref uneven.LeadLossFromThem, LeadLossWindow.Size, 0);
        Fill(ref uneven.LeadLossToThem, 10, 2);
        Station.LeadMissesNeeded(uneven).Should().Be(8, "the neighbour reported one in five of this station's bursts failed: the path this way loses bursts of its own accord");
    }

    [Fact]
    public void The_Loss_Window_Keeps_The_Latest_Bursts_Only()
    {
        var window = default(LeadLossWindow);
        Fill(ref window, LeadLossWindow.Size, LeadLossWindow.Size);
        window.Lost.Should().Be(LeadLossWindow.Size);
        Fill(ref window, LeadLossWindow.Size, 0);
        window.Count.Should().Be(LeadLossWindow.Size);
        window.Lost.Should().Be(0, "every lost burst has been pushed out");
        window.MarkLastLost();
        window.MarkLastLost();
        window.Lost.Should().Be(1, "the latest burst is marked once");
    }

    /// <summary>Three requests from the neighbour, each answered by this station and followed by a query: three lost answers, the last <paramref name="failedReportAfter"/> broken by a failed report.</summary>
    private static void LoseAnswers(Station a, int count, int? failedReportAfter = null)
    {
        long t = 48000;
        a.NoteAskForLead(Peer, t);
        for (int k = 1; k <= count; k++)
        {
            long sent = t + 4800;
            a.NoteSentForLead(Peer, sent);
            long query = sent + ChannelAccess.DetectionLatency + 48000 + 1;
            a.NoteQueryForLead(Peer, query, query + 4800);
            if (failedReportAfter == k)
            {
                a.NoteFailedReportForLead(Peer);
            }

            t = query + 4800;
        }
    }

    [Fact]
    public void Three_Lost_Answers_On_A_Clean_Path_Grow_The_Lead_In()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples);
    }

    [Fact]
    public void A_Failed_Report_Inside_The_Run_Starts_It_Again()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3, failedReportAfter: 2);
        a.LeadFor(Peer).Should().Be(Default, "the neighbour read this station's header, so its start was not lost");
        nb.LeadLossToThem.Count.Should().Be(0, "no data burst of this station's was counted, so there was nothing to mark");
    }

    [Fact]
    public void Lost_Answers_On_A_Path_That_Loses_This_Way_Need_A_Longer_Run()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        Fill(ref nb.LeadLossToThem, 10, 2);
        LoseAnswers(a, 7);
        a.LeadFor(Peer).Should().Be(Default, "one in five of this station's bursts failed at the neighbour, so seven lost answers in a row are not enough");
        LoseAnswers(a, 8);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples, "eight are");
    }

    /// <summary>The neighbour shows it heard this station's latest burst, which opened on the full band or on a long opening.</summary>
    private static void HeardAfter(Station a, bool fullOpening)
    {
        a.NoteSentForLead(Peer, 1, fullOpening);
        a.NoteHeardByForLead(Peer);
    }

    [Fact]
    public void A_Growth_Heard_Only_On_Long_Openings_And_Then_Lost_Again_Is_Undone()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples);
        HeardAfter(a, fullOpening: false);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples, "a long opening survives a cut start, so being heard on one confirms nothing");
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default, "the longer lead-in made no full opening heard");
        a.LeadGrowthsUndone.Should().Be(1);
        LoseAnswers(a, 6);
        a.LeadFor(Peer).Should().Be(Default, "lost answers no longer grow it from there");
    }

    [Fact]
    public void A_Growth_Confirmed_On_A_Full_Opening_Counts_Later_Lost_Answers_As_The_Paths()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        HeardAfter(a, fullOpening: true);
        int confirmed = Default + (2 * Station.LeadStepSamples);
        a.LeadFor(Peer).Should().Be(confirmed, "the growth and its margin step");
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(confirmed, "at a lead-in shown to work the lost answers are the path's, and each makes the run needed longer");
        nb.LeadLossToThem.Lost.Should().Be(3);
    }

    [Fact]
    public void A_Growth_With_Nothing_Heard_Grows_Again()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + (2 * Station.LeadStepSamples), "a key-up longer than one step loses everything still, so the lead-in grows again");
    }

    /// <summary>A report from the neighbour after another data burst of this station's.</summary>
    private static void Report(Station a, int format, bool failed = false)
    {
        a.NoteLeadBurstSent(Peer);
        a.NoteReportForLead(Peer, format, failed);
    }

    private static void StartTrial(Station a)
    {
        for (int i = 0; i < Station.LeadWindow; i++)
        {
            Report(a, LongOpening);
        }
    }

    [Fact]
    public void A_Trial_That_Gains_Nothing_Is_Dropped_And_Not_Repeated()
    {
        (Station a, _) = Fresh();
        StartTrial(a);
        a.LeadTrials.Should().Be(1);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadProbeSamples);

        for (int i = 0; i < Station.LeadWindow; i++)
        {
            Report(a, LongOpening);
        }

        a.LeadFor(Peer).Should().Be(Default, "three bursts at the trial's lead-in brought no rise");
        StartTrial(a);
        StartTrial(a);
        a.LeadTrials.Should().Be(1, "a trial is made once from each lead-in");
        a.LeadFor(Peer).Should().Be(Default);
    }

    [Fact]
    public void A_Trial_That_Opens_A_Full_Opening_Is_Kept_And_Not_Followed_By_Another()
    {
        (Station a, _) = Fresh();
        StartTrial(a);
        for (int i = 0; i < Station.LeadWindow; i++)
        {
            Report(a, FullOpening);
        }

        a.LeadTrialsKept.Should().Be(1);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadProbeSamples);

        StartTrial(a);
        a.LeadTrials.Should().Be(1, "the neighbour has recommended a full opening at the kept lead-in, so its start is not being lost");
        a.LeadFor(Peer).Should().Be(Default + Station.LeadProbeSamples);
    }

    [Fact]
    public void A_Failed_Report_Between_Wins_Starts_The_Wins_Again()
    {
        (Station a, _) = Fresh();
        StartTrial(a);
        Report(a, FullOpening);
        Report(a, FullOpening);
        a.NoteReportForLead(Peer, FullOpening, failed: true);
        Report(a, FullOpening);
        a.LeadTrialsKept.Should().Be(0, "the failed report broke the run of three");
        Report(a, FullOpening);
        Report(a, FullOpening);
        a.LeadTrialsKept.Should().Be(1);
    }

    [Fact]
    public void No_Trial_Once_The_Neighbour_Measures_The_Lead_Itself()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        nb.LeadMeasuredByThem = true;
        StartTrial(a);
        a.LeadTrials.Should().Be(0, "a neighbour that sends Lead items sees the key-up directly");
        a.LeadFor(Peer).Should().Be(Default);
    }

    [Fact]
    public void A_Trial_Cut_Short_By_The_Silence_Goes_Back()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        StartTrial(a);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadProbeSamples);
        nb.Reset();
        nb.LeadSamples.Should().Be(Default, "nothing was learned from the trial, so the lead-in goes back to where it started");
        nb.LeadProbeFrom.Should().Be(-1);
    }
}
