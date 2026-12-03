using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The band a path carries, learned from the per-carrier estimates (packet-net/pdn-soundmodem#886): a steep drop across a band boundary narrows the band, a slope does not,
/// a failed wide burst still teaches the top, and a low cut is found at the bottom.
/// </summary>
public class BandLearningTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;

    /// <summary>A full-band quality profile: <paramref name="db"/> at each carrier, from the frequency in Hz.</summary>
    private static double[] Profile(Func<double, double> db)
    {
        var quality = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            // bins of 48000/2048 from bin 9, as the station's own carriers are
            double hz = (i + 9) * 48000.0 / 2048.0;
            quality[i] = Math.Pow(10.0, db(hz) / 10.0);
        }

        return quality;
    }

    private static LinkNeighbour View(LinkAdaptation station, byte neighbour = 2)
    {
        station.TryGetNeighbour(neighbour, out LinkNeighbour? view).Should().BeTrue();
        return view!;
    }

    /// <summary>A quality profile as the rules see it: <paramref name="db"/> is the path's level, and <paramref name="footingDb"/> the extra power the measured part of the burst has per carrier.</summary>
    private static double[] Raw(Func<double, double> db, double footingDb) => Profile(hz => db(hz) + footingDb);

    /// <summary>The payload and opening quality of a decoded 2 kHz format: the payload never reaches above its own band; the opening reaches 3 kHz.</summary>
    private static (double[] Payload, double[] Opening) TwoKilohertzBurst(Func<double, double> db)
    {
        const int format = 5 * StandardFormats.Rungs;
        double payloadFooting = LinkAdaptation.Footing(format);
        double openingFooting = LinkAdaptation.Footing(format, opening: true);
        double[] payload = Raw(hz => hz <= 2000 ? db(hz) : double.NaN, payloadFooting);
        double[] opening = Raw(hz => hz <= 3000 ? db(hz) : double.NaN, openingFooting);
        return (payload, opening);
    }

    private static LinkReport? HeardDecoded(LinkAdaptation station, double[] payload, double[] opening, double now)
    {
        const int format = 5 * StandardFormats.Rungs;
        return station.HeardDataClassified(2, 1, format, decoded: true, payload, now, LinkAdaptation.Footing(format), false, null, null, LossClass.Decoded, opening);
    }

    [Fact]
    public void A_steep_drop_at_the_top_narrows_the_band_to_the_band_below_it()
    {
        // The Reading radio's shape in miniature: flat to 2 kHz, dead above 2.6 kHz.
        double[] quality = Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000, "the 3 kHz band and wider carry carriers the path does not");
        View(station).BandTop.Should().Be(5, "the 2 kHz band is the widest that fits");
    }

    [Fact]
    public void A_clean_opening_keeps_the_band_its_own_top_fits()
    {
        // Flat to 3 kHz and dead above: the 3 kHz band's own top is heard and so is its 3 kHz opening, so the band is 3 kHz and not one lower.
        double[] quality = Profile(hz => hz <= 3000 ? 0 : -40);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);

        View(station).BandTop.Should().Be(4, "both the 3 kHz band and its opening are heard");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(3000);
    }

    [Fact]
    public void A_slope_is_not_an_edge()
    {
        // About 6 dB an octave, as a wide radio's receive path falls without a knee. It steps 2 or 3 dB a band: far down at the top, but no edge anywhere.
        double[] quality = Profile(hz => -6.0 * Math.Log2(Math.Max(hz, 1000.0) / 1000.0));
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);

        View(station).BandTop.Should().Be(0, "a gentle slope is a level, not a band edge");
    }

    [Fact]
    public void A_narrow_burst_says_nothing_about_the_bands_above_it()
    {
        // A first-contact burst keeps to 1.5 kHz. It cannot say that the path stops there, and it must not: a link starts on that burst, and a band learned
        // from it would never widen again.
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 192, decoded: true, Profile(hz => hz <= 1500 ? 0 : double.NaN), now: 0);

        View(station).BandTop.Should().Be(0, "the bands above were not measured");
    }

    [Fact]
    public void A_failed_wide_burst_still_teaches_the_top_of_the_band()
    {
        // The first, narrow burst measures only the low carriers. The wide burst that fails at the top carries the news about it, which #886 found was thrown away.
        var station = new LinkAdaptation(1);
        double[] low = Profile(hz => hz <= 1500 ? 0 : double.NaN);
        station.HeardData(2, 1, 192, decoded: true, low, now: 0);
        View(station).BandTop.Should().Be(0, "nothing above 1.5 kHz has been measured yet");

        double[] failed = Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600);
        station.HeardData(2, 1, 31, decoded: false, failed, now: 0.1);

        View(station).BandTop.Should().Be(5, "the failed burst's top carriers narrow the band");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000);
    }

    [Fact]
    public void A_weak_signal_is_not_an_edge()
    {
        // Flat and far down: a path 25 dB weaker is still a path carrying all 8 kHz. Only a slope across a boundary narrows a band, not a level.
        double[] quality = Profile(_ => -25.0);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);

        View(station).BandTop.Should().Be(0, "a weak signal carries the same band");
        View(station).LowEdgeHz.Should().Be(0, "and the bottom of it");
    }

    [Fact]
    public void A_band_widens_by_one_after_three_decoded_bursts_whose_openings_reach_the_next()
    {
        // The receiver's path was cut and is now flat. The payload stays inside 2 kHz, but the opening reaches 3 kHz, and three decoded bursts in a row that
        // measure it within reach of the passband widen the band by one: the rule of design section 4.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        View(station).BandTop.Should().Be(5);

        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 10);
        View(station).BandTop.Should().Be(5, "one burst is not proof");
        HeardDecoded(station, payload, opening, 20);
        View(station).BandTop.Should().Be(5, "two bursts are not proof");
        HeardDecoded(station, payload, opening, 30);

        View(station).BandTop.Should().Be(4, "three decoded bursts in a row widen the band by one");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(3000);
    }

    [Fact]
    public void A_band_above_beyond_eight_dB_does_not_widen_the_band()
    {
        // Reading's cliff after a 2 kHz band: the opening reaches 3 kHz but the carriers there are far below the passband. The 8 dB rule leaves the band alone.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);

        (double[] payload, double[] opening) = TwoKilohertzBurst(hz => hz <= 2000 ? 0 : -10);
        for (int i = 0; i < 6; i++)
        {
            HeardDecoded(station, payload, opening, 10 + i);
        }

        View(station).BandTop.Should().Be(5, "the band above is not within reach");
    }

    [Fact]
    public void A_burst_whose_opening_does_not_reach_the_next_band_says_nothing_about_widening()
    {
        // A 1.5 kHz format between the 2 kHz ones cannot see 3 kHz. It neither counts nor breaks the run, because it has nothing to say either way.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 10);
        HeardDecoded(station, payload, opening, 20);

        double[] low = Profile(hz => hz <= 1500 ? 0 : double.NaN);
        station.HeardDataClassified(2, 1, 192, decoded: true, low, 30, LinkAdaptation.Footing(192), false, null, null, LossClass.Decoded, low);

        HeardDecoded(station, payload, opening, 40);
        View(station).BandTop.Should().Be(4, "the 1.5 kHz burst did not break the run of three");
    }

    [Fact]
    public void A_failed_burst_breaks_the_run_of_decoded_bursts()
    {
        // "Three decoded bursts running": a failed burst in between means the path has to prove itself again.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 10);
        HeardDecoded(station, payload, opening, 20);

        station.HeardDataClassified(2, 1, 192, decoded: false, opening, 30, LinkAdaptation.Footing(192, opening: true), false, null, null, LossClass.WeakerPath, opening);

        HeardDecoded(station, payload, opening, 40);
        View(station).BandTop.Should().Be(5, "two decoded bursts then one failed one are not three running");

        HeardDecoded(station, payload, opening, 50);
        HeardDecoded(station, payload, opening, 60);
        View(station).BandTop.Should().Be(4, "three decoded bursts after the failure widen it");
    }

    [Fact]
    public void A_band_between_eight_and_fourteen_dB_does_not_flap()
    {
        // After the band has widened to 3 kHz, a path that sits 10 dB down at 4 kHz is beyond the 8 dB reach and not yet the 14 dB step that narrows. Six bursts leave it alone.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 10);
        HeardDecoded(station, payload, opening, 20);
        HeardDecoded(station, payload, opening, 30);
        View(station).BandTop.Should().Be(4);

        // A 4 kHz format's opening is the full band, so it reaches 4 kHz; the path is 10 dB down there.
        const int fourKilohertz = 3 * StandardFormats.Rungs;
        double[] widePayload = Raw(hz => hz <= 4000 ? (hz <= 3000 ? 0 : -10) : double.NaN, LinkAdaptation.Footing(fourKilohertz));
        double[] wideOpening = Raw(hz => hz <= 3000 ? 0 : -10, LinkAdaptation.Footing(fourKilohertz, opening: true));
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(2, 1, fourKilohertz, decoded: true, widePayload, 40 + i, LinkAdaptation.Footing(fourKilohertz), false, null, null, LossClass.Decoded, wideOpening);
        }

        View(station).BandTop.Should().Be(4, "10 dB down is outside the 8 dB reach and inside the 14 dB narrowing rule");
    }

    [Fact]
    public void A_payload_alone_does_not_widen_the_band()
    {
        // A decoded burst's own payload never reaches above its format's band. The rule reads the opening, which says what is above the payload; without
        // that measurement the burst cannot say the band above is reachable.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        (double[] payload, _) = TwoKilohertzBurst(_ => 0.0);

        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(2, 1, 5 * StandardFormats.Rungs, decoded: true, payload, 10 + i, LinkAdaptation.Footing(5 * StandardFormats.Rungs), false, null, null, LossClass.Decoded);
        }

        View(station).BandTop.Should().Be(5, "the payload says nothing above 2 kHz");
    }

    [Fact]
    public void Each_direction_learns_its_own_band()
    {
        // The path to one neighbour is narrow and the path to another wide: the band belongs to the direction, not to the station.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        station.HeardData(3, 1, 31, decoded: true, Profile(_ => 0), now: 0);

        View(station, 2).BandTop.Should().Be(5, "the narrow direction keeps its band");
        View(station, 3).BandTop.Should().Be(0, "the wide one is untouched");
    }

    [Fact]
    public void A_weaker_signal_lowers_the_rate_but_not_the_band()
    {
        // The edge stays where it is at any level. Once it is known, a path 12 dB weaker inside the same band must lower the rate and leave the band alone.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        int strong = station.ReportFor(2)!.Value;
        int band = View(station).BandTop;

        station.HeardData(2, 1, 31, decoded: true, Profile(hz => (hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600) - 12), now: 60);

        View(station).BandTop.Should().Be(band, "the edge has not moved");
        StandardFormats.Rate(station.ReportFor(2)!.Value).Should().BeLessThan(StandardFormats.Rate(strong), "the weaker path carries less");
    }

    [Fact]
    public void A_low_cut_is_found_at_the_bottom()
    {
        // A steep low cut at about 300 Hz; the passband above it is flat.
        double[] quality = Profile(hz => hz < 300 ? -40 : 0);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);

        View(station).LowEdgeHz.Should().BeInRange(280, 330);
        station.ReportFor(2).Should().NotBeNull("the passband above the cut still carries a format");
    }
}
