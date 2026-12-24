using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The opt-in stage timers and per-round outcome log of the receive path: they change no result they are set around, record every pass and fine round, and allocate nothing when set after a warm-up.
/// </summary>
public class ReceiveInstrumentationTests
{
    [Fact]
    public void Stage_timers_and_round_log_leave_the_receive_identical_and_fill_their_stages()
    {
        TrackedCase c = TrackedVectors.Cases.Value[18];
        c.FineRan.Should().BeTrue();
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var plain = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        PayloadReceiveResult expected = plain.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        byte[] expectedPayload = payload.ToArray();
        byte[] expectedCurve = System.Runtime.InteropServices.MemoryMarshal.AsBytes(plain.Curve).ToArray();

        var ticks = new long[(int)ReceiveStage.Count];
        var phases = new long[8];
        var rounds = new List<RoundOutcome>();
        var staged = new TrackedReceiver { Layout = PrototypeOpening.Layout, StageTicks = ticks, TrackerPhaseTicks = phases, RoundLog = rounds };
        PayloadReceiveResult actual = staged.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);

        actual.Should().Be(expected);
        payload.Should().Equal(expectedPayload);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(staged.Curve).ToArray().Should().Equal(expectedCurve);
        staged.FirstCheckStage.Should().Be(plain.FirstCheckStage);
        staged.FirstCheckStage.Should().NotBe("none");

        ticks[(int)ReceiveStage.SymbolResample].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.SymbolTransform].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.SymbolChannelNoise].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.SymbolFollow].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineReference].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineResample].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineTransform].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineFollow].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineDecode].Should().BeGreaterThan(0);
        phases.Sum().Should().BeGreaterThan(0);

        rounds.OfType<RoundOutcome>().Where(r => r.Kind == RoundKind.SymbolPass).Should().HaveCount(staged.SymbolPasses);
        rounds.Should().Contain(r => r.Kind == RoundKind.SymbolLoopCheck && r.Attempt == 1);
        rounds.Should().Contain(r => r.Kind == RoundKind.FineRound && r.Checked && r.Blocks > 0);
        rounds.Where(r => r.Kind == RoundKind.SymbolPass).Select(r => r.Index).Should().Equal(Enumerable.Range(1, staged.SymbolPasses));
    }

    [Fact]
    public void A_fine_round_first_receive_allocates_nothing_with_instrumentation_off()
    {
        const int format = 27;
        const int symbols = 52;
        int room = Math.Min(1200, PayloadCodec.Capacity(format, symbols) - PayloadCodec.AddressBlockSize(1, false) - 4);
        TestBurst burst = TestBurst.Data(1, 0, format, [TestBurst.Datagram(7, room)], symbols: symbols);
        // 2026-12-24 (#165, #158): a clock of 250 ppm drifting at 40 ppm/s with the signal 25 dB over the noise, the first of a sweep in a fixed order
        // that first passes in a fine round with today's training symbols and header. CaseSweepLab has the sweep.
        float[] capture = TrackedReceiverBenchmark.Impair(burst, 250, 40, 25);
        int start = TrackedReceiverBenchmark.Pad + burst.Lead;
        var headerBits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(burst.Header, headerBits);
        var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
        var receiver = new TrackedReceiver();
        for (int i = 0; i < 5; i++)
        {
            receiver.Receive(capture, start, burst.Header, headerBits, payload);
        }

        receiver.FirstCheckStage.Should().Be("fine round 1", "this case first passes its check in a fine round");
        AllocationMeasure.Minimum(() => receiver.Receive(capture, start, burst.Header, headerBits, payload)).Should().Be(0);
    }

    [Fact]
    public void A_second_instrumented_receive_allocates_nothing()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var ticks = new long[(int)ReceiveStage.Count];
        var rounds = new List<RoundOutcome>(128);
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout, StageTicks = ticks, RoundLog = rounds };
        for (int i = 0; i < 4; i++)
        {
            receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        }

        AllocationMeasure.Minimum(() => receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload)).Should().Be(0);
    }
}
