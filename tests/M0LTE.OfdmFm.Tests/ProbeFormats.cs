using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A model, for the probe's measurements only, of what part 1 of the on-air change (M0LTE.OfdmFm#158) builds for real: the 2048 formats (four low edges, sixteen tops, the 32
/// rate steps) and the margin arithmetic with its dead-tone rule (under the bits table's first point, -10 dB, a tone's bits fall in proportion to its signal; a tone not
/// detected is nothing). First written by the reviewer of pull request 161. A format slower than first contact is never picked.
/// </summary>
internal static class ProbeFormats
{
    public static readonly int[] TopBins = [341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42];
    public static readonly int[] LowBins = [9, 13, 17, 21];

    // Where each of the present eight bands sits among the sixteen tops, or -1.
    private static readonly int[] OldBand = [0, 1, -1, 2, -1, 3, -1, 4, -1, -1, -1, 5, -1, 6, -1, 7];

    /// <summary>A format: its tones (from, to exclusive), information bits a tone, constellation bits, drive, rate in kbit/s, and its three fields.</summary>
    public sealed record Format(int From, int To, double Eta, int Bits, double Drive, double Rate, int Low, int Top, int Step)
    {
        /// <summary>The library's number for it, or -1 if it is not one of the 256 the recommender chooses among.</summary>
        public int LibraryNumber => Low == 0 && OldBand[Top] >= 0 ? StandardFormats.Number(Low, Top, Step) : -1;
    }

    private static readonly Lazy<Format[]> All = new(() =>
    {
        var l = new List<Format>();
        for (int lo = 0; lo < 4; lo++)
        {
            for (int t = 0; t < 16; t++)
            {
                for (int r = 0; r < 32; r++)
                {
                    FormatSpec s = StandardFormats.Describe(r);
                    int a = LowBins[lo] - 9;
                    int b = TopBins[t] - 9 + 1;
                    l.Add(new Format(a, b, s.InfoBitsPerCarrier, s.ConstellationBits, s.DriveDb, s.InfoBitsPerCarrier * (b - a) / 44, lo, t, r));
                }
            }
        }

        double floor = l.First(f => f.Low == 0 && f.Top == 13 && f.Step == 0).Rate;
        return l.Where(f => f.Rate >= floor - 1e-9).OrderByDescending(f => f.Rate).ToArray();
    });

    private static readonly Dictionary<int, double[]> Gmi = new[] { 1, 2, 4, 6, 8, 10 }.ToDictionary(b => b, b => Enumerable.Range(0, 56).Select(i => StandardFormats.Carried(b, -10 + i)).ToArray());

    public static Format FirstContact => All.Value.First(f => f.Low == 0 && f.Top == 13 && f.Step == 0);

    // The bits a tone carries at a signal to noise ratio (a power ratio), with the dead-tone rule.
    private static double Bits(double[] row, double ratio)
    {
        if (ratio <= 0)
        {
            return 0;
        }

        double db = 10 * Math.Log10(ratio);
        if (db < -10)
        {
            return row[0] * ratio * 10;
        }

        if (db >= 45)
        {
            return row[55];
        }

        int j = (int)(db + 10);
        return row[j] + ((row[j + 1] - row[j]) * (db + 10 - j));
    }

    /// <summary>Whether a format holds on a quality (333 ratios on the common footing) with this margin in hand.</summary>
    public static bool Holds(Format f, double[] quality, double marginDb)
    {
        double lift = 333.0 / (f.To - f.From) * Math.Pow(10, (f.Drive - marginDb) / 10);
        double[] row = Gmi[f.Bits];
        double sum = 0;
        for (int c = f.From; c < f.To; c++)
        {
            sum += Bits(row, lift * quality[c]);
        }

        return sum >= f.Eta * (f.To - f.From);
    }

    /// <summary>
    /// The fastest format that holds with the margin; the first-contact format if none does. <paramref name="old"/> keeps to the present 256.
    /// <paramref name="lastTone"/> keeps to formats that use no tone after that one (the first-contact format is still the fallback).
    /// </summary>
    public static Format Pick(double[] quality, double marginDb, bool old, int lastTone = int.MaxValue)
    {
        foreach (Format f in All.Value)
        {
            if ((old && f.LibraryNumber < 0) || f.To - 1 > lastTone)
            {
                continue;
            }

            if (Holds(f, quality, marginDb))
            {
                return f;
            }
        }

        return FirstContact;
    }

    /// <summary>The margin a format has on a quality, dB, between -20 and 40.</summary>
    public static double Margin(Format f, double[] quality)
    {
        double lo = -20;
        double hi = 40;
        while (hi - lo > 0.05)
        {
            double m = (lo + hi) / 2;
            if (Holds(f, quality, m))
            {
                lo = m;
            }
            else
            {
                hi = m;
            }
        }

        return lo;
    }
}
