using System.Globalization;
using System.Runtime.Intrinsics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

// The simulated channel of step 5 (docs/station-design.md K): two or more stations in one process on one sample clock, in lockstep, every station inline, so that a run is exactly reproducible.
// Steps 6 and 8 reuse it, and packet-net/pdn-soundmodem#885 and #886 (unlike radios) are asked of it.
//
// How it stays exact whatever the block size. The sim cuts every step at the next thing that can happen to any station: the end of the block, a station's next timer, the end of the detector's frame, and the
// sim's own scheduled actions (a start, an end, a carrier indication, the end of a deaf spell). So a timer's action (a grant, a withdrawal) is raised at the last sample of a Push, the clock still reads that sample
// when the sim answers it, and TransmitStarted and TransmitEnded are called at exactly the clock the audio layer would report. Nothing the station does depends on the block size, only the noise and mixing, which are streams.

/// <summary>One station in the simulation, with the settings of its radio. Everything but the station is off by default.</summary>
internal sealed class SimNode
{
    internal SimNode(Station station, string name, int index)
    {
        Station = station;
        Name = name;
        Index = index;
    }

    /// <summary>The station.</summary>
    public Station Station { get; }

    /// <summary>The name in logs.</summary>
    public string Name { get; }

    /// <summary>Order in the channel; stations are stepped in this order.</summary>
    public int Index { get; }

    /// <summary>A low-pass on what this station's receiver passes to the modem, 4th order Butterworth at this frequency (a narrow radio passes about 3 kHz). Null: none.</summary>
    public double? ReceiveLowPassHz { get; set; }

    /// <summary>A high-pass on what this station's receiver passes to the modem, 4th order Butterworth at this frequency (a radio that cuts the bottom end). Null: none.</summary>
    public double? ReceiveHighPassHz { get; set; }

    /// <summary>A measured passband for this station's receiver, applied after its Butterworth filters (see <see cref="AudioCurve"/>). Null: none.</summary>
    public AudioCurve? ReceiveCurve { get; set; }

    /// <summary>Changes the receiver's measured curve mid-run, as a radio swapped in: the next block builds the new filter.</summary>
    public void SetReceiveCurve(AudioCurve? curve)
    {
        ReceiveCurve = curve;
        ReceiveCurveFilter = null;
    }

    /// <summary>Changes the receiver's low-pass corner mid-run, as a radio swapped in: the next block builds the new filter.</summary>
    public void SetReceiveLowPass(double? hz)
    {
        ReceiveLowPassHz = hz;
        ReceiveFilter = null;
    }

    /// <summary>A low-pass on what this station's transmitter radiates, 4th order Butterworth at this frequency. Null: none.</summary>
    public double? TransmitLowPassHz { get; set; }

    /// <summary>A high-pass on what this station's transmitter radiates: the radio's own bottom-end cut. Null: none.</summary>
    public double? TransmitHighPassHz { get; set; }

    /// <summary>A measured passband for this station's transmitter, applied after its Butterworth filters. Null: none.</summary>
    public AudioCurve? TransmitCurve { get; set; }

    /// <summary>Linear gain of the receiver's audio (after its noise and filter).</summary>
    public double ReceiveGain { get; set; } = 1.0;

    /// <summary>
    /// The noise of the sound card and its input stage: white Gaussian noise whose rms is this many decibels below full scale (1.0), added to what the receiver passes after its filters and gain, so no receive filter takes it away.
    /// Without it a receive filter lowers signal and noise together without limit, which no sound card allows. At a weak or medium signal the channel's own noise is far above it and it changes little; on a strong path (the unlike-radio cases) it is what makes a gentle filter at the receiver cost anything (a steep edge costs its ringing either way). Null (the default): none.
    /// </summary>
    public double? SoundCardFloorDbBelowFullScale { get; set; }

    /// <summary>The receiver's audio level per kHz of deviation: the fact the calibration calls an anchor when the host knows it (1000 units per kHz, say). 1.0, the default, leaves every earlier test exactly as it was, its radio one unit per kHz.</summary>
    public double ReceiveUnitsPerKhz { get; set; } = 1.0;

    /// <summary>The transmitter's peak deviation at full scale, kHz: what the frequency modulator does with a full-scale sample. 1.0, the default, leaves every earlier test exactly as it was.</summary>
    public double TransmitPeakDeviationKhz { get; set; } = 1.0;

    /// <summary>A hard limiter in the transmitter's audio path, in full-scale units: samples above it are held there before the modulator, as an overdriven audio chain does. Null (the default): none.</summary>
    public double? TransmitLimiter { get; set; }

    /// <summary>The transmitter's key-up delay, samples: the first this many samples of what the audio layer plays are not radiated (a slow transmitter cuts off the start of the lead-in).</summary>
    public int KeyUpSamples { get; set; }

    /// <summary>The host's level in decibels, as <c>--level</c> gives it, applied to what the station renders before the sound card sees it. Zero (the default): the station's samples unchanged.</summary>
    public double HostLevelDb { get; set; }

    /// <summary>
    /// The sound card's full scale, as a hard limit on what it plays: the station's samples are scaled by <see cref="HostLevelDb"/> and anything over this is held here, as the card does. Null (the default): no limit, so a station's own rendering is all that shapes the burst. Set it to 1.0 to model a card fed the host's level, so a host level above 0 dB clips the peaks as it would on air.
    /// </summary>
    public double? SoundCardClip { get; set; }

    /// <summary>Samples the sound card's limit touched in the last transmission: those whose size was over it before it acted. Zero when <see cref="SoundCardClip"/> is null.</summary>
    public int SoundCardLimitedSamples { get; internal set; }

    /// <summary>The host's Morse: after an identification burst the transmitter stays keyed for this many samples (the other stations' modems hear silence: they cannot hear Morse) and the transmission ends then. Zero: it ends with the burst.</summary>
    public int IdentificationTailSamples { get; set; }

    /// <summary>After the station's own transmission ends the receiver hears nothing for this many samples.</summary>
    public int DeafSamples { get; set; }

    /// <summary>A receiver slow to open: it passes nothing for this many samples after a carrier reaches it (its squelch, or its quieting). A longer lead-in at the sender cures it.</summary>
    public int ReceiveOpenSamples { get; set; }

    /// <summary>
    /// A receiver whose audio comes up slowly whenever audio starts, however long the carrier has been there: the gain, dB, on each successive symbol's length of what it hears from the first
    /// sample that is not silence. Null (the default): none. A longer lead-in at the sender does not cure it.
    /// </summary>
    public double[]? ReceiveAttackDb { get; set; }

    /// <summary>Impulsive noise on this station's receiver input (see <see cref="ImpulseModel"/>). Null (the default): none. Set before <see cref="SimChannel.Run"/>.</summary>
    public ImpulseModel? Impulses { get; set; }

    /// <summary>Carriers from outside the scenario, heard but not readable (see <see cref="ForeignTrafficModel"/>). Null (the default): none. Set before <see cref="SimChannel.Run"/>.</summary>
    public ForeignTrafficModel? Foreign { get; set; }

    /// <summary>An unsquelched FM receiver (see <see cref="OpenReceiverModel"/>): hiss with no carrier, quieting while one is present. Null (the default): the receiver's noise is the paths' own (<see cref="SimLink.NoiseRms"/>). Set before <see cref="SimChannel.Run"/>.</summary>
    public OpenReceiverModel? OpenReceiver { get; set; }

    /// <summary>The carrier indication: null means the host supplies none and <see cref="Station.SetExternalBusy"/> is never called. Otherwise it follows any carrier heard at the receiver, this many samples late.</summary>
    public int? CarrierDelaySamples { get; set; }

    /// <summary>The audio layer's own delay between a request and playing it, samples: the request starts at its earliest sample plus this. During it the station may withdraw the request.</summary>
    public int StartLatencySamples { get; set; }

    /// <summary>
    /// When set, the 99 percent FM occupied bandwidth of every burst this station radiates is measured at this full-scale peak deviation, kHz, and the
    /// largest figure is kept in <see cref="PeakOccupiedBandwidthKhz"/>. The measurement is of the station's own samples after the host's level and the
    /// sound card, before the radio's own audio filters: what the modem is responsible for, on the design's transmitter linear to full scale. A radio
    /// whose audio path adds a response of its own is outside it. Null (the default): nothing is measured.
    /// </summary>
    public double? CapMeterPeakDeviationKhz { get; set; }

    /// <summary>The largest occupied bandwidth <see cref="CapMeterPeakDeviationKhz"/> measured over the bursts radiated, kHz; 0 before one.</summary>
    public double PeakOccupiedBandwidthKhz { get; internal set; }

