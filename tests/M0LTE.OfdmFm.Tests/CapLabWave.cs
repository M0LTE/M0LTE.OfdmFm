using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The cap lab's own rendering path (#158): a burst whose payload is on any tone range, built from the same parts as
/// <see cref="BurstRenderer"/> (opening, coding, interleaving, mapping, transform, level, peak limit, and the clip filter of a
/// drive offset), so that tops and low edges the library does not have yet can be measured. For the library's own formats it gives the
/// library's samples exactly (<c>CapLabWaveTests</c>). It also builds the probe as the design on <c>docs/dev/on-air-change-158.md</c>
/// describes it. Lab code only.
/// </summary>
internal sealed class CapLabWave
{
    public const int FirstBin = BurstRenderer.FirstBin;
    public const int Carriers = BurstRenderer.Carriers;
    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>The sixteen top edges of the design: the last transform bin of each, widest first.</summary>
    public static readonly int[] TopLastBins = [341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42];

    /// <summary>The same tops as the design names them, Hz.</summary>
    public static readonly int[] TopHz = [8000, 6500, 5750, 5000, 4500, 4000, 3500, 3000, 2750, 2500, 2250, 2000, 1750, 1500, 1250, 1000];

    /// <summary>The four low edges: the first transform bin of each.</summary>
    public static readonly int[] LowFirstBins = [9, 13, 17, 21];

    /// <summary>The drives the present table has a point at: every third decibel below full drive and every decibel from 0 to 9.</summary>
    public static readonly int[] Drives = [-21, -18, -15, -12, -9, -6, -3, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

    /// <summary>Where each of the present eight bands sits among the sixteen tops.</summary>
    public static readonly int[] OldBandTop = [0, 1, 3, 5, 7, 11, 13, 15];

    private readonly PayloadCodeCache _codes = new();
    private readonly Interleaver _interleaver = new();
    private readonly double[] _fftRe = new double[Fft];
    private readonly double[] _fftIm = new double[Fft];
    private byte[] _scratch = new byte[1024];

    /// <summary>The opening a top edge uses, by the rule as it is now: up to 1.5 kHz, up to 3 kHz, else the full band.</summary>
    public static FormatOpening OpeningOf(int lastBin)
    {
        double hz = lastBin * (double)BurstRenderer.SampleRate / Fft;
        return hz <= 1500.0 ? FormatOpening.UpTo1500Hz : hz <= 3000.0 ? FormatOpening.UpTo3000Hz : FormatOpening.Full;
    }

    public static int OpeningSymbols(FormatOpening opening) => HeaderReader.TrainingSymbolCount(opening) + HeaderReader.HeaderSymbolCount(opening);

    /// <summary>
    /// The body (no lead-in) of a data burst with the payload on bins <paramref name="firstBin"/> to <paramref name="lastBin"/> at a total
    /// drive, rendered as floats and returned as doubles, which is what the lab measures. <paramref name="clipFilter"/> renders it as a station
    /// renders a drive offset above zero. <paramref name="headerFormat"/> only sets the header's bits.
    /// </summary>
    public double[] Burst(int firstBin, int lastBin, int rung, double driveDb, int symbols, int tag, int burstNumber, int headerFormat, bool clipFilter = false)
    {
        FormatSpec step = StandardFormats.Describe(rung);
        int low = firstBin - FirstBin;
        int tones = lastBin - firstBin + 1;
        FormatOpening opening = OpeningOf(lastBin);
        int known = OpeningSymbols(opening);
        int bandCarriers = HeaderReader.OpeningCarriers(opening);

        int total = known + symbols;
        var gridRe = new double[total * Carriers];
        var gridIm = new double[total * Carriers];
        var loading = new byte[Carriers];
        var headerBits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(BurstHeader.Data(1, 2, headerFormat, symbols, burstNumber), headerBits);
        BurstGrid.BuildOpening(opening, headerBits, Math.Sqrt((double)tones / bandCarriers), gridRe, gridIm, loading, new byte[666]);

        int infoBits = (int)(step.InfoBitsPerCarrier * tones * symbols) / 8 * 8;
        int codedBits = symbols * tones * step.ConstellationBits;
        var packed = new byte[200_000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(TestBurst.Datagram(tag, 30))], packed);
        length = Math.Min(length, (infoBits - 32) >> 3);
        var info = new byte[infoBits];
        PayloadCodec.Encode(packed.AsSpan(0, length), infoBits, 1, 2, burstNumber, info);
        PayloadCode code = _codes.Get(infoBits, codedBits);
        if (_scratch.Length < code.ScratchLength)
        {
            _scratch = new byte[code.ScratchLength];
        }

        var coded = new byte[codedBits];
        code.Encode(info, coded, _scratch);
        var tx = new byte[codedBits];
        _interleaver.Interleave<byte>(coded, tx);

        loading.AsSpan().Clear();
        loading.AsSpan(low, tones).Fill((byte)step.ConstellationBits);
        int perSymbol = tones * step.ConstellationBits;
        for (int s = 0; s < symbols; s++)
        {
            int at = (known + s) * Carriers;
            Constellation.MapSymbol(tx.AsSpan(s * perSymbol, perSymbol), loading, gridRe.AsSpan(at, Carriers), gridIm.AsSpan(at, Carriers));
        }

        double[] body = new double[total * Sym];
        BurstGrid.Transform(gridRe, gridIm, total, _fftRe, _fftIm, body);
        Scale(body, BurstGrid.Level(body, driveDb));
        if (clipFilter)
        {
            ClipFilter(body, total, bandCarriers);
        }

        return Output(body);
    }

