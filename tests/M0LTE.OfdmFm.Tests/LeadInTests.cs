using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The lead-in learned per neighbour (packet-net/pdn-soundmodem#890, M0LTE.OfdmFm#123): what must not make it grow, and the Lead item's place in a full burst.</summary>
public class LeadInTests
{
    [Fact]
    public void A_Lead_Item_That_Does_Not_Fit_Beside_A_Full_Size_Datagram_Waits_For_The_Next_Burst()
    {
        // At first contact the burst is at the slowest format, whose largest datagram is a few hundred bytes, so a datagram of that size fills the burst. The far end's measurements are put in place as if it had seen three bursts.
        var rig = new SimRig(2);
        rig.RunTo(1);
        Station a = rig.Stations[0];
        LinkNeighbour nb = a.Adaptation.NeighbourAt(2, a.Seconds);
        nb.LeadSeenCount = Station.LeadWindow;
        nb.LeadSeenMin = 0;
        nb.LeadSeenLast = 0;
        int room = Station.DatagramRoomFor(StandardFormats.FirstContact);
        room.Should().BeInRange(1, 1000);

        rig.Send(1, 2, 1, room).Should().Be(SendResult.Accepted);
        rig.Run(40);
        rig.Nodes[1].Received.Should().Contain(r => r.Data.SequenceEqual(SimRig.Datagram(1, room)), "the full-size datagram goes, and the Lead item is left out of its burst");
        a.LeadItemsSent.Should().Be(0, "the item did not fit beside it");

        rig.Send(1, 2, 2).Should().Be(SendResult.Accepted);
        rig.Run(40);
        a.LeadItemsSent.Should().Be(1, "it goes in the next burst that has room");
        rig.Stations[1].LeadItemsRead.Should().Be(1);
    }

    [Fact]
    public void Two_Hours_Of_Ordinary_Loss_Do_Not_Grow_The_Lead_In()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: two hours of simulated traffic over heavy impulses and a hidden station, four seeds each");

        string[] ids = ["impulses-heavy", "hidden-impulses"];
        var jobs = ids.SelectMany(id => Enumerable.Range(1, 4).Select(seed => (Id: id, Seed: seed))).ToList();
        var found = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, job =>
        {
            LossSpec spec = LossScenarios.All().Single(s => s.Id == job.Id) with { TrafficSeconds = 7200 };
            LossScenarios.Run(spec, job.Seed, atEnd: rig =>
            {
                int grown = 0;
                for (int i = 0; i < rig.Stations.Count; i++)
                {
                    for (int j = 1; j <= rig.Stations.Count; j++)
                    {
                        if (j != i + 1 && rig.Stations[i].LeadFor(j) != BurstRenderer.DefaultLeadSamples)
                        {
                            grown++;
                        }
                    }
                }

                int lengthened = rig.Stations.Sum(s => s.LeadsLengthened);
                int trials = rig.Stations.Sum(s => s.LeadTrials);
                int kept = rig.Stations.Sum(s => s.LeadTrialsKept);
                found.Add(string.Create(CultureInfo.InvariantCulture, $"LEADLONG {job.Id} seed {job.Seed} trials {trials} lengthened {lengthened} kept {kept} grown {grown}"));
            });
        });

        foreach (string line in found.OrderBy(l => l, StringComparer.Ordinal))
        {
            Hostile.Say(line);
        }

        // 19 December 2026, M0LTE.OfdmFm#133: lost answers now count whatever the rate, while none of the neighbour's own bursts fail across the run, and a run longer than three is needed where the
        // neighbour's bursts fail here more often than the margin settles at. Without that longer run, three of these eight runs grew a lead-in. The trial on a long opening ran once in the eight runs and
        // was not kept; before a full opening recommended at the lead-in barred it, the trials ran 1 to 3 times a run and one of the eight was kept.
        found.Should().OnlyContain(l => l.EndsWith(" lengthened 0 kept 0 grown 0", StringComparison.Ordinal), "ordinary loss, however heavy, comes both ways, and a longer lead-in does not make the neighbour read a full opening");
    }
}
