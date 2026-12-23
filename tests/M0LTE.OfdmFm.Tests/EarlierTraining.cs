using System.IO.Compression;
using System.Text.Json;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The training table as it was before #165, for audio recorded from radios then: those recordings are evidence and cannot be made again
/// without the radios. A test that plays one back reads this table for as long as it holds what <see cref="Use"/> returns. The table's file
/// is the earlier resource unchanged.
/// </summary>
internal static class EarlierTraining
{
    public static IDisposable Use() =>
        TrainingSymbols.UseForRecordings(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "link-training-before-165.txt")));

    /// <summary>The tracked receiver's case 22 as the prototype made it with the earlier table: its capture, header and start only.</summary>
    public static TrackedCase DriftCase()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Vectors");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "drift-case-before-165.json")));
        JsonElement e = doc.RootElement;
        using var file = File.OpenRead(Path.Combine(dir, "drift-case-before-165.bin.gz"));
        using var unzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        unzip.CopyTo(bytes);
        var capture = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes.ToArray(), 0, capture, 0, capture.Length * 4);
        int Field(string name) => e.GetProperty(name).GetInt32();
        return new TrackedCase
        {
            Name = e.GetProperty("from").GetString()!,
            Capture = capture,
            Start = Field("start"),
            Header = BurstHeader.Data(Field("sender"), Field("destination"), Field("format"), Field("payload_symbols"), Field("burst")),
            HeaderBits = LinkVectorFile.Bits(e.GetProperty("header_bits").GetString()!, BurstHeaderCodec.HeaderBits),
        };
    }
}
