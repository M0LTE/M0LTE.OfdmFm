using System.Collections.Concurrent;
using System.Globalization;

namespace M0LTE.OfdmFm;

/// <summary>
/// The code the burst header goes through: the prototype's <c>modem.layout_code(layout, 3)</c>, which is a single
/// block of the 5G NR LDPC base graph 2 at lifting size 9 with 35 filler bits (the 55 header bits fill the rest of
/// the 90 information bits; the prototype's 51-bit header had 39), the first 18 systematic bits never
/// sent, rate-matched (read round the circular buffer from its start, skipping the fillers, repeating when it
/// wraps) to 666 coded bits for the full-band opening, 480 for the opening on the carriers up to 3 kHz and 448
/// for the opening up to 1.5 kHz (336 in the prototype, whose opening had one header symbol fewer). Bits are one per byte, 0 or 1.
/// </summary>
/// <remarks>
/// The table is base graph 2 of 3GPP TS 38.212 section 5.3.2, the entries for the lifting size set that contains
/// 9, embedded as <c>header-ldpc-bg2-set4.txt</c>. Only these
/// three shapes are built; this is not a general 5G NR encoder. The core of this code is solved by the same peeled
/// path as the payload code's (a sum of the four core rows gives one parity block, the rest follow row by row), so
/// <see cref="LinkLdpcStructure"/> is reused; the prototype takes that path too.
/// The number of header bits decides the fillers and so the bits sent: 55 for the header of version 1, and 51 for the
/// retired version 0, which is kept only so recordings and the prototype's vectors stay usable in tests. Every method
/// takes its shape from the length of the header-bit span it is given, and from the opening's layout.
/// </remarks>
internal static class HeaderCode
{
    private const int Z = 9;
    private const int BaseGraphRows = 42;
    private const int BaseGraphColumns = 52;
    private const int InformationColumns = 10;
    private const int CoreRows = 4;
    private const int Punctured = 2;

    private static readonly Lazy<int[]> Shifts = new(ReadTable, LazyThreadSafetyMode.ExecutionAndPublication);

    // One plan for each number of coded bits and header bits asked for, built on first use.
    private static readonly ConcurrentDictionary<(int CodedBits, int HeaderBits), Plan> Plans = new();

    /// <summary>Coded bits the opening's header takes: 666, 480 or 448.</summary>
    public static int CodedBits(FormatOpening opening) => PlanFor(opening, BurstHeaderCodec.HeaderBits, null).CodedBits;

    /// <summary>Length of the full codeword <see cref="EncodeCodeword"/> writes, in bits, for a header of <paramref name="headerBits"/> bits.</summary>
    public static int CodewordLength(FormatOpening opening, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) => PlanFor(opening, headerBits, layout).Structure.CodewordLength;

    /// <summary>
    /// Encodes the header bits (55, or the 51 of version 0) into <paramref name="coded"/>
    /// (<see cref="CodedBits"/> bits). Allocates nothing once the plans exist.
    /// </summary>
    public static void Encode(FormatOpening opening, ReadOnlySpan<byte> headerBits, Span<byte> coded, OpeningLayout? layout = null)
    {
        Plan plan = PlanFor(opening, headerBits.Length, layout);
        if (coded.Length != plan.CodedBits)
        {
            throw new ArgumentException($"expected room for {plan.CodedBits} coded bits", nameof(coded));
        }

        Span<byte> x = stackalloc byte[plan.Structure.CodewordLength];
        Span<byte> work = stackalloc byte[plan.Structure.Rows * Z];
        Fill(plan, headerBits, x, work);
        for (int j = 0; j < plan.TransmitOrder.Length; j++)
        {
            coded[j] = x[plan.TransmitOrder[j]];
        }
    }

