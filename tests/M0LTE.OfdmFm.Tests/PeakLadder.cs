using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The rate ladder as the peak-handling work measures it: one burst of each format, at each method and drive, over the same FM-shaped
/// noise and, when asked, through one of the trial's measured receiver curves, decoded on seeds 1 to 8. The ceiling of a band is the
/// fastest format all eight seeds decode.
/// </summary>
internal static class PeakLadder
{
    /// <summary>The band numbers (0 the widest) and their tops, for the tables.</summary>
    public static readonly (int Band, double TopHz)[] Bands = [(5, 2000), (4, 3000), (3, 4000), (2, 5000), (1, 6500), (0, 8000)];

    /// <summary>Extra drives to sweep, in dB over the format's own drive.</summary>
    public static readonly double[] Drives = [0, 1, 2, 3, 4, 5, 6];

    /// <summary>The methods to sweep.</summary>
    public static readonly PeakMethod[] Methods = [PeakMethod.Plain, PeakMethod.ClipFilterSymbol, PeakMethod.PeakWindow];

    /// <summary>The rungs to test in each band: the fastest ones, where the ceiling sits.</summary>
    public static readonly int[] Rungs = [20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31];

    /// <summary>The fastest five rungs only, for comparing methods once the slower ones are known to decode everywhere.</summary>
    public static readonly int[] TopRungs = [27, 28, 29, 30, 31];

    /// <summary>How many of the eight seeds decoded, and a '1' or '0' for each.</summary>
    public static (int Count, string Bits) Run(PeakMethod method, double extraDb, int format, double noiseRms, AudioCurve? curve = null)
    {
        float[] processed;
        if (method == PeakMethod.RendererPayload)
        {
            // The library's own method: its +4 dB is in the renderer, so the extra asked for here is the total over the format's drive.
            processed = PeakHandlingLab.RenderHandled(format, 4, TransmitPeakHandling.ClipFilterAll, 0.0);
        }
        else
        {
            (float[] audio, int symbols, int known, _) = PeakHandlingLab.Render(format, symbols: 4);
            processed = PeakHandlingLab.Process(audio, extraDb, method, format, symbols, known, out _);
        }
        int count = 0;
        var bits = new char[8];
        for (int seed = 1; seed <= 8; seed++)
        {
            string verdict = PeakHandlingLab.Decode(processed, format, noiseRms, seed, curve);
            bool ok = verdict.StartsWith("ok", StringComparison.Ordinal) || verdict.StartsWith("decoded", StringComparison.Ordinal);
            bits[seed - 1] = ok ? '1' : '0';
            if (ok)
            {
                count++;
            }
        }

        return (count, new string(bits));
    }

    /// <summary>The fastest format in a band that all eight seeds decode at, or -1. <paramref name="counts"/> maps rung to count.</summary>
    public static int Ceiling(IReadOnlyDictionary<int, int> counts)
    {
        for (int rung = 31; rung >= 0; rung--)
        {
            if (counts.TryGetValue(rung, out int n) && n == 8)
            {
                return rung;
            }
        }

        return -1;
    }

    public static string Rate(int band, int rung) =>
        StandardFormats.Rate((band * StandardFormats.Rungs) + rung).ToString("F2", CultureInfo.InvariantCulture);
}
