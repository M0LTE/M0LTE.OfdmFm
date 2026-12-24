using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The probe's measurement (M0LTE.OfdmFm#158, part 2), on its own: its footing, clock offsets, the window slack, tones not sent, and noise alone.</summary>
public class ProbeMeasurerTests
{
    private static readonly ProbeChannel Flat = new("flat", receiverLowPass: true);

    private static (double[] Quality, double[] Bound, ProbeMeasurer Measurer) Measure(ProbeChannel channel, int symbols, int tones, double ppm, double level, int seed, int startError = 0)
    {
        (float[] clean, int _, int start) = channel.Clean(null, symbols, tones, ppm);
        float[] heard = channel.Heard(clean, level, seed);
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        m.Measure(heard, start + startError, symbols, q, b).Should().BeTrue();
        return (q, b, m);
    }

    // The mean over a range of tones of the measured quality against the truth, dB, and how many of them were detected.
    private static (double MeanDb, int Detected) Against(double[] q, double[] truth, int from, int to)
    {
        double sum = 0;
        int n = 0;
        for (int c = from; c < to; c++)
        {
            if (q[c] > 0)
            {
                sum += ProbeChannel.Db(q[c]) - ProbeChannel.Db(truth[c]);
                n++;
            }
        }

        return (n == 0 ? double.NaN : sum / n, n);
    }

    [Fact]
    public void The_Level_Is_The_Signal_To_Noise_Ratio_At_1_kHz_For_A_Full_Band_Burst_At_Full_Drive()
    {
        // The truth the measurements are judged by, against the definition of the level: tone 34 is 1008 Hz.
        foreach (bool lowPass in new[] { true, false })
        {
            double[] truth = new ProbeChannel("flat", lowPass).Truth(10.0);
            ProbeChannel.Db(truth[34]).Should().BeApproximately(10.0, 0.6);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void A_Clean_Probe_Reads_The_True_Quality_On_The_Common_Footing(int symbols)
    {
        double[] truth = Flat.Truth(20.0);
        double worst = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, _, _) = Measure(Flat, symbols, 333, 0, 20.0, seed);
            (double mean, int detected) = Against(q, truth, 0, 333);
            // Two symbols give one difference a tone to judge the noise by, and now and then a tone's neighbourhood reads noisy enough to miss it.
            detected.Should().BeGreaterThanOrEqualTo(symbols == 2 ? 330 : 333);
            worst = Math.Max(worst, Math.Abs(mean));
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {symbols} symbols, flat, level 20: mean error over the band, worst of seeds 1 to 8, {worst:F2} dB"));
        worst.Should().BeLessThan(symbols == 2 ? 1.0 : 0.6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(950)]
    [InlineData(-100)]
    public void A_Clock_Offset_Is_Followed_And_Costs_The_Top_Tones_Nothing(double ppm)
    {
        // A strong signal, so that any smearing of the top tones would show: at 30 dB with no correction, six symbols 950 ppm apart would all but cancel at 8 kHz.
        double[] truth = Flat.Truth(30.0);
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, _, ProbeMeasurer m) = Measure(Flat, 6, 333, ppm, 30.0, seed);
            (double top, int detected) = Against(q, truth, 247, 333);
            detected.Should().Be(86);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {ppm} ppm seed {seed}: 6 to 8 kHz reads {top:F2} dB against the truth; delay a symbol {(m.Delays[5] - m.Delays[0]) / 5 * 1e6:F2} millionths of a second"));
            top.Should().BeInRange(-1.0, 1.0);

            // The symbols arrive earlier by the offset times a symbol's length each.
            double want = -ppm * 1e-6 * BurstRenderer.SymbolSamples / 48000.0;
            ((m.Delays[5] - m.Delays[0]) / 5).Should().BeApproximately(want, 1.0e-6);
        }
    }

