using System.Runtime.InteropServices;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A payload pass fed its symbols one at a time gives the same result, bit for bit, as the one-shot path; two live passes
/// own their state separately.
/// </summary>
public class PayloadPassTests
{
    private static string Bits(ReadOnlySpan<double> values) => Convert.ToHexString(MemoryMarshal.AsBytes(values));

    private sealed record Snapshot(
        bool Accepted,
        bool AllBlocksSatisfied,
        bool CheckPassed,
        int PayloadBytes,
        int GuardedCarriers,
        string Payload,
        int KnownSymbols,
        int ReceiverGuarded,
        bool Sudden,
        int Unsatisfied,
        string FollowedDelays,
        string Delays,
        string Miss,
        string DecidedReal,
        string DecidedImaginary,
        string Quality,
        int MeasureCalls);

    private static Snapshot Capture(
        PayloadReceiveResult r,
        byte[] payload,
        int knownSymbols,
        int guardedCarriers,
        bool sudden,
        int unsatisfied,
        int measureCalls,
        ReadOnlySpan<double> followedDelays,
        ReadOnlySpan<double> delays,
        ReadOnlySpan<double> miss,
        ReadOnlySpan<double> decidedReal,
        ReadOnlySpan<double> decidedImaginary,
        ReadOnlySpan<double> quality) =>
        new(r.Accepted, r.AllBlocksSatisfied, r.CheckPassed, r.PayloadBytes, r.GuardedCarriers,
            Convert.ToHexString(payload), knownSymbols, guardedCarriers, sudden, unsatisfied,
            Bits(followedDelays), Bits(delays), Bits(miss), Bits(decidedReal), Bits(decidedImaginary), Bits(quality), measureCalls);

