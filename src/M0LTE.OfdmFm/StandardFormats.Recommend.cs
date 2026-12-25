using System.Globalization;
using System.Runtime.CompilerServices;

namespace M0LTE.OfdmFm;

public static partial class StandardFormats
{
    // The prototype's bisection: the margin is searched between these bounds, to this step.
    private const double MarginLowDb = -40.0;
    private const double MarginHighDb = 40.0;
    private const double MarginStepDb = 0.25;

    private static readonly Lazy<GmiTable> Gmi = new(GmiTable.Load);

    // Every format, fastest first (by the rate to the thousandth), the lower number first among equals.
    private static readonly Lazy<int[]> ByRate = new(() =>
    {
        int[] order = [.. Enumerable.Range(0, Count)];
        Array.Sort(order, (x, y) =>
        {
            int c = RateInThousandths(y).CompareTo(RateInThousandths(x));
            return c != 0 ? c : x.CompareTo(y);
        });
        return order;
    });

    /// <summary>What one rate step is worth: each rung carries this many times the bits of the one under it, (9.3 / 0.2) to the power of 1/31, about 13 percent more.</summary>
    internal static readonly double StepRatio = Math.Pow(9.3 / 0.2, 1.0 / (Rungs - 1));

    /// <summary>Half a rate step, as a ratio: about 6.4 percent.</summary>
    internal static readonly double HalfStepRatio = Math.Sqrt(StepRatio);

    /// <summary>
    /// How far the decoder is from what the bits table promises, for each rung, dB: the level at which half of the bursts decode, less the level at which the table says the format just holds. A margin
    /// asked for by a station is taken over this, whatever the rung (see <see cref="MarginForDecoderDb"/>). Measured by DecoderShortfallProbe in the tests, which prints this table:
    /// measure it again whenever the payload's receiver changes.
    /// </summary>
    private static readonly double[] DecoderShortfallDb =
    [
        // 24 December 2026, with the clock filters of #178: rungs 0 to 16 came down by up to 3 dB.
        2.2, 2.2, 2.2, 1.7, 1.6, 1.6, 2.3, 2.2, 1.8, 1.7, 1.7, 1.6, 1.4, 1.6, 1.4, 1.4,
        1.3, 2.3, 3.1, 2.6, 2.2, 1.7, 1.2, 2.7, 2.2, 1.9, 2.2, 2.5, 2.9, 3.6, 2.3, 1.2,
    ];

    /// <summary>
    /// How much of a neighbour's margin a station counts as covering the decoder's shortfall, dB. The margin starts at 3 dB, the prototype's figure, which it asked over the bits table with nothing for
    /// the decoder. Over what the decoder does need, 2 dB is enough: with 3 a flat path runs about a tenth slower, with 2 about 1 burst in 150 is lost, and each loss raises the margin (M0LTE.OfdmFm#158).
    /// </summary>
    private const double MarginForDecoderDb = 1.0;

    /// <summary>What a station takes from a format's margin at a rung before it compares it with the neighbour's, dB.</summary>
    internal static double DecoderAllowance(int rung) => DecoderShortfallDb[rung] - MarginForDecoderDb;

    /// <summary>
    /// What a recommendation may choose from and how it judges a format. The default is every format, judged as the prototype did: by the payload alone, against the bits table.
    /// </summary>
    /// <param name="WidestTop">The widest top edge allowed (0 is 8 kHz): the top the path is known to pass, or the widest whose opening gets through.</param>
    /// <param name="LowestLow">The lowest low edge allowed (0 is the first tone).</param>
    /// <param name="Limits">The sender's announced transmit limits: a top it does not use is left out, and a format is judged at the drive its limit leaves it.</param>
    /// <param name="AsStation">
    /// Judge as a station does for a path it has measured: the opening must carry its header too (<see cref="HeaderHolds"/>), the margin is over what the decoder needs and not what the table
    /// promises (<see cref="DecoderAllowance"/>), and nothing slower than first contact is named.
    /// </param>
    /// <param name="FirstListOnly">Only the 256 formats of the first list (version 0): for the prototype's vectors, which knew no other. The header must hold; the rest of <paramref name="AsStation"/> came later.</param>
    internal readonly record struct Choosing(int WidestTop = 0, int LowestLow = 0, TransmitLimits Limits = default, bool AsStation = false, bool FirstListOnly = false)
    {
        /// <summary>The judgements that came with today's list, and that the prototype's did not have.</summary>
        internal bool Finer => AsStation && !FirstListOnly;
    }