    /// <summary>
    /// The largest occupied bandwidth <see cref="CapMeterPeakDeviationKhz"/> measured over any window of the bursts radiated, kHz: the whole burst and
    /// its opening, which is the widest part. 0 before one. The cap must hold over every window, not only over the average (packet-net/pdn-soundmodem#887).
    /// </summary>
    public double PeakOccupiedWindowKhz { get; internal set; }

    /// <summary>Keep a copy of every burst's samples as the radio deviated them, for a test that measures them itself. Off by default.</summary>
    public bool KeepTransmittedAudio { get; set; }

    /// <summary>The samples of every burst, in order, when <see cref="KeepTransmittedAudio"/> is set.</summary>
    public List<float[]> TransmittedAudio { get; } = [];

    /// <summary>The audio layer cannot key: for each request handed over, given its number (1 for the first the station ever asked for), true refuses it (nothing is radiated). Null: none refused.</summary>
    public Func<int, bool>? RefuseRequest { get; set; }

    /// <summary>True (the default): a refusal is reported with <see cref="Station.TransmitRefused"/>. False: the layer refuses in silence, as a layer without the call would.</summary>
    public bool ReportRefusals { get; set; } = true;

    /// <summary>Every request the audio layer refused: its id and the clock.</summary>
    public List<(long Id, long Clock)> Refused { get; } = [];

    // ---- what the tests read ----

    /// <summary>Every datagram received: the clock, the sender's number (read from the station by the test seam: no host sees it), whether it was for everyone (with or without a For), how it was addressed, the For key, the bytes and the quality.</summary>
    public List<SimReceived> Received { get; } = [];

    /// <summary>Every data burst that ended on air: the sample it ended at, the station number it went to (0 for everyone), whether it asked for a report and the address its datagrams were for. Read from the station by a test seam.</summary>
    public List<(long End, int Dest, bool Asked, LinkAddress Address)> BurstsSent { get; } = [];

    /// <summary>Every silence counted: the clock, the station number and the count after it.</summary>
    public List<(long Clock, int Dest, int Count)> SilenceCounts { get; } = [];

    /// <summary>Every <see cref="Station.Transmitted"/> event, in order, with the clock.</summary>
    public List<(long Clock, TransmittedEvent Event)> Transmitted { get; } = [];

    /// <summary>Every <see cref="Station.Dropped"/> event.</summary>
    public List<DroppedEvent> Dropped { get; } = [];

    /// <summary>Every <see cref="Station.Congestion"/> event.</summary>
    public List<CongestionEvent> Congestion { get; } = [];

    /// <summary>Every <see cref="Station.ModemSent"/> event.</summary>
    public List<ModemSentEvent> ModemSent { get; } = [];

    /// <summary>The number of the station each <see cref="ModemSent"/> burst was for (0 for everyone), in step with it: read from the station by the test seam, as no host sees it.</summary>
    public List<int> ModemSentTo { get; } = [];

    /// <summary>Every <see cref="Station.PathReport"/> event.</summary>
    public List<PathReportEvent> PathReports { get; } = [];

    /// <summary>Every <see cref="Station.BurstNotDecoded"/> event: the clock, the station and the tags.</summary>
    public List<(long Clock, LinkAddress Address, long[] Tags)> NotDecoded { get; } = [];

    /// <summary>Every <see cref="Station.LinkState"/> event.</summary>
    public List<LinkStateEvent> LinkStates { get; } = [];

    /// <summary>Each time the station's identification fell due, with the clock it was raised at.</summary>
    public List<(long Clock, IdentificationDueEvent Event)> IdentificationsDue { get; } = [];

    /// <summary>Each identification heard from another station, with the clock it was raised at.</summary>
    public List<(long Clock, IdentifiedEvent Event, int Sender)> Identified { get; } = [];

    /// <summary>Each change of the channel busy union, with the clock it was raised at.</summary>
    public List<(long At, bool Busy)> BusyChanges { get; } = [];

    /// <summary>The bursts this station put on air: the samples-start clock, the length, and the request id.</summary>
    public List<SimTransmission> Transmissions { get; } = [];

    /// <summary>Every request the station made: its id, the clock it was raised at, its length and a checksum of its samples (a withdrawn burst handed over again must be the same audio).</summary>
    public List<SimRequest> Requests { get; } = [];

    /// <summary>The ids of requests the sim honoured a withdrawal of before they started.</summary>
    public List<long> WithdrawnBeforeStart { get; } = [];

    /// <summary>Withdrawals that arrived too late: the request had started (the tolerated race).</summary>
    public List<long> WithdrawnTooLate { get; } = [];

    // ---- the sim's own state ----

    internal readonly Queue<NodeEvent> Events = new();
    internal readonly Dictionary<long, Plan> Plans = [];
    internal readonly List<Incoming> Heard = [];
    internal long DeafUntil;
    internal bool Transmitting;
    internal int Carriers;
    internal int OpenCarriers;
    internal Filter? ReceiveFilter;
    internal HighPass? ReceiveHighPass;
    internal CurveFilter? ReceiveCurveFilter;
    internal Random? CaptureRandom;
    internal ImpulseSource? ImpulseStream;
    internal ForeignSource? ForeignStream;
    internal OpenReceiverNoise? OpenNoise;
    internal SoundCardFloor? Floor;

    /// <summary>The impulses this receiver has been given so far, in order, when <see cref="Impulses"/> is set (ground truth for a test).</summary>
    public IReadOnlyList<ImpulsePulse> ImpulsePulses => (IReadOnlyList<ImpulsePulse>?)ImpulseStream?.Pulses ?? [];

    /// <summary>Whether an impulse overlapped the samples from <paramref name="from"/> up to <paramref name="to"/> at this receiver.</summary>
    public bool ImpulseOverlaps(long from, long to) => ImpulseStream?.Overlaps(from, to) ?? false;

    /// <summary>Whether an outside carrier overlapped the samples from <paramref name="from"/> up to <paramref name="to"/> at this receiver.</summary>
    public bool ForeignOverlaps(long from, long to) => ForeignStream?.Overlaps(from, to) ?? false;

    /// <summary>Every burst that reached this receiver, with what the path did to it, when <see cref="SimChannel.RecordDeliveries"/> is set.</summary>
    public List<SimDelivery> Deliveries { get; } = [];

    /// <summary>Set to keep everything this station's receiver is given in <see cref="Input"/> (for a test that wants to look at the audio itself).</summary>
    public bool RecordInput { get; set; }

    /// <summary>The audio the receiver was given, from the clock at which <see cref="RecordInput"/> was set.</summary>
    public List<float> Input { get; } = [];
}

/// <summary>A datagram a station received.</summary>
internal sealed record SimReceived(long Clock, int Sender, bool Everyone, Addressing Addressing, LinkAddress? For, byte[] Data, double? QualityDb, LinkAddress? From = null, byte Protocol = 0);

/// <summary>A transmit request as the audio layer saw it.</summary>
internal sealed record SimRequest(long Id, long Clock, int Length, long Checksum);

/// <summary>A burst on air.</summary>
internal sealed record SimTransmission(long Id, long Start, int Length);

/// <summary>A request or withdrawal the station raised, stamped with the clock it was raised at.</summary>
internal readonly record struct NodeEvent(bool IsWithdrawal, long Id, long Stamp, ReadOnlyMemory<float> Samples, long Earliest);

internal sealed class Plan
{
    public long Id;
    public ReadOnlyMemory<float> Samples;
    public long StartAt;
    public bool Cancelled;
    public bool Started;
}

internal sealed class Incoming
{
    public long Start;
    public float[] Data = [];

    /// <summary>The signal's level at each sample as the receiver sees it (the trailing root mean square over <see cref="CaptureModel.LevelWindowSamples"/>), made only when the channel has a capture model.</summary>
    public float[]? Level;
}

