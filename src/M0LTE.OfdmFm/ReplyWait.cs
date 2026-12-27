namespace M0LTE.OfdmFm;

/// <summary>
/// The reply wait for a burst this station sent: from its last sample to the first sample of the neighbour's reply. The fixed part is the answer turn and the notice time; a reply from the neighbour's host also
/// pays its decode of the burst's payload, and an ordinary reply that misses the first slot pays the ordinary access wait. The decode factor is the measured Raspberry Pi 4 receive time from the burst's end, per
/// second of airtime, in the worst standard format: the estimate used at first contact, before the neighbour's actual turn-round has been measured.
/// </summary>
/// <remarks>
/// <para>The figures are for the host's retry timer (FRACK / T1), which starts when the burst has left. A report reply is made from the burst's header, before the payload is decoded, and starts earlier; its
/// figure is <see cref="HeaderTypical"/> or <see cref="HeaderUpper"/>, without the decode or access terms. A host's acknowledgement waits for the payload, which is why the decode term is there and why the upper
/// figure grows with the burst the host actually sent. <see cref="Typical"/> is for an expedited or straight-on reply, which never pays the ordinary access wait; <see cref="Upper"/> includes it, because it must
/// cover a reply that misses the first slot too.</para>
/// <para><see cref="Typical"/> and <see cref="Upper"/> use the worst-case <see cref="PeerDecodeFactor"/> and are the 1.2 constants. Until a neighbour's turn-round has been measured the station's figure is these for the burst actually sent. Afterwards it is the median and high
/// of the recent measured turn-rounds' excess over the per-format decode estimate of the burst each answered, plus this burst's estimate, and never below these constants for this burst: a peer that takes longer to answer than the fixed part allows
/// (AX.25's T2 above the answer turn, or an access wait longer than the ordinary one) is covered by what it actually did, and a retry before the answer only lengthens the gap, never shortens it. The figure does not count time the channel is busy:
/// a link layer that suspends its timer while the channel is busy (AX.25's PH-BUSY) subtracts that itself, and the measurement already has; until story 2.4 the host's timer does not, so a third station's time is in the host's wait but not in the figure.</para>
/// </remarks>
public static class ReplyWait
{
    /// <summary>
    /// How many seconds a Raspberry Pi 4 takes to decode a second of burst audio, measured from the burst's end to the datagrams, for the worst standard format that decodes: 1.40, 1.5 times the slowest receive measured at 0.8.0
    /// with four bursts being received at once on a warm board and streaming receive on (dense format 27 0.933; densest 31 0.817 light drift, 0.566 steady; 0.352 and 0.301 on an idle one). Assumes a Pi 4 class peer running 0.7.16 or later: a 0.7.8 to 0.7.15 Pi 4 peer
    /// is still inside 1.40 before the first reply; a 0.6.x peer decodes about twice as slowly and can answer later than these figures until the measured turn-round replaces them after the first reply. PeerDecodeFactor is a const, so a caller compiled against an older library keeps the old value until recompiled.
    /// The other cases, 1.5 times the slowest loaded receive over airtime: format 20 0.554, first contact 0.140, 252 symbols at a low rate 0.026; see <see cref="DecodeFactor"/>.
    /// </summary>
    public const double PeerDecodeFactor = 1.40;

    /// <summary>The answer turn: a station just spoken to answers without the random wait within this time of the burst, seconds.</summary>
    private const double AnswerWindow = ChannelAccess.AnswerWindow / (double)BurstRenderer.SampleRate;

    /// <summary>The time to notice a carrier with a host's carrier indication, seconds.</summary>
    private const double ExternalNotice = ChannelAccess.ExternalNotice / (double)BurstRenderer.SampleRate;

    /// <summary>
    /// The renderer's default lead-in plus one detector frame (<see cref="ChannelAccess.DetectorStepAllowance"/>): the shortest a first-slot reply can take to be read, seconds. A neighbour that keeps a longer lead-in for this
    /// station replies later by that much, which the upper figure's <see cref="ChannelAccess.MaxHostLead"/> covers; the typical figure is for the default.
    /// </summary>
    private const double LeadInAndDetectorFrame = (BurstRenderer.DefaultLeadSamples + ChannelAccess.DetectorStepAllowance) / (double)BurstRenderer.SampleRate;

