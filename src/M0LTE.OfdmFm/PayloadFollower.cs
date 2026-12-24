namespace M0LTE.OfdmFm;

/// <summary>What follows the timing of a BPSK or QPSK payload. Denser ones are always followed as the prototype does.</summary>
internal enum PayloadFollower
{
    /// <summary>The bank of clock filters, the burst choosing between them.</summary>
    Bank,

    /// <summary>The steadiest of the bank alone.</summary>
    Steady,

    /// <summary>The prototype's follower.</summary>
    Old,
}
