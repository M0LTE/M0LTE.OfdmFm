namespace M0LTE.OfdmFm;

/// <summary>A recommendation as a report carries it: the format, or none when the sender has nothing to recommend yet, whether the burst it answers failed, and, when it failed, whether the failure is not held against the path.</summary>
public readonly record struct LinkReport(int? Format, bool Failed, bool NotHeld = false);

/// <summary>
/// What a failed burst is put down to, from what the receiver measured. The weaker path, flutter and too ambitious rows change the path's figures; the hit rows do not.
/// The thresholds that separate them are starting values, stated with each in <see cref="LinkAdaptation.Classify"/>.
/// </summary>
internal enum LossClass
{
    /// <summary>Not classified: the recorded prototype vectors and a caller that gives no classification use the old sudden rule.</summary>
    Unknown,

    /// <summary>The payload decoded.</summary>
    Decoded,

    /// <summary>The signal is down across the band at the opening: the path is weaker.</summary>
    WeakerPath,

    /// <summary>The quality moves up and down within the burst: flutter, which widens the margin rather than failing the format.</summary>
    Flutter,

    /// <summary>A few isolated bad symbols in an otherwise clean payload: something landed on it.</summary>
    IsolatedSymbols,

    /// <summary>Quality clean and then bad to the end: the existing sudden judgement.</summary>
    Sudden,

    /// <summary>The opening was as good as ever and the payload failed at a format that worked in the last 30 s: something landed on it at the start.</summary>
    HitAtStart,

    /// <summary>The opening was as good as ever and the payload failed at a format not shown to work: the format was too ambitious.</summary>
    TooAmbitious,
}

/// <summary>The format for the next burst to a neighbour, and whether to set "report wanted" in it.</summary>
public readonly record struct LinkChoice(int Format, bool ReportWanted);

/// <summary>Where the doubt about an opening that was found before stands.</summary>
internal enum DoubtState
{
    /// <summary>There is none.</summary>
    None,

    /// <summary>This station's queries went unanswered: the opening is not asked for until anything at all is heard from them.</summary>
    LeftOut,

    /// <summary>They have been heard, so it is asked for again, but no report has told them yet.</summary>
    ToBeAsked,

    /// <summary>A report has told them, and it has not been found since. Whether they heard the report is not known.</summary>
    Asked,
}

/// <summary>The doubt about one opening of a neighbour's, found before and then missed.</summary>
internal struct OpeningDoubt
{
    /// <summary>Where it stands.</summary>
    public DoubtState State;

    /// <summary>They had been asked again when this station's queries next went unanswered. That may be a second outage in which the ask was lost, so it counts only when they are heard.</summary>
    public bool AskedBeforeSilence;

    /// <summary>An ask has gone unfound: they were asked, then silent, then heard with a narrower opening.</summary>
    public bool WentUnfound;

    /// <summary>When a query of theirs that opened a step narrower was last heard, seconds, or null.</summary>
    public double? QueriedAt;
}

/// <summary>
/// What one station holds of one other station (the prototype's <c>Neighbour</c>), in both roles. As a receiver: a running estimate
/// of quality on each carrier, a margin steered by results, and the format it recommends. As a sender: the last report received
/// and when, and what silence has done. Held and changed by <see cref="LinkAdaptation"/> only; read it to see what is known.
/// </summary>
public sealed class LinkNeighbour
{
    private readonly double[] db = new double[StandardFormats.FullBandCarriers];

    internal LinkNeighbour() => Reset();

    /// <summary>Quality on each of the 333 carriers, in dB, as a full-band burst at full drive would show it; NaN where nothing has been measured.</summary>
    public ReadOnlySpan<double> EstimateDb => db;

    /// <summary>The margin, dB: where the recommendation keeps from the edge of what a format holds.</summary>
    public double Margin { get; internal set; }

    /// <summary>The format last recommended to them.</summary>
    public int? Recommended { get; internal set; }

    /// <summary>A faster format waiting for its second burst running.</summary>
    public int? Pending { get; internal set; }

    /// <summary>When they were last heard: a data burst of theirs to anyone, or a report to this station (seconds).</summary>
    public double? LastHeard { get; internal set; }

    /// <summary>How many recent measured turn-rounds are held for the median and the high: the latest sixteen, then the oldest is replaced. Each value is the gap less the per-format decode estimate of the burst it answered, so it can be carried to another burst's decode.</summary>
    internal const int TurnWindow = 16;

    private readonly double[] _turns = new double[TurnWindow];
    private int _turnNext;

    /// <summary>How many of the window's places hold a measured turn-round excess, 0 to <see cref="TurnWindow"/>.</summary>
    internal int TurnCount { get; private set; }

    /// <summary>The median of the recent turn-rounds' excess over the decode estimate, seconds, or null before one.</summary>
    internal double? TurnMedianSeconds { get; private set; }

    /// <summary>The high of the recent turn-rounds' excess over the decode estimate, seconds, or null before one.</summary>
    internal double? TurnHighSeconds { get; private set; }

    /// <summary>Adds one measured turn-round's excess over the decode estimate of the burst it answered to the window and recomputes the median and the high.</summary>
    internal void AddTurn(double seconds)
    {
        if (!(seconds >= 0) || double.IsInfinity(seconds))
        {
            return;
        }

        _turns[_turnNext] = seconds;
        _turnNext = (_turnNext + 1) % TurnWindow;
        if (TurnCount < TurnWindow)
        {
            TurnCount++;
        }

        Span<double> sorted = stackalloc double[TurnCount];
        _turns.AsSpan(0, TurnCount).CopyTo(sorted);
        sorted.Sort();
        TurnMedianSeconds = (TurnCount & 1) == 1 ? sorted[TurnCount / 2] : (sorted[(TurnCount / 2) - 1] + sorted[TurnCount / 2]) / 2.0;
        TurnHighSeconds = sorted[^1];
    }

    /// <summary>The recommendation they were last sent, in a prelude or a report.</summary>
    public int? Told { get; internal set; }

    /// <summary>After a failure: nothing faster than this until two bursts running decode.</summary>
    public int? Cap { get; internal set; }

    /// <summary>Bursts decoded running.</summary>
    public int Good { get; internal set; }

    /// <summary>Failures put down to a format too ambitious at a rate that has not worked from them, the first and each after it with the path measuring no clearly better than at the one before: 0 when none is held (#135).</summary>
    internal int FailedRepeats { get; set; }

    /// <summary>
    /// While a rate that has not worked is held back: nothing faster than this, apart from the cap, until <see cref="LinkAdaptation.RepeatWait"/> bursts have decoded since its latest failure, or two have
    /// with the path measuring <see cref="LinkAdaptation.DropDb"/> better than when it was chosen (#135). Null when none is held.
    /// </summary>
    internal int? Hold { get; set; }

    /// <summary>Bursts decoded since the failure that set or renewed <see cref="Hold"/>.</summary>
    internal int HoldGood { get; set; }

    /// <summary>What the recommendation may not exceed: the slower of the cap and the hold, or null.</summary>
    internal int? Ceiling => Cap is int c && Hold is int h ? (StandardFormats.Rate(h) < StandardFormats.Rate(c) ? h : c) : Cap ?? Hold;

    /// <summary>The estimate's mean, dB, when the latest of those formats was chosen, before its failure moved it: two bursts lift the cap, and a further failure is not a repeat, once the path measures <see cref="LinkAdaptation.DropDb"/> better (#135). NaN when none is held.</summary>
    internal double FailedLevelDb { get; set; }

    /// <summary>Bursts from them that decoded, and that failed with nothing put down to another signal, at each format since the record began, both halved at a rate once together they pass 64: a rate that has decoded at least as often as it failed has worked, and its failure waits only the usual two bursts (#135).</summary>
    internal readonly int[] DecodedCount = new int[StandardFormats.Count];

    internal readonly int[] FailedCount = new int[StandardFormats.Count];

    /// <summary>When each format last decoded from them, seconds, or -infinity: the cap after a failure is the fastest rate under it that decoded in the last <see cref="LinkAdaptation.FreshSeconds"/>, in whatever band (#135).</summary>
    internal readonly double[] DecodedAt = new double[StandardFormats.Count];

    /// <summary>Data bursts from them decoded running, broken by any failure, held or not: what a failure needs before it to be put down to a hit at the start (#123).</summary>
    internal int DecodedRun { get; set; }

    /// <summary>
    /// The lead-in this station puts in front of its bursts to them, samples: the renderer's default until their key-up is learned (packet-net/pdn-soundmodem#890). A property of their radio and this one's,
    /// so it outlasts the ten-minute silence that resets the rest of the record; it goes only when the number changes hands.
    /// </summary>
    internal int LeadSamples { get; set; } = BurstRenderer.DefaultLeadSamples;

    /// <summary>Data bursts sent to them at <see cref="LeadSamples"/> since it last changed: a Lead item is only acted on once the bursts it measured were sent at the lead now in use.</summary>
    internal int LeadBurstsSent { get; set; }

    /// <summary>The smallest key-up lead measured on their bursts to this station since the last Lead item went to them, samples, how many were measured, and the latest.</summary>
    internal int LeadSeenMin { get; set; }

    internal int LeadSeenCount { get; set; }

    internal int LeadSeenLast { get; set; }

    /// <summary>The value of the last Lead item sent to them, or -1000 before one, and how many times running it has gone: an unchanged value goes twice and then not again.</summary>
    internal int LeadSentValue { get; set; }

    internal int LeadSentRepeats { get; set; }

    /// <summary>Answers to them lost in a row, as their queries showed, with no sign between that they heard this station: three grow the lead-in.</summary>
    internal int LeadMisses { get; set; }

    /// <summary>When the latest of <see cref="LeadMisses"/> was seen, samples: one more than 75 s later starts the run again.</summary>
    internal long LeadMissAt { get; set; }

    /// <summary>The lead-in grew from lost answers and the margin step is owed: the first sign that they heard this station adds it.</summary>
    internal bool LeadMarginOwed { get; set; }

    /// <summary>
    /// The lead-in before it was last lengthened on a figure below nothing (they measured the start of this station's bursts as missing), or 0 when it has not been, and that figure, samples.
    /// Kept with <see cref="LeadSamples"/>: if their next figure shows the lengthening did not help, it is undone.
    /// </summary>
    internal int LeadBeforeCut { get; set; }

    internal int LeadCutSeen { get; set; }

    /// <summary>A lengthening on a figure below nothing did not help and was undone: such figures from them are left alone until this time, seconds. Kept with <see cref="LeadSamples"/>.</summary>
    internal double LeadCutBarredUntil { get; set; }

    /// <summary>
    /// The lead-in before the far end's figures lengthened it, or 0: tried again now and then on a report, when the next trial is due and how long the wait has grown to, seconds, and
    /// whether a trial is out and unanswered. Kept with <see cref="LeadSamples"/>.
    /// </summary>
    internal int LeadShort { get; set; }

    internal double LeadTrialAt { get; set; }

    internal double LeadTrialWait { get; set; }

    internal bool LeadTrialPending { get; set; }

    /// <summary>
    /// How much of the opening of their latest burst to this station did not arrive, samples (0: all of it did). Until a burst of theirs to this station has been read, the figure is from
    /// their latest burst to anyone. A receiver does not recommend an opening that a start cut this far would leave with no whole training symbol.
    /// </summary>
    internal int OpeningCut { get; set; }

    /// <summary>Whether <see cref="OpeningCut"/> is from a burst addressed to this station, which went at the lead-in they keep for it.</summary>
    internal bool OpeningCutOwn { get; set; }

    /// <summary>How much of the opening was missing from their burst before this one, samples: of their bursts to this station, and of their bursts to anyone else. What the next is compared with.</summary>
    internal int CutBeforeOwn { get; set; }

    internal int CutBeforeOther { get; set; }

    /// <summary>How long after its carrier indication this station's receiver lets their audio through, samples, as their cut bursts have shown; 0 until one has. Taken off every lead timed against the carrier edge.</summary>
    internal int LeadEdgeLate { get; set; }

    /// <summary>Whole bursts of theirs to this station running, with no carrier edge to time them against: three drop the figures kept for the next Lead item that say the start was missing.</summary>
    internal int LeadWholeRun { get; set; }

    /// <summary>A burst of theirs to this station has arrived whole since the record began: from then on one short start no longer holds the short openings back, only two running.</summary>
    internal bool WholeSeen { get; set; }

    /// <summary>Bursts that have gone into the estimate (restarted after <see cref="LinkAdaptation.FreshSeconds"/> without one).</summary>
    public int Measures { get; internal set; }

    /// <summary>When the last of them did (seconds).</summary>
    public double? MeasuredAt { get; internal set; }

    /// <summary>The format last recommended to this station by them, or null.</summary>
    public int? ReportFormat { get; internal set; }

    /// <summary>When that report arrived (seconds), or null.</summary>
    public double? ReportTime { get; internal set; }

    /// <summary>Whether that report said its failure was not held against the path. For the trace and the tests; the sender's format rule obeys the recommendation either way.</summary>
    public bool ReportNotHeld { get; internal set; }

    /// <summary>Bursts that asked for a report and got none since the last report that gave a recommendation.</summary>
    public int Silences { get; internal set; }

    /// <summary>Bursts sent to them since anything at all was heard from them.</summary>
    public int Unanswered { get; internal set; }

    /// <summary>The format of the last data burst from them that decoded, and when, for telling a hit at the start from a format too ambitious.</summary>
    internal int? LastDecodedFormat { get; set; }

    internal double? LastDecodedAt { get; set; }

    /// <summary>How much successive decoded bursts differ, in dB: the spread the margin is widened by for a path that moves. A starting figure.</summary>
    public double SteadinessDb { get; internal set; }

    internal double LastMeanDb { get; set; }

    internal bool HaveMean { get; set; }

    /// <summary>Whether the receiver's classification is in use for this neighbour. The public <c>HeardData</c> call leaves it false and keeps the prototype's figures; the station's classified path sets it true.</summary>
    internal bool Classified { get; set; }

    /// <summary>Failed bursts in a row put down to flutter or to isolated symbols, with nothing decoded between them: neither row moves the path's figures, so a format that keeps failing so would keep being recommended.</summary>
    internal int NotHeldRun { get; set; }

    /// <summary>
    /// The margin the recommendation is made with: the margin, plus the flutter term when the classification is in use. A path whose decoded bursts move up and down widens the margin by how far they move,
    /// without the failure being held against the path. The public <see cref="Margin"/> is the part the results steer; this is what the format choice sees.
    /// </summary>
    internal double EffectiveMargin => Classified ? Margin + SteadinessDb : Margin;

