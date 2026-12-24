using System.Globalization;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The pipelined symbol loop gives the one-shot receive's result bit for bit when the capture arrives in random chunks and
/// when ready pass cells run in random orders, including every pass's residuals.
/// </summary>
public class PipelinedReceiveTests
{
    private static string Bits(ReadOnlySpan<double> values) => Convert.ToHexString(MemoryMarshal.AsBytes(values));

    private static string Snapshot(TrackedReceiver receiver, TrackedCase c, PayloadReceiveResult r, byte[] payload, List<RoundOutcome> rounds, List<PassResiduals> passes)
    {
        string roundText = string.Join(";", rounds.Select(x => string.Create(CultureInfo.InvariantCulture,
            $"{x.Kind}:{x.Attempt}:{x.Index}:{BitConverter.DoubleToInt64Bits(x.LargestResidual):x16}:{x.Settled}:{BitConverter.DoubleToInt64Bits(x.CorrectionSpan):x16}:{x.Believed}:{x.Blocks}:{x.Checked}:{x.CheckPassed}:{x.UnsatisfiedBlocks}")));
        string passText = string.Join(";", passes.Select(x => $"{x.Attempt}:{x.Pass}:{Bits(x.Values)}"));
        return string.Join("|",
            $"accepted={r.Accepted}", $"satisfied={r.AllBlocksSatisfied}", $"check={r.CheckPassed}", $"bytes={r.PayloadBytes}", $"guarded={r.GuardedCarriers}",
            $"passes={receiver.Passes}", $"symbolPasses={receiver.SymbolPasses}", $"fine={receiver.FineTrackRan}", $"firstCheck={receiver.FirstCheckStage}",
            $"measureCalls={receiver.MeasureCalls}", $"known={receiver.KnownSymbols}", $"guardedReceiver={receiver.GuardedCarriers}", $"sudden={receiver.Sudden}",
            $"payload={Convert.ToHexString(payload)}", $"decidedRe={Bits(receiver.DecidedReal)}", $"decidedIm={Bits(receiver.DecidedImaginary)}",
            $"curve={Bits(receiver.Curve)}", $"fineKnots={Bits(receiver.FineKnots)}", $"fineDelays={Bits(receiver.FineDelays)}",
            $"delays={Bits(receiver.Delays)}", $"miss={Bits(receiver.Miss)}", $"quality={Bits(receiver.Quality)}", $"rounds={roundText}", $"passes={passText}");
    }

    private static string Snapshot(SerialTrackedReference receiver, TrackedCase c, PayloadReceiveResult r, byte[] payload, List<RoundOutcome> rounds, List<PassResiduals> passes)
    {
        string roundText = string.Join(";", rounds.Select(x => string.Create(CultureInfo.InvariantCulture,
            $"{x.Kind}:{x.Attempt}:{x.Index}:{BitConverter.DoubleToInt64Bits(x.LargestResidual):x16}:{x.Settled}:{BitConverter.DoubleToInt64Bits(x.CorrectionSpan):x16}:{x.Believed}:{x.Blocks}:{x.Checked}:{x.CheckPassed}:{x.UnsatisfiedBlocks}")));
        string passText = string.Join(";", passes.Select(x => $"{x.Attempt}:{x.Pass}:{Bits(x.Values)}"));
        return string.Join("|",
            $"accepted={r.Accepted}", $"satisfied={r.AllBlocksSatisfied}", $"check={r.CheckPassed}", $"bytes={r.PayloadBytes}", $"guarded={r.GuardedCarriers}",
            $"passes={receiver.Passes}", $"symbolPasses={receiver.SymbolPasses}", $"fine={receiver.FineTrackRan}", $"firstCheck={receiver.FirstCheckStage}",
            $"measureCalls={receiver.MeasureCalls}", $"known={receiver.KnownSymbols}", $"guardedReceiver={receiver.GuardedCarriers}", $"sudden={receiver.Sudden}",
            $"payload={Convert.ToHexString(payload)}", $"decidedRe={Bits(receiver.DecidedReal)}", $"decidedIm={Bits(receiver.DecidedImaginary)}",
            $"curve={Bits(receiver.Curve)}", $"fineKnots={Bits(receiver.FineKnots)}", $"fineDelays={Bits(receiver.FineDelays)}",
            $"delays={Bits(receiver.Delays)}", $"miss={Bits(receiver.Miss)}", $"quality={Bits(receiver.Quality)}", $"rounds={roundText}", $"passes={passText}");
    }

