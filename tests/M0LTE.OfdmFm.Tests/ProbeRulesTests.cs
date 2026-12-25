using AwesomeAssertions;
using M0LTE.OfdmFm;
using static M0LTE.OfdmFm.Tests.EdgeRulesTests;

namespace M0LTE.OfdmFm.Tests;

/// <summary>What the rules make of a probe (M0LTE.OfdmFm#158): what it may change, what it may not, and when the next is due.</summary>
public class ProbeRulesTests
{
    private const int Sender = 2;
    private const double BoundDb = -9.9;

    private static readonly double[] Bound = [.. Enumerable.Repeat(Math.Pow(10, BoundDb / 10), StandardFormats.FullBandCarriers)];

    /// <summary>What a probe on this path measures: the path where it stands over the limit of detection, and nothing where it does not.</summary>
    private static double[] Probe(Func<double, double> path) => [.. Path(path).Select(q => q > Bound[0] ? q : 0.0)];

    /// <summary>A first-contact burst with a probe behind it.</summary>
    private static LinkReport? FirstContact(LinkAdaptation station, Func<double, double> path, double now, bool decoded = true, Func<double, double>? probe = null, LossClass? loss = null)
    {
        int format = StandardFormats.FirstContact;
        double footing = LinkAdaptation.Footing(format);
        double[] payload = Path(hz => hz <= 1501 ? path(hz) : double.NaN, footing);
        return station.HeardDataClassified(Sender, 1, format, decoded, payload, now, footing, false, null, null, loss ?? (decoded ? LossClass.Decoded : LossClass.WeakerPath), probe: new ProbeReading(Probe(probe ?? path), Bound));
    }

