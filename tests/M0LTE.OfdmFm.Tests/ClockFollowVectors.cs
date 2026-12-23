using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// This library's own values for the vector cases whose payload is BPSK or QPSK (<c>Vectors/clock_follow_vectors.json</c>). The timing of those payloads is the
/// library's own, not the prototype's (<c>PayloadPass.Clock.cs</c>; M0LTE.OfdmFm#158), so what the prototype made of them (in <c>payload_receive_*</c> and
/// <c>tracked_receive_*</c>, which stay as the prototype wrote them) no longer pins the receiver there: these values do. Cases of 16-QAM and denser stay pinned to the
/// prototype exactly.
/// <para>To write the file again after a deliberate change to the clock filter, from the repository's root:
/// <c>SM_CLOCK_VECTORS_OUT=$PWD/tests/M0LTE.OfdmFm.Tests/Vectors/clock_follow_vectors.json tests/M0LTE.OfdmFm.Tests/bin/Release/net10.0/M0LTE.OfdmFm.Tests -method M0LTE.OfdmFm.Tests.ClockFollowVectorsTests.Write</c>,
/// then build again and run <see cref="ClockFollowVectorsTests"/>, which records how far the values stand from the prototype's.</para>
/// </summary>
internal static class ClockFollowVectors
{
    internal sealed record PayloadValues(bool Converged, bool Check, int Guarded, bool Sudden, byte[] Payload, double[] Delays, double[] Miss, double[] Quality, byte[] DecidedBits);

    internal sealed record TrackedValues(bool Converged, bool Check, int Passes, int SymbolPasses, byte[] Payload, double[] Curve);

    private static readonly Lazy<(Dictionary<int, PayloadValues> Payload, Dictionary<int, TrackedValues> Tracked)> Loaded = new(Load);

    /// <summary>The library's values for a case of the payload-receive vectors, by its index; null when the file has none (while it is being written).</summary>
    public static PayloadValues? Payload(int index) => Loaded.Value.Payload.GetValueOrDefault(index);

    /// <summary>The library's values for a case of the tracked-receive vectors, by its index; null when the file has none.</summary>
    public static TrackedValues? Tracked(int index) => Loaded.Value.Tracked.GetValueOrDefault(index);

    public static int PayloadCount => Loaded.Value.Payload.Count;

    public static int TrackedCount => Loaded.Value.Tracked.Count;

    private static (Dictionary<int, PayloadValues>, Dictionary<int, TrackedValues>) Load()
    {
        var payload = new Dictionary<int, PayloadValues>();
        var tracked = new Dictionary<int, TrackedValues>();
        string path = Path.Combine(AppContext.BaseDirectory, "Vectors", "clock_follow_vectors.json");
        if (!File.Exists(path))
        {
            return (payload, tracked);
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        static double[] Doubles(JsonElement e) => [.. e.EnumerateArray().Select(x => double.Parse(x.GetString()!, CultureInfo.InvariantCulture))];
        foreach (JsonElement e in doc.RootElement.GetProperty("payload").EnumerateArray())
        {
            int coded = e.GetProperty("coded_bits").GetInt32();
            payload[e.GetProperty("case").GetInt32()] = new PayloadValues(
                e.GetProperty("converged").GetBoolean(),
                e.GetProperty("check").GetBoolean(),
                e.GetProperty("guarded").GetInt32(),
                e.GetProperty("sudden").GetBoolean(),
                Convert.FromHexString(e.GetProperty("payload").GetString()!),
                Doubles(e.GetProperty("delays")),
                Doubles(e.GetProperty("miss")),
                Doubles(e.GetProperty("quality")),
                LinkVectorFile.Bits(e.GetProperty("decided").GetString()!, coded));
        }

        foreach (JsonElement e in doc.RootElement.GetProperty("tracked").EnumerateArray())
        {
            tracked[e.GetProperty("case").GetInt32()] = new TrackedValues(
                e.GetProperty("converged").GetBoolean(),
                e.GetProperty("check").GetBoolean(),
                e.GetProperty("passes").GetInt32(),
                e.GetProperty("symbol_passes").GetInt32(),
                Convert.FromHexString(e.GetProperty("payload").GetString()!),
                Doubles(e.GetProperty("curve")));
        }

        return (payload, tracked);
    }
}
