namespace M0LTE.OfdmFm;

/// <summary>How a rendered burst is held to full scale when the station drives it above its nominal root mean square level.</summary>
internal enum TransmitPeakHandling
{
    /// <summary>The prototype's rendering: scale to the format's drive, clip at the peak limit. What every burst did before the crest-factor work.</summary>
    None,

    /// <summary>The whole burst, opening included, is driven further and clipped and filtered to the opening's band, so no new spectrum.</summary>
    ClipFilterAll,
}

/// <summary>
/// Turns a burst header and a payload into audio samples: the transmit side of the adaptive OFDM-FM modem, from the
/// header and payload bytes to 48 kHz floats. Pinned to the prototype (<c>modem.waveform</c> and <c>modem.report_wave</c>)
/// and to <c>docs/adaptation-protocol.md</c>.
/// </summary>
/// <remarks>
/// <para>A burst is a lead-in of silence, an opening (training symbols on the opening's carriers, then the header's
/// symbols, both at the level gain of a data burst), the payload symbols, each symbol an inverse transform with a
/// 64-sample cyclic prefix; the body is then scaled to a root mean square level for the drive and clipped at the peak
/// limit. A data burst scales by <c>RmsFull * 10^(drive/20) / rms</c> in one multiply; a report scales by
/// <c>(RmsFull / rms) * 10^(drive/20)</c> in two (the prototype's order for each) and has no level gain.</para>
/// <para>One instance per transmitter; not thread-safe. Every buffer for the longest burst is allocated by the
/// constructor, so a render allocates nothing once the code plans for its shape are cached (the first burst of a
/// new shape builds them). Arithmetic is in double; the output is converted to float last.</para>
/// </remarks>
public sealed class BurstRenderer
{
    /// <summary>The sample rate of the audio, in hertz.</summary>
    public const int SampleRate = 48000;

    /// <summary>Samples in a symbol's inverse transform.</summary>
    internal const int FftSize = 2048;

    /// <summary>Samples of cyclic prefix before each symbol.</summary>
    internal const int CyclicPrefix = 64;

    /// <summary>Samples in a symbol with its prefix.</summary>
    public const int SymbolSamples = FftSize + CyclicPrefix;

    /// <summary>The bin of the first carrier.</summary>
    internal const int FirstBin = 9;

    /// <summary>Carriers in a symbol (all of them on the full band).</summary>
    public const int Carriers = StandardFormats.FullBandCarriers;

    /// <summary>The prototype's lead-in: two symbols of silence.</summary>
    public const int DefaultLeadSamples = 2 * SymbolSamples;

    /// <summary>The root mean square level of a burst at full drive: -12.8 dB.</summary>
    internal static readonly double RmsFull = Math.Pow(10, -12.8 / 20);

    /// <summary>Samples are held to plus or minus this.</summary>
    internal const double PeakLimit = 0.95;

    private int _lead;
    private readonly double[] _gridRe;
    private readonly double[] _gridIm;
    private readonly double[] _fftRe = new double[FftSize];
    private readonly double[] _fftIm = new double[FftSize];
    private readonly double[] _body;
    private readonly byte[] _info;
    private readonly byte[] _coded;
    private readonly byte[] _tx;
    private readonly byte[] _loading = new byte[Carriers];
    private readonly byte[] _headerBits = new byte[BurstHeaderCodec.HeaderBits];
    private readonly byte[] _headerCoded = new byte[StandardFormats.MaxHeaderCodedBits];
    private readonly Interleaver _interleaver = new();
    private readonly PayloadCodeCache _codes = new();
    private byte[] _scratch = new byte[1024];
    private int _gridSymbols;
    private int _headerBitCount = BurstHeaderCodec.HeaderBits;

    /// <summary>
    /// How the openings it sends divide: the one on the air unless a test sets another. A version 0 header is refused unless the layout has them.
    /// </summary>
    internal OpeningLayout Layout { get; set; } = OpeningLayout.Current;

