namespace M0LTE.OfdmFm;

// The events of the station that are not part of the host interface (docs/station-design.md B):
// the audio side, diagnostics and the modem's own bursts. Plain immutable values. Times are on
// the sample clock, in seconds, unless a name says otherwise.

/// <summary>How busy the channel has been over the last minute and the last ten minutes, on the station's clock.</summary>
/// <param name="TimeSeconds">The station's clock when the figures were taken, seconds.</param>
/// <param name="LastMinute">The share of the last minute, split three ways.</param>
/// <param name="LastTenMinutes">The share of the last ten minutes, split three ways.</param>
public readonly record struct ChannelOccupancySnapshot(double TimeSeconds, ChannelOccupancyShare LastMinute, ChannelOccupancyShare LastTenMinutes);

/// <summary>How long one sender's carrier was up before the first training symbol of its bursts, as this station's receiver saw it: the lead the sender gave its key-up.</summary>
/// <param name="FromKey">The key of an address the sender is known by (the lowest when it has several), or 0 when none is known.</param>
/// <param name="Measured">Bursts from it whose lead was measured.</param>
/// <param name="Unmeasured">Bursts from it that were decoded and not measured: the station did not see the start of the carrier they began in, or the edge was too far from the burst to be its own.</param>
/// <param name="MinimumMilliseconds">The smallest lead measured, milliseconds, or 0 when nothing was measured.</param>
/// <param name="MedianMilliseconds">The middle lead measured, milliseconds, or 0 when nothing was measured.</param>
/// <param name="MaximumMilliseconds">The largest lead measured, milliseconds, or 0 when nothing was measured.</param>
public readonly record struct SenderKeyUp(uint FromKey, int Measured, int Unmeasured, double MinimumMilliseconds, double MedianMilliseconds, double MaximumMilliseconds);

/// <summary>The station put a burst on air that the host did not ask for.</summary>
/// <param name="Kind">What kind.</param>
/// <param name="Format">The format it went at.</param>
public readonly record struct ModemSentEvent(ModemSentKind Kind, int Format);

/// <summary>An identification burst from another station was decoded: it says it is that callsign. The callsign names nothing the host uses.</summary>
/// <param name="Callsign">The callsign it sent, as it sent it.</param>
/// <param name="Capability">The capability word it sent.</param>
public readonly record struct IdentifiedEvent(string Callsign, int Capability);

/// <summary>The identification interval has run out on the sample clock.</summary>
/// <param name="Seconds">The sample clock when it came due.</param>
public readonly record struct IdentificationDueEvent(double Seconds);

/// <summary>
/// The station asks the audio layer to transmit: these samples, starting at receive-sample <paramref name="EarliestSample"/> or as soon after as it can.
/// The audio layer answers with <see cref="Station.TransmitStarted"/> and <see cref="Station.TransmitEnded"/>, or the station withdraws the request.
/// </summary>
/// <param name="Id">The request's id, unique within the station.</param>
/// <param name="Samples">The 48 kHz samples to play. Valid until the request ends or is withdrawn.</param>
/// <param name="EarliestSample">The earliest receive-sample index at which to start.</param>
public readonly record struct TransmitRequestEvent(long Id, ReadOnlyMemory<float> Samples, long EarliestSample)
{
    /// <summary>
    /// True when this request is the station's identification burst. A host can tell which request is the identification when it raises an event about one; the request carries only the burst, because
    /// there is no Morse tail. A host that sends audible Morse under its own licence policy sends it as a transmission of its own, timed from this one.
    /// A report can be asked for after <see cref="Station.IdentificationDue"/> is raised and before the identification, so the order of requests does not say which one it is.
    /// </summary>
    public bool Identification { get; init; }
}

/// <summary>The station withdraws a request that has not been keyed. The audio layer may already have started it; it then reports the start as usual.</summary>
/// <param name="Id">The request's id.</param>
public readonly record struct WithdrawRequestEvent(long Id);
