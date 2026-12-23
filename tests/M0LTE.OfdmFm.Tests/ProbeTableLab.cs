using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A search, not a test (M0LTE.OfdmFm#158, part 2): the rows of the probe's table. First, every starting value from 1 to SM_PROBE_TABLE_SEEDS (200,000) is scored by its
/// row's worst crest factor over the sixteen widths a sender may probe, and the best sixteen kept. Then sets of six of those, in some order, are scored by the occupied
/// bandwidth of their widest window of one symbol's length at any alignment (the cap lab's measure, at 5.85 and 3 kHz of deviation, at 333, 120, 56 and 34 tones alike),
/// given a correlation with every opening's training under 0.17 at any alignment and width. Set SM_PROBE_TABLE=1. The chosen values are in <see cref="ProbeSymbols"/>.
/// </summary>
public class ProbeTableLab
{
    private static readonly int[] Judged = [333, 120, 56, 34];

    [Fact]
    public void Search()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_PROBE_TABLE") != "1", "set SM_PROBE_TABLE=1");
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_TABLE_SEEDS"), out int n) ? n : 200_000;
        int sets = int.TryParse(Environment.GetEnvironmentVariable("SM_PROBE_TABLE_SETS"), out int m) ? m : 300;
        var rows = new ConcurrentBag<(double Crest, uint Seed)>();
        double bar = double.PositiveInfinity;
        Parallel.For(1, seeds + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => new short[ProbeSymbols.Rows * ProbeSymbols.Carriers], (i, _, table) =>
        {
            ProbeSymbols.Generate((uint)i, table.AsSpan(0, ProbeSymbols.Carriers));
            double worst = 0;
            foreach (int width in ProbeKit.Widths)
            {
                worst = Math.Max(worst, ProbeKit.Crest(table, 1, width).CrestDb);
                if (worst > bar)
                {
                    return table;
                }
            }

            rows.Add((worst, (uint)i));
            if (rows.Count > 64)
            {
                bar = rows.OrderBy(r => r.Crest).ElementAt(15).Crest;
            }

            return table;
        }, _ => { });

        (double Crest, uint Seed)[] best = rows.OrderBy(r => r.Crest).ThenBy(r => r.Seed).Take(16).ToArray();
        foreach ((double crest, uint seed) in best)
        {
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"ROW start {seed} | worst crest over the sixteen widths {crest:F2} dB"));
        }

        var rng = new Random(158);
        var jobs = new List<uint[]>();
        for (int i = 0; i < sets; i++)
        {
            jobs.Add(best.OrderBy(_ => rng.Next()).Take(6).Select(b => b.Seed).ToArray());
        }

        var lines = new ConcurrentBag<(double Score, string Line)>();
        var spread = new ConcurrentBag<(double High, double Low, double Correlation)>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, set =>
        {
            short[] table = ProbeKit.Table(set);
            double correlation = 0;
            foreach (FormatOpening opening in ProbeKit.Openings)
            {
                foreach (int width in ProbeKit.Widths)
                {
                    correlation = Math.Max(correlation, ProbeKit.FinderPeak(table, 6, width, opening));
                }
            }

            double high = 0;
            double low = 0;
            string cells = "";
            foreach (int width in Judged)
            {
                double one = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 5850, 64);
                double oneLow = ProbeKit.WorstOccupiedKhz(table, 6, width, 1, 3000, 64);
                high += one;
                low += oneLow;
                cells += string.Create(CultureInfo.InvariantCulture, $" {width}: {one:F2}, {oneLow:F2};");
            }

            double alike = ProbeKit.Widths.Max(w => ProbeKit.SymbolLikeness(table, 6, w));
            double peak = ProbeKit.Widths.Max(w => ProbeKit.Crest(table, 6, w).Peak);
            string line = string.Create(CultureInfo.InvariantCulture, $"TABLE starts {string.Join(",", set)} | correlation {correlation:F3} | largest sample {peak:F3} | symbols alike {alike:F2} | widest one-symbol window, kHz at 5.85 and 3 kHz of deviation, by tones:{cells}");
            lines.Add((high + low + (correlation > 0.17 ? 1000 : 0), line));
            spread.Add((high, low, correlation));
        });

        foreach ((double _, string line) in lines.OrderBy(l => l.Score).Take(10))
        {
            Hostile.Say(line);
        }

        double[] h = spread.Select(x => x.High).Order().ToArray();
        double[] l = spread.Select(x => x.Low).Order().ToArray();
        double[] c = spread.Select(x => x.Correlation).Order().ToArray();
        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"SPREAD over {h.Length} tables: the four widths' widest one-symbol windows added, at 5.85 kHz least {h[0]:F2} median {h[h.Length / 2]:F2} most {h[^1]:F2} kHz; at 3 kHz least {l[0]:F2} median {l[l.Length / 2]:F2} most {l[^1]:F2} kHz; correlation least {c[0]:F3} median {c[c.Length / 2]:F3} most {c[^1]:F3}"));
    }
}
