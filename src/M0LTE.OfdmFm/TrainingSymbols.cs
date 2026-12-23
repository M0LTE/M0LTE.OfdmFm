using System.Reflection;

namespace M0LTE.OfdmFm;

/// <summary>
/// The known QPSK training symbols of <c>docs/adaptation-protocol.md</c>: six rows of 333 quadrant numbers
/// (0 to 3), each drawn by <see cref="Generate"/> from its own seed. Quadrant q is the point exp(j(pi/4 + q pi/2)). An opening uses the first
/// 1, 3 or 6 rows, cut to its band; that cut is not made here.
/// </summary>
/// <remarks>
/// <para>The table is the embedded resource <c>link-training.txt</c>, parsed once on first use; a test holds it to the rule.
/// The seeds were chosen (#165) so that an opening's training reads little wider on the air, over any short stretch, than the occupied-bandwidth
/// table allows that opening.</para>
/// <para>The four points are written out as doubles: they differ from (+-a, +-a) with a = sqrt(0.5) in the last place or two, and the
/// vectors were made with these.</para>
/// </remarks>
internal static class TrainingSymbols
{
    /// <summary>Rows in the table.</summary>
    public const int Rows = 6;

    /// <summary>Carriers in a row.</summary>
    public const int Carriers = 333;

    private static readonly uint[] SeedTable = [101710, 201498, 300006, 400043, 500011, 600014];

    private static readonly AsyncLocal<byte[]?> Earlier = new();

    /// <summary>
    /// A test's seam for audio recorded from radios before the table changed: until the result is disposed, the calling flow of execution
    /// reads this table (the text of an earlier resource) in place of the library's. Not for a host.
    /// </summary>
    internal static IDisposable UseForRecordings(string table)
    {
        Earlier.Value = Parse(new StringReader(table));
        return new Restore();
    }

    private sealed class Restore : IDisposable
    {
        public void Dispose() => Earlier.Value = null;
    }

    /// <summary>The generator's starting value for each row.</summary>
    public static ReadOnlySpan<uint> RowSeeds => SeedTable;

    private static readonly double[] PointRe = [0.7071067811865476, -0.7071067811865475, -0.7071067811865477, 0.7071067811865474];
    private static readonly double[] PointIm = [0.7071067811865475, 0.7071067811865476, -0.7071067811865475, -0.7071067811865477];

    private static readonly Lazy<byte[]> Table = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Row <paramref name="row"/> (0 to 5) as 333 quadrant numbers, 0 to 3.</summary>
    public static ReadOnlySpan<byte> Quadrants(int row)
    {
        if ((uint)row >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "The table has six rows, 0 to 5.");
        }

        return (Earlier.Value ?? Table.Value).AsSpan(row * Carriers, Carriers);
    }

    /// <summary>The point of a quadrant number (0 to 3).</summary>
    public static void Point(int quadrant, out double re, out double im)
    {
        re = PointRe[quadrant];
        im = PointIm[quadrant];
    }

    /// <summary>Row <paramref name="row"/> as 333 points.</summary>
    public static void Points(int row, Span<double> re, Span<double> im)
    {
        if (re.Length != Carriers || im.Length != Carriers)
        {
            throw new ArgumentException("re and im must hold 333 values.");
        }

        ReadOnlySpan<byte> q = Quadrants(row);
        for (int c = 0; c < Carriers; c++)
        {
            re[c] = PointRe[q[c]];
            im[c] = PointIm[q[c]];
        }
    }

    /// <summary>The rule: a row of 333 quadrant numbers from a starting value of the generator <c>x = 1664525 x + 1013904223</c>, one step a tone, the top two bits of x.</summary>
    internal static void Generate(uint seed, Span<byte> row)
    {
        uint x = seed;
        for (int c = 0; c < row.Length; c++)
        {
            x = unchecked((x * 1664525u) + 1013904223u);
            row[c] = (byte)(x >> 30);
        }
    }

    private static byte[] Load()
    {
        using Stream stream = typeof(TrainingSymbols).Assembly.GetManifestResourceStream("link-training.txt")
            ?? throw new InvalidDataException("embedded table link-training.txt is missing");
        using var reader = new StreamReader(stream);
        return Parse(reader);
    }

    private static byte[] Parse(TextReader reader)
    {
        var table = new byte[Rows * Carriers];
        int row = 0;
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (row >= Rows || line.Length != Carriers)
            {
                throw new InvalidDataException("link-training.txt must hold 6 rows of 333 digits.");
            }

            for (int c = 0; c < Carriers; c++)
            {
                int d = line[c] - '0';
                if ((uint)d > 3)
                {
                    throw new InvalidDataException("link-training.txt holds a digit outside 0 to 3.");
                }

                table[row * Carriers + c] = (byte)d;
            }

            row++;
        }

        if (row != Rows)
        {
            throw new InvalidDataException("link-training.txt must hold 6 rows of 333 digits.");
        }

        return table;
    }
}
