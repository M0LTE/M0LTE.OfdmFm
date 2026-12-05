using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied-bandwidth cap's proof (packet-net/pdn-soundmodem#887, slice 1), behind <c>SM_MASK_GATE=1</c>: the unlike-radio cases and the
/// 17-scenario loss baseline at no cap, 11 kHz and 16 kHz, seeds 1 to 8, with every burst measured by the peak lab's FM model against the cap,
/// and a pair with one end ignoring the Transmit item shown to still deliver. The figures are printed, and the tests assert only what holds on
/// every seed: no burst over the cap, and nothing delivered twice. One class per case or scenario, and the caps in sequence in each, so that xunit
/// runs the cases side by side.
/// </summary>
internal static class CapProof
{
    public static void Gate() => Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: the unlike-radio cases and the loss baseline at a cap, seeds 1 to 8");

    public static void Unlike(UnlikeCase kind, double? cap, string label)
    {
        int delivered = 0;
        int offered = 0;
        double rate = 0;
        int directions = 0;
        double peak = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            UnlikeRun run = UnlikeRadioCase.Run(kind, seed, cap);
            if (cap is double c)
            {
                run.PeakOccupiedKhzOne.Should().BeLessThanOrEqualTo(c + 0.01, $"{UnlikeRadioCase.Name(kind)}, seed {seed}: station 1's every burst is inside the cap");
                run.PeakOccupiedKhzTwo.Should().BeLessThanOrEqualTo(c + 0.01, $"{UnlikeRadioCase.Name(kind)}, seed {seed}: station 2's every burst is inside the cap");
                run.PeakOccupiedWindowKhzOne.Should().BeLessThanOrEqualTo(c + 0.01, $"{UnlikeRadioCase.Name(kind)}, seed {seed}: station 1's every window, the opening included, is inside the cap");
                run.PeakOccupiedWindowKhzTwo.Should().BeLessThanOrEqualTo(c + 0.01, $"{UnlikeRadioCase.Name(kind)}, seed {seed}: station 2's every window, the opening included, is inside the cap");
            }

            peak = Math.Max(peak, Math.Max(run.PeakOccupiedWindowKhzOne, run.PeakOccupiedWindowKhzTwo));
            foreach (UnlikeDirection d in new[] { run.OneToTwo, run.TwoToOne })
            {
                delivered += d.Delivered;
                offered += d.Offered;
                rate += d.SettledRate;
                directions++;
                d.Duplicates.Should().Be(0, $"{UnlikeRadioCase.Name(kind)}, seed {seed}: nothing arrives twice");
            }

            Hostile.Say($"CAPPROOF unlike seed {UnlikeRadioCase.Name(kind)} cap={label} seed={seed} 1->2 {run.OneToTwo.Delivered}/{run.OneToTwo.Offered} at {run.OneToTwo.SettledRate:F1} kbit/s, 2->1 {run.TwoToOne.Delivered}/{run.TwoToOne.Offered} at {run.TwoToOne.SettledRate:F1} kbit/s");
        }

        Hostile.Say($"CAPPROOF unlike {UnlikeRadioCase.Name(kind)} cap={label} delivered={delivered}/{offered} app-bytes-per-second={delivered * 30 / UnlikeRadioCase.TrafficSeconds:F1} mean-settled={rate / Math.Max(1, directions):F1} kbit/s peak={peak:F2}");
    }

    public static void Loss(LossSpec spec, double? cap, string label)
    {
        int delivered = 0;
        int overlap = 0;
        int offered = 0;
        long bytes = 0;
        double seconds = 0;
        double peak = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            LossRun run = LossScenarios.Run(spec, seed, cap);
            if (cap is double c)
            {
                run.PeakOccupiedKhz.Should().BeLessThanOrEqualTo(c + 0.01, $"{spec.Id}, seed {seed}: every burst is inside the cap");
                run.PeakOccupiedWindowKhz.Should().BeLessThanOrEqualTo(c + 0.01, $"{spec.Id}, seed {seed}: every window, the opening included, is inside the cap");
            }

            peak = Math.Max(peak, run.PeakOccupiedWindowKhz);
            delivered += run.Delivered;
            offered += run.Offered;
            bytes += run.DeliveredBytes;
            seconds += run.Seconds;
            overlap += run.Causes[(int)LossCause.OtherStation];
            run.Duplicates.Should().Be(0, $"{spec.Id}, seed {seed}: no burst's datagram is delivered twice");
            run.DeliveredTwice.Should().Be(0, $"{spec.Id}, seed {seed}: no datagram arrives twice");
            Hostile.Say($"CAPPROOF loss seed {spec.Id} cap={label} seed={seed} delivered={run.Delivered}/{run.Offered} app-bytes-per-second={run.DeliveredBytes / Math.Max(1.0, run.Seconds):F1} overlap={run.Causes[(int)LossCause.OtherStation]} peak={run.PeakOccupiedWindowKhz:F2}");
        }

        Hostile.Say($"CAPPROOF loss {spec.Id} cap={label} delivered={delivered}/{offered} app-bytes-per-second={bytes / Math.Max(1.0, seconds):F1} overlap={overlap} peak={peak:F2}");
    }

    public static void OlderPair()
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            UnlikeRun run = UnlikeRadioCase.Run(UnlikeCase.Control, seed, 11.0, ignoresTransmitLimits: i => i == 1);
            run.OneToTwo.Delivered.Should().BeGreaterThan(0, $"seed {seed}: the capped end's datagrams still arrive");
            run.TwoToOne.Delivered.Should().BeGreaterThan(0, $"seed {seed}: the older end's datagrams still arrive");
            run.PeakOccupiedKhzTwo.Should().BeLessThanOrEqualTo(11.01, $"seed {seed}: the capped end is inside its cap");
            Hostile.Say($"CAPPROOF older pair seed={seed} 1->2 {run.OneToTwo.Delivered}/{run.OneToTwo.Offered} at {run.OneToTwo.SettledRate:F1} kbit/s, 2->1 {run.TwoToOne.Delivered}/{run.TwoToOne.Offered} at {run.TwoToOne.SettledRate:F1} kbit/s");
        }
    }
}

