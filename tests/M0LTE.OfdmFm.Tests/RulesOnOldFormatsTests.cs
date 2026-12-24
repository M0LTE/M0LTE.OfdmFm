using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The adaptation rules of M0LTE.OfdmFm#158 that do not need the new format number: dead carriers count as nothing, the header must hold too, the next band up across a wall, and an opening
/// that goes unanswered is given up for a narrower one.
/// </summary>
public class RulesOnOldFormatsTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;
    private const int Sender = 2;

    private static double Hz(int carrier) => (carrier + 9) * 48000.0 / 2048.0;

    private static double[] Profile(Func<double, double> db)
    {
        var quality = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            double v = db(Hz(i));
            quality[i] = double.IsNaN(v) ? double.NaN : double.IsNegativeInfinity(v) ? 0.0 : Math.Pow(10.0, v / 10.0);
        }

        return quality;
    }

    private static LinkNeighbour View(LinkAdaptation station)
    {
        station.TryGetNeighbour(Sender, out LinkNeighbour? view).Should().BeTrue();
        return view!;
    }

    // ---- dead carriers count as nothing ----

    [Fact]
    public void A_Format_Is_Not_Held_Up_By_Carriers_That_Carry_Nothing()
    {
        // The slowest full-band format asks 0.2 bits of each of 333 carriers, 66.6 in all, from a one-bit constellation. 56 perfect carriers give 56 bits and no more. Held at a tenth of a bit
        // each, the 277 dead ones used to add 39 and the format "held".
        double[] wall = Profile(hz => hz <= 1500 ? 40 : double.NegativeInfinity);
        StandardFormats.MarginDb(0, wall).Should().Be(-40.0, "56 carriers cannot carry what 333 are asked for, however good they are");

        // and whether the dead carriers are at nothing or merely very weak makes no difference worth the name
        double[] weak = Profile(hz => hz <= 1500 ? 40 : -100);
        StandardFormats.MarginDb(0, weak).Should().Be(-40.0);
    }

    [Fact]
    public void The_Bits_Join_The_Table_At_Its_First_Point_And_Fall_To_Nothing_Below_It()
    {
        foreach (int bits in new[] { 1, 2, 4, 6, 8, 10 })
        {
            double first = StandardFormats.Carried(bits, -10.0);
            StandardFormats.CarriedBits(bits, 0.1).Should().BeApproximately(first, 1e-12, "the table's first point is where the two meet");
            StandardFormats.CarriedBits(bits, 0.05).Should().BeApproximately(first / 2, 1e-12, "3 dB under the first point is half its bits");
            StandardFormats.CarriedBits(bits, 0.001).Should().BeApproximately(first / 100, 1e-12);
            StandardFormats.CarriedBits(bits, 0.0).Should().Be(0.0);
            StandardFormats.CarriedBits(bits, -1.0).Should().Be(0.0, "a ratio under nothing is nothing");
            double.IsNaN(StandardFormats.CarriedBits(bits, double.NaN)).Should().BeTrue("a carrier with no value still gives no value");
            StandardFormats.CarriedBits(bits, 10.0).Should().Be(StandardFormats.Carried(bits, 10.0), "from the first point up it is the table");
        }
    }

    [Fact]
    public void The_Bits_Never_Fall_As_The_Signal_Rises()
    {
        // The quick test in the recommender (MayHold) works out one point of the bisection and relies on this. The one-bit row is left out of it there because the table itself dips by 1e-4
        // between 9 and 10 dB; here it is held to the same promise everywhere else.
        foreach (int bits in new[] { 1, 2, 4, 6, 8, 10 })
        {
            double last = 0.0;
            for (double db = -80.0; db <= 50.0; db += 0.01)
            {
                double now = StandardFormats.CarriedBits(bits, Math.Pow(10.0, db / 10.0));
                if (bits == 1 && db is > 8.9 and < 10.1)
                {
                    last = now;
                    continue;
                }

                now.Should().BeGreaterThanOrEqualTo(last, "{0}-bit row at {1} dB", bits, db);
                last = now;
            }
        }
    }

    [Fact]
    public void The_Quick_Walk_Recommends_What_Working_Every_Margin_Out_Would()
    {
        // Profiles with dead carriers, weak carriers and slopes, where the part of the arithmetic under the table's first point is in play: the recommender's walk, which skips formats on one
        // evaluation, must name the format that the full margin of every format names.
        var rng = new Random(158);
        for (int trial = 0; trial < 16; trial++)
        {
            double level = -12 + (rng.NextDouble() * 40);
            double slope = rng.NextDouble() * 25;
            double wallHz = rng.Next(3) == 0 ? 9000 : 800 + (rng.NextDouble() * 6000);
            double lowHz = rng.Next(3) == 0 ? 0 : 250 + (rng.NextDouble() * 300);
            double behind = rng.Next(2) == 0 ? double.NegativeInfinity : -15 - (rng.NextDouble() * 30);
            double[] quality = Profile(hz => hz > wallHz || hz < lowHz ? (double.IsNegativeInfinity(behind) ? behind : level + behind) : level - (slope * Math.Log10(Math.Max(hz, 300) / 1000.0)));
            foreach (double margin in new[] { 0.0, 3.0, 7.5 })
            {
                int best = -1;
                long bestRate = 0;
                double bestMargin = 0;
                for (int n = 0; n < StandardFormats.Count; n++)
                {
                    double m = StandardFormats.MarginDb(n, quality);
                    long rate = StandardFormats.RateInThousandths(n);
                    if (m >= margin && (best < 0 || rate > bestRate || (rate == bestRate && m > bestMargin)))
                    {
                        best = n;
                        bestRate = rate;
                        bestMargin = m;
                    }
                }

                int found = StandardFormats.Recommend(quality, margin);
                found.Should().Be(best < 0 ? StandardFormats.MostRobust : best, "trial {0}, margin {1}: {2} dB against {3}, rates {4} and {5}", trial, margin, StandardFormats.MarginDb(found, quality), bestMargin, StandardFormats.RateInThousandths(found), bestRate);
            }
        }
    }

    // ---- the header must hold too ----

    [Fact]
    public void A_Format_Whose_Opening_Cannot_Carry_Its_Header_Is_Not_Recommended()
    {
        // A strong path to 2 kHz and nothing above. A full-band opening puts its power on 333 carriers of which 77 arrive: a slow 4 kHz format's payload holds on those by the arithmetic, but
        // its header, one symbol of two bits a carrier, cannot.
        double[] wall = Profile(hz => hz <= 2000 ? 30 : double.NegativeInfinity);
        int payloadOnly = StandardFormats.Recommend(wall, 3.0, 0.0, null, new StandardFormats.Choosing());
        int withHeader = StandardFormats.Recommend(wall, 3.0, 0.0, null, new StandardFormats.Choosing(AsStation: true));
        StandardFormats.Describe(withHeader).Opening.Should().NotBe(FormatOpening.Full);
        StandardFormats.HeaderHolds(withHeader, wall, 0.0, StandardFormats.Describe(withHeader).DriveDb).Should().BeTrue();
        StandardFormats.Rate(withHeader).Should().BeLessThanOrEqualTo(StandardFormats.Rate(payloadOnly), "the header rule only ever takes formats away");
        for (int n = 0; n < StandardFormats.Number(0, 7, 0); n++)
        {
            StandardFormats.HeaderHolds(n, wall, 0.0, StandardFormats.Describe(n).DriveDb).Should().BeFalse("77 carriers of 333 carry at most 154 bits of a full-band header symbol, format {0}", n);
        }
    }

    [Fact]
    public void A_Format_That_Opens_As_First_Contact_Does_Is_Not_Refused_For_Its_Header()
    {
        // Weak enough that no opening carries its header with 3 dB in hand. First contact is what would be named instead, with the same opening at the same drive, so refusing gains nothing.
        FormatSpec first = StandardFormats.Describe(StandardFormats.FirstContact);
        int refusedBefore = 0;
        for (double level = -20; level <= -8; level += 0.25)
        {
            double[] path = Profile(_ => level);
            int payload = Enumerable.Range(0, StandardFormats.Count)
                .Where(n => StandardFormats.Describe(n) is { } s && s.Opening == first.Opening && s.DriveDb >= first.DriveDb && s.KbitPerSecond > first.KbitPerSecond
                    && StandardFormats.MarginDb(n, path) - StandardFormats.DecoderAllowance(s.Rung) >= 3.0)
                .DefaultIfEmpty(StandardFormats.FirstContact)
                .MaxBy(StandardFormats.Rate);
            if (payload == StandardFormats.FirstContact || StandardFormats.HeaderHolds(payload, path, 0.0, StandardFormats.Describe(payload).DriveDb))
            {
                continue;
            }

            refusedBefore++;
            int named = StandardFormats.Recommend(path, 3.0, 0.0, null, new StandardFormats.Choosing(LinkAdaptation.WidestTopOpening(first.Opening), AsStation: true));
            StandardFormats.Rate(named).Should().Be(StandardFormats.Rate(payload), "level {0}", level);
        }

        refusedBefore.Should().BeGreaterThan(3, "there is a stretch of levels where this matters");
    }

    [Fact]
    public void The_Header_Is_Given_A_Fixed_3_dB_Whatever_The_Margin()
    {
        // On a flat path, the level at which each opening's header just holds is 3 dB over the level at which it just carries what it needs, and the payload's margin does not come into it.
        foreach (int n in new[] { 0, FirstList.Of(4, 0), StandardFormats.FirstContact })
        {
            FormatSpec s = StandardFormats.Describe(n);
            double lift = (double)Carriers / HeaderReader.OpeningCarriers(s.Opening) * Math.Pow(10, s.DriveDb / 10);
            double holdsAt = double.NaN;
            double carriesAt = double.NaN;
            for (double db = -30; db <= 20 && double.IsNaN(holdsAt); db += 0.01)
            {
                double[] flat = Profile(_ => db);
                if (double.IsNaN(carriesAt) && StandardFormats.HeaderCarried(flat, s.Opening, lift) >= StandardFormats.HeaderNeed(s.Opening))
                {
                    carriesAt = db;
                }

                if (StandardFormats.HeaderHolds(n, flat, 0.0, s.DriveDb))
                {
                    holdsAt = db;
                }
            }

            (holdsAt - carriesAt).Should().BeApproximately(StandardFormats.HeaderInHandDb, 0.02, "format {0}", n);
        }
    }

    [Fact]
    public void Carriers_Not_Yet_Measured_Are_Filled_In_Cautiously_And_Not_Counted_As_Nothing()
    {
        // An estimate built only from a first-contact burst reaches 1.5 kHz. If the carriers above it counted as nothing, the header of every wider opening would fail and a link could never
        // be offered one. They take the existing fill (the top of what was measured, falling 20 dB a decade, less 3 dB), so on a strong path a full-band format is still recommended.
        var station = new LinkAdaptation(1);
        int f = StandardFormats.FirstContact;
        double[] burst = Profile(hz => hz <= 1500 ? 30 + LinkAdaptation.Footing(f) : double.NaN);
        station.HeardDecodedAs(Sender, 1, f, true, burst, 1.0, LinkAdaptation.Footing(f));
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
    }

    // ---- the next band up across a wall ----

    /// <summary>Two full-band bursts that show a wall at 2 kHz, far enough apart to count as two: the band is learned as 2 kHz.</summary>
    private static LinkAdaptation BehindAWallAt2k(double levelDb)
    {
        var station = new LinkAdaptation(1);
        double[] quality = Profile(hz => hz <= 2000 ? levelDb : hz >= 2600 ? levelDb - 40 : levelDb - (40 * (hz - 2000) / 600));
        station.HeardOpening(Sender, FormatOpening.Full, 0.0);
        station.HeardDecodedAs(Sender, 1, 31, true, quality, 0.0);
        station.HeardOpening(Sender, FormatOpening.Full, 10.0);
        station.HeardDecodedAs(Sender, 1, 31, true, quality, 10.0);
        View(station).TopEdge.Should().Be(10, "2.25 kHz is the widest top that fits");
        return station;
    }

    [Fact]
    public void Across_A_Wall_The_Next_Band_Up_Is_Used_Only_When_It_Opens_The_Same_Way_And_Holds_On_The_Carriers_Below_The_Wall()
    {
        int used3k = 0;
        for (double level = -6; level <= 30; level += 0.5)
        {
            LinkAdaptation station = BehindAWallAt2k(level);
            LinkNeighbour nb = View(station);
            int format = station.ReportFor(Sender)!.Value;
            FormatSpec spec = StandardFormats.Describe(format);
            if (format == StandardFormats.MostRobust)
            {
                continue;
            }

            ((int)spec.Opening).Should().BeGreaterThanOrEqualTo((int)FormatOpening.UpTo3000Hz, "a format that opens on the full band is never recommended across a wall at 2 kHz, level {0}", level);

            // what it is recommended on: the estimate with every carrier above the learned top counted as nothing
            double[] below = new double[Carriers];
            for (int i = 0; i < Carriers; i++)
            {
                below[i] = Hz(i) <= StandardFormats.TopHz(nb.TopEdge) + 1 ? Math.Pow(10, nb.EstimateDb[i] / 10) : 0.0;
            }

            StandardFormats.MarginDb(format, below).Should().BeGreaterThanOrEqualTo(nb.Margin, "it holds with the carriers above 2 kHz counted as nothing, level {0}", level);
            int within = StandardFormats.Recommend(below, nb.Margin, 0.0, null, new StandardFormats.Choosing(nb.TopEdge, AsStation: true));
            StandardFormats.Rate(format).Should().BeGreaterThanOrEqualTo(StandardFormats.Rate(within), "never slower than the learned band alone allows, level {0}", level);
            if (spec.Top < nb.TopEdge)
            {
                used3k++;
                StandardFormats.Rate(format).Should().BeGreaterThan(StandardFormats.Rate(within), "the 3 kHz band is taken only where it is faster, level {0}", level);
            }
        }

        used3k.Should().BeGreaterThan(5, "the 3 kHz band's rates fall between the 2 kHz band's, so it is the better choice at many levels");
    }

    [Fact]
    public void Above_A_Learned_Full_Band_Top_A_Wider_Band_Holds_Only_On_The_Carriers_Under_It()
    {
        // Learned to 4 kHz: every wider band opens the same way (the full band), so it may be named, but only on what the 162 carriers under 4 kHz carry.
        var station = new LinkAdaptation(1);
        double[] quality = Profile(hz => hz <= 4000 ? 25 : -15);
        station.HeardDecodedAs(Sender, 1, 31, true, quality, 0.0);
        station.HeardDecodedAs(Sender, 1, 31, true, quality, 10.0);
        LinkNeighbour nb = View(station);
        nb.TopEdge.Should().Be(5);
        int format = station.ReportFor(Sender)!.Value;
        double[] below = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            below[i] = Hz(i) <= 4000 + 1 ? Math.Pow(10, nb.EstimateDb[i] / 10) : 0.0;
        }

        StandardFormats.MarginDb(format, below).Should().BeGreaterThanOrEqualTo(nb.Margin);
    }

    [Fact]
    public void The_Widest_Top_Of_Each_Opening_Is_The_One_Its_Tones_Reach()
    {
        StandardFormats.TopHz(LinkAdaptation.WidestTopOpening(FormatOpening.Full)).Should().Be(8000);
        StandardFormats.TopHz(LinkAdaptation.WidestTopOpening(FormatOpening.UpTo3000Hz)).Should().Be(3000);
        StandardFormats.TopHz(LinkAdaptation.WidestTopOpening(FormatOpening.UpTo1500Hz)).Should().Be(1500);
    }

    [Theory]
    [InlineData(3000.0)]
    [InlineData(2000.0)]
    [InlineData(1500.0)]
    [InlineData(1000.0)]
    public void Across_A_Learned_Wall_No_Wider_Opening_Is_Recommended_Even_When_It_Is_All_The_Sender_Has_Left(double learnedHz)
    {
        // The sender may use no band that opens as the learned one does, which leaves the wider ones, and the path under the wall is good enough for their slow formats. A wider opening does not get
        // through the wall, so the answer is still a format that opens no wider.
        FormatOpening learned = learnedHz > 1500 ? FormatOpening.UpTo3000Hz : FormatOpening.UpTo1500Hz;
        Span<byte> packed = stackalloc byte[TransmitLimits.TopBytes];
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            bool opensAsLearned = StandardFormats.OpeningOfTop(top) == learned;
            packed[top / 2] |= (byte)((opensAsLearned ? TransmitLimits.NotUsed : TransmitLimits.Highest) << (top % 2 == 0 ? 4 : 0));
        }

        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        View(station).TopEdge = Enumerable.Range(0, StandardFormats.Tops).Single(t => StandardFormats.TopHz(t) == learnedHz);
        station.HeardTransmitLimits(Sender, TransmitLimits.FromBytes(packed), 1.5);
        int f = StandardFormats.FirstContact;
        for (int i = 0; i < 4; i++)
        {
            double t = 2.0 + i;
            station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, t);
            station.HeardDecodedAs(Sender, 1, f, true, Profile(hz => hz <= 1500 ? 30 + LinkAdaptation.Footing(f) : double.NaN), t, LinkAdaptation.Footing(f));
        }

        ((int)StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening).Should().BeGreaterThanOrEqualTo((int)learned, "learned {0} Hz", learnedHz);
    }

    [Fact]
    public void The_Last_Query_Opens_One_Step_Narrower_Than_Any_Format_It_Is_Asked_From()
    {
        var station = new LinkAdaptation(1);
        for (int format = 0; format < StandardFormats.Count; format++)
        {
            FormatOpening opens = StandardFormats.Describe(format).Opening;
            FormatOpening expected = opens == FormatOpening.Full ? FormatOpening.UpTo3000Hz : FormatOpening.UpTo1500Hz;
            StandardFormats.Describe(station.QueryFormat(format, Station.QueryAttemptsMax)).Opening.Should().Be(expected, "format {0}", format);
        }
    }

    // ---- an opening that goes unanswered is given up for a narrower one ----

    /// <summary>A neighbour known only from a first-contact burst on a strong path, told the full-band format the estimate supports.</summary>
    private static LinkAdaptation ToldAFullBandFormatFromFirstContactAlone(out int told, double at = 1.0)
    {
        var station = new LinkAdaptation(1);
        int f = StandardFormats.FirstContact;
        double[] burst = Profile(hz => hz <= 1500 ? 30 + LinkAdaptation.Footing(f) : double.NaN);
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, at);
        station.HeardDecodedAs(Sender, 1, f, true, burst, at, LinkAdaptation.Footing(f));
        told = station.ReportFor(Sender)!.Value;
        StandardFormats.Describe(told).Opening.Should().Be(FormatOpening.Full);
        return station;
    }

    [Fact]
    public void An_Opening_Asked_For_And_Never_Found_Is_Given_Up_One_Step_At_A_Time_Down_To_The_First_Contact_Opening()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out int told);
        LinkNeighbour nb = View(station);

        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue("the full-band opening was asked for and only the first-contact burst has ever been found");
        int second = station.ReportFor(Sender)!.Value;
        StandardFormats.Describe(second).Opening.Should().Be(FormatOpening.UpTo3000Hz, "one step narrower, not a rung down in the same band");
        StandardFormats.Rate(second).Should().BeLessThanOrEqualTo(StandardFormats.Rate(told));

        station.AnswersNotHeard(Sender, 8.0).Should().BeTrue("the 3 kHz opening was asked for and has not been found either");
        int third = station.ReportFor(Sender)!.Value;
        StandardFormats.Describe(third).Opening.Should().Be(FormatOpening.UpTo1500Hz);
        StandardFormats.Rate(third).Should().BeGreaterThan(StandardFormats.Rate(StandardFormats.FirstContact), "the fastest format the estimate supports that opens as first contact does, not the first-contact rate");

        station.AnswersNotHeard(Sender, 12.0).Should().BeFalse("there is no narrower opening: the first-contact opening is never barred");
        station.ReportFor(Sender).Should().Be(third);
        nb.OpeningBar.Should().Be(2);
    }

    [Fact]
    public void A_Bar_Leaves_Everything_The_Estimate_Supports_With_The_Openings_Still_Allowed()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue();
        double[] estimate = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            // the estimate as the rules fill it in above what was measured: the top of it, falling 20 dB a decade, less 3 dB
            int top = StandardFormats.Describe(StandardFormats.FirstContact).Carriers - 1;
            double db = i <= top ? nb.EstimateDb[i] : nb.EstimateDb[top] - (20 * Math.Log10(Hz(i) / Hz(top))) - 3.0;
            estimate[i] = Math.Pow(10, db / 10);
        }

        int expected = StandardFormats.Recommend(estimate, nb.Margin, 0.0, null, new StandardFormats.Choosing(LinkAdaptation.WidestTopOpening(FormatOpening.UpTo3000Hz), AsStation: true));
        station.ReportFor(Sender).Should().Be(expected, "no limit sits under what the estimate supports in the 3 kHz band and below");
    }

    [Fact]
    public void An_Opening_Found_Lately_Is_Not_Doubted_And_One_Found_Long_Ago_Is()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        station.HeardOpening(Sender, FormatOpening.Full, 10.0);
        station.AnswersNotHeard(Sender, 10.0 + LinkAdaptation.FreshSeconds).Should().BeFalse("a full-band opening was found from them within the last 30 s");
        station.AnswersNotHeard(Sender, 10.5 + LinkAdaptation.FreshSeconds).Should().BeTrue("the last one found is older than that now: it is left out, but only until they are heard");
        View(station).OpeningBar.Should().Be(0, "nothing is barred for a length of time");
    }

    [Fact]
    public void A_First_Contact_Burst_Is_Never_Evidence_That_A_Wider_Opening_Arrives()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        for (double t = 2; t < 20; t += 2)
        {
            station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, t);
        }

        station.AnswersNotHeard(Sender, 20.0).Should().BeTrue("identifications and first-contact bursts say nothing about the full-band opening");
    }

    [Fact]
    public void Finding_A_Barred_Opening_Lifts_The_Bar_And_Restarts_Its_Length()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue();
        nb.OpeningBarUntil.Should().Be(5.0 + LinkAdaptation.OpeningBarSeconds);
        station.HeardOpening(Sender, FormatOpening.Full, 9.0);
        nb.OpeningBar.Should().Be(0);
        nb.OpeningBarCount.Should().Be(0);
    }

    [Fact]
    public void Outages_On_A_Link_That_Recovers_Each_Time_Bar_Nothing()
    {
        // Six outages of 70 s, each after twenty minutes of clean full-band traffic: the full band is left out while they are silent and back with the first thing heard.
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        double t = 1.0;
        for (int outage = 1; outage <= 6; outage++)
        {
            double clean = t + 1200;
            for (; t < clean; t += 6)
            {
                int told = station.ReportFor(Sender)!.Value;
                station.HeardOpening(Sender, StandardFormats.Describe(told).Opening, t);
                station.HeardDecodedAs(Sender, 1, told, true, Burst(_ => 55, told), t, LinkAdaptation.Footing(told));
            }

            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full, "outage {0}: the link is back on the full band", outage);
            nb.OpeningBarCount.Should().Be(0, "outage {0}: the opening has been found since the last bar", outage);
            t += 70;
            int before = station.ReportFor(Sender)!.Value;
            station.AnswersNotHeard(Sender, t).Should().BeTrue("outage {0}", outage);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);
            nb.OpeningBar.Should().Be(0, "outage {0}: nothing is barred for a length of time", outage);
            t += 1;
            station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, t);
            station.ReportFor(Sender).Should().Be(before, "outage {0}: the first header heard, at any opening, puts the link back where it was", outage);
        }
    }

    /// <summary>A link that has worked on the full band: found at 10 s, and told a full-band format.</summary>
    private static LinkAdaptation AWorkingFullBandLink(out LinkNeighbour nb)
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out int told);
        for (double t = 2; t <= 10; t += 2)
        {
            station.HeardOpening(Sender, FormatOpening.Full, t);
            station.HeardDecodedAs(Sender, 1, told, true, Burst(_ => 45, told), t, LinkAdaptation.Footing(told));
            told = station.ReportFor(Sender)!.Value;
        }

        nb = View(station);
        StandardFormats.Describe(told).Opening.Should().Be(FormatOpening.Full);
        return station;
    }

    [Fact]
    public void A_Wall_That_Appears_On_A_Working_Link_Bars_The_Opening_Once_An_Ask_Is_Known_To_Have_Gone_Unfound()
    {
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        void Silence(double t, double barredFor)
        {
            station.AnswersNotHeard(Sender, t).Should().BeTrue();
            nb.OpeningBar.Should().Be(barredFor > 0 ? 1 : 0, "at {0} s", t);
            if (barredFor > 0)
            {
                nb.OpeningBarUntil.Should().Be(t + barredFor);
            }

            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);
        }

        void HeardAtTheNarrowerOpening(double t, FormatOpening asksFor)
        {
            station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, t);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(asksFor, "at {0} s", t);
        }

        // silence, and the 3 kHz opening gets through: they are there, so the full band is asked for again
        Silence(100, 0);
        HeardAtTheNarrowerOpening(102, FormatOpening.Full);

        // silence again: they may have gone before they heard that. They are there after all, so the ask went unfound; one more, and then it is a wall
        Silence(170, 0);
        HeardAtTheNarrowerOpening(172, FormatOpening.Full);
        Silence(240, LinkAdaptation.OpeningBarSeconds);
        HeardAtTheNarrowerOpening(242, FormatOpening.UpTo3000Hz);

        // the bar runs out, the wall is still there: barred again at once and for twice as long
        KeepHeard(station, 243, 241 + LinkAdaptation.OpeningBarSeconds);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
        Silence(310 + LinkAdaptation.OpeningBarSeconds, 2 * LinkAdaptation.OpeningBarSeconds);
    }

    [Fact]
    public void An_Outage_During_The_Second_Ask_Bars_Nothing()
    {
        // Gone, back for a moment, told of the full band again, and gone before it is found: the ask may never have been heard. When they are back for good the link goes on where it was.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        int before = station.ReportFor(Sender)!.Value;
        station.AnswersNotHeard(Sender, 100).Should().BeTrue();
        station.ReportFor(Sender);
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 200);
        station.ReportFor(Sender).Should().Be(before);
        station.AnswersNotHeard(Sender, 280).Should().BeTrue();
        nb.OpeningBar.Should().Be(0);
        station.ReportFor(Sender);
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 300);
        station.ReportFor(Sender).Should().Be(before);
        station.HeardOpening(Sender, FormatOpening.Full, 306);
        nb.OpeningDoubts.Should().AllSatisfy(d => d.Should().Be(default(OpeningDoubt)), "found: nothing is held against the opening");
    }

    [Fact]
    public void A_Station_With_Nothing_To_Send_Bars_The_Opening_On_The_Second_Round_Of_Their_Queries()
    {
        // One-way traffic towards this station and a wall that appears: this station never asks for anything, so only their narrowed queries say that something is wrong.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 90);
        station.AnswersNotHeard(Sender, 90, FormatOpening.UpTo3000Hz).Should().BeFalse("it may only have aged: ask again");
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 165);
        station.AnswersNotHeard(Sender, 165, FormatOpening.UpTo3000Hz).Should().BeTrue("a whole round later, and still not found");
        nb.OpeningBar.Should().Be(1);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);
    }

    [Fact]
    public void Lost_Answers_To_One_Round_Of_Aged_Queries_Bar_Nothing()
    {
        // After a quiet spell all the queries of a round may open a step narrower, because what they were told has aged. Losing every answer in the round says nothing about the opening.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        double t = 400;
        for (int attempt = 1; attempt <= Station.QueryAttemptsMax; attempt++)
        {
            station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, t);
            station.AnswersNotHeard(Sender, t, FormatOpening.UpTo3000Hz).Should().BeFalse("query {0}", attempt);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
            t += (Station.QueryWaitSamples(attempt) / 48000.0) + 1;
        }

        nb.OpeningsLeftOut.Should().Be(0);
    }

    [Fact]
    public void An_Opening_Is_Not_Barred_Until_They_Have_Been_Told_Of_It_Again()
    {
        // They come back, and go again before anything has been sent to them: that is a second outage, not a second ask gone unfound.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        station.AnswersNotHeard(Sender, 100).Should().BeTrue();
        station.ReportFor(Sender);
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, 102);
        nb.Told = nb.Recommended; // what they were last told is wide, from before, with no report sent since they were heard
        station.AnswersNotHeard(Sender, 170).Should().BeTrue();
        nb.OpeningBar.Should().Be(0);
    }

    [Fact]
    public void The_Second_Ask_Waits_However_Long_It_Takes_To_Be_Told()
    {
        // One-sided traffic or a busy channel can hold the next report back. Nothing runs out meanwhile, and the first report that does go asks for the full band.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        station.AnswersNotHeard(Sender, 100).Should().BeTrue();
        station.ReportFor(Sender);
        for (double t = 102; t < 5000; t += 300)
        {
            station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, t);
            station.HeardDecodedAs(Sender, 1, StandardFormats.FirstContact, true, Profile(hz => hz <= 1500 ? 45 + LinkAdaptation.Footing(StandardFormats.FirstContact) : double.NaN), t, LinkAdaptation.Footing(StandardFormats.FirstContact));
            nb.OpeningsLeftOut.Should().Be(0);
        }

        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
    }

    [Fact]
    public void A_Doubt_About_Both_Openings_Goes_With_The_First_Thing_Heard()
    {
        // A long outage: two rounds of queries, two openings left out. Hearing the narrower one must not leave the wider one out for good.
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        station.AnswersNotHeard(Sender, 100).Should().BeTrue();
        station.ReportFor(Sender);
        station.AnswersNotHeard(Sender, 250).Should().BeTrue();
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo1500Hz);
        nb.OpeningsLeftOut.Should().Be(2);
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 300);
        nb.OpeningsLeftOut.Should().Be(0);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
    }

    [Fact]
    public void An_Outage_On_A_Link_Kept_To_The_3_kHz_Opening_Leaves_The_Bar_On_The_Full_Band_As_It_Was()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        station.AnswersNotHeard(Sender, 5).Should().BeTrue();
        double until = nb.OpeningBarUntil;
        int narrow = station.ReportFor(Sender)!.Value;
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 20);
        station.AnswersNotHeard(Sender, 120).Should().BeTrue("the 3 kHz opening, found before, is left out while they are silent");
        nb.OpeningsLeftOut.Should().Be(2);
        station.ReportFor(Sender);
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, 130);
        nb.OpeningsLeftOut.Should().Be(1);
        nb.OpeningBarUntil.Should().Be(until);
        station.ReportFor(Sender).Should().Be(narrow);
    }

    [Fact]
    public void A_Doubt_Goes_With_The_Record_And_A_Restarted_Station_Has_None()
    {
        LinkAdaptation station = AWorkingFullBandLink(out LinkNeighbour nb);
        station.AnswersNotHeard(Sender, 100).Should().BeTrue();
        station.ReportFor(Sender);
        nb.OpeningsLeftOut.Should().Be(1);

        // more than ten minutes unheard: the record goes, and what is heard next is first contact again, whose guess at a wider opening is barred if it is never found
        double back = 11 + LinkAdaptation.ForgetSeconds;
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, back);
        nb = View(station);
        nb.OpeningsLeftOut.Should().Be(0);
        nb.OpeningHeardAt[(int)FormatOpening.Full].Should().Be(double.NegativeInfinity);
        KeepHeard(station, back, back + 1);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
        station.AnswersNotHeard(Sender, back + 60).Should().BeTrue();
        View(station).OpeningBar.Should().Be(1, "never found in this record");

        // a station that has restarted holds nothing, so its first-contact guess is treated the same way
        LinkAdaptation restarted = ToldAFullBandFormatFromFirstContactAlone(out _);
        restarted.AnswersNotHeard(Sender, 60).Should().BeTrue();
        View(restarted).OpeningBar.Should().Be(1);
    }

    [Fact]
    public void Finding_An_Opening_After_Its_Bar_Has_Run_Out_Restarts_The_Lengths()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue();
        KeepHeard(station, 6, 5 + LinkAdaptation.OpeningBarSeconds + 1);
        nb.OpeningBar.Should().Be(0, "it has run out");
        nb.OpeningBarCount.Should().Be(1);
        station.HeardOpening(Sender, FormatOpening.Full, 5 + LinkAdaptation.OpeningBarSeconds + 10);
        nb.OpeningBarCount.Should().Be(0);
    }

    [Fact]
    public void Finding_The_3_kHz_Opening_Does_Not_Shorten_The_Bars_On_A_Full_Band_Opening_That_Is_Never_Found()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        double t = 5.0;
        foreach (double seconds in new[] { 600.0, 1200.0, 2400.0 })
        {
            station.AnswersNotHeard(Sender, t).Should().BeTrue();
            nb.OpeningBarUntil.Should().Be(t + seconds);
            KeepHeard(station, t + 1, t + (seconds / 2));
            station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, t + (seconds / 2) + 1);
            KeepHeard(station, t + (seconds / 2) + 2, t + seconds + 1);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
            t += seconds + 40;
        }
    }

    [Fact]
    public void The_Header_Requirement_Is_For_The_Header_And_Openings_It_Was_Measured_With()
    {
        // 180, 121 and 120 were measured with HeaderReachProbe for the 55-bit header on these tones and symbols (24 December 2026; 177, 120 and 108 for 51 bits and three header symbols up to 1.5 kHz). If any of these moves, measure again: do not change this test alone.
        BurstHeaderCodec.HeaderBits.Should().Be(55);
        foreach ((FormatOpening opening, int carriers, int symbols, int training, double need) in new[]
        {
            (FormatOpening.Full, 333, 1, 1, 180.0),
            (FormatOpening.UpTo3000Hz, 120, 2, 3, 121.0),
            (FormatOpening.UpTo1500Hz, 56, 4, 6, 120.0),
        })
        {
            HeaderReader.OpeningCarriers(opening).Should().Be(carriers);
            HeaderReader.HeaderSymbolCount(opening).Should().Be(symbols);
            HeaderReader.TrainingSymbolCount(opening).Should().Be(training);
            StandardFormats.HeaderNeed(opening).Should().Be(need);
        }
    }

    /// <summary>First-contact bursts from them every 200 s from <paramref name="from"/> to <paramref name="to"/>: the record is kept alive (it goes after ten minutes unheard) and the recommendation is worked out again.</summary>
    private static void KeepHeard(LinkAdaptation station, double from, double to)
    {
        int f = StandardFormats.FirstContact;
        double[] burst = Profile(hz => hz <= 1500 ? 30 + LinkAdaptation.Footing(f) : double.NaN);
        for (double t = from; t < to; t += 200)
        {
            station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, t);
            station.HeardDecodedAs(Sender, 1, f, true, burst, t, LinkAdaptation.Footing(f));
        }

        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, to);
        station.HeardDecodedAs(Sender, 1, f, true, burst, to, LinkAdaptation.Footing(f));
        station.HeardDecodedAs(Sender, 1, f, true, burst, to + 0.5, LinkAdaptation.Footing(f));
    }

    [Fact]
    public void A_Bar_Runs_Out_After_Ten_Minutes_And_Each_One_After_It_Lasts_Twice_As_Long()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        double t = 5.0;
        foreach (double seconds in new[] { 600.0, 1200.0, 2400.0, 4800.0 })
        {
            station.AnswersNotHeard(Sender, t).Should().BeTrue("at {0} s", t);
            nb.OpeningBarUntil.Should().Be(t + seconds);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);

            // while it lasts the full band is not asked for; when it runs out the next measured burst lets it be recommended again, and it is told again
            KeepHeard(station, t + 1, t + seconds - 1);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz, "the bar has {0} s to run", 1);
            KeepHeard(station, t + seconds, t + seconds + 1);
            StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full, "after {0} s the opening is tried again", seconds);
            t += seconds + 40;
        }
    }

    [Fact]
    public void A_Bar_On_Two_Openings_Comes_Off_One_At_A_Time()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out _);
        LinkNeighbour nb = View(station);
        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue();
        station.ReportFor(Sender);
        station.AnswersNotHeard(Sender, 9.0).Should().BeTrue();
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo1500Hz);
        double until = nb.OpeningBarUntil;
        until.Should().Be(9.0 + (2 * LinkAdaptation.OpeningBarSeconds), "the second bar lasts twice as long as the first");

        // it runs out: the 3 kHz opening is tried, and the full band waits another ten minutes
        KeepHeard(station, 10, until + 1);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);
        nb.OpeningBar.Should().Be(1);
        KeepHeard(station, until + 2, until + LinkAdaptation.OpeningBarSeconds + 1);
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.Full);
        nb.OpeningBar.Should().Be(0);
    }

    [Fact]
    public void After_The_Ten_Minute_Forget_And_After_A_Restart_Nothing_Is_Barred()
    {
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out int told);
        station.AnswersNotHeard(Sender, 5.0).Should().BeTrue();
        View(station).OpeningBar.Should().Be(1);

        // ten minutes unheard: the record goes, the bar and what was found with it
        double later = 5.0 + LinkAdaptation.ForgetSeconds + 2;
        station.AnswersNotHeard(Sender, later).Should().BeFalse("nothing is known of them, so nothing has been told");
        View(station).OpeningBar.Should().Be(0);
        View(station).OpeningHeardAt.Should().AllSatisfy(v => double.IsNegativeInfinity(v).Should().BeTrue());

        // a restart is a new station: the same first contact gets the same full-band recommendation
        ToldAFullBandFormatFromFirstContactAlone(out int again);
        again.Should().Be(told);
    }

    [Fact]
    public void A_Query_From_Them_Counts_Only_When_It_Opens_One_Step_Narrower_Than_They_Were_Told()
    {
        // Told a full-band format. A query at the first-contact opening is what a station sends that never received the recommendation: it says nothing about the full-band opening.
        LinkAdaptation station = ToldAFullBandFormatFromFirstContactAlone(out int told);
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, 5.0);
        station.AnswersNotHeard(Sender, 5.0, FormatOpening.UpTo1500Hz).Should().BeFalse();
        station.ReportFor(Sender).Should().Be(told);

        // One that opens up to 3 kHz is their last query before giving up: five at the full band went unanswered before it.
        station.HeardOpening(Sender, FormatOpening.UpTo3000Hz, 9.0);
        station.AnswersNotHeard(Sender, 9.0, FormatOpening.UpTo3000Hz).Should().BeTrue();
        StandardFormats.Describe(station.ReportFor(Sender)!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz);

        // and a query at the full band is the opening itself arriving
        LinkAdaptation other = ToldAFullBandFormatFromFirstContactAlone(out _);
        other.HeardOpening(Sender, FormatOpening.Full, 5.0);
        other.AnswersNotHeard(Sender, 5.0, FormatOpening.Full).Should().BeFalse();
    }

    [Fact]
    public void A_Fresh_Record_With_Nothing_Told_Bars_Nothing()
    {
        var station = new LinkAdaptation(1);
        station.AnswersNotHeard(Sender, 1.0).Should().BeFalse();
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, 2.0);
        station.AnswersNotHeard(Sender, 3.0).Should().BeFalse("nothing has been recommended yet");
        View(station).OpeningBar.Should().Be(0);
    }

    [Fact]
    public void A_Format_That_Opens_As_First_Contact_Does_Is_Never_Barred()
    {
        int f = StandardFormats.FirstContact;
        int tried = 0;
        for (double level = 0; level >= -14; level -= 1)
        {
            var station = new LinkAdaptation(1);
            double[] weak = Profile(hz => hz <= 1500 ? level + LinkAdaptation.Footing(f) : double.NaN);
            station.HeardDecodedAs(Sender, 1, f, true, weak, 1.0, LinkAdaptation.Footing(f));
            int told = station.ReportFor(Sender)!.Value;
            if (StandardFormats.Describe(told).Opening != FormatOpening.UpTo1500Hz)
            {
                continue;
            }

            tried++;
            station.AnswersNotHeard(Sender, 100.0).Should().BeFalse("level {0}", level);
            station.ReportFor(Sender).Should().Be(told);
        }

        tried.Should().BeGreaterThan(2, "a weak path is offered a format that opens as first contact does");
    }

    [Fact]
    public void Only_The_Last_Query_Before_Giving_Up_Opens_A_Step_Narrower()
    {
        var station = new LinkAdaptation(1);
        int full = FirstList.Of(3, 18);
        for (int attempt = 1; attempt < Station.QueryAttemptsMax; attempt++)
        {
            station.QueryFormat(full, attempt).Should().Be(full, "every query but the last opens as the data would: a slow-keying neighbour's lead-in grows on lost answers, and goes first");
        }

        StandardFormats.Describe(station.QueryFormat(full, Station.QueryAttemptsMax)).Opening.Should().Be(FormatOpening.UpTo3000Hz);

        int mid = FirstList.Of(5, 20);
        station.QueryFormat(mid, 5).Should().Be(mid);
        station.QueryFormat(mid, 6).Should().Be(StandardFormats.FirstContact, "a step narrower than the 3 kHz opening is the first-contact format");

        int narrow = FirstList.Of(6, 9);
        station.QueryFormat(narrow, 1).Should().Be(narrow);
        station.QueryFormat(narrow, 6).Should().Be(narrow, "it already opens as first contact does");
    }

    [Fact]
    public void Behind_A_Wall_That_Hides_The_Full_Band_Opening_The_Link_Leaves_It_And_Settles_Where_The_Wall_Lets_It()
    {
        // The stuck link of M0LTE.OfdmFm#152, point 3, replayed with the decode model the simulator measured on it (a wall at the transmitter near 2.3 kHz, wide receive audio, level 5): a burst
        // that opens on the full band is never found; one that opens up to 3 kHz or 1.5 kHz is found; its payload decodes at up to 5.34 kbit/s and not above. The sender does as it is told.
        // Before the rule the receiver recommended 6.84 kbit/s on the 4 kHz band for ever and heard nothing.
        const double worksKbit = 5.345;
        Func<double, double> path = hz => hz <= 2300 ? 5.0 - (20 * Math.Log10(Math.Max(hz, 300) / 1000.0)) : double.NegativeInfinity;
        var station = new LinkAdaptation(1);
        int f = StandardFormats.FirstContact;
        station.HeardOpening(Sender, FormatOpening.UpTo1500Hz, 1.0);
        station.HeardDataClassified(Sender, 1, f, true, Burst(path, f), 1.0, LinkAdaptation.Footing(f), false, null, null, LossClass.Decoded, Opening(path, f));
        int told = station.ReportFor(Sender)!.Value;

        double t = 1.0;
        int found = 0;
        int unanswered = 0;
        int delivered = 0;
        var rates = new List<double>();
        for (int burst = 0; burst < 60; burst++)
        {
            t += 6.0;
            FormatSpec spec = StandardFormats.Describe(told);
            rates.Add(spec.KbitPerSecond);
            if (spec.Opening == FormatOpening.Full)
            {
                // never found: the receiver hears nothing, its own query goes unanswered, and that is all it learns
                unanswered++;
                station.AnswersNotHeard(Sender, t + 3.0);
                told = station.ReportFor(Sender)!.Value;
                continue;
            }

            found++;
            station.HeardOpening(Sender, spec.Opening, t);
            bool decoded = spec.KbitPerSecond <= worksKbit;
            if (decoded)
            {
                delivered++;
                station.HeardDataClassified(Sender, 1, told, true, Burst(path, told), t, LinkAdaptation.Footing(told), false, null, null, LossClass.Decoded, Opening(path, told));
            }
            else
            {
                station.HeardDataClassified(Sender, 1, told, false, Opening(path, told), t, LinkAdaptation.Footing(told, opening: true), false, null, null, LossClass.TooAmbitious);
            }

            told = station.ReportFor(Sender)!.Value;
        }

        unanswered.Should().BeLessThanOrEqualTo(2, "the full-band opening is given up when the queries have gone unanswered, and tried at most once more when the bar runs out before the band is learned");
        found.Should().BeGreaterThanOrEqualTo(58);
        delivered.Should().BeGreaterThanOrEqualTo(45, "the link carries traffic; before the rule it carried none");
        rates.TakeLast(20).Should().AllSatisfy(r => r.Should().BeLessThanOrEqualTo(worksKbit * 1.14, "no more than one rung over what works"));
        rates.TakeLast(20).Max().Should().BeGreaterThanOrEqualTo(4.0, "and not pinned far under it");
    }

    /// <summary>What a decoded burst of <paramref name="format"/> measures on its payload's carriers over <paramref name="path"/> (dB for a full-band burst at full drive).</summary>
    private static double[] Burst(Func<double, double> path, int format)
    {
        FormatSpec s = StandardFormats.Describe(format);
        double footing = LinkAdaptation.Footing(format);
        return Profile(hz => hz <= s.TopHz ? Floor(path(hz)) + footing : double.NaN);
    }

    /// <summary>What its opening measures.</summary>
    private static double[] Opening(Func<double, double> path, int format)
    {
        double top = StandardFormats.Describe(format).Opening switch { FormatOpening.Full => 8000.0, FormatOpening.UpTo3000Hz => 3000.0, _ => 1500.0 };
        double footing = LinkAdaptation.Footing(format, opening: true);
        return Profile(hz => hz <= top ? Floor(path(hz)) + footing : double.NaN);
    }

    // a receiver measures a dead carrier as very weak, not as nothing
    private static double Floor(double db) => double.IsNegativeInfinity(db) ? -35.0 : db;
}
