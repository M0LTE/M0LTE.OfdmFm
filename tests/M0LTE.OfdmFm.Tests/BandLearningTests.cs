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
    public void A_band_once_narrowed_is_never_widened()
    {
        // The narrow measurement narrows the band; the flat wide one after it is a burst that decoded, and says the path can carry 8 kHz. It must not undo the
        // finding: the radio at the far end has not changed, and a wide format that once failed here will fail again.
        var station = new LinkAdaptation(1);
        station.HeardData(2, 1, 31, decoded: true, Profile(hz => hz <= 2000 ? 0 : hz >= 2600 ? -40 : -40 * (hz - 2000) / 600), now: 0);
        View(station).BandTop.Should().Be(5);

        station.HeardData(2, 1, 31, decoded: true, Profile(_ => 0), now: 10);

        View(station).BandTop.Should().Be(5, "the band only ever narrows");
        StandardFormats.Describe(station.ReportFor(2)!.Value).TopHz.Should().BeLessThanOrEqualTo(2000);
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
