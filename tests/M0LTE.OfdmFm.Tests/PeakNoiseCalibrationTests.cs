using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Calibrates the simulated receiver's noise against the trial's measured per-carrier signal-to-noise ratios: renders a clean burst,
/// adds the simulator's FM-shaped noise at a stated rms and prints what the receiver measures. Run with <c>SM_PEAK_LAB=1</c>; it asserts nothing.
/// </summary>
public class PeakNoiseCalibrationTests
{
    [Fact]
    public void Print_The_Measured_Quality_Against_Noise()
    {
        if (Environment.GetEnvironmentVariable("SM_PEAK_LAB") != "1")
        {
            return;
        }

        foreach (int format in new[] { FirstList.Old(122), FirstList.Old(188), FirstList.Old(87) })
        {
            (float[] audio, _, _, _) = PeakHandlingLab.Render(format);
            FormatSpec spec = StandardFormats.Describe(format);
            foreach (double noise in new[] { 0.004, 0.008, 0.012, 0.016, 0.024, 0.032, 0.048 })
            {
                Console.WriteLine($"NOISE fmt {format} noise {PeakHandlingLab.F(noise, "F4")} " + PeakHandlingLab.Decode(audio, format, noise, 1));
            }
        }
    }
}
