namespace M0LTE.OfdmFm;

/// <summary>
/// How each of the three openings divides into training and header symbols, what training it carries and which header layout follows: what the
/// transmitter and every stage of the receiver that tells training from header must agree on.
/// </summary>
/// <remarks>
/// The library has one layout, <see cref="Current"/>, and everything uses it unless told otherwise. Another can only be built and handed over by
/// a test, for the prototype's vectors and for recordings of radios made before an opening changed; nothing heard on the air selects one. An
/// opening's carriers are the same in every layout; its length need not be, so whatever works on a burst takes the length from the layout. Buffers
/// are sized for <see cref="Current"/>, which no layout may exceed.
/// </remarks>
internal sealed class OpeningLayout
{
    private readonly int[] _training;
    private readonly int[] _header;
    private readonly byte[]? _table;

    /// <summary>A layout of the test's own. Counts are for the full band, up to 3 kHz and up to 1.5 kHz, in that order.</summary>
    /// <param name="training">Training symbols of each opening.</param>
    /// <param name="header">Header symbols of each opening.</param>
    /// <param name="version0Headers">Whether the headers are the retired version 0 (51 bits).</param>
    /// <param name="trainingTable">The training rows, 333 quadrant numbers each, or null for the library's.</param>
    internal OpeningLayout(ReadOnlySpan<int> training, ReadOnlySpan<int> header, bool version0Headers = false, byte[]? trainingTable = null)
    {
        for (int o = 0; o < 3; o++)
        {
            var opening = (FormatOpening)o;
            if (training[o] < 1 || header[o] < 1 || training[o] + header[o] > StandardFormats.TrainingSymbolCount(opening) + StandardFormats.HeaderSymbolCount(opening)
                || header[o] > StandardFormats.MaxHeaderSymbols)
            {
                throw new ArgumentException($"The {opening} opening may not be longer than today's.");
            }
        }

        _training = training[..3].ToArray();
        _header = header[..3].ToArray();
        Version0Headers = version0Headers;
        _table = trainingTable;
    }

    /// <summary>The layout on the air: the counts of <see cref="StandardFormats"/>, version 1 headers and the library's training.</summary>
    public static OpeningLayout Current { get; } = new(
        [StandardFormats.TrainingSymbolCount(FormatOpening.Full), StandardFormats.TrainingSymbolCount(FormatOpening.UpTo3000Hz), StandardFormats.TrainingSymbolCount(FormatOpening.UpTo1500Hz)],
        [StandardFormats.HeaderSymbolCount(FormatOpening.Full), StandardFormats.HeaderSymbolCount(FormatOpening.UpTo3000Hz), StandardFormats.HeaderSymbolCount(FormatOpening.UpTo1500Hz)]);

    /// <summary>Whether bursts carry the retired version 0 header.</summary>
    public bool Version0Headers { get; }

    /// <summary>Training symbols an opening starts with.</summary>
    public int TrainingSymbols(FormatOpening opening) => _training[(int)opening];

    /// <summary>Header symbols an opening has.</summary>
    public int HeaderSymbols(FormatOpening opening) => _header[(int)opening];

    /// <summary>Symbols an opening has: training and header.</summary>
    public int OpeningSymbols(FormatOpening opening) => _training[(int)opening] + _header[(int)opening];

    /// <summary>Samples an opening takes, from its first training sample.</summary>
    public int OpeningSamples(FormatOpening opening) => OpeningSymbols(opening) * BurstRenderer.SymbolSamples;

    /// <summary>Coded bits an opening's header takes: two a carrier over its header symbols.</summary>
    public int HeaderCodedBits(FormatOpening opening) => 2 * StandardFormats.OpeningCarriers(opening) * _header[(int)opening];

    /// <summary>Training row <paramref name="row"/> as 333 quadrant numbers.</summary>
    public ReadOnlySpan<byte> Quadrants(int row) =>
        _table is null ? M0LTE.OfdmFm.TrainingSymbols.Quadrants(row) : _table.AsSpan(row * M0LTE.OfdmFm.TrainingSymbols.Carriers, M0LTE.OfdmFm.TrainingSymbols.Carriers);
}