/// <summary>
/// What an FM receiver does when two or more signals overlap (step 8). NOTHING HERE HAS BEEN MEASURED ON A RADIO: every number is an assumption, there so that the station's logic can be run against something that behaves like FM
/// and not like an adder (packet-net/pdn-soundmodem#835 is where it will be measured). The model is per receiver and per instant, from the received levels (each signal's root mean square over the last <see cref="LevelWindowSamples"/>,
/// after the path's gain). Silence is not a signal: a burst's lead-in does not capture anything.
/// <list type="bullet">
/// <item>The strongest signal is compared with the power sum of the others. When it is stronger by at least <see cref="MarginDb"/>, the receiver's audio is that signal's audio, and the others are reduced to noise
/// whose level, relative to their own level at the receiver, is <c>-(SuppressionBaseDb + SuppressionSlope * (difference - MarginDb))</c> dB: at the margin the others are 10 dB down (the defaults), and each further dB of difference takes
/// another dB off them. The noise is white and Gaussian, from a stream seeded per receiver.</item>
/// <item>When the difference is less than the margin, the audio is unusable: Gaussian noise at the level of all the signals together.</item>
/// </list>
/// The receiver's own noise (<see cref="SimLink.NoiseRms"/>) is added after, as before. With no model the channel is the adder of steps 5 to 7.
/// </summary>
/// <param name="MarginDb">The capture margin: how much stronger the strongest must be for the receiver to be captured by it. Assumed 3 dB.</param>
/// <param name="SuppressionBaseDb">How far the weaker signals are reduced at exactly the margin. Assumed 10 dB.</param>
/// <param name="SuppressionSlope">Further dB of reduction for each dB of difference above the margin. Assumed 1.</param>
internal sealed record CaptureModel(double MarginDb = 3.0, double SuppressionBaseDb = 10.0, double SuppressionSlope = 1.0)
{
    /// <summary>The window of the level estimate, samples (20 ms: under half an OFDM symbol, long enough that a signal's own amplitude swings do not flip the decision).</summary>
    public const int LevelWindowSamples = 960;

    /// <summary>A signal below this level (linear, after the path) is silence and takes no part.</summary>
    public const double ActiveFloor = 1e-5;

    /// <summary>The linear factor the weaker signals are multiplied by, for a strongest-to-others difference of <paramref name="differenceDb"/> at or above the margin.</summary>
    public double Residual(double differenceDb) => Math.Pow(10, -(SuppressionBaseDb + (SuppressionSlope * (differenceDb - MarginDb))) / 20);

    /// <summary>The levels of a signal: the trailing root mean square of <paramref name="data"/> over the window.</summary>
    public static float[] Levels(float[] data)
    {
        var level = new float[data.Length];
        double sum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            sum += (double)data[i] * data[i];
            if (i >= LevelWindowSamples)
            {
                sum -= (double)data[i - LevelWindowSamples] * data[i - LevelWindowSamples];
            }

            int n = Math.Min(i + 1, LevelWindowSamples);
            level[i] = (float)Math.Sqrt(Math.Max(0, sum) / n);
        }

        return level;
    }
}

/// <summary>What one direction of a pair does to the audio. A new link carries nothing: set <see cref="Gain"/>.</summary>
internal sealed class SimLink
{
    /// <summary>Linear gain of the path from the transmitter to the receiver's input.</summary>
    public double Gain { get; set; }

    /// <summary>Standard deviation of the receiver's noise on this path, with an FM receiver's shape; zero for none. Added whether or not anything is transmitted; the noise of every path into a receiver adds.</summary>
    public double NoiseRms { get; set; }

    /// <summary>Whole samples of propagation and audio delay.</summary>
    public int DelaySamples { get; set; }

    /// <summary>The transmitter's sample clock relative to the receiver's, in parts per million (positive: the transmitter's clock runs fast and the burst arrives shorter, as in <see cref="StreamBuilder"/>): the audio is resampled for it.</summary>
    public double Ppm { get; set; }

    /// <summary>Whether this transmitter's carrier counts for the receiver's carrier indication.</summary>
    public bool CarrierHeard { get; set; } = true;

    /// <summary>
    /// A moving echo on this one direction of the path: a second copy of the signal at this relative amplitude whose delay sweeps between 0.3 and 1.5 ms and back every four seconds
    /// (a reflection off something that moves). Zero (the default): none. It fades some tones and not others, and which ones changes as the delay moves.
    /// </summary>
    public double EchoStrength { get; set; }

    /// <summary>A reflection that fades the signal on this one direction of the path for an episode (see <see cref="FlutterModel"/>). Null (the default): none.</summary>
    public FlutterModel? Flutter { get; set; }

    internal FmNoise? Noise;
}

/// <summary>A 4th-order Butterworth low-pass, as two biquads in cascade, one sample at a time.</summary>
internal sealed class Filter
{
    private readonly (double B0, double B1, double B2, double A1, double A2)[] _sections;
    private readonly double[] _state;

    public Filter(double hz)
    {
        _sections = [Section(hz, 0.5411961), Section(hz, 1.3065630)];
        _state = new double[4];
    }

    private static (double, double, double, double, double) Section(double hz, double q)
    {
        double w = 2 * Math.PI * hz / 48000;
        double alpha = Math.Sin(w) / (2 * q);
        double cos = Math.Cos(w);
        double a0 = 1 + alpha;
        return ((1 - cos) / 2 / a0, (1 - cos) / a0, (1 - cos) / 2 / a0, -2 * cos / a0, (1 - alpha) / a0);
    }

    public void Process(Span<float> samples) => Biquads.Run(_sections, _state, samples);
}

/// <summary>A 4th-order Butterworth high-pass, as two biquads in cascade, one sample at a time.</summary>
internal sealed class HighPass
{
    private readonly (double B0, double B1, double B2, double A1, double A2)[] _sections;
    private readonly double[] _state;

    public HighPass(double hz)
    {
        _sections = [Section(hz, 0.5411961), Section(hz, 1.3065630)];
        _state = new double[4];
    }

    private static (double, double, double, double, double) Section(double hz, double q)
    {
        double w = 2 * Math.PI * hz / 48000;
        double alpha = Math.Sin(w) / (2 * q);
        double cos = Math.Cos(w);
        double a0 = 1 + alpha;
        double b = (1 + cos) / 2 / a0;
        return (b, -(1 + cos) / a0, b, -2 * cos / a0, (1 - alpha) / a0);
    }

    public void Process(Span<float> samples) => Biquads.Run(_sections, _state, samples);
}

/// <summary>The biquad cascade both Butterworth filters run.</summary>
internal static class Biquads
{
    public static void Run((double B0, double B1, double B2, double A1, double A2)[] sections, double[] state, Span<float> samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            double y = samples[i];
            for (int k = 0; k < sections.Length; k++)
            {
                (double b0, double b1, double b2, double a1, double a2) = sections[k];
                double o = (b0 * y) + state[k * 2];
                state[k * 2] = (b1 * y) - (a1 * o) + state[(k * 2) + 1];
                state[(k * 2) + 1] = (b2 * y) - (a2 * o);
                y = o;
            }

            samples[i] = (float)y;
        }
    }
}

/// <summary>
/// A measured audio response, for a radio whose passband is known from a bench sweep rather than guessed as a Butterworth corner: the gain in dB at
/// frequencies in Hz, joined line by line in log frequency and continued at the last slope both ways, held at -120 dB as a floor. It is applied as an FIR
/// of <see cref="CurveFilter.Taps"/> taps designed from the points, held to the curve's target at <see cref="CurveFilter.ReferenceHz"/>.
/// <para>A level sweep says nothing about phase. The default is minimum phase, the usual assumption for an analogue filter; <see cref="LinearPhase"/> gives the same
/// magnitude with linear phase, as a sensitivity. Points in Hz, in ascending order.</para>
/// </summary>
internal sealed class AudioCurve
{
    private readonly (double Hz, double Db)[] _points;
    private readonly bool _linearPhase;
    private readonly Lazy<double[]> _taps;

    public AudioCurve(params (double Hz, double Db)[] points)
        : this(points, linearPhase: false)
    {
    }

    private AudioCurve((double Hz, double Db)[] points, bool linearPhase)
    {
        if (points.Length < 2)
        {
            throw new ArgumentException("a curve needs at least two points.", nameof(points));
        }

        for (int i = 1; i < points.Length; i++)
        {
            if (points[i].Hz <= points[i - 1].Hz)
            {
                throw new ArgumentException("the points must be in ascending frequency.", nameof(points));
            }
        }

        _points = [.. points];
        _linearPhase = linearPhase;
        _taps = new Lazy<double[]>(() => CurveFilter.Design(_points, _linearPhase));
    }

    /// <summary>The points, as given.</summary>
    public IReadOnlyList<(double Hz, double Db)> Points => _points;

    /// <summary>The same curve as a linear-phase filter: the response is <see cref="CurveFilter.Taps"/> / 2 samples late and rings as far before an edge as after it.</summary>
    public AudioCurve LinearPhase() => new(_points, linearPhase: true);

    /// <summary>A filter that follows the curve, with its own state (one per receiver; a fresh one per transmission).</summary>
    public CurveFilter Build() => new(_taps.Value);
}