    /// <summary>Hits per burst, faded with time: how often something lands on a burst from them. A starting figure.</summary>
    public double HitRate { get; internal set; }

    /// <summary>The capability word from their last decoded burst that carried one.</summary>
    public int? Capability { get; internal set; }

    /// <summary>The transmit limits they last announced: the highest total drive they will use in each band, or not used. Unknown until they say.</summary>
    internal TransmitLimits TransmitLimits { get; set; }

    /// <summary>
    /// The widest band the path from this neighbour has been measured to carry: an index into LinkAdaptation.BandTops, 0 the widest. It narrows on a step seen on two
    /// measured bursts that agree, and widens by one band after three decoded bursts in a row whose openings measure the band above within reach of the passband.
    /// </summary>
    internal int BandTop { get; set; }

    /// <summary>Decoded bursts in a row whose openings measured the next wider band within reach of the passband.</summary>
    internal int WidenRun { get; set; }

    /// <summary>A band narrower than <see cref="BandTop"/> proposed by one measured burst, waiting for a second burst to agree; 0 when there is none.</summary>
    internal int NarrowBand { get; set; }

    /// <summary>When the last counted measurement of <see cref="NarrowBand"/> arrived, seconds.</summary>
    internal double NarrowBandAt { get; set; }

    /// <summary>The lowest carrier frequency, Hz, the path from this neighbour has been measured to carry, or 0 before one is known.</summary>
    internal double LowEdgeHz { get; set; }

    /// <summary>A low edge above <see cref="LowEdgeHz"/> proposed by one measured burst, waiting for a second burst to agree; 0 when there is none.</summary>
    internal double NarrowLowEdgeHz { get; set; }

    /// <summary>When the last counted measurement of <see cref="NarrowLowEdgeHz"/> arrived, seconds.</summary>
    internal double NarrowLowEdgeAt { get; set; }

    /// <summary>When a burst of theirs was last found with each opening, seconds, or -infinity: indexed by <see cref="FormatOpening"/>. Every header read from them counts, whatever the burst and whoever it was for.</summary>
    internal readonly double[] OpeningHeardAt = [double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity];

    /// <summary>
    /// Openings not recommended to them for now, because bursts that should have used one went unanswered and none was found (M0LTE.OfdmFm#152): 0 none, 1 the full-band opening,
    /// 2 that and the opening up to 3 kHz. It runs out at <see cref="OpeningBarUntil"/> and goes at once when a burst with a barred opening is found.
    /// </summary>
    internal int OpeningBar { get; set; }

    /// <summary>When <see cref="OpeningBar"/> runs out, seconds.</summary>
    internal double OpeningBarUntil { get; set; }

    /// <summary>How many times an opening has been barred since one that had been barred was last found: each bar lasts twice as long as the one before.</summary>
    internal int OpeningBarCount { get; set; }

    /// <summary>
    /// The openings barred at any time since <see cref="OpeningBarCount"/> last started again, numbered as <see cref="OpeningBar"/> is. It outlasts the bar, because an opening is normally found
    /// again only after its bar has run out and it has been recommended once more.
    /// </summary>
    internal int OpeningBarReach { get; set; }

    /// <summary>
    /// Openings found from them before and in doubt since, one entry for the full band and one for the 3 kHz opening. Finding the opening, or a wider one, ends the doubt. Nothing else does while the
    /// record lasts, so an opening that a wall has taken is not given a second chance after every bar.
    /// </summary>
    internal readonly OpeningDoubt[] OpeningDoubts = new OpeningDoubt[2];

    /// <summary>The openings not to be recommended to them, by a bar or by a doubt, numbered as <see cref="OpeningBar"/> is. A bar that has run out counts until <see cref="LinkAdaptation"/> next looks.</summary>
    internal int OpeningsLeftOut => Math.Max(OpeningBar, OpeningDoubts[1].State == DoubtState.LeftOut ? 2 : OpeningDoubts[0].State == DoubtState.LeftOut ? 1 : 0);

    /// <summary>
    /// As a receiver: the drive offset this station advises the neighbour's transmitter to use, 0 to 3 dB, or null when it
    /// has no advice yet. The advice is raised on proof from drive trials and lowered by a failure held against the path.
    /// </summary>
    internal int? DriveAdvice { get; set; }

    /// <summary>As a sender: the offset the neighbour advised this station to use, 0 to 3 dB, or null when it has advised none.</summary>
    internal int? AdvisedDriveOffset { get; set; }

    /// <summary>As a sender: the neighbour says its failures are at the opening, so no trial is sent toward it.</summary>
    internal bool TrialsBarred { get; set; }

    /// <summary>True once a Tune item has been heard from the neighbour: the tuning exchange has started.</summary>
    internal bool TuneHeard { get; set; }

    /// <summary>As a receiver: failures at the opening in a row from this neighbour's bursts. Two make the advice say no trials.</summary>
    internal int OpeningFailures { get; set; }

    /// <summary>The advice this station last wrote in a Tune item for the neighbour, -2 before one and -1 for none. A repeat carries no item.</summary>
    internal int TuneSentAdvice { get; set; } = -2;

    /// <summary>Data bursts since a Tune item went to the neighbour, so a lost one is repeated within eight bursts.</summary>
    internal int TuneBurstsSinceSent { get; set; }

    /// <summary>Tune items written to the neighbour since one was heard from it; a few unanswered ones back the exchange off.</summary>
    internal int TuneSentSinceHeard { get; set; }

    /// <summary>The next time this station starts an unanswered exchange again, seconds; negative infinity when it may start now.</summary>
    internal double TuneGiveUpUntil { get; set; } = double.NegativeInfinity;

    /// <summary>How many times the unanswered exchange has been backed off: the wait doubles each time.</summary>
    internal int TuneBackoffCount { get; set; }

    /// <summary>True once a Tune item has been written to the neighbour: the exchange has been offered to it.</summary>
    internal bool TuneStarted { get; set; }

    /// <summary>True once the station has told the neighbour it is no longer tuning, so the shutdown item is sent once.</summary>
    internal bool TuneStoppedTold { get; set; }

    /// <summary>Failed reports since a successful one: two stop trials, because a station that keeps failing should not be probed.</summary>
    internal int FailedReports { get; set; }

    /// <summary>The onset of limiting this receiver measured on the neighbour's sounding, dB below full scale, or null when it measured none.</summary>
    internal double? MeasuredOnsetDbfs { get; set; }

    /// <summary>Decoded data bursts from the neighbour, counted for the five-burst undo window after a rise in the advice.</summary>
    internal int DriveBursts { get; set; }

    /// <summary>The value of <see cref="DriveBursts"/> when the advice last rose.</summary>
    internal int DriveAdviceBursts { get; set; }

    /// <summary>The format of the last decoded data burst this station used for a drive comparison, or -1.</summary>
    internal int DriveFormat { get; set; } = -1;

    /// <summary>The drive offset of that burst.</summary>
    internal int DriveOffset { get; set; }

    /// <summary>Its mean opening quality, dB.</summary>
    internal double DriveMeanDb { get; set; }

    /// <summary>A trial burst waiting for the decoded burst after it, so that a steady drift in the path cancels from the comparison.</summary>
    internal bool DriveTrialPending { get; set; }

    internal int DriveTrialOffset { get; set; }

    internal int DriveTrialFormat { get; set; }

    internal double DriveTrialMeanDb { get; set; }

    internal double DriveTrialBeforeDb { get; set; }

    /// <summary>Trials at each top edge that gained at least the threshold, and misses in a row. Indexed by <see cref="FormatSpec.Top"/>, as are the bars below.</summary>
    internal readonly int[] DriveBandGains = new int[StandardFormats.Tops];

    internal readonly int[] DriveBandMisses = new int[StandardFormats.Tops];

    /// <summary>Rises and falls of the advice and bars on a trial, for the proof's count of drive changes after settling.</summary>
    internal int DriveRises { get; set; }

    internal int DriveFalls { get; set; }

    internal int DriveBars { get; set; }

    /// <summary>The last trial's measured gain, dB, and how many trials have been finished. For the trace and the tests.</summary>
    internal double DriveLastGainDb { get; set; }

    internal int DriveTrialsFinished { get; set; }

    /// <summary>Trials recognised from the offset the sender used. For tests.</summary>
    internal int DriveTrialsSeen { get; set; }

    /// <summary>The trial's mean opening quality and the two bursts it was compared with, for the trace and the tests.</summary>
    internal double DriveLastTrialMeanDb { get; set; }

    internal double DriveLastBeforeDb { get; set; }

    internal double DriveLastAfterDb { get; set; }

    /// <summary>Trials recognised but not paired with a decoded burst at the advised offset before them. For tests.</summary>
    internal int DriveTrialsUnpaired { get; set; }

    /// <summary>Trials whose next burst came at another format or was itself a trial, so no clean pair was measured.</summary>
    internal int DriveTrialsDiscarded { get; set; }

    /// <summary>When a barred trial may be tried again, and how many times that drive has been barred, by band.</summary>
    internal readonly double[] DriveBarUntil = NewBars();

    internal readonly int[] DriveBarCount = new int[StandardFormats.Tops];

    /// <summary>The trial offset each band's bar is for, or -1.</summary>
    internal readonly int[] DriveBarOffset = NewOffsets();

    /// <summary>
    /// As a sender: the format the last data burst to this neighbour used, how many in a row have used it, and how many
    /// data bursts have gone since the format first held long enough for drive to be tried.
    /// </summary>
    internal int SentDriveFormat { get; set; } = -1;

    internal int SentFormatHeld { get; set; }

    internal int SentSinceSettled { get; set; }

    /// <summary>Trials at the current advised offset sent since the advice last changed.</summary>
    internal int SentTrials { get; set; }

    /// <summary>Trials sent in all, for the proof's count of drive trials.</summary>
    internal int SentTrialsTotal { get; set; }

    /// <summary>When a bar this sender put on trying an offset runs out, and how many times it has barred it, by band.</summary>
    internal readonly double[] SentBarUntil = NewBars();

    internal readonly int[] SentBarCount = new int[StandardFormats.Tops];

    internal readonly int[] SentBarOffset = NewOffsets();

    internal Span<double> Estimate => db;

    private static double[] NewBars()
    {
        var bars = new double[StandardFormats.Tops];
        Array.Fill(bars, double.NegativeInfinity);
        return bars;
    }

    private static int[] NewOffsets()
    {
        var offsets = new int[StandardFormats.Tops];
        Array.Fill(offsets, -1);
        return offsets;
    }

    internal void Reset()
    {
        db.AsSpan().Fill(double.NaN);
        Margin = LinkAdaptation.MarginStart;
        Recommended = null;
        Pending = null;
        LastHeard = null;
        Array.Clear(_turns);
        _turnNext = 0;
        TurnCount = 0;
        TurnMedianSeconds = null;
        TurnHighSeconds = null;
        Told = null;
        Cap = null;
        Good = 0;
        FailedRepeats = 0;
        FailedLevelDb = double.NaN;
        Hold = null;
        HoldGood = 0;
        Array.Clear(DecodedCount);
        Array.Clear(FailedCount);
        Array.Fill(DecodedAt, double.NegativeInfinity);
        Measures = 0;
        MeasuredAt = null;
        ReportFormat = null;
        ReportTime = null;
        ReportNotHeld = false;
        Silences = 0;
        Unanswered = 0;
        LastDecodedFormat = null;
        LastDecodedAt = null;
        SteadinessDb = 0.0;
        LastMeanDb = 0.0;
        HaveMean = false;
        Classified = false;
        NotHeldRun = 0;
        DecodedRun = 0;
        LeadSeenMin = int.MaxValue;
        LeadSeenCount = 0;
        LeadSeenLast = 0;
        LeadSentValue = -1000;
        LeadSentRepeats = 0;
        LeadMisses = 0;
        LeadMissAt = 0;
        LeadMarginOwed = false;
        OpeningCut = 0;
        OpeningCutOwn = false;
        CutBeforeOwn = 0;
        CutBeforeOther = 0;
        WholeSeen = false;
        LeadEdgeLate = 0;
        LeadWholeRun = 0;
        HitRate = 0.0;
        Capability = null;
        TransmitLimits = default;
        BandTop = 0;
        WidenRun = 0;
        NarrowBand = 0;
        NarrowBandAt = 0.0;
        LowEdgeHz = 0;
        NarrowLowEdgeHz = 0.0;
        NarrowLowEdgeAt = 0.0;
        Array.Fill(OpeningHeardAt, double.NegativeInfinity);
        OpeningBar = 0;
        OpeningBarUntil = 0.0;
        OpeningBarCount = 0;
        OpeningBarReach = 0;
        Array.Clear(OpeningDoubts);
        DriveAdvice = null;
        AdvisedDriveOffset = null;
        TrialsBarred = false;
        TuneHeard = false;
        OpeningFailures = 0;
        TuneSentAdvice = -2;
        TuneBurstsSinceSent = 0;
        TuneSentSinceHeard = 0;
        TuneGiveUpUntil = double.NegativeInfinity;
        TuneBackoffCount = 0;
        TuneStarted = false;
        TuneStoppedTold = false;
        FailedReports = 0;
        MeasuredOnsetDbfs = null;
        DriveBursts = 0;
        DriveAdviceBursts = 0;
        DriveFormat = -1;
        DriveOffset = 0;
        DriveMeanDb = 0;
        DriveTrialPending = false;
        DriveTrialOffset = 0;
        DriveTrialFormat = -1;
        DriveTrialMeanDb = 0;
        DriveTrialBeforeDb = 0;
        Array.Clear(DriveBandGains);
        Array.Clear(DriveBandMisses);
        DriveRises = 0;
        DriveFalls = 0;
        DriveBars = 0;
        DriveLastGainDb = 0;
        DriveTrialsFinished = 0;
        DriveTrialsDiscarded = 0;
        DriveTrialsSeen = 0;
        DriveTrialsUnpaired = 0;
        DriveLastTrialMeanDb = 0;
        DriveLastBeforeDb = 0;
        DriveLastAfterDb = 0;
        Array.Fill(DriveBarUntil, double.NegativeInfinity);
        Array.Fill(DriveBarOffset, -1);
        Array.Clear(DriveBarCount);
        SentDriveFormat = -1;
        SentFormatHeld = 0;
        SentSinceSettled = 0;
        SentTrials = 0;
        SentTrialsTotal = 0;
        Array.Fill(SentBarUntil, double.NegativeInfinity);
        Array.Fill(SentBarOffset, -1);
        Array.Clear(SentBarCount);
    }
}

