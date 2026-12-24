using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The sweeps that gave the allocation test and the drift recovery test their cases (#165), each in its fixed order, the case taken being the
/// first that does what the test asserts. Set SM_CASE_SWEEP=1.
/// </summary>
public class CaseSweepLab
{
    private static bool Off => Environment.GetEnvironmentVariable("SM_CASE_SWEEP") != "1";

    private static (float[] Capture, int Start, BurstHeader Header, byte[] Bits) Make(int format, int symbols, int datagram, double ppm, double drift, double snr)
    {
        TestBurst burst = TestBurst.Data(1, 0, format, [TestBurst.Datagram(7, datagram)], symbols: symbols);
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(burst.Header, bits);
        return (TrackedReceiverBenchmark.Impair(burst, ppm, drift, snr), TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, bits);
    }

    // Order: format, then clock offset, then drift, then the signal to noise ratio from 48 dB down in half decibels.
    [Fact]
    public void Allocation_case()
    {
        Assert.SkipWhen(Off, "set SM_CASE_SWEEP=1 to run the case sweeps");
        foreach (int format in new[] { 27, 26, 28, 25, 29, 59, 58, 91, 90, 24, 30 })
        {
            int room = Math.Min(1200, PayloadCodec.Capacity(format, 52) - PayloadCodec.AddressBlockSize(1, false) - 4);
            foreach (double ppm in new[] { 250.0, 300, 200 })
            {
                foreach (double drift in new[] { 40.0, 100 })
                {
                    for (int step = 0; step <= 56; step++)
                    {
                        double snr = 48 - (step * 0.5);
                        var c = Make(format, 52, room, ppm, drift, snr);
                        var receiver = new TrackedReceiver();
                        receiver.Receive(c.Capture, c.Start, c.Header, c.Bits, new byte[PayloadReceiver.PayloadRoom(c.Header)]);
                        if (receiver.FirstCheckStage == "fine round 1")
                        {
                            Hostile.Say(FormattableString.Invariant($"SWEEP allocation: format {format}, {ppm} ppm, {drift} ppm/s, {snr} dB"));
                            return;
                        }
                    }
                }
            }
        }

        Assert.Fail("no case passes first in a fine round");
    }

    // Order: format, then clock offset, then drift, then the signal to noise ratio from 14 dB down in decibels. 20 symbols, a 20 byte datagram.
    [Fact]
    public void Drift_case()
    {
        Assert.SkipWhen(Off, "set SM_CASE_SWEEP=1 to run the case sweeps");
        foreach (int format in new[] { 133, 138, 130, 136, 141 })
        {
            foreach (double ppm in new[] { 250.0, 400, 600 })
            {
                foreach (double drift in new[] { 40.0, 200, 500 })
                {
                    for (int snr = 14; snr >= -14; snr--)
                    {
                        var c = Make(format, 20, 20, ppm, drift, snr);
                        var rounds = new List<RoundOutcome>();
                        var serial = new SerialTrackedReference { RoundLog = rounds, PassLog = new List<PassResiduals>() };
                        PayloadReceiveResult result = serial.Receive(c.Capture, c.Start, c.Header, c.Bits, new byte[PayloadReceiver.PayloadRoom(c.Header)]);
                        if (!result.CheckPassed
                            && rounds.Any(r => r.Kind == RoundKind.SymbolLoopCheck && r.Attempt == 2)
                            && rounds.Any(r => r.Kind == RoundKind.SymbolLoopCheck && r.Attempt == 3)
                            && rounds.Where(r => r.Kind == RoundKind.SymbolPass && r.Attempt == 1).Max(r => r.LargestResidual) > 400e-6)
                        {
                            Hostile.Say(FormattableString.Invariant($"SWEEP drift: format {format}, {ppm} ppm, {drift} ppm/s, {snr} dB"));
                            return;
                        }
                    }
                }
            }
        }

        Assert.Fail("no case reaches a third attempt and fails");
    }
}
