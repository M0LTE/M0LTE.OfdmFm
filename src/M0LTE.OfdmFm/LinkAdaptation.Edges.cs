namespace M0LTE.OfdmFm;

// What a path passes: the learned top and low edges, how they narrow and widen, and what a probe adds (docs/adaptation-protocol.md, "Edges").
//
// The two edges are learned apart, each as a step of the format number (FormatSpec.Top and FormatSpec.Low), and compared by transform bin, never by a frequency.
//   Narrowing takes two measurements that agree, because a step in one can be a fade, an interferer or noise.
//   Widening takes three decoded bursts running, or two probes, that show more within reach.
//   A probe also sets ProbeTop by itself: the widest top it saw arrive. That is not a learned edge, and a decoded burst or the next probe replaces it.
public sealed partial class LinkAdaptation
{
    /// <summary>How far below the passband a top's own tones may be and still count as passed, dB. 14 dB leaves a slope that still has some way to fall its top, and cuts a filter's stopband.</summary>
    private const double MaxTopDropDb = 14.0;

    /// <summary>
    /// How far below the passband the tones past a learned edge may be and still be taken as within reach, dB. It is below <see cref="MaxTopDropDb"/> so that a path between the two is
    /// neither narrowed nor widened: the edge cannot chase it.
    /// </summary>
    private const double WidenReachDb = 8.0;

    /// <summary>Decoded bursts in a row that must show more within reach before an edge moves out.</summary>
    private const int WidenBursts = 3;

    /// <summary>How far below the passband the tones beyond a top must be before it is taken as an edge, dB.</summary>
    private const double MinBeyondDropDb = 3.0;

    /// <summary>
    /// How much lower the tones beyond must be than the top's own, dB. They are 1.2 to 1.4 times as high, over which a tilt of 6 or 12 dB an octave falls 2.4 or 4.8 dB and never reaches this; a
    /// filter's corner does.
    /// </summary>
    private const double MinStepDb = 6.0;

    /// <summary>
    /// The same for a probe, dB: a wall, and not a slope however steep. The recommendation counts every tone at the level the probe gave it, so a probe has only to close what is behind a wall, where
    /// what little comes through is ringing. A receiver measured to fall 20 dB an octave drops 8 dB here and still had 25 dB on its last tones; a measured cliff drops 30 (M0LTE.OfdmFm#158).
    /// </summary>
    private const double WallStepDb = 15.0;

    /// <summary>How far below the passband the lowest tones may be before they are cut off, dB, and how far below it a low edge's own first tones may be to be the one taken.</summary>
    private const double LowCutDb = 15.0;
    private const double LowEdgeWithinDb = 12.0;

    /// <summary>Tones a top edge is judged by: the last eight it uses. And tones a low edge is judged by: the first four it uses.</summary>
    private const int TopTones = 8;
    private const int LowTones = 4;

    /// <summary>The fewest tones the stretch beyond a top is judged by.</summary>
    private const int FewestBeyond = 6;

    /// <summary>
    /// Seconds a proposed edge must wait for a second measurement to agree before it is taken as the path's. Two measurements of one fade or one
    /// interferer that straddles two bursts are not independent evidence, so a proposal is not confirmed by one this soon after the first.
    /// </summary>
    private const double NarrowGapSeconds = 2.0;

    /// <summary>
    /// Seconds a proposed edge waits for its second measurement. One older than this is stale: the path has had time to change, so a later one
    /// starts the evidence again rather than confirming something measured a minute ago.
    /// </summary>
    private const double NarrowAgeSeconds = 60.0;

    /// <summary>The same between two probes, which come five minutes apart: ten minutes, as a neighbour is forgotten.</summary>
    private const double ProbeAgeSeconds = ForgetSeconds;

    /// <summary>How far apart, as a ratio of their frequencies, two proposed tops may be and still be the same edge.</summary>
    private const double TopsAgreeRatio = 1.5;

    // The passband is judged by the tones from 0.5 to 2.5 kHz, inside every band the trial radios carry.
    private static readonly int PassbandFirst = CarrierAtOrAbove(500.0);
    private static readonly int PassbandLast = CarrierAtOrBelow(2500.0);

    /// <summary>The last tone of its lowest part, 0.5 to 1 kHz, which every top reaches.</summary>
    private static readonly int PassbandLowestLast = CarrierAtOrBelow(1000.0);

