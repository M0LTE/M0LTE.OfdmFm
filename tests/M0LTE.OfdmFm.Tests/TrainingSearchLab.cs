using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The search that chose the training symbols (#165): rows by the generator rule of <see cref="TrainingSymbols.Generate"/>, chosen in order.
/// A row is judged on every opening that sends it, on the widest window of one symbol and of 50 ms at any alignment inside the training, against
/// the occupied-bandwidth figure the cap holds that opening to, at drives 0, 2, 3 and 6 and at 2.5, 5 and 5.85 kHz of peak deviation; a row
/// whose crest is over the middle one of all drawn is passed over, and so is one whose own correlation sidelobes are.
/// </summary>
public class TrainingSearchLab
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;
    private const int Draws = 3000;

    /// <summary>The grid of window starts: a sixteenth of a symbol, counted from the burst's first sample.</summary>
    internal const int Step = Sym / 16;

    private static readonly FormatOpening[] Openings = [FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz];
    private static readonly int[] OpeningTop = [0, 7, 13];
    private static readonly double[] Drives = [0, 2, 3, 6];
    private static readonly double[] Deviations = [2.5, 5, 5.85];

    private static byte[] Row(uint seed)
    {
        var row = new byte[TrainingSymbols.Carriers];
        TrainingSymbols.Generate(seed, row);
        return row;
    }

    /// <summary>The training rows on an opening's tones, each symbol behind its prefix.</summary>
    internal static double[] Wave(IReadOnlyList<byte[]> rows, int tones)
    {
        var wave = new double[rows.Count * Sym];
        var re = new double[Fft];
        var im = new double[Fft];
        for (int s = 0; s < rows.Count; s++)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int c = 0; c < tones; c++)
            {
                int k = BurstRenderer.FirstBin + c;
                TrainingSymbols.Point(rows[s][c], out double pr, out double pi);
                re[k] = pr;
                im[k] = pi;
                re[Fft - k] = pr;
                im[Fft - k] = -pi;
            }

            RealFft.Inverse(re, im);
            re.AsSpan(Fft - Cp, Cp).CopyTo(wave.AsSpan(s * Sym, Cp));
            re.CopyTo(wave.AsSpan((s * Sym) + Cp, Fft));
        }

        return wave;
    }

    // A wave of equal symbols at a drive's level, held to the peak limit, as a burst is.
    private static double[] AtDrive(double[] wave, double driveDb)
    {
        double scale = BurstGrid.Level(wave, driveDb);
        return Array.ConvertAll(wave, v => Math.Clamp(v * scale, -BurstRenderer.PeakLimit, BurstRenderer.PeakLimit));
    }

    private static double Crest(double[] wave, int row)
    {
        (_, _, double papr) = PeakHandlingLab.Levels(wave.AsSpan((row * Sym) + Cp, Fft));
        return papr;
    }

    // The largest correlation of the reference with itself away from the peak, the capture silent around it.
    private static double Sidelobe(double[] reference, int tones)
    {
        var x = new double[3 * reference.Length];
        reference.CopyTo(x, reference.Length);
        double[] c = BurstFinder.Correlate(x, reference);
        double peak = c[reference.Length];
        int skip = 2 * Fft / tones;
        double worst = 0;
        for (int j = 0; j < c.Length; j++)
        {
            if (Math.Abs(j - reference.Length) > skip)
            {
                worst = Math.Max(worst, Math.Abs(c[j]) / peak);
            }
        }

        return worst;
    }

    // Training symbols each opening sends: full band, up to 3 kHz, up to 1.5 kHz. SM_TRAINING_COUNTS says otherwise. A row's choice depends only on the
    // rows before it and on which openings send it, so a shorter count keeps the rows before it as they are.
    private static readonly int[] Counts = (Environment.GetEnvironmentVariable("SM_TRAINING_COUNTS") ?? "1,3,5").Split(',').Select(int.Parse).ToArray();

    private static int[] OpeningsOfRow(int row) => Enumerable.Range(0, Counts.Length).Where(o => Counts[o] > row).ToArray();

    // How far the widest window that takes in this row, and nothing after it but for the first row, reads over the opening's figure.
    private static double Width(CapTableLabTests.LabRows table, List<byte[]> chosen, byte[] candidate, double[][] followers)
    {
        int row = chosen.Count;
        double worst = double.MinValue;
        foreach (int o in OpeningsOfRow(row))
        {
            int tones = HeaderReader.OpeningCarriers(Openings[o]);
            double[] wave = Wave([.. chosen, candidate], tones);
            foreach (double drive in Drives)
            {
                double[] at = AtDrive(wave, drive);
                foreach (double deviation in Deviations)
                {
                    double figure = table.At(OpeningTop[o], drive, deviation);
                    foreach (int length in new[] { Sym, 2400 })
                    {
                        if (row == 0 && length > Sym)
                        {
                            // The first window runs past the first symbol: the mean over three symbols that may follow it.
                            double mean = followers.Average(f =>
                            {
                                double[] two = AtDrive([.. wave, .. Wave([Array.ConvertAll(f, v => (byte)v)], tones)], drive);
                                return PeakHandlingLab.FmOccupiedKhz(two, deviation * 1000, 0, length);
                            });
                            worst = Math.Max(worst, mean - figure);
                            continue;
                        }

                        // Every window on the grid that takes in any of this row and nothing after it; those of earlier rows alone were judged with them.
                        for (int start = 0; start + length <= at.Length; start += Step)
                        {
                            if (start + length > row * Sym)
                            {
                                worst = Math.Max(worst, PeakHandlingLab.FmOccupiedKhz(at, deviation * 1000, start, length) - figure);
                            }
                        }
                    }
                }
            }
        }

        return worst;
    }

    [Fact]
    public void Choose_the_training_symbols()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_TRAINING_LAB") != "1", "set SM_TRAINING_LAB=1 to search for training symbols");
        var lab = new CapLabWave();
        var table = new CapTableLabTests.LabRows(lab);
        double[][] followers = Enumerable.Range(1, 3).Select(i => Array.ConvertAll(Row((uint)(900000 + i)), v => (double)v)).ToArray();
        var chosen = new List<byte[]>();
        var seeds = new List<uint>();
        for (int row = 0; row < Counts.Max(); row++)
        {
            int[] openings = OpeningsOfRow(row);
            var score = new double[Draws];
            var crest = new double[Draws][];
            var side = new double[Draws][];
            Parallel.For(0, Draws, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
            {
                byte[] candidate = Row((uint)(((row + 1) * 100000) + i));
                score[i] = Width(table, chosen, candidate, followers);
                crest[i] = openings.Select(o => Crest(Wave([candidate], HeaderReader.OpeningCarriers(Openings[o])), 0)).ToArray();
                side[i] = openings.Select(o => Sidelobe(Wave([.. chosen, candidate], HeaderReader.OpeningCarriers(Openings[o])), HeaderReader.OpeningCarriers(Openings[o]))).ToArray();
            });
            double[] crestMiddle = Enumerable.Range(0, openings.Length).Select(k => crest.Select(c => c[k]).Order().ElementAt(Draws / 2)).ToArray();
            double[] sideMiddle = Enumerable.Range(0, openings.Length).Select(k => side.Select(c => c[k]).Order().ElementAt(Draws / 2)).ToArray();
            int best = Enumerable.Range(0, Draws)
                .Where(i => Enumerable.Range(0, openings.Length).All(k => crest[i][k] <= crestMiddle[k] && side[i][k] <= sideMiddle[k]))
                .OrderBy(i => score[i]).First();
            uint seed = (uint)(((row + 1) * 100000) + best);
            double[] sorted = score.Order().ToArray();
            Hostile.Say(string.Create(CultureInfo.InvariantCulture,
                $"TRAINING row {row} seed {seed} over {score[best]:F3} | draws: least {sorted[0]:F3} hundredth {sorted[Draws / 100]:F3} tenth {sorted[Draws / 10]:F3} middle {sorted[Draws / 2]:F3} most {sorted[^1]:F3} | crest {string.Join("/", crest[best].Select(c => c.ToString("F1", CultureInfo.InvariantCulture)))} middle {string.Join("/", crestMiddle.Select(c => c.ToString("F1", CultureInfo.InvariantCulture)))} | sidelobe {string.Join("/", side[best].Select(c => c.ToString("F3", CultureInfo.InvariantCulture)))} middle {string.Join("/", sideMiddle.Select(c => c.ToString("F3", CultureInfo.InvariantCulture)))}"));
            chosen.Add(Row(seed));
            seeds.Add(seed);
        }

        Hostile.Say($"TRAINING seeds {string.Join(", ", seeds)}");
        string dir = Environment.GetEnvironmentVariable("SM_TRAINING_DIR") ?? ".";
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "link-training-new.txt"), chosen.Select(r => string.Concat(r.Select(q => (char)('0' + q)))));
    }
}
