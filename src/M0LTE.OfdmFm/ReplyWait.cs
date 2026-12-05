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
/// <para>The constants above are what a station uses until it has measured the neighbour's turn-round. Afterwards the reply wait is the median and high of the recent measured gaps from this station's burst end to the
/// first sample of the reply, with time other stations held the channel taken out, and never below the fixed constants <see cref="Typical"/>(0) and <see cref="Upper"/>(0), 1.607 and 3.905 s: a peer that takes longer
/// to answer than these constants allow (AX.25's T2 above the answer turn, or a slow format's decode below the worst-case <see cref="PeerDecodeFactor"/>) is covered by what it actually did, not by the estimate. The
/// figure does not count time the channel is busy: a link layer that suspends its timer while the channel is busy (AX.25's PH-BUSY) subtracts that itself, and the measurement already has.</para>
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
}