    /// <summary>
    /// Writes the full codeword (<see cref="CodewordLength"/> bits: the header bits, the filler zeros, then
    /// parity) into <paramref name="codeword"/>, for checking with <see cref="SyndromeIsZero"/>.
    /// </summary>
    public static void EncodeCodeword(FormatOpening opening, ReadOnlySpan<byte> headerBits, Span<byte> codeword, OpeningLayout? layout = null)
    {
        Plan plan = PlanFor(opening, headerBits.Length, layout);
        if (codeword.Length != plan.Structure.CodewordLength)
        {
            throw new ArgumentException($"expected room for {plan.Structure.CodewordLength} bits", nameof(codeword));
        }

        Span<byte> work = stackalloc byte[plan.Structure.Rows * Z];
        Fill(plan, headerBits, codeword, work);
    }

    /// <summary>Floats of scratch the longer <see cref="TryDecode(FormatOpening, ReadOnlySpan{float}, Span{byte}, Span{float}, out int, OpeningLayout)"/> needs.</summary>
    public static int DecodeScratchLength(FormatOpening opening, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) => PlanFor(opening, headerBits, layout).Structure.DecodeScratchLength;

    /// <summary>
    /// Decodes <see cref="CodedBits"/> soft values (positive meaning 0) into the header bits (the span's length, 55 or 51, says which header), as the prototype's
    /// <c>layout_code(layout, 3).decode</c>: the filler bits are known zeros, repeated bits add, and up to 30 layered
    /// normalised min-sum iterations run in 32-bit floats. Returns whether every check was satisfied; whether the
    /// header's own check then passes is <see cref="BurstHeaderCodec"/>'s business. The bits are written either way.
    /// Allocates nothing once the plans exist.
    /// </summary>
    public static bool TryDecode(FormatOpening opening, ReadOnlySpan<float> soft, Span<byte> headerBits, OpeningLayout? layout = null) =>
        TryDecode(opening, soft, headerBits, out _, layout);

    /// <summary>As <see cref="TryDecode(FormatOpening, ReadOnlySpan{float}, Span{byte}, OpeningLayout)"/>, also giving the iterations run: 0 when the input already satisfied the checks, 30 when it never did.</summary>
    public static bool TryDecode(FormatOpening opening, ReadOnlySpan<float> soft, Span<byte> headerBits, out int iterations, OpeningLayout? layout = null)
    {
        Plan plan = PlanFor(opening, headerBits.Length, layout);
        int need = plan.Structure.DecodeScratchLength;
        if (need <= 8192)
        {
            Span<float> scratch = stackalloc float[need];
            return TryDecode(plan, soft, headerBits, scratch, out iterations);
        }

        return TryDecode(plan, soft, headerBits, new float[need], out iterations);
    }

    /// <summary>As <see cref="TryDecode(FormatOpening, ReadOnlySpan{float}, Span{byte}, out int, OpeningLayout)"/> with caller-supplied scratch of at least <see cref="DecodeScratchLength"/> floats.</summary>
    public static bool TryDecode(FormatOpening opening, ReadOnlySpan<float> soft, Span<byte> headerBits, Span<float> scratch, out int iterations, OpeningLayout? layout = null) =>
        TryDecode(PlanFor(opening, headerBits.Length, layout), soft, headerBits, scratch, out iterations);

    private static bool TryDecode(Plan plan, ReadOnlySpan<float> soft, Span<byte> headerBits, Span<float> scratch, out int iterations)
    {
        if (soft.Length != plan.CodedBits)
        {
            throw new ArgumentException($"expected {plan.CodedBits} soft values", nameof(soft));
        }

        if (scratch.Length < plan.Structure.DecodeScratchLength)
        {
            throw new ArgumentException($"expected {plan.Structure.DecodeScratchLength} floats of scratch", nameof(scratch));
        }

        Span<float> l = scratch[..plan.Structure.CodewordLength];
        l.Clear();
        for (int i = headerBits.Length; i < InformationColumns * Z; i++)
        {
            l[i] = LinkLdpcStructure.KnownZero;
        }

        int[] order = plan.TransmitOrder;
        for (int j = 0; j < order.Length; j++)
        {
            l[order[j]] += soft[j];
        }

        bool ok = plan.Structure.Decode(scratch, out iterations);
        for (int i = 0; i < headerBits.Length; i++)
        {
            headerBits[i] = l[i] < 0 ? (byte)1 : (byte)0;
        }

        return ok;
    }