    /// <summary>
    /// How many decibels a measured quality could fall before format <paramref name="number"/> no longer holds (the prototype's
    /// <c>margin_db</c>). <paramref name="quality"/> is a power ratio on each of the 333 carriers as heard from a burst sent
    /// <paramref name="heardDriveDb"/> over full drive; the format's own tones are read from it, from its first to its last. Negative: it does
    /// not hold now. The result is a point of the bisection's lattice, between -40 and 40, so the same decisions give the same double.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static double MarginDb(int number, ReadOnlySpan<double> quality, double heardDriveDb = 0.0) =>
        MarginDb(number, quality, heardDriveDb, Describe(number).DriveDb);

    /// <summary>The same at <paramref name="driveDb"/> rather than the format's own drive: what the cap leaves it, for the recommender.</summary>
    internal static double MarginDb(int number, ReadOnlySpan<double> quality, double heardDriveDb, double driveDb)
    {
        if (quality.Length != FullBandCarriers)
        {
            throw new ArgumentException("quality must hold one value for each of the 333 carriers.", nameof(quality));
        }

        FormatSpec s = Describe(number);
        int used = s.Carriers;
        double lift = (double)FullBandCarriers / used * Math.Pow(10.0, (driveDb - heardDriveDb) / 10.0);
        double need = s.InfoBitsPerCarrier * used;
        double[] row = Gmi.Value.Row(s.ConstellationBits);
        Span<double> carried = stackalloc double[FullBandCarriers];
        quality = quality.Slice(s.FirstCarrier, used);
        double lo = MarginLowDb;
        double hi = MarginHighDb;
        if (CarriedSum(quality, used, lift, lo, row, carried) < need)
        {
            return lo;
        }

        while (hi - lo > MarginStepDb)
        {
            double mid = (lo + hi) / 2;
            if (CarriedSum(quality, used, lift, mid, row, carried) >= need)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    /// <summary>
    /// The fastest standard format that a measured quality supports with at least <paramref name="marginDb"/> decibels in hand by the bits table, or
    /// the most robust one if none does (the prototype's <c>recommend</c>, over today's list). Of the formats that hold, the one with the greater rate (to the thousandth
    /// of a kbit/s) wins, of equal rates the one with more margin, and of equal both the lower number. <paramref name="noFasterThan"/>: a
    /// format whose rate is not to be exceeded, whatever its edges.
    /// </summary>
    public static int Recommend(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb = 0.0, int? noFasterThan = null) =>
        Recommend(quality, marginDb, heardDriveDb, noFasterThan, default);

    /// <summary>The same, choosing only from what <paramref name="from"/> allows and judging as it says.</summary>
    internal static int Recommend(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb, int? noFasterThan, in Choosing from)
    {
        if (quality.Length != FullBandCarriers)
        {
            throw new ArgumentException("quality must hold one value for each of the 333 carriers.", nameof(quality));
        }

        int best = RecommendPass(quality, marginDb, heardDriveDb, CeilingOf(noFasterThan), from);
        return best < 0 ? MostRobust : best;
    }

    private static double CeilingOf(int? noFasterThan) => noFasterThan is int n ? Describe(n).KbitPerSecond + 1e-9 : double.PositiveInfinity;

    /// <summary>Whether a format is one <paramref name="from"/> allows, no faster than <paramref name="noFasterThan"/>, whatever the path carries. The most robust format always is.</summary>
    internal static bool Allowed(int number, int? noFasterThan, in Choosing from) =>
        number == MostRobust || (Allowed(Table[number], CeilingOf(noFasterThan), from) && from.Limits.EffectiveDrive(number) is not null);

    private static bool Allowed(in FormatSpec s, double ceiling, in Choosing from) =>
        s.KbitPerSecond <= ceiling && s.Top >= from.WidestTop && s.Low >= from.LowestLow
        && (!from.FirstListOnly || s.FirstListBand >= 0) && (!from.Finer || s.KbitPerSecond >= Table[FirstContact].KbitPerSecond);

    /// <summary>Whether an allowed format still holds on a path with the margin asked for, by the same judgement a recommendation makes. The most robust format always does.</summary>
    internal static bool Holds(int number, ReadOnlySpan<double> quality, double marginDb, double heardDriveDb, in Choosing from)
    {
        if (number == MostRobust)
        {
            return true;
        }

        return from.Limits.EffectiveDrive(number) is double driveDb
            && (!from.AsStation || OpensAsTheFallback(number, driveDb, from.Limits) || HeaderHolds(number, quality, heardDriveDb, driveDb))
            && MarginDb(number, quality, heardDriveDb, driveDb) - (from.Finer ? DecoderAllowance(Table[number].Rung) : 0.0) >= marginDb;
    }

    // The narrowest opening is what is left when no header holds, and first contact would be named instead. A format that opens the same way and is driven at least as hard has a header no less
    // likely to be read, so it is judged on its payload alone.
    private static bool OpensAsTheFallback(int number, double driveDb, in TransmitLimits limits) =>
        Table[number].Opening == Table[FirstContact].Opening && limits.EffectiveDrive(FirstContact) is double least && driveDb >= least;

    /// <summary>
    /// What a header is given in hand, dB. Fixed, where the payload's margin is steered: a payload that fails raises that margin, to 12 dB at most, but a header that is missed is a burst never
    /// found, which no report names and no margin moves. 3 dB is where the payload's margin starts.
    /// </summary>
    internal const double HeaderInHandDb = 3.0;

    /// <summary>
    /// The bits an opening's header symbols must be able to carry, by <see cref="HeaderCarried"/>, for the header to be read nine times in ten: measured on the real header reader, burst start known,
    /// for each opening at 0, 3 and 6 dB of drive, in white noise and in noise that rises with frequency as FM's does (HeaderReachProbe; the figures are in docs/dev/header-reach.md). Each is the
    /// largest of the six, which is white noise at 6 dB of drive for the two wider openings and rising noise at 6 dB for the narrowest: the sum is not the same in every shape of noise (the full
    /// band's is 119 in rising noise), so on a path whose noise rises steeply the full-band opening is held to about 3 dB more than it needs. Indexed by <see cref="FormatOpening"/>. Measured for
    /// the 55-bit header and the 1.5 kHz opening's four header symbols, with the training symbols of #165.
    /// </summary>
    private static readonly double[] HeaderNeedBits = [180.0, 121.0, 120.0];

    /// <summary>What the header of a burst that opens as <paramref name="opening"/> needs its opening to carry (see <see cref="HeaderCarried"/>).</summary>
    internal static double HeaderNeed(FormatOpening opening) => HeaderNeedBits[(int)opening];

    /// <summary>
    /// What an opening's header symbols can carry on a path, in bits: the two-bit row of the bits table (the header is sent two bits a carrier) at each of the opening's carriers, summed, times its
    /// header symbols. <paramref name="quality"/> is as for <see cref="MarginDb(int, ReadOnlySpan{double}, double)"/> and <paramref name="lift"/> the power ratio a carrier of the opening has over a
    /// carrier of a full-band burst at full drive, less whatever is kept in hand. A carrier with no value counts as nothing here, where the payload's arithmetic refuses any format that uses
    /// one: an opening reaches past the payload of the narrowest formats, and a few carriers nobody has measured must not take a header that the rest of the opening carries.
    /// </summary>
    internal static double HeaderCarried(ReadOnlySpan<double> quality, FormatOpening opening, double lift)
    {
        int carriers = HeaderReader.OpeningCarriers(opening);
        GmiTable gmi = Gmi.Value;
        double[] row = gmi.Row(2);
        Span<double> carried = stackalloc double[FullBandCarriers];
        for (int i = 0; i < carriers; i++)
        {
            double q = quality[i];
            carried[i] = double.IsNaN(q) ? 0.0 : gmi.Bits(row, lift * q);
        }

        return PairwiseSum.Sum(carried[..carriers]) * HeaderReader.HeaderSymbolCount(opening);
    }

    /// <summary>
    /// Whether the opening of format <paramref name="number"/>, sent at <paramref name="driveDb"/>, carries its header on this path with <see cref="HeaderInHandDb"/> in hand. The opening is levelled
    /// with the payload, so its carriers have the burst's power spread over the opening's carriers. A burst whose header is not read is not heard at all, so a format whose payload would hold is no
    /// use if this does not (M0LTE.OfdmFm#158).
    /// </summary>
    internal static bool HeaderHolds(int number, ReadOnlySpan<double> quality, double heardDriveDb, double driveDb)
    {
        FormatOpening opening = Table[number].Opening;
        double lift = (double)FullBandCarriers / HeaderReader.OpeningCarriers(opening) * Math.Pow(10.0, (driveDb - heardDriveDb - HeaderInHandDb) / 10.0);
        return HeaderCarried(quality, opening, lift) >= HeaderNeedBits[(int)opening];
    }

    /// <summary>One walk of the list, fastest rate first, each format judged at the drive the sender's announced limit leaves it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int RecommendPass(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb, double ceiling, in Choosing from)
    {
        // Whether a header holds depends on the opening and the drive only, and a walk meets few of each: the last few answers are kept.
        const int Kept = 12;
        Span<double> keptDrive = stackalloc double[Kept];
        Span<int> keptOpening = stackalloc int[Kept];
        Span<bool> keptHolds = stackalloc bool[Kept];
        int kept = 0;

        // The quick test below reads the bits table at every tone of every format it looks at, so what does not depend on the format is worked out once.
        Span<double> qualityDb = stackalloc double[FullBandCarriers];
        for (int i = 0; i < FullBandCarriers; i++)
        {
            qualityDb[i] = quality[i] > 0 ? 10 * Math.Log10(quality[i]) : double.IsNaN(quality[i]) ? double.NaN : -1000.0;
        }

        // Same answer as walking the list in number order and keeping the best by (rate, margin) with the lower number winning a tie, but in order of
        // rate, fastest first: the first rate at which any format holds decides, and the slower ones are never worked out.
        int best = -1;
        double bestMargin = 0;
        long groupRate = 0;
        foreach (int n in ByRate.Value)
        {
            ref readonly FormatSpec spec = ref Table[n];
            if (best >= 0 && RateInThousandths(n) < groupRate)
            {
                break;
            }

            if (!Allowed(spec, ceiling, from) || from.Limits.EffectiveDrive(n) is not double driveDb)
            {
                continue;
            }

            double shortfall = from.Finer ? DecoderAllowance(spec.Rung) : 0.0;
            if (!MayHold(spec, quality, qualityDb, heardDriveDb, marginDb + shortfall, driveDb))
            {
                continue;
            }

            if (from.AsStation && !OpensAsTheFallback(n, driveDb, from.Limits))
            {
                int opening = (int)spec.Opening;
                int at = -1;
                for (int i = 0; i < kept; i++)
                {
                    if (keptOpening[i] == opening && keptDrive[i] == driveDb)
                    {
                        at = i;
                        break;
                    }
                }

                bool holds;
                if (at >= 0)
                {
                    holds = keptHolds[at];
                }
                else
                {
                    holds = HeaderHolds(n, quality, heardDriveDb, driveDb);
                    if (kept < Kept)
                    {
                        keptOpening[kept] = opening;
                        keptDrive[kept] = driveDb;
                        keptHolds[kept] = holds;
                        kept++;
                    }
                }

                if (!holds)
                {
                    continue;
                }
            }

            double m = MarginDb(n, quality, heardDriveDb, driveDb) - shortfall;
            if (m >= marginDb && (best < 0 || m > bestMargin || (m == bestMargin && n < best)))
            {
                best = n;
                bestMargin = m;
                groupRate = RateInThousandths(n);
            }
        }

        return best;
    }

    /// <summary>The rate of a format in thousandths of a kbit/s, rounded as the prototype's <c>round(rate, 3)</c> does.</summary>
    internal static long RateInThousandths(int number) => (long)Math.Round(Describe(number).KbitPerSecond * 1000.0, MidpointRounding.ToEven);

    /// <summary>
    /// A format brought within the tops a sender uses: the same low edge at the widest top it uses under the one asked for, and one rung slower for each top given up. Nothing tells the sender what the
    /// far end measured, only the format it chose, so the margin that choice had is kept by stepping down rather than by keeping the rate: at the same rate on fewer tones, a format needs more signal.
    /// The most robust format when the rungs run out, when it would be slower than that, or when the sender uses no narrower top.
    /// </summary>
    internal static int WithinLimits(int number, in TransmitLimits limits)
    {
        FormatSpec s = Describe(number);
        if (limits.TopUsable(s.Top))
        {
            return number;
        }

        for (int top = s.Top + 1; top < Tops; top++)
        {
            if (limits.TopUsable(top))
            {
                int rung = s.Rung - (top - s.Top);
                int narrower = rung < 0 ? MostRobust : Number(s.Low, top, rung);
                return Rate(narrower) >= Rate(MostRobust) ? narrower : MostRobust;
            }
        }

        return MostRobust;
    }

    /// <summary>Bits a carrier gets from a constellation of this many bits at this signal to noise ratio in dB (the prototype's <c>carried</c>, for one carrier).</summary>
    internal static double Carried(int constellationBits, double snrDb) => Gmi.Value.Interpolate(Gmi.Value.Row(constellationBits), snrDb);

    /// <summary>
    /// Bits a carrier gets from a constellation of this many bits at this signal to noise ratio, a power ratio, as the margin arithmetic counts them: the table from its first point up, and below it
    /// the first entry times the ratio of the signal to that point, so that a dead carrier counts as nothing.
    /// </summary>
    internal static double CarriedBits(int constellationBits, double snr) => Gmi.Value.Bits(Gmi.Value.Row(constellationBits), snr);

    /// <summary>
    /// False only when the margin is certain to come out under <paramref name="marginDb"/>, from one evaluation instead of the bisection's ten: what the carriers carry falls as the signal does, so a
    /// format that does not hold with the margin taken off has less than the margin. The one-bit row of the table dips by 1e-4 between 9 and 10 dB, and this adds the carriers up in plain order from
    /// decibels worked out beforehand, so it lets through what misses by a hair; <see cref="MarginDb(int, ReadOnlySpan{double}, double)"/> then decides.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool MayHold(in FormatSpec s, ReadOnlySpan<double> quality, ReadOnlySpan<double> qualityDb, double heardDriveDb, double marginDb, double driveDb)
    {
        if (!(marginDb > MarginLowDb))
        {
            return true;
        }

        if (marginDb >= MarginHighDb)
        {
            return false;
        }

        int used = s.Carriers;
        double liftDb = (10 * Math.Log10((double)FullBandCarriers / used)) + driveDb - heardDriveDb - marginDb;
        double lift = Math.Pow(10, liftDb / 10);
        double[] row = Gmi.Value.Row(s.ConstellationBits);
        double sum = 0;
        for (int i = s.FirstCarrier; i < s.FirstCarrier + used; i++)
        {
            sum += GmiTable.QuickBits(row, lift * quality[i], liftDb + qualityDb[i]);
        }

        return sum >= (s.InfoBitsPerCarrier * used) - (2e-4 * used);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static double CarriedSum(ReadOnlySpan<double> quality, int used, double lift, double reductionDb, double[] row, Span<double> carried)
    {
        double scale = Math.Pow(10.0, -reductionDb / 10);
        GmiTable gmi = Gmi.Value;
        for (int i = 0; i < used; i++)
        {
            carried[i] = gmi.Bits(row, lift * quality[i] * scale);
        }

        return PairwiseSum.Sum(carried[..used]);
    }

    /// <summary>The bits-a-carrier table (the embedded resource link-gmi.txt): a row of signal to noise ratios, 1 dB apart, and a row for each constellation size.</summary>
    private sealed class GmiTable
    {
        private const int Points = 56;
        private const double FirstDb = -10.0;

        /// <summary>The table's first point as a power ratio.</summary>
        private const double FirstRatio = 0.1;
        private readonly double[][] rows = new double[11][];

        private GmiTable()
        {
        }

        public double[] Row(int constellationBits) =>
            (uint)constellationBits < (uint)rows.Length && rows[constellationBits] is { } row
                ? row
                : throw new ArgumentOutOfRangeException(nameof(constellationBits));

        /// <summary>Linear interpolation clamped at both ends, as the prototype's array library does it for a table with points 1 dB apart.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public double Interpolate(double[] row, double snrDb)
        {
            if (double.IsNaN(snrDb))
            {
                return double.NaN;
            }

            if (snrDb > FirstDb + Points - 1)
            {
                return row[Points - 1];
            }

            if (snrDb < FirstDb)
            {
                return row[0];
            }

            int j = (int)Math.Floor(snrDb - FirstDb);
            double at = FirstDb + j;
            if (snrDb == at)
            {
                return row[j];
            }

            double slope = (row[j + 1] - row[j]) / 1.0;
            return (slope * (snrDb - at)) + row[j];
        }

        /// <summary>
        /// The bits a carrier gets at a signal to noise ratio given as a power ratio, for the margin arithmetic. From the table's first point (-10 dB) up it is the table, read as
        /// <see cref="Interpolate"/> reads it. Below that point the table says nothing, and holding its first entry there credited every carrier with about a tenth of a bit however weak,
        /// the carriers a path does not pass at all included: a format with enough dead carriers was held up by them. So below the first point the bits fall in step with the signal, the first
        /// entry times the ratio of the signal to -10 dB, and a dead carrier counts as nothing (M0LTE.OfdmFm#158). It joins the table at its first point and never falls as the signal rises
        /// wherever the row itself does not, which the quick test in <c>MayHold</c> relies on.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public double Bits(double[] row, double snr)
        {
            if (snr >= FirstRatio)
            {
                return Interpolate(row, 10 * Math.Log10(snr));
            }

            return double.IsNaN(snr) ? double.NaN : row[0] * (Math.Max(snr, 0.0) / FirstRatio);
        }

        /// <summary>As <see cref="Bits"/>, for a ratio whose decibels are already known. NaN counts as NaN, as there.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double QuickBits(double[] row, double snr, double snrDb)
        {
            if (snrDb < FirstDb)
            {
                return row[0] * (snr / FirstRatio);
            }

            if (snrDb >= FirstDb + Points - 1)
            {
                return row[Points - 1];
            }

            if (double.IsNaN(snrDb))
            {
                return double.NaN;
            }

            int j = (int)(snrDb - FirstDb);
            double f = snrDb - FirstDb - j;
            return row[j] + (f * (row[j + 1] - row[j]));
        }

        public static GmiTable Load()
        {
            using Stream stream = typeof(StandardFormats).Assembly.GetManifestResourceStream("link-gmi.txt")
                ?? throw new InvalidDataException("embedded table link-gmi.txt is missing");
            using var reader = new StreamReader(stream);
            var table = new GmiTable();
            bool sawRatios = false;
            while (reader.ReadLine() is { } line)
            {
                line = line.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length != Points + 1)
                {
                    throw new InvalidDataException("link-gmi.txt: every row must hold a name and 56 values.");
                }

                var values = new double[Points];
                for (int i = 0; i < Points; i++)
                {
                    values[i] = double.Parse(words[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture);
                }

                if (words[0] == "snr_db")
                {
                    for (int i = 0; i < Points; i++)
                    {
                        if (values[i] != FirstDb + i)
                        {
                            throw new InvalidDataException("link-gmi.txt: the signal to noise ratios must run from -10 dB in steps of 1 dB.");
                        }
                    }

                    sawRatios = true;
                }
                else
                {
                    int bits = int.Parse(words[0], CultureInfo.InvariantCulture);
                    if ((uint)bits >= (uint)table.rows.Length || table.rows[bits] is not null)
                    {
                        throw new InvalidDataException("link-gmi.txt: a constellation size is out of range or repeated.");
                    }

                    table.rows[bits] = values;
                }
            }

            if (!sawRatios)
            {
                throw new InvalidDataException("link-gmi.txt: the row of signal to noise ratios is missing.");
            }

            foreach (int bits in new[] { 1, 2, 4, 6, 8, 10 })
            {
                if (table.rows[bits] is null)
                {
                    throw new InvalidDataException("link-gmi.txt: a row is missing.");
                }
            }

            return table;
        }
    }
}