    /// <summary>The carrier of each top edge's last tone, and of each low edge's first.</summary>
    private static readonly int[] TopLastCarrier = [.. Enumerable.Range(0, StandardFormats.Tops).Select(t => StandardFormats.Describe(StandardFormats.Number(0, t, 0)).LastBin - StandardFormats.FirstToneBin)];
    private static readonly int[] LowFirstCarrier = [.. Enumerable.Range(0, StandardFormats.Lows).Select(l => StandardFormats.Describe(StandardFormats.Number(l, 0, 0)).FirstCarrier)];

    /// <summary>The tones beyond each top that show whether it is an edge: from 1.2 to 1.4 times the bin of its last, and from 1.1 where a measurement stops short of that.</summary>
    private static readonly (int Near, int From, int To)[] Beyond = [.. Enumerable.Range(0, StandardFormats.Tops).Select(t =>
    {
        int bin = TopLastCarrier[t] + StandardFormats.FirstToneBin;
        return ((int)Math.Ceiling(1.1 * bin) - StandardFormats.FirstToneBin, (int)Math.Ceiling(1.2 * bin) - StandardFormats.FirstToneBin, (int)Math.Floor(1.4 * bin) - StandardFormats.FirstToneBin);
    })];

    private readonly double[] levels = new double[Carriers];
    private readonly double[] shown = new double[Carriers];
    private readonly double[] upTo = new double[Carriers];

    /// <summary>The widest top whose formats open as <paramref name="opening"/> does.</summary>
    internal static int WidestTopOpening(FormatOpening opening)
    {
        int top = 0;
        while (StandardFormats.OpeningOfTop(top) != opening)
        {
            top++;
        }

        return top;
    }

    /// <summary>
    /// What may be recommended to a neighbour now. Any low edge from the learned one up. Any top that opens as the learned one does or narrower, because the profile counts every tone past the learned
    /// top as nothing: a wider format then holds only on tones the path is known to pass, and its opening is one already being found (M0LTE.OfdmFm#152, #158). Nothing wider than the last probe showed
    /// open, and no opening that is left out.
    /// </summary>
    private static StandardFormats.Choosing AllowedFrom(LinkNeighbour nb, double now)
    {
        int widest = Math.Max(WidestTopOpening(StandardFormats.OpeningOfTop(nb.TopEdge)), nb.ProbeTop);

        // an opening their key-up would leave no whole training symbol of would not be found, and nothing would say why (M0LTE.OfdmFm#133)
        int leftOut = Math.Max(OpeningsLeftOut(nb, now), FirstOpeningAfterCut(nb.OpeningCut));
        if (leftOut != 0)
        {
            widest = Math.Max(widest, WidestTopOpening((FormatOpening)leftOut));
        }

        return new StandardFormats.Choosing(widest, nb.LowEdge, nb.TransmitLimits, AsStation: true, FirstListOnly: !nb.Classified);
    }

    // ---- a measured burst ----

    /// <summary>
    /// Proposes edges from the shape of the burst just measured. The burst's own quality is used, not the running estimate, because that mixes decoded payloads with coarse failed openings and a step
    /// between the two is not a property of the path. A burst that stops short of the tones beyond a top says nothing about it, so a narrow burst never narrows the edge; only one that reaches past
    /// it can.
    /// </summary>
    private void LearnEdges(LinkNeighbour nb, ReadOnlySpan<double> quality, double footingDb, double now)
    {
        for (int i = 0; i < Carriers; i++)
        {
            shown[i] = double.IsNaN(quality[i]) ? double.NaN : (10 * Math.Log10(Math.Max(quality[i], 1e-30))) - footingDb;
        }

        double level = PassbandLevel(shown);
        if (double.IsNaN(level))
        {
            return;
        }

        int top = WidestWithin(shown, level, MaxTopDropDb);
        if (top >= 0)
        {
            ProposeTop(nb, shown, top, level, now, fromProbe: false);
        }

        for (int low = 0; low < StandardFormats.Lows; low++)
        {
            double lowest = LowLevel(shown, low);
            if (double.IsNaN(lowest))
            {
                continue;
            }

            // the lowest step this burst measures: a payload that starts higher says nothing about the tones under it
            ProposeLow(nb, shown, low, lowest, level, now, fromProbe: false);
            break;
        }
    }

