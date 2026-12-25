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

    /// <summary>
    /// Quality on each of the 333 carriers, in dB, as a full-band burst at full drive would show it; NaN where nothing has been measured, and negative infinity where a probe looked and found
    /// nothing: such a carrier counts as carrying nothing until a later measurement reaches it.
    /// </summary>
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

    /// <summary>
    /// The estimate when the latest of those formats was chosen, before its failure moved it: two bursts lift the hold, and a further failure is not a repeat, once the path measures
    /// <see cref="LinkAdaptation.DropDb"/> better (#135). Kept carrier by carrier, because two estimates are compared only on the carriers both have a figure for. All NaN when none is held.
    /// </summary>
    internal readonly double[] FailedEstimate = new double[StandardFormats.FullBandCarriers];

    /// <summary>Bursts from them that decoded, and that failed with nothing put down to another signal, at each format since the record began, both halved once together they pass 64. A format's evidence is these summed over it and its near neighbours (<see cref="LinkAdaptation.EvidenceOf"/>): one that has decoded at least as often as it failed has worked, and its failure waits only the usual two bursts (#135).</summary>
    internal readonly int[] DecodedCount = new int[StandardFormats.Count];

    internal readonly int[] FailedCount = new int[StandardFormats.Count];

    /// <summary>When each format last decoded from them, seconds, or -infinity: the cap after a failure is the fastest rate under it that decoded in the last <see cref="LinkAdaptation.FreshSeconds"/>, whatever its edges (#135).</summary>
    internal readonly double[] DecodedAt = new double[StandardFormats.Count];

    /// <summary>Data bursts from them decoded running, broken by any failure, held or not: what a failure needs before it to be put down to a hit at the start (#123).</summary>
    internal int DecodedRun { get; set; }

    /// <summary>Data bursts from them since one that failed was let off as a hit at the start: the next is let off only after <see cref="LinkAdaptation.StartHitEvery"/> of them.</summary>
    internal int SinceStartHit { get; set; }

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

    /// <summary>The value of the last Lead item sent to them, or -1000 before one, and how many times running it has gone: an unchanged value goes twice and then not again, unless it is below nothing, when it goes again a minute apart.</summary>
    internal int LeadSentValue { get; set; }

    internal int LeadSentRepeats { get; set; }

    /// <summary>When a Lead item last went to them, seconds.</summary>
    internal double LeadSentAt { get; set; }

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

    /// <summary>The estimate after the last decoded burst that was measured, which the next is compared with for <see cref="SteadinessDb"/>. NaN where it had no figure.</summary>
    internal readonly double[] LastEstimate = new double[StandardFormats.FullBandCarriers];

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
    /// The widest top edge the path from this neighbour has been measured to carry, as <see cref="FormatSpec.Top"/>: 0 the widest, and what holds until an edge is learned. It narrows on an edge seen
    /// in two measurements that agree, and widens when three decoded bursts running show more within reach of the passband.
    /// </summary>
    internal int TopEdge { get; set; }

    /// <summary>A top edge narrower than <see cref="TopEdge"/> proposed by one measurement, waiting for a second to agree; 0 when there is none.</summary>
    internal int NarrowTop { get; set; }

    /// <summary>When that measurement was made, seconds, and whether it was a probe.</summary>
    internal double NarrowTopAt { get; set; }

    internal bool NarrowTopFromProbe { get; set; }

    /// <summary>Decoded bursts running whose openings show the path passing more than the top it is held to, and the narrowest of the tops they show.</summary>
    internal int WidenRun { get; set; }

    internal int WidenTop { get; set; }

    /// <summary>The low edge the path has been measured to need, as <see cref="FormatSpec.Low"/>: 0, the first tone, until one is learned. It rises and falls as the top edge does.</summary>
    internal int LowEdge { get; set; }

    /// <summary>A low edge above <see cref="LowEdge"/> proposed by one measurement, waiting for a second to agree; 0 when there is none.</summary>
    internal int RaisedLow { get; set; }

    internal double RaisedLowAt { get; set; }

    internal bool RaisedLowFromProbe { get; set; }

    /// <summary>Decoded bursts running whose openings show the four tones of the low edge below within reach of the passband.</summary>
    internal int LowerRun { get; set; }

    /// <summary>
    /// The widest top whose edge the last measured probe showed open, or 0 before one: nothing wider is recommended, learned edge or not, until a decoded burst or a later probe shows more. One probe
    /// is enough for this, where learning an edge takes two measurements: it says what has been seen to arrive, not that there is a wall.
    /// </summary>
    internal int ProbeTop { get; set; }

    /// <summary>The top the last measured probe showed within reach of the passband on tones it detected, waiting for a second probe to widen the learned edge; -1 when there is none.</summary>
    internal int ProbeWiderTop { get; set; }

    /// <summary>The same for the low edge.</summary>
    internal int ProbeLowerLow { get; set; }

    /// <summary>When that probe was measured, seconds.</summary>
    internal double ProbeAt { get; set; }

    /// <summary>When a burst with each top edge last decoded from them, seconds, or -infinity.</summary>
    internal readonly double[] TopDecodedAt = new double[StandardFormats.Tops];

    /// <summary>As a sender: when a probe last went to them, seconds, or null.</summary>
    internal double? ProbeSentAt { get; set; }

    /// <summary>As a sender: whether a report has come from them since that probe, and the rate of the first one that did, kbit/s.</summary>
    internal bool ReportSinceProbe { get; set; }

    internal double ProbeReportRate { get; set; }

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

    /// <summary>Trials that gained at least the threshold, and misses in a row, for each group of formats that open alike at the same drive (<see cref="LinkAdaptation.DriveGroup"/>), as are the bars below.</summary>
    internal readonly int[] DriveGains = new int[LinkAdaptation.DriveGroups];

    internal readonly int[] DriveMisses = new int[LinkAdaptation.DriveGroups];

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

    internal readonly int[] DriveBarCount = new int[LinkAdaptation.DriveGroups];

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

    internal readonly int[] SentBarCount = new int[LinkAdaptation.DriveGroups];

    internal readonly int[] SentBarOffset = NewOffsets();

    internal Span<double> Estimate => db;

    private static double[] NewBars()
    {
        var bars = new double[LinkAdaptation.DriveGroups];
        Array.Fill(bars, double.NegativeInfinity);
        return bars;
    }

    private static int[] NewOffsets()
    {
        var offsets = new int[LinkAdaptation.DriveGroups];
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
        Array.Fill(FailedEstimate, double.NaN);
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
        Array.Fill(LastEstimate, double.NaN);
        Classified = false;
        NotHeldRun = 0;
        DecodedRun = 0;
        SinceStartHit = LinkAdaptation.StartHitEvery;
        LeadSeenMin = int.MaxValue;
        LeadSeenCount = 0;
        LeadSeenLast = 0;
        LeadSentValue = -1000;
        LeadSentRepeats = 0;
        LeadSentAt = 0;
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
        TopEdge = 0;
        NarrowTop = 0;
        NarrowTopAt = 0.0;
        NarrowTopFromProbe = false;
        WidenRun = 0;
        WidenTop = 0;
        LowEdge = 0;
        RaisedLow = 0;
        RaisedLowAt = 0.0;
        RaisedLowFromProbe = false;
        LowerRun = 0;
        ProbeTop = 0;
        ProbeWiderTop = -1;
        ProbeLowerLow = -1;
        ProbeAt = double.NegativeInfinity;
        Array.Fill(TopDecodedAt, double.NegativeInfinity);
        ProbeSentAt = null;
        ReportSinceProbe = false;
        ProbeReportRate = 0.0;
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
        Array.Clear(DriveGains);
        Array.Clear(DriveMisses);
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
public sealed partial class LinkAdaptation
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

    /// <summary>
    /// Data bursts from a neighbour for each failure of theirs let off as a hit at the start: 50, what the margin is set to settle at. A format on the steep part of its curve loses one burst in ten or
    /// so, each after enough good ones to look like a one-off, and would otherwise be kept for good (M0LTE.OfdmFm#158).
    /// </summary>
    internal const int StartHitEvery = 50;

    /// <summary>How much faster a format must be to replace one that still holds: 3 percent. Formats are a quarter of a percent apart, so less than this is the estimate moving and not the path.</summary>
    internal const double StepUpRatio = 1.03;

    /// <summary>Bursts from a new neighbour that count in full and may raise the recommendation at once.</summary>
    public const int Settling = 3;

    /// <summary>Decibels taken off what a failed burst's opening measures by the public <see cref="HeardData"/>, and off what a probe on a failed burst measures where nothing was known.</summary>
    public const double CoarseDb = 3.0;

    private const int Carriers = StandardFormats.FullBandCarriers;
    private const int Neighbours = 64;

    /// <summary>How much worse than the payload just decoded a probe may read, dB, before it is not believed.</summary>
    private const double ProbeWorseDb = 3.0;

    // The frequency of each carrier, Hz: bins 9 up, 48000 / 2048 apart.
    private static readonly double[] CarrierHz = BuildCarrierHz();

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

    private readonly LinkNeighbour?[] near = new LinkNeighbour?[Neighbours];

    // Working space, so that no call allocates.
    private readonly double[] measured = new double[Carriers];
    private readonly double[] seenNew = new double[Carriers];
    private readonly double[] seenOld = new double[Carriers];
    private readonly double[] profile = new double[Carriers];
    private readonly double[] window = new double[7];
    private readonly double[] chosenAt = new double[Carriers];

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
            carriers = StandardFormats.OpeningCarriers(s.Opening);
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
    /// sudden, then isolated symbols, then flutter, then a hit at the start. The weaker-path test uses the existing 2 dB measurement drop, on the median carrier and with what the opening reads high by taken off (<see cref="OpeningReading"/>), so a few bad carriers do not make a path look weak. A symbol is an isolated bad one when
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

        // The opening is more than the existing 2 dB measurement drop under the estimate, with what an opening like it reads high by taken off,
        // on the median carrier, so a few bad carriers do not make a path look weak. The clean parts of the burst are what the median shows.
        bool openingIsWeak = quality.Length == Carriers && WeakerThanEstimate(nb, quality, heardFormat);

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
        // Only a one-off is let off: the five bursts before it decoded running, and none was let off in the last fifty. A format that fails behind a good opening more often than that is too ambitious, and is held against the path (#123).
        if (!openingIsWeak && !heldNow && nb.DecodedRun >= StartHitAfter && nb.SinceStartHit >= StartHitEvery && nb.LastDecodedFormat is int worked && nb.LastDecodedAt is double at && now - at <= FreshSeconds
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

    private static bool WeakerThanEstimate(LinkNeighbour nb, ReadOnlySpan<double> quality, int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double footingDb = Footing(format, opening: true);
        double high = OpeningReading.HighDb(spec.Opening, spec.DriveDb);
        double ceiling = OpeningReading.CeilingDb(spec.Opening, spec.DriveDb);
        ReadOnlySpan<double> est = nb.Estimate;
        Span<double> drops = stackalloc double[Carriers];
        int seen = 0;
        for (int i = 0; i < Carriers; i++)
        {
            if (double.IsNaN(quality[i]) || !double.IsFinite(est[i]))
            {
                continue;
            }

            // what an opening like this would read on the path as it is known, and no more than one can read at all
            drops[seen++] = (10.0 * Math.Log10(Math.Max(quality[i], 1e-6))) - Math.Min(est[i] + footingDb + high, ceiling);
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

    /// <summary>
    /// The formats whose results count as <paramref name="format"/>'s own: itself, and those whose rate is within half a rate step of its rate and whose rung is at most one away. There are 1873 rates a
    /// quarter of a percent apart, so results kept for each alone would scatter. There is no grid, because a grid has edges: 8.77 and 9.80 kbit/s, which the bench of 20 December 2026 showed working
    /// and failing on one path, must stay apart (#135). The first-contact format, which identifications and bursts to everyone use, is evidence for nothing but itself. No two formats of the first
    /// list are near enough to share.
    /// </summary>
    internal static ReadOnlySpan<short> EvidenceOf(int format) => Alike.Value[format];

    private static readonly Lazy<short[][]> Alike = new(() =>
    {
        var alike = new short[StandardFormats.Count][];
        var some = new List<short>();
        for (int n = 0; n < alike.Length; n++)
        {
            FormatSpec s = StandardFormats.Describe(n);
            some.Clear();
            for (int rung = Math.Max(0, s.Rung - 1); rung <= Math.Min(StandardFormats.Rungs - 1, s.Rung + 1); rung++)
            {
                for (int edges = rung; edges < StandardFormats.Count; edges += StandardFormats.Rungs)
                {
                    double ratio = StandardFormats.Rate(edges) / s.KbitPerSecond;
                    if (edges == n || (edges != StandardFormats.FirstContact && ratio <= StandardFormats.HalfStepRatio && ratio >= 1 / StandardFormats.HalfStepRatio))
                    {
                        some.Add((short)edges);
                    }
                }
            }

            alike[n] = [.. some];
        }

        return alike;
    });

    /// <summary>
    /// Halves both of a format's counts once together they pass <see cref="RepeatWait"/>, so what it did long ago weighs less than what it does now and one that has
    /// stopped working is found out within a bounded number of failures, as learned state should age (design goal 10). The figure is the hold's own length (#135). Its near neighbours' counts are left
    /// alone, since each is also some other format's evidence.
    /// </summary>
    private static void AgeCounts(LinkNeighbour nb, int format)
    {
        if (nb.DecodedCount[format] + nb.FailedCount[format] <= RepeatWait)
        {
            return;
        }

        nb.DecodedCount[format] /= 2;
        nb.FailedCount[format] = (nb.FailedCount[format] + 1) / 2; // rounded up, so halving never turns a format that has not worked into one that has
    }

    /// <summary>The fastest data format no faster than <paramref name="mostKbit"/> that has worked from the neighbour, or null when none has. The first-contact format, which identifications and bursts to everyone use, does not count (#135).</summary>
    private static int? FastestWorked(LinkNeighbour nb, double mostKbit)
    {
        int? best = null;
        double bestRate = 0.0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            if (nb.DecodedCount[n] == 0 || n == StandardFormats.FirstContact)
            {
                continue;
            }

            double rate = StandardFormats.Rate(n);
            if (rate <= mostKbit && rate > bestRate && HasWorked(nb, n))
            {
                best = n;
                bestRate = rate;
            }
        }

        return best;
    }

    /// <summary>
    /// Whether <paramref name="format"/> has worked from the neighbour: since the record began, bursts at it or at a near neighbour of it (<see cref="EvidenceOf"/>) decoded at least as often as they
    /// failed. A rate that fails more than half the time is plainly not beating the one failure in fifty the margin settles at, so no figure is tuned here (#135).
    /// </summary>
    private static bool HasWorked(LinkNeighbour nb, int format)
    {
        int decoded = 0;
        int failed = 0;
        foreach (short n in EvidenceOf(format))
        {
            decoded += nb.DecodedCount[n];
            failed += nb.FailedCount[n];
        }

        return decoded > 0 && decoded >= failed;
    }

    /// <summary>The fastest data format no faster than <paramref name="mostKbit"/> that decoded from the neighbour in the last <see cref="FreshSeconds"/>, whatever its edges, or null when none did; the first-contact format does not count (#135).</summary>
    private static int? FastestRecentlyDecoded(LinkNeighbour nb, double mostKbit, double now)
    {
        int? best = null;
        double bestRate = 0.0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            if (now - nb.DecodedAt[n] <= FreshSeconds && n != StandardFormats.FirstContact && StandardFormats.Rate(n) is double rate && rate <= mostKbit && rate > bestRate)
            {
                best = n;
                bestRate = rate;
            }
        }

        return best;
    }

    /// <summary>
    /// The mean rise, dB, from one estimate to another over the carriers both have a figure for, or NaN when they share none. Estimates cover different carriers at different times (a payload's, a
    /// probe's), and means over different carriers are not comparable.
    /// </summary>
    private static double MeanRise(ReadOnlySpan<double> from, ReadOnlySpan<double> to)
    {
        double sum = 0.0;
        int seen = 0;
        for (int i = 0; i < Carriers; i++)
        {
            if (double.IsFinite(from[i]) && double.IsFinite(to[i]))
            {
                sum += to[i] - from[i];
                seen++;
            }
        }

        return seen > 0 ? sum / seen : double.NaN;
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
    /// where it measured nothing), which the widening rules need because the payload alone never reaches past its own edges, and <paramref name="openingLow"/> what it measured on the first four tones
    /// of each low edge by themselves. <paramref name="probe"/> is the probe that followed the burst, if one did and was measured.
    /// </summary>
    internal LinkReport? HeardDataClassified(int sender, int dest, int heardFormat, bool decoded, ReadOnlySpan<double> quality, double now, double? footingDb, bool sudden, LinkReport? theirReport, int? capability, LossClass loss, ReadOnlySpan<double> openingQuality = default, ReadOnlySpan<double> openingLow = default, ProbeReading probe = default) =>
        HeardDataCore(sender, dest, heardFormat, decoded, quality, openingQuality, now, footingDb, sudden, theirReport, capability, loss, openingLow, probe);

    private LinkReport? HeardDataCore(int sender, int dest, int heardFormat, bool decoded, ReadOnlySpan<double> quality, ReadOnlySpan<double> openingQuality, double now, double? footingDb, bool sudden, LinkReport? theirReport, int? capability, LossClass loss, ReadOnlySpan<double> openingLow = default, ProbeReading probe = default)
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
        double roseDb = double.NaN;
        if (penalise)
        {
            nb.EstimateDb.CopyTo(chosenAt);
            roseDb = MeanRise(nb.FailedEstimate, chosenAt);
        }

        bool measured = !quality.IsEmpty && measure;
        if (measured)
        {
            // a burst something else came on top of says nothing about the path
            Measure(nb, quality, footingDb ?? Footing(heardFormat), !decoded, now, classified ? heardFormat : null);
        }

        if (decoded && classified)
        {
            int top = StandardFormats.Describe(heardFormat).Top;
            nb.TopDecodedAt[top] = now;
            if (top < nb.ProbeTop && top >= nb.TopEdge)
            {
                nb.ProbeTop = top;
            }

            double moved = measured ? MeanRise(nb.LastEstimate, nb.EstimateDb) : double.NaN;
            if (!double.IsNaN(moved))
            {
                nb.SteadinessDb = (0.8 * nb.SteadinessDb) + (0.2 * Math.Abs(moved));
            }

            if (measured)
            {
                ConsiderWidening(nb, heardFormat, quality, openingQuality, openingLow);
            }
        }

        // The probe that came with a burst is judged by what became of the burst: one that something landed on, or that fluttered, was not measured.
        if (measured && !probe.IsEmpty)
        {
            MeasureProbe(nb, probe, quality, footingDb ?? Footing(heardFormat), decoded ? ProbeWith.Decoded : ProbeWith.Failed, now);
        }

        if (measured && decoded && classified)
        {
            nb.EstimateDb.CopyTo(nb.LastEstimate);
        }

        if (!decoded)
        {
            // three decoded bursts running: a failure breaks the run, so a path that is moving has to prove itself again
            nb.WidenRun = 0;
            nb.LowerRun = 0;
        }

        nb.LastHeard = now;
        nb.Unanswered = 0;
        nb.HitRate = (0.9 * nb.HitRate) + (hit ? 0.1 : 0.0);
        nb.SinceStartHit = loss == LossClass.HitAtStart ? 0 : Math.Min(nb.SinceStartHit + 1, StartHitEvery);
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
            if (nb.Hold is not null && (++nb.HoldGood >= RepeatWait || (nb.HoldGood >= 2 && MeanRise(nb.FailedEstimate, nb.EstimateDb) >= DropDb)))
            {
                ReleaseHold(nb);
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

            // The cap: one rung slower at the failed format's own edges, or the fastest data rate at least half a step under the failure that decoded lately, whatever its edges, if that is faster. Half a
            // step and not a whole one: the bench had 9.80 kbit/s failing and 8.77 working, 10.6 percent under it. The public HeardData keeps one rung slower.
            double failedRate = StandardFormats.Rate(heardFormat);
            double under = failedRate / StandardFormats.HalfStepRatio;
            int rungUnder = StandardFormats.Slower(heardFormat, 1);
            int? down = rungUnder;
            if (classified && FastestRecentlyDecoded(nb, under, now) is int recent && StandardFormats.Rate(recent) > StandardFormats.Rate(rungUnder))
            {
                down = recent;
            }

            if (classified && heardFormat == StandardFormats.FirstContact && FastestRecentlyDecoded(nb, double.PositiveInfinity, now) is not null)
            {
                // The first-contact format is what everything falls back to. When something faster has just got through, its failure is that burst's own bad luck and no reason to hold the rest down to it.
                down = null;
            }

            if (classified && loss is LossClass.TooAmbitious && !double.IsNaN(MeanRise(chosenAt, chosenAt)) && !HasWorked(nb, heardFormat)
                && FastestWorked(nb, under) is int workedUnder
                && (FastestWorked(nb, double.PositiveInfinity) is not int worked || failedRate > StandardFormats.Rate(worked)))
            {
                // A data rate that has not worked here, faster than every one that has, is held back, and a repeat renews the hold. The hold only keeps the failed rate out: it is at the faster of
                // one rung slower at the failed format's edges and the fastest data rate at least half a step under the failure that has worked, so it never sits under the cap, and the estimate and the
                // margin choose underneath as usual. With no data rate under the failure that has worked there is no hold, only the cap (#135, the bench of 20 December 2026). A failure at a rate that has
                // worked, or at one slower than a rate that has, leaves a hold as it is. The cost is deliberate: a fresh link whose estimate flatters the path pays one failure per rung between
                // that estimate and the working rate (five on the bench of 20 December 2026). Do not let the hold sit lower to save them; that is what pinned a fresh link at 0.25 kbit/s.
                int hold = StandardFormats.Rate(workedUnder) > StandardFormats.Rate(rungUnder) ? workedUnder : rungUnder;
                nb.FailedRepeats = nb.Hold is not null && roseDb < DropDb ? nb.FailedRepeats + 1 : 1;
                chosenAt.CopyTo(nb.FailedEstimate.AsSpan());
                nb.HoldGood = 0;
                if (nb.Hold is not int held || StandardFormats.Rate(hold) < StandardFormats.Rate(held))
                {
                    nb.Hold = hold;
                }
            }
            else if (!classified || loss is LossClass.WeakerPath)
            {
                // a weaker path is a level change, not the rate's fault, and the public HeardData holds nothing back
                ReleaseHold(nb);
            }

            if (nb.Recommended is not int recommended || failedRate <= StandardFormats.Rate(recommended))
            {
                nb.Margin = Math.Min(MarginMax, nb.Margin + MarginUp);
            }

            if (down is int to && (nb.Cap is not int cap || StandardFormats.Rate(to) < StandardFormats.Rate(cap)))
            {
                nb.Cap = to;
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

        if (nb.Told is int told && rec is int after && after != told && (classified ? WorthTelling(nb, told, after, now)
            : droppedFrom is int before && StandardFormats.Rate(after) < StandardFormats.Rate(before) && StandardFormats.Rate(after) < StandardFormats.Rate(told)))
        {
            nb.Told = rec;
            return new LinkReport(rec, false);
        }

        return null;
    }

    /// <summary>
    /// Whether a neighbour told <paramref name="told"/> is sent a report by itself that it is now <paramref name="after"/>: when that is a whole rate step slower, so that small falls add up and none is
    /// reported alone, or when what they were told is no longer allowed, whatever the difference in rate. They would go on sending past an edge, or with an opening that is not found.
    /// </summary>
    private static bool WorthTelling(LinkNeighbour nb, int told, int after, double now) =>
        StandardFormats.Rate(after) * StandardFormats.StepRatio <= StandardFormats.Rate(told) * (1 + 1e-9) || !StandardFormats.Allowed(told, nb.Ceiling, AllowedFrom(nb, now));

    private static void ReleaseHold(LinkNeighbour nb)
    {
        nb.Hold = null;
        nb.FailedRepeats = 0;
        Array.Fill(nb.FailedEstimate, double.NaN);
    }

    /// <summary>
    /// A probe that came by itself, with a report: measured as a burst is, and the recommendation worked out again. Returns the report to send by itself now, or null.
    /// </summary>
    internal LinkReport? HeardProbe(int sender, ProbeReading probe, double now)
    {
        LinkNeighbour nb = Neighbour(sender, now);
        nb.LastHeard = now;
        nb.Classified = true;
        if (probe.IsEmpty || !MeasureProbe(nb, probe, default, 0.0, ProbeWith.Report, now))
        {
            return null;
        }

        int? rec = Recommend(nb, now);
        if (nb.Told is int told && rec is int after && after != told && WorthTelling(nb, told, after, now))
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
        if (nb.Recommended is int recommended && !StandardFormats.Allowed(recommended, nb.Ceiling, AllowedFrom(nb, now)))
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

        return opening == (int)FormatOpening.UpTo1500Hz ? StandardFormats.FirstContact : WithinOwnLimits(StandardFormats.Number(0, WidestTopOpening(FormatOpening.UpTo3000Hz), 0));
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

        if (failed && notHeld && !nb.ReportSinceProbe)
        {
            // Something landed on the last burst, so the probe behind it was not measured either: as if it had not been sent.
            nb.ProbeSentAt = null;
        }

        if (recommended is int format)
        {
            if (!nb.ReportSinceProbe)
            {
                nb.ReportSinceProbe = true;
                nb.ProbeReportRate = StandardFormats.Rate(format);
            }

            nb.ReportFormat = format;
            nb.ReportTime = now;
            nb.ReportNotHeld = notHeld;
            nb.Silences = 0;
        }

        nb.Unanswered = 0;
        nb.LastHeard = now;
    }

    /// <summary>How long a probe stands before the next, seconds: five minutes.</summary>
    internal const double ProbeSeconds = 300.0;

    /// <summary>How many rate steps the format a neighbour recommends may rise from what it recommended after the last probe before the next is due: three. The path has got better, and what the last did not find may be there.</summary>
    internal const int ProbeRise = 3;

    /// <summary>
    /// Whether the next data burst or report to <paramref name="dest"/> carries a probe: none has gone to them, or nothing they have recommended says that they had the last, or it was five minutes ago, or
    /// the path has got better since. <paramref name="gaveUp"/>: this station's queries to them have gone unanswered to the last, so a probe goes every five minutes and no oftener.
    /// </summary>
    internal bool ProbeDue(int dest, double now, bool gaveUp)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        if (nb.ProbeSentAt is not double at || now - at >= ProbeSeconds)
        {
            return true;
        }

        return nb.ReportSinceProbe
            ? nb.ReportFormat is int format && StandardFormats.Rate(format) >= nb.ProbeReportRate * Math.Pow(StandardFormats.StepRatio, ProbeRise) * (1 - 1e-9)
            : !gaveUp;
    }

    /// <summary>A burst with a probe behind it is on the air to <paramref name="dest"/>.</summary>
    internal void ProbeSent(int dest, double now)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        nb.ProbeSentAt = now;
        nb.ReportSinceProbe = false;
    }

    /// <summary>The same for an identification, which is for everyone in hearing.</summary>
    internal void ProbeSentToEveryone(double now)
    {
        for (int who = 1; who < Neighbours; who++)
        {
            if (near[who] is not null)
            {
                ProbeSent(who, now);
            }
        }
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

        // a top the station's own cap does not fit at drive 0 is not used: step down to one it does use. Its drive is clamped at rendering.
        n = WithinOwnLimits(n);

        // asking costs the far end a fifth of a second; it is worth it when nothing has come back from them lately
        return new LinkChoice(n, wanted || nb.Silences != 0 || nb.Unanswered >= 2);
    }

    /// <summary>
    /// Brings a format within the tops the station's own cap uses (<see cref="StandardFormats.WithinLimits"/>). The first-contact format's top always is one: a cap too small for it is refused when it is set.
    /// </summary>
    private int WithinOwnLimits(int n) => OwnTransmitLimits.Known ? StandardFormats.WithinLimits(n, OwnTransmitLimits) : n;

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
            own = StandardFormats.Slower(StandardFormats.Recommend(profile, nb.EffectiveMargin, 0.0, null, AllowedFrom(nb, now) with { Limits = OwnTransmitLimits }), Caution);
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

    /// <summary>How many groups <see cref="DriveGroup"/> sorts formats into: three openings, three drives.</summary>
    internal const int DriveGroups = 9;

    /// <summary>
    /// The formats a drive trial speaks for: those that open alike and are sent at the same drive. What a trial measures is the opening, which does not depend on the payload's edges or rung, and with
    /// 2048 formats the results of each alone would never add up.
    /// </summary>
    internal static int DriveGroup(int format)
    {
        FormatSpec s = StandardFormats.Describe(format);
        return (3 * (int)s.Opening) + (s.DriveDb >= 6.0 ? 2 : s.DriveDb >= 3.0 ? 1 : 0);
    }

    /// <summary>
    /// Whether an edge of the path has been learned, top or low, or one measurement has shown one and a second has yet to agree: extra drive does not pay there, and the measurements on the unlike cases
    /// say it can cost. A probe holds the formats inside a wall it has seen without teaching the edge, and with only learned edges counted, trials went on for minutes on a path that ends in one.
    /// </summary>
    internal static bool HasLearnedEdge(LinkNeighbour nb) => nb.TopEdge != 0 || nb.LowEdge != 0 || nb.NarrowTop != 0 || nb.RaisedLow != 0;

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
        int group = DriveGroup(format);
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
            && nb.SentDriveFormat >= 0
            && DriveGroup(nb.SentDriveFormat) == group
            && nb.SentFormatHeld >= DriveHoldBursts
            && nb.SentSinceSettled > 0
            && nb.SentSinceSettled % (nb.SentSinceSettled <= DriveEarlyWindow ? DriveEarlyPace : DriveLatePace) == 0
            && !(now < nb.SentBarUntil[group] && nb.SentBarOffset[group] == target);
        return trial ? new DriveDecision(target, true) : new DriveDecision(advice, false);
    }

    /// <summary>
    /// A data burst to <paramref name="dest"/> was built: count the format's run, the bursts since the link settled and
    /// the trials sent. Called once per burst built, not again when a withdrawn burst is handed over.
    /// </summary>
    internal void NoteSent(int dest, int format, int offsetDb, bool trial, double now)
    {
        LinkNeighbour nb = Neighbour(dest, now);
        if (nb.SentDriveFormat >= 0 && DriveGroup(nb.SentDriveFormat) == DriveGroup(format))
        {
            nb.SentFormatHeld++;
        }
        else
        {
            nb.SentFormatHeld = 1;
            nb.SentSinceSettled = 0;
        }

        nb.SentDriveFormat = format;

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
                    ClearSentBar(nb, DriveGroup(nb.SentDriveFormat));
                }
            }
            else if (given <= old && nb.SentTrials >= SenderTrialsToBar && nb.SentDriveFormat >= 0)
            {
                BarSent(nb, DriveGroup(nb.SentDriveFormat), old + 1, now);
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
            if (HasLearnedEdge(nb))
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
        int group = DriveGroup(format);
        int max = MaxDriveOffset(nb, format);
        bool trial = usedOffsetDb == advice + 1
            && usedOffsetDb <= max
            && !(now < nb.DriveBarUntil[group] && nb.DriveBarOffset[group] == usedOffsetDb);
        if (trial)
        {
            nb.DriveTrialsSeen++;
        }

        DriveUpdate update = default;
        if (nb.DriveTrialPending)
        {
            if (group == DriveGroup(nb.DriveTrialFormat) && !trial)
            {
                double baseline = (nb.DriveTrialBeforeDb + openingMeanDb) / 2;
                double gain = nb.DriveTrialMeanDb - baseline;
                nb.DriveLastTrialMeanDb = nb.DriveTrialMeanDb;
                nb.DriveLastBeforeDb = nb.DriveTrialBeforeDb;
                nb.DriveLastAfterDb = openingMeanDb;
                update = FinishTrial(nb, group, gain, now);
            }
            else
            {
                // Another trial, or a different format: the first trial has no clean pair to compare with.
                nb.DriveTrialPending = false;
                nb.DriveTrialsDiscarded++;
            }
        }

        if (trial && nb.DriveFormat >= 0 && DriveGroup(nb.DriveFormat) == group && nb.DriveOffset == advice)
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
        Array.Clear(nb.DriveGains);
        Array.Clear(nb.DriveMisses);
        nb.DriveFalls++;
        nb.DriveTrialPending = false;
        ClearReceiverBar(nb, DriveGroup(format));
        return new DriveUpdate(false, true, false, advice, advice - 1, 0);
    }

    private DriveUpdate FinishTrial(LinkNeighbour nb, int group, double gain, double now)
    {
        nb.DriveTrialPending = false;
        nb.DriveLastGainDb = gain;
        nb.DriveTrialsFinished++;
        if (gain >= DriveGainDb)
        {
            nb.DriveGains[group]++;
            nb.DriveMisses[group] = 0;
            if (nb.DriveGains[group] < 2)
            {
                return new DriveUpdate(false, false, false, nb.DriveAdvice, nb.DriveAdvice, gain, nb.DriveTrialOffset, true);
            }

            int from = nb.DriveAdvice ?? 0;
            int to = !HasLearnedEdge(nb) ? Math.Min(nb.DriveTrialOffset, MaxDriveOffset(nb, nb.DriveTrialFormat)) : 0;
            nb.DriveAdvice = to;
            nb.DriveAdviceBursts = nb.DriveBursts;
            nb.DriveGains[group] = 0;
            nb.DriveMisses[group] = 0;
            nb.DriveRises++;
            ClearReceiverBar(nb, group);
            return new DriveUpdate(to > from, false, false, from, to, gain, nb.DriveTrialOffset, true);
        }

        nb.DriveMisses[group]++;
        if (nb.DriveMisses[group] < 2)
        {
            return new DriveUpdate(false, false, false, nb.DriveAdvice, nb.DriveAdvice, gain, nb.DriveTrialOffset, true);
        }

        nb.DriveMisses[group] = 0;
        nb.DriveAdvice ??= 0;
        int count = nb.DriveBarCount[group];
        nb.DriveBarOffset[group] = nb.DriveTrialOffset;
        nb.DriveBarUntil[group] = now + BarSeconds(count);
        nb.DriveBarCount[group] = count + 1;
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

    private static void BarSent(LinkNeighbour nb, int group, int offset, double now)
    {
        int count = nb.SentBarCount[group];
        nb.SentBarOffset[group] = offset;
        nb.SentBarUntil[group] = now + BarSeconds(count);
        nb.SentBarCount[group] = count + 1;
    }

    private static void ClearSentBar(LinkNeighbour nb, int group)
    {
        if ((uint)group < DriveGroups)
        {
            nb.SentBarUntil[group] = double.NegativeInfinity;
            nb.SentBarOffset[group] = -1;
            nb.SentBarCount[group] = 0;
        }
    }

    private static void ClearReceiverBar(LinkNeighbour nb, int group)
    {
        nb.DriveBarUntil[group] = double.NegativeInfinity;
        nb.DriveBarOffset[group] = -1;
        nb.DriveBarCount[group] = 0;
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
    /// <remarks><paramref name="openedAs"/>: the format of a failed burst whose opening was measured, for what such an opening reads high by; null for the flat <see cref="CoarseDb"/>.</remarks>
    private void Measure(LinkNeighbour nb, ReadOnlySpan<double> quality, double footingDb, bool onlyIfWorse, double now, int? openedAs)
    {
        if (quality.Length != Carriers)
        {
            throw new ArgumentException("quality must hold one value for each of the 333 carriers, or none.", nameof(quality));
        }

        if (nb.MeasuredAt is double last && now - last > FreshSeconds)
        {
            nb.Measures = 0;
        }

        double high = CoarseDb;
        double ceiling = double.PositiveInfinity;
        if (openedAs is int format)
        {
            FormatSpec opened = StandardFormats.Describe(format);
            high = OpeningReading.HighDb(opened.Opening, opened.DriveDb);
            ceiling = OpeningReading.CeilingDb(opened.Opening, opened.DriveDb);
        }

        Span<double> est = nb.Estimate;
        int seen = 0;
        for (int i = 0; i < Carriers; i++)
        {
            if (double.IsNaN(quality[i]))
            {
                continue;
            }

            double raw = 10 * Math.Log10(Math.Max(quality[i], 1e-6));
            double value = raw - footingDb;
            if (onlyIfWorse)
            {
                value -= high;
                if (raw >= ceiling - OpeningReading.CeilingWithinDb && est[i] > value)
                {
                    // as much as such an opening can read: the path may be as good as it was
                    value = est[i];
                }
            }

            measured[i] = value;
            if (double.IsFinite(est[i]))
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
                // takes this burst's figure (what it reads high by already off). That is how a receiver learns the top of a band from the wide burst that failed there.
                for (int i = 0; i < Carriers; i++)
                {
                    if (!double.IsNaN(quality[i]) && double.IsNaN(est[i]))
                    {
                        est[i] = measured[i];
                    }
                }

                LearnEdges(nb, quality, footingDb, now);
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
                // a failed opening's guess does not find what a probe looked for and did not
                if (!double.IsNaN(quality[i]) && !(onlyIfWorse && double.IsNegativeInfinity(est[i])))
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

                if (!double.IsFinite(est[i]))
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
        LearnEdges(nb, quality, footingDb, now);
    }

    /// <summary>What a probe came with, which decides what it may change.</summary>
    private enum ProbeWith
    {
        /// <summary>A burst whose payload decoded.</summary>
        Decoded,

        /// <summary>A burst whose payload failed for want of signal.</summary>
        Failed,

        /// <summary>A report, which has no payload.</summary>
        Report,
    }

    /// <summary>What a carrier past the highest one measured is taken for: FM noise takes it down 20 dB a decade from the level at that one, and 3 dB are kept back.</summary>
    private double PastHighest(double levelDb, int carrier, int highest) => levelDb - (20 * Math.Log10(CarrierHz[carrier] / CarrierHz[highest])) - CoarseDb;

    private static double MeanFinite(ReadOnlySpan<double> db)
    {
        double sum = 0;
        int n = 0;
        foreach (double v in db)
        {
            if (double.IsFinite(v))
            {
                sum += v;
                n++;
            }
        }

        return sum / n;
    }

    /// <summary>
    /// Folds a probe into the estimate and the edges. False when it is not believed: it reads more than 3 dB under the payload that decoded just before it, which it does not where only noise limits
    /// both, and where a filter's ringing does it reads over it.
    /// <para>The decoded payload's own figure stands on the tones it used: it is what the path did to real symbols at the level they were sent, and behind a filter that rings, a probe at one level
    /// promises too much for a format sent at a higher one. A probe on a failed burst never raises anything, and where nothing was known counts for <see cref="CoarseDb"/> less.</para>
    /// <para>It never makes the path look better than decoded payloads have shown it (M0LTE.OfdmFm#193). It lowers what is known of a tone and does not raise it, and a tone no payload has reached gets no
    /// more than the estimate would give it with no probe. So the rate climbs as payloads earn it. When a probe could raise the estimate, every query and first contact after a loss put the rate straight
    /// back up, and under impulse noise bursts went on being lost there. A report's probe is not a measurement in the count that lets a new neighbour's recommendation rise at once.</para>
    /// </summary>
    private bool MeasureProbe(LinkNeighbour nb, ProbeReading probe, ReadOnlySpan<double> payload, double footingDb, ProbeWith with, double now)
    {
        Span<double> est = nb.Estimate;
        if (with == ProbeWith.Decoded)
        {
            double sum = 0;
            int seen = 0;
            for (int i = 0; i < Carriers; i++)
            {
                if (!double.IsNaN(payload[i]))
                {
                    // a tone not detected could be as good as the bound
                    sum += (10 * Math.Log10(Math.Max(payload[i], 1e-6))) - footingDb - (10 * Math.Log10(Math.Max(probe.Quality[i] > 0 ? probe.Quality[i] : probe.Bound[i], 1e-6)));
                    seen++;
                }
            }

            if (seen > 0 && sum / seen > ProbeWorseDb)
            {
                return false;
            }
        }

        double w = nb.Measures <= Settling ? 1.0 : Weight;
        int recent = TopInUse(nb, now);
        int inUse = recent < 0 ? -1 : TopLastCarrier[recent];
        int highest = Carriers;
        double beside = 0;
        for (int i = Carriers - 1; i >= 0 && highest == Carriers; i--)
        {
            if (double.IsFinite(est[i]))
            {
                highest = i;
                beside = MeanFinite(est[Math.Max(0, i - 7)..(i + 1)]);
            }
        }

        for (int i = 0; i < Carriers; i++)
        {
            if (with == ProbeWith.Decoded && !double.IsNaN(payload[i]))
            {
                continue;
            }

            double had = est[i];
            if (!(probe.Quality[i] > 0))
            {
                // Not detected: nothing there, unless what is known of the tone is no more than would go undetected anyway.
                // And unless a payload has just been read on it: a probe misread once must not take away a tone that is in use, since nothing narrower would bring it back.
                est[i] = (i <= inUse && double.IsFinite(had)) || had <= 10 * Math.Log10(Math.Max(probe.Bound[i], 1e-30)) ? had : double.NegativeInfinity;
                continue;
            }

            double value = 10 * Math.Log10(probe.Quality[i]);
            if (double.IsFinite(had))
            {
                est[i] = Math.Min(had, with == ProbeWith.Failed ? value : ((1 - w) * had) + (w * value));
                continue;
            }

            if (with == ProbeWith.Failed && double.IsNaN(had))
            {
                value -= CoarseDb;
            }

            // past the highest tone a payload has shown, no better than the estimate would have it with no probe
            est[i] = i > highest ? Math.Min(value, PastHighest(beside, i, highest)) : value;
        }

        LearnEdgesFromProbe(nb, probe.Quality, probe.Bound, now);
        return true;
    }

    /// <summary>
    /// The estimate on all 333 carriers as power ratios, into the working profile; false when nothing has been measured. Carriers
    /// never measured above the narrow formats heard so far are taken from the highest one that was, falling 20 dB a
    /// decade as FM noise does, less 3 dB of caution; those never measured below the lowest one that was count as nothing, and so do those past a learned edge and those a probe did not find.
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

        int lowest = 0;
        while (double.IsNaN(est[lowest]))
        {
            lowest++;
        }

        int firstPassed = Math.Max(LowFirstCarrier[nb.LowEdge], lowest);
        int lastPassed = TopLastCarrier[nb.TopEdge];
        for (int i = 0; i < Carriers; i++)
        {
            if (i < firstPassed || i > lastPassed)
            {
                profile[i] = 0.0;
                continue;
            }

            double v = est[i];
            if (i > top)
            {
                v = PastHighest(edge, i, top);
            }
            else if (double.IsNaN(v))
            {
                v = edge;
            }

            profile[i] = Math.Pow(10.0, v / 10);
        }

        return true;
    }

    /// <summary>
    /// Works out what to recommend and whether it takes the place of what is recommended now. It does at once when that is no longer allowed (a cap, a hold, an edge, the sender's limits, an opening
    /// left out) or no longer has its margin, and while a neighbour is settling. Otherwise only a format at least <see cref="StepUpRatio"/> faster does, and only when two bursts running have supported one.
    /// </summary>
    private int? Recommend(LinkNeighbour nb, double now)
    {
        if (!BuildProfile(nb))
        {
            return nb.Recommended;
        }

        StandardFormats.Choosing from = AllowedFrom(nb, now);
        int want = StandardFormats.Recommend(profile, nb.EffectiveMargin, 0.0, nb.Ceiling, from);
        double wantRate = StandardFormats.Rate(want);
        if (nb.Recommended is not int current || nb.Measures <= Settling || wantRate <= StandardFormats.Rate(current) || !StandardFormats.Allowed(current, nb.Ceiling, from)
            || (nb.Classified && !StandardFormats.Holds(current, profile, nb.EffectiveMargin, 0.0, from)))
        {
            nb.Recommended = want;
            nb.Pending = null;
        }
        else if (nb.Classified && wantRate < StepUpRatio * StandardFormats.Rate(current))
        {
            nb.Pending = null;
        }
        else if (nb.Pending is int pending)
        {
            // Two bursts running have supported something faster: take the slower of the two, unless with other edges it is one the second does not support.
            nb.Recommended = wantRate <= StandardFormats.Rate(pending)
                || (nb.Classified && !(StandardFormats.Allowed(pending, nb.Ceiling, from) && StandardFormats.Holds(pending, profile, nb.EffectiveMargin, 0.0, from))) ? want : pending;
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
}
