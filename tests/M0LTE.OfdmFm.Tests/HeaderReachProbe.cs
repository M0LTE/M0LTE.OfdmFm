using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158, "the header must hold too"): how often the real <see cref="HeaderReader"/> reads a header, against the noise, for each opening and each drive a
/// format can have, with the burst's start known. From it comes the figure the recommender holds an opening to (<see cref="StandardFormats.HeaderNeed"/>): what the opening's header symbols
/// carry, by <see cref="StandardFormats.HeaderCarried"/>, at the noise where nine headers in ten are read. Set SM_HEADER_REACH=1; SM_HEADER_TRIALS sets the reads at each point (2000),
/// SM_HEADER_THREADS how many go side by side (4).
/// </summary>
/// <remarks>
/// The signal to noise ratio on a carrier is taken as the recommender takes it: what a carrier of a full-band burst at full drive would have in this noise, times the lift of the opening (its power
/// on fewer carriers, and the drive). The noise is white, or rises with frequency as the simulator's FM noise does; in both its power in each carrier's bin is known exactly. What the peak limit
/// takes from a driven opening is therefore inside the measured figure, as it is on the air.
/// </remarks>
public class HeaderReachProbe
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = 2048;
    private const int Cp = 64;
    private const int Carriers = StandardFormats.FullBandCarriers;
    private const double FmAlpha = 48000.0 / (2 * Math.PI * 300);

    [Fact]
    public void Probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_HEADER_REACH") != "1", "set SM_HEADER_REACH=1");
        int trials = int.TryParse(Environment.GetEnvironmentVariable("SM_HEADER_TRIALS"), out int t) ? t : 2000;
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_HEADER_THREADS"), out int th) ? th : 4;
        double stepDb = 0.25;

        // The power a carrier of a full-band burst at full drive has in its bin: a full-band report at no drive, its header symbol.
        double reference = Median(BinPowers(Render(BurstHeader.Report(1, 2, 0, false), FormatOpening.Full, 0.0), FormatOpening.Full));

        foreach (bool fm in new[] { false, true })
        {
            foreach (FormatOpening opening in new[] { FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz })
            {
                foreach (double drive in new[] { 0.0, 3.0, 6.0 })
                {
                    int used = HeaderReader.OpeningCarriers(opening);
                    double lift = (double)Carriers / used * Math.Pow(10, drive / 10);

                    // how far the opening's carriers really are from the nominal lift (the peak limit, and the two-step levelling of a report)
                    double actual = Median(BinPowers(Render(BurstHeader.Report(1, 2, 0, false), opening, drive), opening));
                    double shortfallDb = 10 * Math.Log10(actual / (reference * lift));

                    var points = new List<(double NoiseDb, double Carried, double Rate, double MeanSnrDb)>();
                    // noiseDb is the noise's rms against the rms that gives a carrier at 1 kHz of a full-band burst at full drive 0 dB; searched downward from plenty of noise
                    for (double noiseDb = 16; noiseDb >= -16; noiseDb -= stepDb)
                    {
                        double[] quality = Quality(reference, fm, noiseDb, out double rms);
                        double carried = StandardFormats.HeaderCarried(quality, opening, lift);
                        if (carried < 0.25 * StandardFormats.HeaderNeed(opening) || carried > 4 * StandardFormats.HeaderNeed(opening))
                        {
                            continue;
                        }

                        int read = 0;
                        double noiseAt = noiseDb;
                        Parallel.For(0, trials, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => (new HeaderReader(), 0), (trial, _, local) =>
                        {
                            var rng = new Random(HashCode.Combine(trial, (int)opening, (int)drive, fm, (int)Math.Round(noiseAt * 100)));
                            BurstHeader header = BurstHeader.Report(1 + rng.Next(63), 1 + rng.Next(63), rng.Next(256), rng.Next(2) == 1);
                            float[] s = Render(header, opening, drive);
                            AddNoise(s, rng, rms, fm);
                            bool ok = local.Item1.TryRead(s, BurstRenderer.DefaultLeadSamples, opening, out BurstHeader got) && got == header;
                            return (local.Item1, local.Item2 + (ok ? 1 : 0));
                        }, local => Interlocked.Add(ref read, local.Item2));

                        double rate = read / (double)trials;
                        double mean = 0;
                        for (int i = 0; i < used; i++)
                        {
                            mean += 10 * Math.Log10(quality[i] * lift);
                        }

                        points.Add((noiseDb, carried, rate, mean / used));
                        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"HEADERPOINT noise {(fm ? "fm" : "white")} opening {opening} drive {drive} | noise {noiseDb:F2} dB | carried {carried:F1} bits | mean carrier {mean / used:F2} dB | read {read}/{trials}"));
                        if (rate >= 0.995 && points.Count(p => p.Rate >= 0.995) >= 3)
                        {
                            break;
                        }
                    }

                    // the 90% point: between the last point under it and the first at or over it, going from more noise to less
                    string at90 = "not bracketed";
                    for (int i = 1; i < points.Count; i++)
                    {
                        if (points[i - 1].Rate < 0.9 && points[i].Rate >= 0.9)
                        {
                            double f = (0.9 - points[i - 1].Rate) / (points[i].Rate - points[i - 1].Rate);
                            double noise = points[i - 1].NoiseDb + (f * (points[i].NoiseDb - points[i - 1].NoiseDb));
                            double carried = StandardFormats.HeaderCarried(Quality(reference, fm, noise, out _), opening, lift);

                            // 55 bits through the same code: 10 log10(55/51) = 0.33 dB less noise for the same read rate, by rate
                            double carried55 = StandardFormats.HeaderCarried(Quality(reference, fm, noise - (10 * Math.Log10(55.0 / 51.0)), out _), opening, lift);
                            double mean = points[i - 1].MeanSnrDb + (f * (points[i].MeanSnrDb - points[i - 1].MeanSnrDb));
                            at90 = string.Create(CultureInfo.InvariantCulture, $"noise {noise:F2} dB | carried {carried:F1} bits | at 55 bits by rate {carried55:F1} bits | mean carrier {mean:F2} dB");
                            break;
                        }
                    }

                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"HEADERREACH noise {(fm ? "fm" : "white")} opening {opening} drive {drive} | carriers {used} | header symbols {HeaderReader.HeaderSymbolCount(opening)} | opening against nominal {shortfallDb:F2} dB | 90% at {at90}"));
                }
            }
        }
    }

    // The quality of each carrier, as a power ratio, that a full-band burst at full drive would show in this noise, and the noise's rms.
    private static double[] Quality(double reference, bool fm, double noiseDb, out double rms)
    {
        // rms0 puts a carrier at 1 kHz at 0 dB
        double at1k = BinNoise(fm, 1.0, 1000.0 / (48000.0 / Fft));
        double rms0 = Math.Sqrt(reference / at1k);
        rms = rms0 * Math.Pow(10, noiseDb / 20);
        var q = new double[Carriers];
        for (int i = 0; i < Carriers; i++)
        {
            q[i] = reference / BinNoise(fm, rms, BurstRenderer.FirstBin + i);
        }

        return q;
    }

    // The expected power of the noise in one bin of the unnormalised 2048-point transform. White: N rms^2. The simulator's FM noise is y[n] = (1 + a) x[n] - a x[n-1], scaled to the rms asked for.
    private static double BinNoise(bool fm, double rms, double bin)
    {
        if (!fm)
        {
            return Fft * rms * rms;
        }

        double w = 2 * Math.PI * bin / Fft;
        double shape = ((1 + FmAlpha) * (1 + FmAlpha)) + (FmAlpha * FmAlpha) - (2 * FmAlpha * (1 + FmAlpha) * Math.Cos(w));
        double scale = rms / Math.Sqrt(((1 + FmAlpha) * (1 + FmAlpha)) + (FmAlpha * FmAlpha));
        return Fft * scale * scale * shape;
    }

    private static void AddNoise(float[] s, Random rng, double rms, bool fm)
    {
        double scale = fm ? rms / Math.Sqrt(((1 + FmAlpha) * (1 + FmAlpha)) + (FmAlpha * FmAlpha)) : rms;
        double previous = Gauss(rng);
        for (int i = 0; i < s.Length; i++)
        {
            double x = Gauss(rng);
            double y = fm ? ((1 + FmAlpha) * x) - (FmAlpha * previous) : x;
            previous = x;
            s[i] += (float)(y * scale);
        }
    }

    private static double Gauss(Random rng)
    {
        double u1 = 1 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    [ThreadStatic]
    private static BurstRenderer? _renderer;

    private static float[] Render(BurstHeader header, FormatOpening opening, double drive)
    {
        BurstRenderer renderer = _renderer ??= new BurstRenderer();
        var s = new float[renderer.ReportSamples(opening) + 256];
        renderer.RenderReport(header, opening, drive, s);
        return s;
    }

    // The power in each of the opening's bins of the first header symbol.
    private static double[] BinPowers(float[] s, FormatOpening opening)
    {
        int at = BurstRenderer.DefaultLeadSamples + (HeaderReader.TrainingSymbolCount(opening) * Sym) + Cp;
        var re = new double[Fft];
        var im = new double[Fft];
        for (int i = 0; i < Fft; i++)
        {
            re[i] = s[at + i];
        }

        RealFft.Forward(re, im);
        int used = HeaderReader.OpeningCarriers(opening);
        var p = new double[used];
        for (int i = 0; i < used; i++)
        {
            int bin = BurstRenderer.FirstBin + i;
            p[i] = (re[bin] * re[bin]) + (im[bin] * im[bin]);
        }

        return p;
    }

    private static double Median(double[] v)
    {
        double[] s = [.. v];
        Array.Sort(s);
        return s[s.Length / 2];
    }
}
