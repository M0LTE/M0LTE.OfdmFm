using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/pdn-soundmodem#991 review, finding 2: a capable pair whose learned band is narrow sends the older, wider opening now and
/// then, so the widening rule gets an opening that reaches above the band. One data burst a minute is the probe; the next burst the
/// same minute keeps the payload-band opening.
/// </summary>
public class WideningProbeTests
{
    private static readonly int Format = (3 * StandardFormats.Rungs) + 15; // the 4 kHz band

    [Fact]
    public void A_narrow_capable_pair_probes_with_the_older_opening_once_a_minute()
    {
        var rig = new SimRig(2, seed: 1);
        int word = CapabilityFlags.MeasuresSoundings | CapabilityFlags.PayloadBandOpening;
        rig.Stations[0].Adaptation.NoteCapabilityForTest(2, word, 0.0);
        rig.Stations[1].Adaptation.NoteCapabilityForTest(1, word, 0.0);
        rig.Stations[0].Adaptation.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        nb!.BandTop = 3; // the 4 kHz band
        nb.ReportFormat = Format;
        nb.ReportTime = 0.0;
        nb.Recommended = Format;
        nb.Told = Format;

        rig.RunTo(6);
        rig.Send(1, 2, 1);
        rig.RunTo(10);

        rig.Stations[0].LastSentOpening.Should().Be(StandardFormats.Describe(Format).Opening,
            "the first data burst of the minute carries the older, wider opening as the widening probe");
        rig.Stations[0].LastSentOpening.Should().Be(FormatOpening.Full, "the 4 kHz band's older opening is the full band");

        rig.RunTo(40);
        rig.Send(1, 2, 2);
        rig.RunTo(45);

        rig.Stations[0].LastSentOpening.Should().Be(FormatOpening.UpTo4000Hz,
            "the next burst the same minute keeps the 4 kHz payload-band opening");
    }
}
