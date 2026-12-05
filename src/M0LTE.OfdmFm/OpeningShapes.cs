namespace M0LTE.OfdmFm;

/// <summary>
/// The shape of every burst opening in one place: the top of the band its training and header symbols occupy, how many
/// training symbols it starts with, how many header symbols follow and how many carriers that band has. The renderer,
/// the header reader, the header code, the detector and the receivers all take their figures from here, so a shape
/// cannot be built one way and read another.
/// </summary>
/// <remarks>
/// <para>The three original openings are the prototype's: the full band with one training and one header symbol, the
/// carriers up to 3 kHz with three and two, and the carriers up to 1.5 kHz with six and three. #991 adds one for each
/// band that does not already end on its own top, trained and headed on the payload's own carriers and nothing above:
/// the 1 kHz band (six and three, as the 1.5 kHz opening), the 2 kHz band (three and two, as the 3 kHz opening), the
/// 4 kHz band (one and two) and the 5 and 6.5 kHz bands (one and two). The extra header symbol on the 4, 5 and 6.5 kHz
/// openings keeps their headers as redundant as the full-band one where a path is cut or drops, which the narrow header
/// alone does not: the 5 and 6.5 kHz headers were 410 and 538 coded bits against the full band's 666. The 3, 1.5 and 8 kHz
/// bands keep the openings they had.</para>
/// <para>Every opening is at most nine symbols, which is the longest the header reader's transform and the renderer's
/// buffers are made for. The enum values index the tables and the detector's channels, so they must stay dense from 0.</para>
/// </remarks>
internal static class OpeningShapes
{
    /// <summary>Openings there are, one per <see cref="FormatOpening"/> value.</summary>
    public const int Count = 8;

    /// <summary>The most training and header symbols an opening has: nine.</summary>
    public const int MaxSymbols = 9;

    /// <summary>The most coded bits a header takes: the 6.5 kHz opening's two header symbols, 1076.</summary>
    public const int MaxHeaderCodedBits = 1076;

    // In FormatOpening order: full, 3 kHz, 1.5 kHz, then #991's 1 kHz, 2 kHz, 4 kHz, 5 kHz and 6.5 kHz.
    private static readonly double[] Tops =
    [
        double.PositiveInfinity, 3000.0, 1500.0, 1000.0, 2000.0, 4000.0, 5000.0, 6500.0,
    ];

    private static readonly int[] TrainingSymbols = [1, 3, 6, 6, 3, 1, 1, 1];

    private static readonly int[] HeaderSymbols = [1, 2, 3, 3, 2, 2, 2, 2];

    private static readonly int[] CarrierCounts = BuildCarriers();

    // The opening a band keeps for an older neighbour, by band (0 is the 8 kHz band): the prototype's three shapes.
    private static readonly FormatOpening[] LegacyByBand =
    [
        FormatOpening.Full, FormatOpening.Full, FormatOpening.Full, FormatOpening.Full,
        FormatOpening.UpTo3000Hz, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1500Hz,
    ];

    // The opening a band uses towards a neighbour that has the payload-band opening, by band.
    private static readonly FormatOpening[] PayloadBandByBand =
    [
        FormatOpening.Full, FormatOpening.UpTo6500Hz, FormatOpening.UpTo5000Hz, FormatOpening.UpTo4000Hz,
        FormatOpening.UpTo3000Hz, FormatOpening.UpTo2000Hz, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1000Hz,
    ];

    /// <summary>The top of the opening's band, Hz; positive infinity for the full band.</summary>
    public static double TopHz(FormatOpening opening) => Tops[Index(opening)];

    /// <summary>Training symbols the opening starts with: 1, 3 or 6.</summary>
    public static int TrainingSymbolCount(FormatOpening opening) => TrainingSymbols[Index(opening)];

    /// <summary>Header symbols the opening has: 1, 2 or 3.</summary>
    public static int HeaderSymbolCount(FormatOpening opening) => HeaderSymbols[Index(opening)];

    /// <summary>Carriers the opening uses, from the lowest: 333, 269, 205, 162, 120, 77, 56 or 34.</summary>
    public static int Carriers(FormatOpening opening) => CarrierCounts[Index(opening)];

    /// <summary>Training and header symbols together: the opening's length in symbols.</summary>
    public static int Symbols(FormatOpening opening) => TrainingSymbolCount(opening) + HeaderSymbolCount(opening);

    /// <summary>Whether the opening is one of #991's: trained and headed on the payload's own band and nothing above.</summary>
    public static bool IsPayloadBand(FormatOpening opening) =>
        opening is FormatOpening.UpTo1000Hz or FormatOpening.UpTo2000Hz or FormatOpening.UpTo4000Hz
            or FormatOpening.UpTo5000Hz or FormatOpening.UpTo6500Hz;

    /// <summary>The opening a format's band keeps for an older neighbour: the prototype's three shapes.</summary>
    public static FormatOpening Legacy(int band) => LegacyByBand[Band(band)];

    /// <summary>The opening a format's band uses towards a neighbour with the payload-band opening.</summary>
    public static FormatOpening PayloadBand(int band) => PayloadBandByBand[Band(band)];

    /// <summary>The opening for a format's band, the payload-band one or the older one.</summary>
    public static FormatOpening For(int band, bool payloadBand) => payloadBand ? PayloadBand(band) : Legacy(band);

    private static int Index(FormatOpening opening)
    {
        if ((uint)opening >= Count)
        {
            throw new ArgumentOutOfRangeException(nameof(opening));
        }

        return (int)opening;
    }

    private static int Band(int band)
    {
        if ((uint)band >= LegacyByBand.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(band));
        }

        return band;
    }

    private static int[] BuildCarriers()
    {
        var carriers = new int[Count];
        for (int o = 0; o < Count; o++)
        {
            double top = Tops[o];
            int count = 0;
            for (int k = 0; k < BurstRenderer.Carriers; k++)
            {
                if ((BurstRenderer.FirstBin + k) * (double)BurstRenderer.SampleRate / BurstRenderer.FftSize <= top)
                {
                    count++;
                }
            }

            carriers[o] = count;
        }

        return carriers;
    }
}
