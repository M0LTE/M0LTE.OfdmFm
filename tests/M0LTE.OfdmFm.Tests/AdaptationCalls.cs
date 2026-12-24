using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The rules' calls as the station makes them, with what a test does not care about left out.</summary>
internal static class AdaptationCalls
{
    /// <summary>
    /// A data burst heard, by the station's path to the rules. The public <see cref="LinkAdaptation.HeardData"/> is the prototype's: it chooses only among the first list's 256 formats and knows neither what the decoder needs nor the
    /// rules for finer steps.
    /// </summary>
    public static LinkReport? HeardDecodedAs(this LinkAdaptation station, int sender, int dest, int format, bool decoded, double[] quality, double now, double? footingDb = null, LossClass? loss = null) =>
        station.HeardDataClassified(sender, dest, format, decoded, quality, now, footingDb, false, null, null, loss ?? (decoded ? LossClass.Decoded : LossClass.TooAmbitious));
}