/// <summary>
/// The FIR that follows an <see cref="AudioCurve"/>: <see cref="Taps"/> taps (about 21 ms). It meets a measured radio's points to about 2 dB where the curve is not steeper than the design window can follow
/// (below 300 Hz on Reading's curve it is 10 dB short at 200 Hz; the unit tests pin both). A steep edge rings for longer than the 64-sample cyclic prefix, which is part of the impairment: a short filter would leave it out
/// (M0LTE.OfdmFm#151). State carries across blocks, so a receiver's filter gives the same output whatever the block size.
/// </summary>
internal sealed class CurveFilter
{
    /// <summary>The taps: odd, so that the linear-phase delay is whole samples.</summary>
    public const int Taps = 1025;

    /// <summary>The passband frequency the filter's gain is held to its curve's target at.</summary>
    public const double ReferenceHz = 1000.0;

    // the transform the minimum-phase design works on, and the taper at the end of its taps
    private const int DesignPoints = 32768;
    private const int Taper = 256;

    private readonly double[] _taps;                               // newest sample first
    private readonly double[] _history = new double[2 * Taps];     // each sample twice, so that the last Taps lie in a row
    private int _at;

    public CurveFilter(double[] taps) => _taps = taps;

    public static double[] Design(IReadOnlyList<(double Hz, double Db)> points, bool linearPhase)
    {
        double[] taps = Windowed(points);
        if (!linearPhase)
        {
            taps = MinimumPhase(taps);
        }

        // The gain is set in the passband, where the window leaves the shape alone. Setting it at zero frequency (until M0LTE.OfdmFm#151, 23 December 2026) is wrong for a curve with a deep low cut:
        // the window cannot go as low as the target there, and the whole passband was scaled down by the difference, about 30 dB for Reading's curve.
        double re = 0;
        double im = 0;
        for (int i = 0; i < taps.Length; i++)
        {
            double angle = 2 * Math.PI * ReferenceHz * i / 48000;
            re += taps[i] * Math.Cos(angle);
            im -= taps[i] * Math.Sin(angle);
        }

        double scale = Math.Pow(10, Math.Max(Target(points, ReferenceHz), -120.0) / 20) / Math.Sqrt((re * re) + (im * im));
        for (int i = 0; i < taps.Length; i++)
        {
            taps[i] *= scale;
        }

        return taps;
    }

    // the linear-phase design: the curve sampled at Taps frequencies, transformed, centred and windowed
    private static double[] Windowed(IReadOnlyList<(double Hz, double Db)> points)
    {
        const int n = Taps;
        const int half = n / 2;
        var spectrum = new double[n];
        for (int k = 0; k <= half; k++)
        {
            double hz = Math.Max(1.0, k * 48000.0 / n);
            spectrum[k] = Math.Pow(10, Math.Max(Target(points, hz), -120.0) / 20);
        }

        for (int k = 1; k <= half; k++)
        {
            spectrum[n - k] = spectrum[k];
        }

        var taps = new double[n];
        for (int t = 0; t < n; t++)
        {
            double sum = 0;
            for (int k = 0; k < n; k++)
            {
                sum += spectrum[k] * Math.Cos(2 * Math.PI * k * t / n);
            }

            // zero phase around the first sample, then moved to a causal, centred impulse response and windowed
            int at = (t + half) % n;
            double angle = 2 * Math.PI * at / n;
            double window = 0.42 - (0.5 * Math.Cos(angle)) + (0.08 * Math.Cos(2 * angle));
            taps[at] = sum / n * window;
        }

        return taps;
    }

    // the filter with the same magnitude and all its energy as early as it can be: the real cepstrum of the log magnitude, folded onto positive time
    private static double[] MinimumPhase(double[] linear)
    {
        var re = new double[DesignPoints];
        var im = new double[DesignPoints];
        linear.CopyTo(re, 0);
        Fft(re, im, inverse: false);
        for (int k = 0; k < DesignPoints; k++)
        {
            re[k] = Math.Log(Math.Max(Math.Sqrt((re[k] * re[k]) + (im[k] * im[k])), 1e-6));
            im[k] = 0;
        }

        Fft(re, im, inverse: true);
        for (int i = 1; i < DesignPoints / 2; i++)
        {
            re[i] *= 2;
            re[DesignPoints - i] = 0;
        }

        Array.Clear(im);
        Fft(re, im, inverse: false);
        for (int k = 0; k < DesignPoints; k++)
        {
            double size = Math.Exp(re[k]);
            (re[k], im[k]) = (size * Math.Cos(im[k]), size * Math.Sin(im[k]));
        }

        Fft(re, im, inverse: true);
        double[] taps = re[..Taps];
        for (int i = 0; i < Taper; i++)
        {
            taps[Taps - Taper + i] *= 0.5 + (0.5 * Math.Cos(Math.PI * (i + 1) / Taper));
        }

        return taps;
    }

    // radix 2, in place; the inverse divides by the length
    private static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j |= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int size = 2; size <= n; size <<= 1)
        {
            for (int k = 0; k < size / 2; k++)
            {
                double angle = (inverse ? 2 : -2) * Math.PI * k / size;
                double cos = Math.Cos(angle);
                double sin = Math.Sin(angle);
                for (int i = k; i < n; i += size)
                {
                    int j = i + (size / 2);
                    double r = (re[j] * cos) - (im[j] * sin);
                    double m = (re[j] * sin) + (im[j] * cos);
                    (re[j], im[j]) = (re[i] - r, im[i] - m);
                    (re[i], im[i]) = (re[i] + r, im[i] + m);
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++)
            {
                re[i] /= n;
                im[i] /= n;
            }
        }
    }

    private static double Target(IReadOnlyList<(double Hz, double Db)> points, double hz)
    {
        hz = Math.Max(hz, 1.0);
        if (hz <= Math.Max(points[0].Hz, 1.0))
        {
            return points[0].Db;
        }

        if (hz >= points[^1].Hz)
        {
            (double Hz, double Db) a = points[^2];
            (double Hz, double Db) b = points[^1];
            double slope = (b.Db - a.Db) / (Math.Log10(b.Hz) - Math.Log10(Math.Max(a.Hz, 1.0)));
            return b.Db + (slope * (Math.Log10(hz) - Math.Log10(b.Hz)));
        }

        for (int i = 1; i < points.Count; i++)
        {
            if (hz <= points[i].Hz)
            {
                (double Hz, double Db) a = points[i - 1];
                (double Hz, double Db) b = points[i];
                double f = (Math.Log10(hz) - Math.Log10(Math.Max(a.Hz, 1.0))) / (Math.Log10(b.Hz) - Math.Log10(Math.Max(a.Hz, 1.0)));
                return a.Db + (f * (b.Db - a.Db));
            }
        }

        return points[^1].Db;
    }

    public void Process(Span<float> samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            // newest first: written backwards, so that the taps run forwards over it
            _at = _at == 0 ? Taps - 1 : _at - 1;
            _history[_at] = samples[i];
            _history[_at + Taps] = samples[i];

            // four lanes on every machine, so that the sum is the same wherever it runs
            Vector256<double> four = Vector256<double>.Zero;
            int k = 0;
            for (; k + 4 <= Taps; k += 4)
            {
                four += Vector256.Create<double>(_taps.AsSpan(k, 4)) * Vector256.Create<double>(_history.AsSpan(_at + k, 4));
            }

            double sum = (four[0] + four[1]) + (four[2] + four[3]);
            for (; k < Taps; k++)
            {
                sum += _taps[k] * _history[_at + k];
            }

            samples[i] = (float)sum;
        }
    }
}

/// <summary>White Gaussian noise shaped like an FM receiver's audio noise (flat to about 300 Hz, rising 20 dB a decade above), from a seeded generator, drawn a sample at a time so that any block size gives the same noise.</summary>
internal sealed class FmNoise
{
    private const double Alpha = 48000.0 / (2 * Math.PI * 300);

    private readonly Random _rng;
    private readonly double _scale;
    private double _previous;
    private bool _haveSpare;
    private double _spare;

    public FmNoise(int seed, double rms)
    {
        _rng = new Random(seed);
        _scale = rms / Math.Sqrt(((1 + Alpha) * (1 + Alpha)) + (Alpha * Alpha));
    }

    private double Gauss()
    {
        if (_haveSpare)
        {
            _haveSpare = false;
            return _spare;
        }

        double u1 = 1 - _rng.NextDouble();
        double u2 = _rng.NextDouble();
        double r = Math.Sqrt(-2 * Math.Log(u1));
        _spare = r * Math.Sin(2 * Math.PI * u2);
        _haveSpare = true;
        return r * Math.Cos(2 * Math.PI * u2);
    }

