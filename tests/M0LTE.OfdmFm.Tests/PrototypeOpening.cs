using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The openings as they were before header version 1 (M0LTE.OfdmFm#158): six training and three header symbols up to 1.5 kHz, where today's has
/// four header symbols, the 51-bit header, and the training symbols used until #165. The prototype's vectors and every recording of a radio carry it. It exists only here: the
/// library has today's layout alone and takes another from a test, so this is the one place that says what "old" means.
/// </summary>
internal static class PrototypeOpening
{
    /// <summary>The prototype's openings, header and training symbols.</summary>
    public static OpeningLayout Layout { get; } = new([1, 3, 6], [1, 2, 3], version0Headers: true, EarlierTraining());

    /// <summary>Today's openings with the 51-bit header in them, to compare the two headers with all else the same.</summary>
    public static OpeningLayout OldHeaderOnly { get; } = new([1, 3, 6], [1, 2, 4], version0Headers: true);

    /// <summary>The layout a burst with this header was made in: the prototype's for a version 0 header, today's otherwise.</summary>
    public static OpeningLayout For(in BurstHeader header) => header.Version == 0 ? Layout : OpeningLayout.Current;

    private static byte[] EarlierTraining()
    {
        using var reader = new StreamReader(Path.Combine(AppContext.BaseDirectory, "Vectors", "link-training-before-165.txt"));
        return TrainingSymbols.Parse(reader);
    }
}