    private void ProposeTop(LinkNeighbour nb, ReadOnlySpan<double> db, int top, double level, double now, bool fromProbe)
    {
        if (IsEdge(db, top, level, fromProbe ? WallStepDb : MinStepDb))
        {
            NarrowTop(nb, top, now, fromProbe);
        }
        else if (top < nb.NarrowTop)
        {
            // it passes more than was proposed, with no edge there
            nb.NarrowTop = 0;
        }
    }

    private static void ProposeLow(LinkNeighbour nb, ReadOnlySpan<double> db, int measured, double lowest, double level, double now, bool fromProbe)
    {
        if (lowest >= level - LowCutDb)
        {
            if (measured < nb.RaisedLow)
            {
                nb.RaisedLow = 0;
            }

            return;
        }

        int low = measured;
        while (low < StandardFormats.Lows - 1 && !(LowLevel(db, low) >= level - LowEdgeWithinDb))
        {
            low++;
        }

        RaiseLow(nb, low, now, fromProbe);
    }

    /// <summary>
    /// Takes one measurement's word that the path ends at <paramref name="top"/>, and narrows the learned edge only when a second agrees, at least <see cref="NarrowGapSeconds"/> later: a step in one
    /// can be a fade, an interferer or its own noise. The narrower of the two is taken, because a narrower format's payload says nothing of what is above it, so an edge learned too wide would not be
    /// put right. A proposal ages out, and one of a different edge starts the evidence again.
    /// </summary>
    private static void NarrowTop(LinkNeighbour nb, int top, double now, bool fromProbe)
    {
        if (top <= nb.TopEdge)
        {
            nb.NarrowTop = 0;
            return;
        }

        double age = now - nb.NarrowTopAt;
        if (nb.NarrowTop == 0 || age > (fromProbe && nb.NarrowTopFromProbe ? ProbeAgeSeconds : NarrowAgeSeconds) || !TopsAgree(top, nb.NarrowTop))
        {
            nb.NarrowTop = top;
            nb.NarrowTopAt = now;
            nb.NarrowTopFromProbe = fromProbe;
            return;
        }

        if (age < NarrowGapSeconds)
        {
            return;
        }

        nb.TopEdge = Math.Max(nb.NarrowTop, top);
        nb.NarrowTop = 0;
        nb.WidenRun = 0;
    }

    /// <summary>
    /// The low edge's counterpart to <see cref="NarrowTop"/>. Two proposals agree when they are one step apart or none, and the lower is taken: an edge left a step low can still be raised by a later pair.
    /// </summary>
    private static void RaiseLow(LinkNeighbour nb, int low, double now, bool fromProbe)
    {
        if (low <= nb.LowEdge)
        {
            nb.RaisedLow = 0;
            return;
        }

        double age = now - nb.RaisedLowAt;
        if (nb.RaisedLow == 0 || age > (fromProbe && nb.RaisedLowFromProbe ? ProbeAgeSeconds : NarrowAgeSeconds) || Math.Abs(low - nb.RaisedLow) > 1)
        {
            nb.RaisedLow = low;
            nb.RaisedLowAt = now;
            nb.RaisedLowFromProbe = fromProbe;
            return;
        }

        if (age < NarrowGapSeconds)
        {
            return;
        }

        nb.LowEdge = Math.Max(nb.LowEdge, Math.Min(nb.RaisedLow, low));
        nb.RaisedLow = 0;
        nb.LowerRun = 0;
    }

    // ---- a decoded burst's opening, which reaches past its payload ----

