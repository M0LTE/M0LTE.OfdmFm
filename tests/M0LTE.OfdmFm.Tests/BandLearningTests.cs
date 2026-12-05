using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The band a path carries, learned from the per-carrier estimates (packet-net/pdn-soundmodem#886): a steep drop across a band boundary narrows the band once two
/// measured bursts agree, a slope does not, a failed wide burst still teaches the top, and a low cut is found at the bottom.
/// </summary>
public class BandLearningTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;

    /// <summary>The Reading radio's shape in miniature: flat to 2 kHz, dead above 2.6 kHz.</summary>
    private static double Edge(double hz) => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600;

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

    /// <summary>Two measured bursts of the same profile, the guard's minimum gap apart: what a real edge looks like to the rules.</summary>
    private static void HeardTwice(LinkAdaptation station, double[] quality, double firstAt = 0.0)
    {
        station.HeardData(2, 1, 31, decoded: true, quality, now: firstAt);
        station.HeardData(2, 1, 31, decoded: true, quality, now: firstAt + 10.0);
    }

    [Fact]
    public void A_steep_drop_at_the_top_narrows_the_band_to_the_band_below_it()
    {
        // The Reading radio's shape in miniature: flat to 2 kHz, dead above 2.6 kHz. One burst could be a fade or an interferer at the top, so the edge is
        // taken only when a second measured burst agrees.
        double[] quality = Profile(Edge);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);
        View(station).BandTop.Should().Be(0, "one measured burst is not proof of an edge");

        station.HeardData(2, 1, 31, decoded: true, quality, now: 10);
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000, "the 3 kHz band and wider carry carriers the path does not");
        View(station).BandTop.Should().Be(5, "the 2 kHz band is the widest that fits, once two bursts agree");
    }

    [Fact]
    public void A_clean_opening_keeps_the_band_its_own_top_fits()
    {
        // Flat to 3 kHz and dead above: the 3 kHz band's own top is heard and so is its 3 kHz opening, so the band is 3 kHz and not one lower.
        double[] quality = Profile(hz => hz <= 3000 ? 0 : -40);
        var station = new LinkAdaptation(1);

        HeardTwice(station, quality);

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
        // A failed burst is only as trustworthy as any other single measurement, so the second one is what moves the band.
        var station = new LinkAdaptation(1);
        double[] low = Profile(hz => hz <= 1500 ? 0 : double.NaN);
        station.HeardData(2, 1, 192, decoded: true, low, now: 0);
        View(station).BandTop.Should().Be(0, "nothing above 1.5 kHz has been measured yet");

        double[] failed = Profile(Edge);
        station.HeardData(2, 1, 31, decoded: false, failed, now: 0.1);
        View(station).BandTop.Should().Be(0, "the failed burst's top carriers propose the edge, and one burst is not proof");

        station.HeardData(2, 1, 31, decoded: false, failed, now: 10);
        View(station).BandTop.Should().Be(5, "two failed bursts that agree narrow the band");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000);
    }

    [Fact]
    public void A_failed_burst_and_a_decoded_one_that_agree_narrow_together()
    {
        // The usual shape of a real cut: the wide burst fails at the top and proposes the edge, and the next measured burst agrees.
        var station = new LinkAdaptation(1);
        double[] edge = Profile(Edge);

        station.HeardData(2, 1, 31, decoded: false, edge, now: 0);
        View(station).BandTop.Should().Be(0, "the failed burst is a candidate only");

        station.HeardData(2, 1, 31, decoded: true, edge, now: 10);
        View(station).BandTop.Should().Be(5, "the decoded burst agrees within one band, a failed measurement counts, and the band narrows");
    }

    [Fact]
    public void One_bad_burst_on_a_good_path_does_not_narrow_the_top()
    {
        // One burst with a fade or an interferer near the top is not a changed radio. Requiring the same edge twice, with a good burst in between, keeps it
        // out of the session's learning: the good burst contradicts the candidate and drops it.
        var station = new LinkAdaptation(1);
        double[] bad = Profile(Edge);
        double[] good = Profile(_ => 0);

        station.HeardData(2, 1, 31, decoded: true, good, now: 0);
        station.HeardData(2, 1, 31, decoded: true, bad, now: 10);
        View(station).BandTop.Should().Be(0, "one bad burst is not proof");

        station.HeardData(2, 1, 31, decoded: true, good, now: 20);
        station.HeardData(2, 1, 31, decoded: true, bad, now: 30);
        View(station).BandTop.Should().Be(0, "the good burst contradicted the candidate, so this bad one starts again");
        station.ReportFor(2).Should().NotBeNull("the band is still the full one; the margin may and should still react to what the bad burst measured");
    }

    [Fact]
    public void One_failed_burst_on_a_good_path_does_not_narrow_the_top()
    {
        // The suspicion's sharpest case: a failed burst is measured through its coarse opening, and that was enough to narrow the band on its own. It is a
        // candidate like any other now, and the next good burst drops it.
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, Profile(_ => 0), now: 0);
        station.HeardData(2, 1, 31, decoded: false, Profile(Edge), now: 10);
        View(station).BandTop.Should().Be(0, "one failed burst is not proof");

        station.HeardData(2, 1, 31, decoded: true, Profile(_ => 0), now: 20);
        View(station).BandTop.Should().Be(0, "the good burst drops the candidate");
    }

    [Fact]
    public void A_real_cut_narrows_on_the_second_measured_burst()
    {
        // The stated number: two measured bursts. The first proposes, the second confirms, and the recommendation stops leaving the band.
        var station = new LinkAdaptation(1);
        double[] edge = Profile(Edge);

        station.HeardData(2, 1, 31, decoded: true, edge, now: 0);
        View(station).BandTop.Should().Be(0, "the first burst of a cut is not yet proof");

        station.HeardData(2, 1, 31, decoded: true, edge, now: 10);
        View(station).BandTop.Should().Be(5, "the second agreeing burst narrows the band");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000);
    }

    [Fact]
    public void Two_measurements_of_a_cut_closer_than_two_seconds_are_not_independent()
    {
        // One fade can straddle two bursts. A second burst less than two seconds after the first is not independent evidence, so it does not confirm;
        // the next one, far enough from the first, does.
        var station = new LinkAdaptation(1);
        double[] edge = Profile(Edge);

        station.HeardData(2, 1, 31, decoded: true, edge, now: 0);
        station.HeardData(2, 1, 31, decoded: true, edge, now: 0.5);
        View(station).BandTop.Should().Be(0, "half a second later can be the same event");

        station.HeardData(2, 1, 31, decoded: true, edge, now: 2.5);
        View(station).BandTop.Should().Be(5, "two seconds after the first measurement, the evidence is independent");
    }

    [Fact]
    public void A_candidate_edge_older_than_a_minute_is_relearned()
    {
        // Ageing: evidence does not sit around for ever. A burst a minute later starts the candidate again rather than confirming something stale.
        var station = new LinkAdaptation(1);
        double[] edge = Profile(Edge);

        station.HeardData(2, 1, 31, decoded: true, edge, now: 0);
        station.HeardData(2, 1, 31, decoded: true, edge, now: 61);
        View(station).BandTop.Should().Be(0, "the candidate has aged out; this burst starts a new one");

        station.HeardData(2, 1, 31, decoded: true, edge, now: 71);
        View(station).BandTop.Should().Be(5, "the fresh candidate is confirmed by the next burst");
    }

    [Fact]
    public void Two_bursts_a_band_apart_take_the_narrower_band()
    {
        // A measurement smeared across a corner can name a neighbouring band. The two agree within one band; the narrower is taken, because a band learned
        // too wide cannot be recovered within the session: a narrower format's payload says nothing about the carriers above it, so nothing would ever
        // measure the error. A band learned too narrow can still widen by one on proof.
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, Profile(Edge), now: 0);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 1500 ? 0 : -40), now: 10);
        View(station).BandTop.Should().Be(6, "2 kHz then 1.5 kHz agree within one band, and the narrower is taken");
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
        HeardTwice(station, Profile(Edge));
        View(station).BandTop.Should().Be(5);

        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 20);
        View(station).BandTop.Should().Be(5, "one burst is not proof");
        HeardDecoded(station, payload, opening, 30);
        View(station).BandTop.Should().Be(5, "two bursts are not proof");
        HeardDecoded(station, payload, opening, 40);

        View(station).BandTop.Should().Be(4, "three decoded bursts in a row widen the band by one");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(3000);
    }

    [Fact]
    public void A_widening_clears_a_narrowing_candidate()
    {
        // The two rules must not carry evidence across a band change. A candidate from before a widening is stale: the path has just proved the band above it.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        View(station).BandTop.Should().Be(5);

        double[] narrow = Profile(hz => hz <= 1500 ? 0 : -40);
        station.HeardData(2, 1, 31, decoded: true, narrow, now: 20);
        View(station).BandTop.Should().Be(5, "one burst is a candidate only");

        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 30);
        HeardDecoded(station, payload, opening, 40);
        HeardDecoded(station, payload, opening, 50);
        View(station).BandTop.Should().Be(4, "three decoded openings widen it and drop the stale 1.5 kHz candidate");

        station.HeardData(2, 1, 31, decoded: true, narrow, now: 60);
        View(station).BandTop.Should().Be(4, "the widening dropped the candidate, so this burst starts a new one");
        station.HeardData(2, 1, 31, decoded: true, narrow, now: 70);
        View(station).BandTop.Should().Be(6, "the fresh candidate is confirmed");
    }

    [Fact]
    public void A_narrowing_clears_the_widening_run()
    {
        // The other direction: two decoded openings are not carried through a narrowing, because the path has just proved the band below them.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 20);
        HeardDecoded(station, payload, opening, 30);
        View(station).BandTop.Should().Be(5);

        double[] narrow = Profile(hz => hz <= 1500 ? 0 : -40);
        station.HeardData(2, 1, 31, decoded: true, narrow, now: 40);
        station.HeardData(2, 1, 31, decoded: true, narrow, now: 50);
        View(station).BandTop.Should().Be(6, "two bursts confirm the 1.5 kHz edge and clear the two-burst widening run");

        HeardDecoded(station, payload, opening, 60);
        View(station).BandTop.Should().Be(6, "one burst is not three");
        HeardDecoded(station, payload, opening, 70);
        View(station).BandTop.Should().Be(6, "two bursts are not three");
        HeardDecoded(station, payload, opening, 80);
        View(station).BandTop.Should().Be(5, "three decoded openings after the narrowing widen it by one");
    }

    [Fact]
    public void A_band_above_beyond_eight_dB_does_not_widen_the_band()
    {
        // Reading's cliff after a 2 kHz band: the opening reaches 3 kHz but the carriers there are far below the passband. The 8 dB rule leaves the band alone.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));

        (double[] payload, double[] opening) = TwoKilohertzBurst(hz => hz <= 2000 ? 0 : -10);
        for (int i = 0; i < 6; i++)
        {
            HeardDecoded(station, payload, opening, 20 + i);
        }

        View(station).BandTop.Should().Be(5, "the band above is not within reach");
    }

    [Fact]
    public void A_burst_whose_opening_does_not_reach_the_next_band_says_nothing_about_widening()
    {
        // A 1.5 kHz format between the 2 kHz ones cannot see 3 kHz. It neither counts nor breaks the run, because it has nothing to say either way.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 20);
        HeardDecoded(station, payload, opening, 30);

        double[] low = Profile(hz => hz <= 1500 ? 0 : double.NaN);
        station.HeardDataClassified(2, 1, 192, decoded: true, low, 40, LinkAdaptation.Footing(192), false, null, null, LossClass.Decoded, low);

        HeardDecoded(station, payload, opening, 50);
        View(station).BandTop.Should().Be(4, "the 1.5 kHz burst did not break the run of three");
    }

    [Fact]
    public void A_failed_burst_breaks_the_run_of_decoded_bursts()
    {
        // "Three decoded bursts running": a failed burst in between means the path has to prove itself again.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 20);
        HeardDecoded(station, payload, opening, 30);

        station.HeardDataClassified(2, 1, 192, decoded: false, opening, 40, LinkAdaptation.Footing(192, opening: true), false, null, null, LossClass.WeakerPath, opening);

        HeardDecoded(station, payload, opening, 50);
        View(station).BandTop.Should().Be(5, "two decoded bursts then one failed one are not three running");

        HeardDecoded(station, payload, opening, 60);
        HeardDecoded(station, payload, opening, 70);
        View(station).BandTop.Should().Be(4, "three decoded bursts after the failure widen it");
    }

    [Fact]
    public void A_band_between_four_and_six_dB_does_not_flap()
    {
        // After the band has widened to 3 kHz, a path that sits 5 dB down at 4 kHz is beyond the 4 dB reach and inside the 6 dB top test that narrows. Six bursts leave it alone.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] payload, double[] opening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, payload, opening, 20);
        HeardDecoded(station, payload, opening, 30);
        HeardDecoded(station, payload, opening, 40);
        View(station).BandTop.Should().Be(4);

        // A 4 kHz format's opening is the full band, so it reaches 4 kHz; the path is 5 dB down there.
        const int fourKilohertz = 3 * StandardFormats.Rungs;
        double[] widePayload = Raw(hz => hz <= 4000 ? (hz <= 3000 ? 0 : -5) : double.NaN, LinkAdaptation.Footing(fourKilohertz));
        double[] wideOpening = Raw(hz => hz <= 3000 ? 0 : -5, LinkAdaptation.Footing(fourKilohertz, opening: true));
        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(2, 1, fourKilohertz, decoded: true, widePayload, 50 + i, LinkAdaptation.Footing(fourKilohertz), false, null, null, LossClass.Decoded, wideOpening);
        }

        View(station).BandTop.Should().Be(4, "5 dB down is outside the 4 dB reach and inside the 6 dB narrowing rule");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(13)]
    public void A_band_above_that_dips_7_to_13_dB_narrows_and_does_not_widen_back(int dipDb)
    {
        // Flat to 3 kHz, then dipDb down all the way up. The 6 dB top test takes 3 kHz as the band (main's 14 dB test carried the full band on a 7 to 13 dB dip), and the
        // 4 dB widening reach is not met by a band that sits 7 dB or more down, so bursts that decode and measure it never widen it back: the band sticks one band narrower than
        // main would carry. The cost is rate in the bands above 3 kHz that this path could hold at its dip; the unlike dip cases measure it.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(hz => hz <= 3000 ? 0 : -dipDb));
        View(station).BandTop.Should().Be(4, "the band's top is more than 6 dB down, so 3 kHz is the band");

        const int fourKilohertz = 3 * StandardFormats.Rungs;
        double[] payload = Raw(hz => hz <= 4000 ? (hz <= 3000 ? 0 : -dipDb) : double.NaN, LinkAdaptation.Footing(fourKilohertz));
        double[] opening = Raw(hz => hz <= 3000 ? 0 : -dipDb, LinkAdaptation.Footing(fourKilohertz, opening: true));
        for (int i = 0; i < 12; i++)
        {
            station.HeardDataClassified(2, 1, fourKilohertz, decoded: true, payload, 30 + (i * 10), LinkAdaptation.Footing(fourKilohertz), false, null, null, LossClass.Decoded, opening);
        }

        View(station).BandTop.Should().Be(4, "a band more than 4 dB down is never within reach, however many bursts measure it");
    }

    [Fact]
    public void A_band_above_that_dips_3_dB_widens_back()
    {
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] twoPayload, double[] twoOpening) = TwoKilohertzBurst(_ => 0.0);
        HeardDecoded(station, twoPayload, twoOpening, 20);
        HeardDecoded(station, twoPayload, twoOpening, 30);
        HeardDecoded(station, twoPayload, twoOpening, 40);
        View(station).BandTop.Should().Be(4);

        const int fourKilohertz = 3 * StandardFormats.Rungs;
        double[] payload = Raw(hz => hz <= 4000 ? (hz <= 3000 ? 0 : -3) : double.NaN, LinkAdaptation.Footing(fourKilohertz));
        double[] opening = Raw(hz => hz <= 3000 ? 0 : -3, LinkAdaptation.Footing(fourKilohertz, opening: true));
        for (int i = 0; i < 3; i++)
        {
            station.HeardDataClassified(2, 1, fourKilohertz, decoded: true, payload, 50 + i, LinkAdaptation.Footing(fourKilohertz), false, null, null, LossClass.Decoded, opening);
        }

        View(station).BandTop.Should().Be(3, "a band 3 dB down is within the 4 dB reach");
    }

    [Fact]
    public void A_payload_alone_does_not_widen_the_band()
    {
        // A decoded burst's own payload never reaches above its format's band. The rule reads the opening, which says what is above the payload; without
        // that measurement the burst cannot say the band above is reachable.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        (double[] payload, _) = TwoKilohertzBurst(_ => 0.0);

        for (int i = 0; i < 6; i++)
        {
            station.HeardDataClassified(2, 1, 5 * StandardFormats.Rungs, decoded: true, payload, 20 + i, LinkAdaptation.Footing(5 * StandardFormats.Rungs), false, null, null, LossClass.Decoded);
        }

        View(station).BandTop.Should().Be(5, "the payload says nothing above 2 kHz");
    }

    [Fact]
    public void Each_direction_learns_its_own_band()
    {
        // The path to one neighbour is narrow and the path to another wide: the band belongs to the direction, not to the station.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        station.HeardData(3, 1, 31, decoded: true, Profile(_ => 0), now: 0);

        View(station, 2).BandTop.Should().Be(5, "the narrow direction keeps its band");
        View(station, 3).BandTop.Should().Be(0, "the wide one is untouched");
    }

    [Fact]
    public void A_weaker_signal_lowers_the_rate_but_not_the_band()
    {
        // The edge stays where it is at any level. Once it is known, a path 12 dB weaker inside the same band must lower the rate and leave the band alone.
        var station = new LinkAdaptation(1);
        HeardTwice(station, Profile(Edge));
        int strong = station.ReportFor(2)!.Value;
        int band = View(station).BandTop;

        station.HeardData(2, 1, 31, decoded: true, Profile(hz => Edge(hz) - 12), now: 60);

        View(station).BandTop.Should().Be(band, "the edge has not moved");
        StandardFormats.Rate(station.ReportFor(2)!.Value).Should().BeLessThan(StandardFormats.Rate(strong), "the weaker path carries less");
    }

    [Fact]
    public void A_low_cut_is_found_at_the_bottom()
    {
        // A steep low cut at about 300 Hz; the passband above it is flat. As at the top, two measured bursts are needed.
        double[] quality = Profile(hz => hz < 300 ? -40 : 0);
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, quality, now: 0);
        View(station).LowEdgeHz.Should().Be(0, "one burst is not proof of a cut");

        station.HeardData(2, 1, 31, decoded: true, quality, now: 10);
        View(station).LowEdgeHz.Should().BeInRange(280, 330);
        station.ReportFor(2).Should().NotBeNull("the passband above the cut still carries a format");
    }

    [Fact]
    public void Two_low_edges_within_a_carrier_group_take_the_lower()
    {
        // A low edge raised too far has no widening rule and would last the session, so when two bursts name edges a few carriers apart the lower one is taken.
        var station = new LinkAdaptation(1);

        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz < 350 ? -40 : 0), now: 0);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz < 300 ? -40 : 0), now: 10);

        View(station).LowEdgeHz.Should().BeInRange(290, 320, "the 350 Hz and 300 Hz cuts agree within a carrier group, and the lower edge is taken");
    }

    [Fact]
    public void One_bad_burst_on_a_good_path_does_not_raise_the_low_edge()
    {
        // A tone or hum over the bottom few hundred hertz on one burst is not a cut in the radio. A flat burst between two bad ones drops the candidate.
        var station = new LinkAdaptation(1);
        double[] bad = Profile(hz => hz < 600 ? -40 : 0);
        double[] good = Profile(_ => 0);

        station.HeardData(2, 1, 31, decoded: true, good, now: 0);
        station.HeardData(2, 1, 31, decoded: true, bad, now: 10);
        View(station).LowEdgeHz.Should().Be(0, "one bad burst is not proof of a cut");

        station.HeardData(2, 1, 31, decoded: true, good, now: 20);
        station.HeardData(2, 1, 31, decoded: true, bad, now: 30);
        View(station).LowEdgeHz.Should().Be(0, "the good burst contradicted the candidate, so this bad one starts again");
    }
}
