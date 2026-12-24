using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The prototype's training table (<c>SM_TRAINING_OLD</c>) beside the chosen one (the library's), by everything the choice could move: the
/// width of the opening over the cap's figure at every alignment, crest and clipped samples, and the finder's correlation with itself, with
/// the other openings, with payload and with the probe (<c>SM_PROBE_FILE</c>, the probe's table file).
/// </summary>
public class TrainingPropertiesLab
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;

    private static readonly FormatOpening[] Openings = [FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz];

    private static byte[][] Read(string path) => File.ReadLines(path)
        .Where(l => l.Length > 0 && l[0] != '#')
        .Select(l => l.Trim().Select(ch => (byte)(ch - '0')).ToArray())
        .ToArray();

    private static byte[][] Library() => Enumerable.Range(0, TrainingSymbols.Rows).Select(r => TrainingSymbols.Quadrants(r).ToArray()).ToArray();

    // Puts a table's rows in an opening's training, at the size the renderer gave the library's.
    private static Action<double[], double[]> With(byte[][] table, int training) => (re, im) =>
    {
        for (int s = 0; s < training; s++)
        {
            for (int c = 0; c < CapLabWave.Carriers; c++)
            {
                int at = (s * CapLabWave.Carriers) + c;
                double size = Math.Sqrt((re[at] * re[at]) + (im[at] * im[at]));
                if (size > 0)
                {
                    TrainingSymbols.Point(table[s][c], out double pr, out double pi);
                    re[at] = size * pr;
                    im[at] = size * pi;
                }
            }
        }
    };

    private static double[] Burst(CapLabWave lab, byte[][] table, int lastBin, double drive, int variant)
    {
        int training = HeaderReader.TrainingSymbolCount(CapLabWave.OpeningOf(lastBin));
        return lab.Burst(CapLabWave.FirstBin, lastBin, 31, drive, 8, 1 + variant, variant, CapTableLabTests.HeaderFormat(lastBin, (31 - (variant * 7)) & 31), grid: With(table, training));
    }

    private static double[] Reference(byte[][] table, FormatOpening opening) =>
        TrainingSearchLab.Wave(table.Take(HeaderReader.TrainingSymbolCount(opening)).ToArray(), HeaderReader.OpeningCarriers(opening));

    // The largest normalised correlation, as the finder computes it, of a reference against audio with silence either side; alignments within "skip" of "own" are left out.
    private static double Peak(double[] audio, double[] reference, int own = int.MinValue, int skip = 0)
    {
        var x = new double[audio.Length + (2 * reference.Length)];
        audio.CopyTo(x, reference.Length);
        double[] correlation = BurstFinder.Correlate(x, reference);
        double[] energy = BurstFinder.Energy(x, reference.Length, correlation.Length);
        double referenceEnergy = reference.Sum(v => v * v);
        double worst = 0;
        for (int j = 0; j < correlation.Length; j++)
        {
            if (energy[j] >= 1e-9 && (own == int.MinValue || Math.Abs(j - reference.Length - own) > skip))
            {
                worst = Math.Max(worst, Math.Abs(correlation[j]) / Math.Sqrt(energy[j] * referenceEnergy));
            }
        }

        return worst;
    }

    // The audio with everything outside the first "tones" tones removed.
    private static double[] InBand(double[] audio, int tones)
    {
        int n = 1;
        while (n < audio.Length + Fft)
        {
            n <<= 1;
        }

        var re = new double[n];
        var im = new double[n];
        audio.CopyTo(re, 0);
        RealFft.Forward(re, im);
        double low = (BurstRenderer.FirstBin - 0.5) / Fft * n;
        double high = (BurstRenderer.FirstBin + tones - 0.5) / Fft * n;
        for (int k = 0; k < n; k++)
        {
            int folded = Math.Min(k, n - k);
            if (folded < low || folded > high)
            {
                re[k] = 0;
                im[k] = 0;
            }
        }

        RealFft.Inverse(re, im);
        return re[..audio.Length];
    }

    private static double[] Probe(string path, int tones)
    {
        string[] rows = File.ReadLines(path).Where(l => l.Length > 0 && l[0] != '#').ToArray();
        var body = new double[rows.Length * Sym];
        var re = new double[Fft];
        var im = new double[Fft];
        double size = BurstRenderer.RmsFull * Fft / Math.Sqrt(2.0 * CapLabWave.Carriers);
        for (int s = 0; s < rows.Length; s++)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int c = 0; c < tones; c++)
            {
                double th = 2 * Math.PI * Convert.ToInt32(rows[s].Substring(3 * c, 3), 16) / 4096;
                int k = BurstRenderer.FirstBin + c;
                re[k] = size * Math.Cos(th);
                im[k] = size * Math.Sin(th);
                re[Fft - k] = re[k];
                im[Fft - k] = -im[k];
            }

            RealFft.Inverse(re, im);
            re.AsSpan(Fft - Cp, Cp).CopyTo(body.AsSpan(s * Sym, Cp));
            re.CopyTo(body.AsSpan((s * Sym) + Cp, Fft));
        }

        return body;
    }

    [Fact]
    public void Compare_the_tables()
    {
        string? old = Environment.GetEnvironmentVariable("SM_TRAINING_OLD");
        Assert.SkipWhen(old is null, "set SM_TRAINING_OLD to the earlier table's file to compare");
        string probe = Environment.GetEnvironmentVariable("SM_PROBE_FILE")!;
        string dir = Environment.GetEnvironmentVariable("OUT") ?? ".";
        Directory.CreateDirectory(dir);
        (string Name, byte[][] Table)[] tables = [("prototype", Read(old!)), ("chosen", Library())];
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new CapTableLabTests.LabRows(lab.Value!);
        double[] drives = [0, 2, 3, 6, 9];
        double[] deviations = [2.5, 5, 5.85, 6.5];

        // Every top: the widest window over the training alone and over the whole opening, against the cap's figure, over four headers.
        var widths = new System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int), string>();
        Parallel.For(0, 2 * 16 * drives.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            int d = i % drives.Length;
            int top = i / drives.Length % 16;
            int t = i / drives.Length / 16;
            int lastBin = CapLabWave.TopLastBins[top];
            FormatOpening opening = CapLabWave.OpeningOf(lastBin);
            int training = HeaderReader.TrainingSymbolCount(opening) * Sym;
            int whole = CapLabWave.OpeningSymbols(opening) * Sym;
            var bodies = Enumerable.Range(0, 4).Select(v => Burst(lab.Value!, tables[t].Table, lastBin, drives[d], v)).ToArray();
            for (int k = 0; k < deviations.Length; k++)
            {
                double figure = rows.Cap(top, drives[d], deviations[k]);
                double first = PeakHandlingLab.FmOccupiedKhz(bodies[0], deviations[k] * 1000, 0, 2400) - figure;
                double within = double.MinValue;
                double opening50 = double.MinValue;
                foreach (double[] body in bodies)
                {
                    foreach (int length in new[] { Sym, 2400 })
                    {
                        for (int s = 0; s < whole; s += TrainingSearchLab.Step)
                        {
                            double over = PeakHandlingLab.FmOccupiedKhz(body, deviations[k] * 1000, s, length) - figure;
                            opening50 = Math.Max(opening50, over);
                            if (s + length <= training)
                            {
                                within = Math.Max(within, over);
                            }
                        }
                    }
                }

                widths[(t, top, d, k)] = string.Create(CultureInfo.InvariantCulture,
                    $"{tables[t].Name},{CapLabWave.TopHz[top]},{drives[d]},{deviations[k]},{first:F3},{(within == double.MinValue ? double.NaN : within):F3},{opening50:F3}");
            }
        });
        File.WriteAllLines(Path.Combine(dir, "training-widths.csv"), widths.OrderBy(w => w.Key).Select(w => w.Value).Prepend("table,topHz,driveDb,deviationKhz,first50Over,trainingOnlyOver,openingOver"));

        // Crest of each opening's training symbols, and the share of their samples the peak limit takes at each drive.
        var peaks = new List<string> { "table,opening,row,crestDb,clippedShareAt0,at3,at6,at9" };
        foreach ((string name, byte[][] table) in tables)
        {
            foreach (FormatOpening opening in Openings)
            {
                double[] wave = Reference(table, opening);
                double scale = 1 / Math.Sqrt(wave.Sum(v => v * v) / wave.Length);
                for (int s = 0; s < HeaderReader.TrainingSymbolCount(opening); s++)
                {
                    double[] symbol = wave.AsSpan((s * Sym) + Cp, Fft).ToArray();
                    (_, _, double crest) = PeakHandlingLab.Levels(symbol);
                    string shares = string.Join(",", new[] { 0.0, 3, 6, 9 }.Select(drive =>
                        (symbol.Count(v => Math.Abs(v * scale * BurstRenderer.RmsFull * Math.Pow(10, drive / 20)) > BurstRenderer.PeakLimit) / (double)Fft).ToString("F5", CultureInfo.InvariantCulture)));
                    peaks.Add(string.Create(CultureInfo.InvariantCulture, $"{name},{opening},{s},{crest:F2},{shares}"));
                }
            }
        }

        File.WriteAllLines(Path.Combine(dir, "training-peaks.csv"), peaks);

        // Correlation: with itself away from the peak, with the other openings' bursts, with payload, and with the probe at every width.
        var correlations = new List<string> { "table,opening,against,peak" };
        foreach ((string name, byte[][] table) in tables)
        {
            foreach (FormatOpening opening in Openings)
            {
                double[] reference = Reference(table, opening);
                int tones = HeaderReader.OpeningCarriers(opening);
                void Line(string against, double peak) => correlations.Add(string.Create(CultureInfo.InvariantCulture, $"{name},{opening},{against},{peak:F4}"));
                Line("itself", Peak(reference, reference, 0, 2 * Fft / tones));
                foreach (FormatOpening other in Openings.Where(o => o != opening))
                {
                    int lastBin = other == FormatOpening.Full ? 341 : other == FormatOpening.UpTo3000Hz ? 128 : 64;
                    Line($"burst-{other}", Peak(Burst(lab.Value!, table, lastBin, 0, 0), reference));
                }

                double payload = 0;
                var gate = new object();
                Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
                {
                    int lastBin = CapLabWave.TopLastBins[i % 16];
                    double[] body = lab.Value!.Burst(9, lastBin, 31 - (i % 4 * 8), 0, 8, 100 + i, i % 16, CapTableLabTests.HeaderFormat(lastBin, 31), grid: With(table, HeaderReader.TrainingSymbolCount(CapLabWave.OpeningOf(lastBin))));
                    double peak = Peak(body[(CapLabWave.OpeningSymbols(CapLabWave.OpeningOf(lastBin)) * Sym)..], reference);
                    lock (gate)
                    {
                        payload = Math.Max(payload, peak);
                    }
                });
                Line("payload", payload);
                // The same with the other signal first cut to the opening's own band, as a band-limited finder hears it.
                double[] Cut(double[] audio) => InBand(audio, tones);
                foreach (FormatOpening other in Openings.Where(o => o != opening))
                {
                    int lastBin = other == FormatOpening.Full ? 341 : other == FormatOpening.UpTo3000Hz ? 128 : 64;
                    Line($"inband-burst-{other}", Peak(Cut(Burst(lab.Value!, table, lastBin, 0, 0)), reference));
                }

                double inBandPayload = 0;
                Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
                {
                    int lastBin = CapLabWave.TopLastBins[i % 16];
                    double[] body = lab.Value!.Burst(9, lastBin, 31 - (i % 4 * 8), 0, 8, 100 + i, i % 16, CapTableLabTests.HeaderFormat(lastBin, 31), grid: With(table, HeaderReader.TrainingSymbolCount(CapLabWave.OpeningOf(lastBin))));
                    double peak = Peak(Cut(body[(CapLabWave.OpeningSymbols(CapLabWave.OpeningOf(lastBin)) * Sym)..]), reference);
                    lock (gate)
                    {
                        inBandPayload = Math.Max(inBandPayload, peak);
                    }
                });
                Line("inband-payload", inBandPayload);
                Line("inband-probe", new[] { 333, 269, 237, 205, 184, 162, 141, 120, 109, 98, 88, 77, 66, 56, 45, 34 }.Max(width => Peak(Cut(Probe(probe, width)), reference)));
                Line("probe", new[] { 333, 269, 237, 205, 184, 162, 141, 120, 109, 98, 88, 77, 66, 56, 45, 34 }.Max(width => Peak(Probe(probe, width), reference)));
            }
        }

        File.WriteAllLines(Path.Combine(dir, "training-correlation.csv"), correlations);
        Hostile.Say("TRAINING compared");
    }
}
