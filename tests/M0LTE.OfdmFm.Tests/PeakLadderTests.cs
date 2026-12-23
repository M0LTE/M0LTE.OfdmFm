using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Prints the ladder decode counts behind the peak-handling choice. <c>SM_PEAK_LAB=1</c>; <c>SM_LADDER=cal</c> prints the baseline at
/// several noise levels, <c>SM_LADDER=full</c> the whole method and drive sweep. It asserts nothing.
/// </summary>
public class PeakLadderTests
{
    private static void Say(string line)
    {
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("SM_PEAK_OUT") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + "\n");
        }
    }

    [Fact]
    public void Print_The_Ladder()
    {
        if (Environment.GetEnvironmentVariable("SM_PEAK_LAB") != "1")
        {
            return;
        }

        string mode = Environment.GetEnvironmentVariable("SM_LADDER") ?? "cal";
        if (mode == "cal")
        {
            Calibrate();
        }
        else if (mode == "payload")
        {
            SweepMethods([PeakMethod.PayloadOnly]);
        }
        else if (mode == "rest")
        {
            SweepMethods([PeakMethod.PeakWindow, PeakMethod.PayloadOnly]);
        }
        else if (mode == "top")
        {
            SweepMethods([PeakMethod.PeakWindow, PeakMethod.PayloadOnly, PeakMethod.ToneReserve], PeakLadder.TopRungs);
        }
        else if (mode == "renderer")
        {
            SweepMethods([PeakMethod.RendererPayload], PeakLadder.TopRungs);
        }
        else if (mode == "plain")
        {
            SweepMethods([PeakMethod.Plain], PeakLadder.TopRungs);
        }
        else if (mode == "icf")
        {
            SweepMethods([PeakMethod.ClipFilterSymbol], PeakLadder.TopRungs);
        }
        else if (mode == "plus2")
        {
            SweepMethods([PeakMethod.Plain, PeakMethod.ClipFilterSymbol], PeakLadder.Rungs, [2.0]);
        }
        else if (mode == "fail")
        {
            Failures();
        }
        else
        {
            Sweep();
        }
    }

    private static readonly int[] CalibrationFormats = [.. new[] { 122, 124, 188, 189, 190, 87, 90 }.Select(FirstList.Old)];

    private static void Calibrate()
    {
        (float[] diag, _, _, _) = PeakHandlingLab.Render(FirstList.Old(122), symbols: 4);
        var dn = (float[])diag.Clone();
        new FmNoise(1234, 0.128).AddTo(dn);
        Say($"DIAG clean rms {Rms(diag)} noisy rms {Rms(dn)} snr {20 * Math.Log10(Rms(diag) / Math.Sqrt(Math.Max(1e-30, (Rms(dn) * Rms(dn)) - (Rms(diag) * Rms(diag)))))}");
        foreach (double noise in new[] { 0.128, 0.160, 0.192, 0.224, 0.256, 0.320, 0.384 })
        {
            foreach (int format in CalibrationFormats)
            {
                (int count, string bits) = PeakLadder.Run(PeakMethod.Plain, 0, format, noise);
                Say($"CAL noise {PeakHandlingLab.F(noise, "F4")} fmt {format} decoded {count}/8 {bits}");
            }
        }
    }

    private static double Rms(float[] x)
    {
        double sum = 0;
        for (int i = 4224; i < x.Length; i++)
        {
            sum += (double)x[i] * x[i];
        }

        return Math.Sqrt(sum / (x.Length - 4224));
    }

    private static void Failures()
    {
        foreach (int format in new[] { FirstList.Old(190), FirstList.Old(124), FirstList.Old(90), 31 })
        {
            (float[] audio, int symbols, int known, _) = PeakHandlingLab.Render(format, symbols: 4);
            foreach (PeakMethod method in new[] { PeakMethod.ClipFilterSymbol, PeakMethod.PayloadOnly })
            {
                foreach (double drive in new[] { 0.0, 1.0, 2.0, 3.0, 4.0, 5.0 })
                {
                    float[] processed = PeakHandlingLab.Process(audio, drive, method, format, symbols, known, out _);
                    var verdicts = new List<string>();
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        verdicts.Add(PeakHandlingLab.Decode(processed, format, 0.32, seed));
                    }

                    Say($"FAIL {method,-18} drive {PeakHandlingLab.F(drive)} fmt {format} " + string.Join(" | ", verdicts));
                }
            }
        }
    }

    private static void Sweep() => SweepMethods(PeakLadder.Methods);

    private static void SweepMethods(PeakMethod[] methods, int[]? rungs = null, double[]? drives = null)
    {
        rungs ??= PeakLadder.Rungs;
        drives ??= PeakLadder.Drives;
        double noise = double.Parse(Environment.GetEnvironmentVariable("SM_LADDER_NOISE") ?? "0.06", CultureInfo.InvariantCulture);
        foreach (PeakMethod method in methods)
        {
            foreach (double drive in drives)
            {
                foreach ((int band, double top) in PeakLadder.Bands)
                {
                    var counts = new Dictionary<int, int>();
                    var text = new List<string>();
                    foreach (int rung in rungs)
                    {
                        int format = FirstList.Of(band, rung);
                        (int count, _) = PeakLadder.Run(method, drive, format, noise);
                        counts[rung] = count;
                        text.Add($"{rung}:{count}");
                    }

                    int ceiling = PeakLadder.Ceiling(counts);
                    if (ceiling < 0 && rungs.Length > 0 && rungs[0] > 0)
                    {
                        ceiling = rungs[0] - 1;
                        counts[ceiling] = 8;
                    }

                    string rate = ceiling < 0 ? "-" : PeakLadder.Rate(band, ceiling);
                    Say($"LADDER {method,-18} drive {PeakHandlingLab.F(drive)} band {top,5:F0} ceiling {(ceiling < 0 ? "--" : ceiling.ToString(CultureInfo.InvariantCulture))} rate {rate} counts {string.Join(" ", text)}");
                }
            }
        }
    }
}
