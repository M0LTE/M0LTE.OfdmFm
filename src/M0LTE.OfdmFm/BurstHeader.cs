namespace M0LTE.OfdmFm;

/// <summary>What a burst is: the header's 3-bit type. Values 4 to 7 are spare and read back as whatever number was sent.</summary>
public enum BurstKind
{
    /// <summary>A burst with a payload.</summary>
    Data = 0,

    /// <summary>A header with no payload: the format the sender recommends to the destination, and whether the destination's last burst failed.</summary>
    Report = 1,

    /// <summary>A burst to everyone that carries the sender's callsign and capability word, laid out as a data burst.</summary>
    Identification = 2,

    /// <summary>A sounding: an ordinary opening and header, then the stepped tone and multitone of <see cref="Sounding"/>, addressed to one neighbour that measures them. The header's burst number is the number of ladder steps; its payload-symbol field is the tone's length rounded up to a whole number of four symbols, so a station that does not know type 3 holds the channel long enough; its format names the opening and is the first-contact format.</summary>
    Sounding = 3,
}

/// <summary>
/// The fields of a burst header, version 1 of <c>docs/adaptation-protocol.md</c>.
/// </summary>
/// <param name="Version">1 for this protocol. Anything else is read back with this field and the others zero (see <see cref="BurstHeaderCodec.TryRead"/>). Version 0 was the 51-bit header with an 8-bit format; it is not sent or read on the air.</param>
/// <param name="Kind">The burst type.</param>
/// <param name="Sender">The sending station, 0 to 63.</param>
/// <param name="Destination">The station it is for, 0 to 63; 0 means everyone.</param>
/// <param name="Format">The standard format of the payload (see <see cref="StandardFormats"/>). In a report: the format recommended to the destination.</param>
/// <param name="PayloadSymbols">Payload symbols, a multiple of four from 0 to 252. In a report: 0.</param>
/// <param name="BurstNumber">0 to 15; a data burst's count, which seeds the payload scrambler. In a report: bit 3 when "failed", bit 2 when "report wanted" (a query), bit 1 when a failure is "not held" against the path, and bit 0 spare.</param>
public readonly record struct BurstHeader(int Version, BurstKind Kind, int Sender, int Destination, int Format, int PayloadSymbols, int BurstNumber)
{
    /// <summary>Whether a probe follows the burst's last symbol: six known symbols on the tones the sender may use, which a receiver measures the path with (see <c>docs/adaptation-protocol.md</c>). Never set on a sounding.</summary>
    public bool ProbeFollows { get; init; }

    /// <summary>The report's "failed" flag: the top bit of the burst-number field. Meaningful for a report only.</summary>
    public bool Failed => (BurstNumber & 8) != 0;

    /// <summary>The report header's query bit: a spare bit in the burst-number field, next to "failed". A report with it set asks the destination for a report.</summary>
    internal const int ReportWantedBit = 4;

    /// <summary>The report header's "not held" bit: the other spare bit beside "failed". A failed report with it set says the failure was not held against the path.</summary>
    internal const int NotHeldBit = 2;

    /// <summary>Whether this report asks the destination for a report (the query bit). An older receiver ignores the bit, so a query is harmless to it.</summary>
    internal bool ReportWanted => (BurstNumber & ReportWantedBit) != 0;

    /// <summary>Whether this failed report says the failure is not held against the path. An older receiver ignores the bit and holds the failure, as it did before.</summary>
    internal bool NotHeld => (BurstNumber & NotHeldBit) != 0;

    /// <summary>The format a report recommends; the same field as <see cref="Format"/>.</summary>
    public int RecommendedFormat => Format;

    /// <summary>The version this code sends and reads.</summary>
    public const int CurrentVersion = 1;

    /// <summary>True for version 1, the only one this code understands.</summary>
    public bool IsKnownVersion => Version == CurrentVersion;

    /// <summary>A version 1 data burst.</summary>
    public static BurstHeader Data(int sender, int destination, int format, int payloadSymbols, int burstNumber) =>
        new(CurrentVersion, BurstKind.Data, sender, destination, format, payloadSymbols, burstNumber);

    /// <summary>A version 1 identification burst from <paramref name="sender"/>: addressed to everyone (destination 0), laid out as a data burst, its payload the callsign and capability word (see <see cref="PayloadCodec.PackIdentification"/>).</summary>
    public static BurstHeader Identification(int sender, int format, int payloadSymbols, int burstNumber) =>
        new(CurrentVersion, BurstKind.Identification, sender, 0, format, payloadSymbols, burstNumber);

    /// <summary>A sounding from <paramref name="sender"/> to one neighbour: <paramref name="steps"/> ladder steps (1 to 7) in the burst-number field, at the first-contact format and opening.</summary>
    /// <remarks>
    /// The payload-symbol field is not zero: it is the tone's length rounded up to a whole number of four symbols'
    /// worth, so that a station which does not know burst type 3 holds the channel for at least as long as the tone
    /// lasts, as it must for any burst it cannot read. A station that knows the type uses the step count instead.
    /// </remarks>
    public static BurstHeader SoundingBurst(int sender, int destination, int steps)
    {
        Sounding.ValidateSteps(steps);
        int toneSymbols = (Sounding.ToneSamples(steps) + BurstRenderer.SymbolSamples - 1) / BurstRenderer.SymbolSamples;
        int payloadSymbols = ((toneSymbols + 3) / 4) * 4;
        return new BurstHeader(CurrentVersion, BurstKind.Sounding, sender, destination, StandardFormats.FirstContact, payloadSymbols, steps);
    }

    /// <summary>A report from <paramref name="sender"/> to <paramref name="destination"/>: the recommended format, no payload, the failed flag and, when it failed, whether the failure is not held against the path.</summary>
    public static BurstHeader Report(int sender, int destination, int recommendedFormat, bool failed, bool notHeld = false) =>
        new(CurrentVersion, BurstKind.Report, sender, destination, recommendedFormat, 0, failed ? (8 | (notHeld ? NotHeldBit : 0)) : 0);

    /// <summary>A version 1 query: a report header from <paramref name="sender"/> to <paramref name="destination"/> that asks for a report, carrying the recommended format.</summary>
    internal static BurstHeader Query(int sender, int destination, int recommendedFormat) =>
        new(CurrentVersion, BurstKind.Report, sender, destination, recommendedFormat, 0, ReportWantedBit);
}
