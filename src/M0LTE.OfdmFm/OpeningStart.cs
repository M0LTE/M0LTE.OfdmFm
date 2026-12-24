namespace M0LTE.OfdmFm;

/// <summary>
/// How much of a burst's opening arrived (M0LTE.OfdmFm#133). A transmitter that is slow to key loses the start of what it sends: the first training symbols are missing, or the last of them to be
/// cut is there in part. A receiver that takes such an opening for a whole one averages the missing symbols into the channel and reads a strong path as a weak one. This finds the first training
/// symbol that is whole, so that everything learned from the opening comes from the symbols that are there.
/// </summary>
/// <remarks>
/// <para>The header's symbols are the reference: the header was read, so its symbols are known and they arrived. Each training symbol, from the last back to the first, is compared with the
/// reference: how much of the known symbol is there, as a share of the level the reference has on the same carriers. A symbol that is whole joins the reference and the walk goes on; the first
/// that is not ends it, and it and every symbol before it are left out. Only a start can be cut, so a weak symbol with a whole one before it is never looked at.</para>
/// <para>The share is worked out so that noise does not lower it: the symbol against the reference (their noise is separate, so it averages out) over the reference's own level taken between
/// neighbouring carriers (likewise). A weak signal therefore reads 1 with a wide spread, not something less than 1. The spread is measured, not assumed: the opening's carriers are taken in
/// <see cref="Groups"/> runs, and the share must be under <see cref="WholeLevel"/> by <see cref="Deviations"/> times what the runs' disagreement allows for a whole symbol in the same noise
/// (a header symbol against the others), and by <see cref="OwnDeviations"/> times its own. A weak opening, or one with something on part of its band, disagrees with itself and is left whole. Each run's product is taken by size, so a sample clock that drifts across the opening does not read as a missing part.</para>
/// </remarks>
internal static class OpeningStart
{
    /// <summary>The share of a training symbol that must be there for it to count as whole. A symbol that has lost a tenth is 4 ms short and caps what the opening can read near 20 dB.</summary>
    internal const double WholeLevel = 0.9;

    /// <summary>How many times the measured spread a symbol's share must be under <see cref="WholeLevel"/> before it is called cut: 4, about one whole symbol in four hundred with seven degrees of freedom.</summary>
    internal const double Deviations = 4.0;

    /// <summary>
    /// How many times its own spread a symbol's share must also be under <see cref="WholeLevel"/>, where the noise's spread is known from the header symbols: 2. A symbol with part of it
    /// missing disagrees with itself from run to run, because what is missing spills between its carriers, so its own spread is wide for a reason that is no doubt about the cut; held to
    /// four times it, a start 12 ms short went unseen on the two long openings. A symbol with another station over it also disagrees with itself, about a share near 1, and stays whole.
    /// </summary>
    internal const double OwnDeviations = 2.0;

    /// <summary>The share under which a symbol counts as not there at all: a tenth. A key-up leaves nothing of the symbols before the one it cuts; a fade leaves them weak. At a quarter, the null of a deep slow fade (a reflection at 0.9, 3 Hz), which is sharp and is followed by a broad level top, passed for a key-up on one burst in twenty.</summary>
    internal const double AbsentLevel = 0.1;

    /// <summary>How far from the others' level a symbol after the cut may stand, either way, and the burst still be at one steady level: 0.15. Flutter moves it more than that from one symbol to the next.</summary>
    internal const double LevelBand = 0.15;

    /// <summary>The runs of carriers the opening is taken in to measure the spread.</summary>
    internal const int Groups = 8;

    private const int Carriers = BurstRenderer.Carriers;

    /// <summary>
    /// The first whole training symbol of an opening, 0 when all of it arrived and <paramref name="training"/> when none of the training did.
    /// </summary>
    /// <param name="yRe">The opening as received, real parts: training symbols then header symbols, 333 carriers each.</param>
    /// <param name="yIm">Imaginary parts.</param>
    /// <param name="knownRe">The opening as sent, laid out the same way.</param>
    /// <param name="knownIm">Imaginary parts.</param>
    /// <param name="training">Training symbols in the opening.</param>
    /// <param name="header">Header symbols in the opening.</param>
    /// <param name="carriers">Carriers the opening uses.</param>
    /// <param name="cutSamples">How much of the opening is missing, in samples: the shares not there, summed over the symbols left out. 0 when the opening is whole.</param>
    internal static int Find(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, int training, int header, int carriers, out int cutSamples) =>
        Find(yRe, yIm, knownRe, knownIm, training, header, carriers, out cutSamples, out _);

