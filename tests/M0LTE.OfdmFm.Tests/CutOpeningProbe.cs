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
        UnlikeCase kind = UnlikeCase.Control;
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

        UnlikeRun run = UnlikeRadioCase.Run(kind, seed, noise: noise, onlyFrom: onlyFrom, configure: rig =>
        {
            if (keyUpMs > 0)
            {
                rig.Nodes[1].KeyUpSamples = keyUpMs * 48;
            }

            // The other end's receiver is the slow one in these two: station 2 keys at once, and station 1 does not hear the start of what it sends.
            rig.Nodes[0].ReceiveOpenSamples = rxOpenMs * 48;
            if (rxAttack)
            {
                rig.Nodes[0].ReceiveAttackDb = OpeningAttackTests.ReadingAttackDb;
            }
        });

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"CUTX {name} seed {seed} lengthened {run.Lengthened} shortened {run.Shortened} notices {run.Notices} items {run.LeadItems}"));
        Console.WriteLine(Line(name, seed, "2->1", run.TwoToOne, run.LeadTwoMs, run.CutOpeningsOne));
        Console.WriteLine(Line(name, seed, "1->2", run.OneToTwo, run.LeadOneMs, run.CutOpeningsTwo));
    }

    // One direction: the last twenty bursts' mean rate is the end rate; "top from" is the first burst from which every burst went at the fastest format.
    private static string Line(string name, int seed, string way, UnlikeDirection d, double leadMs, int cutSeen)
    {
        string[] formats = d.Formats.Length == 0 ? [] : d.Formats.Split(',');
        int topFrom = formats.Length;
        while (topFrom > 0 && formats[topFrom - 1] == "31")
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
