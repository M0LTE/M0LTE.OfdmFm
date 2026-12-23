using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>How a rendered burst is held to full scale. The first is what the station does today (its own 0.95 peak limit); the others are candidates for using the average-level headroom.</summary>
internal enum PeakMethod
{
    /// <summary>The station's existing renderer, peak-limited at 0.95, then the sound card at full scale.</summary>
    Plain,

    /// <summary>Each symbol is clipped, transformed, held to its own carriers and transformed back; the cyclic prefix is regenerated. Nothing leaves the symbol's band.</summary>
    ClipFilterSymbol,

    /// <summary>The peaks are scaled down by a smooth band-limited window instead of being flattened.</summary>
    PeakWindow,

    /// <summary>The opening is left at the format's drive and only the payload is driven and held to the opening's band: the header never sees the extra level.</summary>
    PayloadOnly,

    /// <summary>The opening is left at its drive; the payload's peaks are cancelled by tones on the carriers between the payload's band and the opening's, which the receiver never reads.</summary>
    ToneReserve,

    /// <summary>The library's own <see cref="TransmitPeakHandling.ClipFilterAll"/>, so the ladder measures the code that would ship.</summary>
    RendererPayload,
}

/// <summary>
/// The measurements behind the crest-factor work: renders one burst of a format at a stated extra drive, applies a <see cref="PeakMethod"/>,
/// and reports the achieved root mean square, the peak-to-average ratio, the per-carrier error against the clean burst and the power outside
/// the band. Nothing here is on the air and nothing here is a rule the station uses.
/// </summary>
internal static class PeakHandlingLab
{
    public const int Fft = BurstRenderer.FftSize;

    public const int Cp = BurstRenderer.CyclicPrefix;

    public const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>A burst carrying a small datagram in every payload symbol of the format.</summary>
    public static (float[] Audio, int Symbols, int Known, int Format) Render(int format, int symbols = 32)
    {
        byte[] datagram = SimRig.Datagram(1, 30);
        byte[] packed = new byte[200_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
        if (PayloadCodec.Capacity(format, symbols) < length)
        {
            symbols = 64;
        }

        BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
        var renderer = new BurstRenderer { ExtraDriveDb = -30.0 };
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, packed.AsSpan(0, length), audio);
        FormatSpec spec = StandardFormats.Describe(format);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        return (audio, symbols, known, format);
    }

    /// <summary>A burst rendered by the library's own peak handling, at the stated extra drive over the format's.</summary>
    public static float[] RenderHandled(int format, int symbols, TransmitPeakHandling handling, double extraDb)
    {
        byte[] datagram = SimRig.Datagram(1, 30);
        byte[] packed = new byte[200_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
        if (PayloadCodec.Capacity(format, symbols) < length)
        {
            symbols = 64;
        }

        BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
        var renderer = new BurstRenderer { PeakHandling = handling, ExtraDriveDb = extraDb };
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, packed.AsSpan(0, length), audio);
        return audio;
    }

    /// <summary>The library's adaptive drive rendering at a stated offset: 0 is the old burst, above 0 is the clip and filter.</summary>
    public static float[] RenderDriven(int format, int symbols, double offsetDb)
    {
        byte[] datagram = SimRig.Datagram(1, 30);
        byte[] packed = new byte[200_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
        if (PayloadCodec.Capacity(format, symbols) < length)
        {
            symbols = 64;
        }

        BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
        var renderer = new BurstRenderer { DriveOffsetDb = offsetDb };
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, packed.AsSpan(0, length), audio);
        return audio;
    }

    /// <summary>The body samples at the stated extra drive, before any peak handling.</summary>
    public static double[] Driven(float[] audio, double extraDb, out int lead, out int bodyLength)
    {
        var renderer = new BurstRenderer { ExtraDriveDb = -30.0 };
        lead = renderer.LeadSamples;
        bodyLength = audio.Length - lead;
        double gain = Math.Pow(10, (30.0 + extraDb) / 20);
        var body = new double[bodyLength];
        for (int i = 0; i < bodyLength; i++)
        {
            body[i] = audio[lead + i] * gain;
        }

        return body;
    }