    private static Snapshot OneShot(PayloadReceiver receiver, TrackedCase c)
    {
        int room = PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout);
        var payload = new byte[room];
        int measuresBefore = receiver.MeasureCalls;
        receiver.Prepare(c.Capture, c.Start, c.Header, c.HeaderBits, room).Should().BeTrue(c.Name);
        PayloadReceiveResult r = receiver.FinishDeferred(c.Header, payload);
        receiver.MeasurePending();
        return Capture(r, payload, receiver.KnownSymbols, receiver.GuardedCarriers, receiver.Sudden, receiver.LastUnsatisfiedBlocks,
            receiver.MeasureCalls - measuresBefore, receiver.FollowedDelays, receiver.Delays, receiver.Miss, receiver.DecidedReal, receiver.DecidedImaginary, receiver.Quality);
    }

    private static Snapshot OneAtATime(PayloadReceiver owner, TrackedCase c)
    {
        int room = PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout);
        int n = PayloadReceiver.SamplesNeededIf(c.Header, PrototypeOpening.Layout) / BurstRenderer.SymbolSamples;
        var payload = new byte[room];
        PayloadPass pass = owner.CreatePass();
        pass.Begin(c.Header, c.HeaderBits, room).Should().BeTrue(c.Name);
        for (int k = 0; k < n; k++)
        {
            pass.FeedSymbol(c.Capture.AsSpan(c.Start + (k * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples));
        }

        PayloadReceiveResult r = pass.FinishDeferred(c.Header, payload);
        pass.MeasurePending();
        return Capture(r, payload, pass.KnownSymbols, pass.GuardedCarriers, pass.Sudden, pass.LastUnsatisfiedBlocks,
            pass.MeasureCalls, pass.FollowedDelays, pass.Delays, pass.Miss, pass.DecidedReal, pass.DecidedImaginary, pass.Quality);
    }

    [Fact]
    public void Feeding_symbols_one_at_a_time_matches_the_one_shot_path_on_every_vector_case()
    {
        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        foreach (TrackedCase c in TrackedVectors.Cases.Value)
        {
            Snapshot expected = OneShot(receiver, c);
            Snapshot actual = OneAtATime(receiver, c);
            actual.Should().Be(expected, c.Name);
        }
    }

    [Fact]
    public void Two_passes_alive_at_once_keep_their_state_separate()
    {
        // Different openings (and so different known-symbol counts), shapes and outcomes, fed a symbol at a time in turn.
        TrackedCase a = TrackedVectors.Cases.Value[6];
        TrackedCase b = TrackedVectors.Cases.Value[22];
        a.Check.Should().BeTrue();
        b.Check.Should().BeFalse();

        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        Snapshot expectedA = OneShot(receiver, a);
        Snapshot expectedB = OneShot(receiver, b);

        int roomA = PayloadReceiver.PayloadRoomIf(a.Header, PrototypeOpening.Layout);
        int roomB = PayloadReceiver.PayloadRoomIf(b.Header, PrototypeOpening.Layout);
        int nA = PayloadReceiver.SamplesNeededIf(a.Header, PrototypeOpening.Layout) / BurstRenderer.SymbolSamples;
        int nB = PayloadReceiver.SamplesNeededIf(b.Header, PrototypeOpening.Layout) / BurstRenderer.SymbolSamples;
        var payloadA = new byte[roomA];
        var payloadB = new byte[roomB];
        PayloadPass passA = receiver.CreatePass();
        PayloadPass passB = receiver.CreatePass();
        passA.Begin(a.Header, a.HeaderBits, roomA).Should().BeTrue();
        passB.Begin(b.Header, b.HeaderBits, roomB).Should().BeTrue();
        for (int k = 0; k < Math.Max(nA, nB); k++)
        {
            if (k < nA)
            {
                passA.FeedSymbol(a.Capture.AsSpan(a.Start + (k * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples));
            }

            if (k < nB)
            {
                passB.FeedSymbol(b.Capture.AsSpan(b.Start + (k * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples));
            }
        }

        PayloadReceiveResult rA = passA.FinishDeferred(a.Header, payloadA);
        passA.MeasurePending();
        PayloadReceiveResult rB = passB.FinishDeferred(b.Header, payloadB);
        passB.MeasurePending();
        Snapshot actualA = Capture(rA, payloadA, passA.KnownSymbols, passA.GuardedCarriers, passA.Sudden, passA.LastUnsatisfiedBlocks,
            passA.MeasureCalls, passA.FollowedDelays, passA.Delays, passA.Miss, passA.DecidedReal, passA.DecidedImaginary, passA.Quality);
        Snapshot actualB = Capture(rB, payloadB, passB.KnownSymbols, passB.GuardedCarriers, passB.Sudden, passB.LastUnsatisfiedBlocks,
            passB.MeasureCalls, passB.FollowedDelays, passB.Delays, passB.Miss, passB.DecidedReal, passB.DecidedImaginary, passB.Quality);
        actualA.Should().Be(expectedA);
        actualB.Should().Be(expectedB);
    }

    [Fact]
    public void Finish_throws_on_a_partly_fed_pass_or_a_header_that_differs_from_Begin()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        int room = PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout);
        int n = PayloadReceiver.SamplesNeededIf(c.Header, PrototypeOpening.Layout) / BurstRenderer.SymbolSamples;
        var payload = new byte[room];
        PayloadPass partial = receiver.CreatePass();
        partial.Begin(c.Header, c.HeaderBits, room).Should().BeTrue();
        for (int k = 0; k < n - 1; k++)
        {
            partial.FeedSymbol(c.Capture.AsSpan(c.Start + (k * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples));
        }

        Action finish = () => partial.Finish(c.Header, payload);
        Action finishDeferred = () => partial.FinishDeferred(c.Header, payload);
        finish.Should().Throw<InvalidOperationException>();
        finishDeferred.Should().Throw<InvalidOperationException>();

        partial.FeedSymbol(c.Capture.AsSpan(c.Start + ((n - 1) * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples));
        BurstHeader other = new(c.Header.Version, c.Header.Kind, c.Header.Sender, c.Header.Destination, c.Header.Format, c.Header.PayloadSymbols, c.Header.BurstNumber + 1);
        Action wrong = () => partial.FinishDeferred(other, payload);
        wrong.Should().Throw<InvalidOperationException>();
        partial.FinishDeferred(c.Header, payload).Accepted.Should().BeTrue();
    }

    [Fact]
    public void MeasureOpening_leaves_a_deferred_pending_measure_undisturbed()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        c.Check.Should().BeTrue();
        int room = PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout);
        var expectedPayload = new byte[room];
        var expectedReceiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        PayloadReceiveResult expected = expectedReceiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, expectedPayload);

        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        var payload = new byte[room];
        receiver.Prepare(c.Capture, c.Start, c.Header, c.HeaderBits, room).Should().BeTrue();
        PayloadReceiveResult r = receiver.FinishDeferred(c.Header, payload);
        r.CheckPassed.Should().BeTrue();
        var opening = new double[PayloadReceiver.Carriers];
        for (int i = 0; i < 4; i++)
        {
            receiver.MeasureOpening(c.Capture, c.Start, c.Header, c.HeaderBits, opening).Should().BeTrue();
        }

        receiver.MeasurePending().Should().BeTrue();
        receiver.MeasureCalls.Should().Be(1);
        r.Should().Be(expected);
        payload.Should().Equal(expectedPayload);
        Bits(receiver.Delays).Should().Be(Bits(expectedReceiver.Delays));
        Bits(receiver.Miss).Should().Be(Bits(expectedReceiver.Miss));
        Bits(receiver.Quality).Should().Be(Bits(expectedReceiver.Quality));
        Bits(receiver.DecidedReal).Should().Be(Bits(expectedReceiver.DecidedReal));
        Bits(receiver.DecidedImaginary).Should().Be(Bits(expectedReceiver.DecidedImaginary));
    }
}
