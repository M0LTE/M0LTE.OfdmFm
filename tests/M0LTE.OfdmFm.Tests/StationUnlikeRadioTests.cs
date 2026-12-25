using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Evidence for packet-net/pdn-soundmodem#885 and #886 (unlike radios), not a specification. A wide station and one whose receive audio is cut at 3 kHz exchange datagrams for a few minutes of simulated time over
/// a good path; what the stations do with the cut is recorded and pinned as it is today. The adaptation rules are not changed here: when a later change moves these numbers, the test is to be re-read, not
/// bent to pass. Step 5 recorded it with no lone reports; step 6 runs it again with reports flowing. Gated (<c>SM_MASK_GATE=1</c>): each case is about a minute of processor time.
/// </summary>
public class StationUnlikeRadioTests
{
    /// <summary>
    /// What a run did, for the bursts the wide station sent to the narrow one ("to narrow") and the other way ("to wide"): how many went, which (by order sent) were lost, how many went at a format that reaches above 3 kHz,
    /// the format of the last burst, the narrow station's estimate of the path from the wide one at 2 kHz and 6 kHz, in dB, the lone reports each station sent (step 6) and the hints the wide station was given that a burst was heard and not decoded.
    /// </summary>
    public sealed record Outcome(int ToNarrowSent, string ToNarrowLost, int ToNarrowAbove3k, int ToNarrowLast, int ToWideSent, string ToWideLost, int ToWideAbove3k, int ToWideLast, int Estimate2k, int Estimate6k, int ReportsByWide, int ReportsByNarrow, int FailedHints);

    /// <summary>
    /// What the four waveforms of a case (<see cref="UnlikeRadioTable.NumberPairs"/>) gave together: the format of the last burst each way, the most datagrams either way may lose of 160, and the narrow station's estimate of the path at 2 and 6 kHz, the mean of the four.
    /// </summary>
    public sealed record Expectation(int ToNarrowLast, int ToWideLast, int MostLost, double Estimate2k, double Estimate6k);

    private static Outcome Run(double gain, double? narrowReceiveHz, int pairs, int[] numbers)
    {
        var rig = new SimRig(2, 4800, 1, 0.004, gain, numbers: numbers);
        rig.Nodes[1].ReceiveLowPassHz = narrowReceiveHz;
        if (narrowReceiveHz is not null)
        {
            // The sound card's noise after the cut (M0LTE.OfdmFm#151). A weaker path here is a quieter burst, so the floor follows it down and stays as far under the burst.
            rig.Nodes[1].SoundCardFloorDbBelowFullScale = SimRig.SoundCardFloorDb - (20 * Math.Log10(gain));
        }

        // Where the narrow station read each of the wide station's data bursts from, for the record: format, samples before the found start.
        var windows = new Dictionary<long, int>();
        var reads = new List<string>();
        rig.Stations[1].WindowChosen = (index, early) => windows[index] = early;
        rig.Stations[1].BurstApplied = (start, _, header, _) =>
        {
            if (header.Kind == BurstKind.Data && header.Sender == rig.Stations[0].StationNumber)
            {
                reads.Add($"{reads.Count}:{header.Format}@{(windows.TryGetValue(start, out int early) ? early : -1)}");
            }
        };
        rig.RunTo(6);
        for (int i = 0; i < pairs; i++)
        {
            rig.Send(1, 2, 1000 + i).Should().Be(SendResult.Accepted);
            rig.Run(4);
            rig.Send(2, 1, 2000 + i).Should().Be(SendResult.Accepted);
            rig.Run(4);
        }

        rig.Run(10);
        (int Sent, string Lost, int Above, int Last) Direction(SimNode from, SimNode to)
        {
            var got = to.Received.Select(r => r.Data).ToList();
            var lost = new List<int>();
            int wide = 0;
            int index = 0;
            foreach ((long _, TransmittedEvent e) in from.Transmitted)
            {
                if (!got.Any(d => d.SequenceEqual(SimRig.Datagram((int)e.Tag.Value, 30))))
                {
                    lost.Add(index);
                }

                if (StandardFormats.Describe(e.Format!.Value).TopHz > 3000)
                {
                    wide++;
                }

                index++;
            }

            return (from.Transmitted.Count, string.Join(",", lost), wide, from.Transmitted[^1].Event.Format!.Value);
        }

        Hostile.Say($"unlike radios, gain {gain}, cut {narrowReceiveHz ?? 0}: the wide station's data bursts as the narrow one read them (index:format@samples early): {string.Join(" ", reads)}");
        var toNarrow = Direction(rig.Nodes[0], rig.Nodes[1]);
        var toWide = Direction(rig.Nodes[1], rig.Nodes[0]);
        rig.Stations[1].Adaptation.TryGetNeighbour(numbers[0], out LinkNeighbour? narrowsView).Should().BeTrue();
        int At(double hz) => (int)Math.Round(narrowsView!.EstimateDb[(int)Math.Round(hz / 23.4375) - 9]);
        return new Outcome(toNarrow.Sent, toNarrow.Lost, toNarrow.Above, toNarrow.Last, toWide.Sent, toWide.Lost, toWide.Above, toWide.Last, At(2000), At(6000), rig.Nodes[0].ModemSent.Count, rig.Nodes[1].ModemSent.Count, rig.Nodes[0].NotDecoded.Count);
    }

