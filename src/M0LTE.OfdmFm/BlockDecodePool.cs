using System.Runtime.ExceptionServices;

namespace M0LTE.OfdmFm;

/// <summary>
/// Scratch owned by one thread of the receive helper pool: the decoder's scratch pair, the 2048-point transform work for a
/// symbol, the 1024-point transform work for a block tracker block, and the one-block grid search buffers. Allocated once
/// per participating thread, so parallel work on the receive path allocates nothing once warm.
/// </summary>
internal sealed class PoolScratch
{
    [ThreadStatic]
    private static PoolScratch? _current;

    private PoolScratch()
    {
    }

    internal static PoolScratch Current => _current ??= new PoolScratch();

    /// <summary>Makes this thread's scratch now, off the receive path (for a constructor on the calling thread).</summary>
    internal static void Prepare() => _ = Current;

    internal float[] DecodeFloats = new float[1024];
    internal byte[] DecodeBytes = new byte[1024];
    internal readonly double[] FftRe = new double[BurstRenderer.FftSize];
    internal readonly double[] FftIm = new double[BurstRenderer.FftSize];
    internal readonly double[] BlockRe = new double[BlockTracker.Block];
    internal readonly double[] BlockIm = new double[BlockTracker.Block];
    internal readonly double[] SearchRe = new double[BlockTracker.BinCount];
    internal readonly double[] SearchIm = new double[BlockTracker.BinCount];
    internal readonly double[] SearchMag = new double[BlockTracker.GridSteps];
    internal readonly bool[] SearchDone = new bool[BlockTracker.GridChunkCount];
}

/// <summary>
/// One piece of data-parallel work handed to <see cref="BlockDecodePool"/>: tasks numbered 0 to Tasks - 1 write disjoint
/// results or perform stateless sums in a fixed order, so the output does not depend on which thread runs which task.
/// </summary>
internal abstract class PoolJob
{
    internal int Next;
    internal int Tasks;
    internal int Remaining;
    internal int Helpers;
    internal int Failed;
    internal Exception? Fault;
    internal readonly ManualResetEventSlim Done = new(false, 64);

    internal abstract void Run(int index, PoolScratch scratch, bool helper);
}

/// <summary>
/// One burst's code blocks handed to <see cref="BlockDecodePool"/>: the payload plan and the arrays its blocks read and write. A receiver owns one and reuses it, so a decode allocates nothing. The caller fills it
/// through <see cref="BlockDecodePool.Decode"/> only.
/// </summary>
internal sealed class BlockDecodeJob : PoolJob
{
    internal PayloadCode? Code;
    internal float[] Soft = [];
    internal byte[] Info = [];
    internal byte[] Guess = [];
    internal int Blocks;
    internal int Unsatisfied;
    internal bool ThrowInHelper;

    internal override void Run(int index, PoolScratch scratch, bool helper)
    {
        if (helper)
        {
            BlockDecodePool.CountHelperBlock();
        }

        if (!Code!.DecodeBlock(index, Soft, Info, Guess, scratch.DecodeFloats, scratch.DecodeBytes))
        {
            Interlocked.Increment(ref Unsatisfied);
            Interlocked.Exchange(ref Failed, 1);
        }
    }
}

/// <summary>
/// Runs a burst's code blocks and the other data-parallel pieces of the receiver on several cores. Every task writes its own part of the output, or takes its sums in one fixed order, so the result is the serial one's
/// bit for bit. The calling thread works too, so a job is never waiting for a helper to start, and a call finishes whatever the helpers are doing. The helpers are a few background threads shared by the whole process
/// (at most one fewer than the processors, and at most <see cref="MaxHelperThreads"/>). A helper joins only while the threads already busy (the greater of the receives running on the host's workers, which
/// <see cref="Station"/> counts, and the callers inside a pool job) plus the helpers working come to fewer than the processors, so helpers use idle cores and back off to nothing when the workers fill them. What it does
/// not bound: the host's own workers, which are never held back, and the rest of the process; and a helper already working is not recalled when a worker starts. A one-processor machine, a job of one task, and a
/// caller when every core is already a busy worker run the tasks on the calling thread alone.
/// </summary>
/// <remarks>
/// <para>Nothing is allocated once the helpers have grown their scratch to the largest work seen.</para>
/// </remarks>
internal static class BlockDecodePool
{
    /// <summary>The most helper threads, however many processors there are: a Raspberry Pi 4's four cores are three helpers and one worker.</summary>
    internal const int MaxHelperThreads = 3;