    /// <summary>
    /// Moves an edge out when the openings of <see cref="WidenBursts"/> decoded bursts running show more of the path within reach of the passband: the top straight to the narrowest of the tops they
    /// show, the low edge down one step. The opening is what reaches past a payload: a 2 kHz format opens up to 3 kHz, and a 4 kHz or wider format on the full band. One that shows less clears the
    /// run; one that does not reach past the edge says nothing either way. Payload and opening are put on the same footing before they are compared.
    /// </summary>
    /// <param name="nb">The neighbour.</param>
    /// <param name="format">The burst's format.</param>
    /// <param name="quality">Its payload's quality.</param>
    /// <param name="opening">Its opening's quality where the payload did not reach.</param>
    /// <param name="openingLow">What its opening measured on each low edge's first four tones by themselves (see <see cref="PayloadPass.OpeningLowQuality"/>), or empty.</param>
    private void ConsiderWidening(LinkNeighbour nb, int format, ReadOnlySpan<double> quality, ReadOnlySpan<double> opening, ReadOnlySpan<double> openingLow)
    {
        int held = Math.Max(nb.TopEdge, nb.ProbeTop);
        if ((held == 0 && nb.LowEdge == 0) || opening.Length != Carriers)
        {
            return;
        }

        double payloadFooting = Footing(format);
        double openingFooting = Footing(format, opening: true);
        for (int i = 0; i < Carriers; i++)
        {
            double q = i < quality.Length ? quality[i] : double.NaN;
            shown[i] = !double.IsNaN(q) ? (10 * Math.Log10(Math.Max(q, 1e-30))) - payloadFooting
                : !double.IsNaN(opening[i]) ? (10 * Math.Log10(Math.Max(opening[i], 1e-30))) - openingFooting
                : double.NaN;
        }

        double level = PassbandLevel(shown);
        if (double.IsNaN(level))
        {
            return;
        }

        if (held > 0 && WidestShown(nb, held, level) is int top)
        {
            if (top == held)
            {
                nb.WidenRun = 0;
            }
            else
            {
                nb.WidenTop = nb.WidenRun == 0 ? top : Math.Max(nb.WidenTop, top);
                if (++nb.WidenRun >= WidenBursts)
                {
                    nb.WidenRun = 0;
                    nb.NarrowTop = 0;
                    nb.TopEdge = Math.Min(nb.TopEdge, nb.WidenTop);
                    nb.ProbeTop = Math.Min(nb.ProbeTop, nb.WidenTop);
                    TakeShown(nb, TopLastCarrier[held] + 1, TopLastCarrier[nb.WidenTop]);
                }
            }
        }

        if (nb.LowEdge > 0 && openingLow.Length == StandardFormats.Lows && !double.IsNaN(openingLow[nb.LowEdge - 1]))
        {
            double under = (10 * Math.Log10(Math.Max(openingLow[nb.LowEdge - 1], 1e-30))) - openingFooting;
            if (under < level - WidenReachDb)
            {
                nb.LowerRun = 0;
            }
            else if (++nb.LowerRun >= WidenBursts)
            {
                nb.LowerRun = 0;
                nb.RaisedLow = 0;
                nb.LowEdge--;
                int first = LowFirstCarrier[nb.LowEdge];
                shown.AsSpan(first, LowTones).Fill(under);
                TakeShown(nb, first, first + LowTones - 1);
            }
        }
    }

    // The widest top, from the one held out, that this burst shows within reach with everything between; the one held when the next out is short of it; null when the burst does not reach the next out.
    // Past a learned edge that is 8 dB; where only a probe holds the top, which is what it saw and not a wall, it is the 14 dB a top is passed at.
    private int? WidestShown(LinkNeighbour nb, int held, double level)
    {
        int top = held;
        while (top > 0)
        {
            double db = TopLevel(shown, top - 1);
            if (double.IsNaN(db))
            {
                return top == held ? null : top;
            }

            if (db < level - (top - 1 < nb.TopEdge ? WidenReachDb : MaxTopDropDb))
            {
                break;
            }

            top--;
        }

        return top;
    }

    // What was held as nothing, or measured while the edge stood, takes the opening's reading once the edge has moved: nothing else would raise it, since a payload goes no wider than what the estimate carries.
    private void TakeShown(LinkNeighbour nb, int from, int to)
    {
        Span<double> est = nb.Estimate;
        for (int i = from; i <= to; i++)
        {
            if (!double.IsNaN(shown[i]) && !(est[i] >= shown[i]))
            {
                est[i] = shown[i];
            }
        }
    }

    // ---- a probe ----

