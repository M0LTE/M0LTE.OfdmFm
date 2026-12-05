using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The opening a burst is sent on (packet-net/pdn-soundmodem#991): which of the older and payload-band openings goes out for a data burst, a lone report and a probe, given what
/// the neighbour has said about each direction of the path. No clock: every time is a number handed to the station.
/// </summary>
public class OpeningRuleTests
{
    private const int Neighbour = 2;
    private const double Now = 10.0;
    private const int TwoKilohertz = 5 * StandardFormats.Rungs + 5;
    private const int OneKilohertz = 7 * StandardFormats.Rungs + 5;
    private const int FourKilohertz = 3 * StandardFormats.Rungs + 5;
    private const int FiveKilohertz = 2 * StandardFormats.Rungs + 5;
    private const int Wide = 31;

    /// <summary>A station that has heard a capable neighbour once, with the band it measured from them and the format they last told it to send.</summary>
    private static Station Heard(int measuredBand, int toldFormat, double? capKhz = null)
    {
        var rig = new SimRig(2, seed: 1, occupiedBandwidthKhz: capKhz);
        Station station = rig.Stations[0];
        double[] quality = [.. Enumerable.Repeat(1.0, StandardFormats.FullBandCarriers)];
        station.Adaptation.HeardData(Neighbour, 1, Wide, true, quality, Now, capability: CapabilityFlags.MeasuresSoundings | CapabilityFlags.PayloadBandOpening);
        station.Adaptation.HeardReport(Neighbour, toldFormat, false, Now);
        station.Adaptation.NoteBandForTest(Neighbour, measuredBand, Now);
        return station;
    }

    [Fact]
    public void A_cut_in_one_direction_only_keeps_the_older_opening_in_the_other()
    {
        // This station measures the neighbour's path to it cut at 2 kHz, but the neighbour tells it to send at the top format: the path from this station is wide.
        // The old rule read the measured band as the band of this station's own transmissions and sent the 2 kHz opening here.
        Station station = Heard(measuredBand: 5, toldFormat: Wide);

        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo3000Hz, "the neighbour reads this direction wide");
        station.OpeningFor(OneKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo1500Hz, "the same for the 1 kHz format");
    }

    [Fact]
    public void A_neighbour_that_tells_a_narrow_format_while_the_measured_path_is_wide_keeps_the_older_opening()
    {
        // The neighbour hears this station cut (it tells a 2 kHz format) but this station measures the path from the neighbour wide: no agreement, so the older opening.
        Station station = Heard(measuredBand: 0, toldFormat: TwoKilohertz);

        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo3000Hz);
    }

    [Fact]
    public void A_path_cut_in_both_directions_sends_the_older_opening_as_the_once_a_minute_widening_probe()
    {
        Station station = Heard(measuredBand: 5, toldFormat: TwoKilohertz);

        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo3000Hz, "the first burst of the minute is the widening probe");
        station.OpeningFor(TwoKilohertz, Neighbour, Now + 2).Should().Be(FormatOpening.UpTo2000Hz, "the next is not");
    }

    [Fact]
    public void A_path_cut_in_both_directions_uses_the_2_and_1_kHz_openings()
    {
        Station two = Heard(measuredBand: 5, toldFormat: TwoKilohertz);
        two.OpeningFor(TwoKilohertz, Neighbour, Now + 1, allowProbe: false).Should().Be(FormatOpening.UpTo2000Hz, "both directions are cut at 2 kHz");

        Station one = Heard(measuredBand: 7, toldFormat: OneKilohertz);
        one.OpeningFor(OneKilohertz, Neighbour, Now + 1, allowProbe: false).Should().Be(FormatOpening.UpTo1000Hz, "both directions are cut at 1 kHz");
    }

    [Fact]
    public void An_uncut_path_keeps_the_older_opening_for_every_narrow_format()
    {
        Station station = Heard(measuredBand: 0, toldFormat: Wide);

        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo3000Hz);
        station.OpeningFor(OneKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo1500Hz);
        station.OpeningFor(FourKilohertz, Neighbour, Now + 1, allowProbe: false).Should().Be(FormatOpening.UpTo4000Hz, "the 4 kHz band still goes on its own opening");
    }

    [Fact]
    public void A_neighbour_not_yet_told_a_format_is_not_a_cut_path()
    {
        var rig = new SimRig(2, seed: 1);
        Station station = rig.Stations[0];
        double[] quality = [.. Enumerable.Repeat(1.0, StandardFormats.FullBandCarriers)];
        station.Adaptation.HeardData(Neighbour, 1, Wide, true, quality, Now, capability: CapabilityFlags.MeasuresSoundings | CapabilityFlags.PayloadBandOpening);
        station.Adaptation.NoteBandForTest(Neighbour, 5, Now);

        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1).Should().Be(FormatOpening.UpTo3000Hz, "no word on this direction yet");
    }

    [Fact]
    public void A_lone_report_keeps_the_older_opening_where_a_data_burst_takes_the_payload_band_one()
    {
        Station station = Heard(measuredBand: 0, toldFormat: Wide);

        station.OpeningFor(FourKilohertz, Neighbour, Now + 1, allowProbe: false).Should().Be(FormatOpening.UpTo4000Hz, "a data burst");
        station.OpeningFor(FourKilohertz, Neighbour, Now + 1, allowProbe: false, allowPayloadBand: false).Should().Be(FormatOpening.Full, "a lone report is on the older opening");
        station.OpeningFor(FiveKilohertz, Neighbour, Now + 1, allowProbe: false, allowPayloadBand: false).Should().Be(FormatOpening.Full);
        station.OpeningFor(TwoKilohertz, Neighbour, Now + 1, allowProbe: false, allowPayloadBand: false).Should().Be(FormatOpening.UpTo3000Hz);
    }

    [Fact]
    public void A_lone_report_falls_back_to_the_payload_band_opening_when_the_cap_leaves_the_older_one_illegal()
    {
        // At an 11 kHz cap the 4 and 5 kHz bands fit only on their own openings: the older full-band opening is over the cap.
        Station station = Heard(measuredBand: 0, toldFormat: Wide, capKhz: 11.0);

        station.OpeningFor(FourKilohertz, Neighbour, Now + 1, allowProbe: false, allowPayloadBand: false).Should().Be(FormatOpening.UpTo4000Hz);
        station.OpeningFor(FiveKilohertz, Neighbour, Now + 1, allowProbe: false, allowPayloadBand: false).Should().Be(FormatOpening.UpTo5000Hz);
        station.OpeningFor(FourKilohertz, Neighbour, Now + 1, allowProbe: false).Should().Be(FormatOpening.UpTo4000Hz, "a data burst takes it too");
    }

    [Fact]
    public void A_neighbour_without_the_bit_or_not_heard_gets_the_older_opening_for_a_report_and_a_burst()
    {
        var rig = new SimRig(2, seed: 1);
        Station station = rig.Stations[0];
        station.OpeningFor(FourKilohertz, Neighbour, Now, allowProbe: false).Should().Be(FormatOpening.Full, "nothing is known of the neighbour");
        station.OpeningFor(FourKilohertz, 0, Now, allowProbe: false).Should().Be(FormatOpening.Full, "a burst to everyone");
    }
}
