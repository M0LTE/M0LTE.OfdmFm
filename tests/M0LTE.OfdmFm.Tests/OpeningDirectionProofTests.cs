using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// packet-net/pdn-soundmodem#991, the direction of the 2 kHz and 1 kHz opening rule. One receiver is cut at 2 kHz and the other is wide. The cut station measures the path from the wide
/// one as cut, which says nothing about its own transmissions: those go to a wide receiver, and the wide station tells it to send fast formats. After the cut is learned, the cut station is
/// handed three low-rate 2 kHz-band bursts for the wide station, and the wide station three for it (one a minute may be the widening probe); all six must go on the older 3 kHz opening, not on the 2 kHz one. Run with the cut at
/// station 2 the old rule sent the cut station's bursts on the 2 kHz opening on every seed. With the cut at station 1 the proof only shows no regression: in the simulation that station
/// never has the neighbour's payload-band capability usable, so it sent the older opening under either rule.
/// Gated like the other simulated-traffic proofs: <c>SM_MASK_GATE=1</c>.
/// </summary>
public class OpeningDirectionProofTests
{
    private const int TwoKilohertzFormat = (5 * StandardFormats.Rungs) + 20;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_station_whose_own_receiver_is_cut_sends_the_older_opening_to_a_wide_receiver(int cutIndex)
    {
        Hostile.Gate();
        int wideIndex = 1 - cutIndex;
        foreach (int seed in LossScenarios.Seeds)
        {
            var rig = new SimRig(2, seed: seed);
            rig.Nodes[cutIndex].ReceiveLowPassHz = 2000;
            var openings = new List<(double At, FormatOpening Opening)>[2] { [], [] };
            for (int i = 0; i < 2; i++)
            {
                int listener = i;
                rig.Stations[i].CandidateJudged = (index, opening, read, at) =>
                {
                    if (read)
                    {
                        openings[listener].Add((at / 48000.0, opening));
                    }
                };
            }

            int tag = 0;
            rig.RunTo(6);
            for (double at = 6; at < 120; at += 3)
            {
                rig.RunTo(at);
                int from = ((int)(at / 3) & 1) == 0 ? 1 : 2;
                rig.Send(from, 3 - from, ++tag);
            }

            rig.RunTo(125);
            int other = wideIndex + 1;
            rig.Stations[cutIndex].Adaptation.BandTopFor(other).Should().BeGreaterThanOrEqualTo(5, $"seed {seed}: the cut station has measured the path from the wide one as cut");
            rig.Stations[cutIndex].Adaptation.ToldBandFor(other).Should().BeLessThan(5, $"seed {seed}: the wide station tells it to send a fast format");

            double start = 125;
            int[] before = [openings[0].Count, openings[1].Count];
            for (int i = 0; i < 3; i++)
            {
                for (int from = 0; from < 2; from++)
                {
                    rig.Stations[from].Send(SimRig.Datagram(++tag, 30), SimRig.Address(2 - from), SimRig.Address(from + 1), LinkProtocol.NoLayer3, new HostTag(tag), format: TwoKilohertzFormat)
                        .Should().Be(SendResult.Accepted);
                }

                rig.RunTo(start + ((i + 1) * 8));
            }

            // what each station read: the wide one reads the cut one's bursts, the cut one reads the wide one's
            for (int listener = 0; listener < 2; listener++)
            {
                List<FormatOpening> forced = [.. openings[listener].Skip(before[listener]).Where(o => o.At >= start).Select(o => o.Opening)];
                forced.Should().NotBeEmpty($"seed {seed}: station {listener + 1} read the forced bursts");
                forced.Should().NotContain(o => o == FormatOpening.UpTo2000Hz || o == FormatOpening.UpTo1000Hz, $"seed {seed}: the cut is in the other direction, so station {listener + 1} is sent the older opening");
                Hostile.Say($"# opening direction proof, cut station {cutIndex + 1}, seed {seed}, read by station {listener + 1}: {string.Join(",", forced)}");
            }
        }
    }
}
