namespace M0LTE.OfdmFm;

// LAB ONLY: switches for the timing follower experiments. Not for merge.
internal sealed class TimingLab
{
    [System.ThreadStatic] internal static TimingLab? Current;
    private static readonly TimingLab? FromEnv = Parse(System.Environment.GetEnvironmentVariable("TIMING_LAB"));
    internal static TimingLab? Now => Current ?? FromEnv;

    /// <summary>0 as it was, 1 held, 2 the review's loop, 3 the filter on the old measurement, 4 the filter on soft decisions.</summary>
    internal int Mode;
    internal bool Absolute = true;
    internal double Kappa = 1;
    internal double KappaPayload = 1;
    internal double QDelay = 3.2e-12;
    internal double QRate = 0.16e-12;
    internal bool Prior;
    internal bool Ladder = true;
    internal bool Smooth;
    internal int SmoothSweeps = 1;
    internal bool KnownBand;
    internal bool FullCurve;
    internal bool Anchor = true;
    internal bool SlopePrior = true;
    internal bool FromApplied;
    internal double JumpPenalty;
    internal int JumpSteps = 8;
    internal double JumpFit;
    internal long Jumps;
    internal bool OpeningSmooth = true;
    internal bool ZeroMean = true;
    internal int MaxBits = 2;
    internal int Iterations = 3;
    internal double InfoScale = 1;
    internal double RatePrior = 4.84e-10;
    internal System.Collections.Generic.List<double[]>? Dump;

    // "mode[,key=value...]": e.g. "3,kp=2,abs=0"
    internal static TimingLab? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        string[] parts = text.Split(',');
        var lab = new TimingLab { Mode = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) };
        for (int i = 1; i < parts.Length; i++)
        {
            string[] kv = parts[i].Split('=');
            double v = double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
            switch (kv[0])
            {
                case "abs": lab.Absolute = v != 0; break;
                case "k": lab.Kappa = v; break;
                case "kp": lab.KappaPayload = v; break;
                case "qd": lab.QDelay = v * v * 1e-12; break;
                case "qr": lab.QRate = v * v * 1e-12; break;
                case "prior": lab.Prior = v != 0; break;
                case "ladder": lab.Ladder = v != 0; break;
                case "sm": lab.Smooth = v != 0; lab.SmoothSweeps = (int)v; break;
                case "kb": lab.KnownBand = v != 0; break;
                case "fc": lab.FullCurve = v != 0; break;
                case "an": lab.Anchor = v != 0; break;
                case "sp": lab.SlopePrior = v != 0; break;
                case "ia": lab.FromApplied = v != 0; break;
                case "jp": lab.JumpPenalty = v; break;
                case "jf": lab.JumpFit = v; break;
                case "js": lab.JumpSteps = (int)v; break;
                case "os": lab.OpeningSmooth = v != 0; break;
                case "zm": lab.ZeroMean = v != 0; break;
                case "mb": lab.MaxBits = (int)v; break;
                case "it": lab.Iterations = (int)v; break;
                case "is": lab.InfoScale = v; break;
                case "rp": lab.RatePrior = v * v * 1e-12; break;
                default: throw new System.ArgumentException(kv[0]);
            }
        }

        return lab;
    }
}
