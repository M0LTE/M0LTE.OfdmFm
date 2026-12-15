namespace M0LTE.OfdmFm;

/// <summary>
/// One burst's code blocks handed to <see cref="BlockDecodePool"/>: the payload plan and the arrays its blocks read and write. A receiver owns one and reuses it, so a decode allocates nothing. The caller fills it
/// through <see cref="BlockDecodePool.Decode"/> only.
/// </summary>
internal sealed class BlockDecodeJob
{
    internal PayloadCode? Code;
    internal float[] Soft = [];
    internal byte[] Info = [];
    internal byte[] Guess = [];
    internal int Blocks;
    internal int Next;
    internal int Remaining;
    internal int Failed;
    internal int Unsatisfied;
    internal int Helpers;
    internal Exception? Fault;

    /// <summary>For a test: a helper that takes this job throws before it decodes a block.</summary>
    internal bool ThrowInHelper;
    internal readonly ManualResetEventSlim Done = new(false, 64);
}

/// <summary>
/// Decodes a burst's code blocks on several cores. The blocks of a payload are independent once the soft values are de-interleaved: each reads its own span of them and writes its own spans of the information and
/// the coded guess, so the result does not depend on which thread decodes which block or when; it is the serial decode's, bit for bit.
/// </summary>
/// <remarks>
/// <para>The calling thread decodes too, so a burst is never waiting for a helper to start, and a call finishes whatever the helpers are doing. The helpers are a few background threads shared by the whole process
/// (at most one fewer than the processors, and at most <see cref="MaxHelperThreads"/>). A helper joins a decode only while the threads already busy (the greater of the receives running on the host's workers, which
/// <see cref="Station"/> counts, and the callers inside a decode) plus the helpers working come to fewer than the processors, so helpers use idle cores and back off to nothing when the workers fill them. What it does
/// not bound: the host's own workers, which are never held back, and the rest of the process; and a helper already working is not recalled when a worker starts. A receiver on a one-processor machine, and a burst of one block, decode on the calling thread alone.</para>
/// <para>Nothing is allocated once the helpers have grown their scratch to the largest block seen.</para>
/// </remarks>
internal static class BlockDecodePool
{
    /// <summary>The most helper threads, however many processors there are: a Raspberry Pi 4's four cores are three helpers and one worker.</summary>
    internal const int MaxHelperThreads = 3;

    private static readonly object Gate = new();
    private static readonly List<BlockDecodeJob> Pending = new(16);
    private static readonly SemaphoreSlim Wake = new(0);
    private static readonly int Cores = Environment.ProcessorCount;
    private static int _active;
    private static int _workers;
    private static int _helperActive;
    private static long _helperBlocks;
    private static int _started;
    private static readonly int _helpers = Math.Clamp(Environment.ProcessorCount - 1, 0, MaxHelperThreads);

    /// <summary>Blocks decoded by helper threads since the process began: above zero only if helpers really took part.</summary>
    internal static long HelperBlocks => Interlocked.Read(ref _helperBlocks);

    /// <summary>A host worker begins (+1) or ends (-1) a receive; a helper joins only while workers and helpers together are fewer than the processors.</summary>
    internal static void NoteWorker(int delta) => Interlocked.Add(ref _workers, delta);

    /// <summary>How many helper threads there are (once started) or would be: 0 means every decode is serial.</summary>
    internal static int HelperThreads => _helpers;

