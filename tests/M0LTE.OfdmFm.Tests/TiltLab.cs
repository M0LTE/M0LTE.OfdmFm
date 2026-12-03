using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The tilt lab: a path that slopes across the band, and whether shaping the transmitted spectrum to flatten it pays at the same peak limit. Nothing here is a rule
/// the station uses; it renders one burst per rung, applies a path slope and either plain transmission or a pre-emphasis matched to the slope, adds the simulator's
/// FM-shaped noise, and decodes on seeds 1 to 8. The occupied bandwidth comes from the peak-handling lab's meter.
/// </summary>
internal static class TiltLab
{
    /// <summary>The ladder noise of the peak-handling lab: the level at which the top rungs are within a rung of the trial's own ladder.</summary>
    public const double NoiseRms = 0.32;

    /// <summary>A path's gain against frequency, dB, given as points joined in log frequency.</summary>
    public sealed class Slope
    {
        private readonly (double Hz, double Db)[] _points;

        public Slope(string id, string name, params (double Hz, double Db)[] points)
        {
            Id = id;
            Name = name;
            _points = points;
        }

        public string Id { get; }

        public string Name { get; }

        public double At(double hz)
        {
            hz = Math.Max(hz, 1.0);
            if (hz <= _points[0].Hz)
            {
                return _points[0].Db;
            }

            for (int i = 1; i < _points.Length; i++)
            {
                if (hz <= _points[i].Hz)
                {
                    (double f0, double d0) = _points[i - 1];
                    (double f1, double d1) = _points[i];
                    if (f0 <= 0)
                    {
                        return d0;
                    }

                    double t = Math.Log2(hz / f0) / Math.Log2(f1 / f0);
                    return d0 + ((d1 - d0) * t);
                }
            }

            return _points[^1].Db;
        }
    }

    /// <summary>How the transmitter's spectrum is shaped before its peak limit. Plain is the station's own rendering.</summary>
    public enum Method
    {
        /// <summary>The station as it is: no shaping.</summary>
        Plain,

        /// <summary>The path's slope inverted, up to 12 dB of boost.</summary>
        Matched,

        /// <summary>Half the slope inverted, up to 6 dB: the same idea with less peak growth.</summary>
        Half,
    }

    private static readonly (double Hz, double Db)[] MeasuredSlopePoints =
    [
        (200, 6), (300, 5), (500, 4), (1000, 0), (1500, -3), (2000, -7), (2500, -10), (3000, -13),
        (3500, -16), (4000, -19), (5000, -23), (6000, -28), (8000, -38), (10000, -48),
    ];

    private static readonly (double Hz, double Db)[] MeasuredNarrowPoints =
    [
        (0, 0), (3000, 0), (3900, -3), (6300, -20), (9000, -40),
    ];

    /// <summary>The cases: a flat control, synthetic slopes across the 2 to 11 dB range the design names, and two measured ports.</summary>
    public static readonly Slope[] Cases =
    [
        new("flat", "flat control", (0, 0), (10000, 0)),
        new("tilt-2", "slope, 2 dB across 0.5 to 8 kHz", (0, 0), (500, 0), (8000, -2), (10000, -2.3)),
        new("tilt-5", "slope, 5 dB across 0.5 to 8 kHz", (0, 0), (500, 0), (8000, -5), (10000, -5.7)),
        new("tilt-8", "slope, 8 dB across 0.5 to 8 kHz", (0, 0), (500, 0), (8000, -8), (10000, -9.1)),
        new("tilt-11", "slope, 11 dB across 0.5 to 8 kHz", (0, 0), (500, 0), (8000, -11), (10000, -12.5)),
        new("measured-slope", "a measured sloping data port", Normalise(MeasuredSlopePoints)),
        new("measured-narrow", "a measured narrow data port", MeasuredNarrowPoints),
    ];

    private static (double Hz, double Db)[] Normalise((double Hz, double Db)[] points)
    {
        double top = points.Max(p => p.Db);
        return [.. points.Select(p => (p.Hz, p.Db - top))];
    }

    /// <summary>A burst through a case and method, as the radio would radiate it: the shaping and the station's peak limit, then the path's slope. Also the 99 percent occupied bandwidth of the shaped audio before the path, kHz.</summary>
    public static (float[] Audio, double OccupiedKhz) Transmit(int format, int symbols, Slope slope, Method method)
    {
        (float[] audio, int payloadSymbols, int known, _) = PeakHandlingLab.Render(format, symbols);
        double[] body = PeakHandlingLab.Driven(audio, 0.0, out int lead, out int length);
        if (method != Method.Plain)
        {
            double cap = method == Method.Matched ? 12.0 : 6.0;
            double part = method == Method.Matched ? 1.0 : 0.5;
            Shape(body, known, payloadSymbols, hz => Math.Clamp(-slope.At(hz) * part, -cap, cap));
        }

        Clip(body);
        double occupied = PeakHandlingLab.FmOccupiedKhz(body);
        Shape(body, known, payloadSymbols, slope.At);
        var output = new float[audio.Length];
        Array.Copy(audio, output, lead);
        for (int i = 0; i < length; i++)
        {
            output[lead + i] = (float)Math.Clamp(body[i], -1.0, 1.0);
        }

        return (output, occupied);
    }