    /// <summary>Adds the next samples of noise to <paramref name="block"/>.</summary>
    public void AddTo(Span<float> block)
    {
        for (int i = 0; i < block.Length; i++)
        {
            double x = Gauss();
            double y = ((1 + Alpha) * x) - (Alpha * _previous);
            _previous = x;
            block[i] += (float)(y * _scale);
        }
    }
}

/// <summary>A sound card's noise floor (<see cref="SimNode.SoundCardFloorDbBelowFullScale"/>): white Gaussian noise from a seeded generator, drawn a sample at a time, so that any block size gives the same noise.</summary>
internal sealed class SoundCardFloor(int seed, double dbBelowFullScale)
{
    private readonly Random _rng = new(seed);
    private readonly double _rms = Math.Pow(10, -dbBelowFullScale / 20);

    public void AddTo(Span<float> block)
    {
        for (int i = 0; i < block.Length; i++)
        {
            double u1 = 1 - _rng.NextDouble();
            double u2 = _rng.NextDouble();
            block[i] += (float)(_rms * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }
    }
}

/// <summary>The noise of an unsquelched FM receiver (see <see cref="OpenReceiverModel"/>): white Gaussian noise band-limited by a low-pass, drawn a sample at a time in order from a seeded generator, at the level the caller gives for each block (the hiss with no carrier, the residual while one is present). The bench's open receivers give hiss roughly flat across the audio band and rolling off above it; band-limiting white noise reproduces its correlation and so its false-candidate rate. The level is constant within a block because the sim cuts every block at a carrier edge.</summary>
internal sealed class OpenReceiverNoise
{
    private readonly Random _rng;
    private readonly Filter _filter;
    private readonly double _gain;
    private readonly float[] _buf;
    private bool _haveSpare;
    private double _spare;

    public OpenReceiverNoise(int seed, double bandHz, int maxBlock)
    {
        _rng = new Random(seed);
        _filter = new Filter(bandHz);
        _buf = new float[maxBlock];

        // The level the filter leaves unit white noise at, so the output can be scaled to the rms asked for.
        var calib = new float[48000];
        var calibFilter = new Filter(bandHz);
        for (int i = 0; i < calib.Length; i++)
        {
            calib[i] = (float)Gauss();
        }

        calibFilter.Process(calib);
        double sum = 0;
        for (int i = 0; i < calib.Length; i++)
        {
            sum += (double)calib[i] * calib[i];
        }

        _gain = Math.Sqrt(sum / calib.Length);
    }

    private double Gauss()
    {
        if (_haveSpare)
        {
            _haveSpare = false;
            return _spare;
        }

        double u1 = 1 - _rng.NextDouble();
        double u2 = _rng.NextDouble();
        double r = Math.Sqrt(-2 * Math.Log(u1));
        _spare = r * Math.Sin(2 * Math.PI * u2);
        _haveSpare = true;
        return r * Math.Cos(2 * Math.PI * u2);
    }

    /// <summary>Adds the next samples of the receiver's noise at <paramref name="rms"/> to <paramref name="block"/>. Calls must be contiguous.</summary>
    public void AddTo(Span<float> block, double rms)
    {
        double scale = rms / _gain;
        Span<float> buf = _buf.AsSpan(0, block.Length);
        for (int i = 0; i < block.Length; i++)
        {
            buf[i] = (float)(Gauss() * scale);
        }

        _filter.Process(buf);
        for (int i = 0; i < block.Length; i++)
        {
            block[i] += buf[i];
        }
    }
}

/// <summary>The simulated channel. See the comments at the top of the file.</summary>
internal sealed class SimChannel
{
    private readonly record struct SimAction(long Time, long Order, Action Do);

    private readonly int _block;
    private readonly int _seed;
    private readonly List<SimNode> _nodes = [];
    private readonly Dictionary<(int From, int To), SimLink> _links = [];
    private readonly List<SimAction> _actions = [];
    private readonly float[] _mix;
    private long _order;

    /// <summary>Makes a channel whose steps are at most <paramref name="blockSamples"/> long. <paramref name="seed"/> seeds every noise source.</summary>
    public SimChannel(int blockSamples = 4800, int seed = 1)
    {
        _block = blockSamples;
        _seed = seed;
        _mix = new float[blockSamples];
    }

    /// <summary>The clock every station is at, samples.</summary>
    public long Clock { get; private set; }

    /// <summary>The root mean square of a burst's audio at path gain 1 (0.44 for most formats, 0.23 for the dense ones, which are sent 6 dB lower): the level impulses (<see cref="ImpulseModel.LevelDb"/>) are given against. Pinned by a test.</summary>
    public const double ReferenceRms = 0.44;

    /// <summary>Set to keep, for every burst that reaches a receiver, what the path did to it (<see cref="SimNode.Deliveries"/>). Off by default.</summary>
    public bool RecordDeliveries { get; set; }

    /// <summary>
    /// Steps the loss of one direction of a path by <paramref name="db"/> (negative: weaker) when the clock reaches <paramref name="at"/>. A burst takes the path's gain from the moment it goes on the air, so a step takes effect from the next
    /// burst, as the path-cut scenarios always have. For the other direction too, call it again.
    /// </summary>
    public void StepPath(SimNode from, SimNode to, long at, double db) => Schedule(at, () => Link(from, to).Gain *= Db(db));

    /// <summary>What a receiver does when signals overlap. Null (the default): they add, as in steps 5 to 7. Set before <see cref="Run"/>.</summary>
    public CaptureModel? Capture { get; set; }

    /// <summary>Raised when a station's burst goes on air (after the station was told), with the clock at the start. A test uses it to put something on the channel relative to a burst.</summary>
    public event Action<SimNode, SimTransmission>? TransmissionStarted;

    /// <summary>Runs <paramref name="action"/> when the clock reaches <paramref name="time"/>, in order with the channel's own actions (a transmission start, a carrier indication).</summary>
    public void ScheduleAt(long time, Action action) => Schedule(time, action);

    /// <summary>
    /// Puts <paramref name="samples"/> on the air from <paramref name="from"/>'s antenna at <paramref name="startAt"/> without the station's knowledge (the station is not told and does not mute): another station keying, or
    /// whatever else is on the channel. It is heard where <paramref name="from"/>'s links reach and raises the receivers' carrier indications there. Its rolling noise and mixing are those of any transmission.
    /// </summary>
    public void Interfere(SimNode from, float[] samples, long startAt) => Schedule(startAt, () => Radiate(from, samples, Clock, 0));

    /// <summary>The stations, in the order added.</summary>
    public IReadOnlyList<SimNode> Nodes => _nodes;

    /// <summary>Every event of every station as text, with the clock it was raised at, in the order raised.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Adds a station. Its events are logged and recorded.</summary>
    public SimNode Add(Station station, string name)
    {
        var node = new SimNode(station, name, _nodes.Count);
        _nodes.Add(node);
        Hook(node);
        return node;
    }

    /// <summary>The one direction of a path, made on first use with no gain: nothing passes until <see cref="SimLink.Gain"/> is set.</summary>
    public SimLink Link(SimNode from, SimNode to)
    {
        if (!_links.TryGetValue((from.Index, to.Index), out SimLink? link))
        {
            link = new SimLink();
            _links[(from.Index, to.Index)] = link;
        }

        return link;
    }

    /// <summary>Connects two stations both ways with the same gain, noise and delay.</summary>
    public void Connect(SimNode a, SimNode b, double gain = 1.0, double noiseRms = 0.0, int delaySamples = 0)
    {
        foreach ((SimNode from, SimNode to) in new[] { (a, b), (b, a) })
        {
            SimLink l = Link(from, to);
            l.Gain = gain;
            l.NoiseRms = noiseRms;
            l.DelaySamples = delaySamples;
        }
    }

    /// <summary>Gain for a decibel figure.</summary>
    public static double Db(double db) => Math.Pow(10, db / 20);

    /// <summary>Runs every station until the clock reaches <paramref name="until"/> or the requested outcome holds after the stations' events have settled.</summary>
    public void Run(long until, Func<bool>? done = null)
    {
        foreach (SimNode n in _nodes)
        {
            Prepare(n);
        }

        Settle();
        while (Clock < until && !(done?.Invoke() ?? false))
        {
            long u = Math.Min(Clock + _block, until);
            foreach (SimNode n in _nodes)
            {
                if (n.Station.NextTimerDue is { } due)
                {
                    u = Math.Min(u, due);
                }

                u = Math.Min(u, Clock + Math.Max(1, n.Station.SamplesToNextFrame));
                if (n.DeafUntil > Clock)
                {
                    u = Math.Min(u, n.DeafUntil);
                }
            }

            foreach (SimAction a in _actions)
            {
                if (a.Time > Clock)
                {
                    u = Math.Min(u, a.Time);
                }
            }

            int count = (int)(u - Clock);
            foreach (SimNode n in _nodes)
            {
                Push(n, count);
            }

            Clock = u;
            Settle();
        }
    }