    private static readonly object Gate = new();
    private static readonly List<PoolJob> Pending = new(16);
    private static readonly SemaphoreSlim Wake = new(0);
    private static readonly int Cores = Environment.ProcessorCount;
    private static int _active;
    private static int _workers;
    private static int _helperActive;
    private static long _helperBlocks;
    private static long _helperTasks;
    private static int _started;
    private static readonly int _helpers = Math.Clamp(Environment.ProcessorCount - 1, 0, MaxHelperThreads);

    /// <summary>Blocks decoded by helper threads since the process began: above zero only if helpers really took part.</summary>
    internal static long HelperBlocks => Interlocked.Read(ref _helperBlocks);

    /// <summary>All tasks run by helper threads since the process began, block decodes and the other pooled loops together.</summary>
    internal static long HelperTasks => Interlocked.Read(ref _helperTasks);

    /// <summary>A host worker begins (+1) or ends (-1) a receive; a helper joins only while workers and helpers together are fewer than the processors.</summary>
    internal static void NoteWorker(int delta) => Interlocked.Add(ref _workers, delta);

    /// <summary>How many helper threads there are (once started) or would be: 0 means every decode is serial.</summary>
    internal static int HelperThreads => _helpers;

    /// <summary>Whether a job of <paramref name="tasks"/> tasks has a helper to spare: more than one task, at least one helper thread, and a core free beyond the callers and host workers.</summary>
    internal static bool HelpersAvailable(int tasks)
    {
        if (tasks <= 1 || _helpers == 0)
        {
            return false;
        }

        int busy = Math.Max(Volatile.Read(ref _workers), Volatile.Read(ref _active));
        return busy < Cores;
    }

    internal static void CountHelperBlock() => Interlocked.Increment(ref _helperBlocks);

    /// <summary>
    /// Decodes every block of <paramref name="code"/> from <paramref name="soft"/> into <paramref name="info"/> and <paramref name="guess"/> (whole arrays, at least as long as the payload's), as
    /// <see cref="PayloadCode.Decode"/> does, with the caller's scratch for the blocks it decodes itself. <paramref name="helperLimit"/> caps the helpers this call asks for (0 decodes serially), for a test that compares the two. Returns whether every block was satisfied.
    /// </summary>
    internal static bool Decode(BlockDecodeJob job, PayloadCode code, float[] soft, byte[] info, byte[] guess, float[] floats, byte[] bytes, int helperLimit = int.MaxValue)
    {
        int blocks = code.BlockCount;
        job.Code = code;
        job.Soft = soft;
        job.Info = info;
        job.Guess = guess;
        job.Blocks = blocks;
        job.Unsatisfied = 0;
        PoolScratch scratch = PoolScratch.Current;
        float[] oldFloats = scratch.DecodeFloats;
        byte[] oldBytes = scratch.DecodeBytes;
        scratch.DecodeFloats = floats;
        scratch.DecodeBytes = bytes;
        Exception? fault = null;
        try
        {
            Run(job, blocks, helperLimit);
        }
        catch (Exception e)
        {
            fault = e;
        }
        finally
        {
            scratch.DecodeFloats = oldFloats;
            scratch.DecodeBytes = oldBytes;
            job.Code = null;
        }

        bool all = job.Failed == 0;
        job.Fault = null;
        if (fault is not null)
        {
            ExceptionDispatchInfo.Capture(fault).Throw();
        }

        return all;
    }