    /// <summary>Multiplies each carrier of each symbol by a real gain, as a zero-phase band filter with the cyclic prefix regenerated.</summary>
    private static void Shape(double[] body, int known, int symbols, Func<double, double> gainDb)
    {
        var re = new double[BurstRenderer.FftSize];
        var im = new double[BurstRenderer.FftSize];
        for (int s = 0; s < known + symbols; s++)
        {
            int at = s * BurstRenderer.SymbolSamples;
            for (int i = 0; i < BurstRenderer.FftSize; i++)
            {
                re[i] = body[at + BurstRenderer.CyclicPrefix + i];
                im[i] = 0;
            }

            RealFft.Forward(re, im);
            for (int c = 0; c < StandardFormats.FullBandCarriers; c++)
            {
                double hz = (BurstRenderer.FirstBin + c) * (double)BurstRenderer.SampleRate / BurstRenderer.FftSize;
                double g = Math.Pow(10.0, gainDb(hz) / 20.0);
                int k = BurstRenderer.FirstBin + c;
                re[k] *= g;
                im[k] *= g;
                int mirror = BurstRenderer.FftSize - k;
                re[mirror] *= g;
                im[mirror] *= g;
            }

            RealFft.Inverse(re, im);
            for (int i = 0; i < BurstRenderer.FftSize; i++)
            {
                body[at + BurstRenderer.CyclicPrefix + i] = re[i];
            }

            for (int i = 0; i < BurstRenderer.CyclicPrefix; i++)
            {
                body[at + i] = body[at + BurstRenderer.CyclicPrefix + BurstRenderer.FftSize - BurstRenderer.CyclicPrefix + i];
            }
        }
    }

    private static void Clip(double[] body)
    {
        for (int i = 0; i < body.Length; i++)
        {
            body[i] = Math.Clamp(body[i], -BurstRenderer.PeakLimit, BurstRenderer.PeakLimit);
        }
    }

    /// <summary>Decodes one transmitted burst over the simulator's noise; true and the per-carrier quality when it held.</summary>
    public static (bool Ok, double[] Quality) Decode(float[] audio, int format, int seed)
    {
        var noisy = (float[])audio.Clone();
        new FmNoise(unchecked((seed * 7919) + 17), NoiseRms).AddTo(noisy);
        FormatSpec spec = StandardFormats.Describe(format);
        var reader = new HeaderReader();
        if (!reader.TryRead(noisy, BurstRenderer.DefaultLeadSamples, spec.Opening, out BurstHeader header))
        {
            return (false, []);
        }

        var receiver = new PayloadReceiver();
        byte[] payload = new byte[PayloadReceiver.PayloadRoom(header)];
        PayloadReceiveResult result = receiver.Receive(noisy, BurstRenderer.DefaultLeadSamples, header, reader.Bits, payload);
        if (!result.Accepted || !result.CheckPassed)
        {
            return (false, []);
        }

        ReadOnlySpan<double> quality = receiver.Quality;
        return quality.IsEmpty ? (false, []) : (true, quality[..spec.Carriers].ToArray());
    }

    /// <summary>How many of seeds 1 to 8 decode a rung, and their bits.</summary>
    public static (int Count, string Bits) Rung(int band, int rung, Slope slope, Method method)
    {
        int format = (band * StandardFormats.Rungs) + rung;
        (float[] audio, _) = Transmit(format, 4, slope, method);
        int count = 0;
        var bits = new char[8];
        for (int seed = 1; seed <= 8; seed++)
        {
            bool ok = Decode(audio, format, seed).Ok;
            bits[seed - 1] = ok ? '1' : '0';
            if (ok)
            {
                count++;
            }
        }

        return (count, new string(bits));
    }

    /// <summary>The fastest rung in a band that all eight seeds decode at, or -1.</summary>
    public static int Ceiling(int band, Slope slope, Method method)
    {
        for (int rung = StandardFormats.Rungs - 1; rung >= 0; rung--)
        {
            if (Rung(band, rung, slope, method).Count == 8)
            {
                return rung;
            }
        }

        return -1;
    }

    /// <summary>The median measured quality in the lower, middle and upper third of the band, averaged over the seeds that decoded, at one rung.</summary>
    public static (double Low, double Middle, double High, int Seeds) Profile(int band, int rung, Slope slope, Method method)
    {
        int format = (band * StandardFormats.Rungs) + rung;
        (float[] audio, _) = Transmit(format, 4, slope, method);
        double low = 0;
        double middle = 0;
        double high = 0;
        int seeds = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            (bool ok, double[] quality) = Decode(audio, format, seed);
            if (!ok)
            {
                continue;
            }

            int third = quality.Length / 3;
            low += MedianDb(quality, 0, third);
            middle += MedianDb(quality, third, quality.Length - (2 * third));
            high += MedianDb(quality, quality.Length - third, third);
            seeds++;
        }

        return seeds == 0 ? (double.NaN, double.NaN, double.NaN, 0) : (low / seeds, middle / seeds, high / seeds, seeds);
    }

    private static double MedianDb(double[] quality, int start, int count)
    {
        double[] copy = quality.AsSpan(start, count).ToArray();
        Array.Sort(copy);
        double median = copy[copy.Length / 2];
        return 10 * Math.Log10(Math.Max(median, 1e-30));
    }
}