    private void Prepare(SimNode n)
    {
        if (n.OpenReceiver is { Handheld: true })
        {
            n.ReceiveLowPassHz ??= OpenReceiverModel.HandheldTopHz;
            n.SoundCardFloorDbBelowFullScale ??= OpenReceiverModel.HandheldCardFloorDb;
        }

        if (n.ReceiveFilter is null && n.ReceiveLowPassHz is { } hz)
        {
            n.ReceiveFilter = new Filter(hz);
        }

        if (n.ReceiveHighPass is null && n.ReceiveHighPassHz is { } hp)
        {
            n.ReceiveHighPass = new HighPass(hp);
        }

        if (n.ReceiveCurveFilter is null && n.ReceiveCurve is { } curve)
        {
            n.ReceiveCurveFilter = curve.Build();
        }

        if (n.ImpulseStream is null && n.Impulses is { } impulses)
        {
            n.ImpulseStream = new ImpulseSource(impulses, unchecked((_seed * 15485863) + (n.Index * 2038) + 29));
        }

        if (n.ForeignStream is null && n.Foreign is { } foreign)
        {
            n.ForeignStream = new ForeignSource(foreign, unchecked((_seed * 104729) + (n.Index * 7907) + 37));
            SimNode node = n;
            Schedule(n.ForeignStream.NextStart, () => ForeignEdge(node));
        }

        if (n.OpenNoise is null && n.OpenReceiver is { } open)
        {
            n.OpenNoise = new OpenReceiverNoise(unchecked((_seed * 7919) + (n.Index * 17) + 5), open.HissBandHz, _block);
        }

        if (n.Floor is null && n.SoundCardFloorDbBelowFullScale is { } floorDb)
        {
            n.Floor = new SoundCardFloor(unchecked((_seed * 15485863) + (n.Index * 7907) + 41), floorDb);
        }

        foreach (SimNode from in _nodes)
        {
            if (from != n && _links.TryGetValue((from.Index, n.Index), out SimLink? l) && l.Noise is null && l.NoiseRms > 0)
            {
                l.Noise = new FmNoise(unchecked((_seed * 7919) + (from.Index * 131) + (n.Index * 17) + 3), l.NoiseRms);
            }
        }
    }

    /// <summary>Puts the outside carrier due at the clock into the receiver's audio, and schedules the one after it. The carrier is at the receiver when its first sample is, so it needs no path delay; a carrier indication follows it as it would follow one of the stations', with the same notice.</summary>
    private void ForeignEdge(SimNode n)
    {
        ForeignSource source = n.ForeignStream!;
        (long start, float[] data) = source.Take();
        n.Heard.Add(new Incoming { Start = start, Data = data, Level = Capture is null ? null : CaptureModel.Levels(data) });
        if (n.OpenReceiver is not null)
        {
            Schedule(start, () => n.OpenCarriers++);
            Schedule(start + data.Length, () => n.OpenCarriers--);
        }

        if (n.CarrierDelaySamples is { } delay)
        {
            SimNode r = n;
            Schedule(start + delay, () => Carrier(r, +1));
            Schedule(start + data.Length + delay, () => Carrier(r, -1));
        }

        Schedule(source.NextStart, () => ForeignEdge(n));
    }

