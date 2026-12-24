using System.Globalization;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The helper pool runs both code-block decodes and the other data-parallel receive loops, and helpers really take part
/// when there is a free core; the receive result stays the serial one's bit for bit.
/// </summary>
public class ParallelReceiveTests
{
    private sealed class CountingJob : PoolJob
    {
        internal readonly int[] Threads = new int[32];

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            double sum = 0;
            for (int i = 0; i < 50000; i++)
            {
                sum += Math.Sqrt(i + index);
            }

            Threads[index] = double.IsNaN(sum) ? 0 : Environment.CurrentManagedThreadId;
        }
    }

    [Fact]
    public void A_pooled_job_runs_its_tasks_on_a_helper_thread_when_one_is_free()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: every job is serial");
        var job = new CountingJob();
        int distinct = 1;
        try
        {
            BlockDecodePool.HelperLimitOverride = int.MaxValue;
            for (int attempt = 0; attempt < 100 && distinct < 2; attempt++)
            {
                Array.Clear(job.Threads);
                BlockDecodePool.Run(job, job.Threads.Length);
                distinct = job.Threads.Distinct().Count();
            }
        }
        finally
        {
            BlockDecodePool.HelperLimitOverride = null;
        }

        distinct.Should().BeGreaterThan(1, "at least one task ran on a helper thread");
        job.Threads.Should().OnlyContain(t => t != 0, "every task ran once");
    }

    [Fact]
    public void Forcing_helpers_off_runs_every_task_on_the_caller()
    {
        var job = new CountingJob();
        try
        {
            BlockDecodePool.HelperLimitOverride = 0;
            BlockDecodePool.Run(job, job.Threads.Length);
        }
        finally
        {
            BlockDecodePool.HelperLimitOverride = null;
        }

        job.Threads.Should().OnlyContain(t => t == Environment.CurrentManagedThreadId, "helpers were forced off");
    }

    private static string Snapshot(TrackedCase c, int? helperLimit)
    {
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var rounds = new List<RoundOutcome>();
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.For(c.Header), RoundLog = rounds };
        PayloadReceiveResult r;
        try
        {
            BlockDecodePool.HelperLimitOverride = helperLimit;
            r = receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        }
        finally
        {
            BlockDecodePool.HelperLimitOverride = null;
        }

        string Bits(ReadOnlySpan<double> v) => Convert.ToHexString(MemoryMarshal.AsBytes(v));
        string roundText = string.Join(";", rounds.Select(x => string.Create(CultureInfo.InvariantCulture,
            $"{x.Kind}:{x.Attempt}:{x.Index}:{BitConverter.DoubleToInt64Bits(x.LargestResidual):x16}:{x.Settled}:{BitConverter.DoubleToInt64Bits(x.CorrectionSpan):x16}:{x.Believed}:{x.Blocks}:{x.Checked}:{x.CheckPassed}:{x.UnsatisfiedBlocks}")));
        return string.Join("|",
            $"accepted={r.Accepted}", $"satisfied={r.AllBlocksSatisfied}", $"check={r.CheckPassed}", $"bytes={r.PayloadBytes}", $"guarded={r.GuardedCarriers}",
            $"passes={receiver.Passes}", $"symbolPasses={receiver.SymbolPasses}", $"fine={receiver.FineTrackRan}", $"firstCheck={receiver.FirstCheckStage}",
            $"measureCalls={receiver.MeasureCalls}", $"known={receiver.KnownSymbols}", $"guardedReceiver={receiver.GuardedCarriers}", $"sudden={receiver.Sudden}",
            $"payload={Convert.ToHexString(payload)}", $"decidedRe={Bits(receiver.DecidedReal)}", $"decidedIm={Bits(receiver.DecidedImaginary)}",
            $"curve={Bits(receiver.Curve)}", $"fineKnots={Bits(receiver.FineKnots)}", $"fineDelays={Bits(receiver.FineDelays)}",
            $"delays={Bits(receiver.Delays)}", $"miss={Bits(receiver.Miss)}", $"quality={Bits(receiver.Quality)}", $"rounds={roundText}");
    }

    [Fact]
    public void Forced_serial_and_forced_parallel_receives_match_bit_for_bit_on_dense_failing_and_drifting_cases()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: no helper thread to force on");
        (string Label, int Index)[] cases = [("dense", 6), ("failing", 20), ("drifting", 11)];
        foreach ((string label, int index) in cases)
        {
            TrackedCase c = TrackedVectors.Cases.Value[index];
            string serial = Snapshot(c, 0);
            long tasksBefore = BlockDecodePool.HelperTasks;
            long blocksBefore = BlockDecodePool.HelperBlocks;
            string parallel = Snapshot(c, int.MaxValue);
            long helperTasks = BlockDecodePool.HelperTasks - tasksBefore;
            long helperBlocks = BlockDecodePool.HelperBlocks - blocksBefore;
            parallel.Should().Be(serial, $"{label}: {c.Name} must be bit for bit the same with helpers off and forced on");
            if (label == "dense")
            {
                helperTasks.Should().BeGreaterThan(helperBlocks, "helpers ran pooled fine-round work during the dense receive");
            }
        }
    }

    [Fact]
    public void Helpers_share_the_fine_round_work_of_a_receive()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: every receive is serial");
        TrackedCase c = TrackedVectors.Cases.Value[18];
        c.FineRan.Should().BeTrue();
        var payload = new byte[PayloadReceiver.PayloadRoomIf(c.Header, PrototypeOpening.Layout)];
        var receiver = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        long blocksBefore = BlockDecodePool.HelperBlocks;
        long tasksBefore = BlockDecodePool.HelperTasks;
        for (int i = 0; i < 5 && BlockDecodePool.HelperTasks - tasksBefore <= BlockDecodePool.HelperBlocks - blocksBefore; i++)
        {
            receiver.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, payload);
        }

        (BlockDecodePool.HelperTasks - tasksBefore).Should().BeGreaterThan(BlockDecodePool.HelperBlocks - blocksBefore, "a helper ran pooled fine-round work, besides any code blocks");
    }
}
