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
    internal int Helpers;
    internal Exception? Fault;
    internal readonly ManualResetEventSlim Done = new(false, 64);
}

/// <summary>
/// Decodes a burst's code blocks on several cores. The blocks of a payload are independent once the soft values are de-interleaved: each reads its own span of them and writes its own spans of the information and
/// the coded guess, so the result does not depend on which thread decodes which block or when; it is the serial decode's, bit for bit.
/// </summary>
/// <remarks>
/// <para>The calling thread decodes too, so a burst is never waiting for a helper to start, and a call finishes whatever the helpers are doing. The helpers are a few background threads shared by the whole process
/// (at most one fewer than the processors, and at most <see cref="MaxHelperThreads"/>): a helper joins a decode only while fewer threads than there are processors are decoding blocks, so with the host's workers
/// busy the helpers fill the cores and no more; the host's workers are never held back, so the most that decode at once is the workers and the helpers. A receiver on a one-processor machine, and a burst of one block, decode on the calling thread alone.</para>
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
    private static int _started;
    private static readonly int _helpers = Math.Clamp(Environment.ProcessorCount - 1, 0, MaxHelperThreads);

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
            return code.Decode(soft.AsSpan(0, code.CodedBits), info.AsSpan(0, code.InfoBits), guess.AsSpan(0, code.CodedBits), floats, bytes);
        }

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
            Work(job, floats, bytes);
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
        SpinWait spin = default;
        while (Volatile.Read(ref job.Helpers) != 0)
        {
            spin.SpinOnce();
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

    private static void Work(BlockDecodeJob job, float[] floats, byte[] bytes)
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
                if (!code.DecodeBlock(i, job.Soft, job.Info, job.Guess, floats, bytes))
                {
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

    // A helper takes a place only while fewer threads than there are processors are decoding blocks.
    private static bool TryEnterHelper()
    {
        while (true)
        {
            int now = Volatile.Read(ref _active);
            if (now >= Cores)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _active, now + 1, now) == now)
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

            try
            {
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
                        Work(job, floats, bytes);
                    }
                    finally
                    {
                        Leave();
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref job.Helpers);
            }
        }
    }
}
