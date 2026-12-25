using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The cases of packet-net/pdn-soundmodem#978: unlike radios, each two stations with steady traffic both ways.</summary>
public enum UnlikeCase
{
    /// <summary>Two wide radios with nothing between them: what the path carries, for the cost of the narrow ones to be stated against.</summary>
    Control,

    /// <summary>One receiver passes nothing above 3 kHz.</summary>
    ReceiveCut3kOneEnd,

    /// <summary>Both receivers pass nothing above 3 kHz.</summary>
    ReceiveCut3kBothEnds,

    /// <summary>One receiver rolls off as the narrow channel did on the bench: 3 dB down at 3.9 kHz, 20 dB at 6.3 kHz.</summary>
    ReceiveNarrowCurveOneEnd,

    /// <summary>One station's first 150 ms of every transmission is lost.</summary>
    LostFirst150ms,

    /// <summary>One station is deaf for 300 ms after it transmits.</summary>
    Deaf300msAfterTransmitting,

    /// <summary>One station has both the 3 kHz receiver and the lost 150 ms.</summary>
    ReceiveCut3kAndLostFirst150ms,

    /// <summary>One transmitter's audio is cut above 3 kHz; the far receiver is wide.</summary>
    TransmitCut3k,

    /// <summary>The trial pair: Reading's receive curve at one end and Winchester's at the other, transmitters flat.</summary>
    TrialReadingWinchester,

    /// <summary>The trial pair with each end's transmit curve the same as its receive curve.</summary>
    TrialReadingWinchesterShaped,

    /// <summary>Reading's receive curve at one end; the other end wide.</summary>
    ReadingOneEnd,

    /// <summary>Winchester's receive curve at one end; the other end wide.</summary>
    WinchesterOneEnd,

    /// <summary>The control with a carrier indication at both ends, 10 ms late: each receiver can measure the lead it is given (packet-net/pdn-soundmodem#890).</summary>
    ControlWithCarrierIndication,

    /// <summary>The first 150 ms lost at one end, with a carrier indication at both ends, 10 ms late.</summary>
    LostFirst150msWithCarrierIndication,
}

/// <summary>What one direction of one run did.</summary>
/// <param name="Offered">Datagrams the host handed over and the station accepted.</param>
/// <param name="Refused">Datagrams the host offered and the station refused (its queue was full).</param>
/// <param name="Sent">Datagrams that went on air.</param>
/// <param name="Delivered">Datagrams that the far station delivered to its host.</param>
/// <param name="Lost">Datagrams that went on air and were not delivered.</param>
/// <param name="NeverSent">Accepted datagrams still queued at the end of the run.</param>
/// <param name="Bursts">Data bursts that went on air.</param>
/// <param name="LostBursts">Bursts carrying at least one datagram that did not arrive.</param>
/// <param name="LostIndices">The order sent (0 up) of each lost burst.</param>
/// <param name="LostBeforeSettling">Lost bursts before the rate settled.</param>
/// <param name="SettledFrom">The first burst of the final run at one rate, or -1 when the rate never settled.</param>
/// <param name="SettledFormat">The format of that run, or -1.</param>
/// <param name="SettledRate">Its rate in kbit/s, or 0.</param>
/// <param name="StayedSettled">Every burst of that run arrived.</param>
/// <param name="FirstHeard">Seconds at which the far station first delivered a datagram, or -1 for never.</param>
/// <param name="RecommendRate">What the far station last recommended this one send at, kbit/s, or 0 for nothing.</param>
/// <param name="EstimateLowDb">The far station's estimate of the path at 2 kHz, dB (0 when it has none).</param>
/// <param name="EstimateHighDb">The far station's estimate of the path at 6.3 kHz, dB.</param>
/// <param name="BandTopHz">The widest band, Hz, the far station has learned this path carries, or 0 when it has learned nothing.</param>
/// <param name="LowEdgeHz">The lowest frequency, Hz, it has learned this path carries, or 0.</param>
internal sealed record UnlikeDirection(
    int Offered,
    int Refused,
    int Sent,
    int Delivered,
    int Lost,
    int NeverSent,
    int Duplicates,
    int Bursts,
    int LostBursts,
    string LostIndices,
    int LostBeforeSettling,
    int SettledFrom,
    int SettledFormat,
    double SettledRate,
    bool StayedSettled,
    double FirstHeard,
    double RecommendRate,
    double EstimateLowDb,
    double EstimateHighDb,
    double BandTopHz,
    double LowEdgeHz,
    double TailLowRate,
    double TailHighRate,
    string Formats)
{
    /// <summary>The top of the settled format's band, Hz, or 0 when the rate never settled.</summary>
    public double SettledTopHz() => SettledFormat < 0 ? 0 : StandardFormats.Describe(SettledFormat).TopHz;

    /// <summary>The mean rate of the last twenty bursts, kbit/s, or 0 when none went.</summary>
    public double TailMeanRate() => Formats.Length == 0 ? 0 : Formats.Split(',').TakeLast(20).Average(f => StandardFormats.Rate(int.Parse(f, CultureInfo.InvariantCulture)));

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"offered {Offered} refused {Refused} sent {Sent} delivered {Delivered} lost {Lost} queued {NeverSent} | bursts {Bursts} lost {LostBursts} [{LostIndices}] before settling {LostBeforeSettling} | settled {SettledRate:F1} kbit/s fmt {SettledFormat} from burst {SettledFrom} stayed {StayedSettled}; last 20 {TailLowRate:F1} to {TailHighRate:F1} kbit/s | first heard {FirstHeard:F2} s | recommended {RecommendRate:F1} kbit/s, estimate at 2k {EstimateLowDb:F0} dB 6.3k {EstimateHighDb:F0} dB | band to {BandTopHz:F0} Hz from {LowEdgeHz:F0} Hz");
}