    /// <summary>Applies a method in place, as the station would before the sound card. <paramref name="commandCarriers"/> is the payload's carrier count; the opening's is read from its shape.</summary>
    public static void Apply(PeakMethod method, double[] body, int format, int symbols, int known, double extraDb, out int limited)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        int openingCarriers = HeaderReader.OpeningCarriers(spec.Opening);
        switch (method)
        {
            case PeakMethod.Plain:
                limited = Clip(body, BurstRenderer.PeakLimit);
                break;
            case PeakMethod.ClipFilterSymbol:
                ClipFilterSymbols(body, openingCarriers, symbols, known, out limited);
                break;
            case PeakMethod.PeakWindow:
                PeakWindow(body, 0.95, 64, out limited);
                break;
            case PeakMethod.PayloadOnly:
                PayloadOnly(body, openingCarriers, symbols, known, extraDb, out limited);
                break;
            case PeakMethod.ToneReserve:
                ToneReserve(body, openingCarriers, spec.Carriers, symbols, known, extraDb, out limited);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(method));
        }
    }

    // The opening stays at the drive it was rendered at; the payload gets the extra and is held to the opening's band.
    private static void PayloadOnly(double[] body, int openingCarriers, int symbols, int known, double extraDb, out int limited)
    {
        double undo = Math.Pow(10, -extraDb / 20);
        for (int i = 0; i < known * Sym; i++)
        {
            double v = body[i] * undo;
            body[i] = v > BurstRenderer.PeakLimit ? BurstRenderer.PeakLimit : v < -BurstRenderer.PeakLimit ? -BurstRenderer.PeakLimit : v;
        }

        ClipFilterRange(body, openingCarriers, symbols, known, known, out limited);
    }

    // The opening stays at its drive. Each payload symbol keeps its data carriers exactly; a cancellation signal on the spare carriers
    // between the payload band and the opening band takes the peaks down, so the data carriers are never distorted.
    private static void ToneReserve(double[] body, int openingCarriers, int payloadCarriers, int symbols, int known, double extraDb, out int limited)
    {
        limited = 0;
        if (openingCarriers <= payloadCarriers)
        {
            PayloadOnly(body, openingCarriers, symbols, known, extraDb, out limited);
            return;
        }

        double undo = Math.Pow(10, -extraDb / 20);
        for (int i = 0; i < known * Sym; i++)
        {
            double v = body[i] * undo;
            body[i] = v > BurstRenderer.PeakLimit ? BurstRenderer.PeakLimit : v < -BurstRenderer.PeakLimit ? -BurstRenderer.PeakLimit : v;
        }

        var re = new double[Fft];
        var im = new double[Fft];
        var c = new double[Fft];
        var e = new double[Fft];
        for (int s = known; s < known + symbols; s++)
        {
            int at = s * Sym;
            Array.Clear(c);
            for (int iteration = 0; iteration < 8; iteration++)
            {
                // What a hard clip at the limit would remove.
                for (int i = 0; i < Fft; i++)
                {
                    double v = body[at + Cp + i] + c[i];
                    double clipped = v > BurstRenderer.PeakLimit ? BurstRenderer.PeakLimit : v < -BurstRenderer.PeakLimit ? -BurstRenderer.PeakLimit : v;
                    e[i] = clipped - v;
                    if (iteration == 0 && Math.Abs(e[i]) > 0)
                    {
                        limited++;
                    }
                }

                Array.Clear(re);
                Array.Clear(im);
                e.AsSpan(0, Fft).CopyTo(re);
                RealFft.Forward(re, im);
                for (int k = 0; k < Fft; k++)
                {
                    int folded = k <= Fft / 2 ? k : Fft - k;
                    if (folded < BurstRenderer.FirstBin + payloadCarriers || folded >= BurstRenderer.FirstBin + openingCarriers)
                    {
                        re[k] = 0;
                        im[k] = 0;
                    }
                }

                RealFft.Inverse(re, im);
                for (int i = 0; i < Fft; i++)
                {
                    c[i] += re[i];
                }
            }

            for (int i = 0; i < Fft; i++)
            {
                body[at + Cp + i] += c[i];
            }

            for (int i = 0; i < Cp; i++)
            {
                body[at + i] = body[at + Cp + Fft - Cp + i];
            }
        }

        int first = known * Sym;
        double peak = 0;
        for (int i = first; i < body.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(body[i]));
        }

        if (peak > 0)
        {
            double scale = BurstRenderer.PeakLimit / peak;
            for (int i = first; i < body.Length; i++)
            {
                body[i] *= scale;
            }
        }
    }

    private static int Clip(double[] body, double limit)
    {
        int limited = 0;
        for (int i = 0; i < body.Length; i++)
        {
            double v = body[i];
            if (v > limit)
            {
                body[i] = limit;
                limited++;
            }
            else if (v < -limit)
            {
                body[i] = -limit;
                limited++;
            }
        }

        return limited;
    }

    // Each symbol is held to its own carriers after clipping; its cyclic prefix is a copy of the filtered tail.
    private static void ClipFilterSymbols(double[] body, int openingCarriers, int symbols, int known, out int limited) =>
        ClipFilterRange(body, openingCarriers, symbols, known, 0, out limited);

    private static void ClipFilterRange(double[] body, int openingCarriers, int symbols, int known, int firstSymbol, out int limited)
    {
        limited = 0;
        int count = known + symbols;
        var re = new double[Fft];
        var im = new double[Fft];
        for (int s = firstSymbol; s < count; s++)
        {
            // Held to the band the burst already occupies: the opening's, which is never narrower than the payload's and is what sets the occupied bandwidth.
            int carriers = openingCarriers;
            int at = s * Sym;
            for (int iteration = 0; iteration < 4; iteration++)
            {
                for (int i = 0; i < Fft; i++)
                {
                    double v = body[at + Cp + i];
                    if (v > BurstRenderer.PeakLimit)
                    {
                        body[at + Cp + i] = BurstRenderer.PeakLimit;
                        if (iteration == 0)
                        {
                            limited++;
                        }
                    }
                    else if (v < -BurstRenderer.PeakLimit)
                    {
                        body[at + Cp + i] = -BurstRenderer.PeakLimit;
                        if (iteration == 0)
                        {
                            limited++;
                        }
                    }
                }

                Array.Clear(re);
                Array.Clear(im);
                body.AsSpan(at + Cp, Fft).CopyTo(re);
                RealFft.Forward(re, im);
                for (int k = 0; k < Fft; k++)
                {
                    int folded = k <= Fft / 2 ? k : Fft - k;
                    bool keep = folded >= BurstRenderer.FirstBin && folded < BurstRenderer.FirstBin + carriers;
                    if (!keep)
                    {
                        re[k] = 0;
                        im[k] = 0;
                    }
                }

                RealFft.Inverse(re, im);
                for (int i = 0; i < Fft; i++)
                {
                    body[at + Cp + i] = re[i];
                }
            }

            for (int i = 0; i < Cp; i++)
            {
                body[at + i] = body[at + Cp + Fft - Cp + i];
            }
        }

        // The filtering leaves the peaks below the limit; scale the processed symbols up to it rather than clipping again.
        int first = firstSymbol * Sym;
        double peak = 0;
        for (int i = first; i < body.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(body[i]));
        }

        if (peak > 0)
        {
            double scale = BurstRenderer.PeakLimit / peak;
            for (int i = first; i < body.Length; i++)
            {
                body[i] *= scale;
            }
        }
    }

    // Each sample over the threshold is scaled by a raised-cosine trough of the given half width.
    private static void PeakWindow(double[] body, double threshold, int width, out int limited)
    {
        limited = 0;
        var gain = new double[body.Length];
        Array.Fill(gain, 1.0);
        for (int i = 0; i < body.Length; i++)
        {
            double magnitude = Math.Abs(body[i]);
            if (magnitude <= threshold)
            {
                continue;
            }

            limited++;
            double target = threshold / magnitude;
            for (int j = Math.Max(0, i - width); j <= Math.Min(body.Length - 1, i + width); j++)
            {
                double x = Math.Cos(Math.PI * (j - i) / (2.0 * width));
                double w = target + ((1 - target) * (1 - (x * x)));
                gain[j] = Math.Min(gain[j], w);
            }
        }

        for (int i = 0; i < body.Length; i++)
        {
            body[i] *= gain[i];
        }
    }

    /// <summary>
    /// The audio the sound card would play for a burst rendered at an extra drive and held by a method: the lead-in as it was, the body
    /// through the method and then the sound card's full scale. Nothing past the burst is touched.
    /// </summary>
    public static float[] Process(float[] audio, double extraDb, PeakMethod method, int format, int symbols, int known, out int limited)
    {
        double[] body = Driven(audio, extraDb, out int lead, out int length);
        Apply(method, body, format, symbols, known, extraDb, out limited);
        var output = new float[audio.Length];
        Array.Copy(audio, output, lead);
        for (int i = 0; i < length; i++)
        {
            output[lead + i] = (float)Math.Clamp(body[i], -1.0, 1.0);
        }

        return output;
    }

    /// <summary>Root mean square and peak of a body, and their ratio in dB.</summary>
    public static (double Rms, double Peak, double PaprDb) Levels(ReadOnlySpan<double> body)
    {
        double sum = 0;
        double peak = 0;
        for (int i = 0; i < body.Length; i++)
        {
            sum += body[i] * body[i];
            peak = Math.Max(peak, Math.Abs(body[i]));
        }

        double rms = Math.Sqrt(sum / body.Length);
        return (rms, peak, 20 * Math.Log10(peak / rms));
    }

    /// <summary>
    /// The per-carrier error of the payload against the clean burst at the same drive: the receiver's own gain on each carrier is fitted out
    /// over the payload symbols, as an equaliser would, and what is left is the error. Returns the aggregate in dB and the worst carrier.
    /// </summary>
    public static (double AggregateDb, double WorstDb) Evm(double[] clean, double[] processed, int format, int symbols, int known)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        int carriers = spec.Carriers;
        var signal = new double[symbols, carriers];
        var error = new double[symbols, carriers];
        var xRe = new double[symbols, carriers];
        var xIm = new double[symbols, carriers];
        var yRe = new double[symbols, carriers];
        var yIm = new double[symbols, carriers];

        var re = new double[Fft];
        var im = new double[Fft];
        for (int s = 0; s < symbols; s++)
        {
            int at = (known + s) * Sym + Cp;
            Array.Clear(re);
            Array.Clear(im);
            clean.AsSpan(at, Fft).CopyTo(re);
            RealFft.Forward(re, im);
            for (int c = 0; c < carriers; c++)
            {
                xRe[s, c] = re[BurstRenderer.FirstBin + c];
                xIm[s, c] = im[BurstRenderer.FirstBin + c];
            }

            Array.Clear(re);
            Array.Clear(im);
            processed.AsSpan(at, Fft).CopyTo(re);
            RealFft.Forward(re, im);
            for (int c = 0; c < carriers; c++)
            {
                yRe[s, c] = re[BurstRenderer.FirstBin + c];
                yIm[s, c] = im[BurstRenderer.FirstBin + c];
            }
        }

        double totalSignal = 0;
        double totalError = 0;
        double worst = -1000;
        for (int c = 0; c < carriers; c++)
        {
            double numRe = 0;
            double numIm = 0;
            double den = 0;
            for (int s = 0; s < symbols; s++)
            {
                numRe += (yRe[s, c] * xRe[s, c]) + (yIm[s,c] * xIm[s, c]);
                numIm += (yIm[s, c] * xRe[s, c]) - (yRe[s,c] * xIm[s, c]);
                den += (xRe[s, c] * xRe[s, c]) + (xIm[s, c] * xIm[s, c]);
            }

            double gRe = numRe / den;
            double gIm = numIm / den;
            double sig = 0;
            double err = 0;
            for (int s = 0; s < symbols; s++)
            {
                double sr = (gRe * xRe[s, c]) - (gIm * xIm[s, c]);
                double si = (gRe * xIm[s, c]) + (gIm * xRe[s, c]);
                double er = yRe[s, c] - sr;
                double ei = yIm[s, c] - si;
                sig += (sr * sr) + (si * si);
                err += (er * er) + (ei * ei);
            }

            totalSignal += sig;
            totalError += err;
            double carrierDb = 10 * Math.Log10((err + 1e-30) / (sig + 1e-30));
            worst = Math.Max(worst, carrierDb);
        }

        return (10 * Math.Log10((totalError + 1e-30) / (totalSignal + 1e-30)), worst);
    }

    /// <summary>The power outside a band, in dB below the power inside it, from a Welch average over the burst.</summary>
    public static (double AbovePayloadDb, double AboveOpeningDb) OutOfBand(double[] body, int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double payloadTop = spec.TopHz;
        double openingTop = spec.Opening switch
        {
            FormatOpening.Full => 8000,
            FormatOpening.UpTo3000Hz => 3000,
            _ => 1500,
        };
        int size = 4096;
        int hop = size / 2;
        var window = new double[size];
        for (int i = 0; i < size; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / size));
        }

        var re = new double[size];
        var im = new double[size];
        var power = new double[size / 2];
        int frames = 0;
        for (int start = 0; start + size <= body.Length; start += hop)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int i = 0; i < size; i++)
            {
                re[i] = body[start + i] * window[i];
            }

            RealFft.Forward(re, im);
            for (int k = 0; k < size / 2; k++)
            {
                power[k] += (re[k] * re[k]) + (im[k] * im[k]);
            }

            frames++;
        }

        double inBand = 0;
        double abovePayload = 0;
        double aboveOpening = 0;
        for (int k = 0; k < size / 2; k++)
        {
            double hz = k * (double)BurstRenderer.SampleRate / size;
            double p = power[k] / Math.Max(1, frames);
            if (hz <= payloadTop)
            {
                inBand += p;
            }
            else
            {
                abovePayload += p;
            }

            if (hz > openingTop)
            {
                aboveOpening += p;
            }
        }

        return (10 * Math.Log10((abovePayload + 1e-30) / (inBand + 1e-30)), 10 * Math.Log10((aboveOpening + 1e-30) / (inBand + 1e-30)));
    }

    /// <summary>
    /// The occupied radio bandwidth the burst would take on an FM transmitter whose full scale is 5.85 kHz of peak deviation, as the
    /// trial measured it: the audio integrated to phase, the complex baseband's power spectrum, and the band around the carrier that
    /// holds 99 percent of it. This is the figure #887 is about.
    /// </summary>
    public static double FmOccupiedKhz(ReadOnlySpan<double> body) => FmOccupiedKhz(body, 5850.0);

    /// <summary>The same with the transmitter's full-scale peak deviation given: the audio is the only input, so the deviation sets the phase.</summary>
    public static double FmOccupiedKhz(ReadOnlySpan<double> body, double fullScaleDeviationHz)
    {
        int size = 8192;
        int hop = size / 2;
        var re = new double[size];
        var im = new double[size];
        var window = new double[size];
        for (int i = 0; i < size; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / size));
        }

        var power = new double[size];
        var fft = new ComplexFft(size);
        double phase = 0;
        int frames = 0;
        for (int start = 0; start + size <= body.Length; start += hop)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int i = 0; i < size; i++)
            {
                phase += 2 * Math.PI * fullScaleDeviationHz * body[start + i] / BurstRenderer.SampleRate;
                re[i] = Math.Cos(phase) * window[i];
                im[i] = Math.Sin(phase) * window[i];
            }

            fft.Forward(re, im);
            for (int k = 0; k < size; k++)
            {
                power[k] += (re[k] * re[k]) + (im[k] * im[k]);
            }

            frames++;
        }

        double total = 0;
        for (int k = 0; k < size; k++)
        {
            total += power[k];
        }

        double accumulated = power[0];
        int half = 1;
        while (accumulated < 0.99 * total && half < size / 2)
        {
            accumulated += power[half] + power[size - half];
            half++;
        }

        return 2.0 * (half - 1) * BurstRenderer.SampleRate / size / 1000.0;
    }

    /// <summary>
    /// The 99 percent FM occupied bandwidth of one window of the body: <paramref name="length"/> samples from <paramref name="start"/>, with a Hann
    /// window over those samples and zero padding to a power of two. The opening is a window of this kind: the cap must hold over it as well as over
    /// the whole burst (packet-net/pdn-soundmodem#887).
    /// </summary>
    public static double FmOccupiedKhz(ReadOnlySpan<double> body, double fullScaleDeviationHz, int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        if (start + length > body.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The window runs past the end of the body.");
        }

        int size = 4096;
        while (size < length)
        {
            size <<= 1;
        }

        var re = new double[size];
        var im = new double[size];
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            phase += 2 * Math.PI * fullScaleDeviationHz * body[start + i] / BurstRenderer.SampleRate;
            double window = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / length));
            re[i] = Math.Cos(phase) * window;
            im[i] = Math.Sin(phase) * window;
        }

        new ComplexFft(size).Forward(re, im);
        double total = 0;
        for (int k = 0; k < size; k++)
        {
            total += (re[k] * re[k]) + (im[k] * im[k]);
        }

        double accumulated = (re[0] * re[0]) + (im[0] * im[0]);
        int half = 1;
        while (accumulated < 0.99 * total && half < size / 2)
        {
            accumulated += (re[half] * re[half]) + (im[half] * im[half]);
            accumulated += (re[size - half] * re[size - half]) + (im[size - half] * im[size - half]);
            half++;
        }

        return 2.0 * (half - 1) * BurstRenderer.SampleRate / size / 1000.0;
    }

    /// <summary>
    /// Decodes one rendered burst over the simulator's FM-shaped noise, from its known first sample: the header, then the payload. Returns
    /// a line with the verdict and, when it decoded, the measured per-carrier quality in thirds of the format's band and the library's margin.
    /// </summary>
    public static string Decode(float[] audio, int format, double noiseRms, int seed, AudioCurve? curve = null, AudioCurve? transmitCurve = null)
    {
        var noisy = (float[])audio.Clone();
        if (transmitCurve is not null)
        {
            // room for the filter's delay and ringing, so the end of the burst is not cut off (M0LTE.OfdmFm#151)
            Array.Resize(ref noisy, noisy.Length + CurveFilter.Taps - 1);

            transmitCurve.Build().Process(noisy);
        }

        new FmNoise(unchecked((seed * 7919) + 17), noiseRms).AddTo(noisy);
        if (curve is not null)
        {
            curve.Build().Process(noisy);
        }

        FormatSpec spec = StandardFormats.Describe(format);
        int start = BurstRenderer.DefaultLeadSamples;
        var reader = new HeaderReader();
        if (!reader.TryRead(noisy, start, spec.Opening, out BurstHeader header))
        {
            return "header-fail";
        }

        var receiver = new PayloadReceiver();
        byte[] payload = new byte[PayloadReceiver.PayloadRoom(header)];
        PayloadReceiveResult result = receiver.Receive(noisy, start, header, reader.Bits, payload);
        if (!result.Accepted || !result.CheckPassed)
        {
            return "payload-fail";
        }

        ReadOnlySpan<double> quality = receiver.Quality;
        if (quality.IsEmpty)
        {
            return "ok-no-quality";
        }

        int carriers = spec.Carriers;
        double bottom = Median(quality, 0, carriers / 3);
        double middle = Median(quality, carriers / 3, carriers - (2 * (carriers / 3)));
        double top = Median(quality, carriers - (carriers / 3), carriers / 3);
        double margin = StandardFormats.MarginDb(format, quality, spec.DriveDb);
        return string.Create(CultureInfo.InvariantCulture, $"ok q {10 * Math.Log10(Median(quality, 0, carriers)):F1} dB bottom {10 * Math.Log10(bottom):F1} mid {10 * Math.Log10(middle):F1} top {10 * Math.Log10(top):F1} margin {margin:F1} dB");
    }

    private static double Median(ReadOnlySpan<double> values, int start, int count)
    {
        double[] copy = values.Slice(start, count).ToArray();
        Array.Sort(copy);
        return copy[copy.Length / 2];
    }

    public static string F(double v, string format = "F1") => v.ToString(format, CultureInfo.InvariantCulture);
}
