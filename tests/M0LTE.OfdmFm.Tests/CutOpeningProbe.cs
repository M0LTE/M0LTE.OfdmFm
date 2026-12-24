using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// One run of two stations where one loses the start of every transmission, for the tables of M0LTE.OfdmFm#133: what the key-up end's direction ends at, what it delivered and what it lost.
/// Not a test of anything: it prints one line. Run one case and one seed per process (SM_CUT_PROBE=1, SM_CUT_CASE, SM_CUT_SEED), as the loss baseline is run.
/// </summary>
/// <remarks>
/// Cases: <c>k150</c> the first 150 ms lost at one end; <c>k150cut</c> the same with that end's receiver cut at 3 kHz; <c>kN</c> the first N ms lost; <c>oneway150</c> the first 150 ms lost and
/// traffic only from the end that loses it; <c>control</c> nothing lost; <c>rxopen150</c> nothing lost at the transmitter, but the other end's receiver opens 150 ms after a carrier arrives;
/// <c>rxattack</c> the other end's receiver brings its audio up over four symbols whenever audio starts (Reading's measured attack). SM_CUT_NOISE sets the paths' noise (the default is the tier's 0.004).
/// </remarks>
public class CutOpeningProbe
{
    [Fact]
    public void One_Run()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CUT_PROBE") != "1", "set SM_CUT_PROBE=1, SM_CUT_CASE and SM_CUT_SEED: one run of four minutes between two stations, one of which loses the start of its transmissions");
        string name = Environment.GetEnvironmentVariable("SM_CUT_CASE") ?? "k150";
        int seed = int.Parse(Environment.GetEnvironmentVariable("SM_CUT_SEED") ?? "1", CultureInfo.InvariantCulture);
        double noise = double.TryParse(Environment.GetEnvironmentVariable("SM_CUT_NOISE"), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : 0.004;
        if (name is "forget150" or "restart150" or "restartfar150")
        {
            Phased(name, seed);
            return;
        }

        UnlikeCase kind = UnlikeCase.Control;
        bool wall = false;
        double seconds = double.TryParse(Environment.GetEnvironmentVariable("SM_CUT_SECONDS"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) ? sec : UnlikeRadioCase.TrafficSeconds;
        Action<SimRig>? path = null;
        if (name.StartsWith("fl_", StringComparison.Ordinal) || name.StartsWith("ep_", StringComparison.Ordinal) || name.StartsWith("echo_", StringComparison.Ordinal) || name.StartsWith("spread_", StringComparison.Ordinal))
        {
            // In a file name: fl_0p5_3p17_0 for fl:0.5:3.17:0.
            string[] parts = name.Split('_');
            name = parts[0] + ":" + string.Join(":", parts.Skip(1).Select(x => x.Replace('p', '.')));
        }

        if (name.StartsWith("fl:", StringComparison.Ordinal) || name.StartsWith("ep:", StringComparison.Ordinal))
        {
            // fl:0.5:3.17:0 is flutter for the whole run, a reflection at 0.5 turning at 3.17 Hz, not swept (1 for swept); ep:0.5:3.17:0 the same for two minutes from 30 s in.
            string[] p = name.Split(':');
            double strength = double.Parse(p[1], CultureInfo.InvariantCulture);
            double hz = double.Parse(p[2], CultureInfo.InvariantCulture);
            bool swept = p[3] == "1";
            bool episode = p[0] == "ep";
            path = rig =>
            {
                var phases = new Random(9000 + seed);
                rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).Flutter = new FlutterModel(strength, hz, swept, episode ? 30 : 0, episode ? 120 : seconds + 60, phases.NextDouble() * 2 * Math.PI);
                rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).Flutter = new FlutterModel(strength, hz, swept, episode ? 30 : 0, episode ? 120 : seconds + 60, phases.NextDouble() * 2 * Math.PI);
            };
            name = "control";
        }
        else if (name.StartsWith("echo:", StringComparison.Ordinal))
        {
            double strength = double.Parse(name.AsSpan(5), CultureInfo.InvariantCulture);
            path = rig =>
            {
                rig.Channel.Link(rig.Nodes[0], rig.Nodes[1]).EchoStrength = strength;
                rig.Channel.Link(rig.Nodes[1], rig.Nodes[0]).EchoStrength = strength;
            };
            name = "control";
        }
        else if (name.StartsWith("spread:", StringComparison.Ordinal))
        {
            // spread:80:200 is a key-up that takes between 80 and 200 ms, a different time each transmission.
            string[] p = name.Split(':');
            int low = int.Parse(p[1], CultureInfo.InvariantCulture);
            int high = int.Parse(p[2], CultureInfo.InvariantCulture);
            path = rig =>
            {
                var times = new Random(7000 + seed);
                rig.Nodes[1].KeyUpSamples = low * 48;
                rig.Channel.TransmissionStarted += (node, _) =>
                {
                    if (node == rig.Nodes[1])
                    {
                        node.KeyUpSamples = times.Next(low, high + 1) * 48;
                    }
                };
            };
            name = "control";
        }
        else if (name == "rxopen150ci")
        {
            // The far receiver opens 150 ms after a carrier arrives, and has a carrier indication 10 ms after the carrier.
            path = rig =>
            {
                rig.Nodes[0].CarrierDelaySamples = UnlikeRadioCase.CarrierIndicationSamples;
                rig.Nodes[1].CarrierDelaySamples = UnlikeRadioCase.CarrierIndicationSamples;
            };
            name = "rxopen150";
        }