/// <summary>One case over one seed.</summary>
/// <remarks>LeadOneMs and LeadTwoMs: the lead-in station 1 uses for station 2, and station 2 for station 1, at the end of the run, ms.</remarks>
internal sealed record UnlikeRun(UnlikeCase Case, int Seed, UnlikeDirection OneToTwo, UnlikeDirection TwoToOne, IReadOnlyList<string> Trace, double PeakOccupiedKhzOne = 0, double PeakOccupiedKhzTwo = 0, double PeakOccupiedWindowKhzOne = 0, double PeakOccupiedWindowKhzTwo = 0, double LeadOneMs = 0, double LeadTwoMs = 0)
{
    /// <summary>Bursts each station read whose opening arrived with its start cut off.</summary>
    public int CutOpeningsOne { get; init; }

    public int CutOpeningsTwo { get; init; }

    /// <summary>Over both stations: lead-ins lengthened and shortened, Lead items sent, and how many of those went in a burst of their own.</summary>
    public int Lengthened { get; init; }

    public int Shortened { get; init; }

    public int Notices { get; init; }

    public int LeadItems { get; init; }

    /// <summary>Over both stations: openings read that were short at the start but not as a key-up leaves them.</summary>
    public int ShortStarts { get; init; }
}

/// <summary>
/// The cases of packet-net/pdn-soundmodem#978 as they are run, not as they should be. Two stations, one sample clock, a host that offers one 30 byte datagram
/// each way every 6 s (station 1 at 6, 12, 18 s and so on; station 2 at 9, 15, 21 s and so on), for four minutes and then forty seconds to drain. The eight
/// seeds are the ones the other comparisons use. Nothing here asserts anything: the tests in <c>UnlikeRadioCaseTests</c> print these figures and assert only
/// what holds on every seed.
/// </summary>
internal static class UnlikeRadioCase
{
    /// <summary>Seconds of traffic before the drain.</summary>
    public const double TrafficSeconds = 240.0;

    /// <summary>Seconds after the last datagram is offered, so that what is queued can go.</summary>
    public const double DrainSeconds = 40.0;

    /// <summary>The narrow channel measured on the bench: 3 dB down at 3.9 kHz, 20 dB at 6.3 kHz.</summary>
    public static readonly AudioCurve NarrowCurve = new((0, 0), (3000, 0), (3900, -3), (6300, -20), (9000, -40));

