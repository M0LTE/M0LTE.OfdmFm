namespace M0LTE.OfdmFm;

/// <summary>How a burst of a standard format opens (the prototype's layouts full, n3x and n1x).</summary>
public enum FormatOpening
{
    /// <summary>On the full band (all 333 carriers), with one training symbol. Formats whose top edge is above 3 kHz (last bin above 128).</summary>
    Full = 0,

    /// <summary>On the carriers up to 3000 Hz only, with a longer opening: three training symbols and two header symbols, against one of each. Top edges from 1.75 to 3 kHz (last bin 74 to 128).</summary>
    UpTo3000Hz = 1,

    /// <summary>On the carriers up to 1500 Hz only, with a longer opening: five training symbols and four header symbols, against one of each. Top edges up to 1.5 kHz (last bin 64 or lower).</summary>
    UpTo1500Hz = 2,
}

/// <summary>What a standard format number means: its low edge, top edge and rate step, and everything that follows from them.</summary>
public readonly struct FormatSpec
{
    internal FormatSpec(int number, int low, int top, int rung, int firstBin, int lastBin, double topHz, double infoBitsPerCarrier, int constellationBits, double codeRate, double driveDb, FormatOpening opening, double kbitPerSecond)
    {
        Number = number;
        Low = low;
        Top = top;
        Rung = rung;
        FirstBin = firstBin;
        LastBin = lastBin;
        TopHz = topHz;
        InfoBitsPerCarrier = infoBitsPerCarrier;
        ConstellationBits = constellationBits;
        CodeRate = codeRate;
        DriveDb = driveDb;
        Opening = opening;
        KbitPerSecond = kbitPerSecond;
    }

    /// <summary>The format number, 512 x low edge + 32 x top edge + rung.</summary>
    public int Number { get; }

    /// <summary>The low edge, 0 (the first tone) to 3.</summary>
    public int Low { get; }

    /// <summary>The top edge, 0 (widest) to 15.</summary>
    public int Top { get; }

    /// <summary>The rung (rate step), 0 (fewest bits) to 31.</summary>
    public int Rung { get; }

    /// <summary>The transform bin of the payload's first tone: 9, 13, 17 or 21. Bins are 23.4375 Hz apart.</summary>
    public int FirstBin { get; }

    /// <summary>The transform bin of the payload's last tone.</summary>
    public int LastBin { get; }

    /// <summary>The payload's first tone as an index into the 333 carriers (carrier 0 is bin 9): 0, 4, 8 or 12.</summary>
    public int FirstCarrier => FirstBin - StandardFormats.FirstToneBin;

    /// <summary>The frequency of the payload's first tone, Hz.</summary>
    public double LowHz => FirstBin * StandardFormats.BinHz;

    /// <summary>The nominal top of the payload's band, Hz: the name of the top edge. The tones themselves are defined by <see cref="LastBin"/>.</summary>
    public double TopHz { get; }

    /// <summary>The number of tones the payload uses: every bin from <see cref="FirstBin"/> to <see cref="LastBin"/>.</summary>
    public int Carriers => LastBin - FirstBin + 1;

    /// <summary>Information bits per carrier per symbol.</summary>
    public double InfoBitsPerCarrier { get; }

    /// <summary>Bits per carrier of the constellation: 1 (BPSK), 2, 4, 6, 8 or 10 (1024-QAM).</summary>
    public int ConstellationBits { get; }

    /// <summary>Information bits per coded bit.</summary>
    public double CodeRate { get; }

    /// <summary>Decibels over full drive.</summary>
    public double DriveDb { get; }

    /// <summary>How the burst opens.</summary>
    public FormatOpening Opening { get; }

    /// <summary>The payload's information rate, kbit/s.</summary>
    public double KbitPerSecond { get; }

    /// <summary>
    /// The band of the first list (revision 0), 0 (8 kHz) to 7 (1 kHz), when this format is one of its 256: low edge 0 and one of the eight tops that
    /// list had. Otherwise -1. The adaptation rules still choose only among those formats.
    /// </summary>
    internal int FirstListBand => Low == 0 ? StandardFormats.FirstListBandOfTop(Top) : -1;
}

/// <summary>
/// The list of standard formats (header version 1): a number is a low edge (top two bits), a top edge (four bits) and a
/// rung (low five), <c>512 x low + 32 x top + rung</c>, and everything else follows. The edges are defined by transform
/// bin, never by a frequency. The 256 formats with low edge 0 and one of the eight tops of the first list are bit for
/// bit that list's (the prototype's <c>formats.py</c>, <c>station.slower</c> and <c>station.rate</c>), renumbered; see
/// <c>docs/adaptation-protocol.md</c>.
/// </summary>
public static partial class StandardFormats
{
    /// <summary>Formats in the list: every 11-bit number.</summary>
    public const int Count = 2048;

    /// <summary>Rungs (rate steps) at each pair of edges.</summary>
    public const int Rungs = 32;

