using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The code blocks of a burst decoded on several cores give the serial decode's result bit for bit, however the threads share them, without allocating once warm, and without more threads decoding than there are cores.
/// </summary>
public class BlockDecodePoolTests
{
    private sealed class Rig
    {
        public readonly PayloadCode Code;
        public readonly float[] Soft;
        public readonly byte[] Info;
        public readonly byte[] Guess;
        public readonly float[] Floats;
        public readonly byte[] Bytes;
        public readonly BlockDecodeJob Job = new();

        public Rig(int format, int symbols, double noise, int seed)
        {
            FormatSpec spec = StandardFormats.Describe(format);
            int coded = symbols * spec.Carriers * spec.ConstellationBits;
            int info = StandardFormats.InfoBits(format, symbols);
            Code = new PayloadCode(info, coded);
            var rng = new Random(seed);
            var message = new byte[info];
            for (int i = 0; i < message.Length; i++)
            {
                message[i] = (byte)rng.Next(2);
            }

            var sent = new byte[coded];
            Code.Encode(message, sent);
            Soft = new float[coded];
            for (int i = 0; i < coded; i++)
            {
                double u1 = 1.0 - rng.NextDouble();
                double g = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * rng.NextDouble());
                Soft[i] = (float)(((sent[i] == 0 ? 1.0 : -1.0) * 2.0) + (noise * g));
            }

            Info = new byte[info];
            Guess = new byte[coded];
            Floats = new float[Code.DecodeScratchLength];
            Bytes = new byte[Code.ScratchLength];
        }

