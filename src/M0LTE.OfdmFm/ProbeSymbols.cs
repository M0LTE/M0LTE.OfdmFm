using System.Reflection;

namespace M0LTE.OfdmFm;

/// <summary>
/// The probe's symbols (M0LTE.OfdmFm#158, part 2): six rows of 333 phases, constant amplitude, each phase one of the four the training has (an odd eighth of a turn),
/// drawn at random. A probe is the six rows, cut to the tones the sender uses; that cut is not made here.
/// </summary>
/// <remarks>
/// <para>The table is the embedded resource <c>link-probe.txt</c>: each phase a whole number of 4096ths of a turn, three hexadecimal digits (200, 600, a00 or e00).
/// The file is the definition. It was made by a rule that any implementation can repeat, and a test holds the file to it: row s is drawn from the 32-bit generator
/// <c>x = 1664525 x + 1013904223</c> started at <see cref="RowSeeds"/>[s]; each step gives one tone, whose phase is the top two bits of x as quarter turns plus an eighth.</para>
/// <para>The rows were chosen (the probe table lab in the tests) for the lowest crest factor at every one of the sixteen widths a sender may probe, and among
/// those for the least occupied bandwidth over short windows at narrow widths and full, with the correlation against every opening's training held under 0.17. Random
/// phases rather than a sweep because a sweep, though its full-band peak is lower, is wider on the air over short windows and has a high crest when cut narrow.</para>
/// </remarks>
internal static class ProbeSymbols
{
    /// <summary>Rows in the table: the symbols of a probe.</summary>
    public const int Rows = 6;

    /// <summary>Tones in a row.</summary>
    public const int Carriers = 333;

    /// <summary>Phase steps in a turn.</summary>
    public const int Steps = 4096;

    private static readonly uint[] SeedTable = [179302, 148534, 145459, 136927, 44876, 131877];

    private static readonly Lazy<short[]> Table = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly double[] StepRe = BuildSteps(false);
    private static readonly double[] StepIm = BuildSteps(true);

    /// <summary>The generator's starting value for each row.</summary>
    public static ReadOnlySpan<uint> RowSeeds => SeedTable;

    /// <summary>Row <paramref name="row"/> (0 to 5) as 333 phases, each 0 to 4095 steps of a 4096th of a turn.</summary>
    public static ReadOnlySpan<short> Phases(int row)
    {
        if ((uint)row >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "The table has six rows, 0 to 5.");
        }

        return Table.Value.AsSpan(row * Carriers, Carriers);
    }

    /// <summary>Row <paramref name="row"/> as 333 points of unit size.</summary>
    public static void Points(int row, Span<double> re, Span<double> im)
    {
        if (re.Length != Carriers || im.Length != Carriers)
        {
            throw new ArgumentException("re and im must hold 333 values.");
        }

        ReadOnlySpan<short> p = Phases(row);
        for (int c = 0; c < Carriers; c++)
        {
            re[c] = StepRe[p[c]];
            im[c] = StepIm[p[c]];
        }
    }

    /// <summary>The rule: a row of 333 phases, in 4096ths of a turn, from a starting value.</summary>
    internal static void Generate(uint seed, Span<short> row)
    {
        uint x = seed;
        for (int c = 0; c < row.Length; c++)
        {
            x = unchecked((x * 1664525u) + 1013904223u);
            row[c] = (short)(512 + (1024 * (int)(x >> 30)));
        }
    }

    private static double[] BuildSteps(bool imaginary)
    {
        var t = new double[Steps];
        for (int i = 0; i < Steps; i++)
        {
            double th = 2 * Math.PI * i / Steps;
            t[i] = imaginary ? Math.Sin(th) : Math.Cos(th);
        }

        return t;
    }

    private static short[] Load()
    {
        using Stream stream = typeof(ProbeSymbols).Assembly.GetManifestResourceStream("link-probe.txt")
            ?? throw new InvalidDataException("embedded table link-probe.txt is missing");
        using var reader = new StreamReader(stream);
        var table = new short[Rows * Carriers];
        int row = 0;
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (row >= Rows || line.Length != 3 * Carriers)
            {
                throw new InvalidDataException("link-probe.txt must hold 6 rows of 333 three-digit phases.");
            }

            for (int c = 0; c < Carriers; c++)
            {
                int v = 0;
                for (int d = 0; d < 3; d++)
                {
                    int ch = line[(3 * c) + d];
                    int digit = ch is >= '0' and <= '9' ? ch - '0' : ch is >= 'a' and <= 'f' ? ch - 'a' + 10 : -1;
                    if (digit < 0)
                    {
                        throw new InvalidDataException("link-probe.txt holds a character that is not a hexadecimal digit.");
                    }

                    v = (v * 16) + digit;
                }

                table[(row * Carriers) + c] = (short)v;
            }

            row++;
        }

        if (row != Rows)
        {
            throw new InvalidDataException("link-probe.txt must hold 6 rows of 333 three-digit phases.");
        }

        return table;
    }
}
