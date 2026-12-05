using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// How far down a path the header of each opening still reads (packet-net/pdn-soundmodem#991, the step-12db fall): a path that has just lost some dB, a burst at a fixed format (three rungs of each of the 6.5, 5 and 4 kHz bands),
/// sent on the band's payload-band opening and, with the neighbour not advertising the bit, on the older one, over the same four seeds and three bursts each. Counts the bursts whose
/// header the far station read. Gated: <c>SM_MASK_GATE=1</c>; prints, and asserts only that the undropped path reads every burst.
/// </summary>
public class OpeningReachTests
{
    private static readonly int[] Bands = [1, 2, 3];
    private static readonly int[] Rungs = [20];
    private static readonly double[] Drops = [0, 9, 12];

    [Fact]
    public void Each_opening_reads_as_far_down_as_the_older_one_it_replaces()
    {
        Hostile.Gate();
        foreach (int band in Bands)
        {
            foreach (int rung in Rungs)
            foreach (double drop in Drops)
            {
                int format = (band * StandardFormats.Rungs) + rung;
                int[] read = new int[2];
                int[] found = new int[2];
                for (int variant = 0; variant < 2; variant++)
                {
                    for (int seed = 1; seed <= 4; seed++)
                    {
                        (int r, int f) = Run(seed, format, drop, unadvertised: variant == 1);
                        read[variant] += r;
                        found[variant] += f;
                    }
                }

                Hostile.Say($"OPENINGREACH band={band} format={format} drop={drop}dB payloadband={read[0]}/12 (found {found[0]}) older={read[1]}/12 (found {found[1]})");
                if (drop == 0)
                {
                    read[0].Should().Be(12, "band {0}: the undropped path reads every payload-band burst", band);
                    read[1].Should().Be(12, "band {0}: the undropped path reads every older-opening burst", band);
                }
            }
        }
    }

    private static (int Read, int Found) Run(int seed, int format, double drop, bool unadvertised)
    {
        // the loss baseline's two-station path: gain 0.004 against noise 0.004
        SimRig rig = HostileScenarios.Make(2, seed, HostileScenarios.Default, false);
        HostileScenarios.Pair(rig, 1, 2, LossScenarios.GoodPathGain);
        rig.Stations[1].PayloadBandOpeningUnadvertised = unadvertised;
        var reads = new List<(double At, FormatOpening Opening)>();
        var judged = new List<(double At, FormatOpening Opening)>();
        rig.Stations[1].CandidateJudged = (index, opening, read, at) =>
        {
            judged.Add((at / 48000.0, opening));
            if (read)
            {
                reads.Add((at / 48000.0, opening));
            }
        };

        int tag = 0;
        rig.RunTo(6);
        for (double at = 6; at < 36; at += 3)
        {
            rig.RunTo(at);
            rig.Send(((int)(at / 3) & 1) == 0 ? 1 : 2, ((int)(at / 3) & 1) == 0 ? 2 : 1, ++tag);
        }

        rig.RunTo(40);
        rig.Channel.StepPath(rig.Nodes[0], rig.Nodes[1], 40 * 48000L, -drop);
        rig.RunTo(41);
        FormatOpening expected = unadvertised ? StandardFormats.Describe(format).Opening : StandardFormats.PayloadBandOpening(format);
        double start = 41;
        int count = 0;
        int foundCount = 0;
        for (int i = 0; i < 3; i++)
        {
            rig.Stations[0].Send(SimRig.Datagram(++tag, 30), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(tag), format: format);
            double from = start + (i * 10);
            rig.RunTo(from + 10);
            if (judged.Any(r => r.At >= from && r.Opening == expected))
            {
                foundCount++;
            }

            if (reads.Any(r => r.At >= from && r.Opening == expected))
            {
                count++;
            }
        }

        return (count, foundCount);
    }
}