    /// <summary>
    /// What a measured probe says of the edges. <paramref name="quality"/> has 0 on a tone not detected and <paramref name="bound"/> the most such a tone could be.
    /// <para>By itself it sets <see cref="LinkNeighbour.ProbeTop"/>: the widest top it shows open (<see cref="WidestOpen"/>), a tone not detected counting as nothing there and the passband being the median
    /// over the tones it detected. Read any other way, a sender that sends few tones fills so little of the passband that every top looks open.</para>
    /// <para>For the learned edges a tone not detected is an upper bound. It can show that a stretch is cut off, when even the bound is low enough, and never that one is open, so a weak path whose upper
    /// tones sink out of sight is not taken for a wall. Two probes narrow an edge, and two widen one, on tones they detected.</para>
    /// </summary>
    private void LearnEdgesFromProbe(LinkNeighbour nb, ReadOnlySpan<double> quality, ReadOnlySpan<double> bound, double now)
    {
        for (int i = 0; i < Carriers; i++)
        {
            shown[i] = quality[i] > 0 ? 10 * Math.Log10(quality[i]) : double.NegativeInfinity;
            upTo[i] = quality[i] > 0 ? shown[i] : 10 * Math.Log10(Math.Max(bound[i], 1e-30));
        }

        double level = MedianDetected(shown, PassbandFirst, PassbandLast);
        if (double.IsNaN(level))
        {
            level = MedianDetected(shown, 0, Carriers - 1);
        }

        if (double.IsNaN(level))
        {
            return;
        }

        nb.ProbeTop = WidestOpen(shown, level);

        // what a payload has just been read on is there, whatever a probe near its limit of detection made of it; past a learned edge that is no evidence, since such a format holds on the tones under it
        int inUse = TopInUse(nb, now);
        if (inUse >= 0 && inUse < nb.ProbeTop)
        {
            nb.ProbeTop = inUse;
        }

        // learned edges: only when the passband itself was seen
        double passband = PassbandLevel(shown);
        if (double.IsNegativeInfinity(passband))
        {
            return;
        }

        int top = WidestWithin(upTo, passband, MaxTopDropDb);
        if (top >= 0 && !double.IsNegativeInfinity(TopLevel(shown, top)))
        {
            ProposeTop(nb, upTo, top, passband, now, fromProbe: true);
        }

        ProposeLow(nb, upTo, 0, LowLevel(upTo, 0), passband, now, fromProbe: true);

        int wider = nb.TopEdge;
        while (wider > 0 && TopLevel(shown, wider - 1) >= passband - WidenReachDb)
        {
            wider--;
        }

        bool lower = nb.LowEdge > 0 && LowLevel(shown, nb.LowEdge - 1) >= passband - WidenReachDb;
        bool paired = now - nb.ProbeAt <= ProbeAgeSeconds;
        nb.ProbeAt = now;
        if (wider < nb.TopEdge && paired && nb.ProbeWiderTop >= 0 && nb.ProbeWiderTop < nb.TopEdge)
        {
            nb.TopEdge = Math.Max(nb.ProbeWiderTop, wider);
            nb.NarrowTop = 0;
            nb.WidenRun = 0;
            wider = nb.TopEdge;
        }

        nb.ProbeWiderTop = wider < nb.TopEdge ? wider : -1;
        if (lower && paired && nb.ProbeLowerLow == nb.LowEdge - 1)
        {
            nb.LowEdge--;
            nb.RaisedLow = 0;
            nb.LowerRun = 0;
            lower = false;
        }

        nb.ProbeLowerLow = lower ? nb.LowEdge - 1 : -1;
    }

    /// <summary>The widest top, from the learned edge down, that a payload has decoded on in the last <see cref="FreshSeconds"/>, or -1.</summary>
    private static int TopInUse(LinkNeighbour nb, double now)
    {
        for (int t = nb.TopEdge; t < StandardFormats.Tops; t++)
        {
            if (now - nb.TopDecodedAt[t] <= FreshSeconds)
            {
                return t;
            }
        }

        return -1;
    }

    /// <summary>
    /// The widest top a probe shows open: its own last tones are within reach of the passband, or were at least detected with no wall under them. The noise of an FM receiver rises with frequency, and
    /// on a path that passes everything 8 kHz is some 14 dB down for that alone; what tells that from a wall is that there is no step on the way.
    /// </summary>
    private int WidestOpen(ReadOnlySpan<double> db, double level)
    {
        int top = WidestWithin(db, level, MaxTopDropDb);
        if (top < 0)
        {
            return StandardFormats.Tops - 1;
        }

        while (top > 0 && double.IsFinite(TopLevel(db, top - 1)) && !IsEdge(db, top, level, WallStepDb) && !IsEdge(db, top - 1, level, WallStepDb))
        {
            top--;
        }

        return top;
    }

