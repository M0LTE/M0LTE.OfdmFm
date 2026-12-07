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
    [InlineData(192, 252, 1.0)]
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
    public void A_fault_in_a_helper_outside_a_block_is_handed_to_the_job_not_thrown()
    {
        var rig = new Rig(27, 52, 1.0, 11);
        BlockDecodeJob job = rig.Job;
        job.Code = rig.Code;
        job.ThrowInHelper = true;
        job.Failed = 0;
        job.Fault = null;
        job.Helpers = 1;
        float[] floats = [];
        byte[] bytes = [];
        BlockDecodePool.HelperRun(job, ref floats, ref bytes);
        job.Fault.Should().BeOfType<InvalidOperationException>();
        job.Failed.Should().Be(1);
        job.Helpers.Should().Be(0);
        job.ThrowInHelper = false;
        job.Fault = null;
        job.Code = null;
        rig.Decode(int.MaxValue).Should().BeTrue("the pool still decodes after a helper's fault");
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