    /// <summary>
    /// As <see cref="Find(ReadOnlySpan{double}, ReadOnlySpan{double}, ReadOnlySpan{double}, ReadOnlySpan{double}, int, int, int, out int)"/>, saying also whether the shortfall has the
    /// shape a slow key-up leaves (<paramref name="keyUp"/>): nothing, then at most one symbol in part, then the burst at one steady level. A fade is not that shape. It dips and
    /// climbs, so the symbols before the first whole one are weak, not absent, and the symbols after it are not level with each other. Only a shortfall of that shape is ever taken
    /// for the sender's key-up; anything else is the path's own and is left in what the burst says about the path. A shortfall of less than one whole symbol has no absent symbol to
    /// show, cannot be told from a fade, and is not called a key-up's.
    /// </summary>
    internal static int Find(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, int training, int header, int carriers, out int cutSamples, out bool keyUp)
    {
        keyUp = false;
        cutSamples = 0;
        if (training < 1 || header < 1 || carriers < 2 * Groups)
        {
            return 0;
        }

        Span<double> sumRe = stackalloc double[Carriers];
        Span<double> sumIm = stackalloc double[Carriers];
        Span<double> zRe = stackalloc double[Carriers];
        Span<double> zIm = stackalloc double[Carriers];
        sumRe.Clear();
        sumIm.Clear();
        for (int k = training; k < training + header; k++)
        {
            Observe(yRe, yIm, knownRe, knownIm, k, carriers, zRe, zIm);
            for (int c = 0; c < carriers; c++)
            {
                sumRe[c] += zRe[c];
                sumIm[c] += zIm[c];
            }
        }

        // What the noise does to a whole symbol's share: the last header symbol against the others, when there are others. With one header symbol there is nothing to compare, and the
        // symbol's own spread is all there is.
        double noiseSpread = double.NaN;
        if (header >= 2)
        {
            Span<double> restRe = stackalloc double[Carriers];
            Span<double> restIm = stackalloc double[Carriers];
            Observe(yRe, yIm, knownRe, knownIm, training + header - 1, carriers, zRe, zIm);
            for (int c = 0; c < carriers; c++)
            {
                restRe[c] = sumRe[c] - zRe[c];
                restIm[c] = sumIm[c] - zIm[c];
            }

            Share(zRe, zIm, restRe, restIm, header - 1, carriers, out noiseSpread);
        }

        int members = header;
        int first = training;
        for (int k = training - 1; k >= 0; k--)
        {
            Observe(yRe, yIm, knownRe, knownIm, k, carriers, zRe, zIm);
            double share = Share(zRe, zIm, sumRe, sumIm, members, carriers, out double spread);
            bool cut = double.IsNaN(noiseSpread)
                ? share + (Deviations * spread) < WholeLevel
                : share + (Deviations * noiseSpread) < WholeLevel && share + (OwnDeviations * spread) < WholeLevel;
            if (cut)
            {
                break;
            }

            for (int c = 0; c < carriers; c++)
            {
                sumRe[c] += zRe[c];
                sumIm[c] += zIm[c];
            }

            members++;
            first = k;
        }

        double missing = 0;
        bool absentBefore = first > 0;
        for (int k = 0; k < first; k++)
        {
            Observe(yRe, yIm, knownRe, knownIm, k, carriers, zRe, zIm);
            double share = Share(zRe, zIm, sumRe, sumIm, members, carriers, out _, out double whole);
            missing += 1.0 - Math.Clamp(share, 0.0, 1.0);

            // Every symbol left out but the last must be absent, and with only one left out, that one: nothing, then a step.
            if ((k < first - 1 || first == 1) && whole >= AbsentLevel)
            {
                absentBefore = false;
            }
        }

        cutSamples = (int)Math.Round(missing * BurstRenderer.SymbolSamples);
        keyUp = absentBefore && members >= 2 && Level(yRe, yIm, knownRe, knownIm, first, training + header, carriers, sumRe, sumIm, members);
        return first;
    }

