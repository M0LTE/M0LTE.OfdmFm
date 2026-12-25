using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The simulated channel's own knobs (the unlike-radio settings of packet-net/pdn-soundmodem#885), each shown to do what it says. Everything off is the default; the long runs are in <see cref="StationUnlikeRadioTests"/>.</summary>
public class SimChannelTests
{
    private delegate void Process(Span<float> samples);

    private static double GainDb(Process process, double hz)
    {
        var x = new float[48000];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = (float)Math.Sin(2 * Math.PI * hz * i / 48000);
        }

        process(x);
        double sum = 0;
        for (int i = 24000; i < x.Length; i++)
        {
            sum += x[i] * x[i];
        }

        return 10 * Math.Log10(sum / 24000 * 2);
    }

    [Fact]
    public void The_Low_Pass_Passes_Below_3_kHz_And_Cuts_Hard_Above()
    {
        GainDb(new Filter(3000).Process, 1000).Should().BeApproximately(0, 0.5);
        GainDb(new Filter(3000).Process, 3000).Should().BeApproximately(-3, 0.7);
        GainDb(new Filter(3000).Process, 6300).Should().BeLessThan(-24);
        GainDb(new Filter(3000).Process, 8000).Should().BeLessThan(-32);
    }

    [Fact]
    public void The_High_Pass_Cuts_Hard_Below_Its_Corner_And_Passes_Above()
    {
        GainDb(new HighPass(300).Process, 100).Should().BeLessThan(-24);
        GainDb(new HighPass(300).Process, 300).Should().BeApproximately(-3, 0.7);
        GainDb(new HighPass(300).Process, 1000).Should().BeApproximately(0, 0.5);
        GainDb(new HighPass(300).Process, 3000).Should().BeApproximately(0, 0.2);
    }

    [Fact]
    public void A_Measured_Curve_Meets_Its_Points()
    {
        // A narrow channel as it was swept on the bench: 3 dB down at 3.9 kHz and 20 dB down at 6.3 kHz, still flat below 3 kHz.
        var curve = new AudioCurve((0, 0), (3000, 0), (3900, -3), (6300, -20), (9000, -40));
        GainDb(curve.Build().Process, 1000).Should().BeApproximately(0, 0.5);
        GainDb(curve.Build().Process, 3000).Should().BeApproximately(0, 1.5);
        GainDb(curve.Build().Process, 3900).Should().BeApproximately(-3, 1.5);
        GainDb(curve.Build().Process, 6300).Should().BeApproximately(-20, 1.5);
        GainDb(curve.Build().Process, 9000).Should().BeApproximately(-40, 2.5);
    }

    // M0LTE.OfdmFm#151: a curve with a deep low cut had its whole passband 30 dB low and only a curve flat from zero was tested; then 129 taps left out Reading's cliff and most of its ringing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Readings_Curve_Holds_Its_Level_And_Its_Edges(bool linearPhase)
    {
        AudioCurve curve = linearPhase ? UnlikeRadioCase.ReadingCurve.LinearPhase() : UnlikeRadioCase.ReadingCurve;
        double Gain(double hz) => GainDb(curve.Build().Process, hz);
        Gain(1000).Should().BeApproximately(0, 0.1);
        Gain(200).Should().BeLessThan(-28, "the target is -41, and the window cannot follow the step from there to 300 Hz");
        Gain(300).Should().BeApproximately(-11, 2.5);
        Gain(500).Should().BeApproximately(-3, 1.0);
        Gain(1500).Should().BeApproximately(1, 1.0);
        Gain(2000).Should().BeApproximately(2, 1.0);
        Gain(2500).Should().BeApproximately(-7, 1.0);
        Gain(3000).Should().BeApproximately(-32, 1.5);
        Gain(3500).Should().BeApproximately(-46, 1.5);
        Gain(5000).Should().BeApproximately(-50, 1.5);
    }

    [Fact]
    public void The_Winchester_Curve_Meets_Its_Points()
    {
        foreach ((double hz, double db) in UnlikeRadioCase.WinchesterCurve.Points)
        {
            GainDb(UnlikeRadioCase.WinchesterCurve.Build().Process, hz).Should().BeApproximately(db, 0.5, $"at {hz} Hz");
        }
    }

    // The share of the filter's energy outside its best 65 samples (the cyclic prefix and one): the ringing an OFDM symbol cannot hide. 129 taps gave Reading -31.7 dB and Winchester -40.8.
    [Fact]
    public void The_Curves_Ring_Beyond_The_Cyclic_Prefix()
    {
        static double OutsideDb(AudioCurve curve)
        {
            var response = new float[2 * CurveFilter.Taps];
            response[0] = 1;
            curve.Build().Process(response);
            double total = response.Sum(v => (double)v * v);
            double best = 0;
            for (int from = 0; from + 65 <= response.Length; from++)
            {
                best = Math.Max(best, response.AsSpan(from, 65).ToArray().Sum(v => (double)v * v));
            }

            return 10 * Math.Log10((total - best) / total);
        }

        OutsideDb(UnlikeRadioCase.ReadingCurve).Should().BeInRange(-23, -20);
        OutsideDb(UnlikeRadioCase.ReadingCurve.LinearPhase()).Should().BeInRange(-20.5, -17.5);
        OutsideDb(UnlikeRadioCase.WinchesterCurve).Should().BeInRange(-39, -35);
    }

    [Fact]
    public void A_Clock_Offset_That_Stretches_A_Burst_Loses_None_Of_It()
    {
        // 300 ppm over 2 s is 29 samples: the last of the audio arrives after the sent length
        var audio = new float[96000];
        audio[^100] = 1;
        audio.AsSpan(audio.Length - 8).Fill(0.5f);
        float[] heard = SimChannel.Resample(audio, -300, 1.0);
        heard.Length.Should().Be(96000 + 29);
        heard.AsSpan(96000).ToArray().Max(Math.Abs).Should().BeGreaterThan(0.4f);
    }

    [Fact]
    public void A_Burst_Through_A_Transmit_Curve_Arrives_Whole()
    {
        // A flat linear-phase curve is half the filter's taps of delay and nothing else, so what the other station is given must be the station's samples, to the last one, that much late.
        var rig = new SimRig(2, noise: 0);
        rig.Nodes[0].TransmitCurve = new AudioCurve((0, 0), (20000, 0)).LinearPhase();
        rig.Nodes[1].ReceiveAudioTopHz = null; // samples are compared, so nothing at the receiver
        rig.Nodes[1].RecordInput = true;
        float[] sent = [];
        rig.Stations[0].TransmitRequest += e => sent = e.Samples.ToArray();
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(10);

        SimTransmission burst = rig.Nodes[0].Transmissions.Should().ContainSingle().Which;
        burst.Length.Should().Be(sent.Length + CurveFilter.Taps - 1, "the transmission lasts as long as what is radiated");
        int from = (int)burst.Start + (CurveFilter.Taps / 2);
        double worst = 0;
        for (int i = 0; i < sent.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(rig.Nodes[1].Input[from + i] - sent[i]));
        }

        worst.Should().BeLessThan(1e-5, "no sample of the burst is cut off");
        sent.AsSpan(sent.Length - (CurveFilter.Taps / 2)).ToArray().Max(Math.Abs).Should().BeGreaterThan(0.01f, "the samples an in-place filter lost carry signal");
    }

    [Fact]
    public void A_Receivers_Audio_Ends_At_8_kHz_Unless_It_Is_Set_Wide()
    {
        // M0LTE.OfdmFm#153: the noise the channel adds, as the station is given it.
        double Above(double? topHz)
        {
            var rig = new SimRig(2);
            rig.Nodes[1].ReceiveAudioTopHz = topHz;
            rig.Nodes[1].RecordInput = true;
            rig.RunTo(3);
            float[] input = [.. rig.Nodes[1].Input];
            return 10 * Math.Log10(input.Sum(v => (double)v * v) / input.Length);
        }

        new SimRig(2).Nodes[1].ReceiveAudioTopHz.Should().Be(8000, "the default");
        (Above(null) - Above(8000)).Should().BeApproximately(11.5, 1.5, "nearly all the noise's power is above a radio's audio");
    }

    [Fact]
    public void A_Sound_Card_Floor_Is_Added_After_The_Receive_Filter_And_Gain()
    {
        // Nothing on the air and a receiver that cuts everything above 300 Hz and turns the rest down 40 dB: what it is given is the card's own noise, at its own level.
        double Heard(double? floorDb)
        {
            var rig = new SimRig(2, noise: 0);
            rig.Nodes[1].ReceiveLowPassHz = 300;
            rig.Nodes[1].ReceiveGain = 0.01;
            rig.Nodes[1].SoundCardFloorDbBelowFullScale = floorDb;
            rig.Nodes[1].RecordInput = true;
            rig.RunTo(2);
            return Math.Sqrt(rig.Nodes[1].Input.Select(v => (double)v * v).Average());
        }

        Heard(null).Should().Be(0);
        (20 * Math.Log10(Heard(60))).Should().BeApproximately(-60, 0.2);
    }

    [Fact]
    public void The_Fm_Noise_Is_Flat_Below_300_Hz_And_Rises_20_dB_A_Decade_Above()
    {
        var noise = new FmNoise(9, 0.1);
        var block = new float[48000 * 20];
        noise.AddTo(block);
        double rms = Math.Sqrt(block.Select(v => (double)v * v).Average());
        rms.Should().BeApproximately(0.1, 0.005);

        // A first-order rise with its corner at 300 Hz: 350 Hz is 3.8 dB up on the flat part and 3050 Hz is 20 dB, so the two bands differ by about 16 dB.
        static double Band(float[] x, double lo, double hi)
        {
            double sum = 0;
            for (double f = lo; f < hi; f += 10)
            {
                double re = 0, im = 0;
                for (int i = 0; i < 48000 * 2; i++)
                {
                    double w = 2 * Math.PI * f * i / 48000;
                    re += x[i] * Math.Cos(w);
                    im += x[i] * Math.Sin(w);
                }

                sum += (re * re) + (im * im);
            }

            return sum;
        }

        double low = Band(block, 300, 400);
        double high = Band(block, 3000, 3100);
        (10 * Math.Log10(high / low)).Should().BeInRange(14, 19);
    }

    [Fact]
    public void A_Carrier_Indication_Follows_The_Transmission_By_The_Delay_And_Not_At_All_When_Not_Configured()
    {
        long Run(int? delay)
        {
            var rig = new SimRig(2);
            rig.Nodes[1].CarrierDelaySamples = delay;
            rig.RunTo(6);
            rig.Send(1, 2, 1, priority: SendPriority.Expedited);
            rig.Run(4);
            string busy = rig.Channel.Log.First(l => l.Contains(" S2 busy True", StringComparison.Ordinal));
            return long.Parse(busy[..busy.IndexOf(' ')], CultureInfo.InvariantCulture) - rig.Nodes[0].Transmissions[0].Start;
        }

        // Without an indication the station notices the burst by finding it, hundreds of milliseconds in; with one it is told 2400 samples (50 ms) after the carrier is up.
        Run(null).Should().BeGreaterThan(10000);
        Run(2400).Should().Be(2400);
    }

    [Fact]
    public void With_A_Carrier_Indication_A_Burst_Holds_The_Channel_From_The_Carrier_To_Its_End_And_Traffic_Waits()
    {
        var rig = new SimRig(2);
        rig.Nodes[1].CarrierDelaySamples = 2400;
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(0.3);
        rig.Send(2, 1, 2);
        rig.Run(20);

        SimTransmission first = rig.Nodes[0].Transmissions[0];
        string[] busy = [.. rig.Channel.Log.Where(l => l.Contains(" S2 busy ", StringComparison.Ordinal))];
        long At(string line) => long.Parse(line[..line.IndexOf(' ')], CultureInfo.InvariantCulture);
        busy[0].Should().EndWith("busy True");
        At(busy[0]).Should().Be(first.Start + 2400, "busy as soon as the radio reports the carrier");
        At(busy[1]).Should().BeGreaterThanOrEqualTo(first.Start + first.Length, "and until the burst is over");
        rig.Nodes[1].Transmissions[0].Start.Should().BeGreaterThan(first.Start + first.Length, "station 2's datagram waits for it");
        rig.Nodes[1].Received.Should().ContainSingle();
    }

    [Fact]
    public void With_A_Carrier_Indication_A_Burst_The_Radio_Does_Not_Report_Is_Still_Decoded_And_Holds_The_Channel_Once_Its_Header_Reads()
    {
        var rig = new SimRig(2);
        rig.Nodes[1].CarrierDelaySamples = 2400;
        rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).CarrierHeard = false;
        long held = 0;
        long readAt = -1;
        rig.Stations[1].BurstKnown = (now, until) =>
        {
            held = Math.Max(held, until);
            readAt = readAt < 0 ? now : readAt;
        };
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(20);

        SimTransmission first = rig.Nodes[0].Transmissions[0];
        rig.Nodes[1].Received.Should().ContainSingle("a candidate is read whatever the indication says");
        held.Should().BeGreaterThanOrEqualTo(first.Start + first.Length - BurstRenderer.DefaultLeadSamples, "the header that read holds the channel to the burst's end");
        string busy = rig.Channel.Log.First(l => l.Contains(" S2 busy True", StringComparison.Ordinal));
        // With no carrier reported, the channel turns busy from the burst itself: when its candidate comes out and is held while its header is checked, at the latest when the header reads.
        long busyAt = long.Parse(busy[..busy.IndexOf(' ')], CultureInfo.InvariantCulture);
        busyAt.Should().BeInRange(first.Start, readAt, "with no carrier reported, the channel turns busy from the burst's candidate, no later than its header reads");
    }

    [Fact]
    public void The_Sound_Card_Holds_A_Burst_Driven_Over_Full_Scale()
    {
        var rig = new SimRig(2);
        rig.Nodes[0].SoundCardClip = 1.0;
        rig.Nodes[0].HostLevelDb = 6;
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(20);

        rig.Nodes[0].SoundCardLimitedSamples.Should().BeGreaterThan(0, "6 dB of host level takes the peaks past full scale");

        var quiet = new SimRig(2);
        quiet.RunTo(6);
        quiet.Send(1, 2, 1, priority: SendPriority.Expedited);
        quiet.Run(20);
        quiet.Nodes[0].SoundCardLimitedSamples.Should().Be(0, "the limit is off unless a test sets it");
    }

    [Fact]
    public void A_Station_Deaf_After_Its_Own_Transmission_Misses_The_Start_Of_A_Reply()
    {
        int Replies(int deaf)
        {
            var rig = new SimRig(2);
            rig.Nodes[0].DeafSamples = deaf;
            rig.RunTo(6);
            rig.Send(1, 2, 1, priority: SendPriority.Expedited);
            rig.Run(1.5);
            rig.Send(2, 1, 2);
            rig.Run(25);
            return rig.Nodes[0].Received.Count;
        }

        // Station 2's ordinary reply starts 0.8 s or more after station 1's burst ends and its opening is over by 2.1 s; a station deaf for 3 s after transmitting hears none of it.
        Replies(0).Should().Be(1);
        Replies(144000).Should().Be(0);
    }

    [Fact]
    public void A_Reply_In_The_First_Slot_Is_Heard_By_The_Station_That_Just_Transmitted()
    {
        // An expedited reply goes 50 ms after the channel clears and its first training sample is a lead-in later, 4224 samples (88 ms), so 138 ms after the end of the burst it answers. Step 4 ignored candidates for 0.25 s after a
        // station's own transmission and so made the station deaf to exactly these replies (step 5 pinned the fault); the mute is now the own tail, 100 ms, which ends before the reply's first training sample with a margin of 38 ms.
        var rig = new SimRig(2);
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(1.5);
        rig.Send(2, 1, 2, priority: SendPriority.Expedited);
        rig.Run(20);
        rig.Nodes[1].Received.Should().HaveCount(1);
        long end = rig.Nodes[0].Transmissions[0].Start + rig.Nodes[0].Transmissions[0].Length;
        long reply = rig.Nodes[1].Transmissions[0].Start;
        // 24 December 2026, M0LTE.OfdmFm#153: 2 samples later than the burst's end on air, the delay of the receiver's 8 kHz audio filter (was end + FirstSlotClear).
        reply.Should().Be(end + SimNode.DefaultAudioDelaySamples + ChannelAccess.FirstSlotClear, "the first slot");
        (reply + BurstRenderer.DefaultLeadSamples - end).Should().Be(6626).And.BeGreaterThan(Station.MuteAfterOwnTransmission);
        rig.Nodes[0].Received.Should().ContainSingle("the reply in the first slot is heard").Which.Data.Should().Equal(SimRig.Datagram(2, 30));
        rig.Nodes[0].Received[0].Clock.Should().BeGreaterThan(reply);
    }

    [Fact]
    public void A_Receiver_High_Pass_And_Curve_Shape_The_Audio_It_Is_Given()
    {
        double Heard(double? highPass, AudioCurve? curve, double toneHz)
        {
            var rig = new SimRig(2, connect: false);
            rig.Nodes[1].ReceiveHighPassHz = highPass;
            rig.Nodes[1].ReceiveCurve = curve;
            rig.Nodes[1].RecordInput = true;
            rig.Channel.Connect(rig.Nodes[0], rig.Nodes[1], 1.0, 0);
            rig.RunTo(3);
            var tone = new float[48000];
            for (int i = 0; i < tone.Length; i++)
            {
                tone[i] = (float)(0.1 * Math.Sin(2 * Math.PI * toneHz * i / 48000));
            }

            rig.Channel.Interfere(rig.Nodes[0], tone, rig.Channel.Clock);
            rig.Run(0.8);
            double sum = 0;
            for (int i = rig.Nodes[1].Input.Count - 4800; i < rig.Nodes[1].Input.Count; i++)
            {
                sum += (double)rig.Nodes[1].Input[i] * rig.Nodes[1].Input[i];
            }

            return 10 * Math.Log10(sum / 4800 * 2);
        }

        var curve = new AudioCurve((0, 0), (3000, 0), (3900, -3), (6300, -20), (9000, -40));
        (Heard(5000, null, 1000) - Heard(5000, null, 8000)).Should().BeLessThan(-20, "the high-pass cuts the tone below it and passes the one above");
        (Heard(null, curve, 6300) - Heard(null, curve, 1000)).Should().BeApproximately(-20, 2, "the curve reaches the audio the receiver is given");
    }

    [Fact]
    public void A_Transmitters_Own_Filters_Shape_What_It_Radiates()
    {
        double Radiated(double? highPass, AudioCurve? curve)
        {
            var rig = new SimRig(2);
            rig.Nodes[0].TransmitHighPassHz = highPass;
            rig.Nodes[0].TransmitCurve = curve;
            rig.Nodes[1].RecordInput = true;
            rig.RunTo(6);
            rig.Send(1, 2, 1, priority: SendPriority.Expedited);
            rig.Run(10);
            rig.Nodes[1].Received.Should().ContainSingle("the control decodes, so the burst is really there to be shaped");
            double sum = 0;
            foreach (float v in rig.Nodes[1].Input)
            {
                sum += (double)v * v;
            }

            return 10 * Math.Log10(sum / rig.Nodes[1].Input.Count);
        }

        // The first-contact burst's carriers run from 211 Hz to 1.5 kHz, so a high-pass above it takes most of the burst away; the curve is a flat 20 dB
        // cut, because only that can be told from the burst's own shape at the receiver.
        double whole = Radiated(null, null);
        (Radiated(4000, null) - whole).Should().BeLessThan(-10, "the transmitter's high-pass shaped what reached the receiver");
        (Radiated(null, new AudioCurve((0, -20), (20000, -20))) - whole).Should().BeApproximately(-20, 1, "the transmitter's curve shaped what reached the receiver");
    }

    [Fact]
    public void A_Key_Up_Delay_Longer_Than_The_Lead_In_Cuts_Off_The_Start_Of_The_Burst()
    {
        int Heard(int keyUp)
        {
            var rig = new SimRig(2);
            rig.Nodes[0].KeyUpSamples = keyUp;
            rig.RunTo(6);
            rig.Send(1, 2, 1, priority: SendPriority.Expedited);
            rig.Run(8);
            return rig.Nodes[1].Received.Count;
        }

        // The lead-in is 4224 samples of silence and the first-contact opening has six training symbols after it: losing 2000 samples costs nothing, and losing half a second takes the training and the header.
        Heard(2000).Should().Be(1);
        Heard(24000).Should().Be(0);
    }

    [Fact]
    public void A_Clock_Offset_Between_The_Stations_Is_Resampled_And_The_Burst_Still_Decodes_At_Every_Opening()
    {
        // Each way at 150 ppm in opposite directions; the stations climb off the first-contact format in two bursts, so the later bursts use the other openings.
        var rig = new SimRig(2);
        rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).Ppm = 150;
        rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).Ppm = -120;
        rig.RunTo(6);
        for (int i = 0; i < 3; i++)
        {
            rig.Send(1, 2, 10 + i);
            rig.Run(8);
            rig.Send(2, 1, 20 + i);
            rig.Run(8);
        }

        rig.Nodes[1].Received.Should().HaveCount(3);
        rig.Nodes[0].Received.Should().HaveCount(3);
        rig.Nodes[0].Transmitted.Select(t => t.Event.Format).Distinct().Should().HaveCountGreaterThan(1);
    }

    [Fact]
    public void A_Path_Delay_Shifts_What_The_Other_Station_Hears()
    {
        var rig = new SimRig(2, connect: false);
        rig.Channel.Connect(rig.Nodes[0], rig.Nodes[1], 1.0, 0.004, delaySamples: 9600);
        rig.RunTo(6);
        rig.Send(1, 2, 1, priority: SendPriority.Expedited);
        rig.Run(4);
        rig.Nodes[1].Received.Should().HaveCount(1);
        string busy = rig.Channel.Log.First(l => l.Contains(" S2 busy True", StringComparison.Ordinal));
        long at = long.Parse(busy[..busy.IndexOf(' ')], CultureInfo.InvariantCulture);
        at.Should().BeGreaterThan(rig.Nodes[0].Transmissions[0].Start + 9600, "nothing can be heard before it arrives");
    }
}
