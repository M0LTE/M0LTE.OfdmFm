using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A search, not a test (M0LTE.OfdmFm#158, part 2): sweep constants and sets of six cyclic shifts for the probe's table, each scored by the occupied bandwidth of its
/// widest window of one or two symbols' length at any alignment (the cap lab's measure, at 5.85 and 3 kHz of deviation), given a correlation with every opening's training under 0.16 at any alignment and width. Set SM_PROBE_TABLE=1; SM_PROBE_TABLE_TRIES sets how many shift sets are tried for each constant.
/// The chosen constant and shifts are the ones in <see cref="ProbeSymbols"/>.
/// </summary>
public class ProbeTableLab
{
    [Fact]
    public void Search()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_PROBE_TABLE") != "1", "set SM_PROBE_TABLE=1");
        int tries = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_TABLE_TRIES"), out int t) ? t : 40;
        int[] constants = (Environment.GetEnvironmentVariable("SM_PROBE_TABLE_CONSTANTS") ?? "48,52,56,60,62,64,66,68,72,80,96,128").Split(',').Select(int.Parse).ToArray();
        var jobs = new List<(int Constant, int[] Shifts)>();
        var rng = new Random(158);
        foreach (int a in constants)
        {
            for (int i = 0; i < tries; i++)
            {
                jobs.Add((a, Shifts(rng)));
            }
        }

        var lines = new ConcurrentBag<(double Score, string Line)>();
        var spread = new ConcurrentBag<(double High, double Low, double Correlation)>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            short[] table = ProbeKit.Table(job.Constant, job.Shifts);
            double worst = 0;
            string where = "";
            foreach (FormatOpening opening in ProbeKit.Openings)
            {
                foreach (int width in ProbeKit.Widths)
                {
                    double peak = ProbeKit.FinderPeak(table, 6, width, opening);
                    if (peak > worst)
                    {
                        worst = peak;
                        where = $"{opening}/{width}";
                    }
                }
            }

            double largest = 0;
            double crestFull = ProbeKit.Crest(table, 6, 333).CrestDb;
            foreach (int width in ProbeKit.Widths)
            {
                largest = Math.Max(largest, ProbeKit.Crest(table, 6, width).Peak);
            }

            double like = 0;
            foreach (int width in ProbeKit.Widths)
            {
                like = Math.Max(like, ProbeKit.NeighbourLikeness(table, 6, width, 64));
            }

            double whole = 0;
            foreach (int width in ProbeKit.Widths)
            {
                whole = Math.Max(whole, ProbeKit.SymbolLikeness(table, 6, width));
            }

            // Occupied bandwidth over windows of one symbol's length and of two at any alignment (one every 64 samples), full width, at 5.85 and at 3 kHz of peak deviation: the short windows are where a probe is widest.
            double one = ProbeKit.WorstOccupiedKhz(table, 6, 333, 1, 5850, 64);
            double two = ProbeKit.WorstOccupiedKhz(table, 6, 333, 2, 5850, 64);
            double oneLow = ProbeKit.WorstOccupiedKhz(table, 6, 333, 1, 3000, 64);
            double twoLow = ProbeKit.WorstOccupiedKhz(table, 6, 333, 2, 3000, 64);
            double firstTwo = PeakHandlingLab.FmOccupiedKhz(ProbeKit.Body(table, 6, 333), 5850, 0, 2 * BurstRenderer.SymbolSamples);
            double firstTwoLow = PeakHandlingLab.FmOccupiedKhz(ProbeKit.Body(table, 6, 333), 3000, 0, 2 * BurstRenderer.SymbolSamples);
            string line = string.Create(CultureInfo.InvariantCulture, $"TABLE a {job.Constant} shifts {string.Join(",", job.Shifts)} | correlation {worst:F3} at {where} | full crest {crestFull:F2} dB | largest sample {largest:F3} | neighbours alike {like:F2} | symbols alike {whole:F2} | occupied kHz, widest window of one symbol's length, of two, any alignment, at 5.85 kHz: {one:F2}, {two:F2}; at 3 kHz: {oneLow:F2}, {twoLow:F2}; first two symbols: {firstTwo:F2}, {firstTwoLow:F2}");

            // The score: the widest short window at each deviation, added; a table whose correlation is over 0.16, or whose neighbours are alike past 0.7, is put last.
            double score = Math.Max(one, two) + Math.Max(oneLow, twoLow) + (worst > 0.16 || like > 0.7 ? 100 : 0);
            lines.Add((score, line));
            spread.Add((Math.Max(one, two), Math.Max(oneLow, twoLow), worst));
        });

        foreach ((double _, string line) in lines.OrderBy(l => l.Score).Take(12))
        {
            Hostile.Say(line);
        }

        double[] high = spread.Select(x => x.High).Order().ToArray();
        double[] low = spread.Select(x => x.Low).Order().ToArray();
        double[] corr = spread.Select(x => x.Correlation).Order().ToArray();
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"SPREAD over {high.Length} tables: widest window of one or two symbols' length at any alignment at 5.85 kHz, least {high[0]:F2} median {high[high.Length / 2]:F2} most {high[^1]:F2} kHz; at 3 kHz, least {low[0]:F2} median {low[low.Length / 2]:F2} most {low[^1]:F2} kHz; correlation least {corr[0]:F3} median {corr[corr.Length / 2]:F3} most {corr[^1]:F3}"));
        foreach (int a in constants)
        {
            var mine = lines.Where(l => l.Line.StartsWith($"TABLE a {a} ", StringComparison.Ordinal)).OrderBy(l => l.Score).ToArray();
            Hostile.Say($"BEST-OF a {a}: {mine[0].Line}");
        }
    }

    // Six shifts, multiples of 8 samples, no two closer than 128 samples round the symbol.
    private static int[] Shifts(Random rng)
    {
        while (true)
        {
            var d = new int[6];
            for (int i = 0; i < 6; i++)
            {
                d[i] = 8 * rng.Next(0, 256);
            }

            bool ok = true;
            for (int i = 0; i < 6 && ok; i++)
            {
                for (int j = i + 1; j < 6; j++)
                {
                    int gap = Math.Abs(d[i] - d[j]);
                    gap = Math.Min(gap, 2048 - gap);
                    if (gap < 128)
                    {
                        ok = false;
                        break;
                    }
                }
            }

            if (ok)
            {
                return d;
            }
        }
    }
}
