using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Prints the crest-factor measurements: one line for each format, method and extra drive with the achieved rms, peak-to-average ratio,
/// per-carrier error and power outside the band. Run with <c>SM_PEAK_LAB=1</c>; it asserts nothing.
/// </summary>
public class PeakHandlingLabTests
{
    private static readonly (int Format, string Name)[] Formats =
    [
        (FirstList.Old(190), "2 kHz top"),
        (FirstList.Old(188), "2 kHz 11k"),
        (FirstList.Old(158), "3 kHz top"),
        (FirstList.Old(124), "4 kHz top"),
        (FirstList.Old(122), "4 kHz 18k"),
        (FirstList.Old(90), "5 kHz top"),
        (FirstList.Old(62), "6.5 kHz top"),
        (31, "8 kHz top"),
    ];

    [Fact]
    public void Print_The_Crest_Factor_Tables()
    {
        if (Environment.GetEnvironmentVariable("SM_PEAK_LAB") != "1")
        {
            return;
        }

        string? path = Environment.GetEnvironmentVariable("SM_PEAK_OUT");
        void Say(string line)
        {
            Console.WriteLine(line);
            if (path is { Length: > 0 })
            {
                File.AppendAllText(path, line + "\n");
            }
        }

        foreach ((int format, string name) in Formats)
        {
            (float[] audio, int symbols, int known, _) = PeakHandlingLab.Render(format);
            double[] reference = PeakHandlingLab.Driven(audio, 0, out _, out _);
            var levels0 = PeakHandlingLab.Levels(reference);
            double rms0 = levels0.Rms;
            double papr0 = levels0.PaprDb;
            FormatSpec spec = StandardFormats.Describe(format);
            Say($"PEAK fmt {format} {name} drive {PeakHandlingLab.F(spec.DriveDb)} dB baseline rms {PeakHandlingLab.F(20 * Math.Log10(rms0))} dBFS papr {PeakHandlingLab.F(papr0)} dB");

            foreach (PeakMethod method in Enum.GetValues<PeakMethod>().Where(m => m != PeakMethod.RendererPayload))
            {
                foreach (double extra in new[] { 0.0, 2.0, 4.0, 6.0, 8.0, 10.0 })
                {
                    double[] body = PeakHandlingLab.Driven(audio, extra, out _, out _);
                    PeakHandlingLab.Apply(method, body, format, symbols, known, extra, out int limited);
                    Pick(body, BurstRenderer.PeakLimit);
                    (double rms, double peak, double papr) = PeakHandlingLab.Levels(body);
                    (double evm, double worst) = PeakHandlingLab.Evm(reference, body, format, symbols, known);
                    (double abovePayload, double aboveOpening) = PeakHandlingLab.OutOfBand(body, format);
                    double gain = 20 * Math.Log10(rms / rms0);
                    double fm = PeakHandlingLab.FmOccupiedKhz(body);
                    Say($"PEAK  {method,-18} drive+{PeakHandlingLab.F(extra)} gain {PeakHandlingLab.F(gain)} rms {PeakHandlingLab.F(20 * Math.Log10(rms))} papr {PeakHandlingLab.F(papr)} evm {PeakHandlingLab.F(evm)} worst {PeakHandlingLab.F(worst)} oob_payload {PeakHandlingLab.F(abovePayload)} oob_open {PeakHandlingLab.F(aboveOpening)} fm {PeakHandlingLab.F(fm)} clipped {limited}");
                }
            }
        }
    }

    private static void Pick(double[] body, double limit)
    {
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] > limit)
            {
                body[i] = limit;
            }
            else if (body[i] < -limit)
            {
                body[i] = -limit;
            }
        }
    }
}
