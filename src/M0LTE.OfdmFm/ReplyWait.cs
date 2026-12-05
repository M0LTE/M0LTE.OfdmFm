namespace M0LTE.OfdmFm;

/// <summary>
/// The reply wait for a burst this station sent: from its last sample to the first sample of the neighbour's reply. The fixed part is the answer turn, the notice time, the lead-in and detector frame and the ordinary
/// access wait if the reply misses the first slot; the part that depends on the burst is the neighbour's decode of its payload, which a slow host takes up to <see cref="PeerDecodeFactor"/> times the burst's airtime to do.
/// </summary>
/// <remarks>
/// <para>The figures are for the host's retry timer (FRACK / T1), which starts when the burst has left. A report reply is made from the burst's header, before the payload is decoded, and starts earlier; a host's
/// acknowledgement waits for the payload, which is why the decode term is there and why the upper figure grows with the burst the host actually sent. The decode factor is the same Raspberry Pi 4 figure the
/// answer wait uses (one and a half times a dense burst's airtime, about 3.7 s for 2.4 s), rounded up to 1.55.</para>
/// <para>The figure does not count time the channel is busy: a link layer that suspends its timer while the channel is busy (AX.25's PH-BUSY) subtracts that itself. The upper figure is never below the typical.</para>
/// </remarks>
public static class ReplyWait
{
    /// <summary>How many seconds a slow host takes to decode a second of burst audio. The Raspberry Pi 4 figure: up to about 1.55 times a dense burst's airtime.</summary>
    public const double PeerDecodeFactor = 1.55;

    /// <summary>The answer turn: a station just spoken to answers without the random wait within this time of the burst, seconds.</summary>
    private const double AnswerWindow = ChannelAccess.AnswerWindow / (double)BurstRenderer.SampleRate;

    /// <summary>The time to notice a carrier with a host's carrier indication, seconds.</summary>
    private const double ExternalNotice = ChannelAccess.ExternalNotice / (double)BurstRenderer.SampleRate;

    /// <summary>The renderer's lead-in plus one detector frame: the shortest a first-slot reply can take to be read, seconds.</summary>
    private const double LeadInAndDetectorFrame = (BurstRenderer.DefaultLeadSamples + StreamingBurstDetector.Hop) / (double)BurstRenderer.SampleRate;

    /// <summary>The host's longest lead plus the slowest opening's detection latency, which already contains the lead-in and one detector frame, seconds.</summary>
    private static readonly double NoticeWithoutIndication = (ChannelAccess.MaxHostLead + ChannelAccess.DetectionLatency) / (double)BurstRenderer.SampleRate;

    /// <summary>The ordinary access wait with a carrier indication: the clear time and the longest drawn slot, seconds.</summary>
    private static readonly double OrdinaryAccessWithIndication =
        (ChannelAccess.OrdinaryClear + ((ChannelAccess.SlotsWithCarrierIndication - 1) * ChannelAccess.ExternalNotice)) / (double)BurstRenderer.SampleRate;

    /// <summary>The ordinary access wait with no carrier indication: the clear time and the longest drawn slot, seconds.</summary>
    private static readonly double OrdinaryAccessWithoutIndication =
        (ChannelAccess.OrdinaryClear + ((ChannelAccess.SlotsWithDetectionOnly - 1) * ChannelAccess.DetectionLatency)) / (double)BurstRenderer.SampleRate;

    /// <summary>The typical reply wait for a burst of <paramref name="burstAirtimeSeconds"/>: a first-slot reply with a carrier indication, or an ordinary reply that missed the turn.</summary>
    public static double Typical(double burstAirtimeSeconds) =>
        AnswerWindow + ExternalNotice + LeadInAndDetectorFrame + OrdinaryAccessWithIndication + Decode(burstAirtimeSeconds);

    /// <summary>The upper reply wait for a burst of <paramref name="burstAirtimeSeconds"/>: the same with no carrier indication. Never below the typical figure.</summary>
    public static double Upper(double burstAirtimeSeconds) =>
        AnswerWindow + NoticeWithoutIndication + OrdinaryAccessWithoutIndication + Decode(burstAirtimeSeconds);

    private static double Decode(double burstAirtimeSeconds) => PeerDecodeFactor * Math.Max(0, burstAirtimeSeconds);
}
