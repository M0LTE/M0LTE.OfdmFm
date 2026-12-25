using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// How much of a burst's opening arrived (M0LTE.OfdmFm#133): a start cut off by a slow key-up is found and left out of what is measured, and a whole opening, however weak, is not called cut.
/// The table over two hundred bursts a row is <see cref="OpeningStartLab"/>; these are the cases that must hold on every seed.
/// </summary>
public class OpeningStartTests
{
    private const int Sym = BurstRenderer.SymbolSamples;

    [Fact]
    public void A_Whole_Opening_Is_Not_Called_Cut_However_Weak_Or_Strong()
    {
        foreach (int format in OpeningStartLab.Formats)
        {
            FormatOpening opening = StandardFormats.Describe(format).Opening;
            var measurer = new OpeningMeasurer();
            foreach (double level in new[] { -6.0, -3, 0, 3, 6, 12, 20, 40 })
            {
                for (int seed = 1; seed <= 24; seed++)
                {
                    (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(format, seed, level, OpeningStartLab.Start.Whole, 0);
                    measurer.FindStart(capture, start, opening, bits, out int first, out int cut).Should().BeTrue();
                    first.Should().Be(0, $"{opening} at {level} dB, seed {seed}: all of it arrived");
                    cut.Should().Be(0);
                }
            }
        }
    }

    [Fact]
    public void A_Start_Lost_To_A_Slow_Key_Up_Is_Found_And_Measured()
    {
        // 62 ms is what a 150 ms key-up takes from an opening behind the default 88 ms of lead-in: one whole symbol and 0.41 of the next.
        foreach (int format in new[] { FirstList.Old(146), StandardFormats.FirstContact })
        {
            FormatOpening opening = StandardFormats.Describe(format).Opening;
            var measurer = new OpeningMeasurer();
            foreach (double level in new[] { 6.0, 12, 20, 40 })
            {
                for (int seed = 1; seed <= 24; seed++)
                {
                    (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(format, seed, level, OpeningStartLab.Start.Cut, 62);
                    measurer.FindStart(capture, start, opening, bits, out int first, out int cut, out bool keyUp).Should().BeTrue();
                    if (level >= 12)
                    {
                        keyUp.Should().BeTrue($"{opening} at {level} dB, seed {seed}: nothing, one symbol in part, then the burst at one level");
                    }

                    if (level < 12)
                    {
                        // At 6 dB the symbol that is missing altogether is always found; the one that is 0.59 there is now and then within the noise of whole, and is then kept. From 12 dB up the cut reads up to 8 ms short of the 60.7 ms that is missing after the prefix: in noise a symbol that is not there still reads a little there.
                        first.Should().BeInRange(1, 2, $"{opening} at {level} dB, seed {seed}");
                        continue;
                    }

                    first.Should().Be(2, $"{opening} at {level} dB, seed {seed}: the third training symbol is the first whole one");
                    (cut / 48.0).Should().BeInRange(52, 63, $"{opening} at {level} dB, seed {seed}: 62 ms is missing, less the symbol's 1.3 ms of prefix, which is not looked at");
                }
            }
        }
    }

    [Fact]
    public void A_Full_Band_Opening_That_Lost_Part_Of_Its_One_Training_Symbol_Is_Found()
    {
        var measurer = new OpeningMeasurer();
        for (int seed = 1; seed <= 24; seed++)
        {
            (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(FirstList.Old(31), seed, 40, OpeningStartLab.Start.Cut, 12);
            measurer.FindStart(capture, start, FormatOpening.Full, bits, out int first, out int cut).Should().BeTrue();
            first.Should().Be(1, $"seed {seed}: its only training symbol is not whole");
            (cut / 48.0).Should().BeInRange(8, 13, $"seed {seed}: 12 ms is missing, less the prefix");
        }
    }

    [Fact]
    public void A_Burst_With_Its_Start_Cut_Off_Decodes_And_Reads_The_Path_It_Came_Over()
    {
        // The fault of M0LTE.OfdmFm#133: with the missing symbols averaged in, this burst read about 8 dB on a path that gives 40.
        for (int seed = 1; seed <= 8; seed++)
        {
            double Reading(OpeningStartLab.Start kind)
            {
                (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(FirstList.Old(146), seed, 40, kind, 62);
                BurstHeaderCodec.TryRead(bits, out BurstHeader header).Should().BeTrue();
                var receiver = new TrackedReceiver();
                var payload = new byte[PayloadReceiver.PayloadRoom(header)];
                receiver.Receive(capture, start, header, bits, payload).CheckPassed.Should().BeTrue($"seed {seed}: the burst decodes");
                receiver.FirstWholeSymbol.Should().Be(kind == OpeningStartLab.Start.Cut ? 2 : 0);
                return MedianDb(receiver.Quality, StandardFormats.Describe(FirstList.Old(146)).Carriers);
            }

            double whole = Reading(OpeningStartLab.Start.Whole);
            double cut = Reading(OpeningStartLab.Start.Cut);
            whole.Should().BeGreaterThan(30, $"seed {seed}");
            cut.Should().BeGreaterThan(whole - 1.5, $"seed {seed}: the cut start is left out, so the burst reads what the whole one does");
        }
    }

    [Fact]
    public void A_Failed_Burst_Whose_Start_Was_Cut_Has_Its_Opening_Read_From_The_Training_That_Arrived()
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            double Reading(OpeningStartLab.Start kind)
            {
                (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(StandardFormats.FirstContact, seed, 20, kind, 62);
                BurstHeaderCodec.TryRead(bits, out BurstHeader header).Should().BeTrue();
                var receiver = new PayloadReceiver();
                var quality = new double[BurstRenderer.Carriers];
                receiver.MeasureOpening(capture, start, header, bits, quality).Should().BeTrue();
                return MedianDb(quality, HeaderReader.OpeningCarriers(FormatOpening.UpTo1500Hz));
            }

            double whole = Reading(OpeningStartLab.Start.Whole);
            double cut = Reading(OpeningStartLab.Start.Cut);
            cut.Should().BeGreaterThan(whole - 3, $"seed {seed}: four training symbols are left of six, and they read what six do within their own scatter");
        }
    }

    [Fact]
    public void The_Openings_A_Cut_Leaves_Usable()
    {
        LinkAdaptation.FirstOpeningAfterCut(0).Should().Be((int)FormatOpening.Full, "a whole opening bars nothing");
        LinkAdaptation.FirstOpeningAfterCut(1).Should().Be((int)FormatOpening.UpTo3000Hz, "the full band has one training symbol and survives no cut");
        LinkAdaptation.FirstOpeningAfterCut((2 * Sym) - LinkAdaptation.CutSpreadSamples).Should().Be((int)FormatOpening.UpTo3000Hz, "three training symbols survive two symbols' worth, less the key-up's spread");
        LinkAdaptation.FirstOpeningAfterCut((2 * Sym) - LinkAdaptation.CutSpreadSamples + 1).Should().Be((int)FormatOpening.UpTo1500Hz);
        LinkAdaptation.FirstOpeningAfterCut(100 * Sym).Should().Be((int)FormatOpening.UpTo1500Hz, "the narrowest opening is always allowed");
    }

    [Fact]
    public void A_Receiver_Recommends_No_Opening_That_The_Cut_Would_Leave_Without_Training()
    {
        var good = new double[BurstRenderer.Carriers];
        Array.Fill(good, 1e5);
        var link = new LinkAdaptation(1);
        double now = 0;
        for (int i = 0; i < 4; i++)
        {
            now += 6;
            link.HeardOpeningStart(2, mine: true, 2976, now);
            link.HeardData(2, 1, FirstList.Old(31), true, good, now);
        }

        link.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        StandardFormats.Describe(nb!.Recommended!.Value).Opening.Should().Be(FormatOpening.UpTo3000Hz, "a start cut by 62 ms leaves a full-band opening nothing, and the opening up to 3 kHz one whole training symbol");
        StandardFormats.Rate(nb.Recommended.Value).Should().BeGreaterThan(20, "the fastest format that opens that way, which the path carries");

        for (int i = 0; i < 2; i++)
        {
            now += 6;
            link.HeardOpeningStart(2, mine: true, 0, now);
            link.HeardData(2, 1, FirstList.Old(159), true, good, now);
        }

        nb.Recommended.Should().Be(FirstList.Old(31), "once bursts arrive whole the full band is recommended again, after the usual two bursts for a step up");
    }

    [Fact]
    public void A_Cut_Seen_On_A_Burst_To_Someone_Else_Counts_Only_Until_One_To_This_Station_Is_Read()
    {
        var link = new LinkAdaptation(1);
        link.HeardOpeningStart(2, mine: false, 2976, 1);
        link.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        nb!.OpeningCut.Should().Be(2976, "nothing better is known yet");
        link.HeardOpeningStart(2, mine: true, 0, 2);
        nb.OpeningCut.Should().Be(0, "a burst to this station went at the lead-in kept for it");
        link.HeardOpeningStart(2, mine: false, 2976, 3);
        nb.OpeningCut.Should().Be(0, "a burst to everyone goes at the default lead-in and says nothing about that one");
    }

    [Fact]
    public void Once_A_Burst_Has_Arrived_Whole_One_Short_Start_Does_Not_Hold_The_Short_Openings_Back()
    {
        var link = new LinkAdaptation(1);
        link.HeardOpeningStart(2, mine: true, 2976, 1);
        link.TryGetNeighbour(2, out LinkNeighbour? nb).Should().BeTrue();
        nb!.OpeningCut.Should().Be(2976, "nothing of theirs has arrived whole yet: a slow key-up is short from the first burst");
        link.HeardOpeningStart(2, mine: true, 0, 2);
        nb.OpeningCut.Should().Be(0);
        link.HeardOpeningStart(2, mine: true, 2976, 3);
        nb.OpeningCut.Should().Be(0, "short once after a whole one: a fade or a hit");
        link.HeardOpeningStart(2, mine: true, 2976, 4);
        nb.OpeningCut.Should().Be(2976, "short twice running by the same amount: their key-up");
    }

    [Fact]
    public void A_Cut_Is_A_Key_Ups_Only_When_The_Burst_Before_Was_Cut_Too()
    {
        var link = new LinkAdaptation(1);
        link.HeardOpeningStart(2, mine: true, 0, 1).Should().BeTrue("a whole opening has nothing to leave out");
        link.HeardOpeningStart(2, mine: true, 2976, 2).Should().BeFalse("cut once: a hit, for all this burst shows");
        link.HeardOpeningStart(2, mine: true, 5000, 3).Should().BeTrue("cut again, by whatever amount: a key-up varies from one transmission to the next");
        link.HeardOpeningStart(2, mine: false, 2976, 5).Should().BeFalse("a burst to someone else goes at another lead-in and is compared with its own kind");
        link.HeardOpeningStart(2, mine: false, 2976, 6).Should().BeTrue();
        link.HeardOpeningStart(2, mine: true, 0, 7).Should().BeTrue();
        link.HeardOpeningStart(2, mine: true, 2976, 8).Should().BeFalse("a whole burst between starts the comparison again");
    }

    [Fact]
    public void A_Fade_A_Receivers_Attack_And_Flutter_Are_Not_A_Key_Ups_Shape()
    {
        foreach (int format in new[] { FirstList.Old(146), StandardFormats.FirstContact })
        {
            FormatOpening opening = StandardFormats.Describe(format).Opening;
            var measurer = new OpeningMeasurer();
            foreach ((OpeningStartLab.Start kind, double amount) in new[] { (OpeningStartLab.Start.Attack, 0.0), (OpeningStartLab.Start.Fade, 6.0), (OpeningStartLab.Start.Fade, 3.0), (OpeningStartLab.Start.Flutter, 0.5), (OpeningStartLab.Start.Flutter, 0.9), (OpeningStartLab.Start.Echo, 0.7), (OpeningStartLab.Start.Cut, 12.0), (OpeningStartLab.Start.Cut, 30.0) })
            {
                foreach (double level in new[] { 6.0, 20, 40 })
                {
                    for (int seed = 1; seed <= 24; seed++)
                    {
                        (float[] capture, int start, byte[] bits) = OpeningStartLab.Make(format, seed, level, kind, amount);
                        measurer.FindStart(capture, start, opening, bits, out _, out _, out bool keyUp).Should().BeTrue();
                        keyUp.Should().BeFalse($"{opening}, {kind} {amount}, {level} dB, seed {seed}: weak symbols and not absent ones, or a level that does not hold, or less than a symbol short");
                    }
                }
            }
        }
    }

    private static double MedianDb(ReadOnlySpan<double> quality, int carriers)
    {
        var values = new List<double>();
        for (int c = 0; c < carriers; c++)
        {
            if (!double.IsNaN(quality[c]))
            {
                values.Add(10 * Math.Log10(Math.Max(quality[c], 1e-12)));
            }
        }

        values.Sort();
        return values[values.Count / 2];
    }
}