    // Whether the symbols from the first whole one on are level with each other, and seen to be: each against the others within LevelBand either way, measured to better than
    // LevelBand. In noise too deep to tell, the answer is no: a key-up is claimed on evidence, and a burst that weak loses little to a cut start.
    private static bool Level(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, int from, int to, int carriers, ReadOnlySpan<double> sumRe, ReadOnlySpan<double> sumIm, int members)
    {
        Span<double> zRe = stackalloc double[Carriers];
        Span<double> zIm = stackalloc double[Carriers];
        Span<double> restRe = stackalloc double[Carriers];
        Span<double> restIm = stackalloc double[Carriers];
        for (int k = from; k < to; k++)
        {
            Observe(yRe, yIm, knownRe, knownIm, k, carriers, zRe, zIm);
            for (int c = 0; c < carriers; c++)
            {
                restRe[c] = sumRe[c] - zRe[c];
                restIm[c] = sumIm[c] - zIm[c];
            }

            double share = Share(zRe, zIm, restRe, restIm, members - 1, carriers, out double spread);
            if (Math.Abs(share - 1.0) > LevelBand || spread > LevelBand)
            {
                return false;
            }
        }

        return true;
    }

    // What one symbol says the channel is on each carrier: the received carrier over the known one.
    private static void Observe(ReadOnlySpan<double> yRe, ReadOnlySpan<double> yIm, ReadOnlySpan<double> knownRe, ReadOnlySpan<double> knownIm, int symbol, int carriers, Span<double> zRe, Span<double> zIm)
    {
        int row = symbol * Carriers;
        for (int c = 0; c < carriers; c++)
        {
            double xr = knownRe[row + c];
            double xi = knownIm[row + c];
            double p = Math.Max((xr * xr) + (xi * xi), 1e-30);
            double ar = yRe[row + c];
            double ai = yIm[row + c];
            zRe[c] = ((ar * xr) + (ai * xi)) / p;
            zIm[c] = ((ai * xr) - (ar * xi)) / p;
        }
    }

    // The share of a symbol that is there, against the sum of the reference's members, and the spread the runs of carriers give it.
    private static double Share(ReadOnlySpan<double> zRe, ReadOnlySpan<double> zIm, ReadOnlySpan<double> sumRe, ReadOnlySpan<double> sumIm, int members, int carriers, out double spread) =>
        Share(zRe, zIm, sumRe, sumIm, members, carriers, out spread, out _);

    // The same, with the share taken over the whole band in one sum as well. Run by run, a symbol that is not there still reads a little there, because each run's product is taken
    // by size and noise has a size; over the whole band at once the noise averages down seven times further, which is what "absent" is judged by.
    private static double Share(ReadOnlySpan<double> zRe, ReadOnlySpan<double> zIm, ReadOnlySpan<double> sumRe, ReadOnlySpan<double> sumIm, int members, int carriers, out double spread, out double whole)
    {
        double wholeRe = 0;
        double wholeIm = 0;
        whole = 1.0;
        Span<double> num = stackalloc double[Groups];
        Span<double> den = stackalloc double[Groups];
        double numAll = 0;
        double denAll = 0;
        for (int g = 0; g < Groups; g++)
        {
            int from = g * carriers / Groups;
            int to = (g + 1) * carriers / Groups;
            double pr = 0;
            double pi = 0;
            double level = 0;
            for (int c = from; c < to; c++)
            {
                // the symbol times the conjugate of the reference
                pr += (zRe[c] * sumRe[c]) + (zIm[c] * sumIm[c]);
                pi += (zIm[c] * sumRe[c]) - (zRe[c] * sumIm[c]);

                // the reference against its neighbouring carrier: its level without its noise
                int n = c + 1 < carriers ? c + 1 : c - 1;
                level += (sumRe[c] * sumRe[n]) + (sumIm[c] * sumIm[n]);
            }

            wholeRe += pr;
            wholeIm += pi;
            num[g] = Math.Sqrt((pr * pr) + (pi * pi)) / members;
            den[g] = level / ((double)members * members);
            numAll += num[g];
            denAll += den[g];
        }

        if (!(denAll > 0))
        {
            // No reference to speak of: nothing can be said, and the symbol is left whole.
            spread = double.PositiveInfinity;
            return 1.0;
        }

        double share = numAll / denAll;
        whole = Math.Sqrt((wholeRe * wholeRe) + (wholeIm * wholeIm)) / members / denAll;
        double squares = 0;
        for (int g = 0; g < Groups; g++)
        {
            double r = num[g] - (share * den[g]);
            squares += r * r;
        }

        spread = Math.Sqrt(squares * Groups / (Groups - 1)) / denAll;
        return share;
    }
}
