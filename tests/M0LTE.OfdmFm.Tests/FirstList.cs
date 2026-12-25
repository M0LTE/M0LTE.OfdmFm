using System.Text.Json;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The explicit mapping between the format numbers of the first list (header version 0: 32 x band + rung, 0 to 255) and today's
/// (512 x low + 32 x top + rung). Old band b, rung r is low edge 0, the top edge that band was, rung r. The prototype's vectors and
/// every figure recorded before header version 1 name formats by the old number; they are read through this, so they stay as recorded.
/// Written out here, not taken from the library, so that a slip in the library's own tables shows.
/// </summary>
internal static class FirstList
{
    /// <summary>The old bands, widest first, and the top edge each became: 8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz.</summary>
    public static readonly int[] TopOfBand = [0, 1, 3, 5, 7, 11, 13, 15];

    /// <summary>Formats in the first list.</summary>
    public const int Count = 256;

    /// <summary>Today's number for the format the first list called <paramref name="oldNumber"/> (0 to 255).</summary>
    public static int Old(int oldNumber)
    {
        if ((uint)oldNumber >= Count)
        {
            throw new ArgumentOutOfRangeException(nameof(oldNumber));
        }

        return (32 * TopOfBand[oldNumber / 32]) + (oldNumber % 32);
    }

    /// <summary>As <see cref="Old(int)"/>, for a number that may be absent.</summary>
    public static int? Old(int? oldNumber) => oldNumber is int n ? Old(n) : null;

    /// <summary>Today's number for old band <paramref name="band"/> (0 to 7), rung <paramref name="rung"/>.</summary>
    public static int Of(int band, int rung) => Old((32 * band) + rung);

    /// <summary>The first list's number for a format of today, or -1 when the first list did not have it.</summary>
    public static int ToOld(int number)
    {
        if (number is < 0 or >= 512)
        {
            return -1;
        }

        int band = Array.IndexOf(TopOfBand, number / 32);
        return band < 0 ? -1 : (32 * band) + (number % 32);
    }

    /// <summary>Whether a format of today is one the first list had.</summary>
    public static bool Has(int number) => ToOld(number) >= 0;

    /// <summary>Every format of the first list, in today's numbers, in the first list's order.</summary>
    public static IEnumerable<int> All => Enumerable.Range(0, Count).Select(Old);

    /// <summary>The prototype's <c>recommend</c>: the fastest of the first list's formats that holds by the bits table.</summary>
    public static int Recommend(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb = 0.0, int? noFasterThan = null) =>
        StandardFormats.Recommend(quality, marginDb, heardDriveDb, noFasterThan, new StandardFormats.Choosing(FirstListOnly: true));

    /// <summary>A vector's format number, recorded in the first list's numbering, as today's.</summary>
    public static int OldFormat(this JsonElement e) => Old(e.GetInt32());

    /// <summary>A version 0 header (the retired 51-bit layout) for a format named by today's number: what the prototype's waveform vectors and the recordings carry.</summary>
    public static BurstHeader Version0(this BurstHeader header) => header with { Version = 0 };
}