/// <summary>
/// One station's side of adaptation over the air, as <c>docs/adaptation-protocol.md</c> sets it out and the prototype
/// runs it: what it remembers of each other station it hears, the format it recommends to each, and the format it chooses to send
/// at. Logic only: no audio, no modem, and no clock of its own. Every method that needs the time takes it as a parameter, a
/// <see cref="double"/> of seconds from any fixed starting point (the prototype's <c>now</c>); nothing here reads a clock or waits.
/// Station numbers are 1 to 63; 0 as a destination means every station. Not thread safe. The methods mirror the prototype's
/// <c>Station</c> one for one: <see cref="HeardData"/>, <see cref="ReportFor"/>, <see cref="HeardReport"/>, <see cref="Choose"/>,
/// <see cref="Sent"/> and <see cref="NoAnswer"/>. Once a station's record exists, none of them allocates.
/// </summary>
public sealed class LinkAdaptation
{
    /// <summary>Seconds a received report counts in full; one rung slower for each further <see cref="FreshSeconds"/>.</summary>
    public const double FreshSeconds = 30.0;

    /// <summary>Seconds without hearing a neighbour before what was measured of them is dropped.</summary>
    public const double ForgetSeconds = 600.0;

    /// <summary>Where the margin starts, dB.</summary>
    public const double MarginStart = 3.0;

    /// <summary>The margin goes up by this on a failure, dB.</summary>
    public const double MarginUp = 0.5;

    /// <summary>The margin goes down by this on a success, dB.</summary>
    public const double MarginDown = 0.01;

    /// <summary>The most the margin rises to, dB.</summary>
    public const double MarginMax = 12.0;

    /// <summary>Rungs slower than the sender's own estimate when it has no report.</summary>
    public const int Caution = 2;

    /// <summary>How much a new burst's measurement counts against the running estimate.</summary>
    public const double Weight = 0.5;

    /// <summary>Decibels a burst must fall below the estimate, across its band, to replace it outright.</summary>
    public const double DropDb = 2.0;

    /// <summary>
    /// Failed bursts in a row that may be put down to flutter or isolated symbols, with nothing decoded between them, before the next is held against the path: 2. One or two can be chance (a hit, a path that moved);
    /// a third at the same format is the format failing. A starting value, like the classification's thresholds.
    /// </summary>
    internal const int NotHeldRunMax = 2;

    /// <summary>
    /// Decoded bursts a rate is held back for after it fails as too ambitious without having worked from that station: 64. The margin is set to settle at one failure in fifty bursts; a rate
    /// that fails more than half the time is not doing that, and once it has failed at a measured quality it is tried again at that quality no sooner than the power of two at or above fifty (#135). On the bench of 19 December 2026
    /// the weaker direction's 9.8 kbit/s was tried again some thirty bursts after failing, and lost 26 of 31.
    /// </summary>
    internal const int RepeatWait = 64;

    /// <summary>Data bursts decoded running before a failure that may be put down to a hit at the start: 5. A starting value, like the classification's thresholds (#123).</summary>
    internal const int StartHitAfter = 5;

    /// <summary>Bursts from a new neighbour that count in full and may raise the recommendation at once.</summary>
    public const int Settling = 3;

    /// <summary>Decibels taken off what a failed burst's opening measures, which is coarse and tends to flatter.</summary>
    public const double CoarseDb = 3.0;

    private const int Carriers = StandardFormats.FullBandCarriers;
    private const int Neighbours = 64;

    // The frequency of each carrier, Hz: bins 9 up, 48000 / 2048 apart.
    private static readonly double[] CarrierHz = BuildCarrierHz();

    private static readonly int OpeningCarriers3000 = CarriersUpTo(3000.0);
    private static readonly int OpeningCarriers1500 = CarriersUpTo(1500.0);

    /// <summary>The tops of the standard bands, widest first; a band index is a position in this array.</summary>
    internal static readonly double[] BandTops = { 8000.0, 6500.0, 5000.0, 4000.0, 3000.0, 2000.0, 1500.0, 1000.0 };

    /// <summary>The last carrier at or below each band top.</summary>
    private static readonly int[] BandTopCarrier = [.. BandTops.Select(t => Math.Max(0, CarriersUpTo(t) - 1))];

    /// <summary>
    /// How far below the passband a band's own top may be and still count as the band the path carries, dB. Past this the band's carriers are too far down for any format in it to hold, and the margin would
    /// pick a narrower band anyway. 14 dB leaves a slope that still has some way to fall its top band, and cuts a filter's stopband.
    /// </summary>
    private const double MaxBandDropDb = 14.0;

    /// <summary>
    /// How far below the passband the band above the learned top may be and still be taken as reachable, dB. It is below <see cref="MaxBandDropDb"/> so that a band between the two is
    /// neither narrowed nor widened: the band cannot chase a path that sits in between.
    /// </summary>
    private const double WidenReachDb = 8.0;

    /// <summary>Decoded bursts in a row that must show the band above within reach before the band widens by one.</summary>
    private const int WidenBursts = 3;

    /// <summary>How far below the passband the band above must be, once measured, before the band below it is taken as the top, dB.</summary>
    private const double MinWiderDropDb = 3.0;

    /// <summary>
    /// How much lower the band above must be than the band taken as the top, dB. The standard bands are less than an octave apart, so a 6 dB an octave tilt steps 2 or 3
    /// dB a band and never reaches this; a filter's corner does.
    /// </summary>
    private const double MinStepDb = 6.0;

    /// <summary>The passband level is the median estimate on the carriers from 0.5 to 2.5 kHz: inside every band the trial radios carry.</summary>
    private const double PassbandLowHz = 500.0;
    private const double PassbandHighHz = 2500.0;

    /// <summary>How far below the passband a low cut may take the lowest carrier before it is an edge, dB, and how far below it the first usable carrier is.</summary>
    private const double LowEdgeDropDb = 15.0;
    private const double LowEdgeWithinDb = 12.0;

    /// <summary>
    /// Seconds a candidate band edge must wait for a second measured burst to agree before it is taken as the path's. Two measurements of one fade or one
    /// interferer that straddles two bursts are not independent evidence, so a candidate is not confirmed by a burst this soon after the first.
    /// </summary>
    private const double NarrowGapSeconds = 2.0;

    /// <summary>
    /// Seconds a candidate band edge waits for its agreeing burst. A candidate older than this is stale: the path has had time to change, so a later burst
    /// starts the evidence again rather than confirming something measured a minute ago.
    /// </summary>
    private const double NarrowAgeSeconds = 60.0;

    /// <summary>How far apart, in Hz, two bursts' low edges may be and still count as the same edge: about four carriers, or one carrier group.</summary>
    private const double LowEdgeAgreeHz = 100.0;

    /// <summary>The power ratio used for a carrier outside the learned band: nothing. The margin arithmetic counts it as carrying nothing (M0LTE.OfdmFm#158).</summary>
    private const double OutsideBand = 0.0;

    /// <summary>
    /// How long an opening stays barred the first time, seconds: ten minutes, as a drive that did not gain is barred (<see cref="DriveBarSeconds"/>). Each bar after it, until a burst with a barred
    /// opening is found, lasts twice as long, up to a day. Trying a barred opening again costs what it cost to find out the first time, about a minute of lost bursts and unanswered queries, so the
    /// first bar is ten times that and the tries thin out from there.
    /// </summary>
    internal const double OpeningBarSeconds = DriveBarSeconds;

    /// <summary>
    /// The least time between two narrowed queries that belong to different rounds of a neighbour's queries. Inside a round no two are further apart than the wait before the last, 32 s and its spread; a
    /// round is a burst's wait and 62 s of queries.
    /// </summary>
    private const double RoundOfQueriesSeconds = 60.0;

    private readonly double[] levels = new double[Carriers];
    private readonly double[] bandLevels = new double[Carriers];

    private readonly LinkNeighbour?[] near = new LinkNeighbour?[Neighbours];

    // Working space, so that no call allocates.
    private readonly double[] measured = new double[Carriers];
    private readonly double[] seenNew = new double[Carriers];
    private readonly double[] seenOld = new double[Carriers];
    private readonly double[] profile = new double[Carriers];
    private readonly double[] window = new double[7];

    /// <summary>A station with this number (1 to 63).</summary>
    public LinkAdaptation(int number)
    {
        if (number is < 1 or > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(number), "a station number is 1 to 63.");
        }