    /// <summary>Makes a renderer, with every buffer for the longest burst.</summary>
    /// <param name="leadSamples">Samples of silence before the burst; at least 0.</param>
    public BurstRenderer(int leadSamples = DefaultLeadSamples)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leadSamples);
        _lead = leadSamples;
        int maxSymbols = StandardFormats.MaxOpeningSymbols + StandardFormats.MaxSymbols;
        _gridRe = new double[maxSymbols * Carriers];
        _gridIm = new double[maxSymbols * Carriers];
        _body = new double[maxSymbols * SymbolSamples];
        int info = 0;
        int coded = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec s = StandardFormats.Describe(n);
            info = Math.Max(info, StandardFormats.InfoBits(n, StandardFormats.MaxSymbols));
            coded = Math.Max(coded, s.Carriers * s.ConstellationBits * StandardFormats.MaxSymbols);
        }

        _info = new byte[info];
        _coded = new byte[coded];
        _tx = new byte[coded];
    }

    /// <summary>The samples of silence before every burst. The station sets it before each burst: the lead it has learned for the station the burst is for, or the default (packet-net/pdn-soundmodem#890).</summary>
    public int LeadSamples
    {
        get => _lead;
        internal set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _lead = value;
        }
    }

    /// <summary>How many samples the peak limit touched in the last burst: those whose size was over the limit before it acted. Zero before the first burst.</summary>
    public int LimitedSamples { get; private set; }

    /// <summary>
    /// Extra decibels over the format's own drive, for tests of peak handling: 0 is the format's drive, negative gives a reference with
    /// headroom (which the peak limit then leaves alone). The peak limit still acts at <see cref="PeakLimit"/>.
    /// </summary>
    internal double ExtraDriveDb { get; set; }

    /// <summary>
    /// The drive offset of this burst over its format's own drive, in decibels: the Tune item's advice or a trial. Above zero the
    /// burst is rendered with <see cref="TransmitPeakHandling.ClipFilterAll"/>, the peak lab's method, on its opening and payload
    /// alike; zero is the rendering every burst had before the adaptive drive work. Negative values are not used.
    /// </summary>
    internal double DriveOffsetDb { get; set; }

    /// <summary>How the station holds the peaks of a burst rendered above its nominal level. None is the prototype's rendering.</summary>
    internal TransmitPeakHandling PeakHandling { get; set; }

    /// <summary>The extra drive <see cref="PeakHandling"/> adds by itself, for the crest-factor experiments: 2 dB, the lab's method. A station using the adaptive drive sets it to 0 and gives the offset in <see cref="DriveOffsetDb"/>.</summary>
    internal double PeakHandlingExtraDb { get; set; } = PeakHandlingDriveDb;

    /// <summary>
    /// The most the total drive of a burst may be, in decibels over full drive, or null for no limit: the occupied-bandwidth cap's per-band
    /// limit. A burst's own drive (with any extra) is held to it; nothing is ever driven harder than its format.
    /// </summary>
    internal double? MaxDriveDb { get; set; }

    /// <summary>The drive the last burst was rendered at after the cap, in decibels over full drive.</summary>
    internal double LastDriveDb { get; private set; }

    /// <summary>The extra drive the crest-factor work adds, in decibels over the format's own drive: where the ladder ceilings stop gaining and the occupied band still fits a 12.5 kHz channel.</summary>
    internal const double PeakHandlingDriveDb = 2.0;

    /// <summary>Clip and filter passes over each symbol.</summary>
    private const int PeakHandlingIterations = 4;

    /// <summary>The samples a data burst of this format and length takes, lead-in included, and the probe behind it when <paramref name="probe"/> says there is one.</summary>
    public int SamplesFor(int format, int payloadSymbols, bool probe = false)
    {
        OpeningShape shape = ShapeOf(StandardFormats.Describe(format).Opening);
        return _lead + ((shape.Training + shape.HeaderSymbols + payloadSymbols) * SymbolSamples) + ProbeSamples(probe);
    }

    /// <summary>The samples a report of this opening takes, lead-in included, and the probe behind it when <paramref name="probe"/> says there is one.</summary>
    public int ReportSamples(FormatOpening opening, bool probe = false)
    {
        OpeningShape shape = ShapeOf(opening);
        return _lead + ((shape.Training + shape.HeaderSymbols) * SymbolSamples) + ProbeSamples(probe);
    }

    /// <summary>The samples a probe takes behind a burst whose header says one follows, or none.</summary>
    internal static int ProbeSamples(bool probe) => probe ? ProbeRenderer.Samples(ProbeRenderer.Symbols) : 0;

    /// <summary>The tones a probe is sent on, from the first: every one unless the station's cap permits fewer.</summary>
    internal int ProbeTones { get; set; } = Carriers;

    private float[] _probe = [];
    private int _probeTones;

    // The probe goes straight after the burst's last symbol, at its own fixed level: the burst's drive and its peak limit have nothing to do with it.
    private int WithProbe(in BurstHeader header, int written, Span<float> samples)
    {
        if (!header.ProbeFollows)
        {
            return written;
        }

        if (_probeTones != ProbeTones)
        {
            _probe = new float[ProbeRenderer.Samples(ProbeRenderer.Symbols)];
            ProbeRenderer.Render(ProbeRenderer.Symbols, ProbeTones, _probe);
            _probeTones = ProbeTones;
        }

        _probe.CopyTo(samples[written..]);
        return written + _probe.Length;
    }

    /// <summary>The samples a sounding of this many ladder steps takes, lead-in included.</summary>
    public int SoundingSamples(int steps) => _lead + Layout.OpeningSamples(FormatOpening.UpTo1500Hz) + Sounding.ToneSamples(steps);

    /// <summary>
    /// Renders a sounding: the ordinary opening and header of <paramref name="header"/>'s format (which must be the
    /// first-contact format), at the format's drive or what the cap leaves of it, then the stepped tone and multitone of <see cref="Sounding"/>. The
    /// header's burst number is the number of ladder steps.
    /// </summary>
    /// <returns>The samples written: <see cref="SoundingSamples"/>.</returns>
    /// <exception cref="ArgumentException">The header is not a version 1 sounding at the first-contact format, or the span is too small.</exception>
    public int RenderSounding(in BurstHeader header, Span<float> samples)
    {
        if (header.Kind != BurstKind.Sounding || header.ProbeFollows || !Renders(header))
        {
            throw new ArgumentException("A sounding needs a version 1 sounding header.", nameof(header));
        }

        if (header.Format != StandardFormats.FirstContact)
        {
            throw new ArgumentException("A sounding uses the first-contact format and its opening.", nameof(header));
        }

        int steps = header.BurstNumber;
        Sounding.ValidateSteps(steps);
        int total = SoundingSamples(steps);
        if (samples.Length < total)
        {
            throw new ArgumentException($"Need room for {total} samples.", nameof(samples));
        }

        _headerBitCount = BurstHeaderCodec.WriteAny(header, _headerBits);
        FormatSpec spec = StandardFormats.Describe(header.Format);
        OpeningShape shape = ShapeOf(spec.Opening);
        BuildOpening(spec.Opening, 1.0);
        _gridSymbols = shape.Training + shape.HeaderSymbols;
        Span<double> body = Transform();
        double drive = Math.Min(spec.DriveDb + ExtraDriveDb, MaxDriveDb ?? double.PositiveInfinity);
        LastDriveDb = drive;
        double scale = BurstGrid.Level(body, drive);
        for (int i = 0; i < body.Length; i++)
        {
            body[i] *= scale;
        }

        int toneSamples = Sounding.ToneSamples(steps);
        Span<double> tone = _body.AsSpan(body.Length, toneSamples);
        Sounding.WriteTone(tone, steps);

        // The opening and header are held to full scale exactly as a data burst's are; the tone is below the limit.
        int written = Finish(body, samples);
        Span<float> output = samples.Slice(written, toneSamples);
        for (int i = 0; i < toneSamples; i++)
        {
            output[i] = (float)tone[i];
        }

        return total;
    }

    /// <summary>The symbols of the last burst's grid (opening and payload), for tests.</summary>
    internal int GridSymbols => _gridSymbols;

    /// <summary>The last burst's carriers before the inverse transform, real parts, symbol by symbol (333 each), for tests.</summary>
    internal ReadOnlySpan<double> GridReal => _gridRe.AsSpan(0, _gridSymbols * Carriers);

    /// <summary>The last burst's carriers before the inverse transform, imaginary parts, for tests.</summary>
    internal ReadOnlySpan<double> GridImaginary => _gridIm.AsSpan(0, _gridSymbols * Carriers);

    /// <summary>
    /// Renders a burst with a payload: a data burst, or an identification burst (burst type 2: the same path, scrambled and checked in the same way, only the header's type differs). The header names the format, the length in payload symbols, sender, destination and burst
    /// number; <paramref name="payload"/> is the packed payload (see <see cref="PayloadCodec.Pack(PayloadPrelude?, ReadOnlySpan{ReadOnlyMemory{byte}}, Span{byte})"/>), at most
    /// <see cref="PayloadCodec.Capacity(int, int)"/> bytes. The drive is the format's.
    /// </summary>
    /// <returns>The samples written: <see cref="SamplesFor"/>.</returns>
    public int RenderData(in BurstHeader header, ReadOnlySpan<byte> payload, Span<float> samples)
    {
        if (header.Kind is not (BurstKind.Data or BurstKind.Identification) || !Renders(header) || header.PayloadSymbols <= 0)
        {
            throw new ArgumentException("A burst with a payload needs a version 1 data or identification header with payload symbols.", nameof(header));
        }

        if (header.Kind == BurstKind.Identification && header.Destination != 0)
        {
            throw new ArgumentException("An identification burst is for everyone: destination 0.", nameof(header));
        }

        int symbols = header.PayloadSymbols;
        FormatSpec spec = StandardFormats.Describe(header.Format);
        int total = SamplesFor(header.Format, symbols, header.ProbeFollows);
        if (samples.Length < total)
        {
            throw new ArgumentException($"Need room for {total} samples.", nameof(samples));
        }

        int infoBits = StandardFormats.InfoBits(header.Format, symbols);
        if (payload.Length > PayloadCodec.Capacity(header.Format, symbols))
        {
            throw new ArgumentException("The payload does not fit the burst.", nameof(payload));
        }

        _headerBitCount = BurstHeaderCodec.WriteAny(header, _headerBits);
        OpeningShape shape = ShapeOf(spec.Opening);
        int known = shape.Training + shape.HeaderSymbols;
        double gain = Math.Sqrt((double)spec.Carriers / shape.BandCarriers);
        BuildOpening(spec.Opening, gain);

        int perSymbol = spec.Carriers * spec.ConstellationBits;
        int codedBits = symbols * perSymbol;
        Span<byte> info = _info.AsSpan(0, infoBits);
        PayloadCodec.Encode(payload, infoBits, header.Sender, header.Destination, header.BurstNumber, info);
        PayloadCode code = _codes.Get(infoBits, codedBits);
        if (_scratch.Length < code.ScratchLength)
        {
            _scratch = new byte[code.ScratchLength];
        }

        Span<byte> coded = _coded.AsSpan(0, codedBits);
        code.Encode(info, coded, _scratch);
        Span<byte> tx = _tx.AsSpan(0, codedBits);
        _interleaver.Interleave<byte>(coded, tx);

        _loading.AsSpan().Clear();
        _loading.AsSpan(spec.FirstCarrier, spec.Carriers).Fill((byte)spec.ConstellationBits);
        for (int s = 0; s < symbols; s++)
        {
            int at = (known + s) * Carriers;
            Constellation.MapSymbol(tx.Slice(s * perSymbol, perSymbol), _loading, _gridRe.AsSpan(at, Carriers), _gridIm.AsSpan(at, Carriers));
        }

        _gridSymbols = known + symbols;
        Span<double> body = Transform();
        double adaptive = header.Kind == BurstKind.Data ? DriveOffsetDb : 0;
        double extra = ExtraDriveDb + adaptive;
        TransmitPeakHandling handling = PeakHandling;
        if (handling != TransmitPeakHandling.None)
        {
            extra += PeakHandlingExtraDb;
        }
        else if (adaptive > 0)
        {
            handling = TransmitPeakHandling.ClipFilterAll;
        }

        double drive = spec.DriveDb + extra;
        if (MaxDriveDb is double maxDrive && drive > maxDrive)
        {
            // The clip filter ends by scaling the burst's peak to the limit, whatever drive it was given, so a burst held below what it asked for is rendered without it.
            drive = maxDrive;
            handling = TransmitPeakHandling.None;
        }

        LastDriveDb = drive;
        double scale = BurstGrid.Level(body, drive);
        for (int i = 0; i < body.Length; i++)
        {
            body[i] *= scale;
        }

        if (handling == TransmitPeakHandling.None)
        {
            return WithProbe(header, Finish(body, samples), samples);
        }

        ApplyClipFilter(body, shape.BandCarriers, MaxDriveDb is null ? double.PositiveInfinity : RmsFull * Math.Pow(10, drive / 20), out int limited);
        LimitedSamples = limited;
        return WithProbe(header, Write(body, samples), samples);
    }

    /// <summary>
    /// Renders a report: the opening's training and a header, no payload, at <paramref name="driveDb"/> over full drive.
    /// Unlike a data burst it has no level gain, and scales to the level in two steps.
    /// </summary>
    /// <returns>The samples written: <see cref="ReportSamples"/>.</returns>
    public int RenderReport(in BurstHeader report, FormatOpening opening, double driveDb, Span<float> samples)
    {
        if (report.Kind != BurstKind.Report || !Renders(report))
        {
            throw new ArgumentException("A report needs a version 1 report header.", nameof(report));
        }

        int total = ReportSamples(opening, report.ProbeFollows);
        if (samples.Length < total)
        {
            throw new ArgumentException($"Need room for {total} samples.", nameof(samples));
        }

        _headerBitCount = BurstHeaderCodec.WriteAny(report, _headerBits);
        BuildOpening(opening, 1.0);
        OpeningShape reportShape = ShapeOf(opening);
        _gridSymbols = reportShape.Training + reportShape.HeaderSymbols;
        Span<double> body = Transform();
        double level = RmsFull / Math.Sqrt(BurstGrid.SumOfSquares(body) / body.Length);
        double totalDrive = driveDb + ExtraDriveDb;
        if (MaxDriveDb is double maxDrive)
        {
            totalDrive = Math.Min(totalDrive, maxDrive);
        }

        LastDriveDb = totalDrive;
        double drive = Math.Pow(10, totalDrive / 20);
        for (int i = 0; i < body.Length; i++)
        {
            body[i] = body[i] * level * drive;
        }

        return WithProbe(report, Finish(body, samples), samples);
    }

    private OpeningShape ShapeOf(FormatOpening opening)
    {
        if ((uint)opening > (uint)FormatOpening.UpTo1500Hz)
        {
            throw new ArgumentOutOfRangeException(nameof(opening));
        }

        return new OpeningShape(Layout.TrainingSymbols(opening), Layout.HeaderSymbols(opening), StandardFormats.OpeningCarriers(opening));
    }

    // The opening's grid, from the header's bits, times gain (see BurstGrid).
    private void BuildOpening(FormatOpening opening, double gain) =>
        BurstGrid.BuildOpening(Layout, opening, _headerBits.AsSpan(0, _headerBitCount), gain, _gridRe, _gridIm, _loading, _headerCoded);

    // Version 1, or version 0 when a test's layout has them.
    private bool Renders(in BurstHeader header) => header.Version == BurstHeader.CurrentVersion || (Layout.Version0Headers && header.Version == 0);

    // The grid's symbols as the body (see BurstGrid).
    private Span<double> Transform() => BurstGrid.Transform(_gridRe, _gridIm, _gridSymbols, _fftRe, _fftIm, _body);

    // Holds each symbol to the band's carriers after clipping, and copies the filtered tail into the cyclic prefix.
    // The clip is at the peak limit, the filter keeps only the bins the opening already occupies, and the processed part is finally
    // scaled to the peak limit, so the burst's spectrum is the one it had and its average level is what the peaks allow. Under a cap it is never scaled past
    // the level its drive names: a short burst whose peaks come out low would otherwise end louder, and wider, than the cap allowed for (M0LTE.OfdmFm#160).
    private void ApplyClipFilter(Span<double> body, int bandCarriers, double mostRms, out int limited)
    {
        limited = 0;
        int symbols = _gridSymbols;
        for (int s = 0; s < symbols; s++)
        {
            int at = s * SymbolSamples;
            for (int iteration = 0; iteration < PeakHandlingIterations; iteration++)
            {
                for (int i = 0; i < FftSize; i++)
                {
                    int j = at + CyclicPrefix + i;
                    double v = body[j];
                    if (v > PeakLimit)
                    {
                        body[j] = PeakLimit;
                        if (iteration == 0)
                        {
                            limited++;
                        }
                    }
                    else if (v < -PeakLimit)
                    {
                        body[j] = -PeakLimit;
                        if (iteration == 0)
                        {
                            limited++;
                        }
                    }
                }

                Array.Clear(_fftRe);
                Array.Clear(_fftIm);
                body.Slice(at + CyclicPrefix, FftSize).CopyTo(_fftRe);
                RealFft.Forward(_fftRe, _fftIm);
                for (int k = 0; k < FftSize; k++)
                {
                    int folded = k <= FftSize / 2 ? k : FftSize - k;
                    if (folded < FirstBin || folded >= FirstBin + bandCarriers)
                    {
                        _fftRe[k] = 0;
                        _fftIm[k] = 0;
                    }
                }

                RealFft.Inverse(_fftRe, _fftIm);
                for (int i = 0; i < FftSize; i++)
                {
                    body[at + CyclicPrefix + i] = _fftRe[i];
                }
            }

            for (int i = 0; i < CyclicPrefix; i++)
            {
                body[at + i] = body[at + CyclicPrefix + FftSize - CyclicPrefix + i];
            }
        }

        double peak = 0;
        for (int i = 0; i < body.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(body[i]));
        }

        if (peak > 0)
        {
            double scale = Math.Min(PeakLimit / peak, mostRms / Math.Sqrt(BurstGrid.SumOfSquares(body) / body.Length));
            for (int i = 0; i < body.Length; i++)
            {
                body[i] *= scale;
            }
        }
    }

    // Writes the lead-in and the body as floats.
    private int Write(Span<double> body, Span<float> samples)
    {
        samples[.._lead].Clear();
        Span<float> o = samples.Slice(_lead, body.Length);
        for (int i = 0; i < body.Length; i++)
        {
            o[i] = (float)body[i];
        }

        return _lead + body.Length;
    }

    // Counts what the limit touches, clips, and writes the lead-in and the body as floats.
    private int Finish(Span<double> body, Span<float> samples)
    {
        int limited = 0;
        for (int i = 0; i < body.Length; i++)
        {
            double v = body[i];
            if (Math.Abs(v) > PeakLimit)
            {
                limited++;
                v = v > 0 ? PeakLimit : -PeakLimit;
                body[i] = v;
            }
        }

        LimitedSamples = limited;
        return Write(body, samples);
    }

    private readonly record struct OpeningShape(int Training, int HeaderSymbols, int BandCarriers);
}
