using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The helper pool runs both code-block decodes and the other data-parallel receive loops, and helpers really take part
/// when there is a free core; the receive result stays the serial one's.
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
        for (int attempt = 0; attempt < 100 && distinct < 2; attempt++)
        {
            Array.Clear(job.Threads);
            BlockDecodePool.Run(job, job.Threads.Length);
            distinct = job.Threads.Distinct().Count();
        }

        distinct.Should().BeGreaterThan(1, "at least one task ran on a helper thread");
        job.Threads.Should().OnlyContain(t => t != 0, "every task ran once");
    }

    [Fact]
    public void Helpers_share_the_fine_round_work_of_a_receive()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: every receive is serial");
        TrackedCase c = TrackedVectors.Cases.Value[18];
        c.FineRan.Should().BeTrue();
        var payload = new byte[PayloadReceiver.PayloadRoom(c.Header)];
        var receiver = new TrackedReceiver();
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
