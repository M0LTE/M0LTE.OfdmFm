using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Measurements, not tests (M0LTE.OfdmFm#113, #158): is the real decoder as far from the bits table with a big constellation and a strong code as with the constellation the rule picks?
/// <see cref="Thresholds"/> finds, for a spread of rate steps on the full band, the level at which half of 32 seeded bursts decode (as <see cref="SuddenBench.Threshold"/> does: white
/// noise, the start and the header known), on a flat path and through the Winchester curve at the transmitter, and sets it beside the level the table says the format needs. Run the process
/// once for each SM_PROBE_CONSTELLATION_UP of 0 (the rule's constellation), 1, 2 and 3 (that many sizes bigger at the same information rate): the switch is read when the format table is
/// built. Set SM_CONSTELLATION_PROBE=1 and SM_CT_OUT to a file. <see cref="ClipCeiling"/> prints the peak limit's own distortion on the payload's tones, format by format, from the
/// renderer's level and limit (SM_CLIP_CEILING=1).
/// </summary>
public class ConstellationThresholdProbe
{
    private const int Tones = StandardFormats.FullBandCarriers;

    /// <summary>The white noise (standard deviation) at which a tone at 1 kHz of a full-band burst at full drive has this signal to noise ratio on a path with no gain there.</summary>
    private static double Sigma(double levelDb) => Math.Sqrt(BurstRenderer.RmsFull * BurstRenderer.RmsFull * 1024 / Tones / Math.Pow(10, levelDb / 10));

    private static double[] Quality(double levelDb, double[] response)
    {
        var q = new double[Tones];
        for (int c = 0; c < Tones; c++)
        {
            q[c] = Math.Pow(10, levelDb / 10) * response[c];
        }

        return q;
    }

    /// <summary>The level at which the table says the format just holds (margin 0), to 0.01 dB.</summary>
    private static double TableLevel(int format, double[] response)
    {
        double lo = -40;
        double hi = 90;
        while (hi - lo > 0.01)
        {
            double mid = (lo + hi) / 2;
            if (MarginCurveProbe.HonestMargin(format, Quality(mid, response)) >= 0)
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

    private static int Decoded(int format, AudioCurve? curve, double levelDb, int count)
    {
        int ok = 0;
        double sigma = Sigma(levelDb);
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Threads }, () => new TrackedReceiver(), (k, _, receiver) =>
        {
            TestBurst a = SuddenBench.Burst(format, 2, 900_000 + k);
            var s = new float[a.Audio.Length + 2400];
            a.Audio.CopyTo(s, 0);
            int start = a.Lead;
            if (curve is not null)
            {
                curve.Build().Process(s);
                start += CurveFilter.Taps / 2;
            }

            var rng = new Random(800_000 + k);
            for (int i = 0; i < s.Length; i++)
            {
                double u = 1.0 - rng.NextDouble();
                double v = rng.NextDouble();
                s[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * v));
            }

            if (SuddenBench.Receive(receiver, a, s, start).Decoded)
            {
                Interlocked.Increment(ref ok);
            }

            return receiver;
        }, _ => { });
        return ok;
    }

    private static readonly int Threads = int.TryParse(Environment.GetEnvironmentVariable("SM_CT_THREADS"), out int t) ? t : 4;

    [Fact]
    public void Thresholds()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CONSTELLATION_PROBE") != "1", "set SM_CONSTELLATION_PROBE=1");
        string? outPath = Environment.GetEnvironmentVariable("SM_CT_OUT");
        Assert.False(string.IsNullOrEmpty(outPath), "set SM_CT_OUT to the results file");
        string up = Environment.GetEnvironmentVariable("SM_PROBE_CONSTELLATION_UP") ?? "0";
        int[] steps = [.. MarginCurveProbe.List("SM_CT_STEPS", "7,10,13,16,18,20,21,22,23,24,25,26,28,30").Select(int.Parse)];
        int[] bands = [.. MarginCurveProbe.List("SM_CT_BANDS", "0").Select(int.Parse)];
        const int Count = 32;
        var done = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(outPath))
        {
            foreach (string line in File.ReadLines(outPath))
            {
                int bar = line.IndexOf('|', StringComparison.Ordinal);
                if (line.StartsWith("CT ", StringComparison.Ordinal) && bar > 0)
                {
                    done.Add(line[..bar]);
                }
            }
        }

        foreach ((string name, AudioCurve? curve) in new (string, AudioCurve?)[] { ("flat", null), ("slope", UnlikeRadioCase.WinchesterCurve) })
        {
            double[] response = MarginCurveProbe.Response(curve);
            foreach (int band in bands)
            {
                foreach (int step in steps)
                {
                    int format = (band * StandardFormats.Rungs) + step;
                    FormatSpec spec = StandardFormats.Describe(format);
                    string key = $"CT up {up} {name} fmt {format} ";
                    if (done.Contains(key) || spec.CodeRate < 0.12)
                    {
                        continue;
                    }

                    double table = TableLevel(format, response);
                    // from well under the table's level to well over it, to a quarter of a decibel
                    double lo = table - 6;
                    double hi = table + 14;
                    if (Decoded(format, curve, hi, Count) < Count / 2)
                    {
                        File.AppendAllText(outPath!, key + string.Create(CultureInfo.InvariantCulture, $"| bits {spec.ConstellationBits} code {spec.CodeRate:F3} info {spec.InfoBitsPerCarrier:F3} drive {spec.DriveDb:F0} rate {spec.KbitPerSecond:F2} | table {table:F2} measured none gap none | at +14 dB under half decode\n"));
                        continue;
                    }

                    while (hi - lo > 0.25)
                    {
                        double mid = (lo + hi) / 2;
                        if (Decoded(format, curve, mid, Count) >= Count / 2)
                        {
                            hi = mid;
                        }
                        else
                        {
                            lo = mid;
                        }
                    }

                    // the slope of the curve: what decodes 1 dB either side of the half point
                    int under = Decoded(format, curve, hi - 1, Count);
                    int over = Decoded(format, curve, hi + 1, Count);
                    int over2 = Decoded(format, curve, hi + 2, Count);
                    File.AppendAllText(outPath!, key + string.Create(CultureInfo.InvariantCulture, $"| bits {spec.ConstellationBits} code {spec.CodeRate:F3} info {spec.InfoBitsPerCarrier:F3} drive {spec.DriveDb:F0} rate {spec.KbitPerSecond:F2} | table {table:F2} measured {hi:F2} gap {hi - table:F2} | decoded of {Count} at -1 dB {under} +1 dB {over} +2 dB {over2}\n"));
                }
            }
        }
    }

    [Fact]
    public void ClipCeiling()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CLIP_CEILING") != "1", "set SM_CLIP_CEILING=1");
        Hostile.Say("CLIP format | top Hz | bits | drive dB | error under the signal on the payload's tones, all tones together, dB | worst tone, dB");
        foreach (int band in new[] { 0, 2, 4, 6 })
        {
            foreach (int step in new[] { 2, 8, 14, 18, 20, 21, 23, 25, 26, 28, 30 })
            {
                int format = (band * StandardFormats.Rungs) + step;
                FormatSpec spec = StandardFormats.Describe(format);
                (float[] audio, int symbols, int known, _) = PeakHandlingLab.Render(format, 32);
                double[] clean = PeakHandlingLab.Driven(audio, 0.0, out _, out _);
                double[] limited = (double[])clean.Clone();
                PeakHandlingLab.Apply(PeakMethod.Plain, limited, format, symbols, known, 0.0, out _);
                (double all, double worst) = PeakHandlingLab.Evm(clean, limited, format, symbols, known);
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"CLIP {format} | {spec.TopHz:F0} | {spec.ConstellationBits} | {spec.DriveDb:F0} | {all:F1} | {worst:F1}"));
            }
        }
    }
}