    /// <summary>True when every check row of the opening's kept code is satisfied by the full codeword.</summary>
    public static bool SyndromeIsZero(FormatOpening opening, ReadOnlySpan<byte> codeword, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) =>
        PlanFor(opening, headerBits, layout).Structure.SyndromeIsZero(codeword);

    /// <summary>The codeword position of each coded bit, in the order sent (for tests).</summary>
    internal static ReadOnlySpan<int> TransmitOrder(FormatOpening opening, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) => PlanFor(opening, headerBits, layout).TransmitOrder;

    /// <summary>Check rows the opening's code keeps (for tests).</summary>
    internal static int CheckRows(FormatOpening opening, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) => PlanFor(opening, headerBits, layout).Structure.Rows;

    /// <summary>How the core is solved (for tests).</summary>
    internal static string EncoderKind(FormatOpening opening, int headerBits = BurstHeaderCodec.HeaderBits, OpeningLayout? layout = null) => PlanFor(opening, headerBits, layout).Structure.EncoderKind;

    private static void Fill(Plan plan, ReadOnlySpan<byte> headerBits, Span<byte> x, Span<byte> work)
    {
        x.Clear();
        for (int i = 0; i < headerBits.Length; i++)
        {
            x[i] = (byte)(headerBits[i] & 1);
        }

        plan.Structure.Complete(x, work);
    }

    private static Plan PlanFor(FormatOpening opening, int headerBits, OpeningLayout? layout)
    {
        if (headerBits is not (BurstHeaderCodec.HeaderBits or BurstHeaderCodec.Version0HeaderBits))
        {
            throw new ArgumentException($"a header is {BurstHeaderCodec.HeaderBits} bits (or the {BurstHeaderCodec.Version0HeaderBits} of version 0)", nameof(headerBits));
        }

        if ((uint)opening > (uint)FormatOpening.UpTo1500Hz)
        {
            throw new ArgumentOutOfRangeException(nameof(opening));
        }

        return Plans.GetOrAdd(((layout ?? OpeningLayout.Current).HeaderCodedBits(opening), headerBits), static key => BuildPlan(key.CodedBits, key.HeaderBits));
    }

    private static Plan BuildPlan(int codedBits, int k)
    {
        int[] shifts = Shifts.Value;
        int kFull = InformationColumns * Z;

        // The circular buffer: codeword bits 2Z onward, without the fillers (positions k..K-1).
        var available = new List<int>();
        for (int i = Punctured * Z; i < BaseGraphColumns * Z; i++)
        {
            if (i < k || i >= kFull)
            {
                available.Add(i);
            }
        }

        var order = new int[codedBits];
        int max = 0;
        for (int j = 0; j < order.Length; j++)
        {
            order[j] = available[j % available.Count];
            max = Math.Max(max, order[j]);
        }

        int columns = (max + 1 + Z - 1) / Z;
        int rows = Math.Min(BaseGraphRows, Math.Max(CoreRows, columns - InformationColumns));
        return new Plan(codedBits, order, LinkLdpcStructure.Create(Z, rows, InformationColumns, (r, c) => shifts[(r * BaseGraphColumns) + c]));
    }

    // The embedded table, as shift = V mod Z (or -1 where the base graph has no entry), row-major.
    private static int[] ReadTable()
    {
        var shifts = new int[BaseGraphRows * BaseGraphColumns];
        Array.Fill(shifts, -1);
        using Stream stream = typeof(HeaderCode).Assembly.GetManifestResourceStream("header-ldpc-bg2-set4.txt")
            ?? throw new InvalidDataException("embedded table header-ldpc-bg2-set4.txt is missing");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } raw)
        {
            int hash = raw.IndexOf('#');
            string line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length == 0 || char.IsLetter(line[0]))
            {
                continue;
            }

            string[] v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int r = int.Parse(v[0], CultureInfo.InvariantCulture);
            int c = int.Parse(v[1], CultureInfo.InvariantCulture);
            shifts[r * BaseGraphColumns + c] = int.Parse(v[2], CultureInfo.InvariantCulture) % Z;
        }

        return shifts;
    }

    private sealed record Plan(int CodedBits, int[] TransmitOrder, LinkLdpcStructure Structure);
}