        public bool Decode(int helperLimit)
        {
            Array.Clear(Info);
            Array.Clear(Guess);
            return BlockDecodePool.Decode(Job, Code, Soft, Info, Guess, Floats, Bytes, helperLimit);
        }
    }

    [Theory]
    [InlineData(27, 52, 0.8)]
    [InlineData(27, 52, 1.6)]
    [InlineData(27, 52, 2.0)]
    [InlineData(31, 52, 1.2)]
    [InlineData(20, 52, 1.1)]
    [InlineData(416, 252, 1.0)] // the first-contact format: 192 in the first list
    public void Parallel_decode_equals_serial_decode(int format, int symbols, double noise)
    {
        for (int seed = 1; seed <= 6; seed++)
        {
            var rig = new Rig(format, symbols, noise * (1 + (seed * 0.05)), seed);
            bool serial = rig.Decode(0);
            byte[] serialInfo = (byte[])rig.Info.Clone();
            byte[] serialGuess = (byte[])rig.Guess.Clone();

            // The plan's own serial decode is the reference for both.
            var info = new byte[rig.Info.Length];
            var guess = new byte[rig.Guess.Length];
            bool reference = rig.Code.Decode(rig.Soft, info, guess, rig.Floats, rig.Bytes);
            serial.Should().Be(reference);
            serialInfo.Should().Equal(info);
            serialGuess.Should().Equal(guess);

            for (int repeat = 0; repeat < 4; repeat++)
            {
                bool parallel = rig.Decode(int.MaxValue);
                parallel.Should().Be(serial, $"format {format} seed {seed}");
                rig.Info.Should().Equal(serialInfo, $"format {format} seed {seed}");
                rig.Guess.Should().Equal(serialGuess, $"format {format} seed {seed}");
            }
        }
    }

    [Fact]
    public void Helper_threads_really_decode_blocks()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: every decode is serial");
        var rig = new Rig(27, 52, 1.0, 9);
        rig.Code.BlockCount.Should().BeGreaterThan(2);
        long before = BlockDecodePool.HelperBlocks;
        for (int i = 0; i < 200 && BlockDecodePool.HelperBlocks == before; i++)
        {
            rig.Decode(int.MaxValue);
        }

        BlockDecodePool.HelperBlocks.Should().BeGreaterThan(before, "a helper decoded at least one block of a parallel decode");
    }

    [Fact]
    public void A_helper_fault_on_a_block_decode_is_handed_to_the_caller()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: no helper thread");
        var rig = new Rig(27, 52, 1.0, 11);
        rig.Code.BlockCount.Should().BeGreaterThan(2);
        for (int i = 0; i < 4; i++)
        {
            rig.Decode(int.MaxValue);
        }

        InvalidOperationException? caught = null;
        try
        {
            BlockDecodePool.HelperLimitOverride = int.MaxValue;
            for (int attempt = 0; attempt < 50 && caught is null; attempt++)
            {
                rig.Job.ThrowInHelper = true;
                rig.Job.Failed = 0;
                rig.Job.Fault = null;
                try
                {
                    rig.Decode(int.MaxValue);
                }
                catch (InvalidOperationException e)
                {
                    caught = e;
                }
                finally
                {
                    rig.Job.ThrowInHelper = false;
                    rig.Job.Fault = null;
                }
            }
        }
        finally
        {
            BlockDecodePool.HelperLimitOverride = null;
        }

        caught.Should().NotBeNull("a helper took the decode job on the production path and threw");
        caught!.Message.Should().Be("helper fault injected by a test");
        rig.Job.Helpers.Should().Be(0);
        rig.Job.Failed.Should().Be(1);
        rig.Decode(int.MaxValue).Should().BeTrue("the pool still decodes after a helper's fault");
    }

    private sealed class FaultingTaskJob : PoolJob
    {
        internal readonly int[] Ran = new int[24];
        internal bool FaultInHelperTask;

        // A helper holds its fault until the caller has run a task: left to chance, helpers could claim every task before the caller claimed one. There are more tasks than helpers, so one is always left for it.
        internal readonly ManualResetEventSlim CallerRan = new();

        internal override void Run(int index, PoolScratch scratch, bool helper)
        {
            double sum = 0;
            for (int i = 0; i < 50000; i++)
            {
                sum += Math.Sqrt(i + index);
            }

            if (FaultInHelperTask && helper && !double.IsNaN(sum))
            {
                CallerRan.Wait();
                throw new InvalidOperationException("pooled task fault injected by a test");
            }

            Ran[index] = 1;
            if (!helper)
            {
                CallerRan.Set();
            }
        }
    }

    [Fact]
    public void A_fault_in_a_pooled_task_other_than_a_block_decode_is_handed_to_the_caller()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: no helper thread");
        var job = new FaultingTaskJob { FaultInHelperTask = true };
        InvalidOperationException? caught = null;
        try
        {
            BlockDecodePool.HelperLimitOverride = int.MaxValue;
            for (int attempt = 0; attempt < 30 && caught is null; attempt++)
            {
                Array.Clear(job.Ran);
                job.CallerRan.Reset();
                job.Failed = 0;
                job.Fault = null;
                try
                {
                    BlockDecodePool.Run(job, job.Ran.Length);
                }
                catch (InvalidOperationException e)
                {
                    caught = e;
                }
            }
        }
        finally
        {
            BlockDecodePool.HelperLimitOverride = null;
        }

        caught.Should().NotBeNull("a helper ran a pooled task other than a block decode and its fault reached the caller");
        caught!.Message.Should().Be("pooled task fault injected by a test");
        job.Failed.Should().Be(1);
        job.Fault.Should().BeOfType<InvalidOperationException>();
        job.Ran.Should().Contain(1, "the caller's tasks still ran");
        job.Fault = null;
        job.Failed = 0;
        job.FaultInHelperTask = false;
        Array.Clear(job.Ran);
        BlockDecodePool.Run(job, job.Ran.Length);
        job.Ran.Should().OnlyContain(x => x == 1, "the pool still runs pooled tasks after a task fault");
    }

    [Fact]
    public void A_noisy_payload_is_reported_the_same()
    {
        // Noisy enough that blocks fail on some runs.
        var rig = new Rig(27, 52, 1.9, 3);
        rig.Code.BlockCount.Should().BeGreaterThan(2);
        bool serial = rig.Decode(0);
        byte[] serialGuess = (byte[])rig.Guess.Clone();
        bool parallel = rig.Decode(int.MaxValue);
        parallel.Should().Be(serial);
        rig.Guess.Should().Equal(serialGuess);
    }

    [Fact]
    public void Several_receivers_decoding_at_once_each_get_the_serial_result()
    {
        int callers = 6;
        var rigs = new Rig[callers];
        var expected = new (bool All, byte[] Info, byte[] Guess)[callers];
        for (int i = 0; i < callers; i++)
        {
            rigs[i] = new Rig(i % 2 == 0 ? 27 : 31, 52, 1.0 + (0.1 * i), 10 + i);
            bool all = rigs[i].Decode(0);
            expected[i] = (all, (byte[])rigs[i].Info.Clone(), (byte[])rigs[i].Guess.Clone());
        }

        var failures = new List<string>();
        var threads = new Thread[callers];
        for (int i = 0; i < callers; i++)
        {
            int n = i;
            threads[i] = new Thread(() =>
            {
                for (int repeat = 0; repeat < 8; repeat++)
                {
                    bool all = rigs[n].Decode(int.MaxValue);
                    if (all != expected[n].All || !rigs[n].Info.AsSpan().SequenceEqual(expected[n].Info) || !rigs[n].Guess.AsSpan().SequenceEqual(expected[n].Guess))
                    {
                        lock (failures)
                        {
                            failures.Add($"caller {n} repeat {repeat}");
                        }
                    }
                }
            });
        }

        foreach (Thread t in threads)
        {
            t.Start();
        }

        foreach (Thread t in threads)
        {
            t.Join();
        }

        failures.Should().BeEmpty();
    }

    [Fact]
    public void The_helpers_are_bounded_by_the_cores_and_by_three()
    {
        BlockDecodePool.HelperThreads.Should().BeLessThanOrEqualTo(BlockDecodePool.MaxHelperThreads);
        BlockDecodePool.HelperThreads.Should().BeLessThan(Math.Max(Environment.ProcessorCount, 1));
    }

    [Fact]
    public void A_warm_decode_allocates_nothing()
    {
        var rig = new Rig(27, 52, 1.0, 5);
        for (int i = 0; i < 4; i++)
        {
            rig.Decode(int.MaxValue);
        }

        AllocationMeasure.Minimum(() => rig.Decode(int.MaxValue)).Should().Be(0);
    }
}
