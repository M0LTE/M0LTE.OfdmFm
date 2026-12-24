using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The tracked receiver measures the path once, for the receive whose result it returns, not after every passing symbol-loop or
/// fine-round receive. Case 2 passes its check at the symbol loop and in all three fine rounds, so it used to measure four times.
/// </summary>
public class MeasureOnceTests
{
    [Fact]
    public void Measure_runs_once_for_the_fine_round_result()
    {
        TrackedCase c = TrackedVectors.Cases.Value[2];
        c.FineRan.Should().BeTrue();
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var ticks = new long[(int)ReceiveStage.Count];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout, StageTicks = ticks };
        PayloadReceiveResult r = receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);

        r.CheckPassed.Should().BeTrue();
        receiver.FirstCheckStage.Should().Be("symbol loop");
        receiver.Passes.Should().Be(receiver.SymbolPasses + 3, "the fine track runs all three rounds");
        receiver.MeasureCalls.Should().Be(1, "the symbol loop and all three fine rounds pass the check");
        receiver.Quality.Length.Should().Be(333);
        ticks[(int)ReceiveStage.SymbolMeasure].Should().Be(0, "the symbol loop's passing receive is not the result");
        ticks[(int)ReceiveStage.FineMeasure].Should().BeGreaterThan(0);
    }

    [Fact]
    public void Measure_runs_once_for_a_symbol_loop_result_without_a_fine_track()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        c.FineRan.Should().BeFalse();
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var ticks = new long[(int)ReceiveStage.Count];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout, StageTicks = ticks };
        PayloadReceiveResult r = receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);

        r.CheckPassed.Should().BeTrue();
        receiver.MeasureCalls.Should().Be(1);
        receiver.Quality.Length.Should().Be(333);
        ticks[(int)ReceiveStage.SymbolMeasure].Should().BeGreaterThan(0);
        ticks[(int)ReceiveStage.FineMeasure].Should().Be(0);
    }

    [Fact]
    public void A_failing_result_measures_nothing_and_has_no_quality()
    {
        TrackedCase c = TrackedVectors.Cases.Value[20];
        c.Check.Should().BeFalse();
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        PayloadReceiveResult r = receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);

        r.CheckPassed.Should().BeFalse();
        receiver.MeasureCalls.Should().Be(0);
        receiver.Quality.Length.Should().Be(0);
    }

    [Fact]
    public void A_deferred_passing_finish_measures_only_when_the_pending_measure_is_run()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        receiver.Prepare(c.Capture, c.Start, c.Header, c.HeaderBits, payload.Length).Should().BeTrue();
        PayloadReceiveResult r = receiver.FinishDeferred(c.Header, payload);

        r.CheckPassed.Should().BeTrue();
        receiver.MeasureCalls.Should().Be(0);
        receiver.Quality.Length.Should().Be(0);
        receiver.MeasurePending().Should().BeTrue();
        receiver.MeasureCalls.Should().Be(1);
        receiver.Quality.Length.Should().Be(333);
        receiver.MeasurePending().Should().BeFalse();
        receiver.MeasureCalls.Should().Be(1);
    }

    [Fact]
    public void A_deferred_failing_finish_leaves_no_pending_measure()
    {
        TrackedCase c = TrackedVectors.Cases.Value[20];
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        receiver.Prepare(c.Capture, c.Start, c.Header, c.HeaderBits, payload.Length).Should().BeTrue();
        PayloadReceiveResult r = receiver.FinishDeferred(c.Header, payload);

        r.CheckPassed.Should().BeFalse();
        receiver.MeasurePending().Should().BeFalse();
        receiver.MeasureCalls.Should().Be(0);
        receiver.Quality.Length.Should().Be(0);
    }
}