        string shown = Environment.GetEnvironmentVariable("SM_CUT_CASE") ?? "k150";
        int keyUpMs = 0;
        int onlyFrom = 0;
        int rxOpenMs = 0;
        bool rxAttack = false;
        switch (name)
        {
            case "control":
                break;
            case "k150cut":
                kind = UnlikeCase.ReceiveCut3kAndLostFirst150ms;
                keyUpMs = 150;
                break;
            case "oneway150":
                keyUpMs = 150;
                onlyFrom = 2;
                break;
            case "wall5":
            case "wall7":
                // The stuck link of M0LTE.OfdmFm#152: a wall at station 1's transmitter and a medium signal, 5 or 7 dB a carrier at 1 kHz.
                wall = true;
                noise = 0.004 * Math.Pow(10, (60.36 - (name == "wall5" ? 5.0 : 7.0)) / 20);
                break;
            case "rxopen150":
                rxOpenMs = 150;
                break;
            case "rxattack":
                rxAttack = true;
                break;
            default:
                keyUpMs = int.Parse(name.AsSpan(1), CultureInfo.InvariantCulture);
                break;
        }

        UnlikeRun run = UnlikeRadioCase.Run(kind, seed, noise: noise, onlyFrom: onlyFrom, trafficSeconds: seconds, configure: rig =>
        {
            path?.Invoke(rig);
            if (keyUpMs > 0)
            {
                rig.Nodes[1].KeyUpSamples = keyUpMs * 48;
            }

            if (wall)
            {
                rig.Nodes[0].TransmitCurve = UnlikeRadioCase.ReadingCurve;
            }

            // The other end's receiver is the slow one in these two: station 2 keys at once, and station 1 does not hear the start of what it sends.
            rig.Nodes[0].ReceiveOpenSamples = rxOpenMs * 48;
            if (rxAttack)
            {
                rig.Nodes[0].ReceiveAttackDb = OpeningAttackTests.ReadingAttackDb;
            }
        });

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"CUTX {shown} seed {seed} lengthened {run.Lengthened} shortened {run.Shortened} notices {run.Notices} items {run.LeadItems} short {run.ShortStarts} trials {run.Trials}"));
        Console.WriteLine(Line(shown, seed, "2->1", run.TwoToOne, run.LeadTwoMs, run.CutOpeningsOne));
        Console.WriteLine(Line(shown, seed, "1->2", run.OneToTwo, run.LeadOneMs, run.CutOpeningsTwo));
    }

    /// <summary>
    /// Ninety seconds of traffic both ways with station 2 losing its first 150 ms, then a break, then ninety more. <c>forget150</c>: the break is eleven minutes of silence, so both stations
    /// drop what they hold of each other but the lead-in. <c>restart150</c>: after forty seconds station 2 forgets station 1 altogether, lead-in included, as a restart would leave it.
    /// <c>restartfar150</c>: station 1 forgets station 2 instead. One line a phase for station 2's direction.
    /// </summary>
    private static void Phased(string name, int seed)
    {
        using var rig = new SimRig(2, seed: seed);
        rig.Nodes[1].KeyUpSamples = UnlikeRadioCase.LostFirst150msSamples;
        rig.RunTo(6);
        int tag = 0;
        double at = 6;
        for (int phase = 1; phase <= 2; phase++)
        {
            var offered = new List<int>();
            int burstsBefore = rig.Nodes[1].Transmitted.Select(t => t.Clock).Distinct().Count();
            double end = at + 90;
            for (; at < end; at += 3)
            {
                rig.RunTo(at);
                int from = ((int)(at / 3) & 1) == 0 ? 1 : 2;
                tag++;
                if (rig.Send(from, from == 1 ? 2 : 1, (from * 1000) + tag) == SendResult.Accepted && from == 2)
                {
                    offered.Add((from * 1000) + tag);
                }
            }

            at += 40;
            rig.RunTo(at);
            int delivered = offered.Count(d => rig.Nodes[0].Received.Any(r => r.Data.AsSpan().SequenceEqual(SimRig.Datagram(d, 30))));
            string formats = string.Join(",", rig.Nodes[1].Transmitted.GroupBy(t => t.Clock).OrderBy(g => g.Key).Skip(burstsBefore).Select(g => g.First().Event.Format));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"CUTP {name} seed {seed} phase {phase} delivered {delivered} of {offered.Count} lead {rig.Stations[1].LeadFor(1) / 48.0:F0} cutseen {rig.Stations[0].CutOpenings} formats {formats}"));
            if (phase == 1)
            {
                if (name == "forget150")
                {
                    at += 660;
                    rig.RunTo(at);
                }
                else if (name == "restart150")
                {
                    rig.Stations[1].Adaptation.Forget(1);
                }
                else
                {
                    rig.Stations[0].Adaptation.Forget(2);
                }

                at = Math.Ceiling(at / 6) * 6;
            }
        }
    }

    // One direction: the last twenty bursts' mean rate is the end rate; "top from" is the first burst from which every burst went at the fastest format.
    private static string Line(string name, int seed, string way, UnlikeDirection d, double leadMs, int cutSeen)
    {
        string[] formats = d.Formats.Length == 0 ? [] : d.Formats.Split(',');
        int topFrom = formats.Length;
        while (topFrom > 0 && formats[topFrom - 1] == FirstList.Old(31).ToString(CultureInfo.InvariantCulture))
        {
            topFrom--;
        }

        // The last twenty bursts again, a lost one counted as nothing: a link that ends on a fast format nobody hears has not ended fast.
        var lost = new HashSet<int>(d.LostIndices.Length == 0 ? [] : d.LostIndices.Split(',').Select(i => int.Parse(i, CultureInfo.InvariantCulture)));
        int from = Math.Max(0, formats.Length - 20);
        double good = 0;
        int arrived = 0;
        for (int i = from; i < formats.Length; i++)
        {
            if (!lost.Contains(i))
            {
                arrived++;
                good += StandardFormats.Rate(int.Parse(formats[i], CultureInfo.InvariantCulture));
            }
        }

        good = formats.Length == from ? 0 : good / (formats.Length - from);
        return string.Create(CultureInfo.InvariantCulture, $"CUT {name} seed {seed} {way} delivered {d.Delivered} of {d.Offered} bursts {d.Bursts} lost {d.LostBursts} endrate {d.TailMeanRate():F2} settled {d.SettledFormat} topfrom {(topFrom == formats.Length ? -1 : topFrom)} lead {leadMs:F0} recommended {d.RecommendRate:F2} est2k {d.EstimateLowDb:F1} cutseen {cutSeen} endgood {good:F2} endarrived {arrived} of {formats.Length - from} formats {d.Formats}");
    }
}