    /// <summary>A receiver that passes nothing above 3 kHz: the fourth-order corner the channel already had.</summary>
    public const double Cut3k = 3000.0;

    /// <summary>The trial's FT-450D at Reading, measured from its receiver's hiss, dB relative to 1 kHz.</summary>
    public static readonly AudioCurve ReadingCurve = new(
        (200, -41), (300, -11), (500, -3), (1000, 0), (1500, 1), (2000, 2), (2500, -7), (3000, -32), (3500, -46), (4000, -48), (5000, -50), (6000, -47), (8000, -60), (10000, -54));

    /// <summary>The trial's Alinco at Winchester, measured from its receiver's hiss, dB relative to 1 kHz.</summary>
    public static readonly AudioCurve WinchesterCurve = new(
        (200, 6), (300, 5), (500, 4), (1000, 0), (1500, -3), (2000, -7), (2500, -10), (3000, -13), (3500, -16), (4000, -19), (5000, -23), (6000, -28), (8000, -38), (10000, -48));

    /// <summary>A key-up that loses the first 150 ms of a transmission, samples.</summary>
    public const int LostFirst150msSamples = 7200;

    /// <summary>How late a carrier indication follows the carrier, samples (10 ms), in the cases that have one.</summary>
    public const int CarrierIndicationSamples = 480;

    /// <summary>A radio deaf for 300 ms after it transmits, samples.</summary>
    public const int Deaf300msSamples = 14400;

