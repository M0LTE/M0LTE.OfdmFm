namespace M0LTE.OfdmFm;

/// <summary>
/// Renders a probe (M0LTE.OfdmFm#158, part 2): P symbols of <see cref="ProbeSymbols"/> on the sender's first so many tones,
/// each an inverse transform behind its last 64 samples, as every other symbol is.
/// </summary>
/// <remarks>
/// The level is fixed and does not follow the burst it is sent after: each tone has the power a tone of a full-band symbol has
/// at <see cref="LevelDb"/> over full drive, whatever the number of tones. So a probe on fewer tones has less power in all, and
/// its peak, which the sweep sets, stays where the full band's is. Nothing here limits or clips: the tests prove the peak is
/// under <see cref="BurstRenderer.PeakLimit"/> for every width, and a table that broke that would fail them.
/// </remarks>
internal static class ProbeRenderer
{
    /// <summary>
    /// The symbols in a probe. Settled by measurement from 2, 4 and 6 (the probe bench in the tests): six gave the steadiest figures and edges, and the longer probe is
    /// also the narrower on the air over short windows. Nothing in the station sends a probe yet.
    /// </summary>
    public const int Symbols = 6;

    /// <summary>The probe's level: decibels over full drive that a full-band probe has.</summary>
    public const double LevelDb = 3.0;

    /// <summary>
    /// The size of each tone's bin before the inverse transform. A symbol of 333 such tones has a root mean square of the full-drive
    /// level times <see cref="LevelDb"/> over its 2048 samples: the transform divides by 2048 and each tone is two bins, so the mean
    /// square is 2 * 333 * (size / 2048)^2.
    /// </summary>
    internal static readonly double ToneSize = BurstRenderer.RmsFull * Math.Pow(10, LevelDb / 20) * BurstRenderer.FftSize / Math.Sqrt(2.0 * BurstRenderer.Carriers);

    /// <summary>The samples a probe of this many symbols takes.</summary>
    public static int Samples(int symbols) => symbols * BurstRenderer.SymbolSamples;

    /// <summary>The root mean square level, in decibels over full drive, of a probe on this many tones.</summary>
    public static double TotalDriveDb(int tones) => LevelDb + (10 * Math.Log10((double)tones / BurstRenderer.Carriers));

    /// <summary>
    /// Renders the first <paramref name="symbols"/> rows of the table on tones 0 to <paramref name="tones"/> - 1 into
    /// <paramref name="samples"/>, which must hold <see cref="Samples"/>. Returns the samples written.
    /// </summary>
    public static int Render(int symbols, int tones, Span<float> samples)
    {
        if (symbols < 1 || symbols > ProbeSymbols.Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(symbols), symbols, "A probe has 1 to 6 symbols.");
        }

        var phases = new short[symbols * ProbeSymbols.Carriers];
        for (int s = 0; s < symbols; s++)
        {
            ProbeSymbols.Phases(s).CopyTo(phases.AsSpan(s * ProbeSymbols.Carriers));
        }

        var body = new double[Samples(symbols)];
        Render(phases, symbols, tones, body);
        int n = body.Length;
        if (samples.Length < n)
        {
            throw new ArgumentException($"Need room for {n} samples.", nameof(samples));
        }

        for (int i = 0; i < n; i++)
        {
            samples[i] = (float)body[i];
        }

        return n;
    }

    /// <summary>The same for any table of phases (rows of 333, in 4096ths of a turn), in double: what the table's search and tests use.</summary>
    internal static void Render(ReadOnlySpan<short> phases, int symbols, int tones, Span<double> body)
    {
        if (tones < 1 || tones > BurstRenderer.Carriers)
        {
            throw new ArgumentOutOfRangeException(nameof(tones), tones, "A probe has 1 to 333 tones.");
        }

        if (phases.Length < symbols * ProbeSymbols.Carriers || body.Length < Samples(symbols))
        {
            throw new ArgumentException("The table or the body is too small.");
        }

        var re = new double[BurstRenderer.FftSize];
        var im = new double[BurstRenderer.FftSize];
        for (int s = 0; s < symbols; s++)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int c = 0; c < tones; c++)
            {
                double th = 2 * Math.PI * phases[(s * ProbeSymbols.Carriers) + c] / ProbeSymbols.Steps;
                double pr = ToneSize * Math.Cos(th);
                double pi = ToneSize * Math.Sin(th);
                int k = BurstRenderer.FirstBin + c;
                re[k] = pr;
                im[k] = pi;
                re[BurstRenderer.FftSize - k] = pr;
                im[BurstRenderer.FftSize - k] = -pi;
            }

            RealFft.Inverse(re, im);
            int o = s * BurstRenderer.SymbolSamples;
            re.AsSpan(BurstRenderer.FftSize - BurstRenderer.CyclicPrefix, BurstRenderer.CyclicPrefix).CopyTo(body.Slice(o, BurstRenderer.CyclicPrefix));
            re.CopyTo(body.Slice(o + BurstRenderer.CyclicPrefix, BurstRenderer.FftSize));
        }
    }
}