    [Theory]
    [InlineData(1510.0)]
    [InlineData(2010.0)]
    [InlineData(2510.0)]
    [InlineData(3010.0)]
    [InlineData(5010.0)]
    [InlineData(9000.0)]
    public void One_Probe_Sets_The_Widest_Top_Without_Learning_An_Edge(double wallHz)
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, hz => hz <= wallHz ? 20 : -30, 0);
        LinkNeighbour nb = View(station);
        StandardFormats.TopHz(nb.ProbeTop).Should().Be(StandardFormats.TopHz(Enumerable.Range(0, 16).First(t => StandardFormats.TopHz(t) <= wallHz)));
        nb.TopEdge.Should().Be(0, "one measurement never narrows an edge");
        nb.Measures.Should().Be(1, "a burst and its probe are one measurement");
        StandardFormats.Describe(nb.Recommended!.Value).Top.Should().BeGreaterThanOrEqualTo(nb.ProbeTop);
        StandardFormats.Describe(nb.Recommended.Value).TopHz.Should().BeGreaterThan(1000);
    }

    [Fact]
    public void A_Tilt_Leaves_Every_Top_Open_That_The_Probe_Can_See()
    {
        // an FM receiver's noise puts 8 kHz 15 dB under the passband's middle on a path that passes everything
        var strong = new LinkAdaptation(1);
        FirstContact(strong, hz => 45 - (20 * Math.Log10(hz / 1000)), 0);
        View(strong).ProbeTop.Should().Be(0);

        var weak = new LinkAdaptation(1);
        FirstContact(weak, hz => 4 - (20 * Math.Log10(hz / 1000)), 0);
        StandardFormats.TopHz(View(weak).ProbeTop).Should().BeInRange(4000, 5750, "what sinks out of sight is not open");
    }

    [Fact]
    public void A_Steep_Slope_With_Strong_Tones_At_The_End_Of_It_Is_Not_A_Wall()
    {
        // Winchester's receive curve over a sound card's noise: its knee drops 8 dB from 6.5 kHz to the tones beyond, and 7 to 8 kHz still reads 25 to 29 dB. The probe used to hold the top at
        // 6.5 kHz, a fifth slower than the tones carry.
        double Knee(double hz) => hz <= 5000 ? 47 : 47 - (21 * Math.Log2(hz / 5000));
        var station = new LinkAdaptation(1);
        FirstContact(station, Knee, 0);
        View(station).ProbeTop.Should().Be(0);
        StandardFormats.Describe(View(station).Recommended!.Value).TopHz.Should().Be(8000);
        FirstContact(station, Knee, 301);
        View(station).TopEdge.Should().Be(0, "two probes do not learn an edge from it either");
        // Reading's cliff is a wall
        var cliff = new LinkAdaptation(1);
        FirstContact(cliff, hz => hz <= 2510 ? 47 : Math.Max(47 - (100 * Math.Log2(hz / 2500)), 6), 0);
        StandardFormats.TopHz(View(cliff).ProbeTop).Should().BeInRange(2250, 3000);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1500.0)]
    [InlineData(3000.0)]
    public void One_Misread_Probe_Does_Not_Slow_A_Link_That_Is_Working(double detectedToHz)
    {
        // Wide bursts decode every ten seconds; then a report's probe is misread, with nothing found above a frequency; then they go on. A tone taken for dead by it was brought back by nothing until the
        // next probe, five minutes on.
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 30, 0);
        double t = 0;
        for (int i = 0; i < 6; i++)
        {
            t += 10;
            Decoded(station, View(station).Recommended!.Value, _ => 30, t);
        }

        double before = StandardFormats.Rate(View(station).Recommended!.Value);
        StandardFormats.Describe(View(station).Recommended!.Value).TopHz.Should().Be(8000);
        station.HeardProbe(Sender, new ProbeReading(Probe(hz => hz <= detectedToHz || (hz * 10) % 7 < 1 ? 30 : double.NegativeInfinity), Bound), t + 5);
        StandardFormats.Rate(View(station).Recommended!.Value).Should().BeGreaterThanOrEqualTo(before * 0.99);
        for (int i = 0; i < 6; i++)
        {
            t += 10;
            Decoded(station, View(station).Recommended!.Value, _ => 30, t);
            StandardFormats.Rate(View(station).Recommended!.Value).Should().BeGreaterThanOrEqualTo(before * 0.99, "{0} s after it", (10 * i) + 5);
        }
    }

    [Fact]
    public void After_A_Probe_The_Next_Top_Across_A_Wall_Is_Not_Used()
    {
        double Wall(double hz) => hz <= 2010 ? 12 : -30;
        int wider = 0;
        for (double lift = -8; lift <= 16; lift += 0.5)
        {
            var before = new LinkAdaptation(1);
            Decoded(before, 31, hz => Wall(hz) + lift, 0);
            Decoded(before, 31, hz => Wall(hz) + lift, 10);
            View(before).TopEdge.Should().Be(11);
            wider += StandardFormats.Describe(View(before).Recommended!.Value).Top < 11 ? 1 : 0;

            FirstContact(before, hz => Wall(hz) + lift, 50);
            View(before).ProbeTop.Should().Be(11);
            StandardFormats.Describe(View(before).Recommended!.Value).Top.Should().BeGreaterThanOrEqualTo(11, "lift {0}", lift);
        }

        wider.Should().BeGreaterThan(3, "without a probe the rule does use it");
    }

    [Fact]
    public void A_Narrow_Senders_Probe_Keeps_The_Recommendation_Inside_What_It_Sends()
    {
        foreach (double level in new[] { 0.0, 4, 8, 20, 35 })
        {
            var station = new LinkAdaptation(1);
            station.HeardProbe(Sender, new ProbeReading(Probe(hz => hz <= 1001 ? level : double.NegativeInfinity), Bound), 0);
            StandardFormats.TopHz(View(station).ProbeTop).Should().Be(1000, "level {0}", level);
            int n = View(station).Recommended!.Value;
            (n == StandardFormats.MostRobust || StandardFormats.Describe(n).TopHz <= 1000).Should().BeTrue("level {0}", level);
        }
    }

    [Fact]
    public void A_Weak_Wide_Path_Whose_Upper_Tones_Sink_Out_Of_Sight_Is_Never_Learned_As_A_Wall()
    {
        for (double level = -12; level <= 6; level += 1)
        {
            var station = new LinkAdaptation(1);
            for (int i = 0; i < 4; i++)
            {
                FirstContact(station, hz => level - (20 * Math.Log10(hz / 1000)), 300 * i);
            }

            View(station).TopEdge.Should().Be(0, "level {0}", level);
        }
    }

    [Fact]
    public void Two_Probes_Five_Minutes_Apart_Learn_A_Wall_And_A_Low_Cut_And_Two_More_Let_Them_Go()
    {
        double Cut(double hz) => hz is >= 395 and <= 2510 ? 25 : -30;
        var station = new LinkAdaptation(1);
        var reading = Probe(Cut);
        station.HeardProbe(Sender, new ProbeReading(reading, Bound), 0);
        View(station).TopEdge.Should().Be(0);
        View(station).LowEdge.Should().Be(0);
        station.HeardProbe(Sender, new ProbeReading(reading, Bound), 301);
        StandardFormats.TopHz(View(station).TopEdge).Should().Be(2500);
        View(station).LowEdge.Should().Be(2);

        var open = Probe(_ => 25);
        station.HeardProbe(Sender, new ProbeReading(open, Bound), 602);
        View(station).TopEdge.Should().NotBe(0, "one probe does not widen an edge either");
        station.HeardProbe(Sender, new ProbeReading(open, Bound), 903);
        View(station).TopEdge.Should().Be(0);
        View(station).LowEdge.Should().Be(1, "the low edge comes down a step at a time");
    }

    [Fact]
    public void A_Payload_Decoded_On_A_Tone_Outranks_The_Probe_On_It()
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 20, 0, probe: _ => 24);
        View(station).EstimateDb[30].Should().BeApproximately(20, 1e-9, "the payload used it");
        // 25 December 2026, M0LTE.OfdmFm#193: was the probe's 24. Past what a payload has shown, a probe says no more than the estimate would with no probe.
        View(station).EstimateDb[200].Should().BeApproximately(PastPayload(20, 200), 1e-6, "only the probe reached it, and it does not make the path look better than the payload does");
    }

    // What the estimate takes a tone for past the highest one a first-contact payload uses: 20 dB a decade down from there, and 3 dB of caution.
    private static double PastPayload(double level, int carrier) =>
        level - (20 * Math.Log10(Hz(carrier) / Hz(StandardFormats.Describe(StandardFormats.FirstContact).Carriers - 1))) - LinkAdaptation.CoarseDb;

    [Fact]
    public void A_Probe_Lowers_The_Estimate_And_Never_Raises_It()
    {
        // Under impulse noise every query and first contact after a loss brought a probe, and each put the rate straight back up (M0LTE.OfdmFm#193).
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 12, 0);
        for (int i = 1; i <= 4; i++)
        {
            Decoded(station, View(station).Recommended!.Value, _ => 12, 10 * i);
        }

        double[] before = View(station).EstimateDb.ToArray();
        int measures = View(station).Measures;
        double rate = StandardFormats.Rate(View(station).Recommended!.Value);
        station.HeardProbe(Sender, new ProbeReading(Probe(_ => 30), Bound), 45);
        station.HeardProbe(Sender, new ProbeReading(Probe(_ => 30), Bound), 50);
        View(station).EstimateDb.ToArray().Zip(before, (now, was) => now - was).Should().OnlyContain(rise => rise <= 1e-9);
        View(station).Measures.Should().Be(measures, "the first measurements of a neighbour raise its recommendation at once, and a probe by itself is not one");
        StandardFormats.Rate(View(station).Recommended!.Value).Should().BeLessThanOrEqualTo(rate);

        station.HeardProbe(Sender, new ProbeReading(Probe(_ => 4), Bound), 55);
        station.HeardProbe(Sender, new ProbeReading(Probe(_ => 4), Bound), 60);
        StandardFormats.Rate(View(station).Recommended!.Value).Should().BeLessThan(0.75 * rate, "it does lower it");
    }

    [Fact]
    public void Tones_Known_Only_From_A_Probe_Follow_The_Payloads_Up()
    {
        // a path that was weak at first contact and is 15 dB better from then on: no probe need say so
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 3, 0);
        double weak = StandardFormats.Rate(View(station).Recommended!.Value);
        for (int i = 1; i <= 12; i++)
        {
            Decoded(station, View(station).Recommended!.Value, _ => 18, 10 * i);
        }

        var fresh = new LinkAdaptation(1);
        FirstContact(fresh, _ => 18, 0);
        StandardFormats.Rate(View(station).Recommended!.Value).Should().BeGreaterThan(3 * weak).And.BeGreaterThanOrEqualTo(0.9 * StandardFormats.Rate(View(fresh).Recommended!.Value));
    }

    [Fact]
    public void Extra_Drive_Is_Not_Tried_On_A_Path_A_Probe_Has_Shown_To_End_In_A_Wall()
    {
        var walled = new LinkAdaptation(1);
        FirstContact(walled, hz => hz <= 2510 ? 30 : -30, 0);
        View(walled).TopEdge.Should().Be(0);
        LinkAdaptation.HasLearnedEdge(View(walled)).Should().BeTrue("one probe has shown it, though a second has yet to agree");
        var open = new LinkAdaptation(1);
        FirstContact(open, _ => 30, 0);
        LinkAdaptation.HasLearnedEdge(View(open)).Should().BeFalse();
    }

    [Fact]
    public void A_Probe_That_Reads_Far_Worse_Than_The_Payload_Before_It_Is_Not_Believed()
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 20, 0, probe: _ => 16);
        View(station).ProbeTop.Should().Be(0);
        double.IsNaN(View(station).EstimateDb[200]).Should().BeTrue();
    }

    [Fact]
    public void A_Probe_On_A_Failed_Burst_Never_Raises_Anything_And_Counts_For_Less_Where_Nothing_Was_Known()
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 10, 0);
        double[] before = View(station).EstimateDb.ToArray();
        FirstContact(station, _ => 4, 5, decoded: false, probe: _ => 25);
        View(station).EstimateDb.ToArray().Zip(before, (now, was) => now - was).Should().OnlyContain(rise => rise <= 1e-9);

        var fresh = new LinkAdaptation(1);
        FirstContact(fresh, _ => 4, 0, decoded: false, probe: _ => 25);
        View(fresh).EstimateDb[200].Should().BeLessThan(View(fresh).EstimateDb[50] - LinkAdaptation.CoarseDb, "past what the failed burst's opening showed it says no more than that would").And.BeGreaterThan(-30);
    }

    [Theory]
    [InlineData((int)LossClass.Sudden)]
    [InlineData((int)LossClass.IsolatedSymbols)]
    [InlineData((int)LossClass.HitAtStart)]
    [InlineData((int)LossClass.Flutter)]
    public void A_Probe_Behind_A_Burst_That_Something_Landed_On_Is_Dropped(int loss)
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, _ => 20, 0, decoded: false, loss: (LossClass)loss);
        View(station).EstimateDb.ToArray().Should().OnlyContain(v => double.IsNaN(v));
        View(station).ProbeTop.Should().Be(0);
    }

    [Fact]
    public void A_Tone_Not_Detected_Is_Not_Raised_By_What_Moves_On_Others_And_Is_By_A_Payload_That_Reaches_It()
    {
        var station = new LinkAdaptation(1);
        FirstContact(station, hz => hz <= 3010 ? 0 : -30, 0);
        View(station).EstimateDb[250].Should().Be(double.NegativeInfinity);
        for (int i = 1; i < 5; i++)
        {
            Decoded(station, StandardFormats.Number(0, 7, 8), hz => hz <= 3010 ? 20 : -10, i);
        }

        View(station).EstimateDb[250].Should().Be(double.NegativeInfinity);
        Decoded(station, 20, _ => 20, 10);
        View(station).EstimateDb[250].Should().BeApproximately(20, 1e-9);
        View(station).ProbeTop.Should().Be(0, "a full-band payload got through");
    }

    [Fact]
    public void Three_Openings_Take_The_Top_Past_What_A_Probe_On_A_Weak_Path_Could_See()
    {
        // The probe came in a fade and saw 1.5 kHz of the path. When the path is back the openings, which reach 3 kHz, show the rest.
        var station = new LinkAdaptation(1);
        FirstContact(station, hz => hz <= 2010 ? 0 : -15, 0);
        StandardFormats.TopHz(View(station).ProbeTop).Should().Be(2000);
        for (int i = 0; i < 3; i++)
        {
            Decoded(station, StandardFormats.Number(0, 11, 10), _ => 15, 10 + i);
        }

        StandardFormats.TopHz(View(station).ProbeTop).Should().Be(3000);
        Decoded(station, StandardFormats.Number(0, 11, 10), _ => 15, 14);
        Decoded(station, StandardFormats.Number(0, 11, 10), _ => 15, 15);
        StandardFormats.Describe(View(station).Recommended!.Value).TopHz.Should().Be(3000);
    }

    [Fact]
    public void Everything_A_Probe_Set_Goes_With_The_Record_After_Ten_Minutes_Unheard()
    {
        double Wall(double hz) => hz <= 2510 ? 20 : -30;
        var station = new LinkAdaptation(1);
        FirstContact(station, Wall, 0);
        FirstContact(station, Wall, 301);
        station.ProbeSent(Sender, 301);
        station.HeardReport(Sender, 100, false, 302);
        View(station).TopEdge.Should().NotBe(0);
        View(station).ProbeTop.Should().NotBe(0);

        // the next burst comes from a path that is open now, with no probe: it is judged as a first contact of a neighbour nothing is known of
        FirstContact(station, _ => 20, 302 + LinkAdaptation.ForgetSeconds + 1, probe: _ => 10);
        LinkNeighbour nb = View(station);
        nb.TopEdge.Should().Be(0);
        nb.ProbeTop.Should().Be(0);
        nb.Measures.Should().Be(1);
        double.IsNaN(nb.EstimateDb[200]).Should().BeTrue();
        station.ProbeDue(Sender, 303 + LinkAdaptation.ForgetSeconds + 1, gaveUp: false).Should().BeTrue();
    }

    [Fact]
    public void A_Burst_With_A_Probe_Allocates_Nothing_Once_The_Station_Is_Known()
    {
        var station = new LinkAdaptation(1);
        int format = StandardFormats.FirstContact;
        double footing = LinkAdaptation.Footing(format);
        double[] payload = Path(hz => hz <= 1501 ? 15 : double.NaN, footing);
        double[] opening = Path(hz => hz <= 1501 ? 15 : double.NaN, footing);
        double[] low = [30, 30, 30, 30];
        double[] probe = Probe(_ => 15);
        double t = 0;
        void Round()
        {
            t += 5;
            station.HeardDataClassified(Sender, 1, format, true, payload, t, footing, false, null, null, LossClass.Decoded, opening, low, new ProbeReading(probe, Bound));
            station.HeardDataClassified(Sender, 1, format, false, payload, t + 1, footing, false, null, null, LossClass.WeakerPath, default, default, new ProbeReading(probe, Bound));
            station.HeardProbe(Sender, new ProbeReading(probe, Bound), t + 2);
            station.ProbeDue(Sender, t + 3, false);
            station.ProbeSent(Sender, t + 3);
        }

        for (int i = 0; i < 6; i++)
        {
            Round();
        }

        AllocationMeasure.Minimum(Round).Should().Be(0);
    }

    // ---- when one is due ----

    [Fact]
    public void A_Probe_Is_Due_Until_A_Report_Comes_And_Then_Every_Five_Minutes_Or_When_The_Path_Is_Much_Better()
    {
        var station = new LinkAdaptation(1);
        int told = StandardFormats.Number(0, 7, 15);
        station.ProbeDue(Sender, 0, gaveUp: false).Should().BeTrue("none has been sent");
        station.ProbeSent(Sender, 0);
        station.ProbeDue(Sender, 5, gaveUp: false).Should().BeTrue("nothing says they had it");
        station.ProbeDue(Sender, 5, gaveUp: true).Should().BeFalse("a station that does not answer is probed every five minutes only");
        station.HeardReport(Sender, null, false, 6);
        station.ProbeDue(Sender, 7, gaveUp: false).Should().BeTrue("a prelude with no recommendation is not a report");
        station.HeardReport(Sender, told, false, 8);
        station.ProbeDue(Sender, 9, gaveUp: false).Should().BeFalse();
        station.HeardReport(Sender, told + 2, false, 20);
        station.ProbeDue(Sender, 21, gaveUp: false).Should().BeFalse("two steps better");
        station.HeardReport(Sender, told + 3, false, 30);
        station.ProbeDue(Sender, 31, gaveUp: false).Should().BeTrue("three steps better: what the last could not see may be there now");
        station.ProbeSent(Sender, 32);
        station.HeardReport(Sender, told + 3, false, 33);
        station.ProbeDue(Sender, 331, gaveUp: false).Should().BeFalse();
        station.ProbeDue(Sender, 332, gaveUp: false).Should().BeTrue("five minutes");
    }

    [Fact]
    public void A_Probe_Behind_A_Burst_That_Was_Hit_Counts_As_Not_Sent()
    {
        var station = new LinkAdaptation(1);
        station.ProbeSent(Sender, 0);
        station.HeardReport(Sender, StandardFormats.FirstContact, failed: true, 2, notHeld: true);
        station.ProbeDue(Sender, 3, gaveUp: false).Should().BeTrue();

        station.ProbeSent(Sender, 4);
        station.HeardReport(Sender, StandardFormats.FirstContact, failed: true, 5);
        station.ProbeDue(Sender, 6, gaveUp: false).Should().BeFalse("a failure held against the path left the probe good");
    }

    [Fact]
    public void An_Identification_Counts_As_A_Probe_To_Everyone_Known()
    {
        var station = new LinkAdaptation(1);
        station.HeardReport(Sender, 100, false, 0);
        station.HeardReport(3, 100, false, 0);
        station.ProbeSentToEveryone(1);
        station.HeardReport(Sender, 100, false, 2);
        station.HeardReport(3, 100, false, 2);
        station.ProbeDue(Sender, 3, gaveUp: false).Should().BeFalse();
        station.ProbeDue(3, 3, gaveUp: false).Should().BeFalse();
        station.ProbeDue(4, 3, gaveUp: false).Should().BeTrue("a station not known then");
    }
}
