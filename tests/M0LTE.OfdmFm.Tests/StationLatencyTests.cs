using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Station latency milestones on a replayed audio clock: the burst known, the job queued after the post pad and block boundary, the receive done and the datagram handed up. Deterministic on an inline station with small blocks, with no real waits.
/// </summary>
public class StationLatencyTests
{
    [Fact]
    public void The_job_is_queued_after_the_post_pad_and_the_datagram_is_raised_after_the_receive()
    {
        const int block = 120;
        TestBurst burst = TestBurst.Data(1, 0, 12, [TestBurst.Datagram(7, 60)], symbols: 12);
        float[] capture = TrackedReceiverBenchmark.Impair(burst, 0, 0, 48);
        int start = TrackedReceiverBenchmark.Pad + burst.Lead;
        long end = start + PayloadReceiver.SamplesNeeded(burst.Header);
        var station = new Station(1, new Random(1), runJobsInline: true).WithIdentity("M0LTE");
        station.SetExternalBusy(true);

        long receivingEnd = -1;
        long queuedSample = -1;
        long workerStartSample = -1;
        long receiveDoneSample = -1;
        long receivedSample = -1;
        int queued = 0;
        int done = 0;
        int received = 0;
        station.Receiving += e => receivingEnd = (long)Math.Round(e.ExpectedEndSeconds * 48000);
        station.BurstQueued = s =>
        {
            if (s == start)
            {
                queued++;
                queuedSample = station.SampleCount;
            }
        };
        station.JobStarting = job =>
        {
            if (!job.IsHeader && job.Start == start)
            {
                workerStartSample = station.SampleCount;
            }
        };
        station.ReceiveDone = s =>
        {
            if (s == start)
            {
                done++;
                receiveDoneSample = station.SampleCount;
            }
        };
        station.Received += _ =>
        {
            received++;
            receivedSample = station.SampleCount;
        };

        var stream = new float[capture.Length + (2 * 48000)];
        capture.CopyTo(stream, 0);
        for (int at = 0; at < stream.Length; at += block)
        {
            station.Push(stream.AsSpan(at, Math.Min(block, stream.Length - at)));
        }

        station.DeliverResults();

        receivingEnd.Should().BeGreaterThan(0);
        receivingEnd.Should().BeCloseTo(end, 2 * BurstRenderer.SymbolSamples, "the stated end is the burst's real end within one symbol");
        queued.Should().Be(1);
        done.Should().Be(1);
        received.Should().Be(1);
        queuedSample.Should().BeGreaterThanOrEqualTo(receivingEnd + Station.PostPadSamples, "the post pad is in before the job is queued");
        queuedSample.Should().BeLessThan(receivingEnd + Station.PostPadSamples + block + 1, "and the next block boundary queues it");
        workerStartSample.Should().BeGreaterThanOrEqualTo(queuedSample);
        receiveDoneSample.Should().BeGreaterThanOrEqualTo(workerStartSample);
        receivedSample.Should().BeGreaterThanOrEqualTo(receiveDoneSample);
    }
}