    /// <summary>Feeds one station its audio for the next <paramref name="count"/> samples: what it hears from the others, noise, muted while it transmits or is deaf, through its receive filter and gain.</summary>
    private void Push(SimNode n, int count)
    {
        Span<float> block = _mix.AsSpan(0, count);
        block.Clear();
        long from = Clock;
        long to = Clock + count;
        if (Capture is { } capture && n.Heard.Count >= 2)
        {
            n.CaptureRandom ??= new Random(unchecked((_seed * 104729) + (n.Index * 7907) + 11));
            MixWithCapture(n, block, from, to, capture);
        }
        else
        {
            for (int i = n.Heard.Count - 1; i >= 0; i--)
            {
                Incoming h = n.Heard[i];
                long a = Math.Max(h.Start, from);
                long b = Math.Min(h.Start + h.Data.Length, to);
                for (long k = a; k < b; k++)
                {
                    block[(int)(k - from)] += h.Data[(int)(k - h.Start)];
                }
            }
        }

        for (int i = n.Heard.Count - 1; i >= 0; i--)
        {
            if (n.Heard[i].Start + n.Heard[i].Data.Length <= to)
            {
                n.Heard.RemoveAt(i);
            }
        }

        foreach (SimNode other in _nodes)
        {
            if (other != n && _links.TryGetValue((other.Index, n.Index), out SimLink? l) && l.Noise is not null)
            {
                l.Noise.AddTo(block);
            }
        }

        n.ImpulseStream?.AddTo(block, from);

        if (n.OpenNoise is { } openNoise && n.OpenReceiver is { } open)
        {
            openNoise.AddTo(block, n.OpenCarriers > 0 ? open.ResidualRms : open.HissRms);
        }

        bool muted = n.Transmitting || Clock < n.DeafUntil;
        if (muted)
        {
            block.Clear();
        }

        n.ReceiveHighPass?.Process(block);
        n.ReceiveFilter?.Process(block);
        n.ReceiveCurveFilter?.Process(block);
        if (n.ReceiveGain != 1.0)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] = (float)(block[i] * n.ReceiveGain);
            }
        }

        n.Floor?.AddTo(block);
        if (n.ReceiveUnitsPerKhz != 1.0)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] = (float)(block[i] * n.ReceiveUnitsPerKhz);
            }
        }

        if (n.RecordInput)
        {
            n.Input.AddRange(block.ToArray());
        }

        n.Station.Push(block);
    }

    /// <summary>
    /// The audio a receiver hears over <paramref name="from"/> to <paramref name="to"/> when signals may overlap (see <see cref="CaptureModel"/>). A sample where one signal or none is above the floor is the sum, as before;
    /// where two or more are, the strongest is compared with the power sum of the rest.
    /// </summary>
    internal static void MixWithCapture(SimNode n, Span<float> block, long from, long to, CaptureModel capture)
    {
        List<Incoming> heard = n.Heard;
        Random rng = n.CaptureRandom!;
        for (long k = from; k < to; k++)
        {
            int active = 0;
            int strongest = -1;
            double strongestLevel = 0;
            double power = 0;
            double sum = 0;
            for (int i = 0; i < heard.Count; i++)
            {
                Incoming h = heard[i];
                long idx = k - h.Start;
                if (idx < 0 || idx >= h.Data.Length)
                {
                    continue;
                }

                sum += h.Data[(int)idx];
                double level = h.Level![(int)idx];
                if (level < CaptureModel.ActiveFloor)
                {
                    continue;
                }

                active++;
                power += level * level;
                if (level > strongestLevel)
                {
                    strongestLevel = level;
                    strongest = i;
                }
            }

            if (active < 2)
            {
                block[(int)(k - from)] = (float)sum;
                continue;
            }

            double others = power - (strongestLevel * strongestLevel);
            double difference = 20 * Math.Log10(strongestLevel / Math.Sqrt(others));
            double noise = Gauss(rng);
            if (difference >= capture.MarginDb)
            {
                Incoming s = heard[strongest];
                block[(int)(k - from)] = (float)(s.Data[(int)(k - s.Start)] + (noise * Math.Sqrt(others) * capture.Residual(difference)));
            }
            else
            {
                block[(int)(k - from)] = (float)(noise * Math.Sqrt(power));
            }
        }
    }

    private static double Gauss(Random rng) => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

    /// <summary>
    /// At the clock: runs what is due (timers, results), answers the stations' requests and withdrawals, and runs the sim's own actions due now, until nothing more happens at this sample.
    /// </summary>
    private void Settle()
    {
        bool progress;
        do
        {
            progress = false;
            foreach (SimNode n in _nodes)
            {
                if (n.Station.NextTimerDue is { } due && due <= Clock)
                {
                    n.Station.Push(default);
                    progress = true;
                }

                n.Station.DeliverResults();
                if (n.Station.NextTimerDue is { } due2 && due2 <= Clock)
                {
                    progress = true;
                }
            }

            foreach (SimNode n in _nodes)
            {
                while (n.Events.Count > 0)
                {
                    Answer(n, n.Events.Dequeue());
                    progress = true;
                }
            }

            for (;;)
            {
                int pick = -1;
                for (int i = 0; i < _actions.Count; i++)
                {
                    if (_actions[i].Time <= Clock && (pick < 0 || (_actions[i].Time, _actions[i].Order).CompareTo((_actions[pick].Time, _actions[pick].Order)) < 0))
                    {
                        pick = i;
                    }
                }

                if (pick < 0)
                {
                    break;
                }

                SimAction a = _actions[pick];
                _actions.RemoveAt(pick);
                a.Do();
                progress = true;
            }
        }
        while (progress);
    }

    private void Schedule(long time, Action action) => _actions.Add(new SimAction(time, _order++, action));

    /// <summary>The audio layer's answer to a request or a withdrawal.</summary>
    private void Answer(SimNode n, NodeEvent e)
    {
        if (!e.IsWithdrawal)
        {
            var plan = new Plan { Id = e.Id, Samples = e.Samples, StartAt = e.Earliest + n.StartLatencySamples };
            n.Plans[e.Id] = plan;
            Schedule(plan.StartAt, () => Start(n, plan));
            return;
        }

        // A withdrawal raised before the audio layer would have keyed the request takes it back; at or after that sample the request has started anyway (the race the handshake tolerates).
        if (n.Plans.TryGetValue(e.Id, out Plan? p) && !p.Started && e.Stamp < p.StartAt)
        {
            p.Cancelled = true;
            n.WithdrawnBeforeStart.Add(e.Id);
        }
        else
        {
            n.WithdrawnTooLate.Add(e.Id);
        }
    }

    /// <summary>The samples of the opening of the burst that starts at <paramref name="start"/>, or 0 when no header reads there (the host's own audio).</summary>
    private static int OpeningOf(float[] audio, int start)
    {
        var reader = new HeaderReader();
        foreach (FormatOpening opening in Enum.GetValues<FormatOpening>())
        {
            if (reader.TryRead(audio, start, opening, out _))
            {
                return HeaderReader.OpeningSamples(opening);
            }
        }

        return 0;
    }

    private void Start(SimNode n, Plan plan)
    {
        if (plan.Cancelled)
        {
            return;
        }

        if (n.RefuseRequest is { } refuse && refuse(n.Requests.FindIndex(r => r.Id == plan.Id) + 1))
        {
            n.Refused.Add((plan.Id, Clock));
            n.Plans.Remove(plan.Id);
            if (n.ReportRefusals)
            {
                n.Station.TransmitRefused(plan.Id);
            }

            return;
        }

        plan.Started = true;
        int modemSentBefore = n.ModemSent.Count;
        n.Station.TransmitStarted(plan.Id, Clock);
        n.Transmitting = true;
        float[] tx = plan.Samples.ToArray();

        // The host's level, then the sound card: the card holds anything over full scale here. The radio's own filters follow it.
        n.SoundCardLimitedSamples = 0;
        double hostGain = Math.Pow(10, n.HostLevelDb / 20);
        if (n.HostLevelDb != 0)
        {
            for (int i = 0; i < tx.Length; i++)
            {
                tx[i] = (float)(tx[i] * hostGain);
            }
        }

        if (n.SoundCardClip is { } fullScale)
        {
            int limited = 0;
            for (int i = 0; i < tx.Length; i++)
            {
                float v = tx[i];
                if (v > fullScale)
                {
                    v = (float)fullScale;
                    limited++;
                }
                else if (v < -fullScale)
                {
                    v = (float)-fullScale;
                    limited++;
                }

                tx[i] = v;
            }

            n.SoundCardLimitedSamples = limited;
        }


        if (n.CapMeterPeakDeviationKhz is double deviationKhz)
        {
            var samples = new double[tx.Length];
            for (int i = 0; i < tx.Length; i++)
            {
                samples[i] = tx[i];
            }

            // The silent lead-in is an unmodulated carrier: counted in, it would make the burst read narrower than it is.
            int lead = Math.Max(0, Array.FindIndex(samples, v => v != 0));
            samples = samples[lead..];
            lead = 0;
            double whole = PeakHandlingLab.FmOccupiedKhz(samples, deviationKhz * 1000.0);
            n.PeakOccupiedBandwidthKhz = Math.Max(n.PeakOccupiedBandwidthKhz, whole);
            n.PeakOccupiedWindowKhz = Math.Max(n.PeakOccupiedWindowKhz, whole);

            // The opening is the widest window of a burst: the cap must hold over it too. Its length is the format's opening shape.
            // Read from the burst's own header, so that it is right for a data burst at any format.
            int opening = OpeningOf(tx, tx.Length - samples.Length);
            if (opening > 0 && lead + opening <= samples.Length)
            {
                double openingKhz = PeakHandlingLab.FmOccupiedKhz(samples, deviationKhz * 1000.0, lead, opening);
                n.PeakOccupiedWindowKhz = Math.Max(n.PeakOccupiedWindowKhz, openingKhz);
            }
        }

        if (n.IdentificationTailSamples > 0 && n.ModemSent.Count > modemSentBefore && n.ModemSent[^1].Kind == ModemSentKind.Identification)
        {
            tx = AddMorse(tx, n.IdentificationTailSamples);
        }

        // Room for the transmit filters' delay and ringing, so that the end of the burst is radiated and not cut off with the buffer (M0LTE.OfdmFm#151). The transmission is that much longer, so TransmitEnded comes
        // that much later and the station stays muted until then: 10 ms with a 300 Hz high-pass, 21 ms with a curve.
        int tail = TransmitTailSamples(n);
        if (tail > 0)
        {
            Array.Resize(ref tx, tx.Length + tail);
        }

        if (n.TransmitHighPassHz is { } hp)
        {
            new HighPass(hp).Process(tx);
        }

        if (n.TransmitLowPassHz is { } hz)
        {
            new Filter(hz).Process(tx);
        }

        if (n.TransmitCurve is { } curve)
        {
            curve.Build().Process(tx);
        }

        if (n.TransmitLimiter is { } limiter)
        {
            for (int i = 0; i < tx.Length; i++)
            {
                tx[i] = (float)Math.Clamp(tx[i], -limiter, limiter);
            }
        }

        if (n.TransmitPeakDeviationKhz != 1.0)
        {
            for (int i = 0; i < tx.Length; i++)
            {
                tx[i] = (float)(tx[i] * n.TransmitPeakDeviationKhz);
            }
        }

        int swallowed = Math.Min(n.KeyUpSamples, tx.Length);
        tx.AsSpan(0, swallowed).Clear();
        if (n.KeepTransmittedAudio)
        {
            n.TransmittedAudio.Add((float[])tx.Clone());
        }


        long start = Clock;
        int length = tx.Length;
        var record = new SimTransmission(plan.Id, start, length);
        n.Transmissions.Add(record);
        Radiate(n, tx, start, swallowed);
        TransmissionStarted?.Invoke(n, record);

        Schedule(start + length, () =>
        {
            n.Station.TransmitEnded(plan.Id, Clock);
            n.Transmitting = false;
            n.DeafUntil = Math.Max(n.DeafUntil, Clock + n.DeafSamples);
            n.Plans.Remove(plan.Id);
        });
    }

    /// <summary>The samples a node's transmit filters carry on for after their last input: the curve filter's taps, and for each Butterworth the time its slowest pole takes to fall 60 dB, 3 divided by the corner in seconds. Zero with no filter.</summary>
    internal static int TransmitTailSamples(SimNode n)
    {
        static int Ringing(double? hz) => hz is { } corner ? (int)Math.Ceiling(3 * 48000 / corner) : 0;
        return Ringing(n.TransmitHighPassHz) + Ringing(n.TransmitLowPassHz) + (n.TransmitCurve is null ? 0 : CurveFilter.Taps - 1);
    }

    /// <summary>The host's Morse after an identification burst, as the modem on another station sees it: nothing. The transmitter is keyed for <paramref name="tail"/> samples more and the others' receivers hear silence (the premise of the announced tail: Morse is not a signal the modem finds).</summary>
    private static float[] AddMorse(float[] tx, int tail)
    {
        float[] all = new float[tx.Length + tail];
        tx.CopyTo(all, 0);
        return all;
    }

    /// <summary>Sends <paramref name="tx"/> (already filtered and cut for key-up) to every receiver the antenna reaches.</summary>
    private void Radiate(SimNode n, float[] tx, long start, int swallowed)
    {
        int length = tx.Length;
        foreach (SimNode rx in _nodes)
        {
            if (rx == n || !_links.TryGetValue((n.Index, rx.Index), out SimLink? link) || link.Gain == 0)
            {
                continue;
            }

            float[] heard = Resample(tx, link.Ppm, link.Gain);
            long at = start + link.DelaySamples;
            double flutterMin = 1.0;
            double flutterSum = 0;
            if (link.Flutter is { } flutter)
            {
                flutterMin = double.MaxValue;
                for (int i = 0; i < heard.Length; i++)
                {
                    double g = flutter.GainAt(at + i);
                    heard[i] = (float)(heard[i] * g);
                    flutterMin = Math.Min(flutterMin, g);
                    flutterSum += g;
                }
            }

            if (link.EchoStrength > 0)
            {
                var direct = (float[])heard.Clone();
                for (int i = 0; i < heard.Length; i++)
                {
                    double turn = ((at + i) % 192000) / 192000.0;
                    int echo = (int)(48 * (0.3 + (1.2 * (turn < 0.5 ? 2 * turn : 2 - (2 * turn)))));
                    if (i - echo >= 0)
                    {
                        heard[i] += (float)(link.EchoStrength * direct[i - echo]);
                    }
                }
            }

            if (rx.ReceiveOpenSamples > 0)
            {
                int from = Math.Min(swallowed, heard.Length);
                heard.AsSpan(from, Math.Min(rx.ReceiveOpenSamples, heard.Length - from)).Clear();
            }

            if (rx.ReceiveAttackDb is { } attack)
            {
                int first = 0;
                while (first < heard.Length && heard[first] == 0f)
                {
                    first++;
                }

                for (int k = 0; k < attack.Length; k++)
                {
                    float g = (float)Math.Pow(10, attack[k] / 20);
                    int from = first + (k * BurstRenderer.SymbolSamples);
                    for (int i = from; i < Math.Min(heard.Length, from + BurstRenderer.SymbolSamples); i++)
                    {
                        heard[i] *= g;
                    }
                }
            }

            if (RecordDeliveries)
            {
                rx.Deliveries.Add(new SimDelivery(n.Index, start, at, length, link.Gain, flutterMin, link.Flutter is null ? 1.0 : flutterSum / Math.Max(1, heard.Length)));
            }

            rx.Heard.Add(new Incoming { Start = at, Data = heard, Level = Capture is null ? null : CaptureModel.Levels(heard) });
            if (rx.CarrierDelaySamples is { } delay && link.CarrierHeard)
            {
                SimNode r = rx;
                Schedule(at + swallowed + delay, () => Carrier(r, +1));
                Schedule(at + length + delay, () => Carrier(r, -1));
            }

            if (rx.OpenReceiver is not null)
            {
                // The carrier is up for the whole key-up, the lead-in and the Morse tail included: the receiver quiets from the moment the transmission reaches it until it ends.
                SimNode r = rx;
                Schedule(at, () => r.OpenCarriers++);
                Schedule(at + length, () => r.OpenCarriers--);
            }
        }
    }

    private void Carrier(SimNode rx, int change)
    {
        bool was = rx.Carriers > 0;
        rx.Carriers += change;
        bool now = rx.Carriers > 0;
        if (was != now)
        {
            rx.Station.SetExternalBusy(now);
        }
    }

    internal static float[] Resample(float[] audio, double ppm, double gain)
    {
        // a negative offset stretches the audio: the extra samples at the end are part of the burst and are heard too (M0LTE.OfdmFm#151)
        var heard = new float[audio.Length + (int)Math.Ceiling(Math.Max(0, -ppm) * 1e-6 * audio.Length)];
        if (ppm == 0)
        {
            for (int i = 0; i < audio.Length; i++)
            {
                heard[i] = (float)(audio[i] * gain);
            }

            return heard;
        }

        var padded = new float[heard.Length + 300];
        audio.CopyTo(padded, 0);
        double seconds = audio.Length / 48000.0;
        var output = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, [0.0, seconds], [0.0, ppm * 1e-6 * seconds], BurstRenderer.DefaultLeadSamples, output);
        for (int i = 0; i < heard.Length; i++)
        {
            heard[i] = (float)(output[i] * gain);
        }

        return heard;
    }

    // ---- events ----

    private void Hook(SimNode n)
    {
        Station s = n.Station;
        string name = n.Name;
        void Say(string text) => Log.Add(string.Create(CultureInfo.InvariantCulture, $"{s.SampleCount} {name} {text}"));

        s.Received += e =>
        {
            n.Received.Add(new SimReceived(s.SampleCount, s.HearingSender, e.Addressing == Addressing.ToEveryone || e.Addressing == Addressing.ForAddressNotYetLocated, e.Addressing, e.For, e.Datagram.ToArray(), e.QualityDb, e.From, e.Protocol));
            Say(string.Create(CultureInfo.InvariantCulture, $"rx from {s.HearingSender} key {(e.From is { } f ? f.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} proto {e.Protocol:X2} {e.Addressing} for {(e.For is { } a ? a.Key.ToString("X8", CultureInfo.InvariantCulture) : "-")} q {e.QualityDb?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} data {Convert.ToHexString(e.Datagram.Span)}"));
        };
        s.DataBurstSent += (dest, asked, end, address) => n.BurstsSent.Add((end, dest, asked, address));
        s.SilenceCounted += (dest, count) => n.SilenceCounts.Add((s.SampleCount, dest, count));
        s.PathReport += e =>
        {
            n.PathReports.Add(e);
            Say(string.Create(CultureInfo.InvariantCulture, $"path {e.Address} fmt {e.RecommendedFormat?.ToString(CultureInfo.InvariantCulture) ?? "-"} failed {e.Failed}"));
        };
        s.LinkState += e =>
        {
            n.LinkStates.Add(e);
            Say(string.Create(CultureInfo.InvariantCulture, $"link {e.Address} located {e.Located} fmt {e.Format?.ToString(CultureInfo.InvariantCulture) ?? "-"} rate {e.RateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} told {e.RecommendedRateBitsPerSecond?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} room {e.DatagramRoom} {e.Knowledge} age {e.AgeSeconds:R} gone {e.Gone}"));
        };
        s.Transmitted += e =>
        {
            n.Transmitted.Add((s.SampleCount, e));
            Say(string.Create(CultureInfo.InvariantCulture, $"transmitted tag {e.Tag.Value} to {e.Address} burst {e.Burst} fmt {e.Format} rate {e.RateBitsPerSecond:R} airtime {e.AirtimeSeconds:R} out {e.TimeOutSeconds:R}"));
        };
        s.Dropped += e =>
        {
            n.Dropped.Add(e);
            Say($"dropped tag {e.Tag.Value} {e.Reason}");
        };
        s.Congestion += e =>
        {
            n.Congestion.Add(e);
            Say($"congestion {e.Address} writable {e.Writable}");
        };
        s.ModemSent += e =>
        {
            n.ModemSent.Add(e);
            n.ModemSentTo.Add(s.ModemSentTo);
            Say($"modem sent {e.Kind} fmt {e.Format}");
        };
        s.IdentificationDue += e =>
        {
            n.IdentificationsDue.Add((s.SampleCount, e));
            Say(string.Create(CultureInfo.InvariantCulture, $"identification due {e.Seconds:R}"));
        };
        s.Identified += e =>
        {
            n.Identified.Add((s.SampleCount, e, s.HearingSender));
            Say(string.Create(CultureInfo.InvariantCulture, $"identified {s.HearingSender} {e.Callsign} cap {e.Capability}"));
        };
        s.BurstNotDecoded += e =>
        {
            long[] tags = [.. e.Tags.Select(t => t.Value)];
            n.NotDecoded.Add((s.SampleCount, e.Address, tags));
            Say($"notdecoded {e.Address} tags {string.Join(",", tags)}");
        };
        s.ChannelBusy += e =>
        {
            n.BusyChanges.Add((s.SampleCount, e.Busy));
            Say($"busy {e.Busy}");
        };
        s.TransmitRequest += e =>
        {
            n.Events.Enqueue(new NodeEvent(false, e.Id, s.SampleCount, e.Samples, e.EarliestSample));
            long sum = 0;
            foreach (float f in e.Samples.Span)
            {
                sum = unchecked((sum * 31) + BitConverter.SingleToInt32Bits(f));
            }

            n.Requests.Add(new SimRequest(e.Id, s.SampleCount, e.Samples.Length, sum));
            Say($"request {e.Id} samples {e.Samples.Length} earliest {e.EarliestSample}");
        };
        s.WithdrawRequest += e =>
        {
            n.Events.Enqueue(new NodeEvent(true, e.Id, s.SampleCount, default, 0));
            Say($"withdraw {e.Id}");
        };
    }
}
