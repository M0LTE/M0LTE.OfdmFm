using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>A worker whose stream has nothing new to do goes on to the next stream that is ready, instead of reporting that there is no work.</summary>
[Collection("Station streaming")]
public class StationStreamPickTests
{
    [Fact]
    public void A_stream_with_nothing_new_to_do_hands_the_slice_to_a_newer_ready_stream_in_the_same_call()
    {
        var builder = new StreamBuilder().Silence(1.5);
        Placed older = builder.Add(TestBurst.Data(2, 1, 12, [TestBurst.Datagram(1, 40)], symbols: 40));
        builder.Add(TestBurst.Data(3, 1, 12, [TestBurst.Datagram(2, 30)], symbols: 40));
        builder.Silence(1.0);
        float[] samples = builder.ToArray();

        var station = new Station(1, new Random(5)).WithIdentity("M0LTE");
        station.SetExternalBusy(true);
        station.WorkerCount = 2;
        bool hold = true;

        // The older burst's capture is held open once all its audio is in, so that after its last step it has nothing new to do.
        station.HoldCaptureOpen = start => hold && start == older.Start;
        int finished = 0;
        station.BurstFinished += _ => finished++;

        // Read both headers, and give the older burst's stream a worker before its burst ends, so that it streams and does not fall back to the queue.
        int at = 0;
        while (at < samples.Length && station.StreamsInProgress < 2)
        {
            int n = Math.Min(480, samples.Length - at);
            station.Push(samples.AsSpan(at, n));
            at += n;
            station.DeliverResults();
            while (station.HeaderJobPending)
            {
                station.RunOne().Should().BeTrue();
                station.DeliverResults();
            }

            if (station.StreamsInProgress == 1 && station.StreamedBursts == 0)
            {
                station.RunOne().Should().BeTrue();
            }
        }

        station.StreamsInProgress.Should().Be(2, "both bursts hold a stream");
        station.StreamedBursts.Should().Be(1, "only the older stream has begun; the newer one waits for a worker");

        int calls = 0;
        while (station.RunOne())
        {
            calls++;
            calls.Should().BeLessThan(100000);
        }

        station.StreamedBursts.Should().Be(2, "the newer stream began in the same run of calls, the older having no progress to make");
        station.HasWork.Should().BeFalse();

        hold = false;
        station.Push(samples.AsSpan(at, Math.Min(480, samples.Length - at)));
        for (int guard = 0; guard < 100000 && finished < 2; guard++)
        {
            station.DeliverResults();
            if (!station.RunOne() && !station.HasWork)
            {
                station.Push(new float[480]);
            }
        }

        finished.Should().Be(2, "both bursts finished once the hold was lifted");
        station.StreamsInProgress.Should().Be(0);
    }
}
