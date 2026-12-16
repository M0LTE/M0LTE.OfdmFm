using System.Collections.Concurrent;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Stress: the audio thread pushes a long stream of many short bursts in random block sizes while real worker threads concurrently
/// call HasWork and RunOne. The workers must never see the audio thread's burst table change under them, and every burst must settle
/// without a worker exception; the same stream is run at fixed seeds, no timing sleeps.
/// </summary>
[Collection("Station streaming")]
public class StationStreamingStressTests
{
    private const int Workers = 3;

    [Fact]
    public void Real_workers_and_the_audio_thread_run_many_bursts_without_a_racing_burst_table()
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            var builder = new StreamBuilder().Silence(1.0).Noise(0.005, seed);
            const int count = 80;
            for (int i = 0; i < count; i++)
            {
                builder.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(i + 1, 20)], burstNumber: i % 8, symbols: 12));
                builder.Silence(0.12);
            }

            builder.Silence(1.0).Noise(0.005, seed + 20);
            float[] samples = builder.ToArray();

            var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
            station.SetExternalBusy(true);
            station.WorkerCount = Workers;
            var wake = new SemaphoreSlim(0);
            station.WorkAvailable += () => wake.Release();
            var exceptions = new ConcurrentBag<Exception>();
            var received = new ConcurrentDictionary<string, byte>();
            station.Received += e =>
            {
                lock (received)
                {
                    received.TryAdd(Convert.ToHexString(e.Datagram.Span), 0);
                }
            };
            int stop = 0;
            var threads = new Thread[Workers];
            for (int w = 0; w < Workers; w++)
            {
                threads[w] = new Thread(() =>
                {
                    while (Volatile.Read(ref stop) == 0)
                    {
                        try
                        {
                            if (station.HasWork)
                            {
                                station.RunOne();
                            }
                            else
                            {
                                if (wake.Wait(0))
                                {
                                }

                                Thread.Yield();
                            }
                        }
                        catch (Exception e)
                        {
                            exceptions.Add(e);
                            return;
                        }
                    }
                })
                {
                    IsBackground = true,
                    Name = "streaming stress worker " + w,
                };
                threads[w].Start();
            }

            var blocks = new Random((seed * 7919) + 13);
            int at = 0;
            while (at < samples.Length)
            {
                int n = Math.Min(blocks.Next(240, 2881), samples.Length - at);
                station.Push(samples.AsSpan(at, n));
                at += n;
            }

            var silence = new float[480];
            for (int guard = 0; guard < 2000 && (station.BurstsInFlight > 0 || station.HasWork); guard++)
            {
                station.Push(silence);
                station.DeliverResults();
                Thread.Yield();
            }

            Volatile.Write(ref stop, 1);
            for (int w = 0; w < Workers; w++)
            {
                wake.Release();
            }

            foreach (Thread thread in threads)
            {
                thread.Join(TimeSpan.FromSeconds(60)).Should().BeTrue("a stress worker did not stop");
            }

            exceptions.Should().BeEmpty($"seed {seed}");
            station.BurstsInFlight.Should().Be(0, $"seed {seed}");
            station.StreamedBursts.Should().BeGreaterThan(0, $"seed {seed}: the streaming path ran");
            received.Count.Should().BeGreaterThan(0, $"seed {seed}");
        }
    }
}