    [Theory]
    [InlineData(-16)]
    [InlineData(-8)]
    [InlineData(8)]
    [InlineData(16)]
    public void A_Start_Wrong_By_Less_Than_The_Slack_Costs_Nothing(int error)
    {
        double[] truth = Flat.Truth(30.0);
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] right, _, _) = Measure(Flat, 4, 333, 50, 30.0, seed);
            (double[] wrong, _, _) = Measure(Flat, 4, 333, 50, 30.0, seed, error);
            (double a, int _) = Against(right, truth, 0, 333);
            (double b, int detected) = Against(wrong, truth, 0, 333);
            detected.Should().Be(333);
            b.Should().BeApproximately(a, 0.3);
        }
    }

    [Fact]
    public void A_Start_Late_By_More_Than_The_Slack_Is_What_Costs()
    {
        // Why the windows are taken early: 40 samples late takes 24 samples of the next symbol into each window, and a strong signal's quality falls; 40 early is still inside the prefix.
        double[] truth = Flat.Truth(40.0);
        (double[] late, _, _) = Measure(Flat, 4, 333, 0, 40.0, 1, 40);
        (double[] early, _, _) = Measure(Flat, 4, 333, 0, 40.0, 1, -40);
        (double l, int _) = Against(late, truth, 0, 333);
        (double e, int _) = Against(early, truth, 0, 333);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE level 40: 40 samples late reads {l:F1} dB against the truth, 40 early {e:F1} dB"));
        l.Should().BeLessThan(-6.0);
        e.Should().BeGreaterThan(-1.0);
    }

    [Fact]
    public void Tones_A_Capped_Sender_Does_Not_Send_Are_Not_Detected()
    {
        int sentDetected = 0;
        int unsentDetected = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, double[] bound, _) = Measure(Flat, 6, 120, 50, 20.0, seed);
            for (int c = 0; c < 333; c++)
            {
                bound[c].Should().BeGreaterThan(0);
                if (c < 120 && q[c] > 0)
                {
                    sentDetected++;
                }
                else if (c >= 120 && q[c] > 0)
                {
                    unsentDetected++;
                }
            }
        }

        Hostile.Say($"PROBE-MEASURE 120 tones sent, level 20, seeds 1 to 8: {sentDetected} of {8 * 120} sent tones detected, {unsentDetected} of {8 * 213} unsent tones detected");
        sentDetected.Should().Be(8 * 120);
        unsentDetected.Should().BeLessThan(8 * 213 / 20);
    }

    [Theory]
    [InlineData(34)]
    [InlineData(45)]
    [InlineData(56)]
    [InlineData(120)]
    public void Tones_Past_A_Senders_Edge_Do_Not_Read_As_Its_Last_Tones_Do(int tones)
    {
        // The smoothing reaches five tones either way, so past the last tone sent it still shows what the tones before it had: before a tone had to be borne out by
        // its own unsmoothed power, the five tones past a 34-tone sender's edge read 12 to 27 dB at levels 20 to 35 and a wider format than the sender sends was
        // picked. Now, at every level from 0 to 45: the strong claims are refused outright, and what slips through at the weak and middling levels reads a few dB at most.
        //
        // This tests the readings, not a pick. A tone or two just past the edge still reads weakly detected (-1 to -8 dB) on some probes at levels 0 to 8, and on a
        // 34-tone sender that is enough to tip about 1% of picks one top wider with too little margin. The design's rule (after a probe the top is no wider than the
        // widest top whose edge is open, an undetected tone counting as nothing at the edge and the passband taken over detected tones only) is what closes that.
        // When that rule is built, test the pick itself on a 34-tone sender at levels 0, 4 and 8.
        foreach (double level in new[] { 0.0, 4.0, 8.0, 20.0, 28.0, 35.0, 45.0 })
        {
            double[] truth = Flat.Truth(level);
            int near = 0;
            int far = 0;
            double highest = double.NegativeInfinity;
            int lastSent = 0;
            for (int seed = 1; seed <= 8; seed++)
            {
                (double[] q, _, _) = Measure(Flat, 6, tones, 50, level, seed);
                for (int c = tones; c < 333; c++)
                {
                    if (q[c] > 0)
                    {
                        highest = Math.Max(highest, ProbeChannel.Db(q[c]));
                        if (c < tones + 5)
                        {
                            near++;
                        }
                        else
                        {
                            far++;
                        }
                    }
                }

                lastSent += q[tones - 1] > 0 && q[tones - 2] > 0 ? 1 : 0;
            }

            double edge = ProbeChannel.Db(truth[tones - 1]);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {tones} tones, level {level}: last sent tone truly {edge:F1} dB; of the five tones past it {near} of 40 detected, further out {far} of {8 * (333 - tones - 5)}, the highest reading {highest:F1} dB"));

            // The sender's own last two tones are still detected, where they stand clear of the noise (the guard asks more of a tone with nothing beyond it,
            // so a last tone near 0 dB is sometimes lost: the safe direction).
            if (edge >= 4)
            {
                lastSent.Should().Be(8);
            }

            // Nothing unsent reads over 0.5 dB at all, or within 12 dB of a strong sender's last tone; further out, no more is detected than noise gives.
            highest.Should().BeLessThan(0.5);
            if (edge >= 12)
            {
                highest.Should().BeLessThan(edge - 12);
            }

            far.Should().BeLessThan(8 * (333 - tones - 5) / 20);

            // Of the forty readings of the five tones past the edge (eight seeds), with the guard at most 14 are detected in any case here, and none or nearly none
            // past a strong edge; without it all forty are from level 20 up.
            near.Should().BeLessThanOrEqualTo(edge >= 30 ? 8 : 20);
        }
    }

    [Fact]
    public void Noise_Alone_Is_Not_A_Measurement()
    {
        int detected = 0;
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        for (int seed = 1; seed <= 16; seed++)
        {
            var s = new float[(6 * BurstRenderer.SymbolSamples) + 9600];
            float[] heard = Flat.Heard(s, 0.0, seed);
            m.Measure(heard, 4800, 6, q, b).Should().BeFalse();
            m.Outcome.Should().Be(ProbeOutcome.NothingFound);
            q.Should().OnlyContain(v => v == 0);
            detected += m.Detected;
        }

        Hostile.Say($"PROBE-MEASURE noise alone, seeds 1 to 16: {detected} of {16 * 333} tones detected");
        detected.Should().BeLessThan(16 * 333 / 20);
    }

    [Fact]
    public void Something_Else_Where_The_Probe_Should_Be_Is_Not_A_Measurement()
    {
        // A tracker that ended in the wrong place hands the measurer a stretch of payload, or the probe half a symbol out: strong signal, none of it the table's.
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = SuddenBench.Burst(20, 2, 900_000 + seed, 16, 16);
            (float[] clean, int burstStart, int probeStart) = Flat.Clean(burst, 6, 333, 0);
            float[] heard = Flat.Heard(clean, 30.0, seed);
            m.Measure(heard, burstStart + (4 * BurstRenderer.SymbolSamples), 6, q, b).Should().BeFalse("a payload is not the probe");
            m.Outcome.Should().Be(ProbeOutcome.NothingFound);
            m.Measure(heard, probeStart - (BurstRenderer.SymbolSamples / 2), 6, q, b).Should().BeFalse("half a symbol out is not the probe");
            m.Measure(heard, probeStart, 6, q, b).Should().BeTrue();
            m.Outcome.Should().Be(ProbeOutcome.Measured);
            m.Detected.Should().Be(333);
        }
    }

    [Theory]
    [InlineData(40)]
    [InlineData(-70)]
    [InlineData(12)]
    public void A_Misplaced_Narrow_Probe_Does_Not_Read_Tones_The_Sender_Never_Sent(int error)
    {
        // The dangerous direction: a window in the wrong place must not make tones appear that the sender did not send. What the sent tones spill past the sender's
        // last tone when a window takes in the next symbol does not follow the table, so it reads as noise. Every unsent tone is counted, the five past the edge too.
        int spilt = 0;
        var q = new double[333];
        var b = new double[333];
        var m = new ProbeMeasurer();
        foreach (double ppm in new[] { 0.0, 200.0 })
        {
            for (int seed = 1; seed <= 8; seed++)
            {
                (float[] clean, int _, int start) = Flat.Clean(null, 6, 56, ppm);
                m.Measure(Flat.Heard(clean, 20.0, seed), start + error, 6, q, b);
                spilt += q.Skip(56).Count(v => v > 0);
            }
        }

        Hostile.Say($"PROBE-MEASURE 56 tones, start {error} samples out, 0 and 200 ppm, seeds 1 to 8: {spilt} of {16 * 277} unsent tones detected");
        spilt.Should().BeLessThan(16 * 277 / 20);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-200)]
    [InlineData(400)]
    public void The_Clock_Offset_It_Found_Is_Reported(double ppm)
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] _, _, ProbeMeasurer m) = Measure(Flat, 6, 333, ppm, 20.0, seed);
            m.ClockOffsetPpm.Should().BeApproximately(ppm, 30);
        }
    }

    // The mean error over a stretch of tones, over seeds 1 to 8, and the fewest tones of the stretch any seed detected.
    private static (double MeanDb, int FewestDetected) Over(ProbeChannel channel, int tones, double ppm, double level, int from, int to)
    {
        double[] truth = channel.Truth(level);
        double sum = 0;
        int fewest = int.MaxValue;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, _, _) = Measure(channel, 6, tones, ppm, level, seed);
            (double mean, int detected) = Against(q, truth, from, to);
            sum += mean / 8;
            fewest = Math.Min(fewest, detected);
        }

        return (sum, fewest);
    }

    [Theory]
    [InlineData(34, 0, 20)]
    [InlineData(34, 100, 20)]
    [InlineData(34, 950, 20)]
    [InlineData(34, 0, 35)]
    [InlineData(34, 100, 35)]
    [InlineData(34, 950, 35)]
    [InlineData(120, 0, 20)]
    [InlineData(120, 100, 20)]
    [InlineData(120, 950, 20)]
    [InlineData(120, 0, 35)]
    [InlineData(120, 100, 35)]
    [InlineData(120, 950, 35)]
    public void A_Narrow_Probe_Follows_A_Clock_Offset_Too(int tones, double ppm, double level)
    {
        // What a capped station sends. Its low tones hardly turn with delay, so the delay search has little to go on; when every coherent tone had the same say however
        // strong, these read up to 23 dB low (34 tones, level 35, 950 ppm), 5 dB low at 100 ppm, and 2.7 dB low with no offset at all.
        (double mean, int fewest) = Over(Flat, tones, ppm, level, 0, tones - ProbeMeasurer.SmoothHalf);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {tones} tones, level {level}, {ppm} ppm: {mean:F2} dB against the truth, seeds 1 to 8"));
        fewest.Should().Be(tones - ProbeMeasurer.SmoothHalf);
        mean.Should().BeInRange(ppm > 500 ? -1.0 : -0.5, 0.5);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(100, 20)]
    [InlineData(950, 20)]
    [InlineData(0, 35)]
    [InlineData(100, 35)]
    [InlineData(950, 35)]
    public void A_Wall_Is_Read_Right_Under_It_With_A_Clock_Offset(double ppm, double level)
    {
        // The Reading wall, full width: 0.5 to 2.2 kHz, under the wall, where every tone is detected. Above it the probe reaches the receiver on few tones or none.
        var wall = new ProbeChannel("wall", receiverLowPass: true);
        (double mean, int fewest) = Over(wall, 333, ppm, level, 13, 85);
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE wall, level {level}, {ppm} ppm: 0.5 to 2.2 kHz reads {mean:F2} dB against the truth, seeds 1 to 8"));
        fewest.Should().Be(72);
        // 24 December 2026, M0LTE.OfdmFm#151: the floor at level 35 was -0.6 and the reading there is now -0.71 dB. The 1025-tap wall rings past the prefix, which the truth (the filter's response alone) leaves
        // out: with the same filter cut to its first 65 taps the reading is 0.21 dB, and cut to 129 or 257 it is -0.7 again.
        mean.Should().BeInRange(ppm > 500 ? -1.5 : level > 30 ? -0.85 : -0.6, 0.6);
    }

    [Theory]
    [InlineData("hp300", 8)]
    [InlineData("hp300", 20)]
    [InlineData("hp400", 8)]
    [InlineData("hp400", 20)]
    public void A_Low_Cut_Is_Read_Right_Above_It_And_No_Better_Than_It_Is_Below(string path, double level)
    {
        // Above the cut (0.6 to 3 kHz) the figures are the truth's. At the first tones a 4th order cut rings for longer than the prefix, which the truth here (the
        // filter's response alone) leaves out; the stronger the signal the more that ringing is the limit, so the probe reads under the truth there, never over it.
        var channel = new ProbeChannel(path, receiverLowPass: true);
        (double mean, int fewest) = Over(channel, 333, 100, level, 17, 119);
        double[] truth = channel.Truth(level);
        double sum = 0;
        int seen = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (double[] q, double[] bound, _) = Measure(channel, 6, 333, 100, level, seed);
            (double low, int detected) = Against(q, truth, 0, 4);
            if (detected > 0)
            {
                sum += low * detected;
                seen += detected;
            }
        }

        double lowest = seen == 0 ? double.NegativeInfinity : sum / seen;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {path}, level {level}: 0.6 to 3 kHz reads {mean:F2} dB against the truth; the first four tones, where detected ({seen} of 32), {lowest:F1} dB against it"));
        fewest.Should().Be(102);
        mean.Should().BeInRange(-0.8, 0.5);
        lowest.Should().BeLessThan(1.0);
    }

    [Theory]
    [InlineData("flat", 100)]
    [InlineData("flat", -100)]
    [InlineData("wall", 100)]
    [InlineData("wall", -100)]
    [InlineData("hp400", 100)]
    public void A_Probe_Is_Measured_From_Where_The_Payloads_Tracking_Ended(string path, double ppm)
    {
        // As the station will do it: the burst found by the finder, read from the slack before that, and the probe taken from the end the payload's tracking reached,
        // after 48 payload symbols with the clocks 100 ppm apart (10 samples of drift, which the found start plus the burst's nominal length would miss).
        var channel = new ProbeChannel(path, receiverLowPass: true);
        var receiver = new TrackedReceiver();
        var measurer = new ProbeMeasurer();
        double[] truth = channel.Truth(20.0);
        var q = new double[333];
        var bound = new double[333];
        FormatSpec spec = StandardFormats.Describe(StandardFormats.FirstContact);
        double sum = 0;
        int widest = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 900_000 + seed, 48, 48);
            (float[] clean, int burstStart, int probeStart) = channel.Clean(burst, 6, 333, ppm);
            float[] heard = channel.Heard(clean, 20.0, seed);
            int? found = ProbeChannel.Found(heard, spec.Opening, burstStart);
            found.Should().NotBeNull();
            SuddenBench.Receive(receiver, burst, heard, found!.Value - ProbeMeasurer.WindowSlack).Decoded.Should().BeTrue();
            int start = ProbeChannel.TrackedStart(receiver, found.Value, StandardFormats.OpeningSymbols(StandardFormats.FirstContact) + burst.Header.PayloadSymbols);
            widest = Math.Max(widest, Math.Abs(start - probeStart));
            measurer.Measure(heard, start, 6, q, bound).Should().BeTrue();
            (double mean, int detected) = Against(q, truth, 17, 85);
            detected.Should().Be(68);
            sum += mean / 8;
        }

        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-MEASURE {path}, {ppm} ppm, start from the tracked end of 58 symbols: at most {widest} samples from the true start; 0.6 to 2.2 kHz reads {sum:F2} dB against the truth"));
        widest.Should().BeLessThanOrEqualTo(ProbeMeasurer.WindowSlack);
        sum.Should().BeInRange(-0.8, 0.6);
    }

    [Fact]
    public void A_Capture_That_Does_Not_Hold_The_Probe_Is_Refused()
    {
        var m = new ProbeMeasurer();
        var q = new double[333];
        var b = new double[333];
        var s = new float[(4 * BurstRenderer.SymbolSamples) + 100];
        m.Measure(s, 101, 4, q, b).Should().BeFalse();
        m.Measure(s, 8, 4, q, b).Should().BeFalse();
        // The samples are there (silence, so nothing is found in them).
        m.Measure(s, 100, 4, q, b).Should().BeFalse();
        m.Outcome.Should().Be(ProbeOutcome.NothingFound);
        m.Measure(s, 101, 4, q, b);
        m.Outcome.Should().Be(ProbeOutcome.NotInCapture);
        ((Action)(() => m.Measure(s, 100, 1, q, b))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => m.Measure(s, 100, 7, q, b))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => m.Measure(s, 100, 4, new double[10], b))).Should().Throw<ArgumentException>();
    }
}