/// <summary>One unlike-radio case at no cap, 11 kHz and 16 kHz, seeds 1 to 8.</summary>
public abstract class CapProofUnlikeBase
{
    protected abstract UnlikeCase Kind { get; }

    [Fact]
    public void No_cap()
    {
        CapProof.Gate();
        CapProof.Unlike(Kind, null, "none");
    }

    [Fact]
    public void Eleven_kHz()
    {
        CapProof.Gate();
        CapProof.Unlike(Kind, 11.0, "11 kHz");
    }

    [Fact]
    public void Sixteen_kHz()
    {
        CapProof.Gate();
        CapProof.Unlike(Kind, 16.0, "16 kHz");
    }
}

/// <summary>One loss scenario at no cap, 11 kHz and 16 kHz, seeds 1 to 8.</summary>
public abstract class CapProofLossBase
{
    protected abstract string Id { get; }

    private LossSpec Spec => LossScenarios.All().First(s => s.Id == Id);

    [Fact]
    public void No_cap()
    {
        CapProof.Gate();
        CapProof.Loss(Spec, null, "none");
    }

    [Fact]
    public void Eleven_kHz()
    {
        CapProof.Gate();
        CapProof.Loss(Spec, 11.0, "11 kHz");
    }

    [Fact]
    public void Sixteen_kHz()
    {
        CapProof.Gate();
        CapProof.Loss(Spec, 16.0, "16 kHz");
    }
}

public class CapProofControlTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.Control; }
public class CapProofReceiveCutOneEndTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.ReceiveCut3kOneEnd; }
public class CapProofReceiveCutBothEndsTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.ReceiveCut3kBothEnds; }
public class CapProofNarrowCurveTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.ReceiveNarrowCurveOneEnd; }
public class CapProofLostFirstTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.LostFirst150ms; }
public class CapProofDeafTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.Deaf300msAfterTransmitting; }
public class CapProofCutAndLostTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.ReceiveCut3kAndLostFirst150ms; }
public class CapProofTransmitCutTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.TransmitCut3k; }
public class CapProofTrialPairTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.TrialReadingWinchester; }
public class CapProofTrialShapedTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.TrialReadingWinchesterShaped; }
public class CapProofReadingTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.ReadingOneEnd; }
public class CapProofWinchesterTests : CapProofUnlikeBase { protected override UnlikeCase Kind => UnlikeCase.WinchesterOneEnd; }

public class CapProofLossImpulsesOffTests : CapProofLossBase { protected override string Id => "impulses-off"; }
public class CapProofLossImpulsesLightTests : CapProofLossBase { protected override string Id => "impulses-light"; }
public class CapProofLossImpulsesModerateTests : CapProofLossBase { protected override string Id => "impulses-moderate"; }
public class CapProofLossImpulsesHeavyTests : CapProofLossBase { protected override string Id => "impulses-heavy"; }
public class CapProofLossFlutterOffTests : CapProofLossBase { protected override string Id => "flutter-off"; }
public class CapProofLossFlutter3Hz05Tests : CapProofLossBase { protected override string Id => "flutter-3hz-0.5"; }
public class CapProofLossFlutter3Hz09Tests : CapProofLossBase { protected override string Id => "flutter-3hz-0.9"; }
public class CapProofLossFlutter20Hz05Tests : CapProofLossBase { protected override string Id => "flutter-20hz-0.5"; }
public class CapProofLossFlutter20Hz09Tests : CapProofLossBase { protected override string Id => "flutter-20hz-0.9"; }
public class CapProofLossFlutterSweep05Tests : CapProofLossBase { protected override string Id => "flutter-sweep-0.5"; }
public class CapProofLossFlutterSweep09Tests : CapProofLossBase { protected override string Id => "flutter-sweep-0.9"; }
public class CapProofLossStepOffTests : CapProofLossBase { protected override string Id => "step-off"; }
public class CapProofLossStep12Tests : CapProofLossBase { protected override string Id => "step-12db"; }
public class CapProofLossThreeOffTests : CapProofLossBase { protected override string Id => "three-off"; }
public class CapProofLossThreeImpulsesTests : CapProofLossBase { protected override string Id => "three-impulses"; }
public class CapProofLossHiddenOffTests : CapProofLossBase { protected override string Id => "hidden-off"; }
public class CapProofLossHiddenImpulsesTests : CapProofLossBase { protected override string Id => "hidden-impulses"; }
public class CapProofLossBusy144800Tests : CapProofLossBase { protected override string Id => "busy-144800"; }
public class CapProofLossBusyOffCarrierTests : CapProofLossBase { protected override string Id => "busy-off-carrier"; }
public class CapProofLossBusy144800CarrierTests : CapProofLossBase { protected override string Id => "busy-144800-carrier"; }

/// <summary>A pair where one end is a station built before the Transmit item: it announces no limits, honours none, and still delivers.</summary>
public class CapProofOlderPairTests
{
    [Fact]
    public void Run()
    {
        CapProof.Gate();
        CapProof.OlderPair();
    }
}