    /// <summary>
    /// Decodes every block of <paramref name="code"/> from <paramref name="soft"/> into <paramref name="info"/> and <paramref name="guess"/> (whole arrays, at least as long as the payload's), as
    /// <see cref="PayloadCode.Decode"/> does, with the caller's scratch for the blocks it decodes itself. <paramref name="helperLimit"/> caps the helpers this call asks for (0 decodes serially), for a test that compares the two. Returns whether every block was satisfied.
    /// </summary>
    internal static bool Decode(BlockDecodeJob job, PayloadCode code, float[] soft, byte[] info, byte[] guess, float[] floats, byte[] bytes, int helperLimit = int.MaxValue)
    {
        int blocks = code.BlockCount;
        int helpers = Math.Min(Math.Min(_helpers, helperLimit), blocks - 1);
        if (helpers <= 0)
        {
            bool serialAll = code.DecodeCounted(soft.AsSpan(0, code.CodedBits), info.AsSpan(0, code.InfoBits), guess.AsSpan(0, code.CodedBits), floats, bytes, out int serialUnsatisfied);
            job.Unsatisfied = serialUnsatisfied;
            return serialAll;
        }

        job.Unsatisfied = 0;
        EnsureStarted();
        job.Code = code;
        job.Soft = soft;
        job.Info = info;
        job.Guess = guess;
        job.Blocks = blocks;
        job.Failed = 0;
        job.Fault = null;
        job.Remaining = blocks;
        job.Helpers = 0;
        job.Done.Reset();
        Volatile.Write(ref job.Next, 0);
        lock (Gate)
        {
            Pending.Add(job);
        }

        Wake.Release(helpers);
        Enter();
        try
        {
            Work(job, floats, bytes, helper: false);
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

        bool all = job.Failed == 0;
        Exception? fault = job.Fault;
        job.Code = null;
        job.Fault = null;
        if (fault is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault).Throw();
        }

        return all;
    }

    private static void Work(BlockDecodeJob job, float[] floats, byte[] bytes, bool helper)
    {
        PayloadCode code = job.Code!;
        while (true)
        {
            int i = Interlocked.Increment(ref job.Next) - 1;
            if (i >= job.Blocks)
            {
                return;
            }

            try
            {
                if (helper)
                {
                    Interlocked.Increment(ref _helperBlocks);
                }

                if (!code.DecodeBlock(i, job.Soft, job.Info, job.Guess, floats, bytes))
                {
                    Interlocked.Increment(ref job.Unsatisfied);
                    Interlocked.Exchange(ref job.Failed, 1);
                }
            }
            catch (Exception e)
            {
                // Counted all the same, so that the caller is not left waiting; it rethrows.
                job.Fault = e;
                Interlocked.Exchange(ref job.Failed, 1);
            }

            if (Interlocked.Decrement(ref job.Remaining) == 0)
            {
                job.Done.Set();
            }
        }
    }

    private static void Enter() => Interlocked.Increment(ref _active);

    private static void Leave() => Interlocked.Decrement(ref _active);

    // A helper takes a place only while the busy threads (the greater of the host workers receiving and the callers decoding) and the working helpers are fewer than the processors.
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
                var thread = new Thread(HelperLoop) { IsBackground = true, Name = "ofdmfm-block-decode-" + (number + 1) };
                thread.Start();
            }

            Volatile.Write(ref _started, 1);
        }
    }

    private static void HelperLoop()
    {
        var floats = new float[1024];
        var bytes = new byte[1024];
        while (true)
        {
            Wake.Wait();
            BlockDecodeJob? job = null;
            lock (Gate)
            {
                for (int i = 0; i < Pending.Count; i++)
                {
                    BlockDecodeJob candidate = Pending[i];
                    if (Volatile.Read(ref candidate.Next) < candidate.Blocks)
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

            HelperRun(job, ref floats, ref bytes);
        }
    }

    /// <summary>
    /// A helper's turn on a job it has registered with: grows its scratch and decodes blocks. Anything that goes wrong, in a block or outside one (the scratch growth), is handed to the caller on the job, never thrown
    /// on the helper thread. Leaves the job as it found it for the caller's wait.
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
                    Work(job, floats, bytes, helper: true);
                }
                finally
                {
                    Interlocked.Decrement(ref _helperActive);
                }
            }
        }
        catch (Exception e)
        {
            job.Fault = e;
            Interlocked.Exchange(ref job.Failed, 1);
        }
        finally
        {
            Interlocked.Decrement(ref job.Helpers);
        }
    }
}
