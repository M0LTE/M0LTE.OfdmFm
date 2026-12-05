namespace M0LTE.OfdmFm;

/// <summary>
/// The low twelve bits of a station's 16-bit capability word (the top four are the standard format list's revision).
/// A flag a station does not know is ignored, and a station that has not said a word is assumed to have none.
/// </summary>
public static class CapabilityFlags
{
    /// <summary>Bit 0: the station measures soundings and can be sent one.</summary>
    public const int MeasuresSoundings = 0x0001;

    /// <summary>Bit 1: the station can send and read the tuning item (slice 3; never set by this version).</summary>
    public const int Tuning = 0x0002;

    /// <summary>
    /// Bit 2: the station detects and reads the payload-band openings of #991, where a burst's training and header
    /// occupy the payload's own band and nothing above it. A burst with such an opening is sent only to a station that
    /// has said it has this; everyone else gets the older opening.
    /// </summary>
    public const int PayloadBandOpening = 0x0004;
}
