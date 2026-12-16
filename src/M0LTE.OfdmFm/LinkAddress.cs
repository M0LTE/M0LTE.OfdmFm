namespace M0LTE.OfdmFm;

/// <summary>What kind of burst the station sent that the host did not ask for.</summary>
public enum ModemSentKind
{
    /// <summary>A lone report.</summary>
    Report = 0,

    /// <summary>An identification burst.</summary>
    Identification = 1,

    /// <summary>An announcement: a data burst with no datagrams that tells the stations hearing it where an address of this station's host lives (the answer to a burst to everyone for that address).</summary>
    Announcement = 2,

    /// <summary>A Clash: an identification burst that says two stations hold one number and names the one that is to move. It does not move the identification clock.</summary>
    Clash = 3,

    /// <summary>A sounding: a stepped tone and multitone for one neighbour to measure this station's deviation, addressed to that station.</summary>
    Sounding = 4,

    /// <summary>A calibration burst: a data burst to one station carrying no datagrams, only the Calibration item (and this station's own deviation when it knows it), because nothing else was going that way.</summary>
    Calibration = 5,
}