    /// <summary>
    /// The probe as the design describes it: constant amplitude, quadratic phases across the tones from the first tone to
    /// <paramref name="lastBin"/>, each symbol a different cyclic shift, each tone at the power a tone of a full-band symbol has at
    /// 3 dB over full drive. The real table is not built yet: this must be measured again on it.
    /// </summary>
    public double[] Probe(int lastBin, int symbols)
    {
        int tones = lastBin - FirstBin + 1;
        var gridRe = new double[symbols * Carriers];
        var gridIm = new double[symbols * Carriers];
        for (int s = 0; s < symbols; s++)
        {
            int shift = s * 331 % Fft;
            for (int c = 0; c < tones; c++)
            {
                double phase = (Math.PI * c * c / tones) - (2 * Math.PI * (FirstBin + c) * shift / Fft);
                gridRe[(s * Carriers) + c] = Math.Cos(phase);
                gridIm[(s * Carriers) + c] = Math.Sin(phase);
            }
        }

        var body = new double[symbols * Sym];
        BurstGrid.Transform(gridRe, gridIm, symbols, _fftRe, _fftIm, body);
        Scale(body, BurstGrid.Level(body, ProbeDriveDb(tones)));
        return Output(body);
    }

    /// <summary>The total drive of a probe on this many tones: 3 dB over full drive on all 333, less on fewer.</summary>
    public static double ProbeDriveDb(int tones) => 3.0 + (10 * Math.Log10((double)tones / Carriers));

    private static void Scale(double[] body, double scale)
    {
        for (int i = 0; i < body.Length; i++)
        {
            body[i] *= scale;
        }
    }

    // As BurstRenderer's Finish and Write: the peak limit, then floats.
    private static double[] Output(double[] body)
    {
        for (int i = 0; i < body.Length; i++)
        {
            double v = body[i];
            if (Math.Abs(v) > BurstRenderer.PeakLimit)
            {
                v = v > 0 ? BurstRenderer.PeakLimit : -BurstRenderer.PeakLimit;
            }

            body[i] = (float)v;
        }

        return body;
    }

    // As BurstRenderer.ApplyClipFilter (four passes a symbol, the opening's band kept, then the peak scaled to the limit).
    private void ClipFilter(double[] body, int symbols, int bandCarriers)
    {
        for (int s = 0; s < symbols; s++)
        {
            int at = s * Sym;
            for (int iteration = 0; iteration < 4; iteration++)
            {
                for (int i = 0; i < Fft; i++)
                {
                    int j = at + Cp + i;
                    body[j] = Math.Clamp(body[j], -BurstRenderer.PeakLimit, BurstRenderer.PeakLimit);
                }

                Array.Clear(_fftRe);
                Array.Clear(_fftIm);
                body.AsSpan(at + Cp, Fft).CopyTo(_fftRe);
                RealFft.Forward(_fftRe, _fftIm);
                for (int k = 0; k < Fft; k++)
                {
                    int folded = k <= Fft / 2 ? k : Fft - k;
                    if (folded < FirstBin || folded >= FirstBin + bandCarriers)
                    {
                        _fftRe[k] = 0;
                        _fftIm[k] = 0;
                    }
                }

                RealFft.Inverse(_fftRe, _fftIm);
                _fftRe.AsSpan(0, Fft).CopyTo(body.AsSpan(at + Cp));
            }

            body.AsSpan(at + Fft, Cp).CopyTo(body.AsSpan(at));
        }

        double peak = 0;
        foreach (double v in body)
        {
            peak = Math.Max(peak, Math.Abs(v));
        }

        Scale(body, BurstRenderer.PeakLimit / peak);
    }
}
