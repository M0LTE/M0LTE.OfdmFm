using System.Globalization;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The probe's figures against a decoded payload's on the tones they share (M0LTE.OfdmFm#158, part 2), where noise is the limit: the mean within 0.6 dB and single bursts
/// within 1.5 dB on 95 percent. The failure classification compares the two, so they must be on one footing at every opening and drive.
/// </summary>
public class ProbeAgreementTests
{
    [Fact]
    public void A_Probe_Agrees_With_The_Payload_Before_It_At_Every_Opening_And_Drive()
    {
        // As the station will do it: the burst found by the finder, read from the slack before that, the probe taken from the end the payload's tracking reached.
        // A flat path, so that nothing rings; formats of each opening and drive at levels where they decode. Where a filter's ringing is the limit no figure is asked,
        // because the two are sent at different powers and ringing goes with the signal.
        (int Format, double Level)[] cases = [.. new (int, double)[] { (192, 8), (192, 20), (202, 8), (215, 20), (138, 8), (138, 20), (151, 20), (159, 35), (10, 20), (20, 20), (23, 35), (31, 50) }.Select(c => (FirstList.Old(c.Item1), c.Item2))]; // named by the first list's numbers, which also seed the noise
        var channel = new ProbeChannel("flat", receiverLowPass: true);
        var receiver = new TrackedReceiver();
        var measurer = new ProbeMeasurer();
        var q = new double[333];
        var bound = new double[333];
        var all = new List<double>();
        foreach ((int format, double level) in cases)
        {
            FormatSpec spec = StandardFormats.Describe(format);
            int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
            double[] truth = channel.Truth(level);
            var diffs = new List<double>();
            for (int seed = 1; seed <= 8; seed++)
            {
                TestBurst burst = SuddenBench.Burst(format, 2, 900_000 + seed, 8, 16);
                (float[] clean, int burstStart, int _) = channel.Clean(burst, 6, 333, 100);
                float[] heard = channel.Heard(clean, level, (1000 * FirstList.ToOld(format)) + seed);
                int at = ProbeChannel.Found(heard, spec.Opening, burstStart) ?? burstStart;
                if (!SuddenBench.Receive(receiver, burst, heard, at - ProbeMeasurer.WindowSlack).Decoded)
                {
                    continue;
                }

                measurer.Measure(heard, ProbeChannel.TrackedStart(receiver, at, known + burst.Header.PayloadSymbols), 6, q, bound).Should().BeTrue();
                (double diff, double _, double _, int shared) = ProbeBench.Compare(q, receiver.Quality.ToArray(), LinkAdaptation.Footing(format), truth, spec.Carriers);
                shared.Should().BeGreaterThan(spec.Carriers / 2);
                diffs.Add(diff);
            }

            diffs.Count.Should().BeGreaterThanOrEqualTo(6, $"format {format} at level {level} should decode");
            double mean = diffs.Average();
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-AGREE format {format} ({spec.TopHz / 1000:0.#} kHz, step {spec.Rung}, drive {spec.DriveDb:0} dB, {spec.Opening}) level {level}: probe less payload, mean {mean:F2} dB, {diffs.Min():F2} to {diffs.Max():F2} over {diffs.Count} bursts"));
            mean.Should().BeInRange(-0.8, 0.6);
            all.AddRange(diffs);
        }

        double overall = all.Average();
        double within = 100.0 * all.Count(d => Math.Abs(d) <= 1.5) / all.Count;
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PROBE-AGREE all {all.Count} bursts: mean {overall:F2} dB, within 1.5 dB {within:F1}%"));
        Math.Abs(overall).Should().BeLessThan(0.6);
        within.Should().BeGreaterThanOrEqualTo(95);
    }
}
