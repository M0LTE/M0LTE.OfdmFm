using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The trace's "signal" figure (the mean over the carriers of the received quality, in dB) for bursts with no channel noise and with a
/// little, over many contents: how much it moves with content alone (#165). Writes <c>signal-read.csv</c>. Set SM_SIGNAL_READ=1.
/// </summary>
public class SignalReadLab
{
    [Fact]
    public void Read()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_SIGNAL_READ") != "1", "set SM_SIGNAL_READ=1");
        var lines = new List<string> { "kind,noiseRms,bursts,meanDb,minDb,maxDb" };
        foreach (string kind in new[] { "identification", "data" })
        {
            foreach (double noise in new[] { 0.0, 0.001, 0.01 })
            {
                var db = new List<double>();
                for (int n = 0; n < 128; n++)
                {
                    int format = StandardFormats.FirstContact;
                    int symbols = 8 + (4 * (n % 3));
                    int sender = 1 + (n % 62);
                    BurstHeader header = kind == "data"
                        ? BurstHeader.Data(sender, 1 + ((n * 7) % 62), format, symbols, n % 16)
                        : BurstHeader.Identification(sender, format, symbols, n % 16);
                    var renderer = new BurstRenderer();
                    var audio = new float[renderer.SamplesFor(format, symbols) + 4224];
                    var packed = new byte[4096];
                    int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(TestBurst.Datagram(n, 6))], packed);
                    renderer.RenderData(header, packed.AsSpan(0, Math.Min(length, PayloadCodec.Capacity(format, symbols))), audio);
                    if (noise > 0)
                    {
                        new FmNoise(300 + n, noise).AddTo(audio);
                    }

                    var bits = new byte[BurstHeaderCodec.HeaderBits];
                    BurstHeaderCodec.Write(header, bits);
                    var receiver = new PayloadReceiver();
                    var room = new byte[PayloadReceiver.PayloadRoom(header)];
                    receiver.Receive(audio, BurstRenderer.DefaultLeadSamples, header, bits, room);
                    ReadOnlySpan<double> q = receiver.Quality;
                    double sum = 0;
                    int carriers = StandardFormats.Describe(format).Carriers;
                    for (int c = 0; c < carriers; c++)
                    {
                        sum += 10 * Math.Log10(Math.Max(q[c], 1e-12));
                    }

                    db.Add(sum / carriers);
                }

                lines.Add(FormattableString.Invariant($"{kind},{noise},{db.Count},{db.Average():F1},{db.Min():F1},{db.Max():F1}"));
            }
        }

        File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("OUT") ?? ".", "signal-read.csv"), lines);
        foreach (string line in lines)
        {
            Hostile.Say("SIGNAL " + line);
        }
    }
}