    /// <summary>Top edges.</summary>
    public const int Tops = 16;

    /// <summary>Low edges.</summary>
    public const int Lows = 4;

    /// <summary>The number of payload carriers on the full band.</summary>
    public const int FullBandCarriers = 333;

    /// <summary>The longest burst, in payload symbols.</summary>
    public const int MaxSymbols = 252;

    /// <summary>The most robust format: low edge 0, the 1.5 kHz top, the bottom rung. Number 416.</summary>
    public const int MostRobust = 13 * Rungs;

    /// <summary>The format of a first contact: the most robust one.</summary>
    public const int FirstContact = MostRobust;

    /// <summary>The transform bin of the first tone (carrier 0).</summary>
    internal const int FirstToneBin = 9;

    /// <summary>Hertz between transform bins: 48000 / 2048.</summary>
    internal const double BinHz = 48000.0 / 2048;

    /// <summary>The last bin of the opening on the carriers up to 3 kHz, and of the one up to 1.5 kHz.</summary>
    internal const int Opening3000LastBin = 128;
    internal const int Opening1500LastBin = 64;

    private const double SymbolSeconds = 2112.0 / 48000.0;

    // The 32 rung values, 0.2 * (9.3 / 0.2) ** (k / 31), as the prototype's repr() prints them (17 significant
    // digits at most): the same doubles, not a recomputation.
    private static readonly double[] RungEta =
    {
        0.2, 0.2263699633822193, 0.25621680160833654, 0.28999893998994236,
        0.32823524713202834, 0.3715130043701547, 0.420496925976451, 0.4759393686781249,
        0.5386918872991185, 0.6097183140110003, 0.6901095620806931, 0.7811003814896295,
        0.8840883237782245, 1.0006552074016217, 1.1325914132886605, 1.2819233837658506,
        1.450944747209431, 1.6422515464771115, 1.8587821122020838, 2.1038621933735495,
        2.3812560383760295, 2.6952242110543514, 3.050589029816223, 3.4528086348684903,
        3.9080608212049537, 4.423337924958255, 5.006554220499911, 5.666667477828302,
        6.413816547276027, 7.259477084735732, 8.21663780922844, 9.3,
    };

    // The low edges, by the bin of the first tone.
    private static readonly int[] LowFirstBin = { 9, 13, 17, 21 };

    // The top edges, by the bin of the last tone, and the frequency each is named for.
    private static readonly int[] TopLastBin = { 341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42 };
    private static readonly double[] TopNominalHz = { 8000.0, 6500.0, 5750.0, 5000.0, 4500.0, 4000.0, 3500.0, 3000.0, 2750.0, 2500.0, 2250.0, 2000.0, 1750.0, 1500.0, 1250.0, 1000.0 };

    // The tops the first list (revision 0) had, by its band: 8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz.
    private static readonly int[] FirstListTops = { 0, 1, 3, 5, 7, 11, 13, 15 };
    private static readonly int[] FirstListBandByTop = { 0, 1, -1, 2, -1, 3, -1, 4, -1, -1, -1, 5, -1, 6, -1, 7 };

    private static readonly int[] ConstellationBitCounts = { 2, 4, 6, 8, 10 };

    private static readonly FormatSpec[] Table = BuildTable();

    /// <summary>The number of the format with this low edge (0 to 3), top edge (0 to 15) and rung (0 to 31).</summary>
    public static int Number(int low, int top, int rung)
    {
        if ((uint)low >= Lows)
        {
            throw new ArgumentOutOfRangeException(nameof(low));
        }

        if ((uint)top >= Tops)
        {
            throw new ArgumentOutOfRangeException(nameof(top));
        }

        if ((uint)rung >= Rungs)
        {
            throw new ArgumentOutOfRangeException(nameof(rung));
        }

        return (512 * low) + (Rungs * top) + rung;
    }

    /// <summary>What a format number means. Throws for a number outside 0 to 2047.</summary>
    public static FormatSpec Describe(int number)
    {
        if ((uint)number >= Count)
        {
            throw new ArgumentOutOfRangeException(nameof(number));
        }

        return Table[number];
    }

    /// <summary>The top edge of a band of the first list (0 to 7).</summary>
    internal static int TopOfFirstListBand(int band) => FirstListTops[band];

    /// <summary>The band of the first list a top edge was, or -1 for a top that list did not have.</summary>
    internal static int FirstListBandOfTop(int top) => FirstListBandByTop[top];

    /// <summary>The nominal frequency a top edge is named for, Hz.</summary>
    internal static double TopHz(int top) => TopNominalHz[top];

    /// <summary>The carriers an opening uses, from the first tone: 333, 120 or 56.</summary>
    internal static int OpeningCarriers(FormatOpening opening) => opening switch
    {
        FormatOpening.Full => FullBandCarriers,
        FormatOpening.UpTo3000Hz => Opening3000LastBin - FirstToneBin + 1,
        FormatOpening.UpTo1500Hz => Opening1500LastBin - FirstToneBin + 1,
        _ => throw new ArgumentOutOfRangeException(nameof(opening)),
    };