    /// <summary>Runs <paramref name="job"/> over <paramref name="tasks"/> tasks, on the calling thread and any helpers that can join; throws a helper's or task's fault on the caller.</summary>
    internal static void Run(PoolJob job, int tasks, int helperLimit = int.MaxValue)
    {
        if (tasks <= 0)
        {
            return;
        }

        job.Tasks = tasks;
        int helpers = Math.Min(Math.Min(_helpers, helperLimit), tasks - 1);
        int busy = Math.Max(Volatile.Read(ref _workers), Volatile.Read(ref _active));
        if (helpers <= 0 || busy >= Cores)
        {
            job.Failed = 0;
            job.Fault = null;
            PoolScratch scratch = PoolScratch.Current;
            for (int i = 0; i < tasks; i++)
            {
                RunTask(job, i, scratch, helper: false);
            }

            if (job.Fault is not null)
            {
                ExceptionDispatchInfo.Capture(job.Fault).Throw();
            }

            return;
        }

        EnsureStarted();
        job.Failed = 0;
        job.Fault = null;
        job.Helpers = 0;
        job.Remaining = tasks;
        job.Done.Reset();
        Volatile.Write(ref job.Next, 0);
        Enter();
        try
        {
            lock (Gate)
            {
                Pending.Add(job);
            }

            Wake.Release(helpers);
            Work(job, PoolScratch.Current, helper: false);
        }
        finally
        {
            Leave();
        }

        job.Done.Wait();
        lock (Gate)
        {
            Pending.Remove(job);
        }

        // A helper that took the job before it left the list is still on its way out of the claim loop; it touches nothing but the counters.
        int waits = 0;
        while (Volatile.Read(ref job.Helpers) != 0)
        {
            if (waits++ < 20)
            {
                Thread.SpinWait(20);
            }
            else if (waits < 200)
            {
                Thread.Yield();
            }
            else
            {
                Thread.Sleep(1);
            }
        }

        Exception? fault = job.Fault;
        if (fault is not null)
        {
            ExceptionDispatchInfo.Capture(fault).Throw();
        }
    }

    private static void RunTask(PoolJob job, int index, PoolScratch scratch, bool helper)
    {
        try
        {
            if (helper)
            {
                Interlocked.Increment(ref _helperTasks);
            }

            job.Run(index, scratch, helper);
        }
        catch (Exception e)
        {
            if (Volatile.Read(ref job.Fault) is null)
            {
                Volatile.Write(ref job.Fault, e);
            }

            Interlocked.Exchange(ref job.Failed, 1);
        }
    }

    private static void Work(PoolJob job, PoolScratch scratch, bool helper)
    {
        while (true)
        {
            int i = Interlocked.Increment(ref job.Next) - 1;
            if (i >= job.Tasks)
            {
                return;
            }

            RunTask(job, i, scratch, helper);
            if (Interlocked.Decrement(ref job.Remaining) == 0)
            {
                job.Done.Set();
            }
        }
    }

    private static void Enter() => Interlocked.Increment(ref _active);

    private static void Leave() => Interlocked.Decrement(ref _active);

