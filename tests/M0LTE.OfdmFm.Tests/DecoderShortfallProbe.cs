using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158): how far the payload's decoder is from the bits table, rung by rung, for the table in StandardFormats.Recommend.cs that every margin a station asks for is
/// taken over. For each rung on two sets of tones: the level at which half of 64 seeded bursts decode (white noise, start and header known), to an eighth of a decibel, less the level at which the bits
/// table says the format just holds. The last line is the table, ready to paste. Set SM_DECODER_SHORTFALL=1; SM_DECODER_THREADS sets how many bursts go side by side (4). Run it again whenever the
/// payload's receiver changes.
/// </summary>
public class DecoderShortfallProbe
{
    private const int Bursts = 64;

    [Fact]
    public void Probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_DECODER_SHORTFALL") != "1", "set SM_DECODER_SHORTFALL=1");
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_DECODER_THREADS"), out int t) ? t : 4;
        var table = new double[StandardFormats.Rungs];
        for (int rung = 0; rung < StandardFormats.Rungs; rung++)
        {
            // the slow rungs are used on weak paths, where the narrow tops are; the fast ones on strong ones
            int[] tops = rung <= 12 ? [7, 13] : [0, 7];
            var gaps = new double[tops.Length];
            for (int i = 0; i < tops.Length; i++)
            {
                int format = StandardFormats.Number(0, tops[i], rung);
                double needs = TableSnr(format);
                double measured = Threshold(format, needs, threads);
                gaps[i] = measured - needs;
                FormatSpec spec = StandardFormats.Describe(format);
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"SHORTFALL rung {rung} top {spec.TopHz:F0} | bits {spec.ConstellationBits} code {spec.CodeRate:F2} | table {needs:F2} decodes {measured:F2} dB on a tone | short by {gaps[i]:F2}"));
            }

            table[rung] = gaps.Average();
        }

        Hostile.Say("SHORTFALLTABLE " + string.Join(", ", table.Select(v => v.ToString("F1", CultureInfo.InvariantCulture))));
    }

    // The signal to noise ratio on every payload tone at which the bits table gives the format just what it carries.
    private static double TableSnr(int format)
    {
        double lo = -20;
        double hi = 45;
        double footing = LinkAdaptation.Footing(format);
        var quality = new double[StandardFormats.FullBandCarriers];
        while (hi - lo > 0.01)
        {
            double mid = (lo + hi) / 2;
            Array.Fill(quality, Math.Pow(10, (mid - footing) / 10));
            if (StandardFormats.MarginDb(format, quality) >= 0)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return hi;
    }

    private static double Threshold(int format, double needs, int threads)
    {
        double lo = needs - 2;
        double hi = needs + 12;
        while (hi - lo > 0.125)
        {
            double mid = (lo + hi) / 2;
            int ok = 0;
            Parallel.For(0, Bursts, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => new TrackedReceiver(), (k, _, receiver) =>
            {
                TestBurst burst = SuddenBench.Burst(format, 2, 900_000 + k);
                (float[] capture, int start) = SuddenBench.Capture(burst, mid, 800_000 + k);
                if (SuddenBench.Receive(receiver, burst, capture, start).Decoded)
                {
                    Interlocked.Increment(ref ok);
                }

                return receiver;
            }, _ => { });
            if (2 * ok >= Bursts)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return (lo + hi) / 2;
    }
}
