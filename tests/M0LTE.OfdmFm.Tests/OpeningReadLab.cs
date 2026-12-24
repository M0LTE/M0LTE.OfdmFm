using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// What the receiver reads from an opening alone (#165): the mean over the opening's tones of the quality figure, at each format's drive, over
/// levels, 64 bursts a point. Run on a build with each training table to compare. Writes <c>read.csv</c>. Set SM_OPENING_READ=1.
/// </summary>
public class OpeningReadLab
{
    [Fact]
    public void Read()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_OPENING_READ") != "1", "set SM_OPENING_READ=1 to read the openings");
        var lines = new List<string>();
        foreach (int format in new[] { 192, 128, 0, 220, 156, 31 }.Select(FirstList.Old))
        {
            foreach (double level in new[] { -6.0, 4, 14, 24, 40, 60, 200 })
            {
                var db = new List<double>();
                for (int n = 0; n < 64; n++)
                {
                    var renderer = new BurstRenderer();
                    int symbols = 8;
                    var header = BurstHeader.Data(1 + (n % 60), 1 + ((n * 7) % 60), format, symbols, n % 16);
                    var audio = new float[renderer.SamplesFor(format, symbols) + 4224];
                    var packed = new byte[4096];
                    int length = Math.Min(PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(TestBurst.Datagram(n, 8))], packed), PayloadCodec.Capacity(format, symbols));
                    renderer.RenderData(header, packed.AsSpan(0, length), audio);
                    if (level < 100)
                    {
                        new FmNoise(500 + n, 0.004 * Math.Pow(10, (60.36 - level) / 20)).AddTo(audio);
                    }

                    var bits = new byte[BurstHeaderCodec.HeaderBits];
                    BurstHeaderCodec.Write(header, bits);
                    var q = new double[333];
                    new OpeningMeasurer().MeasureOpening(audio, BurstRenderer.DefaultLeadSamples, header, bits, q);
                    int tones = HeaderReader.OpeningCarriers(StandardFormats.Describe(format).Opening);
                    db.Add(q.Take(tones).Average(v => 10 * Math.Log10(Math.Max(v, 1e-12))));
                }

                lines.Add(FormattableString.Invariant($"{format},{level},{db.Average():F2},{db.Min():F2},{db.Max():F2}"));
            }
        }

        File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("OUT") ?? ".", "read.csv"), lines);
    }
}
