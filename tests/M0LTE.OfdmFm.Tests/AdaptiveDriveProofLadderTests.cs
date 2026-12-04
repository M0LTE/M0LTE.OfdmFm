using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The ladder at the peak lab's calibrated noise, with the adaptive drive's rendering: one burst of each of the top rungs in
/// each band, at 0, +1, +2 and +3 dB over its format's drive, decoded on seeds 1 to 8. The reproducibility of every seed is
/// the point; the figures go in docs/adaptive-drive.md. Gated, because it is minutes of decoding.
/// </summary>
public class AdaptiveDriveProofLadderTests
{
    private const double LadderNoise = 0.32;

    private static void Say(string line)
    {
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("SM_DRIVE_OUT") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + "\n");
        }
    }

    [Fact]
    public void The_Ladder_At_The_Calibrated_Noise()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: the ladder at eight seeds, minutes of decoding");

        AudioCurve? transmit = Environment.GetEnvironmentVariable("SM_DRIVE_LADDER_CURVE") == "winchester" ? UnlikeRadioCase.WinchesterCurve : null;
        if (transmit is not null)
        {
            Say("DRIVELADDER curve winchester (the measured receive response used as the transmit sensitivity; flat when the variable is unset)");
        }

        foreach ((int band, double top) in PeakLadder.Bands)
        {
            int baseline = -1;
            var ceilingByOffset = new int[4];
            for (int offset = 0; offset <= 3; offset++)
            {
                var counts = new Dictionary<int, int>();
                var bits = new List<string>();
                for (int rung = 20; rung <= 31; rung++)
                {
                    int format = (band * StandardFormats.Rungs) + rung;
                    float[] audio = PeakHandlingLab.RenderDriven(format, symbols: 4, offset);
                    var seedBits = new char[8];
                    int decoded = 0;
                    for (int seed = 1; seed <= 8; seed++)
                    {
                        string verdict = PeakHandlingLab.Decode(audio, format, LadderNoise, seed, transmitCurve: transmit);
                        bool ok = verdict.StartsWith("ok", StringComparison.Ordinal) || verdict.StartsWith("decoded", StringComparison.Ordinal);
                        seedBits[seed - 1] = ok ? '1' : '0';
                        if (ok)
                        {
                            decoded++;
                        }
                    }

                    counts[rung] = decoded;
                    bits.Add($"{rung}:{new string(seedBits)}");
                }

                int ceiling = Ceiling(counts);
                ceilingByOffset[offset] = ceiling;
                if (offset == 0)
                {
                    baseline = ceiling;
                }

                Say(string.Create(CultureInfo.InvariantCulture, $"DRIVELADDER band {top,5:F0} offset {offset} ceiling {ceiling} rate {PeakLadder.Rate(band, ceiling)} seeds {string.Join(" ", bits)}"));
            }

            ceilingByOffset[0].Should().Be(baseline, "the baseline is the baseline");
            int best = ceilingByOffset.Max();
            best.Should().BeGreaterThanOrEqualTo(baseline, $"the {top:F0} Hz band must not lose a rung at the best offset");
        }
    }

    private static int Ceiling(IReadOnlyDictionary<int, int> counts)
    {
        for (int rung = 31; rung >= 20; rung--)
        {
            if (counts.TryGetValue(rung, out int n) && n == 8)
            {
                return rung;
            }
        }

        return 19;
    }
}
