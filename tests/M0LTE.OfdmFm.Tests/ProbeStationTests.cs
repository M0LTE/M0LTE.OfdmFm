using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>Whole stations and the probe (M0LTE.OfdmFm#158): which bursts carry one, that it is part of the burst's length everywhere, and that what it measures reaches the rules.</summary>
public class ProbeStationTests
{
    private sealed record Heard(int By, long Start, long End, BurstHeader Header);

    private static List<Heard> Listen(SimRig rig)
    {
        var heard = new List<Heard>();
        for (int i = 0; i < rig.Stations.Count; i++)
        {
            int by = i + 1;
            rig.Stations[i].BurstApplied = (start, end, header, _) => heard.Add(new Heard(by, start, end, header));
        }

        return heard;
    }

    private static LinkNeighbour View(SimRig rig, int by, int of)
    {
        rig.Stations[by - 1].Adaptation.TryGetNeighbour(of, out LinkNeighbour? nb).Should().BeTrue();
        return nb!;
    }

    [Fact]
    public void The_First_Bursts_Each_Way_Carry_A_Probe_And_Once_Reports_Pass_The_Rest_Do_Not()
    {
        using var rig = new SimRig(2);
        List<Heard> heard = Listen(rig);
        rig.RunTo(6);
        for (int i = 0; i < 6; i++)
        {
            rig.Send(1, 2, 100 + i).Should().Be(SendResult.Accepted);
            rig.Run(4);
            rig.Send(2, 1, 200 + i).Should().Be(SendResult.Accepted);
            rig.Run(4);
        }

        BurstHeader[] byTwo = [.. heard.Where(h => h.By == 2 && h.Header.Sender == 1).Select(h => h.Header)];
        BurstHeader[] byOne = [.. heard.Where(h => h.By == 1 && h.Header.Sender == 2).Select(h => h.Header)];
        byTwo[0].ProbeFollows.Should().BeTrue();
        byOne[0].ProbeFollows.Should().BeTrue();
        byTwo.TakeLast(3).Should().OnlyContain(h => !h.ProbeFollows);
        byOne.TakeLast(3).Should().OnlyContain(h => !h.ProbeFollows);
        rig.Nodes[0].Received.Should().HaveCount(6);
        rig.Nodes[1].Received.Should().HaveCount(6);
    }

    [Fact]
    public void One_First_Contact_Burst_With_A_Probe_Measures_Every_Tone()
    {
        using var rig = new SimRig(2);
        List<Heard> heard = Listen(rig);
        int probes = 0;
        rig.Stations[1].TraceLevel = TraceLevel.Detail;
        rig.Stations[1].Trace += e => probes += e.ToString()!.Contains("Probe from", StringComparison.Ordinal) ? 1 : 0;
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        while (heard.Count == 0)
        {
            rig.Run(0.1);
        }

        LinkNeighbour nb = View(rig, 2, 1);
        nb.EstimateDb.ToArray().Should().OnlyContain(v => double.IsFinite(v), "the payload used 56 tones and the probe the rest");
        nb.ProbeTop.Should().Be(0);
        nb.Measures.Should().Be(1);
        probes.Should().Be(1);

        // the probe is part of the burst: its end is where the transmission's was
        SimTransmission sent = rig.Nodes[0].Transmissions[0];
        heard[0].End.Should().BeCloseTo(sent.Start + sent.Length, 24);
        (heard[0].End - heard[0].Start).Should().Be((StandardFormats.OpeningSymbols(heard[0].Header.Format) + heard[0].Header.PayloadSymbols + ProbeRenderer.Symbols) * (long)BurstRenderer.SymbolSamples);
    }

    [Fact]
    public void A_Station_With_Nothing_To_Send_Is_Known_From_The_Probe_On_Its_Report()
    {
        using var rig = new SimRig(2);
        List<Heard> heard = Listen(rig);
        rig.RunTo(6);
        rig.Send(1, 2, 1, reportWanted: true).Should().Be(SendResult.Accepted);
        rig.Run(8);
        BurstHeader report = heard.Single(h => h.By == 1 && h.Header.Kind == BurstKind.Report).Header;
        report.ProbeFollows.Should().BeTrue("nothing has said that station 1 has had one");
        LinkNeighbour nb = View(rig, 1, 2);
        nb.ReportFormat.Should().Be(report.Format);
        nb.Measures.Should().Be(0, "that counts bursts with a payload");
        StandardFormats.Rate(nb.Recommended!.Value).Should().BeGreaterThan(20, "a report alone could not have said how good the way back is");
    }

    [Fact]
    public void A_Wall_Is_Not_Crossed_By_The_First_Data_Burst_After_A_Probe()
    {
        for (int seed = 1; seed <= 4; seed++)
        {
            using var rig = new SimRig(2, seed: seed);
            rig.Nodes[1].SetReceiveCurve(new AudioCurve((200, 0), (2500, 0), (2600, -3), (2800, -40), (8000, -60)));
            List<Heard> heard = Listen(rig);
            rig.RunTo(6);
            for (int i = 0; i < 3; i++)
            {
                rig.Send(1, 2, 100 + i, reportWanted: true).Should().Be(SendResult.Accepted);
                rig.Run(6);
            }

            Heard[] data = [.. heard.Where(h => h.By == 2 && h.Header.Kind == BurstKind.Data)];
            data.Should().HaveCount(3, "seed {0}", seed);
            data.Skip(1).Should().OnlyContain(h => StandardFormats.Describe(h.Header.Format).TopHz <= 2750 && h.Header.Format != StandardFormats.FirstContact, "seed {0}", seed);
            rig.Nodes[1].Received.Should().HaveCount(3, "seed {0}", seed);
        }
    }

    [Fact]
    public void A_Capped_Stations_Probe_Is_As_Wide_As_Its_Cap_Permits_And_The_Far_End_Is_Told_No_More()
    {
        using var rig = new SimRig(2, occupiedBandwidthKhz: 11.0);
        List<Heard> heard = Listen(rig);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        while (heard.Count == 0)
        {
            rig.Run(0.1);
        }

        int widest = OccupiedBandwidth.WidestProbe(11.0, OccupiedBandwidth.AssumedPeakDeviationKhz)!.Value;
        widest.Should().BeGreaterThan(0);
        LinkNeighbour nb = View(rig, 2, 1);
        nb.ProbeTop.Should().Be(widest);
        StandardFormats.Describe(nb.Recommended!.Value).Top.Should().BeGreaterThanOrEqualTo(widest);
    }

    [Fact]
    public void An_Identification_Carries_A_Probe_And_One_Heard_Is_Measured()
    {
        using var rig = new SimRig(2);
        rig.Stations[0].IdentificationSuspended = false;
        List<Heard> heard = Listen(rig);
        rig.RunTo(6);
        rig.Send(1, 2, 1).Should().Be(SendResult.Accepted);
        while (heard.Count == 0)
        {
            rig.Run(0.1);
        }

        heard[0].Header.Kind.Should().Be(BurstKind.Identification);
        heard[0].Header.ProbeFollows.Should().BeTrue();
        View(rig, 2, 1).EstimateDb.ToArray().Should().OnlyContain(v => double.IsFinite(v));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(150.0)]
    [InlineData(-150.0)]
    public void The_Probe_Is_Found_From_Where_The_Payloads_Tracking_Ended(double ppm)
    {
        // A long first-contact payload at 150 parts in a million ends 60 samples from where its nominal length says, which is as long as the prefix.
        var channel = new ProbeChannel("flat", receiverLowPass: true);
        TestBurst burst = SuddenBench.Burst(StandardFormats.FirstContact, 2, 77, 200, 200);
        (float[] clean, int start, _) = channel.Clean(burst, ProbeRenderer.Symbols, 333, ppm);
        float[] heard = channel.Heard(clean, 20, 5);
        var receiver = new TrackedReceiver();
        SuddenBench.Receive(receiver, burst, heard, start - ReceiveWindow.Slack).Decoded.Should().BeTrue();
        receiver.TryTrackedEnd(out double delay, out double offset).Should().BeTrue();
        Math.Abs(offset).Should().BeApproximately(Math.Abs(ppm), 25);
        int symbols = StandardFormats.OpeningSymbols(StandardFormats.FirstContact) + burst.Header.PayloadSymbols;
        var quality = new double[333];
        new ProbeMeasurer().Measure(heard, start + (symbols * BurstRenderer.SymbolSamples) + (int)Math.Round(delay * 48000), ProbeRenderer.Symbols, quality, new double[333]).Should().BeTrue();
        double[] truth = channel.Truth(20);
        Enumerable.Range(0, 200).Average(i => 10 * Math.Log10(quality[i] / truth[i])).Should().BeInRange(-1.5, 1.5);
    }
}
