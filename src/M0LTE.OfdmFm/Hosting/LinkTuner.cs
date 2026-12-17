namespace M0LTE.OfdmFm.Hosting;

/// <summary>What the modem says about the link to a peer, as <see cref="LinkStateEvent"/> gives it, in the terms the tuner needs.</summary>
/// <param name="Located">The station knows where the peer's address lives. Until it does, the link is at first contact.</param>
/// <param name="OutBitsPerSecond">The rate the station sends to the peer at, or null if not known.</param>
/// <param name="BackBitsPerSecond">The rate the station has told the peer it can send back at, or null if not told yet.</param>
/// <param name="BurstRoomBytes">The bytes one burst to the peer carries within the station's airtime ceiling, at the format in use.</param>
/// <param name="ReplyWaitUpperSeconds">The upper reply wait for a full burst at the format in use, or null when the peer is not located.</param>
public readonly record struct LinkView(
    bool Located,
    double? OutBitsPerSecond,
    double? BackBitsPerSecond,
    int BurstRoomBytes,
    double? ReplyWaitUpperSeconds)
{
    /// <summary>The view a <see cref="LinkStateEvent"/> gives.</summary>
    public static LinkView From(LinkStateEvent link)
    {
        return new LinkView(
            link.Located,
            link.RateBitsPerSecond,
            link.RecommendedRateBitsPerSecond,
            link.BurstRoom,
            link.ReplyWaitUpperSeconds);
    }
}

/// <summary>The window and the acknowledgement timer to give a link.</summary>
/// <param name="K">Frames in flight, at least 1 and at most <see cref="LinkTuner.MostFrames"/>.</param>
/// <param name="T1V">The acknowledgement timer.</param>
public readonly record struct Tuning(int K, TimeSpan T1V);

/// <summary>
/// Sets the AX.25 window (K) and the acknowledgement timer (T1V) of a link from what the modem says about it. Pure: the numbers and nothing else.
/// </summary>
/// <remarks>
/// <para><b>K.</b> As many frames as one burst to the peer carries: the modem's <see cref="LinkStateEvent.BurstRoom"/>, which is the bytes a burst packs after its prelude and items, divided by a frame
/// (the host frame size plus the two-byte datagram length the room already leaves for). At least 1, at most <see cref="MostFrames"/>, and the stack clamps it again to modulus - 1 (127 for
/// mod-128 links). At first contact the room carries one frame; at the top rate it is the cap.</para>
/// <para><b>T1V.</b> The timer starts when our burst has left and covers the whole turn: the upper reply wait for the first sample of the peer's reply, the airtime of a full reply burst at the rate back
/// (lead-in, opening and payload; at least the station's 2.5 s ceiling, or one long frame at a slow rate) and our decode of that reply burst. The peer's channel occupancy is not in it: the host's AX.25 transport holds T1 while the
/// channel is busy or a burst is being decoded (packet.net's <c>ILinkAdvisor</c>). The reply wait assumes the peer's stack acknowledges within about 1 s (packet.net's T2); a longer T2, such as the Linux kernel AX.25's
/// 3 s, is not covered. Until the link is located and a rate is known each way it is <see cref="FirstContactT1"/>: a cold exchange holds two identifications. <see cref="LinkTunerMemory"/> keeps the figures of a peer the modem has since forgotten and gives a shorter timer for a reconnect to it.</para>
/// </remarks>
public static class LinkTuner
{
    /// <summary>The most frames a window may hold. The stack's modulus clamp is higher (127 for mod 128).</summary>
    public const int MostFrames = 32;

    /// <summary>The most audio one burst carries: the station's 2.5 s ceiling, lead-in and opening included.</summary>
    public static readonly TimeSpan BurstCeiling = TimeSpan.FromSeconds(2.5);

    /// <summary>The lead-in and opening of a burst, from the library's figures: 88 ms of lead and the slowest opening.</summary>
    public static readonly TimeSpan BurstOverhead = TimeSpan.FromSeconds(0.5);

    /// <summary>The timer before the link is located and both rates are known.</summary>
    public static readonly TimeSpan FirstContactT1 = TimeSpan.FromSeconds(30);

    /// <summary>The tuning for a <see cref="LinkStateEvent"/>.</summary>
    /// <param name="link">What the modem says about the link.</param>
    /// <param name="frameBytes">One host frame as handed to the modem, in bytes: for AX.25, the paclen plus the longest header. At least 1. The two-byte datagram length is added by the tuner.</param>
    public static Tuning Compute(LinkStateEvent link, int frameBytes) => Compute(LinkView.From(link), frameBytes);

    /// <summary>The tuning for what the modem says about a link.</summary>
    /// <param name="link">What the modem says about the link.</param>
    /// <param name="frameBytes">One host frame as handed to the modem, in bytes. At least 1. The two-byte datagram length is added by the tuner.</param>
    public static Tuning Compute(LinkView link, int frameBytes)
    {
        CheckFrameBytes(frameBytes);

        if (!HasFigures(link))
        {
            return new Tuning(1, FirstContactT1);
        }

        int k = Math.Clamp(link.BurstRoomBytes / (frameBytes + 2), 1, MostFrames);
        return new Tuning(k, Timer(link.ReplyWaitUpperSeconds!.Value, link.BackBitsPerSecond!.Value, frameBytes));
    }

    /// <summary>True when the link is located and both rates and the reply wait are known: the figures the tuning is derived from.</summary>
    internal static bool HasFigures(LinkView link) =>
        link.Located
        && link.OutBitsPerSecond is > 0
        && link.BackBitsPerSecond is > 0
        && link.ReplyWaitUpperSeconds is > 0;

    /// <summary>The timer for a burst that has just gone: its upper reply wait, a full reply burst at the rate back and our decode of it.</summary>
    /// <param name="replyWaitUpperSeconds">The burst's <see cref="TransmittedEvent.ReplyWaitUpperSeconds"/>, which already includes the neighbour's decode of it.</param>
    /// <param name="backBitsPerSecond">The rate the neighbour sends back at. Refused when not known: a timer for an unknown back rate would cover the wrong burst.</param>
    /// <param name="frameBytes">One host frame as handed to the modem, in bytes. At least 1. The two-byte datagram length is added by the tuner.</param>
    public static TimeSpan Timer(double replyWaitUpperSeconds, double? backBitsPerSecond, int frameBytes)
    {
        CheckFrameBytes(frameBytes);

        if (backBitsPerSecond is not > 0)
        {
            throw new ArgumentOutOfRangeException(nameof(backBitsPerSecond), "the rate back is not known, so the reply burst's airtime is not either");
        }

        double backRate = backBitsPerSecond.Value;

        // A full burst is the station's ceiling, or one long frame that goes whole at a slow rate; the lead-in and opening are the library's.
        double fullBurst = Math.Max(BurstCeiling.TotalSeconds, ((frameBytes + 2) * 8 / backRate) + BurstOverhead.TotalSeconds);

        // Our own decode of the reply burst is the same measured Pi 4 figure the library's reply wait uses.
        double ourDecode = ReplyWait.PeerDecodeFactor * fullBurst;
        return TimeSpan.FromSeconds(Math.Max(0, replyWaitUpperSeconds) + fullBurst + ourDecode);
    }

    private static void CheckFrameBytes(int frameBytes)
    {
        if (frameBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(frameBytes), "a host frame is at least one byte");
        }
    }
}
