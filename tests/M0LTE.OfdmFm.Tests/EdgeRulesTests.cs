using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The adaptation rules over sixteen top edges, four low edges and 2048 formats (M0LTE.OfdmFm#158): how each edge is learned and let go, how results are shared between near formats, when a recommendation
/// changes and when a neighbour is told, and what a sender does with one its own cap does not allow. What a probe adds is in <see cref="ProbeRulesTests"/>.
/// </summary>
public class EdgeRulesTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;
    private const int Sender = 2;

    internal static double Hz(int carrier) => (carrier + StandardFormats.FirstToneBin) * StandardFormats.BinHz;

    /// <summary>A path's quality on each carrier from its level at each frequency; NaN stays NaN, negative infinity is nothing.</summary>
    internal static double[] Path(Func<double, double> db, double footingDb = 0)
    {
        var quality = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            double v = db(Hz(i));
            quality[i] = double.IsNaN(v) ? double.NaN : double.IsNegativeInfinity(v) ? 0.0 : Math.Pow(10.0, (v + footingDb) / 10.0);
        }

        return quality;
    }

    internal static LinkNeighbour View(LinkAdaptation station)
    {
        station.TryGetNeighbour(Sender, out LinkNeighbour? view).Should().BeTrue();
        return view!;
    }

    /// <summary>A decoded burst of <paramref name="format"/> on this path as the station gives it to the rules: the payload's tones, the opening's outside them, and the low edges' own reading.</summary>
    internal static LinkReport? Decoded(LinkAdaptation station, int format, Func<double, double> path, double now)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double footing = LinkAdaptation.Footing(format);
        double openingFooting = LinkAdaptation.Footing(format, opening: true);
        double openingTop = Hz(StandardFormats.OpeningCarriers(spec.Opening) - 1);
        double first = Hz(spec.FirstCarrier);
        double last = Hz(spec.FirstCarrier + spec.Carriers - 1);
        double[] payload = Path(hz => hz >= first && hz <= last ? path(hz) : double.NaN, footing);
        double[] opening = Path(hz => hz <= openingTop ? path(hz) : double.NaN, openingFooting);
        var low = new double[StandardFormats.Lows];
        for (int l = 0; l < low.Length; l++)
        {
            low[l] = Enumerable.Range(4 * l, 4).Average(i => opening[i]);
        }

        return station.HeardDataClassified(Sender, 1, format, true, payload, now, footing, false, null, null, LossClass.Decoded, opening, low);
    }

    private static LinkReport? Failed(LinkAdaptation station, int format, Func<double, double> path, double now, LossClass loss = LossClass.TooAmbitious)
    {
        double openingTop = Hz(StandardFormats.OpeningCarriers(StandardFormats.Describe(format).Opening) - 1);
        double footing = LinkAdaptation.Footing(format, opening: true);
        return station.HeardDataClassified(Sender, 1, format, false, Path(hz => hz <= openingTop ? path(hz) : double.NaN, footing), now, footing, loss == LossClass.Sudden, null, null, loss);
    }

    // ---- top edge ----

    public static IEnumerable<object[]> Tops() => Enumerable.Range(0, StandardFormats.Tops).Select(t => new object[] { t });

    [Theory]
    [MemberData(nameof(Tops))]
    public void A_Wall_At_Any_Of_The_Sixteen_Tops_Is_Learned_As_That_Top_By_Two_Measurements(int top)
    {
        double lastHz = Hz(StandardFormats.Describe(StandardFormats.Number(0, top, 0)).LastBin - StandardFormats.FirstToneBin);
        var station = new LinkAdaptation(1);
        Decoded(station, 31, hz => hz <= lastHz + 1 ? 20 : -20, 0);
        View(station).TopEdge.Should().Be(0, "one measurement is not proof");
        Decoded(station, 31, hz => hz <= lastHz + 1 ? 20 : -20, 10);
        View(station).TopEdge.Should().Be(top);
    }

    [Theory]
    [InlineData(6.0)]
    [InlineData(12.0)]
    public void A_Tilt_Is_Not_An_Edge_However_Far_Down_It_Goes(double dbAnOctave)
    {
        var station = new LinkAdaptation(1);
        for (int i = 0; i < 6; i++)
        {
            Decoded(station, 31, hz => 30 - (dbAnOctave * Math.Log2(Math.Max(hz, 500) / 500)), 10 * i);
        }

        View(station).TopEdge.Should().Be(0);
    }

    [Fact]
    public void A_Wall_Seen_By_A_Burst_That_Stops_At_3_kHz_Is_Learned_And_One_It_Cannot_See_Past_Is_Not()
    {
        // The tones over 1.2 to 1.4 times the top are not all there; those over 1.1 times it are enough when there are six.
        var station = new LinkAdaptation(1);
        int upTo3k = StandardFormats.Number(0, 7, 20);
        Decoded(station, upTo3k, hz => hz <= 2510 ? 20 : -20, 0);
        Decoded(station, upTo3k, hz => hz <= 2510 ? 20 : -20, 10);
        StandardFormats.TopHz(View(station).TopEdge).Should().Be(2500);

        var other = new LinkAdaptation(1);
        Decoded(other, upTo3k, hz => hz <= 3010 ? 20 : -20, 0);
        Decoded(other, upTo3k, hz => hz <= 3010 ? 20 : -20, 10);
        View(other).TopEdge.Should().Be(0, "the burst has nothing above 3 kHz to show");
    }

    [Fact]
    public void Two_Proposals_Agree_Within_A_Ratio_Of_One_And_A_Half_And_The_Narrower_Is_Taken()
    {
        var station = new LinkAdaptation(1);
        Decoded(station, 31, hz => hz <= 3010 ? 20 : -20, 0);
        Decoded(station, 31, hz => hz <= 2010 ? 20 : -20, 10);
        StandardFormats.TopHz(View(station).TopEdge).Should().Be(2000);

        var other = new LinkAdaptation(1);
        Decoded(other, 31, hz => hz <= 3510 ? 20 : -20, 0);
        Decoded(other, 31, hz => hz <= 2010 ? 20 : -20, 10);
        View(other).TopEdge.Should().Be(0, "3.5 and 2 kHz are not the same edge");
        Decoded(other, 31, hz => hz <= 2010 ? 20 : -20, 20);
        StandardFormats.TopHz(View(other).TopEdge).Should().Be(2000, "the later one was the start of new evidence");
    }

    [Fact]
    public void A_Cleared_Path_Widens_Straight_To_What_Three_Openings_Show()
    {
        var station = new LinkAdaptation(1);
        Decoded(station, 31, hz => hz <= 1760 ? 20 : -20, 0);
        Decoded(station, 31, hz => hz <= 1760 ? 20 : -20, 10);
        StandardFormats.TopHz(View(station).TopEdge).Should().Be(1750);
        int format = View(station).Recommended!.Value;
        StandardFormats.Describe(format).Opening.Should().Be(FormatOpening.UpTo3000Hz);
        for (int i = 0; i < 3; i++)
        {
            StandardFormats.TopHz(View(station).TopEdge).Should().Be(1750, "burst {0}", i);
            Decoded(station, format, _ => 20, 20 + (10 * i));
        }

        StandardFormats.TopHz(View(station).TopEdge).Should().Be(3000, "the openings show all of what they reach");

        // and the tones that were behind the wall are worth what the openings showed, or no wider format would ever be chosen
        for (int i = 0; i < 3; i++)
        {
            Decoded(station, View(station).Recommended!.Value, _ => 20, 60 + (10 * i));
        }

        StandardFormats.Describe(View(station).Recommended!.Value).TopHz.Should().Be(3000);
    }

    [Fact]
    public void A_Full_Band_Opening_Widens_A_Learned_Top_By_As_Much_As_It_Shows()
    {
        var station = new LinkAdaptation(1);
        Decoded(station, 31, hz => hz <= 4010 ? 20 : -20, 0);
        Decoded(station, 31, hz => hz <= 4010 ? 20 : -20, 10);
        StandardFormats.TopHz(View(station).TopEdge).Should().Be(4000);
        for (int i = 0; i < 3; i++)
        {
            Decoded(station, StandardFormats.Number(0, 5, 24), _ => 20, 20 + (10 * i));
        }

        View(station).TopEdge.Should().Be(0);
    }

    // ---- low edge ----

    [Theory]
    [InlineData(300.0, 1)]
    [InlineData(395.0, 2)]
    [InlineData(490.0, 3)]
    [InlineData(700.0, 3)]
    public void A_Low_Cut_Is_Learned_As_The_Step_That_Clears_It_And_None_Below_It_Is_Recommended(double cutHz, int low)
    {
        double Cut(double hz) => hz >= cutHz ? 25 : -15;
        var station = new LinkAdaptation(1);
        Decoded(station, 31, Cut, 0);
        View(station).LowEdge.Should().Be(0, "one measurement is not proof");
        Decoded(station, 31, Cut, 10);
        View(station).LowEdge.Should().Be(low);
        for (int i = 2; i < 6; i++)
        {
            int format = View(station).Recommended!.Value;
            StandardFormats.Describe(format).Low.Should().BeGreaterThanOrEqualTo(low);
            Decoded(station, format, Cut, 10 * i);
        }

        View(station).LowEdge.Should().Be(low, "a payload that starts at the edge says nothing of what is under it");
    }

    [Fact]
    public void A_Cut_Between_Two_Low_Edges_Settles_On_One_And_Stays()
    {
        // a slope that puts each step's first four tones a few dB apart, at every place a corner can fall
        for (double corner = 260; corner <= 520; corner += 10)
        {
            foreach (double slope in new[] { 12.0, 24, 48 })
            {
                double Cut(double hz) => 25 - (hz < corner ? slope * Math.Log2(corner / hz) : 0);
                var station = new LinkAdaptation(1);
                Decoded(station, 31, Cut, 0);
                Decoded(station, 31, Cut, 10);
                int settled = View(station).LowEdge;
                for (int i = 2; i < 20; i++)
                {
                    Decoded(station, View(station).Recommended!.Value, Cut, 10 * i);
                    View(station).LowEdge.Should().Be(settled, "corner {0} Hz, {1} dB an octave, burst {2}", corner, slope, i);
                }
            }
        }
    }

    [Fact]
    public void A_Low_Edge_Comes_Down_One_Step_For_Every_Three_Openings_That_Show_The_Step_Below()
    {
        double Cut(double hz) => hz >= 490 ? 25 : -15;
        var station = new LinkAdaptation(1);
        Decoded(station, 31, Cut, 0);
        Decoded(station, 31, Cut, 10);
        View(station).LowEdge.Should().Be(3);
        for (int i = 1; i <= 9; i++)
        {
            Decoded(station, View(station).Recommended!.Value, _ => 25, 10 + (10 * i));
            View(station).LowEdge.Should().Be(3 - (i / 3), "burst {0}", i);
        }
    }

    // ---- results shared between near formats ----

    [Fact]
    public void Results_Are_Shared_With_Formats_Half_A_Step_And_One_Rung_Away_And_No_Others()
    {
        int shared = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            short[] near = LinkAdaptation.EvidenceOf(n).ToArray();
            near.Should().Contain((short)n);
            near.Should().OnlyHaveUniqueItems();
            shared += near.Length - 1;
            foreach (short other in near)
            {
                double ratio = StandardFormats.Rate(other) / StandardFormats.Rate(n);
                ratio.Should().BeInRange(1 / 1.0640, 1.0640);
                Math.Abs(StandardFormats.Describe(other).Rung - StandardFormats.Describe(n).Rung).Should().BeLessThanOrEqualTo(1);
                (other == n || other != StandardFormats.FirstContact).Should().BeTrue("the first-contact format is evidence for nothing else");
            }

            if (FirstList.Has(n))
            {
                near.Count(o => FirstList.Has(o)).Should().Be(1, "no two of the first list's formats are near enough, format {0}", n);
            }
        }

        ((double)shared / StandardFormats.Count).Should().BeInRange(6, 10, "enough company for results to add up");
    }

    [Fact]
    public void A_Rate_That_Worked_On_Other_Edges_Is_Not_New_And_Its_Failure_Sets_No_Hold()
    {
        int worked = StandardFormats.Number(0, 7, 20);
        int near = LinkAdaptation.EvidenceOf(worked).ToArray().First(o => StandardFormats.Describe(o).Top != 7 && StandardFormats.Rate(o) > StandardFormats.Rate(worked));
        var station = new LinkAdaptation(1);
        for (int i = 0; i < 4; i++)
        {
            Decoded(station, worked, _ => 20, i);
        }

        Failed(station, near, _ => 20, 5);
        View(station).Hold.Should().BeNull();
        View(station).Cap.Should().NotBeNull("the cap is for any failure held against the path");

        int far = StandardFormats.Number(0, 7, 23);
        Failed(station, far, _ => 20, 6);
        View(station).Hold.Should().NotBeNull("that rate has never worked");
    }

    // ---- cap ----

    [Fact]
    public void The_Cap_Is_The_Faster_Of_A_Rung_Down_And_The_Fastest_That_Decoded_Lately_Half_A_Step_Under()
    {
        int failed = StandardFormats.Number(0, 0, 20);
        double rate = StandardFormats.Rate(failed);
        int[] order = [.. Enumerable.Range(0, StandardFormats.Count).OrderByDescending(StandardFormats.Rate)];
        int tooNear = order.First(n => StandardFormats.Rate(n) < rate / 1.02);
        int nearEnough = order.First(n => StandardFormats.Rate(n) < rate / 1.07);

        var station = new LinkAdaptation(1);
        Decoded(station, tooNear, _ => 20, 0);
        Failed(station, failed, _ => 20, 1);
        View(station).Cap.Should().Be(failed - 1, "one that worked 2 percent under is no reason to stay there");

        station = new LinkAdaptation(1);
        Decoded(station, nearEnough, _ => 20, 0);
        Failed(station, failed, _ => 20, 1);
        View(station).Cap.Should().Be(nearEnough, "7 percent under is over half a step, and faster than a rung down");

        station = new LinkAdaptation(1);
        Decoded(station, nearEnough, _ => 20, 0);
        Failed(station, failed, _ => 20, 31);
        View(station).Cap.Should().Be(failed - 1, "it decoded more than 30 s ago");
    }

    [Fact]
    public void A_Failed_First_Contact_Burst_Caps_Nothing_When_Something_Faster_Has_Just_Decoded()
    {
        var station = new LinkAdaptation(1);
        for (int i = 0; i < 4; i++)
        {
            Decoded(station, 31, _ => 40, i);
        }

        int before = View(station).Recommended!.Value;
        Failed(station, StandardFormats.FirstContact, _ => 40, 5);
        View(station).Cap.Should().BeNull();
        View(station).Recommended.Should().Be(before);

        Failed(station, StandardFormats.FirstContact, _ => 40, 40);
        View(station).Cap.Should().NotBeNull("nothing faster has decoded in the last 30 s");
    }

    // ---- when a recommendation changes ----

    [Fact]
    public void Less_Than_Three_Percent_Faster_Never_Moves_A_Settled_Recommendation_And_More_Takes_Two_Bursts()
    {
        var station = new LinkAdaptation(1);
        double level = 14;
        for (int i = 0; i < 5; i++)
        {
            Decoded(station, 31, _ => level, i);
        }

        int current = View(station).Recommended!.Value;
        int moves = 0;
        int t = 5;
        for (; level < 24; level += 0.05)
        {
            Decoded(station, 31, _ => level, ++t);
            int now = View(station).Recommended!.Value;
            if (now != current)
            {
                StandardFormats.Rate(now).Should().BeGreaterThanOrEqualTo(LinkAdaptation.StepUpRatio * StandardFormats.Rate(current), "level {0}", level);
                moves++;
                current = now;
            }
        }

        moves.Should().BeInRange(5, 60, "200 bursts of a path creeping up 10 dB, over a rate range of about four");
    }

    [Fact]
    public void Small_Falls_Add_Up_And_Are_Reported_Once_They_Come_To_A_Rate_Step()
    {
        var station = new LinkAdaptation(1);
        double level = 24;
        for (int i = 0; i < 5; i++)
        {
            Decoded(station, 31, _ => level, i);
        }

        int told = station.ReportFor(Sender)!.Value;
        int t = 5;
        int reports = 0;
        for (; level > 14; level -= 0.05)
        {
            LinkReport? report = Decoded(station, 31, _ => level, ++t);
            double fell = StandardFormats.Rate(told) / StandardFormats.Rate(View(station).Recommended!.Value);
            if (report is { } sent)
            {
                fell.Should().BeGreaterThanOrEqualTo(StandardFormats.StepRatio * 0.999999);
                sent.Format.Should().Be(View(station).Recommended);
                told = sent.Format!.Value;
                reports++;
            }
            else
            {
                fell.Should().BeLessThan(StandardFormats.StepRatio);
            }
        }

        reports.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void A_Neighbour_Is_Told_At_Once_When_What_They_Were_Told_Is_No_Longer_Allowed()
    {
        // The wall is learned while the rate that suits the path hardly changes: what they were told opens on the full band, and that opening may not be found again.
        double Wall(double hz) => hz <= 3010 ? 6 : -30;
        var station = new LinkAdaptation(1);
        Decoded(station, 31, Wall, 0);
        LinkNeighbour nb = View(station);
        int wide = StandardFormats.Number(0, 6, 10);
        nb.Told = wide;
        LinkReport? report = Decoded(station, 31, Wall, 10);
        nb.TopEdge.Should().Be(7);
        report.Should().NotBeNull();
        StandardFormats.Describe(report!.Value.Format!.Value).Opening.Should().NotBe(FormatOpening.Full);
        nb.Told.Should().Be(report.Value.Format);
        Decoded(station, 31, Wall, 20).Should().BeNull("it is said once");
    }

    // ---- letting a failure off ----

    [Fact]
    public void One_Failure_In_Fifty_Bursts_Is_Let_Off_As_A_Hit_At_The_Start()
    {
        var station = new LinkAdaptation(1);
        int format = StandardFormats.Number(0, 0, 20);
        double t = 0;
        void Good(int bursts)
        {
            for (int i = 0; i < bursts; i++)
            {
                Decoded(station, format, _ => 30, t += 1);
            }
        }

        LossClass Fail()
        {
            t += 1;
            double[] opening = Path(_ => 30, LinkAdaptation.Footing(format, opening: true));
            LossClass loss = station.Classify(Sender, format, false, opening, default, 0, false, t);
            station.HeardDataClassified(Sender, 1, format, false, opening, t, LinkAdaptation.Footing(format, opening: true), false, null, null, loss);
            return loss;
        }

        Good(6);
        Fail().Should().Be(LossClass.HitAtStart, "a one-off after five good bursts");
        Good(10);
        Fail().Should().Be(LossClass.TooAmbitious, "the second in eleven is the format");
        Good(38);
        Fail().Should().Be(LossClass.TooAmbitious, "the fiftieth burst since the first");
        Good(12);
        Fail().Should().Be(LossClass.HitAtStart, "and the next one-off is let off again");
    }

    // ---- the sender's own limits ----

    [Fact]
    public void A_Format_Wider_Than_The_Sender_May_Send_Gives_Up_A_Rung_For_Every_Top_It_Loses()
    {
        TransmitLimits limits = Limits(top => top < 7 ? TransmitLimits.NotUsed : (byte)6);
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec asked = StandardFormats.Describe(n);
            int sent = StandardFormats.WithinLimits(n, limits);
            FormatSpec spec = StandardFormats.Describe(sent);
            if (asked.Top >= 7)
            {
                sent.Should().Be(n);
                continue;
            }

            StandardFormats.Rate(sent).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(StandardFormats.MostRobust));
            if (sent != StandardFormats.MostRobust)
            {
                spec.Low.Should().Be(asked.Low);
                spec.Top.Should().Be(7);
                spec.Rung.Should().Be(asked.Rung - (7 - asked.Top));
            }
        }
    }

    [Fact]
    public void A_Fitted_Format_Keeps_The_Margin_The_Recommendation_Had()
    {
        // by rate alone, four in five of these had less than 2 dB of the 3 asked for
        TransmitLimits limits = Limits(top => top < 13 ? TransmitLimits.NotUsed : (byte)6);
        foreach (double level in new[] { 0.0, 8, 16, 24, 32 })
        {
            foreach (double slope in new[] { 0.0, 6, 12 })
            {
                double[] path = Path(hz => level - (slope * Math.Log2(Math.Max(hz, 1000) / 1000)));
                int asked = StandardFormats.Recommend(path, 3.0, 0.0, null, new StandardFormats.Choosing(AsStation: true));
                int sent = StandardFormats.WithinLimits(asked, limits);
                if (sent != StandardFormats.MostRobust)
                {
                    (StandardFormats.MarginDb(sent, path) - StandardFormats.DecoderAllowance(StandardFormats.Describe(sent).Rung)).Should().BeGreaterThanOrEqualTo(2.0, "level {0}, slope {1}", level, slope);
                }
            }
        }
    }

    [Fact]
    public void Nothing_Slower_Than_First_Contact_Is_Ever_Recommended()
    {
        for (double level = -40; level < 40; level += 0.5)
        {
            foreach (double wall in new[] { 900.0, 1010, 2000, 9000 })
            {
                int n = StandardFormats.Recommend(Path(hz => hz <= wall ? level : -60), 0.0, 0.0, null, new StandardFormats.Choosing(AsStation: true));
                StandardFormats.Rate(n).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(StandardFormats.FirstContact), "level {0}, wall {1}", level, wall);
            }
        }
    }

    [Fact]
    public void Tones_Never_Measured_Below_The_Lowest_That_Was_Count_As_Nothing()
    {
        var station = new LinkAdaptation(1);
        int format = StandardFormats.Number(3, 7, 20);
        double footing = LinkAdaptation.Footing(format);
        station.HeardDataClassified(Sender, 1, format, true, Path(hz => hz is >= 490 and <= 3001 ? 25 : double.NaN, footing), 0, footing, false, null, null, LossClass.Decoded);
        int expected = StandardFormats.Recommend(Path(hz => hz < 490 ? double.NegativeInfinity : hz <= 3001 ? 25 : 25 - (20 * Math.Log10(hz / 3000)) - 3), 3.0, 0.0, null, new StandardFormats.Choosing(AsStation: true));
        StandardFormats.Rate(View(station).Recommended!.Value).Should().BeApproximately(StandardFormats.Rate(expected), 0.01 * StandardFormats.Rate(expected), "nobody has said that the path carries anything under 492 Hz");
    }

    internal static TransmitLimits Limits(Func<int, byte> of)
    {
        var nibbles = new byte[StandardFormats.Tops];
        for (int top = 0; top < nibbles.Length; top++)
        {
            nibbles[top] = of(top);
        }

        return TransmitLimits.FromNibbles(nibbles);
    }
}
