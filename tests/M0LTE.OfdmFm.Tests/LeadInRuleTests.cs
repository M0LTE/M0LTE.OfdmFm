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
        a.NoteSentForLead(Peer, 1, fullOpening ? FormatOpening.Full : FormatOpening.UpTo3000Hz);
        a.NoteHeardByForLead(Peer);
    }

    private static void HeardTimes(Station a, int times, bool fullOpening)
    {
        for (int i = 0; i < times; i++)
        {
            HeardAfter(a, fullOpening);
        }
    }

    [Fact]
    public void A_Growth_Heard_Only_On_Long_Openings_Grows_Until_Past_What_They_Hide_And_Is_Then_Undone()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples);
        HeardAfter(a, fullOpening: false);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples, "a long opening survives a cut start, so being heard on one confirms nothing");

        // The 3 kHz opening's three training symbols hide a key-up up to 132 ms longer than the lead-in it was heard at, 132 ms: the lead-in may grow to 264 ms.
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + (2 * Station.LeadStepSamples), "a key-up longer than one step may still hide behind the long opening");
        LoseAnswers(a, 3);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + (4 * Station.LeadStepSamples));
        a.LeadGrowthsUndone.Should().Be(0);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default, "past what the long opening could hide, and still no full opening heard: a short lead-in was not what lost them");
        a.LeadGrowthsUndone.Should().Be(1);
        LoseAnswers(a, 6);
        a.LeadFor(Peer).Should().Be(Default, "lost answers no longer grow it from there");
        nb.Reset();
        nb.LeadGrowBarred.Should().Be(-1, "until the ten-minute silence");
    }

    [Fact]
    public void One_Full_Opening_Heard_Does_Not_Confirm_A_Growth_And_Three_Do()
    {
        (Station a, _) = Fresh();
        a.Adaptation.NeighbourAt(Peer, a.Seconds).LeadLossFromThem.Add(lost: false);
        LoseAnswers(a, 3);
        HeardTimes(a, 2, fullOpening: true);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples, "full openings that get through now and then prove little");
        HeardAfter(a, fullOpening: true);
        a.LeadFor(Peer).Should().Be(Default + (2 * Station.LeadStepSamples), "three in a row confirm it, with the margin step");
    }

    [Fact]
    public void A_Confirmed_Growth_That_Loses_Answers_As_Often_As_Before_Is_Undone_Once()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        HeardTimes(a, 3, fullOpening: true);
        LoseAnswers(a, 3);
        HeardTimes(a, 3, fullOpening: true);
        a.LeadFor(Peer).Should().Be(Default + (2 * Station.LeadStepSamples), "confirmed");
        HeardTimes(a, 3, fullOpening: true);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default, "half the answers lost at the confirmed lead-in, as at the old one: the step was the path's");
        a.LeadGrowthsUndone.Should().Be(1);
        HeardTimes(a, 3, fullOpening: true);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default, "and not made again from there until the silence");
    }

    [Fact]
    public void A_Confirmed_Growth_That_Loses_Fewer_Answers_Is_Kept_And_Later_Losses_Are_The_Paths()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        HeardTimes(a, 3, fullOpening: true);
        int confirmed = Default + (2 * Station.LeadStepSamples);
        HeardTimes(a, 3, fullOpening: true);
        a.LeadFor(Peer).Should().Be(confirmed, "none lost since, against all three before");
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(confirmed, "at a lead-in shown to work the lost answers are the path's, and each makes the run needed longer");
        nb.LeadLossToThem.Lost.Should().Be(3, "each lost lone answer counted once");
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

    [Fact]
    public void An_Unconfirmed_Growth_Goes_Back_At_The_Silence()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadStepSamples);
        nb.Reset();
        nb.LeadSamples.Should().Be(Default, "nothing confirmed it");
        nb.LeadMarginOwed.Should().BeFalse();
    }

    [Fact]
    public void A_Data_Burst_Lost_At_A_Confirmed_Lead_In_Counts_Once()
    {
        (Station a, LinkNeighbour nb) = Fresh();
        Fill(ref nb.LeadLossFromThem, LeadLossWindow.Size, 0);
        LoseAnswers(a, 3);
        HeardTimes(a, 6, fullOpening: true);
        a.NoteLeadBurstSent(Peer);
        a.NoteAskForLead(Peer, 48000);
        a.NoteSentForLead(Peer, 52800, FormatOpening.Full, data: true);
        long query = 52800 + ChannelAccess.DetectionLatency + 48000 + 1;
        a.NoteQueryForLead(Peer, query, query + 4800);
        nb.LeadLossToThem.Count.Should().Be(1);
        nb.LeadLossToThem.Lost.Should().Be(1, "the data burst counted as sent is marked lost, not counted again");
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
    public void A_Trial_That_Improves_The_Reading_Steps_On_Up_To_What_The_Long_Opening_Hides()
    {
        (Station a, _) = Fresh();
        StartTrial(a);
        a.LeadFor(Peer).Should().Be(Default + Station.LeadProbeSamples);
        Report(a, 147);
        for (int i = 0; i < Station.LeadWindow; i++)
        {
            Report(a, 147);
        }

        a.LeadFor(Peer).Should().Be(Default + (3 * Station.LeadStepSamples), "the neighbour read this station better, so the trial takes another step");
        for (int i = 0; i < Station.LeadWindow; i++)
        {
            Report(a, 147);
        }

        a.LeadFor(Peer).Should().Be(Default, "no further rise, and the 3 kHz opening's 132 ms reached: the trial is dropped");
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