        Number = number;
    }

    /// <summary>A station that has no number yet: it measures and learns, and no burst is for it. The station gives it one when it takes its own.</summary>
    internal LinkAdaptation()
    {
    }

    /// <summary>This station's number, 1 to 63. Held by the station that owns the rules: it changes when the station moves to another number (docs/station-numbers.md).</summary>
    public int Number { get; internal set; }

    /// <summary>
    /// What this station's own occupied-bandwidth cap allows it to transmit: used when it chooses a format for itself and announced to neighbours.
    /// Unknown (the default) is no cap: every band is usable and a format's drive is its own.
    /// </summary>
    internal TransmitLimits OwnTransmitLimits { get; set; }

    /// <summary>Forgets everything held about a neighbour: its number has changed hands. The next burst heard from it starts a new record.</summary>
    internal void Forget(int who)
    {
        if ((uint)who < Neighbours)
        {
            near[who] = null;
        }
    }

    /// <summary>
    /// Decibels by which a burst of format <paramref name="number"/> has more power on each carrier than a full-band burst at full
    /// drive: its drive, and its power being spread over fewer carriers (the payload's, or the opening's if <paramref name="opening"/> is set).
    /// </summary>
    public static double Footing(int number, bool opening = false)
    {
        FormatSpec s = StandardFormats.Describe(number);
        int carriers = s.Carriers;
        if (opening)
        {
            carriers = s.Opening switch
            {
                FormatOpening.UpTo1500Hz => OpeningCarriers1500,
                FormatOpening.UpTo3000Hz => OpeningCarriers3000,
                _ => Carriers,
            };
        }

        return (10 * Math.Log10((double)Carriers / carriers)) + s.DriveDb;
    }

    /// <summary>
    /// Records a measured turn-round for <paramref name="who"/>: seconds from the end of this station's burst to the first sample of the neighbour's reply, with time other stations held the channel taken out, less the per-format
    /// decode estimate of the burst it answered. Kept with the neighbour in a window of recent turns; the median and the high are what the reply waits use. The timed lookup applies the ten-minute reset, so turns from before a long silence
    /// are not carried into a new path.
    /// </summary>
    internal void NoteTurnRound(int who, double seconds, double now)
    {
        Neighbour(who, now).AddTurn(seconds);
    }

    /// <summary>The record held about a neighbour, made if there is none (the station's lead-in, which a sender keeps before anything else is known).</summary>
    internal LinkNeighbour NeighbourAt(int who, double now) => Neighbour(who, now);

    /// <summary>What is held about a neighbour, or false when nothing is.</summary>
    public bool TryGetNeighbour(int who, out LinkNeighbour? neighbour)
    {
        neighbour = (uint)who < Neighbours ? near[who] : null;
        return neighbour is not null;
    }

    // ---- receiving ----

    /// <summary>
    /// Puts a failed data burst in one row of the design's table from what the receiver measured. The hit rows are tried before the weaker path:
    /// sudden, then isolated symbols, then flutter, then a hit at the start. The weaker-path test uses the existing 2 dB measurement drop and
    /// 3 dB failed-opening discount, on the median carrier, so a few bad carriers do not make a path look weak. A symbol is an isolated bad one when
    /// its miss is more than four times the payload's median miss, with the median floored at 0.5, plus 0.5 (the shape of the sudden test's three times plus 0.5); flutter
    /// is a first-third to last-third median miss ratio over two, either way, or a steadiness term over 3 dB when the opening is not weak; and a
    /// format is one that worked when it decoded within the existing 30 s freshness window. <paramref name="known"/> is the number of opening symbols in <paramref name="miss"/>.
    /// </summary>
    internal LossClass Classify(int sender, int heardFormat, bool decoded, ReadOnlySpan<double> quality, ReadOnlySpan<double> miss, int known, bool sudden, double now)
    {
        if (decoded)
        {
            return LossClass.Decoded;
        }

        if (sudden)
        {
            return LossClass.Sudden;
        }

        LinkNeighbour nb = Neighbour(sender, now);

        // Two failures in a row already put down to flutter or isolated symbols, with nothing decoded since: a third is not let off again. It falls to the path rows, so the margin rises and the cap steps down
        // (packet-net/pdn-soundmodem#998). Without this, neither row changes the recommendation and the link stays at a format that keeps failing.
        bool heldNow = nb.NotHeldRun >= NotHeldRunMax;

        // A few isolated bad symbols: one to three payload symbols more than four times the payload's median miss, with the median floored at 0.5, plus 0.5.
        // A hit is recognised before a weaker path is considered, so a burst with a few bad symbols is not put down to the path.
        if (known > 0 && miss.Length >= known + 6)
        {
            ReadOnlySpan<double> payload = miss[known..];
            Span<double> scratch = payload.Length <= 512 ? stackalloc double[payload.Length] : new double[payload.Length];
            double median = Median(payload, scratch);
            int bad = 0;
            for (int i = 0; i < payload.Length; i++)
            {
                if (payload[i] > (4.0 * Math.Max(median, 0.5)) + 0.5)
                {
                    bad++;
                }
            }

            if (bad is >= 1 and <= 3 && !heldNow)
            {
                return LossClass.IsolatedSymbols;
            }
        }

        // The opening is more than the existing 2 dB measurement drop under the estimate, after the existing 3 dB failed-opening discount,
        // on the median carrier, so a few bad carriers do not make a path look weak. The clean parts of the burst are what the median shows.
        bool openingIsWeak = quality.Length == Carriers && WeakerThanEstimate(nb, quality, Footing(heardFormat, opening: true));

        // Flutter: the last third's median miss is more than twice the first third's, or the reverse, and no single collapse to the end (sudden is already out).
        // A path whose decoded bursts have been moving (the steadiness term is over 3 dB) is flutter too, so a failure on it is not held against the path.
        if (known > 0 && miss.Length >= known + 6)
        {
            ReadOnlySpan<double> payload = miss[known..];
            int third = payload.Length / 3;
            Span<double> scratch = payload.Length <= 512 ? stackalloc double[payload.Length] : new double[payload.Length];
            double first = Median(payload[..third], scratch);
            double last = Median(payload[(payload.Length - third)..], scratch);
            if (first > 0.0 && (last > (2.0 * first) || first > (2.0 * last)) && !heldNow)
            {
                return LossClass.Flutter;
            }
        }

        if (nb.SteadinessDb > 3.0 && !openingIsWeak && !heldNow)
        {
            return LossClass.Flutter;
        }

        // The opening was as good as ever and the payload failed at a format that decoded within the 30 s freshness window.
        // Only a one-off is let off: the five bursts before it decoded running. A format that fails behind a good opening more often than that is too ambitious, and is held against the path (#123).
        if (!openingIsWeak && !heldNow && nb.DecodedRun >= StartHitAfter && nb.LastDecodedFormat is int worked && nb.LastDecodedAt is double at && now - at <= FreshSeconds
            && StandardFormats.Rate(heardFormat) <= StandardFormats.Rate(worked))
        {
            return LossClass.HitAtStart;
        }

        if (openingIsWeak)
        {
            return LossClass.WeakerPath;
        }

        return LossClass.TooAmbitious;
    }

    private bool WeakerThanEstimate(LinkNeighbour nb, ReadOnlySpan<double> quality, double footingDb)
    {
        ReadOnlySpan<double> est = nb.Estimate;
        Span<double> drops = stackalloc double[Carriers];
        int seen = 0;
        for (int i = 0; i < Carriers; i++)
        {
            if (double.IsNaN(quality[i]) || double.IsNaN(est[i]))
            {
                continue;
            }

            drops[seen++] = (10.0 * Math.Log10(Math.Max(quality[i], 1e-6))) - footingDb - CoarseDb - est[i];
        }

        if (seen == 0)
        {
            return false;
        }

        Span<double> sorted = drops[..seen];
        sorted.Sort();
        double median = (seen & 1) == 1 ? sorted[seen / 2] : (sorted[(seen / 2) - 1] + sorted[seen / 2]) / 2.0;
        return median < -DropDb;
    }

    private static double Median(ReadOnlySpan<double> x, Span<double> scratch)
    {
        Span<double> s = scratch[..x.Length];
        x.CopyTo(s);
        s.Sort();
        int m = s.Length;
        return (m & 1) == 1 ? s[m / 2] : (s[(m / 2) - 1] + s[m / 2]) / 2.0;
    }

    private static double MeanDb(ReadOnlySpan<double> quality, double footingDb)
    {
        double sum = 0.0;
        int seen = 0;
        for (int i = 0; i < quality.Length; i++)
        {
            if (double.IsNaN(quality[i]))
            {
                continue;
            }

            sum += (10.0 * Math.Log10(Math.Max(quality[i], 1e-6))) - footingDb;
            seen++;
        }

        return seen > 0 ? sum / seen : 0.0;
    }

    /// <summary>
    /// Halves both counts at the rate of <paramref name="format"/> once together they pass <see cref="RepeatWait"/>, so what a rate did long ago weighs less than what it does now and a rate that has
    /// stopped working is found out within a bounded number of failures, as learned state should age (design goal 10). The figure is the hold's own length (#135).
    /// </summary>
    private static void AgeCounts(LinkNeighbour nb, int format)
    {
        long rate = StandardFormats.RateInThousandths(format);
        int sum = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            if (StandardFormats.RateInThousandths(n) == rate)
            {
                sum += nb.DecodedCount[n] + nb.FailedCount[n];
            }
        }

        if (sum <= RepeatWait)
        {
            return;
        }

        for (int n = 0; n < StandardFormats.Count; n++)
        {
            if (StandardFormats.RateInThousandths(n) == rate)
            {
                nb.DecodedCount[n] /= 2;
                nb.FailedCount[n] = (nb.FailedCount[n] + 1) / 2; // rounded up, so halving never turns a rate that has not worked into one that has
            }
        }
    }

    /// <summary>The fastest data format, slower than <paramref name="underKbit"/>, whose rate has worked from the neighbour, or null when none has. The first-contact format, which identifications and bursts to everyone use, does not count (#135).</summary>
    private static int? FastestWorked(LinkNeighbour nb, double underKbit)
    {
        int? best = null;
        double bestRate = 0.0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            double rate = StandardFormats.Rate(n);
            if (n != StandardFormats.FirstContact && nb.DecodedCount[n] > 0 && rate < underKbit && (best is null || rate > bestRate) && HasWorked(nb, n))
            {
                best = n;
                bestRate = rate;
            }
        }

        return best;
    }

    /// <summary>
    /// Whether the rate of <paramref name="format"/> has worked from the neighbour: since the record began, bursts at that rate, in any band, decoded at least as often as they failed. A rate that fails
    /// more than half the time is plainly not beating the one failure in fifty the margin settles at, so no figure is tuned here (#135).
    /// </summary>
    private static bool HasWorked(LinkNeighbour nb, int format)
    {
        long rate = StandardFormats.RateInThousandths(format);
        int decoded = 0;
        int failed = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            if (StandardFormats.RateInThousandths(n) == rate)
            {
                decoded += nb.DecodedCount[n];
                failed += nb.FailedCount[n];
            }
        }

        return decoded > 0 && decoded >= failed;
    }

    /// <summary>The fastest data format slower than <paramref name="failed"/> that decoded from the neighbour in the last <see cref="FreshSeconds"/>, in any band, or null when none did; the first-contact format does not count (#135).</summary>
    private static int? FastestRecentlyDecodedUnder(LinkNeighbour nb, int failed, double now)
    {
        double ceiling = StandardFormats.Rate(failed);
        int? best = null;
        double bestRate = 0.0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            double rate = StandardFormats.Rate(n);
            if (n != StandardFormats.FirstContact && rate < ceiling && now - nb.DecodedAt[n] <= FreshSeconds && (best is null || rate > bestRate))
            {
                best = n;
                bestRate = rate;
            }
        }

        return best;
    }

    /// <summary>The mean of an estimate already in decibels, across the carriers it has a figure for, or NaN when it has none (#135).</summary>
    private static double MeanOrNaN(ReadOnlySpan<double> estimate)
    {
        foreach (double v in estimate)
        {
            if (!double.IsNaN(v))
            {
                return MeanOfDb(estimate);
            }
        }

        return double.NaN;
    }

    /// <summary>The mean of an estimate already in decibels, across the carriers it has a figure for.</summary>
    private static double MeanOfDb(ReadOnlySpan<double> estimate)
    {
        double sum = 0.0;
        int seen = 0;
        for (int i = 0; i < estimate.Length; i++)
        {
            if (double.IsNaN(estimate[i]))
            {
                continue;
            }

            sum += estimate[i];
            seen++;
        }

        return seen > 0 ? sum / seen : 0.0;
    }

    /// <summary>
    /// A data burst from <paramref name="sender"/> was heard. <paramref name="decoded"/>: its payload passed its check.
    /// <paramref name="quality"/>: the quality on each carrier as measured from it (333 power ratios, NaN where it gave none: from its
    /// payload's carriers if decoded, from its opening if not), or empty if there was nothing worth measuring.
    /// <paramref name="footingDb"/>: how much more power the measured part of the burst had on each of its carriers than a full-band
    /// burst at full drive would have (see <see cref="Footing"/>); left out, the payload's at the format's own power.
    /// <paramref name="sudden"/>: quality collapsed part-way, or another burst began inside it. <paramref name="theirReport"/>: the
    /// report from its prelude, if it decoded and was for this station. <paramref name="capability"/>: its capability word, if it gave one.
    /// Returns null, or the report to send by itself now (its format null when nothing is yet recommended). A report that is merely
    /// due because the sender asked is left to the caller. The prototype takes the prelude's "report wanted" flag here and does not
    /// look at it; it is not taken.
    /// </summary>
    public LinkReport? HeardData(int sender, int dest, int heardFormat, bool decoded, ReadOnlySpan<double> quality, double now, double? footingDb = null, bool sudden = false, LinkReport? theirReport = null, int? capability = null) =>
        HeardDataCore(sender, dest, heardFormat, decoded, quality, default, now, footingDb, sudden, theirReport, capability, LossClass.Unknown);

    /// <summary>
    /// The station's path to the rules: the same, with the receiver's row for a failed burst; Unknown keeps the old sudden rule.
    /// <paramref name="openingQuality"/> is the whole opening's per-carrier quality on a decoded burst (NaN above the opening's band and
    /// where it measured nothing), which the band-widening rule needs because the payload alone never reaches above its own band.
    /// </summary>
    internal LinkReport? HeardDataClassified(int sender, int dest, int heardFormat, bool decoded, ReadOnlySpan<double> quality, double now, double? footingDb, bool sudden, LinkReport? theirReport, int? capability, LossClass loss, ReadOnlySpan<double> openingQuality = default) =>
        HeardDataCore(sender, dest, heardFormat, decoded, quality, openingQuality, now, footingDb, sudden, theirReport, capability, loss);

    private LinkReport? HeardDataCore(int sender, int dest, int heardFormat, bool decoded, ReadOnlySpan<double> quality, ReadOnlySpan<double> openingQuality, double now, double? footingDb, bool sudden, LinkReport? theirReport, int? capability, LossClass loss)
    {
        if ((uint)dest >= Neighbours)
        {
            throw new ArgumentOutOfRangeException(nameof(dest));
        }

        LinkNeighbour nb = Neighbour(sender, now);
        bool mine = Number != 0 && dest == Number;
        int? droppedFrom = nb.Recommended;
        bool classified = loss != LossClass.Unknown;
        nb.Classified = classified;
        bool hit = classified
            ? loss is LossClass.IsolatedSymbols or LossClass.Sudden or LossClass.HitAtStart
            : sudden;
        bool measure = !sudden && (decoded || (classified ? loss is LossClass.WeakerPath or LossClass.TooAmbitious : true));
        bool penalise = !decoded && (classified ? loss is LossClass.WeakerPath or LossClass.TooAmbitious : !sudden);

        // the quality the format was chosen at, before the failure's own coarse measurement moves the estimate (#135)
        double chosenAtDb = penalise ? MeanOrNaN(nb.Estimate) : double.NaN;
        if (!quality.IsEmpty && measure)
        {
            // a burst something else came on top of says nothing about the path
            double footing = footingDb ?? Footing(heardFormat);
            Measure(nb, quality, footing, !decoded, now);
            if (decoded && classified)
            {
                double mean = MeanOfDb(nb.Estimate);
                if (nb.HaveMean)
                {
                    nb.SteadinessDb = (0.8 * nb.SteadinessDb) + (0.2 * Math.Abs(mean - nb.LastMeanDb));
                }

                nb.LastMeanDb = mean;
                nb.HaveMean = true;
            }
        }

        if (decoded)
        {
            if (measure)
            {
                ConsiderWidening(nb, heardFormat, quality, openingQuality);
            }
        }
        else
        {
            // three decoded bursts running: a failure breaks the run, so a path that is moving has to prove itself again
            nb.WidenRun = 0;
        }

        nb.LastHeard = now;
        nb.Unanswered = 0;
        nb.HitRate = (0.9 * nb.HitRate) + (hit ? 0.1 : 0.0);
        if (decoded || penalise)
        {
            nb.NotHeldRun = 0;
        }
        else if (loss is LossClass.Flutter or LossClass.IsolatedSymbols)
        {
            nb.NotHeldRun++;
        }

        if (decoded)
        {
            nb.DecodedRun++;

            nb.OpeningFailures = 0;
            nb.Margin = Math.Max(0.0, nb.Margin - MarginDown);
            nb.Good++;
            nb.LastDecodedFormat = heardFormat;
            nb.LastDecodedAt = now;
            nb.DecodedCount[heardFormat]++;
            AgeCounts(nb, heardFormat);
            nb.DecodedAt[heardFormat] = now;
            if (nb.Good >= 2)
            {
                nb.Cap = null;
            }

            // a rate that has not worked stays held back until the path measures clearly better, or for the wait (#135)
            if (nb.Hold is not null && (++nb.HoldGood >= RepeatWait || (nb.HoldGood >= 2 && MeanOfDb(nb.Estimate) >= nb.FailedLevelDb + DropDb)))
            {
                nb.Hold = null;
                nb.FailedRepeats = 0;
                nb.FailedLevelDb = double.NaN;
            }

            if (capability is not null)
            {
                nb.Capability = capability;
            }

            if (mine && theirReport is LinkReport report)
            {
                HeardReport(sender, report.Format, report.Failed, now);
            }
        }
        else
        {
            nb.DecodedRun = 0;
            if (!hit)
            {
                nb.FailedCount[heardFormat]++;
                AgeCounts(nb, heardFormat);
            }

            if (mine && loss is LossClass.HitAtStart)
            {
                nb.OpeningFailures++;
            }
        }

        if (penalise)
        {
            nb.Good = 0;
            // the station's path caps at the fastest rate under the failure that decoded lately, in whatever band; the public HeardData keeps one rung slower in the failed format's band
            // The station's path caps at the fastest data rate under the failure that decoded lately, in whatever band, but never under one rung slower in the failed format's band, as the cap
            // always was; the public HeardData keeps one rung slower.
            int down = StandardFormats.Slower(heardFormat, 1);
            if (classified && FastestRecentlyDecodedUnder(nb, heardFormat, now) is int recent && StandardFormats.Rate(recent) > StandardFormats.Rate(down))
            {
                down = recent;
            }

            if (classified && loss is LossClass.TooAmbitious && !double.IsNaN(chosenAtDb) && !HasWorked(nb, heardFormat)
                && FastestWorked(nb, StandardFormats.Rate(heardFormat)) is int workedUnder
                && (FastestWorked(nb, double.PositiveInfinity) is not int worked || StandardFormats.Rate(heardFormat) > StandardFormats.Rate(worked)))
            {
                // A data rate that has not worked here, faster than every one that has, is held back, and a repeat renews the hold. The hold only keeps the failed rate out: it is at the faster of
                // one rung slower in the failed format's band and the fastest data rate under the failure that has worked, so it never sits under the cap, and the estimate and the margin choose
                // underneath as usual. With no data rate under the failure that has worked there is no hold, only the cap (#135, the bench of 20 December 2026). A failure at a rate that has
                // worked, or at one slower than a rate that has, leaves a hold as it is. The cost is deliberate: a fresh link whose estimate flatters the path pays one failure per rung between
                // that estimate and the working rate (five on the bench of 20 December 2026). Do not let the hold sit lower to save them; that is what pinned a fresh link at 0.25 kbit/s.
                int rungUnder = StandardFormats.Slower(heardFormat, 1);
                int hold = StandardFormats.Rate(workedUnder) > StandardFormats.Rate(rungUnder) ? workedUnder : rungUnder;
                nb.FailedRepeats = nb.Hold is not null && chosenAtDb < nb.FailedLevelDb + DropDb ? nb.FailedRepeats + 1 : 1;
                nb.FailedLevelDb = chosenAtDb;
                nb.HoldGood = 0;
                if (nb.Hold is not int held || StandardFormats.Rate(hold) < StandardFormats.Rate(held))
                {
                    nb.Hold = hold;
                }
            }
            else if (!classified || loss is LossClass.WeakerPath)
            {
                // a weaker path is a level change, not the rate's fault, and the public HeardData holds nothing back
                nb.Hold = null;
                nb.FailedRepeats = 0;
                nb.FailedLevelDb = double.NaN;
            }

            if (nb.Recommended is not int recommended || StandardFormats.Rate(heardFormat) <= StandardFormats.Rate(recommended))
            {
                nb.Margin = Math.Min(MarginMax, nb.Margin + MarginUp);
            }

            if (nb.Cap is not int cap || StandardFormats.Rate(down) < StandardFormats.Rate(cap))
            {
                nb.Cap = down;
            }

            if (mine && loss is LossClass.TooAmbitious)
            {
                // A weaker path is a level change and leaves the drive alone, as the design says; a format that fails
                // with a healthy opening is where the extra drive is being punished.
                NoteDriveHeldFailure(sender, heardFormat, now);
            }
        }

        bool unchanged = classified ? hit : sudden;
        int? rec = unchanged && nb.Recommended is not null ? nb.Recommended : Recommend(nb, now);
        if (dest == 0 || !mine)
        {
            return null;
        }

        if (!decoded)
        {
            nb.Told = rec;
            return new LinkReport(rec, true, classified && hit);
        }

        if (droppedFrom is int before && rec is int after && StandardFormats.Rate(after) < StandardFormats.Rate(before)
            && nb.Told is int told && StandardFormats.Rate(after) < StandardFormats.Rate(told))
        {
            nb.Told = rec;
            return new LinkReport(rec, false);
        }

        return null;
    }

    /// <summary>
    /// How much of the opening of a burst from <paramref name="sender"/> did not arrive, samples (0: all of it did), for every burst of theirs whose header is read. A burst addressed to this
    /// station (<paramref name="mine"/>) went at the lead-in they keep for it and always counts; any other counts only until one of those has been read.
    /// </summary>
    internal bool HeardOpeningStart(int sender, bool mine, int cutSamples, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);

        // A key-up cuts every start; a hit takes one start and not the next. So a shortfall with a key-up's shape (the only kind that reaches here) is left out of what the burst
        // says about the path only when the burst before of the same kind (to this station, which goes at the lead-in kept for it, or to anyone else, which goes at the default)
        // was cut too. By how much is not compared: a key-up varies from one transmission to the next. The first cut burst from a station is therefore read as it always was,
        // low, and the second is read for what it is.
        int before = mine ? nb.CutBeforeOwn : nb.CutBeforeOther;
        bool steady = cutSamples <= 0 || before > 0;
        if (mine)
        {
            nb.CutBeforeOwn = cutSamples;
        }
        else
        {
            nb.CutBeforeOther = cutSamples;
        }

        HeardOpeningCut(nb, mine, cutSamples, steady);
        return steady;
    }

    // What the recommendation goes by. Until a burst of theirs to this station has arrived whole, one short start is enough to keep the short openings back: a slow key-up is short from
    // the first burst, and a format whose opening it would take must not be the first thing recommended. Once one has arrived whole, a start that is short once is a fade or a hit and
    // changes nothing; it takes two running, by the same amount. In deep flutter the single short start cost 20 datagrams in 530 before this (24 December 2026).
    private static void HeardOpeningCut(LinkNeighbour nb, bool mine, int cutSamples, bool steady)
    {
        if (mine)
        {
            nb.OpeningCutOwn = true;
            if (cutSamples <= 0)
            {
                nb.OpeningCut = 0;
                nb.WholeSeen = true;
            }
            else if (steady || !nb.WholeSeen)
            {
                nb.OpeningCut = cutSamples;
            }
        }
        else if (!nb.OpeningCutOwn)
        {
            nb.OpeningCut = cutSamples;
        }
    }

    /// <summary>
    /// What a start cut by <paramref name="cutSamples"/> leaves usable: the first opening, as <see cref="FormatOpening"/> numbers them, that keeps a whole training symbol with
    /// <see cref="CutSpreadSamples"/> in hand. The full-band opening has one training symbol and survives no cut; the opening up to 3 kHz has three and survives two symbols' worth; the
    /// narrowest is always allowed, since something must be.
    /// </summary>
    internal static int FirstOpeningAfterCut(int cutSamples)
    {
        if (cutSamples <= 0)
        {
            return 0;
        }

        for (int o = (int)FormatOpening.Full; o < (int)FormatOpening.UpTo1500Hz; o++)
        {
            int spare = (HeaderReader.TrainingSymbolCount((FormatOpening)o) - 1) * BurstRenderer.SymbolSamples;
            if (cutSamples + CutSpreadSamples <= spare)
            {
                return o;
            }
        }

        return (int)FormatOpening.UpTo1500Hz;
    }

    /// <summary>What a key-up varies by from one transmission to the next, samples (10 ms, packet-net/pdn-soundmodem#842): an opening is recommended only if the cut measured leaves it a whole training symbol with this in hand.</summary>
    internal const int CutSpreadSamples = 480;

    /// <summary>
    /// The transmit limits <paramref name="sender"/> announced. They are kept against the neighbour and the recommendation for it is brought within
    /// them straight away, so a burst that carries the item is not recommended past what the sender says it will use. An announcement of new limits
    /// takes the place of the old one.
    /// </summary>
    internal void HeardTransmitLimits(int sender, TransmitLimits limits, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        nb.TransmitLimits = limits;
        if (nb.Recommended is int recommended && !limits.TopUsable(StandardFormats.Describe(recommended).Top))
        {
            nb.Recommended = Recommend(nb, now);
        }
    }

    /// <summary>
    /// A header from <paramref name="sender"/> was read from a burst that opened as <paramref name="opening"/>, whatever the burst and whoever it was for: that opening gets through from them.
    /// One that had been barred is barred no longer, and the count that lengthens the bars starts again, whether the bar was still running or had run out.
    /// </summary>
    internal void HeardOpening(int sender, FormatOpening opening, double now)
    {
        if (sender is < 1 or > 63)
        {
            return;
        }

        LinkNeighbour nb = Neighbour(sender, now);
        int leftOut = OpeningsLeftOut(nb, now);
        nb.OpeningHeardAt[(int)opening] = now;
        for (int o = 0; o < nb.OpeningDoubts.Length; o++)
        {
            ref OpeningDoubt doubt = ref nb.OpeningDoubts[o];
            if (o >= (int)opening)
            {
                doubt = default;
            }
            else if (doubt.State == DoubtState.LeftOut)
            {
                // They are there again: ask once more for the opening that worked before everything stopped. If they had been asked already before this silence, that ask went unfound.
                doubt.State = DoubtState.ToBeAsked;
                doubt.WentUnfound |= doubt.AskedBeforeSilence;
            }
        }

        if ((int)opening < nb.OpeningBarReach)
        {
            nb.OpeningBar = Math.Min(nb.OpeningBar, (int)opening);
            nb.OpeningBarReach = (int)opening;
            nb.OpeningBarCount = 0;
        }

        if (nb.OpeningsLeftOut < leftOut)
        {
            RecommendAfresh(nb, now);
        }
    }

    /// <summary>
    /// Works the recommendation out again from the estimate as it stands, without the wait for a second burst that a step up otherwise has: what is allowed has changed, not what the path is measured to
    /// carry, so the link goes on where it was.
    /// </summary>
    private void RecommendAfresh(LinkNeighbour nb, double now)
    {
        if (nb.Recommended is not int before)
        {
            return;
        }

        nb.Pending = null;
        nb.Recommended = null;
        nb.Recommended = Recommend(nb, now) ?? before;
    }

    /// <summary>
    /// Something says <paramref name="who"/>'s bursts to this station are not arriving: queries of this station's to them have gone unanswered, or a query has come from them that opens narrower
    /// than they were asked to (<paramref name="queryOpening"/>; they narrow only the last query before giving up). If the format they were last told opens wider than anything found
    /// from them in the last <see cref="FreshSeconds"/>, the fault may be that opening, which this station asked for and has not seen: it is left out, the recommendation falls to the fastest format
    /// that opens one step narrower, and the next report or query carries it. One step for each such event, ending at the opening of the first-contact format, which is never left out. A step within
    /// the same band would change nothing, because the opening would be the same (M0LTE.OfdmFm#152, point 3).
    /// <para>For how long depends on whether the opening was ever found. Never found: it is barred (<see cref="OpeningBarSeconds"/>). Found before: silence after working contact is an outage until
    /// shown otherwise, so it is left out only until they are heard and then asked for again; if that goes unfound while they are there, a wall has appeared, and it is barred.</para>
    /// Returns whether an opening was left out.
    /// </summary>
    /// <remarks>
    /// A query from them counts only when it opens exactly one step narrower than they were told: that is what their narrowed query looks like. A query at the first-contact opening from a
    /// station told a full-band format is more likely a station that never received the recommendation, and says nothing about the opening.
    /// </remarks>
    internal bool AnswersNotHeard(int who, double now, FormatOpening? queryOpening = null)
    {
        LinkNeighbour nb = Neighbour(who, now);
        if (nb.Told is not int told)
        {
            return false;
        }

        int asked = (int)StandardFormats.Describe(told).Opening;
        if (queryOpening is FormatOpening heard && (int)heard != asked + 1)
        {
            return false;
        }

        for (int o = 0; o <= asked; o++)
        {
            if (now - nb.OpeningHeardAt[o] <= FreshSeconds)
            {
                // the opening asked for, or a wider one, has been found from them lately: the opening is not what is wrong
                return false;
            }
        }

        int bar = asked + 1;
        if (bar > (int)FormatOpening.UpTo1500Hz || bar <= OpeningsLeftOut(nb, now))
        {
            return false;
        }

        bool foundBefore = false;
        for (int o = 0; o <= asked; o++)
        {
            foundBefore |= !double.IsNegativeInfinity(nb.OpeningHeardAt[o]);
        }

        if (foundBefore)
        {
            ref OpeningDoubt doubt = ref nb.OpeningDoubts[asked];
            if (queryOpening is null)
            {
                // Nothing heard from them at all. More likely everything stopped than this opening alone, so ask for a narrower one only until they are heard: unless they have been asked again since an
                // earlier ask went unfound, which is a wall.
                if (doubt.State != DoubtState.Asked || !doubt.WentUnfound)
                {
                    doubt.AskedBeforeSilence = doubt.State == DoubtState.Asked;
                    doubt.State = DoubtState.LeftOut;
                    return LeaveOut(nb, now);
                }
            }
            else
            {
                // They are there, and hear nothing from this station or are not found by it. The first such query may only have opened narrower because what they were told has aged: ask again, in the
                // answer. Another, a whole round of their queries later, means that the ask went unfound.
                bool wholeRound = doubt.QueriedAt is double last && now - last >= RoundOfQueriesSeconds;
                doubt.QueriedAt = now;
                if (doubt.State != DoubtState.Asked || !wholeRound)
                {
                    doubt.State = doubt.State == DoubtState.None ? DoubtState.ToBeAsked : doubt.State;
                    return false;
                }
            }

            // from here on, more silence after an ask bars it at once
            doubt.WentUnfound = true;
        }

        nb.OpeningBar = bar;
        nb.OpeningBarReach = Math.Max(nb.OpeningBarReach, bar);
        nb.OpeningBarUntil = now + BarSeconds(nb.OpeningBarCount);
        nb.OpeningBarCount++;
        return LeaveOut(nb, now);
    }

    /// <summary>Brings the recommendation within the openings now allowed. Always true: an opening was left out.</summary>
    private bool LeaveOut(LinkNeighbour nb, double now)
    {
        if (nb.Recommended is not null)
        {
            nb.Pending = null;
            nb.Recommended = Recommend(nb, now);
        }

        return true;
    }

    /// <summary>
    /// The openings barred for a neighbour now (see <see cref="LinkNeighbour.OpeningBar"/>). A bar that has run out comes off one opening at a time, as it went on: the 3 kHz opening is allowed
    /// first and the full band stays barred for a further <see cref="OpeningBarSeconds"/>, so that the opening tried again is the one next to what works. Bursts that open up to 3 kHz also show
    /// a wall under 3 kHz, which those that open up to 1.5 kHz cannot, and once the band is learned the full-band opening is not asked for at all.
    /// </summary>
    private static int ActiveOpeningBar(LinkNeighbour nb, double now)
    {
        while (nb.OpeningBar != 0 && now >= nb.OpeningBarUntil)
        {
            nb.OpeningBar--;
            nb.OpeningBarUntil += OpeningBarSeconds;
        }

        return nb.OpeningBar;
    }

    /// <summary>The openings left out for a neighbour now, by a bar still running or by a doubt.</summary>
    private static int OpeningsLeftOut(LinkNeighbour nb, double now)
    {
        ActiveOpeningBar(nb, now);
        return nb.OpeningsLeftOut;
    }

    /// <summary>
    /// The slowest format of each learned band (<see cref="BandTops"/>), the band's first. This is the only place that goes from a learned band to a format number: do not multiply a band by
    /// <see cref="StandardFormats.Rungs"/> anywhere else. It is found by the band each format says it has, so a change to what a format number means either still finds the right format or does
    /// not compile. Got wrong, the learned top protects nothing and the narrowed query opens as wide as the last one, which brings back the stuck link (M0LTE.OfdmFm#152, point 3).
    /// </summary>
    private static readonly int[] SlowestByBand = [.. Enumerable.Range(0, BandTops.Length).Select(band => Enumerable.Range(0, StandardFormats.Count).First(n => StandardFormats.Describe(n).FirstListBand == band))];

    /// <summary>The slowest format of a learned band, an index into <see cref="BandTops"/>.</summary>
    internal static int SlowestInBand(int band) => SlowestByBand[band];

    /// <summary>How the formats of a learned band open.</summary>
    internal static FormatOpening OpeningOfBand(int band) => StandardFormats.Describe(SlowestByBand[band]).Opening;

    /// <summary>The widest learned band (the lowest index) whose formats open as <paramref name="opening"/> does.</summary>
    internal static int WidestBandOpening(FormatOpening opening)
    {
        int band = 0;
        while (OpeningOfBand(band) != opening)
        {
            band++;
        }

        return band;
    }

    /// <summary>
    /// The format a query goes out at. Every query but the last opens as data to the neighbour would, at <paramref name="chosen"/>. The last before the station gives up asking
    /// (those after <see cref="Station.QueriesBeforeNarrowing"/>) opens one step narrower, at the most robust format with that opening: a station that cannot find the opening it asked for can still be asked what
    /// it does hear, and its answer names a format that opens narrower (M0LTE.OfdmFm#152, point 3). It is the last and not an earlier one because lost answers are also how a neighbour whose radio
    /// keys up slowly learns to lengthen its lead-in, which restores the full rate where a narrower opening only works round the loss: on the key-up cases that takes four or five queries, and a
    /// narrower opening sent sooner is heard, ends the evidence, and leaves the link slow for good. A query has no payload, so only the opening and the drive of the format matter.
    /// </summary>
    internal int QueryFormat(int chosen, int attempt)
    {
        int opening = Math.Min((int)StandardFormats.Describe(chosen).Opening + (attempt > Station.QueriesBeforeNarrowing ? 1 : 0), (int)FormatOpening.UpTo1500Hz);
        if (opening == (int)StandardFormats.Describe(chosen).Opening)
        {
            return chosen;
        }

        return opening == (int)FormatOpening.UpTo1500Hz ? StandardFormats.FirstContact : WithinOwnBands(SlowestInBand(WidestBandOpening(FormatOpening.UpTo3000Hz)));
    }

    /// <summary>The recommendation to carry in a burst to <paramref name="dest"/> (null: nothing to recommend yet), noting that they have been told.</summary>
    public int? ReportFor(int dest)
    {
        LinkNeighbour nb = Neighbour(dest, null);
        if (nb.Recommended is not null)
        {
            nb.Told = nb.Recommended;
            int told = (int)StandardFormats.Describe(nb.Told.Value).Opening;
            if (told < nb.OpeningDoubts.Length && nb.OpeningDoubts[told].State == DoubtState.ToBeAsked)
            {
                nb.OpeningDoubts[told].State = DoubtState.Asked;
            }
        }

        return nb.Recommended;
    }

    // ---- sending ----

    /// <summary>
    /// A report from <paramref name="sender"/>, alone or in a data burst's prelude. <paramref name="recommended"/>: null when the
    /// prelude gave none (the sender has not heard this station). That is word from them but not a report: the silences stand.
    /// <paramref name="failed"/> is not looked at, as in the prototype: the sender obeys the recommendation either way. <paramref name="notHeld"/> is recorded for
    /// the trace and the tests; the format rule does not need it, because a hit's recommendation is unchanged.
    /// </summary>
    public void HeardReport(int sender, int? recommended, bool failed, double now, bool notHeld = false)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        if (failed)
        {
            nb.FailedReports++;
        }
        else
        {
            nb.FailedReports = 0;
        }

        if (recommended is int format)
        {
            nb.ReportFormat = format;
            nb.ReportTime = now;
            nb.ReportNotHeld = notHeld;
            nb.Silences = 0;
        }

        nb.Unanswered = 0;
        nb.LastHeard = now;
    }

    /// <summary>The format for the next burst to <paramref name="dest"/>, and whether to set "report wanted".</summary>
    public LinkChoice Choose(int dest, double now)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        (int n, bool wanted) = ChooseBeforeSilences(nb, now);
        if (nb.Silences >= 3)
        {
            n = StandardFormats.FirstContact;
        }
        else if (nb.Silences == 2)
        {
            n = StandardFormats.Slower(n, 2);
        }

        // a band the station's own cap does not fit at drive 0 is not used: step down to one it does use. Its drive is clamped at rendering.
        n = WithinOwnBands(n);

        // asking costs the far end a fifth of a second; it is worth it when nothing has come back from them lately
        return new LinkChoice(n, wanted || nb.Silences != 0 || nb.Unanswered >= 2);
    }

    /// <summary>
    /// Brings a format into a band the station's own cap uses, never faster than it was: the fastest usable-band format whose rate is no more than the one
    /// given. The first-contact format's band always is one: a cap too small for it is refused when it is set.
    /// </summary>
    private int WithinOwnBands(int n)
    {
        if (!OwnTransmitLimits.Known || OwnTransmitLimits.TopUsable(StandardFormats.Describe(n).Top))
        {
            return n;
        }

        return StandardFormats.FastestWithinBands(n, OwnTransmitLimits);
    }

    /// <summary>Whether the next burst to <paramref name="dest"/> goes at a lower rate than it would with no silences counted against it: what the station's "sending slower" can truthfully say (for the trace).</summary>
    internal bool SilencesSlowNext(int dest, double now)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        (int before, _) = ChooseBeforeSilences(nb, now);
        return StandardFormats.Rate(Choose(dest, now).Format) < StandardFormats.Rate(before);
    }

    private (int Format, bool Wanted) ChooseBeforeSilences(LinkNeighbour nb, double now)
    {
        int? own = null;
        if (nb.Recommended is int recommended)
        {
            own = StandardFormats.Slower(recommended, Caution);
        }
        else if (BuildProfile(nb))
        {
            // what this station would recommend for the opposite direction, taken as a guess at this one, within what it may itself transmit
            own = StandardFormats.Slower(StandardFormats.Recommend(profile, nb.EffectiveMargin, 0.0, null, 0, OwnTransmitLimits, headerMustHold: true), Caution);
        }

        int floor = own ?? StandardFormats.FirstContact;
        int n;
        bool wanted;
        if (nb.ReportFormat is not int fmt)
        {
            n = floor;
            wanted = true;
        }
        else
        {
            double age = now - nb.ReportTime!.Value;
            n = age < FreshSeconds ? fmt : StandardFormats.Slower(fmt, RungsOfAge(age));

            // ageing takes it down towards the sender's own estimate and no further, and never above what it was told
            if (StandardFormats.Rate(n) < Math.Min(StandardFormats.Rate(floor), StandardFormats.Rate(fmt)))
            {
                n = StandardFormats.Rate(floor) <= StandardFormats.Rate(fmt) ? floor : fmt;
            }

            wanted = age >= FreshSeconds;
        }

        return (n, wanted);
    }

    /// <summary>A data burst went to <paramref name="dest"/>.</summary>
    public void Sent(int dest) => Neighbour(dest, null).Unanswered++;

    /// <summary>A burst that asked for a report was met with silence.</summary>
    public void NoAnswer(int dest) => Neighbour(dest, null).Silences++;

    // ---- adaptive drive (docs/self-tuning-design.md sections 2 and 4) ----

    /// <summary>Bursts at one format before drive may be tried: the design's ten.</summary>
    internal const int DriveHoldBursts = 10;

    /// <summary>One trial in this many bursts for the first <see cref="DriveEarlyWindow"/> after a link settles.</summary>
    internal const int DriveEarlyPace = 4;

    /// <summary>How many bursts after a link settles are paced at <see cref="DriveEarlyPace"/>.</summary>
    internal const int DriveEarlyWindow = 20;

    /// <summary>One trial in this many bursts after that.</summary>
    internal const int DriveLatePace = 20;

    /// <summary>A trial gains when the burst is at least this much better than the decoded bursts either side, dB.</summary>
    internal const double DriveGainDb = 0.5;

    /// <summary>Bursts after a rise within which a failure held as too ambitious takes one decibel back.</summary>
    internal const int DriveUndoBursts = 5;

    /// <summary>Trials at one advice before the sender stops probing it: sixteen, because a trial lost to a collision is not a trial that did not gain.</summary>
    internal const int SenderTrialsToBar = 16;

    /// <summary>Failed reports in a row with the not-held bit before trials stop: two, the same count as a bar.</summary>
    internal const int DriveFailureReportsToStop = 2;

    /// <summary>The first bar on a drive that did not gain: ten minutes, doubling on each repeat.</summary>
    internal const double DriveBarSeconds = 600.0;

    /// <summary>Unanswered Tune items before the exchange backs off: three, like the other probes.</summary>
    internal const int TuneItemsBeforeBackoff = 3;

    /// <summary>The first wait after unanswered Tune items: one minute, doubling on each repeat.</summary>
    internal const double TuneBackoffSeconds = 60.0;

    /// <summary>The longest wait between unanswered Tune items: an hour.</summary>
    internal const double TuneBackoffMaxSeconds = 3600.0;

    /// <summary>The longest a bar may grow to: a day.</summary>
    internal const double DriveBarMaxSeconds = 24.0 * 60.0 * 60.0;

    /// <summary>What the sender should do with the drive of one burst.</summary>
    internal readonly record struct DriveDecision(int OffsetDb, bool Trial);

    /// <summary>What a trial or a failure did to the advice, for the trace and the tests.</summary>
    internal readonly record struct DriveUpdate(bool Raised, bool Lowered, bool Barred, int? From, int? To, double GainDb, int OffsetDb = 0, bool Finished = false);

    /// <summary>The drive offset advised for <paramref name="dest"/>'s transmitter, or null when there is no advice.</summary>
    internal int? DriveAdviceFor(int dest) => Neighbour(dest, null).DriveAdvice;

    /// <summary>The drive offset <paramref name="dest"/> advised this station to use, or null.</summary>
    internal int? AdvisedDriveFor(int dest) => Neighbour(dest, null).AdvisedDriveOffset;

    /// <summary>The onset of limiting this receiver measured on <paramref name="sender"/>'s sounding, dB below full scale, or null.</summary>
    internal double? DriveOnsetFor(int sender) => Neighbour(sender, null).MeasuredOnsetDbfs;

    /// <summary>Keeps the onset a sounding measured, so the advice this receiver gives never asks for drive past it.</summary>
    internal void NoteDriveOnset(int sender, double? onsetDbfs) => Neighbour(sender, null).MeasuredOnsetDbfs = onsetDbfs;

    /// <summary>Keeps the receiver's key-up measurement: a lead over 0.12 s means the sender's opening is being lost, and two in a row stop trials.</summary>
    internal void NoteDriveOpening(int sender, double? medianSeconds)
    {
        LinkNeighbour nb = Neighbour(sender, null);
        if (medianSeconds is not double seconds)
        {
            return;
        }

        if (seconds > 0.12)
        {
            nb.OpeningFailures++;
        }
        else if (seconds < 0.10)
        {
            nb.OpeningFailures = 0;
        }
    }


    /// <summary>How many decoded data bursts have been counted for the undo window. For tests.</summary>
    internal int DriveBurstsFor(int who) => Neighbour(who, null).DriveBursts;

    /// <summary>How many trials have been sent at the current advice. For tests.</summary>
    internal int SentTrialsFor(int who) => Neighbour(who, null).SentTrials;

    /// <summary>How many trials have been sent in all. For the proof.</summary>
    internal int SentTrialsTotalFor(int who) => Neighbour(who, null).SentTrialsTotal;

    /// <summary>Rises, falls and bars of the advice for <paramref name="who"/>, and the advice now. For the proof.</summary>
    internal (int Rises, int Falls, int Bars, int? Advice) DriveHistoryFor(int who)
    {
        LinkNeighbour nb = Neighbour(who, null);
        return (nb.DriveRises, nb.DriveFalls, nb.DriveBars, nb.DriveAdvice);
    }

    /// <summary>
    /// What drive the next burst to <paramref name="dest"/> should use. <paramref name="maxOffsetDb"/> is the most this
    /// station's own cap and measured onset allow for the format's band. The advice is used as it stands; a trial adds one
    /// decibel while the format has held for ten bursts and the trial pace says so. One thing moves at a time: a format
    /// that has just changed resets the held count, so the rate and the drive do not move together. <paramref name="inTurn"/>
    /// is whether the channel is still clear since this station was given the first slot; a trial is sent only then.
    /// </summary>
    internal DriveDecision DriveFor(int dest, int format, double now, int maxOffsetDb, bool inTurn = true)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        int limit = Math.Clamp(maxOffsetDb, 0, DriveTuningCodec.MaxOffsetDb);
        if (nb.AdvisedDriveOffset is not int receivedAdvice)
        {
            // No advice has arrived: do not probe a station that has not told us anything.
            return new DriveDecision(0, false);
        }

        int advice = Math.Clamp(receivedAdvice, 0, limit);
        if (limit == 0 || nb.FailedReports >= DriveFailureReportsToStop)
        {
            // A neighbour whose failures are at the opening gets no drive and no trial at all.
            return new DriveDecision(0, false);
        }

        if (nb.TrialsBarred)
        {
            // The neighbour sees its failures at the opening: keep the advice but do not probe.
            return new DriveDecision(advice, false);
        }

        FormatSpec spec = StandardFormats.Describe(format);
        int band = spec.Top;
        int target = advice + 1;

        // At the top rung of its band a clean link has no faster rung in that band to reach: every such trial measured a
        // loss and cost a collision, so do not probe until a burst to the neighbour has failed. A failing link still probes.
        bool topClean = spec.Rung == StandardFormats.Rungs - 1 && nb.FailedReports == 0;
        // A trial is sent only in a turn this station already owns, not after a random draw: a trial that collided with
        // another station's burst cost a delivered datagram without measuring the drive it was meant to measure.
        bool trial = inTurn
            && !topClean
            && target <= limit
            && nb.FailedReports < DriveFailureReportsToStop
            && nb.SentDriveFormat == format
            && nb.SentFormatHeld >= DriveHoldBursts
            && nb.SentSinceSettled > 0
            && nb.SentSinceSettled % (nb.SentSinceSettled <= DriveEarlyWindow ? DriveEarlyPace : DriveLatePace) == 0
            && !(now < nb.SentBarUntil[band] && nb.SentBarOffset[band] == target);
        return trial ? new DriveDecision(target, true) : new DriveDecision(advice, false);
    }

    /// <summary>
    /// A data burst to <paramref name="dest"/> was built: count the format's run, the bursts since the link settled and
    /// the trials sent. Called once per burst built, not again when a withdrawn burst is handed over.
    /// </summary>
    internal void NoteSent(int dest, int format, int offsetDb, bool trial, double now)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        if (nb.SentDriveFormat == format)
        {
            nb.SentFormatHeld++;
        }
        else
        {
            nb.SentDriveFormat = format;
            nb.SentFormatHeld = 1;
            nb.SentSinceSettled = 0;
        }

        if (nb.SentFormatHeld >= DriveHoldBursts)
        {
            nb.SentSinceSettled++;
        }

        if (trial)
        {
            nb.SentTrials++;
            nb.SentTrialsTotal++;
        }

        nb.TuneBurstsSinceSent++;
    }

    /// <summary>
    /// The neighbour's Tune item said what drive it advises this station to use. A rise is the proof a trial gained; two
    /// trials at one advice with no rise bar that drive here for ten minutes, doubling each time it is barred again.
    /// </summary>
    internal void HeardDriveAdvice(int sender, int? advice, bool trialsBarred, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        int? before = nb.AdvisedDriveOffset;
        if (advice is int given)
        {
            int old = before ?? 0;
            if (given > old)
            {
                nb.SentTrials = 0;
                if (nb.SentDriveFormat >= 0)
                {
                    ClearSentBar(nb, StandardFormats.Describe(nb.SentDriveFormat).Top);
                }
            }
            else if (given <= old && nb.SentTrials >= SenderTrialsToBar && nb.SentDriveFormat >= 0)
            {
                BarSent(nb, StandardFormats.Describe(nb.SentDriveFormat).Top, old + 1, now);
                nb.SentTrials = 0;
            }

            nb.AdvisedDriveOffset = given;
            nb.TrialsBarred = trialsBarred;
        }
        else
        {
            // 15 means the neighbour has no advice yet. Keep the last one it did give: a Tune item built before it
            // worked the advice out must not undo what a later one said, and no advice means no extra drive either way.
            nb.TrialsBarred = trialsBarred;
        }
    }

    /// <summary>A Tune item was written to <paramref name="sender"/>: count it, and after a few unanswered ones back the exchange off.</summary>
    internal void NoteTuneSent(int sender, bool shutdown, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        nb.TuneStarted = true;
        nb.TuneStoppedTold = shutdown;
        nb.TuneSentSinceHeard++;
        if (nb.TuneSentSinceHeard >= TuneItemsBeforeBackoff)
        {
            nb.TuneSentSinceHeard = 0;
            double wait = TuneBackoffSeconds;
            for (int i = 0; i < nb.TuneBackoffCount && wait < TuneBackoffMaxSeconds; i++)
            {
                wait *= 2.0;
            }

            nb.TuneGiveUpUntil = now + Math.Min(wait, TuneBackoffMaxSeconds);
            nb.TuneBackoffCount++;
        }
    }

    /// <summary>A Tune item was heard from <paramref name="sender"/>: the exchange is answered, so clear the backoff and the shutdown.</summary>
    internal void NoteTuneHeard(int sender, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        nb.Capability |= CalibrationCodec.FeatureTuning;
        nb.TuneHeard = true;
        nb.TuneSentSinceHeard = 0;
        nb.TuneGiveUpUntil = double.NegativeInfinity;
        nb.TuneBackoffCount = 0;
        nb.TuneStoppedTold = false;
    }

    /// <summary>True when the unanswered exchange is in its backoff, so the station should not offer another Tune item yet.</summary>
    internal bool TuneGivenUp(int sender, double now) => Neighbour(sender, now).TuneGiveUpUntil > now;

    /// <summary>
    /// A data burst from <paramref name="sender"/> has been judged. A decoded one may be the trial, or the burst after it;
    /// the opening's mean quality is the figure compared, because it is measured the same way for every burst of a format
    /// and survives a failed payload. An undecoded one breaks a comparison: the receiver's failure rows already have it.
    /// </summary>
    internal DriveUpdate NoteDriveBurst(int sender, int format, bool decoded, int usedOffsetDb, double openingMeanDb, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        nb.DriveBursts++;
        if (decoded)
        {
            // A decoded burst is the first advice: use no extra drive until a trial proves more helps. That is the
            // explicit 0 the sender needs before it may probe; a station it cannot hear gets no trials at all.
            if (nb.BandTop != 0)
            {
                // A path with a learned edge is not a clean path: the drive does not pay there, and the measurements
                // on the unlike cases say it can cost. Use the format's own drive.
                nb.DriveAdvice = 0;
            }
            else
            {
                nb.DriveAdvice ??= 0;
            }
        }

        if (!decoded || double.IsNaN(openingMeanDb))
        {
            nb.DriveTrialPending = false;
            return default;
        }

        int advice = nb.DriveAdvice ?? 0;
        int band = StandardFormats.Describe(format).Top;
        int max = MaxDriveOffset(nb, format);
        bool trial = usedOffsetDb == advice + 1
            && usedOffsetDb <= max
            && !(now < nb.DriveBarUntil[band] && nb.DriveBarOffset[band] == usedOffsetDb);
        if (trial)
        {
            nb.DriveTrialsSeen++;
        }

        DriveUpdate update = default;
        if (nb.DriveTrialPending)
        {
            if (format == nb.DriveTrialFormat && !trial)
            {
                double baseline = (nb.DriveTrialBeforeDb + openingMeanDb) / 2;
                double gain = nb.DriveTrialMeanDb - baseline;
                nb.DriveLastTrialMeanDb = nb.DriveTrialMeanDb;
                nb.DriveLastBeforeDb = nb.DriveTrialBeforeDb;
                nb.DriveLastAfterDb = openingMeanDb;
                update = FinishTrial(nb, band, gain, now);
            }
            else
            {
                // Another trial, or a different format: the first trial has no clean pair to compare with.
                nb.DriveTrialPending = false;
                nb.DriveTrialsDiscarded++;
            }
        }

        if (trial && nb.DriveFormat == format && nb.DriveOffset == advice)
        {
            nb.DriveTrialPending = true;
            nb.DriveTrialOffset = usedOffsetDb;
            nb.DriveTrialFormat = format;
            nb.DriveTrialMeanDb = openingMeanDb;
            nb.DriveTrialBeforeDb = nb.DriveMeanDb;
        }
        else if (trial)
        {
            nb.DriveTrialsUnpaired++;
        }

        nb.DriveFormat = format;
        nb.DriveOffset = usedOffsetDb;
        nb.DriveMeanDb = openingMeanDb;
        return update;
    }

    /// <summary>
    /// A failure held as too ambitious takes one decibel of advice back, at any time after a rise: an impaired transmitter
    /// must not keep drive the impairment punishes. A weaker path is a level change and leaves the drive alone. The drive
    /// is learned again from trials on a path that can take it.
    /// </summary>
    internal DriveUpdate NoteDriveHeldFailure(int sender, int format, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        if (nb.DriveAdvice is not int advice || advice <= 0 || nb.DriveBursts - nb.DriveAdviceBursts >= DriveUndoBursts)
        {
            return default;
        }

        nb.DriveAdvice = advice - 1;
        Array.Clear(nb.DriveBandGains);
        Array.Clear(nb.DriveBandMisses);
        nb.DriveFalls++;
        nb.DriveTrialPending = false;
        ClearReceiverBar(nb, StandardFormats.Describe(format).Top);
        return new DriveUpdate(false, true, false, advice, advice - 1, 0);
    }

    private DriveUpdate FinishTrial(LinkNeighbour nb, int band, double gain, double now)
    {
        nb.DriveTrialPending = false;
        nb.DriveLastGainDb = gain;
        nb.DriveTrialsFinished++;
        if (gain >= DriveGainDb)
        {
            nb.DriveBandGains[band]++;
            nb.DriveBandMisses[band] = 0;
            if (nb.DriveBandGains[band] < 2)
            {
                return new DriveUpdate(false, false, false, nb.DriveAdvice, nb.DriveAdvice, gain, nb.DriveTrialOffset, true);
            }

            int from = nb.DriveAdvice ?? 0;
            int to = nb.BandTop == 0 ? Math.Min(nb.DriveTrialOffset, MaxDriveOffset(nb, nb.DriveTrialFormat)) : 0;
            nb.DriveAdvice = to;
            nb.DriveAdviceBursts = nb.DriveBursts;
            nb.DriveBandGains[band] = 0;
            nb.DriveBandMisses[band] = 0;
            nb.DriveRises++;
            ClearReceiverBar(nb, band);
            return new DriveUpdate(to > from, false, false, from, to, gain, nb.DriveTrialOffset, true);
        }

        nb.DriveBandMisses[band]++;
        if (nb.DriveBandMisses[band] < 2)
        {
            return new DriveUpdate(false, false, false, nb.DriveAdvice, nb.DriveAdvice, gain, nb.DriveTrialOffset, true);
        }

        nb.DriveBandMisses[band] = 0;
        nb.DriveAdvice ??= 0;
        int count = nb.DriveBarCount[band];
        nb.DriveBarOffset[band] = nb.DriveTrialOffset;
        nb.DriveBarUntil[band] = now + BarSeconds(count);
        nb.DriveBarCount[band] = count + 1;
        nb.DriveBars++;
        return new DriveUpdate(false, false, true, nb.DriveAdvice, nb.DriveAdvice, gain, nb.DriveTrialOffset, true);
    }

    private static double BarSeconds(int count)
    {
        double seconds = DriveBarSeconds;
        for (int i = 0; i < count && seconds < DriveBarMaxSeconds; i++)
        {
            seconds *= 2;
        }

        return Math.Min(seconds, DriveBarMaxSeconds);
    }

    private static void BarSent(LinkNeighbour nb, int band, int offset, double now)
    {
        int count = nb.SentBarCount[band];
        nb.SentBarOffset[band] = offset;
        nb.SentBarUntil[band] = now + BarSeconds(count);
        nb.SentBarCount[band] = count + 1;
    }

    private static void ClearSentBar(LinkNeighbour nb, int band)
    {
        if ((uint)band < StandardFormats.Tops)
        {
            nb.SentBarUntil[band] = double.NegativeInfinity;
            nb.SentBarOffset[band] = -1;
            nb.SentBarCount[band] = 0;
        }
    }

    private static void ClearReceiverBar(LinkNeighbour nb, int band)
    {
        nb.DriveBarUntil[band] = double.NegativeInfinity;
        nb.DriveBarOffset[band] = -1;
        nb.DriveBarCount[band] = 0;
    }

    /// <summary>The most extra drive this receiver will advise for a format: what the sender's announced limits and its measured onset leave.</summary>
    private static int MaxDriveOffset(LinkNeighbour nb, int format)
    {
        int max = DriveTuningCodec.MaxOffsetDb;
        FormatSpec spec = StandardFormats.Describe(format);
        if (nb.TransmitLimits.Known)
        {
            double? drive = nb.TransmitLimits.EffectiveDrive(format);
            if (drive is null)
            {
                return 0;
            }

            max = Math.Min(max, (int)Math.Floor(drive.Value - spec.DriveDb + 1e-9));
        }

        if (nb.MeasuredOnsetDbfs is < 0)
        {
            return 0;
        }

        return Math.Clamp(max, 0, DriveTuningCodec.MaxOffsetDb);
    }

    // ---- the prototype's private methods ----

    /// <summary>What is held about a neighbour. Everything is dropped once they have gone unheard for <see cref="ForgetSeconds"/>, whichever way the station next comes to look at them (calls that take no time never drop anything).</summary>
    private LinkNeighbour Neighbour(int who, double? now)
    {
        if (who is < 1 or > 63)
        {
            throw new ArgumentOutOfRangeException(nameof(who), "a station number is 1 to 63.");
        }

        LinkNeighbour? nb = near[who];
        if (nb is null)
        {
            nb = near[who] = new LinkNeighbour();
        }
        else if (now is double t && nb.LastHeard is double heard && t - heard > ForgetSeconds)
        {
            nb.Reset();
        }

        return nb;
    }

    /// <summary>
    /// Folds one burst's per-carrier quality into the estimate. A neighbour not measured for <see cref="FreshSeconds"/> is measured
    /// as a new one is: its next few bursts count in full and may raise the recommendation at once.
    /// </summary>
    private void Measure(LinkNeighbour nb, ReadOnlySpan<double> quality, double footingDb, bool onlyIfWorse, double now)
    {
        if (quality.Length != Carriers)
        {
            throw new ArgumentException("quality must hold one value for each of the 333 carriers, or none.", nameof(quality));
        }

        if (nb.MeasuredAt is double last && now - last > FreshSeconds)
        {
            nb.Measures = 0;
        }

        Span<double> est = nb.Estimate;
        int seen = 0;
        for (int i = 0; i < Carriers; i++)
        {
            if (double.IsNaN(quality[i]))
            {
                continue;
            }

            double value = (10 * Math.Log10(Math.Max(quality[i], 1e-6))) - footingDb;
            if (onlyIfWorse)
            {
                value -= CoarseDb;
            }

            measured[i] = value;
            if (!double.IsNaN(est[i]))
            {
                seenNew[seen] = value;
                seenOld[seen] = est[i];
                seen++;
            }
        }

        double meanNew = 0;
        double meanOld = 0;
        if (seen > 0)
        {
            meanNew = PairwiseSum.Sum(seenNew.AsSpan(0, seen)) / seen;
            meanOld = PairwiseSum.Sum(seenOld.AsSpan(0, seen)) / seen;
            if (onlyIfWorse && meanNew >= meanOld - DropDb)
            {
                // One or two symbols of opening, read at a level that failed: the known carriers keep their estimate, but a carrier with no estimate yet
                // takes this burst's figure (already 3 dB down). That is how a receiver learns the top of a band from the wide burst that failed there.
                for (int i = 0; i < Carriers; i++)
                {
                    if (!double.IsNaN(quality[i]) && double.IsNaN(est[i]))
                    {
                        est[i] = measured[i];
                    }
                }

                LearnBand(nb, quality, footingDb, now);
                return;
            }
        }

        if (seen > 0 && meanNew < meanOld - DropDb)
        {
            // the path has got worse: believe it at once, not by halves, and take the carriers this burst did not measure down by as much
            double delta = meanNew - meanOld;
            for (int i = 0; i < Carriers; i++)
            {
                if (double.IsNaN(quality[i]))
                {
                    est[i] += delta;
                }
            }

            for (int i = 0; i < Carriers; i++)
            {
                if (!double.IsNaN(quality[i]))
                {
                    est[i] = measured[i];
                }
            }
        }
        else
        {
            // a neighbour only just heard has no history worth averaging with: its first few bursts count in full
            double w = nb.Measures < Settling ? 1.0 : Weight;
            int k = 0;
            for (int i = 0; i < Carriers; i++)
            {
                if (double.IsNaN(quality[i]))
                {
                    continue;
                }

                if (double.IsNaN(est[i]))
                {
                    est[i] = measured[i];
                }
                else
                {
                    est[i] = (((1 - w) * est[i]) + (w * measured[i]));
                    seenNew[k++] = est[i];
                }
            }

            if (seen > 0)
            {
                // the carriers this burst did not measure follow the ones it did, up as well as down
                double delta = (PairwiseSum.Sum(seenNew.AsSpan(0, k)) / k) - meanOld;
                for (int i = 0; i < Carriers; i++)
                {
                    if (double.IsNaN(quality[i]))
                    {
                        est[i] += delta;
                    }
                }
            }
        }

        nb.Measures++;
        nb.MeasuredAt = now;
        LearnBand(nb, quality, footingDb, now);
    }

    /// <summary>
    /// Learns the band the path from this neighbour carries, from the shape of the burst just measured: the widest standard band whose own top is within
    /// <see cref="MaxBandDropDb"/> of the passband, with the band above it measured and further down, is the band; a low cut is found the same way at the bottom. The burst's
    /// own quality is used, not the running estimate, because that mixes decoded payloads with coarse failed openings and a step between the two is not a property of the
    /// path. A narrowing is only proposed here: <see cref="ConsiderBandNarrowing"/> and <see cref="ConsiderLowEdgeNarrowing"/> take it only when a second measured burst agrees.
    /// </summary>
    private void LearnBand(LinkNeighbour nb, ReadOnlySpan<double> quality, double footingDb, double now)
    {
        int count = 0;
        for (int i = 0; i < Carriers; i++)
        {
            double hz = CarrierHz[i];
            if (hz >= PassbandLowHz && hz <= PassbandHighHz && !double.IsNaN(quality[i]))
            {
                levels[count++] = 10 * Math.Log10(Math.Max(quality[i], 1e-30)) - footingDb;
            }
        }

        if (count < 8)
        {
            return;
        }

        levels.AsSpan(0, count).Sort();
        double level = count % 2 == 1 ? levels[count / 2] : (levels[(count / 2) - 1] + levels[count / 2]) / 2;

        // The top of each band from this burst alone: the median of the upper half of its carriers, so that one noisy carrier cannot be taken for an edge. A band with nothing
        // measured says nothing.
        Span<double> top = stackalloc double[BandTops.Length];
        for (int b = 0; b < BandTops.Length; b++)
        {
            top[b] = double.NaN;
            int from = b == BandTops.Length - 1 ? 0 : BandTopCarrier[b + 1] + 1;
            int middle = (from + BandTopCarrier[b]) / 2;
            int n = 0;
            for (int i = middle; i <= BandTopCarrier[b]; i++)
            {
                if (!double.IsNaN(quality[i]))
                {
                    bandLevels[n++] = (10 * Math.Log10(Math.Max(quality[i], 1e-30))) - footingDb;
                }
            }

            if (n > 0)
            {
                bandLevels.AsSpan(0, n).Sort();
                top[b] = n % 2 == 1 ? bandLevels[n / 2] : (bandLevels[(n / 2) - 1] + bandLevels[n / 2]) / 2;
            }
        }

        // The widest band whose own top is still within reach of the passband, with the band above it measured and fallen away by a step. The burst has to reach above a
        // band to say anything about it, so a narrow burst never narrows the band; only one that reaches past the edge can. A weak signal is low across every band alike and a
        // tilt steps only a decibel or two a band, so neither leaves a step. The step is taken as a candidate here; a second burst has to agree before the band moves.
        for (int b = 0; b < BandTops.Length; b++)
        {
            if (double.IsNaN(top[b]))
            {
                continue;
            }

            if (top[b] < level - MaxBandDropDb)
            {
                continue;
            }

            // b == 0 says the full band carries; any other b says it only if the band above is measured and falls away, which a burst that stops short cannot say.
            bool full = b == 0;
            bool fallsAway = b > 0 && !double.IsNaN(top[b - 1]) && top[b - 1] < level - MinWiderDropDb && top[b - 1] <= top[b] - MinStepDb;
            if (full || fallsAway)
            {
                ConsiderBandNarrowing(nb, b, now);
            }

            break;
        }

        // The low edge: the lowest carrier measured, if a steep rise follows it, and the first carrier within reach of the passband. As at the top, that is a
        // candidate; a second burst has to agree. A burst that measures below a candidate edge and finds it sound contradicts the candidate and drops it.
        int lowest = -1;
        for (int i = 0; i < Carriers; i++)
        {
            if (!double.IsNaN(quality[i]))
            {
                lowest = i;
                break;
            }
        }

        if (lowest < 0)
        {
            return;
        }

        if ((10 * Math.Log10(Math.Max(quality[lowest], 1e-30))) - footingDb < level - LowEdgeDropDb)
        {
            for (int i = lowest; i < Carriers; i++)
            {
                if (!double.IsNaN(quality[i]) && (10 * Math.Log10(Math.Max(quality[i], 1e-30))) - footingDb >= level - LowEdgeWithinDb)
                {
                    ConsiderLowEdgeNarrowing(nb, CarrierHz[i], now);
                    break;
                }
            }
        }
        else if (nb.NarrowLowEdgeHz > 0 && CarrierHz[lowest] <= nb.NarrowLowEdgeHz)
        {
            nb.NarrowLowEdgeHz = 0.0;
        }
    }

    /// <summary>
    /// Takes one measured burst's proposal that the band ends at <paramref name="band"/> and narrows the learned band only when a second measured burst agrees within
    /// one standard band. A step in one burst can be a fade, an interferer or the burst's own noise; requiring the same edge on two bursts at least
    /// <see cref="NarrowGapSeconds"/> apart keeps one such event out of the session's learning. The narrower of the two is taken: the band cannot be recovered from
    /// being learned too wide, because a narrower format's payload says nothing above it, so when two bursts disagree by a band the safe one is the narrower. The
    /// candidate ages out after <see cref="NarrowAgeSeconds"/>; a burst that names a different edge starts the evidence again, and one that fits the learned band or a
    /// wider one contradicts it and drops it.
    /// </summary>
    private static void ConsiderBandNarrowing(LinkNeighbour nb, int band, double now)
    {
        if (band <= nb.BandTop)
        {
            nb.NarrowBand = 0;
            return;
        }

        if (nb.NarrowBand == 0 || now - nb.NarrowBandAt > NarrowAgeSeconds || Math.Abs(band - nb.NarrowBand) > 1)
        {
            nb.NarrowBand = band;
            nb.NarrowBandAt = now;
            return;
        }

        if (now - nb.NarrowBandAt < NarrowGapSeconds)
        {
            return;
        }

        nb.BandTop = Math.Max(nb.BandTop, Math.Max(nb.NarrowBand, band));
        nb.NarrowBand = 0;
        nb.WidenRun = 0;
    }

    /// <summary>
    /// The low edge's counterpart to <see cref="ConsiderBandNarrowing"/>: a candidate edge above the learned one is taken only when a second measured burst puts it within
    /// <see cref="LowEdgeAgreeHz"/>. The lower of the two is taken: the low edge has no widening rule, so one raised too far would last the session, while one left a
    /// carrier or two low can still be raised by a later pair. A burst whose lowest carrier is sound at or below the candidate drops it.
    /// </summary>
    private static void ConsiderLowEdgeNarrowing(LinkNeighbour nb, double edgeHz, double now)
    {
        if (edgeHz <= nb.LowEdgeHz)
        {
            nb.NarrowLowEdgeHz = 0.0;
            return;
        }

        if (nb.NarrowLowEdgeHz == 0.0 || now - nb.NarrowLowEdgeAt > NarrowAgeSeconds || Math.Abs(edgeHz - nb.NarrowLowEdgeHz) > LowEdgeAgreeHz)
        {
            nb.NarrowLowEdgeHz = edgeHz;
            nb.NarrowLowEdgeAt = now;
            return;
        }

        if (now - nb.NarrowLowEdgeAt < NarrowGapSeconds)
        {
            return;
        }

        nb.LowEdgeHz = Math.Max(nb.LowEdgeHz, Math.Min(nb.NarrowLowEdgeHz, edgeHz));
        nb.NarrowLowEdgeHz = 0.0;
    }

    /// <summary>
    /// Widens the learned band by one standard band when the burst's opening measures the next band up within <see cref="WidenReachDb"/> of the passband, on
    /// <see cref="WidenBursts"/> decoded bursts in a row. The opening is what reaches above a narrow payload: a 2 kHz format opens up to 3 kHz, and a 4 kHz or wider
    /// format opens on the full band, so only a burst that already reaches there can say anything. A burst that measures the band above beyond reach clears the run;
    /// one that does not reach it at all leaves the run alone. Both the passband and the band above are put on the same footing (the opening uses fewer carriers,
    /// so its carriers are individually stronger) before they are compared.
    /// </summary>
    private void ConsiderWidening(LinkNeighbour nb, int format, ReadOnlySpan<double> quality, ReadOnlySpan<double> opening)
    {
        if (nb.BandTop == 0 || opening.Length != Carriers)
        {
            return;
        }

        double payloadFooting = Footing(format);
        double openingFooting = Footing(format, opening: true);
        int count = 0;
        for (int i = 0; i < Carriers; i++)
        {
            double hz = CarrierHz[i];
            if (hz < PassbandLowHz || hz > PassbandHighHz)
            {
                continue;
            }

            double db = double.NaN;
            if (i < quality.Length && !double.IsNaN(quality[i]))
            {
                db = (10 * Math.Log10(Math.Max(quality[i], 1e-30))) - payloadFooting;
            }
            else if (!double.IsNaN(opening[i]))
            {
                db = (10 * Math.Log10(Math.Max(opening[i], 1e-30))) - openingFooting;
            }

            if (!double.IsNaN(db))
            {
                levels[count++] = db;
            }
        }

        if (count < 8)
        {
            return;
        }

        levels.AsSpan(0, count).Sort();
        double level = count % 2 == 1 ? levels[count / 2] : (levels[(count / 2) - 1] + levels[count / 2]) / 2;

        int b = nb.BandTop - 1;
        int from = b == BandTops.Length - 1 ? 0 : BandTopCarrier[b + 1] + 1;
        int middle = (from + BandTopCarrier[b]) / 2;
        int n = 0;
        for (int i = middle; i <= BandTopCarrier[b]; i++)
        {
            if (!double.IsNaN(opening[i]))
            {
                bandLevels[n++] = (10 * Math.Log10(Math.Max(opening[i], 1e-30))) - openingFooting;
            }
        }

        if (n == 0)
        {
            // The opening does not reach the next band up: it says nothing either way, and a run of bursts that do reach there is not broken by it.
            return;
        }

        bandLevels.AsSpan(0, n).Sort();
        double top = n % 2 == 1 ? bandLevels[n / 2] : (bandLevels[(n / 2) - 1] + bandLevels[n / 2]) / 2;
        if (top < level - WidenReachDb)
        {
            nb.WidenRun = 0;
            return;
        }

        nb.WidenRun++;
        if (nb.WidenRun >= WidenBursts)
        {
            nb.BandTop = b;
            nb.WidenRun = 0;
            nb.NarrowBand = 0;
        }
    }

    /// <summary>
    /// The estimate on all 333 carriers as power ratios, into the working profile; false when nothing has been measured. Carriers
    /// never measured (above the band of the narrow formats heard so far) are taken from the highest one that was, falling 20 dB a
    /// decade as FM noise does, less 3 dB of caution.
    /// </summary>
    private bool BuildProfile(LinkNeighbour nb)
    {
        ReadOnlySpan<double> est = nb.EstimateDb;
        int top = -1;
        for (int i = Carriers - 1; i >= 0; i--)
        {
            if (!double.IsNaN(est[i]))
            {
                top = i;
                break;
            }
        }

        if (top < 0)
        {
            return false;
        }

        // the median of the (up to) seven carriers ending at the highest one measured; NaN if any of them was not
        int first = Math.Max(0, top - 6);
        int count = top + 1 - first;
        bool gap = false;
        for (int i = 0; i < count; i++)
        {
            double v = est[first + i];
            gap |= double.IsNaN(v);
            window[i] = v;
        }

        double edge;
        if (gap)
        {
            edge = double.NaN;
        }
        else
        {
            Array.Sort(window, 0, count);
            edge = (count & 1) == 1 ? window[count / 2] : (window[(count / 2) - 1] + window[count / 2]) / 2;
        }

        double bandTopHz = BandTops[nb.BandTop];
        for (int i = 0; i < Carriers; i++)
        {
            if (CarrierHz[i] > bandTopHz + 1.0 || (nb.LowEdgeHz > 0 && CarrierHz[i] < nb.LowEdgeHz - 1.0))
            {
                profile[i] = OutsideBand;
                continue;
            }

            double v = est[i];
            if (i > top)
            {
                v = edge - (20 * Math.Log10(CarrierHz[i] / CarrierHz[top])) - 3.0;
            }
            else if (double.IsNaN(v))
            {
                v = edge;
            }

            profile[i] = Math.Pow(10.0, v / 10);
        }

        return true;
    }

    /// <summary>Step down at once; step up only when the faster format has had its margin for two bursts running.</summary>
    private int? Recommend(LinkNeighbour nb, double now)
    {
        if (!BuildProfile(nb))
        {
            return nb.Recommended;
        }

        // A band wider than the learned one may be used if its formats open the same way, because the profile counts every carrier above the learned top as nothing: such a format holds only on the
        // carriers the path is known to pass, and its opening is one already being found (M0LTE.OfdmFm#152, #158). A band that opens wider is out, and so is an opening that is left out.
        int narrowest = WidestBandOpening(OpeningOfBand(nb.BandTop));
        // An opening that their key-up would leave no whole training symbol of is left out too: it would not be found, and nothing would say why (M0LTE.OfdmFm#133).
        int leftOut = Math.Max(OpeningsLeftOut(nb, now), FirstOpeningAfterCut(nb.OpeningCut));
        if (leftOut != 0)
        {
            narrowest = Math.Max(narrowest, WidestBandOpening((FormatOpening)leftOut));
        }

        int want = StandardFormats.Recommend(profile, nb.EffectiveMargin, 0.0, nb.Ceiling, narrowest, nb.TransmitLimits, headerMustHold: true);
        if (nb.Recommended is not int current || StandardFormats.Rate(want) <= StandardFormats.Rate(current) || nb.Measures <= Settling
            || StandardFormats.Describe(current).FirstListBand < narrowest)
        {
            // down at once, and at once too when the format recommended is no longer allowed: its opening has been barred or its band learned away
            nb.Recommended = want;
            nb.Pending = null;
        }
        else if (nb.Pending is int pending)
        {
            // two bursts running have supported something faster: take the slower of the two, which both did
            nb.Recommended = StandardFormats.Rate(want) <= StandardFormats.Rate(pending) ? want : pending;
            nb.Pending = null;
        }
        else
        {
            nb.Pending = want;
        }

        return nb.Recommended;
    }

    /// <summary>int(age // 30) with floor division as the prototype's language does it for doubles.</summary>
    private static int RungsOfAge(double age)
    {
        double mod = age % FreshSeconds;
        double div = (age - mod) / FreshSeconds;
        double floor = Math.Floor(div);
        if (div - floor > 0.5)
        {
            floor += 1.0;
        }

        return (int)Math.Min(floor, int.MaxValue);
    }

    private static double[] BuildCarrierHz()
    {
        var hz = new double[Carriers];
        for (int k = 0; k < Carriers; k++)
        {
            hz[k] = (9 + k) * 48000.0 / 2048;
        }

        return hz;
    }

    private static int CarriersUpTo(double topHz)
    {
        int n = 0;
        foreach (double f in CarrierHz)
        {
            if (f <= topHz)
            {
                n++;
            }
        }

        return n;
    }
}
