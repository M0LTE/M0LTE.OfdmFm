using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A far sample clock that moves the ladder past its reach is recovered by the tracked receiver's second attempt, which runs only when the first fails its check. The fine track must leave that working:
/// the dense format on two clocks the second attempt is needed for, at a level well over the format's threshold, decodes on every noise seed 1 to 8, and the second attempt runs on some of them.
/// </summary>
public class DriftRecoveryTests
{
    [Theory]
    [InlineData(250.0, 400.0)]
    [InlineData(500.0, 40.0)]
    public void A_Far_Drifting_Clock_Is_Recovered_At_Every_Seed(double ppm, double driftPpmPerSecond)
    {
        const int Format = 27;
        const int Symbols = 52;
        int room = Math.Min(1200, PayloadCodec.Capacity(Format, Symbols) - PayloadCodec.AddressBlockSize(1, false) - 4);
        TestBurst burst = TestBurst.Data(1, 0, Format, [TestBurst.Datagram(7, room)], symbols: Symbols);
        var headerBits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(burst.Header, headerBits);
        var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
        var receiver = new TrackedReceiver();
        int recovered = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            float[] capture = TrackedReceiverBenchmark.Impair(burst, ppm, driftPpmPerSecond, 40, seed);
            PayloadReceiveResult r = receiver.Receive(capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, headerBits, payload);
            r.CheckPassed.Should().BeTrue($"seed {seed}");
            if (receiver.SymbolPasses > TrackedReceiver.MaxSymbolPasses)
            {
                recovered++;
            }
        }

        recovered.Should().BeGreaterThan(0, "the second attempt runs on this clock");
    }
}