    // A helper takes a place only while the busy threads (the greater of the host workers receiving and the callers running jobs) and the working helpers are fewer than the processors.
    private static bool TryEnterHelper()
    {
        while (true)
        {
            int helpers = Volatile.Read(ref _helperActive);
            int busy = Math.Max(Volatile.Read(ref _workers), Volatile.Read(ref _active));
            if (busy + helpers >= Cores)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _helperActive, helpers + 1, helpers) == helpers)
            {
                return true;
            }
        }
    }

    private static void EnsureStarted()
    {
        if (Volatile.Read(ref _started) != 0)
        {
            return;
        }

        lock (Gate)
        {
            if (_started != 0)
            {
                return;
            }

            int count = Math.Clamp(Environment.ProcessorCount - 1, 0, MaxHelperThreads);
            for (int i = 0; i < count; i++)
            {
                int number = i;
                var thread = new Thread(HelperLoop) { IsBackground = true, Name = "ofdmfm-receive-helper-" + (number + 1) };
                thread.Start();
            }

            Volatile.Write(ref _started, 1);
        }
    }

    private static void HelperLoop()
    {
        while (true)
        {
            Wake.Wait();
            PoolJob? job = null;
            lock (Gate)
            {
                for (int i = 0; i < Pending.Count; i++)
                {
                    PoolJob candidate = Pending[i];
                    if (Volatile.Read(ref candidate.Next) < candidate.Tasks)
                    {
                        job = candidate;
                        Interlocked.Increment(ref job.Helpers);
                        break;
                    }
                }
            }

            if (job is null)
            {
                continue;
            }

            HelperRun(job);
        }
    }

    /// <summary>
    /// A helper's turn on a job it has registered with: grows its scratch and runs tasks. Anything that goes wrong, in a task or outside it (the scratch growth), is handed to the caller on the job, never thrown
    /// on the helper thread. Leaves the job as it found it for the caller's wait.
    /// </summary>
    private static void HelperRun(PoolJob job)
    {
        try
        {
            if (job is BlockDecodeJob { ThrowInHelper: true })
            {
                throw new InvalidOperationException("helper fault injected by a test");
            }

            PoolScratch scratch = PoolScratch.Current;
            if (job is BlockDecodeJob blockJob)
            {
                PayloadCode code = blockJob.Code!;
                if (scratch.DecodeFloats.Length < code.DecodeScratchLength)
                {
                    scratch.DecodeFloats = new float[code.DecodeScratchLength];
                }

                if (scratch.DecodeBytes.Length < code.ScratchLength)
                {
                    scratch.DecodeBytes = new byte[code.ScratchLength];
                }
            }

            if (TryEnterHelper())
            {
                try
                {
                    Work(job, scratch, helper: true);
                }
                finally
                {
                    Interlocked.Decrement(ref _helperActive);
                }
            }
        }
        catch (Exception e)
        {
            if (Volatile.Read(ref job.Fault) is null)
            {
                Volatile.Write(ref job.Fault, e);
            }

            Interlocked.Exchange(ref job.Failed, 1);
        }
        finally
        {
            Interlocked.Decrement(ref job.Helpers);
        }
    }

    /// <summary>
    /// A helper's turn on a decode job with the given scratch pair (for the fault test): grows its scratch and decodes blocks.
    /// Anything that goes wrong is handed to the caller on the job, never thrown on the helper thread.
    /// </summary>
    internal static void HelperRun(BlockDecodeJob job, ref float[] floats, ref byte[] bytes)
    {
        try
        {
            if (job.ThrowInHelper)
            {
                throw new InvalidOperationException("helper fault injected by a test");
            }

            PayloadCode code = job.Code!;
            if (floats.Length < code.DecodeScratchLength)
            {
                floats = new float[code.DecodeScratchLength];
            }

            if (bytes.Length < code.ScratchLength)
            {
                bytes = new byte[code.ScratchLength];
            }

            if (TryEnterHelper())
            {
                try
                {
                    PoolScratch scratch = PoolScratch.Current;
                    float[] oldFloats = scratch.DecodeFloats;
                    byte[] oldBytes = scratch.DecodeBytes;
                    scratch.DecodeFloats = floats;
                    scratch.DecodeBytes = bytes;
                    try
                    {
                        Work(job, scratch, helper: true);
                    }
                    finally
                    {
                        scratch.DecodeFloats = oldFloats;
                        scratch.DecodeBytes = oldBytes;
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _helperActive);
                }
            }
        }
        catch (Exception e)
        {
            if (Volatile.Read(ref job.Fault) is null)
            {
                Volatile.Write(ref job.Fault, e);
            }

            Interlocked.Exchange(ref job.Failed, 1);
        }
        finally
        {
            Interlocked.Decrement(ref job.Helpers);
        }
    }
}
