using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>What the probe's table is judged by (M0LTE.OfdmFm#158, part 2), shared by its tests and by the search that chose it.</summary>
internal static class ProbeKit
{
    private const int Fft = 2048;
    private const int Cp = 64;
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>The tones a probe may have: one count for each of the design's sixteen tops (last bins 341 down to 42; the first tone is bin 9).</summary>
    public static readonly int[] Widths = [333, 269, 237, 205, 184, 162, 141, 120, 109, 98, 88, 77, 66, 56, 45, 34];

    public static readonly FormatOpening[] Openings = [FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz];

    /// <summary>A table by the rule: six rows from six starting values.</summary>
    public static short[] Table(ReadOnlySpan<uint> seeds)
    {
        var t = new short[ProbeSymbols.Rows * ProbeSymbols.Carriers];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            ProbeSymbols.Generate(seeds[s], t.AsSpan(s * ProbeSymbols.Carriers, ProbeSymbols.Carriers));
        }

        return t;
    }

    /// <summary>
    /// The sweep that was built and measured first, for comparison: constant amplitude, a quadratic phase across the tones (constant 62/64) and a cyclic shift a symbol.
    /// Row s, tone c: phase in turns = 62 c c / (2 * 333 * 64) - (9 + c) d(s) / 2048, to the nearest 4096th.
    /// </summary>
    public static short[] SweepTable()
    {
        int[] shifts = [184, 1328, 544, 1872, 960, 712];
        var t = new short[ProbeSymbols.Rows * ProbeSymbols.Carriers];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            for (int c = 0; c < ProbeSymbols.Carriers; c++)
            {
                double turns = (62.0 * c * c / (2.0 * 333 * 64)) - ((9.0 + c) * shifts[s] / 2048);
                t[(s * ProbeSymbols.Carriers) + c] = (short)((int)Math.Round((turns - Math.Floor(turns)) * 4096) & 4095);
            }
        }

        return t;
    }

    /// <summary>The table the library holds.</summary>
    public static short[] Frozen()
    {
        var t = new short[ProbeSymbols.Rows * ProbeSymbols.Carriers];
        for (int s = 0; s < ProbeSymbols.Rows; s++)
        {
            ProbeSymbols.Phases(s).CopyTo(t.AsSpan(s * ProbeSymbols.Carriers));
        }

        return t;
    }

    public static double[] Body(short[] table, int symbols, int tones)
    {
        var body = new double[ProbeRenderer.Samples(symbols)];
        ProbeRenderer.Render(table, symbols, tones, body);
        return body;
    }

    /// <summary>The largest sample and the crest factor (peak over root mean square, dB) of each of a probe's symbols, over the symbol's 2048 samples; the worst of the symbols is returned.</summary>
    public static (double Peak, double CrestDb) Crest(short[] table, int symbols, int tones)
    {
        double[] body = Body(table, symbols, tones);
        double peak = 0;
        double crest = 0;
        for (int s = 0; s < symbols; s++)
        {
            double p = 0;
            double e = 0;
            for (int i = 0; i < Fft; i++)
            {
                double v = body[(s * Sym) + Cp + i];
                p = Math.Max(p, Math.Abs(v));
                e += v * v;
            }

            peak = Math.Max(peak, p);
            crest = Math.Max(crest, 20 * Math.Log10(p / Math.Sqrt(e / Fft)));
        }

        return (peak, crest);
    }

    /// <summary>
    /// The largest normalised correlation, at any alignment, between a probe standing alone in silence and an opening's training reference, as <see cref="BurstFinder"/> computes it:
    /// the reference slid from wholly before the probe to wholly after it.
    /// </summary>
    public static double FinderPeak(short[] table, int symbols, int tones, FormatOpening opening)
    {
        double[] reference = BurstFinder.Reference(opening, OpeningLayout.Current);
        double[] body = Body(table, symbols, tones);
        var x = new double[body.Length + (2 * reference.Length)];
        body.CopyTo(x, reference.Length);
        double[] correlation = BurstFinder.Correlate(x, reference);
        double[] energy = BurstFinder.Energy(x, reference.Length, correlation.Length);
        double referenceEnergy = 0;
        foreach (double v in reference)
        {
            referenceEnergy += v * v;
        }

        double worst = 0;
        for (int j = 0; j < correlation.Length; j++)
        {
            // The finder's own floor under the energy is 1e-12; a window holding almost none of the probe is left out here, as rounding alone decides its ratio.
            if (energy[j] < 1e-9)
            {
                continue;
            }

            worst = Math.Max(worst, Math.Abs(correlation[j]) / Math.Sqrt(energy[j] * referenceEnergy));
        }

        return worst;
    }

    /// <summary>
    /// How alike two neighbouring symbols are where one runs into the other: the correlation coefficient between the last <paramref name="length"/> samples of symbol s - 1 and the
    /// last <paramref name="length"/> of symbol s (which is what s's own prefix repeats), and the same for their first samples; the largest size over the probe's neighbours.
    /// A filter's ringing from one symbol into the next can only be seen where the two differ: 1 would hide it altogether. A stretch where both symbols are all but silent
    /// (under a tenth of the power the sweep itself has: a narrow probe's sweep is elsewhere in the symbol) has nothing to ring and is left out.
    /// </summary>
    public static double NeighbourLikeness(short[] table, int symbols, int tones, int length)
    {
        double[] body = Body(table, symbols, tones);
        double mean = 0;
        for (int i = 0; i + length <= body.Length; i += length / 2)
        {
            double e = 0;
            for (int j = 0; j < length; j++)
            {
                e += body[i + j] * body[i + j];
            }

            mean = Math.Max(mean, e / length);
        }

        double worst = 0;
        for (int s = 1; s < symbols; s++)
        {
            foreach (int at in new[] { Cp, Cp + Fft - length })
            {
                double ab = 0;
                double aa = 0;
                double bb = 0;
                for (int i = 0; i < length; i++)
                {
                    double a = body[((s - 1) * Sym) + at + i];
                    double b = body[(s * Sym) + at + i];
                    ab += a * b;
                    aa += a * a;
                    bb += b * b;
                }

                if (Math.Max(aa, bb) > 0.1 * mean * length)
                {
                    worst = Math.Max(worst, Math.Abs(ab) / Math.Sqrt(Math.Max(aa, 1e-300) * Math.Max(bb, 1e-300)));
                }
            }
        }

        return worst;
    }

    /// <summary>
    /// The largest correlation coefficient between any two of a probe's symbols, each over its 2048 samples, at any offset of up to a prefix (64 samples) either way round the symbol.
    /// </summary>
    public static double SymbolLikeness(short[] table, int symbols, int tones)
    {
        double[] body = Body(table, symbols, tones);
        double worst = 0;
        for (int a = 0; a < symbols; a++)
        {
            for (int b = a + 1; b < symbols; b++)
            {
                for (int lag = -Cp; lag <= Cp; lag++)
                {
                    double ab = 0;
                    double aa = 0;
                    double bb = 0;
                    for (int i = 0; i < Fft; i++)
                    {
                        double x = body[(a * Sym) + Cp + i];
                        double y = body[(b * Sym) + Cp + ((i + lag + Fft) % Fft)];
                        ab += x * y;
                        aa += x * x;
                        bb += y * y;
                    }

                    worst = Math.Max(worst, Math.Abs(ab) / Math.Sqrt(aa * bb));
                }
            }
        }

        return worst;
    }

    /// <summary>
    /// The widest 99 percent FM occupied bandwidth, kHz, over windows of <paramref name="windowSymbols"/> symbols' length of a probe, on a transmitter of this
    /// full-scale peak deviation: the cap lab's windowed measure (<see cref="PeakHandlingLab.FmOccupiedKhz(ReadOnlySpan{double}, double, int, int)"/>).
    /// The windows start every <paramref name="step"/> samples: a symbol's length for windows that hold whole symbols only, less for windows at any alignment.
    /// </summary>
    public static double WorstOccupiedKhz(short[] table, int symbols, int tones, int windowSymbols, double deviationHz, int step = Sym, double levelDb = ProbeRenderer.LevelDb)
    {
        double[] body = Body(table, symbols, tones);
        double gain = Math.Pow(10, (levelDb - ProbeRenderer.LevelDb) / 20);
        for (int i = 0; i < body.Length; i++)
        {
            body[i] *= gain;
        }

        double worst = 0;
        for (int at = 0; at + (windowSymbols * Sym) <= body.Length; at += step)
        {
            worst = Math.Max(worst, PeakHandlingLab.FmOccupiedKhz(body, deviationHz, at, windowSymbols * Sym));
        }

        return worst;
    }

    /// <summary>A probe to compare: a table and the level it is sent at (decibels over full drive for the full band).</summary>
    public sealed record Kind(string Name, short[] Table, double LevelDb)
    {
        public double[] Body(int symbols, int tones)
        {
            double[] body = ProbeKit.Body(Table, symbols, tones);
            double gain = Math.Pow(10, (LevelDb - ProbeRenderer.LevelDb) / 20);
            for (int i = 0; i < body.Length; i++)
            {
                body[i] *= gain;
            }

            return body;
        }

        public ProbeMeasurer Measurer(double detectionLimitDb = ProbeMeasurer.DetectionLimitDb) =>
            new(ProbeMeasurer.SmoothHalf, detectionLimitDb, new ProbeTuning(Table: Table, LevelDb: LevelDb));
    }

    /// <summary>The probe as built (random phases at full drive), and the sweep measured before it at 3 dB over full drive.</summary>
    public static readonly Lazy<Kind[]> Kinds = new(() =>
    [
        new Kind("built", Frozen(), ProbeRenderer.LevelDb),
        new Kind("sweep+3", SweepTable(), 3),
    ]);
}
