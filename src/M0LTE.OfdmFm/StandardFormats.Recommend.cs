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

    // The formats the recommender chooses among, fastest first (by the rate to the thousandth), the lower number first among equals. They are the 256 of
    // the first list (low edge 0 and its eight tops): the rules for the other edges are not built yet (M0LTE.OfdmFm#158), so no other format is ever
    // recommended or chosen.
    private static readonly Lazy<int[]> ByRate = new(() =>
    {
        var order = new int[8 * Rungs];
        int count = 0;
        for (int i = 0; i < Count; i++)
        {
            if (Table[i].FirstListBand >= 0)
            {
                order[count++] = i;
            }
        }

        Array.Sort(order, (x, y) =>
        {
            int c = RateInThousandths(y).CompareTo(RateInThousandths(x));
            return c != 0 ? c : x.CompareTo(y);
        });
        return order;
    });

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
    /// The fastest standard format that a measured quality supports with at least <paramref name="marginDb"/> decibels in hand, or
    /// the most robust one if none does (the prototype's <c>recommend</c>). Only the 256 formats of the first list are walked (low edge 0
    /// and the tops 8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz), in number order; of those that hold, the one with the greater rate (to the thousandth
    /// of a kbit/s) wins, of equal rates the one with more margin, and of equal both the lower number. <paramref name="noFasterThan"/>: a
    /// format whose rate is not to be exceeded, in whatever band.
    /// </summary>
    public static int Recommend(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb = 0.0, int? noFasterThan = null) =>
        Recommend(quality, marginDb, heardDriveDb, noFasterThan, 0, TransmitLimits.Unknown);

    /// <summary>
    /// The same, with formats narrower than <paramref name="narrowestBand"/> (a band of the first list, 0 the widest, 7 the 1 kHz band) left out, and with every
    /// format judged at the drive the sender's announced transmit limits leave it: what a receiver recommends when it has learned that the path carries
    /// nothing above a band, so no wider format can be heard however good the level.
    /// </summary>
    /// <remarks>
    /// With <paramref name="headerMustHold"/> a format is left out unless its opening carries its header too (<see cref="HeaderHolds"/>): what a station recommends and chooses from a path it has
    /// measured. The public <see cref="Recommend(ReadOnlySpan{double}, double, double, int?)"/> is the prototype's function and judges the payload only.
    /// </remarks>
    internal static int Recommend(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb, int? noFasterThan, int narrowestBand, TransmitLimits limits, bool headerMustHold = false)
    {
        if (quality.Length != FullBandCarriers)
        {
            throw new ArgumentException("quality must hold one value for each of the 333 carriers.", nameof(quality));
        }

        double ceiling = double.PositiveInfinity;
        if (noFasterThan is int ceilingFormat)
        {
            ceiling = Describe(ceilingFormat).KbitPerSecond + 1e-9;
        }

        int best = RecommendPass(quality, marginDb, heardDriveDb, ceiling, narrowestBand, limits, headerMustHold);
        return best < 0 ? MostRobust : best;
    }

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

    /// <summary>
    /// One walk of the first list's formats, fastest rate first, each format judged at the drive the sender's announced limit leaves it. A band marked not used is
    /// left out; a format whose own drive is above its band's limit is judged at the limit, which is what the sender renders it at.
    /// </summary>
    private static int RecommendPass(ReadOnlySpan<double> quality, double marginDb, double heardDriveDb, double ceiling, int narrowestBand, TransmitLimits limits, bool headerMustHold)
    {
        // Whether a header holds depends on the opening and the drive only, and a walk meets few of each: the last few answers are kept.
        const int Kept = 12;
        Span<double> keptDrive = stackalloc double[Kept];
        Span<int> keptOpening = stackalloc int[Kept];
        Span<bool> keptHolds = stackalloc bool[Kept];
        int kept = 0;

        // Same answer as walking the first list in number order and keeping the best by (rate, margin) with the lower number winning a tie, but in order of
        // rate, fastest first: the first rate at which any format holds decides, and the slower ones are never worked out.
        int best = -1;
        double bestMargin = 0;
        long groupRate = 0;
        foreach (int n in ByRate.Value)
        {
            long rate = RateInThousandths(n);
            if (best >= 0 && rate < groupRate)
            {
                break;
            }

            double? driveDb = limits.EffectiveDrive(n);
            if (Table[n].KbitPerSecond > ceiling || Table[n].FirstListBand < narrowestBand || driveDb is null)
            {
                continue;
            }

            // The narrowest opening is what is left when no header holds, and first contact would be named instead. A format that opens the same way and is driven at least as hard has a header no less
            // likely to be read, so it is judged on its payload alone.
            bool opensAsTheFallback = Table[n].Opening == Table[FirstContact].Opening && limits.EffectiveDrive(FirstContact) is double least && driveDb.Value >= least;
            if (headerMustHold && !opensAsTheFallback)
            {
                int opening = (int)Table[n].Opening;
                int at = -1;
                for (int i = 0; i < kept; i++)
                {
                    if (keptOpening[i] == opening && keptDrive[i] == driveDb.Value)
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
                    holds = HeaderHolds(n, quality, heardDriveDb, driveDb.Value);
                    if (kept < Kept)
                    {
                        keptOpening[kept] = opening;
                        keptDrive[kept] = driveDb.Value;
                        keptHolds[kept] = holds;
                        kept++;
                    }
                }

                if (!holds)
                {
                    continue;
                }
            }

            if (!MayHold(n, quality, heardDriveDb, marginDb, driveDb.Value))
            {
                continue;
            }

            double m = MarginDb(n, quality, heardDriveDb, driveDb.Value);
            if (m >= marginDb && (best < 0 || m > bestMargin || (m == bestMargin && n < best)))
            {
                best = n;
                bestMargin = m;
                groupRate = rate;
            }
        }

        return best;
    }

    /// <summary>The rate of a format in thousandths of a kbit/s, rounded as the prototype's <c>round(rate, 3)</c> does.</summary>
    internal static long RateInThousandths(int number) => (long)Math.Round(Describe(number).KbitPerSecond * 1000.0, MidpointRounding.ToEven);

    /// <summary>
    /// The fastest format whose rate is no more than <paramref name="noFasterThan"/> and whose band the station uses, or the most robust format when none
    /// does. What a sender does with a recommendation in a band its own cap does not use: it keeps the rate it was told and finds the widest usable band that
    /// carries it, rather than dropping to the slowest format of all.
    /// </summary>
    internal static int FastestWithinBands(int noFasterThan, TransmitLimits limits)
    {
        long ceiling = RateInThousandths(noFasterThan);
        foreach (int n in ByRate.Value)
        {
            if (RateInThousandths(n) > ceiling)
            {
                continue;
            }

            if (limits.TopUsable(Table[n].Top))
            {
                return n;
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
    /// False only when the margin is certain to come out under <paramref name="marginDb"/>, from one evaluation instead
    /// of the bisection's ten. The bisection ends on the largest point of a lattice (-40 plus whole steps of 80/512 dB) at which what
    /// the carriers carry still meets what the format asks, so when that falls with the reduction, as it does for every table row
    /// but the one-bit row (which dips by 1e-4 between 9 and 10 dB), the margin reaches <paramref name="marginDb"/> exactly when the
    /// first lattice point at or above it holds. The one-bit formats are always worked out in full.
    /// </summary>
    private static bool MayHold(int number, ReadOnlySpan<double> quality, double heardDriveDb, double marginDb, double driveDb)
    {
        FormatSpec s = Table[number];
        const double Lattice = (MarginHighDb - MarginLowDb) / 512;
        if (s.ConstellationBits == 1 || !(marginDb > MarginLowDb))
        {
            return true;
        }

        double k = Math.Ceiling((marginDb - MarginLowDb) / Lattice);
        if (k > 511)
        {
            return false;
        }

        while (MarginLowDb + (k * Lattice) < marginDb)
        {
            k++;
        }

        while (k > 1 && MarginLowDb + ((k - 1) * Lattice) >= marginDb)
        {
            k--;
        }

        if (k > 511)
        {
            return false;
        }

        int used = s.Carriers;
        double lift = (double)FullBandCarriers / used * Math.Pow(10.0, (driveDb - heardDriveDb) / 10.0);
        Span<double> carried = stackalloc double[FullBandCarriers];
        return CarriedSum(quality.Slice(s.FirstCarrier, used), used, lift, MarginLowDb + (k * Lattice), Gmi.Value.Row(s.ConstellationBits), carried) >= s.InfoBitsPerCarrier * used;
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
