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
/// <para><see cref="Typical"/> and <see cref="Upper"/> use the worst-case <see cref="PeerDecodeFactor"/> and are the 1.2 constants. The station uses <see cref="Constants"/>, the same fixed part with a per-format decode estimate, so a slow
/// burst's estimate is what a slow format measured rather than the densest one's. Until a neighbour's turn-round has been measured the station's figure is <see cref="Constants"/> for the burst actually sent. Afterwards it is the median and high
/// of the recent measured turn-rounds' excess over the decode estimate of the burst each answered, plus this burst's estimate, and never below <see cref="Constants"/> for this burst: a peer that takes longer to answer than the fixed part allows
/// (AX.25's T2 above the answer turn, or an access wait longer than the ordinary one) is covered by what it actually did, and a retry before the answer only lengthens the gap, never shortens it. The figure does not count time the channel is busy:
/// a link layer that suspends its timer while the channel is busy (AX.25's PH-BUSY) subtracts that itself, and the measurement already has; until story 2.4 the host's timer does not, so a third station's time is in the host's wait but not in the figure.</para>
/// </remarks>
public static class ReplyWait
{
    /// <summary>
    /// How many seconds a Raspberry Pi 4 takes to decode a second of burst audio, measured from the burst's end to the last payload sample: 3181 ms for a 2.376 s burst,
    /// the densest standard format (31), from the Pi 4 table in M0LTE.OfdmFm#71. The other measured cases are 1.126 (format 27), 0.654 (format 20), 0.088 (first
    /// contact) and 0.267 (252 symbols at a low rate); 1.339 is the worst of them.
    /// </summary>
    public const double PeerDecodeFactor = 1.339;

    /// <summary>The answer turn: a station just spoken to answers without the random wait within this time of the burst, seconds.</summary>
    private const double AnswerWindow = ChannelAccess.AnswerWindow / (double)BurstRenderer.SampleRate;

    /// <summary>The time to notice a carrier with a host's carrier indication, seconds.</summary>
    private const double ExternalNotice = ChannelAccess.ExternalNotice / (double)BurstRenderer.SampleRate;

    /// <summary>The renderer's lead-in plus one detector frame: the shortest a first-slot reply can take to be read, seconds.</summary>
    private const double LeadInAndDetectorFrame = (BurstRenderer.DefaultLeadSamples + StreamingBurstDetector.Hop) / (double)BurstRenderer.SampleRate;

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
    /// The measured Raspberry Pi 4 receive time per second of airtime for <paramref name="format"/>, from the cases M0LTE.OfdmFm#71 measured: 0.267 for a 252-symbol burst at a low rate, 0.654 at format 20, 1.126 at format 27 and 1.339 at
    /// the densest, format 31; linear in the format's rate between them and 1.339 above 31. A short first-contact burst measured 0.088, but a full slow burst measured 0.267 and the floor uses the slower figure, which is conservative.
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

    /// <summary>
    /// The 1.2 constants for a burst of <paramref name="airtimeSeconds"/> at <paramref name="format"/>, with the per-format decode estimate rather than the worst-case <see cref="PeerDecodeFactor"/>: the fixed part plus the decode. The station's
    /// measured figure is never below these for the burst actually sent, and the measured turn-round adds its excess over the decode estimate of the burst it answered.
    /// </summary>
    internal static (double Typical, double Upper) Constants(int format, double airtimeSeconds)
    {
        double decode = DecodeSeconds(format, airtimeSeconds);
        return (HeaderTypical + decode, HeaderUpper + OrdinaryAccessWithoutIndication + decode);
    }

    private static readonly (double Rate, double Factor)[] DecodePoints =
    [
        (StandardFormats.Rate(StandardFormats.FirstContact), 0.267),
        (StandardFormats.Rate(20), 0.654),
        (StandardFormats.Rate(27), 1.126),
        (StandardFormats.Rate(31), 1.339),
    ];
}
