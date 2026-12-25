using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: what the quality read from an opening alone is worth against the path, for the tables in <see cref="OpeningReading"/>. For each opening at each drive, white noise at the
/// levels where formats at that drive fail: how much the reading, median over the opening's tones, is over the signal to noise ratio the tones really have, 64 bursts a point; and with next to no noise, the
/// most it can read. Set SM_OPENING_READ=1. Run it again whenever the openings or their measurer change.
/// </summary>
public class OpeningReadLab
{
    [Fact]
    public void Read()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_OPENING_READ") != "1", "set SM_OPENING_READ=1 to read the openings");
        foreach (int top in new[] { 0, 7, 13 })
        {
            foreach ((int rung, double[] levels) in new (int, double[])[] { (31, [16, 20, 24, 28]), (23, [8, 11, 14, 17]), (12, [-4, -1, 2, 5]) })
            {
                int format = StandardFormats.Number(0, top, rung);
                FormatSpec spec = StandardFormats.Describe(format);
                var over = new List<double>();
                foreach (double level in levels)
                {
                    over.Add(Reading(format, level) - level);
                }

                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"OPENING {spec.Opening} drive {spec.DriveDb:F0} | over the path at {string.Join(", ", levels)} dB: {string.Join(", ", over.Select(o => o.ToString("F2", CultureInfo.InvariantCulture)))} | mean {over.Average():F2} | most {Reading(format, 90):F1}"));
            }
        }
    }

    // The reading, dB, median over the opening's tones and mean over 64 bursts, with each of the opening's tones at this signal to noise ratio.
    private static double Reading(int format, double openingSnrDb)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double payloadSnrDb = openingSnrDb - (LinkAdaptation.Footing(format, opening: true) - LinkAdaptation.Footing(format));
        int tones = HeaderReader.OpeningCarriers(spec.Opening);
        double sum = 0;
        const int Bursts = 64;
        for (int n = 0; n < Bursts; n++)
        {
            TestBurst burst = SuddenBench.Burst(format, 1 + (n % 60), 700_000 + n);
            (float[] capture, int start) = SuddenBench.Capture(burst, payloadSnrDb, 710_000 + n);
            var bits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, bits);
            var quality = new double[StandardFormats.FullBandCarriers];
            new OpeningMeasurer().MeasureOpening(capture, start, burst.Header, bits, quality);
            double[] db = [.. quality.Take(tones).Select(v => 10 * Math.Log10(Math.Max(v, 1e-12))).Order()];
            sum += db[tones / 2];
        }

        return sum / Bursts;
    }
}