    /// <summary>What a case does to the two stations' radios, before anything runs.</summary>
    public static void Configure(SimRig rig, UnlikeCase kind)
    {
        switch (kind)
        {
            case UnlikeCase.Control:
                break;
            case UnlikeCase.ReceiveCut3kOneEnd:
                rig.Nodes[1].ReceiveLowPassHz = Cut3k;
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.ReceiveCut3kBothEnds:
                rig.Nodes[0].ReceiveLowPassHz = Cut3k;
                rig.Nodes[1].ReceiveLowPassHz = Cut3k;
                Floor(rig.Nodes[0]);
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.ReceiveNarrowCurveOneEnd:
                rig.Nodes[1].ReceiveCurve = NarrowCurve;
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.LostFirst150ms:
                rig.Nodes[1].KeyUpSamples = LostFirst150msSamples;
                break;
            case UnlikeCase.Deaf300msAfterTransmitting:
                rig.Nodes[1].DeafSamples = Deaf300msSamples;
                break;
            case UnlikeCase.ReceiveCut3kAndLostFirst150ms:
                rig.Nodes[1].ReceiveLowPassHz = Cut3k;
                rig.Nodes[1].KeyUpSamples = LostFirst150msSamples;
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.TransmitCut3k:
                rig.Nodes[1].TransmitLowPassHz = Cut3k;
                break;
            case UnlikeCase.TrialReadingWinchester:
                rig.Nodes[0].ReceiveCurve = ReadingCurve;
                rig.Nodes[1].ReceiveCurve = WinchesterCurve;
                Floor(rig.Nodes[0]);
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.TrialReadingWinchesterShaped:
                rig.Nodes[0].ReceiveCurve = ReadingCurve;
                rig.Nodes[1].ReceiveCurve = WinchesterCurve;
                rig.Nodes[0].TransmitCurve = ReadingCurve;
                rig.Nodes[1].TransmitCurve = WinchesterCurve;
                Floor(rig.Nodes[0]);
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.ReadingOneEnd:
                rig.Nodes[1].ReceiveCurve = ReadingCurve;
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.WinchesterOneEnd:
                rig.Nodes[1].ReceiveCurve = WinchesterCurve;
                Floor(rig.Nodes[1]);
                break;
            case UnlikeCase.ControlWithCarrierIndication:
                rig.Nodes[0].CarrierDelaySamples = CarrierIndicationSamples;
                rig.Nodes[1].CarrierDelaySamples = CarrierIndicationSamples;
                break;
            case UnlikeCase.LostFirst150msWithCarrierIndication:
                rig.Nodes[0].CarrierDelaySamples = CarrierIndicationSamples;
                rig.Nodes[1].CarrierDelaySamples = CarrierIndicationSamples;
                rig.Nodes[1].KeyUpSamples = LostFirst150msSamples;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    // A gentle receive filter with no noise after it takes signal and noise alike and costs nothing, which no sound card allows (M0LTE.OfdmFm#151). A steep edge costs its ringing either way.
    private static void Floor(SimNode node) => node.SoundCardFloorDbBelowFullScale = SimRig.SoundCardFloorDb;

    public static UnlikeRun Run(UnlikeCase kind, int seed, double? occupiedBandwidthKhz = null, Func<int, bool>? ignoresTransmitLimits = null, bool drive = false, double trafficSeconds = TrafficSeconds, double noise = 0.004, bool bandLimitedReceiveAudio = false, double? soundCardFloorDb = null, Action<SimRig>? configure = null, Func<double, bool>? quiet = null, Action<SimRig, double>? tick = null, int[]? numbers = null, int onlyFrom = 0)
    {
        var rig = new SimRig(2, seed: seed, noise: noise, occupiedBandwidthKhz: occupiedBandwidthKhz, ignoresTransmitLimits: ignoresTransmitLimits, drive: drive, bandLimitedReceiveAudio: bandLimitedReceiveAudio, soundCardFloorDb: soundCardFloorDb, numbers: numbers);
        Configure(rig, kind);
        configure?.Invoke(rig);
        if (Environment.GetEnvironmentVariable("SM_NO_DRIVE") == "1")
        {
            foreach (Station s in rig.Stations)
            {
                s.DriveIgnored = true;
            }
        }

        if (ignoresTransmitLimits is not null)
        {
            // An older station has no cap either: it is a station built before the setting existed, not a capped one that keeps quiet about it.
            for (int i = 0; i < rig.Stations.Count; i++)
            {
                if (ignoresTransmitLimits(i + 1))
                {
                    rig.Stations[i].OccupiedBandwidthKhz = null;
                }
            }
        }

        if (occupiedBandwidthKhz is not null)
        {
            foreach (SimNode node in rig.Nodes)
            {
                node.CapMeterPeakDeviationKhz = OccupiedBandwidth.AssumedPeakDeviationKhz;
            }
        }

        var trace = new List<string>();
        // Flow is what the table needs; SM_UNLIKE_DETAIL=1 keeps every line, for quoting a rate decision when the figures move.
        bool detail = Environment.GetEnvironmentVariable("SM_UNLIKE_DETAIL") == "1";
        for (int i = 0; i < 2; i++)
        {
            string name = $"S{i + 1}";
            rig.Stations[i].TraceLevel = detail ? TraceLevel.Detail : TraceLevel.Flow;
            rig.Stations[i].Trace += e => trace.Add($"{name} {e}");
        }

        var offered = new Dictionary<int, bool>[2];
        var refused = new int[2];
        for (int i = 0; i < 2; i++)
        {
            offered[i] = [];
        }

        rig.RunTo(6);
        int tag = 0;
        for (double at = 6; at < trafficSeconds; at += 3)
        {
            rig.RunTo(at);
            tick?.Invoke(rig, at);
            if (quiet?.Invoke(at) == true)
            {
                continue;
            }

            int from = ((int)(at / 3) & 1) == 0 ? 1 : 2;
            int to = from == 1 ? 2 : 1;
            if (onlyFrom != 0 && from != onlyFrom)
            {
                // Traffic one way only: the other station has nothing of its own to send, so nothing rides on its bursts.
                continue;
            }

            tag++;
            int datagram = (from * 1000) + tag;
            SendResult result = rig.Stations[from - 1].Send(Contents(datagram), SimRig.Address(to), SimRig.Address(from), LinkProtocol.NoLayer3, new HostTag(datagram));
            if (result == SendResult.Accepted)
            {
                offered[from - 1][datagram] = true;
            }
            else
            {
                refused[from - 1]++;
            }
        }

        rig.RunTo(trafficSeconds + DrainSeconds);
        if (Environment.GetEnvironmentVariable("SM_DRIVE_DIAG") == "1")
        {
            for (int i = 0; i < 2; i++)
            {
                Station st = rig.Stations[i];
                int other = i == 0 ? 2 : 1;
                Console.WriteLine($"DIAG {kind} seed {seed} S{i + 1} tune {st.TuneItemsSent} advised {st.AdvisedDriveFor(other)} advice {st.DriveAdviceFor(other)} trials {st.DriveTrialsTotalTo(other)} last {st.LastDriveOffsetTo(other)} opening {st.DriveOpeningFor(other)}");
            }
        }

        return new UnlikeRun(
            kind,
            seed,
            Direction(rig, 0, 1, offered[0], refused[0]),
            Direction(rig, 1, 0, offered[1], refused[1]),
            detail ? [.. trace] : [.. trace.Where(l => l.Contains("could not decode", StringComparison.Ordinal) || l.Contains("No answer from", StringComparison.Ordinal) || l.Contains("not decoded", StringComparison.Ordinal)).Take(12)],
            rig.Nodes[0].PeakOccupiedBandwidthKhz,
            rig.Nodes[1].PeakOccupiedBandwidthKhz,
            rig.Nodes[0].PeakOccupiedWindowKhz,
            rig.Nodes[1].PeakOccupiedWindowKhz,
            rig.Stations[0].LeadFor(numbers?[1] ?? 2) / 48.0,
            rig.Stations[1].LeadFor(numbers?[0] ?? 1) / 48.0)
        {
            CutOpeningsOne = rig.Stations[0].CutOpenings,
            CutOpeningsTwo = rig.Stations[1].CutOpenings,
            Lengthened = rig.Stations.Sum(x => x.LeadsLengthened),
            Shortened = rig.Stations.Sum(x => x.LeadsShortened),
            Notices = rig.Stations.Sum(x => x.LeadNoticesSent),
            LeadItems = rig.Stations.Sum(x => x.LeadItemsSent),
            ShortStarts = rig.Stations.Sum(x => x.ShortStarts),
        };
    }

    // The rig's contents repeat every 256 datagrams, which a run of more than about twelve minutes reaches: from there on the first byte is changed, so that a datagram that did not arrive is
    // never counted as delivered because an earlier one looked the same. The first 256 are as they always were.
    private static byte[] Contents(int datagram)
    {
        byte[] data = SimRig.Datagram(datagram, 30);
        data[0] ^= (byte)((datagram % 1000) >> 8);
        return data;
    }

    private static UnlikeDirection Direction(SimRig rig, int fromIndex, int toIndex, Dictionary<int, bool> offered, int refused)
    {
        SimNode from = rig.Nodes[fromIndex];
        SimNode to = rig.Nodes[toIndex];
        Station sender = rig.Stations[fromIndex];
        Station receiver = rig.Stations[toIndex];

        // every datagram that went on air, by tag, and the bursts they went in (datagrams in one burst share the end)
        var delivered = new HashSet<int>();
        foreach (int datagram in offered.Keys)
        {
            if (to.Received.Any(r => r.Data.AsSpan().SequenceEqual(Contents(datagram))))
            {
                delivered.Add(datagram);
            }
        }

        var sent = new List<int>();
        foreach ((long end, TransmittedEvent e) in from.Transmitted)
        {
            sent.Add((int)e.Tag.Value);
        }

        var bursts = new List<(long End, int Format, List<int> Tags)>();
        foreach ((long end, TransmittedEvent e) in from.Transmitted)
        {
            if (bursts.Count == 0 || bursts[^1].End != end)
            {
                bursts.Add((end, e.Format!.Value, []));
            }

            bursts[^1].Tags.Add((int)e.Tag.Value);
        }

        var lost = new List<int>();
        for (int i = 0; i < bursts.Count; i++)
        {
            if (bursts[i].Tags.Any(t => !delivered.Contains(t)))
            {
                lost.Add(i);
            }
        }

        // the rate settles where the final run of bursts is all at one format, and stayed settled if none of those bursts was lost
        int settledFrom = -1;
        int settledFormat = -1;
        if (bursts.Count > 0)
        {
            int last = bursts.Count - 1;
            int first = last;
            while (first > 0 && bursts[first - 1].Format == bursts[last].Format)
            {
                first--;
            }

            if (last - first + 1 >= 8)
            {
                settledFrom = first;
                settledFormat = bursts[last].Format;
            }
        }

        int lostBeforeSettling = settledFrom < 0 ? lost.Count : lost.Count(i => i < settledFrom);
        bool stayedSettled = settledFrom >= 0 && lost.All(i => i < settledFrom);

        double firstHeard = -1;
        if (to.Received.Count > 0)
        {
            firstHeard = to.Received.Min(r => r.Clock) / 48000.0;
        }

        // what the receiver says the path from the sender is good for, and what it measures of it at 2 kHz and 6 kHz
        double recommend = 0;
        double low = 0;
        double high = 0;
        double bandTop = 0;
        double lowEdge = 0;
        if (receiver.Adaptation.TryGetNeighbour(sender.StationNumber, out LinkNeighbour? view) && view is not null)
        {
            if (view.Recommended is int format)
            {
                recommend = StandardFormats.Rate(format);
            }

            // carriers are bins of 23.4375 Hz from 211 Hz: 2.0 kHz is carrier 76, 6.3 kHz is carrier 260
            low = view.EstimateDb[76];
            high = view.EstimateDb[260];
            if (double.IsNaN(low))
            {
                low = 0;
            }

            if (double.IsNaN(high))
            {
                high = 0;
            }

            bandTop = StandardFormats.TopHz(Math.Max(view.TopEdge, view.ProbeTop)); // learned, or all that a probe has seen
            lowEdge = view.LowEdge == 0 ? 0 : StandardFormats.Describe(StandardFormats.Number(view.LowEdge, 0, 0)).LowHz;
        }

        return new UnlikeDirection(
            offered.Count,
            refused,
            sent.Count,
            delivered.Count,
            sent.Count(t => !delivered.Contains(t)),
            offered.Keys.Count(t => !sent.Contains(t)),
            to.Received.Count - delivered.Count,
            bursts.Count,
            lost.Count,
            string.Join(",", lost),
            lostBeforeSettling,
            settledFrom,
            settledFormat,
            settledFormat < 0 ? 0 : StandardFormats.Rate(settledFormat),
            stayedSettled,
            firstHeard,
            recommend,
            low,
            high,
            bandTop,
            lowEdge,
            bursts.Count == 0 ? 0 : bursts.TakeLast(Math.Min(20, bursts.Count)).Min(b => StandardFormats.Rate(b.Format)),
            bursts.Count == 0 ? 0 : bursts.TakeLast(Math.Min(20, bursts.Count)).Max(b => StandardFormats.Rate(b.Format)),
            string.Join(",", bursts.Select(b => b.Format)));
    }

    /// <summary>The name of a case in the tables and the docs.</summary>
    public static string Name(UnlikeCase kind) => kind switch
    {
        UnlikeCase.Control => "control",
        UnlikeCase.ReceiveCut3kOneEnd => "receive cut at 3 kHz, one end",
        UnlikeCase.ReceiveCut3kBothEnds => "receive cut at 3 kHz, both ends",
        UnlikeCase.ReceiveNarrowCurveOneEnd => "narrow measured curve, one end",
        UnlikeCase.LostFirst150ms => "first 150 ms lost, one end",
        UnlikeCase.Deaf300msAfterTransmitting => "deaf 300 ms after transmitting",
        UnlikeCase.ReceiveCut3kAndLostFirst150ms => "receive cut and first 150 ms lost",
        UnlikeCase.TransmitCut3k => "transmit cut at 3 kHz, far end wide",
        UnlikeCase.TrialReadingWinchester => "trial pair, receive curves, flat transmitters",
        UnlikeCase.TrialReadingWinchesterShaped => "trial pair, receive and transmit curves",
        UnlikeCase.ReadingOneEnd => "Reading receive curve, one end",
        UnlikeCase.WinchesterOneEnd => "Winchester receive curve, one end",
        UnlikeCase.ControlWithCarrierIndication => "control, carrier indication",
        UnlikeCase.LostFirst150msWithCarrierIndication => "first 150 ms lost, one end, carrier indication",
        _ => kind.ToString(),
    };
}
