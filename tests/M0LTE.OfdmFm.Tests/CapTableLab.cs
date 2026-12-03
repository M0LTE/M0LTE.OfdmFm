using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Prints the occupied-bandwidth table the cap is built from: for each standard band, a burst of that band rendered at a range of total
/// drives, the root mean square of its body (opening included) and the 99 percent FM occupied bandwidth the peak lab's model gives at
/// 5.85 kHz of full-scale peak deviation. Not a test of a rule: the output is the table's evidence.
/// </summary>
public class CapTableLabTests
{
    [Fact]
    public void Print_the_table()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to print the occupied-bandwidth table");

        Hostile.Say("CAPHEAD band rung totalDrive extraDb rmsAudio fm99@5.85 fm99@5.0");
        for (int band = 0; band < 8; band++)
        {
            foreach (int rung in new[] { 31, 0 })
            {
                int format = (band * StandardFormats.Rungs) + rung;
                FormatSpec spec = StandardFormats.Describe(format);
                for (int extra = -30; extra <= 9; extra += 3)
                {
                    if (extra > 0 && spec.DriveDb > 0)
                    {
                        continue;
                    }

                    double totalDrive = spec.DriveDb + extra;
                    var renderer = new BurstRenderer { ExtraDriveDb = extra };
                    int symbols = 64;
                    byte[] datagram = SimRig.Datagram(1, 30);
                    byte[] packed = new byte[200_000];
                    int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
                    BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
                    float[] audio = new float[renderer.SamplesFor(format, symbols)];
                    renderer.RenderData(header, packed.AsSpan(0, length), audio);
                    int lead = renderer.LeadSamples;
                    var body = new double[audio.Length - lead];
                    for (int i = 0; i < body.Length; i++)
                    {
                        body[i] = audio[lead + i];
                    }

                    (double rms, _, _) = PeakHandlingLab.Levels(body);
                    double fm585 = PeakHandlingLab.FmOccupiedKhz(body);
                    double fm500 = PeakHandlingLab.FmOccupiedKhz(body, 5000.0);
                    Hostile.Say(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"CAPROW {band} {rung} {totalDrive:F0} {extra} {rms:F6} {fm585:F3} {fm500:F3}"));
                }
            }
        }
    }
}