    private static void Gate() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: minutes of simulated traffic between unlike radios, about a minute of processor time each");

    // What a run of 40 datagrams each way gave, measured on 2026-11-26 (build 0.1.0, step 5; step 6 added the last three figures and left every other one as it was, the mute after a station's own transmission having been shortened by then),
    // and again on 27 November 2026 with link addresses: every burst is a few bytes longer (its block of items), which moved which bursts were lost and a few other figures. What did not move: the same bursts go at the same ceilings of formats,
    // each loss is reported at once and named in a hint, nothing arrives twice, and the control loses nothing. "Lost" is the index, in the order sent, of each burst whose datagram never arrived.
    // 27 November 2026, packet-net/pdn-soundmodem#918: the rules were given a placeholder above each burst's band as if it were a measurement, which held every estimate down above 1.5 kHz after any narrow burst. With NaN there instead
    // every row moved, and the old figures are kept beside each new one below ("was"). The same invariants hold on every row: each loss is reported at once and named in a hint (lost bursts equal hints), nothing arrives twice, the control loses nothing.
    // 23 December 2026, M0LTE.OfdmFm#158: formats are renumbered (low edge, top edge, rung); a format the notes name by its old number is written
    // FirstList.Old(n) in the expected outcome. The header is four bits longer, which moves an estimate by a decibel or so on these single-seed records.
    public static TheoryData<double, double, Expectation> Cases => new()
    {
        // A good path: the narrow station is sent formats up to 6.5 and 8 kHz wide for 39 of 40 bursts and loses eight of them (four before link addresses, six before packet-net/pdn-soundmodem#899), spread right through the run, and each is reported at once and named in a hint (12 reports from the narrow
        // station, one other, and the wide station's one; 8 hints). It hears the wide station's fast formats well enough to settle on 28 (48.5 kbit/s, band 0) and 61 and 62 (band 1) for it, and 70 kbit/s the other way, where nothing is lost. Its estimate of the path from the wide station falls from 41 dB at 2 kHz to 19 dB at 6 kHz: it does know.
        // 28 November 2026, packet-net/pdn-soundmodem#899: the wait moved the timing, two more bursts were lost and each was named in a hint; the formats it is sent and the other way are unchanged.
        // 17 December 2026, M0LTE.OfdmFm#109: re-recorded. The learned band (#47) keeps the wide station in the band the narrow station learned: 2 lost (was 8), the last burst at format 127 (was 28), 5 reports from the narrow station (was 12), 2 hints (was 8). Lost bursts still equal hints, nothing arrives twice.
        // 23 December 2026, M0LTE.OfdmFm#152 (receive window): re-recorded; was Outcome(40, "2,36", 39, 127, 40, "", 40, 31, 37, 14, 0, 5, 2). The 3 kHz cut is at the narrow station's receiver, where it takes signal and noise
        // alike; what it cost was the late start a low-pass gives the burst finder, which capped every tone. Read from the window's start the narrow station's estimate is 55 dB at 2 kHz and 47 at 6 kHz (was 37 and 14), no band
        // is learned, nothing is lost (was 2), the last burst goes at format 31 (was 127), and one report and no hint are sent (was 5 and 2). The cut row now matches the control but for a decibel or two.
        // 23 December 2026, M0LTE.OfdmFm#151: re-recorded with the sound card's noise after the cut; was Outcome(40, "", 39, 31, 40, "", 40, 31, 55, 47, 0, 1, 0). The estimate is 16 dB lower at 6 kHz than at 2,
        // the last burst goes at format 95 (the 5 kHz band) and there are two reports. Nothing is lost.
        // 24 December 2026, M0LTE.OfdmFm#158: now the mean over four waveforms; nothing lost. The figures of one waveform before it: new Outcome(40, "", 39, FirstList.Old(95), 40, "", 40, 31, 53, 37, 0, 2, 0).
        // 24 December 2026, M0LTE.OfdmFm#158: the last burst goes at format 61 (44.4 kbit/s; was 95, 43.3), a 6.5 kHz format that holds on the carriers under the learned 5 kHz. The estimate reads 56 dB
        // and 38 (was 53 and 37). Still nothing lost.
        // 25 December 2026, M0LTE.OfdmFm#158: an edge is a wall, and this corner is none: the top format on all four waveforms (was 61, 44.4 kbit/s). Nothing lost.
        { 1.0, 3000, new Expectation(31, 31, 1, 53.5, 38.75) },

        // A weaker path (20 dB down): the same pattern, five lost of 40 one way and none the other.
        // 28 November 2026, #899: five lost (was five, different bursts), 5 hints, the narrow station's estimate 33 dB at 2 kHz and 20 at 6 kHz (was 35 and 18).
        // 17 December 2026, M0LTE.OfdmFm#109: re-recorded. The pin was already stale at #46, before the learned band, which moved it to bursts 3,12,19,21,35 at format 60 (still 5 lost); #47 then kept the sender in the learned band: nothing lost (was 5), the last burst at format 94 (was 28), 3 reports, no hints.
        // 23 December 2026, M0LTE.OfdmFm#152 (receive window): re-recorded; was Outcome(40, "", 39, 94, 40, "", 40, 30, 35, 20, 0, 3, 0). As the row above: the estimate is 37 dB at 2 kHz and 28 at 6 kHz (was 35 and 20), the last burst
        // goes at format 30 (was 94), the same as the other direction. One burst of the 40 is lost (index 18) and named in a hint, with 2 reports (was none lost, 3 reports). Format 30 is sent at
        // full drive, so its window is chosen, and at this level it is on its edge. The run prints where each burst was read from: burst 18 was read 30 early, as 10 others at format 30 were
        // (10 early 11 times, 20 early 11 times, never from the found start). Behind a low-pass every start from 10 early on reads alike to within a few tenths of a decibel, so the choice
        // among them falls where the noise puts it; why this one burst failed at 30 early is not established. With every burst read 20 early (the first form of this change) this row lost nothing.
        // 23 December 2026, M0LTE.OfdmFm#151: re-recorded with the noise after the cut (65 dB under the burst); was Outcome(40, "18", 39, 30, 40, "", 40, 30, 37, 28, 0, 2, 1). Burst 36 is lost too, and named.
        // 24 December 2026, M0LTE.OfdmFm#158: now the mean over four waveforms; 3 and 1 of 160 lost, 8 and none once #174 was in (one waveform before: 2 of 40). The figures of one waveform before it: new Outcome(40, "18,36", 39, 30, 40, "", 40, 30, 37, 27, 0, 3, 2).
        // 24 December 2026, M0LTE.OfdmFm#158, all 2048 formats and a margin over what the decoder needs: one rung slower both ways (was 30 and 30).
        { 0.1, 3000, new Expectation(29, 29, 8, 36, 28) },

        // A path 30 dB down. Now the narrow station is sent formats above 3 kHz 39 times of 40, settling at 25 (was: its estimate showed nothing above 3 kHz, -4 dB at 6 kHz, and the wide station settled on the 3 kHz band, format 158, 22.4 kbit/s, losing nothing), loses 2 of 40 (bursts 8 and 13), each named in a hint, and its estimate at 6 kHz is 13 dB.
        // 28 November 2026, #899: the same two bursts are lost and named; the estimate at 2 kHz is 26 dB (was 24).
        // 17 December 2026, M0LTE.OfdmFm#109: re-recorded. This single noisy seed wanders across unrelated changes: it did not move at #47; #52 moved it to 10,27,28 at format 92; #63 through #107 gave 10,24,27,28 at format 25; #116 to #120 gave 10,27,28 at format 92 again. It is now 1 worse than the old pin (was 2 of 40, bursts 8 and 13), each loss named in a hint, with 6 reports from the narrow station. Over seeds 1 to 8 this case delivers 612 of 640 against 623 of 640 before #47, slightly worse, tracked in M0LTE.OfdmFm#128.
        // 23 December 2026, M0LTE.OfdmFm#152 (receive window): re-recorded; was Outcome(40, "10,27,28", 39, 92, 40, "", 40, 26, 26, 10, 0, 6, 3). As the rows above: nothing is lost (was 3), the estimate is 25 dB at 2 kHz and 18 at
        // 6 kHz (was 26 and 10), the last burst goes at format 26 (was 92), the same as the other direction, with one report and no hint (was 6 and 3).
        // 23 December 2026, M0LTE.OfdmFm#151: re-recorded with the noise after the cut; only the estimate at 6 kHz moved, 18 to 17.
        // 24 December 2026, M0LTE.OfdmFm#158: now the mean over four waveforms; 1 and 0 of 160 lost. The figures of one waveform before it: new Outcome(40, "", 39, 26, 40, "", 40, 26, 25, 17, 0, 1, 0).
        { 0.03, 3000, new Expectation(26, 26, 4, 25, 17.75) },

        // The control: no cut, a good path: nothing lost either way, and the same ceiling of formats.
        // 28 November 2026, #899: the narrow station's estimate is 56 dB at 2 kHz and 49 at 6 kHz (was 54 and 46); nothing is lost.
        // 16 December 2026, M0LTE.OfdmFm#106: ReportsByWide is 0 (was 1). The answer to the wide station's datagram is held for the host's datagrams, so the report the narrow station owed rides on that data burst and the redundant lone report is not sent.
        // 24 December 2026, M0LTE.OfdmFm#158: now the mean over four waveforms; nothing lost. The figures of one waveform before it: new Outcome(40, "", 39, 31, 40, "", 40, 31, 56, 49, 0, 1, 0).
        { 1.0, 0, new Expectation(31, 31, 0, 56.25, 48.25) },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Records_Present_Behaviour_Between_A_Wide_Station_And_One_Cut_At_3_kHz(double gain, double cutHz, Expectation expected)
    {
        Gate();
        var outcomes = new List<Outcome>();
        foreach (int[] numbers in UnlikeRadioTable.NumberPairs)
        {
            Outcome o = Run(gain, cutHz == 0 ? null : cutHz, 40, numbers);
            Hostile.Say($"unlike radios, gain {gain}, cut {cutHz}, stations {numbers[0]} and {numbers[1]}: {o}");
            outcomes.Add(o);
        }

        static int Lost(string indexes) => indexes.Length == 0 ? 0 : indexes.Split(',').Length;
        foreach (Outcome o in outcomes)
        {
            (o.ToNarrowSent, o.ToWideSent, o.ToNarrowAbove3k, o.ToWideAbove3k).Should().Be((40, 40, 39, 40), "every datagram goes, and all but the first contact above 3 kHz");
            // 24 December 2026, M0LTE.OfdmFm#158 with #174 in: at 20 dB down one waveform of the four ends a rung slower, at format 29, after its loss
            // 24 December 2026: the rung's allowance is for that row alone; the other rows end at their format on every waveform.
            if (gain == 0.1)
            {
                o.ToNarrowLast.Should().BeOneOf([expected.ToNarrowLast, StandardFormats.Slower(expected.ToNarrowLast, 1)], "the format this direction ends at, or a rung under it");
            }
            else
            {
                o.ToNarrowLast.Should().Be(expected.ToNarrowLast, "the format this direction ends at");
            }
            o.ToWideLast.Should().Be(expected.ToWideLast, "the format the other direction ends at");
            o.FailedHints.Should().Be(Lost(o.ToNarrowLost), "each loss is named in a hint");
        }

        outcomes.Sum(o => Lost(o.ToNarrowLost)).Should().BeLessThanOrEqualTo(expected.MostLost, "to the narrow station");
        outcomes.Sum(o => Lost(o.ToWideLost)).Should().BeLessThanOrEqualTo(expected.MostLost, "to the wide station");
        outcomes.Average(o => o.Estimate2k).Should().BeApproximately(expected.Estimate2k, 1.5, "this records what the rules do today; if a change moves it on purpose, re-read it and update the numbers");
        outcomes.Average(o => o.Estimate6k).Should().BeApproximately(expected.Estimate6k, 1.5);
    }
}