    private static string SerialSnapshot(float[] capture, int start, BurstHeader header, byte[] headerBits, int payloadRoom, out PayloadReceiveResult result, out SerialTrackedReference receiver, out List<RoundOutcome> rounds, out List<PassResiduals> passes, out byte[] payload)
    {
        payload = new byte[payloadRoom];
        rounds = new List<RoundOutcome>();
        passes = new List<PassResiduals>();
        receiver = new SerialTrackedReference { Layout = PrototypeOpening.For(header), RoundLog = rounds, PassLog = passes };
        result = receiver.Receive(capture, start, header, headerBits, payload);
        return Snapshot(receiver, default!, result, payload, rounds, passes);
    }

    private static string Serial(TrackedCase c) =>
        SerialSnapshot(c.Capture, c.Start, c.Header, c.HeaderBits, PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout), out _, out _, out _, out _, out _);

    private static string OneShot(TrackedCase c) => OneShot(c, c.Capture);

    private static string OneShot(TrackedCase c, float[] capture)
    {
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var rounds = new List<RoundOutcome>();
        var passes = new List<PassResiduals>();
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.For(c.Header), RoundLog = rounds, PassLog = passes };
        PayloadReceiveResult r = receiver.Receive(capture, c.Start, c.Header, c.HeaderBits, payload);
        return Snapshot(receiver, c, r, payload, rounds, passes);
    }

    private static string Streamed(TrackedCase c, int seed, bool randomSchedule) => Streamed(c, c.Capture, seed, randomSchedule);

    private static string Streamed(TrackedCase c, float[] capture, int seed, bool randomSchedule)
    {
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var rounds = new List<RoundOutcome>();
        var passes = new List<PassResiduals>();
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.For(c.Header), RoundLog = rounds, PassLog = passes };
        receiver.BeginStream(c.Start, capture.Length, c.Header, c.HeaderBits, payload.Length);
        var chunks = new Random((seed * 7919) + 101);
        var schedule = randomSchedule ? new Random((seed * 104729) + 17) : null;
        int at = 0;
        int maxChunk = randomSchedule ? 12000 : 5000;
        while (at < capture.Length)
        {
            int size = Math.Min(capture.Length - at, chunks.Next(1, maxChunk + 1));
            receiver.FeedCapture(capture.AsSpan(at, size));
            at += size;
            while (receiver.StepPipeline(schedule))
            {
            }
        }

        PayloadReceiveResult r = receiver.FinishStream(payload);
        return Snapshot(receiver, c, r, payload, rounds, passes);
    }

    [Fact]
    public void Random_chunk_feeding_matches_the_one_shot_receive_on_every_fixed_seed()
    {
        int[] caseIndices = [8, 2, 18, 27, 22];
        foreach (int index in caseIndices)
        {
            TrackedCase c = TrackedVectors.Cases.Value[index];
            string expected = OneShot(c);
            for (int seed = 0; seed < 12; seed++)
            {
                Streamed(c, seed, randomSchedule: false).Should().Be(expected, $"case {index} seed {seed}");
            }
        }

        TrackedCase dense = TrackedVectors.Cases.Value[6];
        string denseExpected = OneShot(dense);
        for (int seed = 0; seed < 3; seed++)
        {
            Streamed(dense, seed, randomSchedule: false).Should().Be(denseExpected, $"case 6 seed {seed}");
        }
    }

    [Fact]
    public void Random_schedules_and_chunk_sizes_match_the_one_shot_receive_on_every_fixed_seed()
    {
        int[] caseIndices = [8, 0, 18, 27, 22];
        foreach (int index in caseIndices)
        {
            TrackedCase c = TrackedVectors.Cases.Value[index];
            string expected = OneShot(c);
            for (int seed = 0; seed < 12; seed++)
            {
                Streamed(c, seed, randomSchedule: true).Should().Be(expected, $"case {index} seed {seed}");
            }
        }

        TrackedCase dense = TrackedVectors.Cases.Value[6];
        string denseExpected = OneShot(dense);
        for (int seed = 0; seed < 3; seed++)
        {
            Streamed(dense, seed, randomSchedule: true).Should().Be(denseExpected, $"case 6 seed {seed}");
        }
    }

    [Fact]
    public void StepPipeline_feeds_at_most_the_capped_number_of_symbols_per_call()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
        receiver.FeedCapture(c.Capture);
        int before = receiver.SymbolsFed;
        before.Should().Be(0);
        int calls = 0;
        while (receiver.StepPipeline(1))
        {
            calls++;
            int now = receiver.SymbolsFed;
            (now - before).Should().Be(1, $"call {calls}");
            before = now;
        }

        calls.Should().BeGreaterThan(1);
        receiver.SymbolsFed.Should().Be(calls);
        PayloadReceiveResult result = receiver.FinishStream(payload);
        result.Accepted.Should().BeTrue();
    }

    [Fact]
    public void A_warm_streamed_pipeline_allocates_nothing()
    {
        // The long dense case has 8 symbol passes and enough symbols for all eight to be alive at once behind the arriving audio.
        TrackedCase c = TrackedVectors.Cases.Value[6];
        c.SymbolPasses.Should().Be(8);
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        void Run()
        {
            receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
            for (int at = 0; at < c.Capture.Length; at += 1024)
            {
                receiver.FeedCapture(c.Capture.AsSpan(at, Math.Min(1024, c.Capture.Length - at)));
                while (receiver.StepPipeline())
                {
                }
            }

            receiver.FinishStream(payload);
        }

        for (int i = 0; i < 3; i++)
        {
            Run();
        }

        AllocationMeasure.Minimum(() =>
        {
            for (int i = 0; i < 3; i++)
            {
                Run();
            }
        }).Should().Be(0);
    }

    [Fact]
    public void One_shot_and_streamed_receives_match_the_serial_reference_on_every_vector_case()
    {
        for (int index = 0; index < TrackedVectors.Cases.Value.Count; index++)
        {
            TrackedCase c = TrackedVectors.Cases.Value[index];
            string expected = Serial(c);
            OneShot(c).Should().Be(expected, $"{c.Name} one-shot");
            Streamed(c, index + 1, randomSchedule: true).Should().Be(expected, $"{c.Name} streamed");
        }
    }

    [Fact]
    public void Drift_recovery_attempts_2_and_3_match_the_serial_reference_under_random_schedules()
    {
        // 23 December 2026 (M0LTE.OfdmFm#158): this used vector case 22, a QPSK burst under the noise, which came to recovery only because the old follower wandered on it. The
        // clock filter settles on that burst at once, so the test now takes a 16-QAM one (denser payloads keep the old follower), its clock 600 ppm further off and noise over it.
        TrackedCase c = TrackedVectors.Cases.Value[10];
        var capture = new float[c.Capture.Length];
        DelayResampler.Resample(c.Capture, 0, capture.Length, [0.0, 10.0], [0.0, 10.0 * 600e-6], 0, capture);
        var noise = new Random(16);
        for (int i = 0; i < capture.Length; i++)
        {
            capture[i] += (float)(4 * (noise.NextDouble() - 0.5));
        }

        string expected = SerialSnapshot(capture, c.Start, c.Header, c.HeaderBits, PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout), out PayloadReceiveResult serialResult, out _, out List<RoundOutcome> rounds, out _, out _);
        serialResult.CheckPassed.Should().BeFalse();
        rounds.Should().Contain(r => r.Kind == RoundKind.SymbolLoopCheck && r.Attempt == 2);
        rounds.Should().Contain(r => r.Kind == RoundKind.SymbolLoopCheck && r.Attempt == 3);
        rounds.Where(r => r.Kind == RoundKind.SymbolPass && r.Attempt == 1).Max(r => r.LargestResidual).Should().BeGreaterThan(400e-6);
        OneShot(c, capture).Should().Be(expected);
        for (int seed = 0; seed < 8; seed++)
        {
            Streamed(c, capture, seed, randomSchedule: true).Should().Be(expected, $"seed {seed}");
        }
    }

    [Fact]
    public void NaN_and_infinite_captures_run_all_passes_and_match_the_serial_reference()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            float[] capture = (float[])c.Capture.Clone();
            capture[c.Start + 100] = bad;
            capture[c.Start + (4 * BurstRenderer.SymbolSamples) + 500] = bad;
            string expected = SerialSnapshot(capture, c.Start, c.Header, c.HeaderBits, PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout), out _, out SerialTrackedReference serial, out _, out _, out _);
            serial.SymbolPasses.Should().Be(3 * TrackedReceiver.MaxSymbolPasses, $"{bad}: a BPSK burst nothing reads has the clock filters, the steadiest alone and the old follower tried on it (24 December 2026, M0LTE.OfdmFm#158; one attempt before)");
            OneShot(c, capture).Should().Be(expected, $"one-shot {bad}");
            for (int seed = 0; seed < 4; seed++)
            {
                Streamed(c, capture, seed, randomSchedule: true).Should().Be(expected, $"streamed {bad} seed {seed}");
            }
        }
    }

    [Fact]
    public void Abandoned_streams_and_exceptions_return_their_passes_and_keep_the_pool_bounded()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        int half = c.Capture.Length / 2;
        int createdAfterWarm = 0;
        int poolSeen = 0;
        for (int i = 0; i < 30; i++)
        {
            receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
            receiver.FeedCapture(c.Capture.AsSpan(0, half));
            while (receiver.StepPipeline())
            {
            }

            if (i == 2)
            {
                createdAfterWarm = receiver.PassesCreated;
                poolSeen = receiver.PooledPasses;
            }
        }

        Action early = () => receiver.FinishStream(payload);
        early.Should().Throw<InvalidOperationException>();
        receiver.PassesCreated.Should().Be(createdAfterWarm);
        receiver.PooledPasses.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(8);
        poolSeen.Should().BeLessThanOrEqualTo(8);

        int createdBeforeExceptions = receiver.PassesCreated;
        for (int i = 0; i < 20; i++)
        {
            receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
            receiver.FeedCapture(c.Capture.AsSpan(0, half));
            while (receiver.StepPipeline())
            {
            }

            Action earlyFinish = () => receiver.FinishStream(payload);
            earlyFinish.Should().Throw<InvalidOperationException>();
            receiver.PooledPasses.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(8);
        }

        for (int i = 0; i < 10; i++)
        {
            receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
            receiver.FeedCapture(c.Capture.AsSpan(0, half));
            Action overrun = () => receiver.FeedCapture(c.Capture);
            overrun.Should().Throw<ArgumentException>();
            receiver.PooledPasses.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(8);
        }

        receiver.PassesCreated.Should().Be(createdBeforeExceptions);
        receiver.PooledPasses.Should().BeLessThanOrEqualTo(8);
    }

    [Fact]
    public void A_small_payload_span_is_refused_with_the_public_payload_parameter_name()
    {
        TrackedCase c = TrackedVectors.Cases.Value[8];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        Action small = () => receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, new byte[1]);
        small.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("payload");
    }

    [Fact]
    public void A_failed_receive_leaves_the_caller_payload_span_as_it_was()
    {
        TrackedCase c = TrackedVectors.Cases.Value[22];
        int room = PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout);
        byte[] reference = new byte[room];
        Array.Fill(reference, (byte)0xA5);
        var serial = new SerialTrackedReference { Layout = PrototypeOpening.Layout };
        serial.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, reference).CheckPassed.Should().BeFalse();
        reference.Should().OnlyContain(b => b == 0xA5);

        byte[] oneShotPayload = new byte[room];
        Array.Fill(oneShotPayload, (byte)0xA5);
        new TrackedReceiver { Layout = PrototypeOpening.Layout }.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, oneShotPayload).CheckPassed.Should().BeFalse();
        oneShotPayload.Should().Equal(reference);

        byte[] streamedPayload = new byte[room];
        Array.Fill(streamedPayload, (byte)0xA5);
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, room);
        receiver.FeedCapture(c.Capture);
        receiver.FinishStream(streamedPayload).CheckPassed.Should().BeFalse();
        streamedPayload.Should().Equal(reference);
    }
}
