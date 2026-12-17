using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

[CollectionDefinition("Helper pool", DisableParallelization = true)]
public class HelperPoolCollection;

/// <summary>A receive that fails is still one worker's receive when its opening is measured: with every other core busy, no pool helper joins.</summary>
[Collection("Helper pool")]
public class StationFailedOpeningWorkerTests
{
    [Fact]
    public void A_failed_payloads_opening_measure_is_counted_as_a_worker_so_no_helper_joins_when_the_cores_are_busy()
    {
        Assert.SkipWhen(BlockDecodePool.HelperThreads == 0, "one processor: every receive is serial");
        const int Bursts = 6;
        var builder = new StreamBuilder().Silence(1.5);
        for (int i = 0; i < Bursts; i++)
        {
            TestBurst burst = TestBurst.Data(2, 1, 12, [TestBurst.Datagram(i + 1, 40)], symbols: 40);

            // The opening and header intact, the payload gone: the header reads and the payload cannot decode.
            int keep = burst.Lead + (12 * BurstRenderer.SymbolSamples);
            Array.Clear(burst.Audio, keep, burst.Audio.Length - keep);
            builder.Add(burst);
            builder.Silence(0.5);
        }

        builder.Silence(1.0);
        float[] samples = builder.ToArray();

        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 1;
        station.StreamBursts = false;
        int failed = 0;
        station.BurstFinished += e =>
        {
            if (!e.Decoded)
            {
                failed++;
            }
        };

        // Every core but this worker's is busy with other receives.
        int others = Environment.ProcessorCount - 1;
        long tasksBefore = BlockDecodePool.HelperTasks;
        BlockDecodePool.NoteWorker(others);
        try
        {
            int at = 0;
            while (at < samples.Length)
            {
                int n = Math.Min(1440, samples.Length - at);
                station.Push(samples.AsSpan(at, n));
                at += n;
                while (station.RunOne())
                {
                    station.DeliverResults();
                }
            }

            station.DeliverResults();
        }
        finally
        {
            BlockDecodePool.NoteWorker(-others);
        }

        failed.Should().Be(Bursts, "every payload failed and its opening was measured");
        (BlockDecodePool.HelperTasks - tasksBefore).Should().Be(0, "with every other core busy the worker's own count fills the cores, so no helper took part");
    }
}