    /// <summary>The host's longest lead plus the slowest opening's detection latency, which already contains the lead-in and one detector frame, seconds.</summary>
    private static readonly double NoticeWithoutIndication = (ChannelAccess.MaxHostLead + ChannelAccess.DetectionLatency) / (double)BurstRenderer.SampleRate;

    /// <summary>The ordinary access wait with no carrier indication: the clear time and the longest drawn slot, seconds.</summary>
    private static readonly double OrdinaryAccessWithoutIndication =
        (ChannelAccess.OrdinaryClear + ((ChannelAccess.SlotsWithDetectionOnly - 1) * ChannelAccess.DetectionLatency)) / (double)BurstRenderer.SampleRate;

    /// <summary>The typical wait for a header-made report reply: the answer turn, the notice time with a carrier indication and the lead-in and one detector frame, seconds. No decode or access term.</summary>
    public static double HeaderTypical => AnswerWindow + ExternalNotice + LeadInAndDetectorFrame;

    /// <summary>The upper wait for a header-made report reply: the answer turn and the notice time without a carrier indication, seconds. No decode or access term.</summary>
    public static double HeaderUpper => AnswerWindow + NoticeWithoutIndication;

    /// <summary>The typical reply wait for a host-made reply to a burst of <paramref name="burstAirtimeSeconds"/>: a prompt reply with a carrier indication, which never pays the ordinary access wait.</summary>
    public static double Typical(double burstAirtimeSeconds) =>
        HeaderTypical + Decode(burstAirtimeSeconds);

    /// <summary>The upper reply wait for a host-made reply to a burst of <paramref name="burstAirtimeSeconds"/>: the same with no carrier indication and the ordinary access wait a reply that misses the first slot pays.</summary>
    public static double Upper(double burstAirtimeSeconds) =>
        HeaderUpper + OrdinaryAccessWithoutIndication + Decode(burstAirtimeSeconds);

    private static double Decode(double burstAirtimeSeconds) => PeerDecodeFactor * Math.Max(0, burstAirtimeSeconds);

    /// <summary>
    /// The Raspberry Pi 4 receive time per second of airtime for <paramref name="format"/>, 1.5 times the slowest measured with four bursts at once and streaming receive on (0.8.0; the assumption is <see cref="PeerDecodeFactor"/>'s): 0.21 at the slowest format
    /// (its 20-symbol first contact took at worst 0.140; a 252-symbol low-rate burst 0.026), 0.83 at format 20, 1.40 at format 27 and 1.23 at the densest, format 31; linear in the format's rate between them and 1.40 above 31.
    /// It carries a measured excess from the burst it answered to the current burst; it is not the floor, which is the 1.2 constants.
    /// </summary>
    internal static double DecodeFactor(int format)
    {
        double rate = StandardFormats.Rate(format);
        if (rate <= DecodePoints[0].Rate)
        {
            return DecodePoints[0].Factor;
        }

        for (int i = 1; i < DecodePoints.Length; i++)
        {
            if (rate <= DecodePoints[i].Rate)
            {
                double t = (rate - DecodePoints[i - 1].Rate) / (DecodePoints[i].Rate - DecodePoints[i - 1].Rate);
                return DecodePoints[i - 1].Factor + (t * (DecodePoints[i].Factor - DecodePoints[i - 1].Factor));
            }
        }

        return PeerDecodeFactor;
    }

    /// <summary>The decode of a burst of <paramref name="airtimeSeconds"/> at <paramref name="format"/>, seconds, from the per-format measured factor.</summary>
    internal static double DecodeSeconds(int format, double airtimeSeconds) => DecodeFactor(format) * Math.Max(0, airtimeSeconds);

    /// <summary>The decode of a burst of <paramref name="airtimeSeconds"/> at <paramref name="format"/>, seconds, as measured on a loaded Raspberry Pi 4: <see cref="DecodeSeconds"/> without its margin of 1.5.</summary>
    /// <remarks>For how long the channel is kept for an answer. A host's retry timer wants the margin; here it would be dead air on every turn that goes unanswered.</remarks>
    internal static double MeasuredDecodeSeconds(int format, double airtimeSeconds) => DecodeSeconds(format, airtimeSeconds) / 1.5;

    private static readonly (double Rate, double Factor)[] DecodePoints =
    [
        (StandardFormats.Rate(StandardFormats.FirstContact), 0.21),
        (StandardFormats.Rate(20), 0.83),
        (StandardFormats.Rate(27), 1.40),
        (StandardFormats.Rate(31), 1.23),
    ];
}
