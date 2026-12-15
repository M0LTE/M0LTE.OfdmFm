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

    private static string OneShot(TrackedCase c)
    {
        var payload = new byte[PayloadReceiver.PayloadRoom(c.Header)];
        var rounds = new List<RoundOutcome>();
        var passes = new List<PassResiduals>();
        var receiver = new TrackedReceiver { RoundLog = rounds, PassLog = passes };
        PayloadReceiveResult r = receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        return Snapshot(receiver, c, r, payload, rounds, passes);
    }

    private static string Streamed(TrackedCase c, int seed, bool randomSchedule)
    {
        var payload = new byte[PayloadReceiver.PayloadRoom(c.Header)];
        var rounds = new List<RoundOutcome>();
        var passes = new List<PassResiduals>();
        var receiver = new TrackedReceiver { RoundLog = rounds, PassLog = passes };
        receiver.BeginStream(c.Start, c.Capture.Length, c.Header, c.HeaderBits, payload.Length);
        var chunks = new Random((seed * 7919) + 101);
        var schedule = randomSchedule ? new Random((seed * 104729) + 17) : null;
        int at = 0;
        while (at < c.Capture.Length)
        {
            int size = Math.Min(c.Capture.Length - at, chunks.Next(1, 5001));
            receiver.FeedCapture(c.Capture.AsSpan(at, size));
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
    public void A_warm_streamed_pipeline_allocates_nothing()
    {
        // The long dense case has 8 symbol passes and enough symbols for all eight to be alive at once behind the arriving audio.
        TrackedCase c = TrackedVectors.Cases.Value[6];
        c.SymbolPasses.Should().Be(8);
        var payload = new byte[PayloadReceiver.PayloadRoom(c.Header)];
        var receiver = new TrackedReceiver();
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
}