    /// <summary>The opening a top edge has: the narrowest whose carriers reach the top's last bin.</summary>
    internal static FormatOpening OpeningOfTop(int top)
    {
        int last = TopLastBin[top];
        return last <= Opening1500LastBin ? FormatOpening.UpTo1500Hz : last <= Opening3000LastBin ? FormatOpening.UpTo3000Hz : FormatOpening.Full;
    }

    // The one table of how long each opening is, in symbols: training, then header. Everything that needs a count (the renderer, the header reader and
    // its code, airtime, buffer sizes) takes it from here, so a change is made in this one place.
    private static readonly int[] OpeningTrainingSymbols = { 1, 3, 5 };
    private static readonly int[] OpeningHeaderSymbols = { 1, 2, 4 };

    /// <summary>Training symbols an opening starts with: 1, 3 or 5.</summary>
    internal static int TrainingSymbolCount(FormatOpening opening) => (uint)opening < (uint)OpeningTrainingSymbols.Length ? OpeningTrainingSymbols[(int)opening] : throw new ArgumentOutOfRangeException(nameof(opening));

    /// <summary>Header symbols an opening has: 1, 2 or 4.</summary>
    internal static int HeaderSymbolCount(FormatOpening opening) => (uint)opening < (uint)OpeningHeaderSymbols.Length ? OpeningHeaderSymbols[(int)opening] : throw new ArgumentOutOfRangeException(nameof(opening));

    /// <summary>Coded bits an opening's header takes: two a carrier over the opening's carriers and header symbols (666, 480 or 448).</summary>
    internal static int HeaderCodedBits(FormatOpening opening) => 2 * OpeningCarriers(opening) * HeaderSymbolCount(opening);

    /// <summary>The most symbols any opening has, the most header symbols, and the most coded header bits: for buffers.</summary>
    internal static readonly int MaxOpeningSymbols = Enumerable.Range(0, 3).Max(o => OpeningTrainingSymbols[o] + OpeningHeaderSymbols[o]);
    internal static readonly int MaxHeaderSymbols = OpeningHeaderSymbols.Max();
    internal static readonly int MaxHeaderCodedBits = Enumerable.Range(0, 3).Max(o => HeaderCodedBits((FormatOpening)o));

    /// <summary>The training and header symbols the format's opening uses: the part of the burst before its payload. Internal: the cap's window check.</summary>
    internal static int OpeningSymbols(int number)
    {
        FormatOpening opening = Describe(number).Opening;
        return TrainingSymbolCount(opening) + HeaderSymbolCount(opening);
    }

    /// <summary>The information bits a burst of this format carries in this many payload symbols (the check included): the whole of 8 bits that fit.</summary>
    public static int InfoBits(int number, int payloadSymbols)
    {
        FormatSpec s = Describe(number);
        return (int)(s.InfoBitsPerCarrier * s.Carriers * payloadSymbols) / 8 * 8;
    }

    /// <summary>The format <paramref name="rungs"/> steps slower at the same edges; when the rungs run out, the most robust format unless this one is already slower than that, in which case the bottom rung at its own edges.</summary>
    public static int Slower(int number, int rungs)
    {
        if (rungs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rungs));
        }

        FormatSpec s = Describe(number);
        if (s.Rung - rungs >= 0)
        {
            return number - rungs;
        }

        return Rate(MostRobust) <= s.KbitPerSecond ? MostRobust : number - s.Rung;
    }

    /// <summary>The payload's information rate in kbit/s.</summary>
    public static double Rate(int number) => Describe(number).KbitPerSecond;

    private static FormatSpec[] BuildTable()
    {
        var table = new FormatSpec[Count];
        for (int n = 0; n < Count; n++)
        {
            int low = n / (Rungs * Tops);
            int top = n / Rungs % Tops;
            int rung = n % Rungs;
            int firstBin = LowFirstBin[low];
            int lastBin = TopLastBin[top];
            double eta = RungEta[rung];
            int carriers = lastBin - firstBin + 1;
            int bits = ConstellationFor(eta);
            double drive = eta <= 2.5 ? 6.0 : eta <= 5.0 ? 3.0 : 0.0;
            table[n] = new FormatSpec(n, low, top, rung, firstBin, lastBin, TopNominalHz[top], eta, bits, eta / bits, drive, OpeningOfTop(top), eta * carriers / SymbolSeconds / 1000);
        }

        return table;
    }

    private static int ConstellationFor(double eta)
    {
        if (eta < 0.4)
        {
            return 1;
        }

        foreach (int m in ConstellationBitCounts)
        {
            if (eta / m <= 0.8)
            {
                return m;
            }
        }

        return 10;
    }
}
