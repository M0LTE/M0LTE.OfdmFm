using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The low-signal-to-noise comparison of the narrow headers (packet-net/pdn-soundmodem#991 review, suspected findings): the
/// 1 and 2 kHz bands' payload-band openings code 51 header bits into 204 and 308 coded bits, against 336 and 480 on the older
/// openings, with the same energy per header bit and the same total opening energy. A flat channel with white noise, the same
/// receiver, the older and the new opening at each signal-to-noise ratio. Gated: a sweep over many bursts.
/// </summary>
public class HeaderLowSnrTests
{
    private static readonly double[] SnrDb = [-24, -22, -20, -18, -16, -14, -12, -10];

    private const int Trials = 200;

    [Fact]
    public void The_new_narrow_headers_are_compared_with_the_older_ones_at_low_signal_to_noise()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1: the low-SNR header sweep");

        foreach ((int band, FormatOpening older, FormatOpening newer) in new[]
                 {
                     (7, FormatOpening.UpTo1500Hz, FormatOpening.UpTo1000Hz),
                     (5, FormatOpening.UpTo3000Hz, FormatOpening.UpTo2000Hz),
                 })
        {
            int format = (band * StandardFormats.Rungs) + 15;
            var header = BurstHeader.Report(1, 2, format, false);
            (float[] oldClean, double oldSignal, int oldLead) = Clean(header, older);
            (float[] newClean, double newSignal, int newLead) = Clean(header, newer);
            foreach (double snr in SnrDb)
            {
                int oldRead = 0;
                int newRead = 0;
                for (int trial = 0; trial < Trials; trial++)
                {
                    var random = new Random((band * 100000) + ((int)(snr * 10) * 1000) + trial);
                    if (Reads(oldClean, oldSignal, oldLead, older, format, snr, random))
                    {
                        oldRead++;
                    }

                    if (Reads(newClean, newSignal, newLead, newer, format, snr, random))
                    {
                        newRead++;
                    }
                }

                Hostile.Say($"HEADERSNR band={(band == 7 ? 1 : 2)}kHz snr={snr} older={older} oldRead={oldRead}/{Trials} newer={newer} newRead={newRead}/{Trials}");
                if (snr == SnrDb[^1])
                {
                    // The top of the sweep is where every one of the trials reads, old and new; below it the count is evidence, not a gate.
                    oldRead.Should().Be(Trials, "band {0}, {1} dB: every trial of the older header reads at the top of the sweep", band, snr);
                    newRead.Should().Be(Trials, "band {0}, {1} dB: every trial of the new header reads at the top of the sweep", band, snr);
                }
            }
        }
    }

    private static (float[] Audio, double Signal, int Lead) Clean(BurstHeader header, FormatOpening opening)
    {
        var renderer = new BurstRenderer();
        float[] audio = new float[renderer.ReportSamples(opening)];
        renderer.RenderReport(header, opening, 0.0, audio);
        double signal = 0;
        for (int i = renderer.LeadSamples; i < audio.Length; i++)
        {
            signal += (double)audio[i] * audio[i];
        }

        return (audio, Math.Sqrt(signal / (audio.Length - renderer.LeadSamples)), renderer.LeadSamples);
    }

    private static bool Reads(float[] clean, double signal, int lead, FormatOpening opening, int format, double snrDb, Random random)
    {
        float[] audio = (float[])clean.Clone();
        double noise = signal * Math.Pow(10, -snrDb / 20);
        for (int i = 0; i < audio.Length; i++)
        {
            audio[i] += (float)(noise * Gaussian(random));
        }

        var reader = new HeaderReader();
        return reader.TryRead(audio, lead, opening, out BurstHeader read) && read.Format == format;
    }

    // Box-Muller, one value a call; the stream is the trial's own so the ordering is fixed.
    private static double Gaussian(Random random)
    {
        double u1 = 1 - random.NextDouble();
        double u2 = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
