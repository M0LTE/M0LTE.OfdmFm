using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The lead-in learned per neighbour (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123) where the receivers have a carrier indication and so measure the lead they are given: the control's lead-in shortens to
/// the floor, and the key-up end's grows to its radio's 150 ms and the margin. Gated with the other unlike-radio cases; eight seeds each.
/// </summary>
public class UnlikeRadioLeadInTests
{
    [Fact]
    public void Two_Radios_That_Key_Up_At_Once_Shorten_Their_Lead_In_And_Lose_Nothing()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.ControlWithCarrierIndication);

        foreach (UnlikeRun run in runs)
        {
            run.LeadOneMs.Should().Be(Station.LeadFloorSamples / 48.0, "the far end measures 78 ms of lead against a 10 ms late indication, so the lead-in comes down to the floor, 72 ms");
            run.LeadTwoMs.Should().Be(Station.LeadFloorSamples / 48.0);
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                d.Delivered.Should().Be(d.Offered, "a shorter lead-in costs nothing on a good path");
                d.SettledRate.Should().Be(StandardFormats.Rate(31));
                d.Duplicates.Should().Be(0);
            }
        }
    }

    [Fact]
    public void A_Slow_Key_Up_Measured_By_The_Far_End_Sets_The_Lead_In_To_It_And_The_Margin()
    {
        UnlikeRadioTable.Gate();
        List<UnlikeRun> runs = UnlikeRadioTable.Over_Seeds(UnlikeCase.LostFirst150msWithCarrierIndication);

        foreach (UnlikeRun run in runs)
        {
            run.LeadTwoMs.Should().Be(180, "the key-up end's lead-in covers its radio's 150 ms, the indication's 10 ms and the 20 ms margin, to the next 4 ms");
            run.LeadOneMs.Should().Be(Station.LeadFloorSamples / 48.0, "the other end's comes down to the floor");
            run.OneToTwo.Delivered.Should().BeGreaterThanOrEqualTo(run.OneToTwo.Offered - 1);
            run.TwoToOne.Delivered.Should().BeGreaterThanOrEqualTo(run.TwoToOne.Offered - 2, "only the bursts before the lead-in has grown are lost");
            run.OneToTwo.Duplicates.Should().Be(0);
            run.TwoToOne.Duplicates.Should().Be(0);
        }
    }
}
