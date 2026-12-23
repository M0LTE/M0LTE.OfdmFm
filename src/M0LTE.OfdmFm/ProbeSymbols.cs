using System.Reflection;

namespace M0LTE.OfdmFm;

/// <summary>
/// The probe's symbols (M0LTE.OfdmFm#158, part 2): six rows of 333 phases, constant amplitude. Row s is one base symbol,
/// whose phase runs quadratically across the tones (a sweep in time, so a low peak), turned by a cyclic shift of its own,
/// so that no two rows are alike where one symbol ends and the next begins. A probe of P symbols is the first P rows, cut
/// to the tones the sender uses; that cut is not made here.
/// </summary>
/// <remarks>
/// <para>The table is the embedded resource <c>link-probe.txt</c>: each phase a whole number of 4096ths of a turn, three
/// hexadecimal digits. It is defined by a rule in whole numbers, so that any implementation gives the same table: for row s
/// and tone c (0 to 332, bin 9 + c) the phase in turns is <c>A c c / (2 * 333 * 64) - (9 + c) d(s) / 2048</c>, rounded to
/// the nearest 4096th (halves up) and taken modulo one turn. <see cref="PhaseConstant"/> is A and <see cref="Shifts"/> are
/// d: the values a search settled on (see the probe table lab in the tests). <see cref="Generate"/> is that rule and a test
/// holds the resource to it.</para>
/// </remarks>
internal static class ProbeSymbols
{
    /// <summary>Rows in the table: the most symbols a probe may have.</summary>
    public const int Rows = 6;

    /// <summary>Tones in a row.</summary>
    public const int Carriers = 333;

    /// <summary>Phase steps in a turn.</summary>
    public const int Steps = 4096;

    /// <summary>The sweep's constant A, in 64ths: 64 would sweep the 333 tones across exactly one symbol; 62 leaves the sweep a little short of it.</summary>
    public const int PhaseConstant = 62;

    // Of 1600 sets searched, the one whose widest window of one or two symbols' length, at any alignment, occupies the least radio bandwidth, among those least like
    // any opening's training. The shifts move that figure little (0.7 kHz from best to worst at 5.85 kHz of deviation): a window on the top of the sweep is the widest.
    private static readonly int[] ShiftTable = [184, 1328, 544, 1872, 960, 712];

    private static readonly Lazy<short[]> Table = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly double[] StepRe = BuildSteps(false);
    private static readonly double[] StepIm = BuildSteps(true);

    /// <summary>The cyclic shift of each row, in samples of the 2048-sample symbol.</summary>
    public static ReadOnlySpan<int> Shifts => ShiftTable;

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

    /// <summary>The rule: the phase of tone <paramref name="carrier"/> for a sweep constant and a cyclic shift, in 4096ths of a turn.</summary>
    internal static int Generate(int phaseConstant, int shift, int carrier)
    {
        // turns = A c^2 / (2 * 333 * 64) - (9 + c) d / 2048, over the common denominator 2 * 333 * 64 * 2048.
        const long Denominator = 2L * Carriers * 64 * BurstRenderer.FftSize;
        long numerator = ((long)phaseConstant * carrier * carrier * BurstRenderer.FftSize) - ((long)(BurstRenderer.FirstBin + carrier) * shift * 2L * Carriers * 64);
        long scaled = (2 * numerator * Steps) + Denominator;
        long step = Math.DivRem(scaled, 2 * Denominator, out long remainder);
        if (remainder < 0)
        {
            step--;
        }

        return (int)(((step % Steps) + Steps) % Steps);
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