    /// <summary>Whether the tones beyond a top fall away from it by a step. False when too few of them were measured to say.</summary>
    private bool IsEdge(ReadOnlySpan<double> db, int top, double level, double stepDb)
    {
        double beyond = top == 0 ? double.NaN : BeyondLevel(db, top);
        return beyond <= level - MinBeyondDropDb && beyond <= TopLevel(db, top) - stepDb;
    }

    // ---- levels ----

    /// <summary>
    /// The passband's level: the median of the tones from 0.5 to 2.5 kHz. A wall at 1 or 1.25 kHz leaves most of those behind it, and their median is then the level of the stopband; it shows as the part
    /// under 1 kHz standing further over the whole than a top may be down, which no slope does in half an octave, and that part is the passband. NaN when too few tones were measured.
    /// </summary>
    private double PassbandLevel(ReadOnlySpan<double> db)
    {
        double whole = MedianOver(db, PassbandFirst, PassbandLast, TopTones);
        double lowest = MedianOver(db, PassbandFirst, PassbandLowestLast, TopTones);
        return lowest > whole + MaxTopDropDb ? lowest : whole;
    }

    /// <summary>The widest top whose own last tones are within <paramref name="dropDb"/> of <paramref name="level"/>, of those the measurement reaches, or -1.</summary>
    private int WidestWithin(ReadOnlySpan<double> db, double level, double dropDb)
    {
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            if (TopLevel(db, top) >= level - dropDb)
            {
                return top;
            }
        }

        return -1;
    }

    /// <summary>The median of a top's last eight tones, or NaN when they were not all measured.</summary>
    private double TopLevel(ReadOnlySpan<double> db, int top) => MedianOver(db, TopLastCarrier[top] - TopTones + 1, TopLastCarrier[top], TopTones);

    /// <summary>The median of the tones that show whether a top is an edge, or NaN when too few were measured. Where the measurement stops short of 1.4 times the top, those over 1.1 times it.</summary>
    private double BeyondLevel(ReadOnlySpan<double> db, int top)
    {
        (int near, int from, int to) = Beyond[top];
        bool whole = to < Carriers && !double.IsNaN(db[to]);
        return MedianOver(db, whole ? from : near, Math.Min(to, Carriers - 1), FewestBeyond);
    }

    /// <summary>The median of a low edge's first four tones, or NaN when they were not all measured.</summary>
    private static double LowLevel(ReadOnlySpan<double> db, int low)
    {
        Span<double> four = stackalloc double[LowTones];
        db.Slice(LowFirstCarrier[low], LowTones).CopyTo(four);
        foreach (double v in four)
        {
            if (double.IsNaN(v))
            {
                return double.NaN;
            }
        }

        return Median(four);
    }

    /// <summary>The median of the tones measured from <paramref name="from"/> to <paramref name="to"/>, both counted, or NaN when fewer than <paramref name="fewest"/> were. A tone looked for and not found is the lowest there is.</summary>
    private double MedianOver(ReadOnlySpan<double> db, int from, int to, int fewest)
    {
        int n = 0;
        for (int i = Math.Max(from, 0); i <= to; i++)
        {
            if (!double.IsNaN(db[i]))
            {
                levels[n++] = db[i];
            }
        }

        return n < fewest ? double.NaN : Median(levels.AsSpan(0, n));
    }

    private double MedianDetected(ReadOnlySpan<double> db, int from, int to)
    {
        int n = 0;
        for (int i = from; i <= to; i++)
        {
            if (double.IsFinite(db[i]))
            {
                levels[n++] = db[i];
            }
        }

        return n < TopTones ? double.NaN : Median(levels.AsSpan(0, n));
    }

    // Sorts what it is given. Two of nothing average to nothing.
    private static double Median(Span<double> x)
    {
        x.Sort();
        int m = x.Length;
        return (m & 1) == 1 || x[m / 2].Equals(x[(m / 2) - 1]) ? x[m / 2] : (x[(m / 2) - 1] + x[m / 2]) / 2;
    }

    private static bool TopsAgree(int a, int b) => StandardFormats.TopHz(Math.Min(a, b)) <= TopsAgreeRatio * StandardFormats.TopHz(Math.Max(a, b));

    private static int CarrierAtOrAbove(double hz) => (int)Math.Ceiling(hz / StandardFormats.BinHz) - StandardFormats.FirstToneBin;

    private static int CarrierAtOrBelow(double hz) => (int)Math.Floor(hz / StandardFormats.BinHz) - StandardFormats.FirstToneBin;
}
