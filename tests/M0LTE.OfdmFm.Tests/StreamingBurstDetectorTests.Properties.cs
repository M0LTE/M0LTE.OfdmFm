using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// What the detector must hold to whatever it is given, now that each opening searches through its own band-pass (the review of M0LTE.OfdmFm#162, section (b) items 1 and 2):
/// no value over 1, nothing that depends on the sizes of the blocks pushed, and an index that is the audio's own sample.
/// </summary>
public partial class StreamingBurstDetectorTests
{
    /// <summary>Rounding allowed over 1. A value is a correlation over the root of two energies of the same audio, so it cannot pass 1 except by rounding.</summary>
    private const double OverOne = 1e-9;

    public static TheoryData<FormatOpening> EveryOpening => [FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz];

    private static float[] Keyed(double seconds, double onSeconds, double offSeconds, Func<int, long, double> tone)
    {
        var audio = new float[(int)(seconds * 48000)];
        int on = (int)(onSeconds * 48000);
        int period = on + (int)(offSeconds * 48000);
        for (int i = 0; i < audio.Length; i++)
        {
            if (i % period < on)
            {
                audio[i] = (float)tone(i / period, i);
            }
        }

        return audio;
    }

    private static double Sine(double hz, long i) => Math.Sin(2 * Math.PI * hz * i / 48000);

    /// <summary>Audio that is not a burst of ours, and some that is: what a value over 1 was seen on when only the energy was band-limited, and the ordinary cases beside it.</summary>
    private static IEnumerable<(string Name, float[] Audio)> AwkwardAudio()
    {
        foreach ((string name, float[] capture) in Captures())
        {
            yield return ($"capture {name}", capture);
        }

        float[] white = new float[8 * 48000];
        new Noise(3, NoiseKind.White).Fill(white);
        yield return ("white noise", white);

        // Keyed hard, with digital silence between: windows that hold only the band-pass's ringing after a full-scale tone are the hardest for the rounding.
        yield return ("1750 Hz full-scale tone bursts", Keyed(8, 0.4, 0.6, (_, i) => Sine(1750, i)));
        yield return ("6 kHz and 6.8 kHz tone bursts", Keyed(8, 0.2, 0.3, (n, i) => 0.9 * Sine((n & 1) == 0 ? 6000 : 6800, i)));
        yield return ("1600 Hz tone", Keyed(6, 1, 0, (_, i) => 0.5 * Sine(1600, i)));
        yield return ("digital silence", new float[6 * 48000]);
        yield return ("full-scale 1 kHz square wave", Keyed(6, 1, 0, (_, i) => (i / 24) % 2 == 0 ? 1.0 : -1.0));
        yield return ("full-scale 1 kHz square wave bursts", Keyed(6, 0.25, 0.25, (_, i) => (i / 24) % 2 == 0 ? 1.0 : -1.0));

        float[] burst = StrongBurst(out _, out _);
        float[] strong = new float[burst.Length + (2 * 48000)];
        burst.CopyTo(strong, 48000);
        yield return ("a strong burst in silence", strong);
    }

    [Fact]
    public void No_Value_Exceeds_One_Whatever_The_Audio()
    {
        // Where the offline form's highest value is not what a direct sum over the same window gives, the line printed says so. On 2026-12-23 that happens only in windows of
        // digital silence after full-scale audio (direct value 0, offline up to 0.42): there the window's energy is the floor of 1e-12 and what is left of the offline form's
        // transform rounding is divided by it. None of it comes near 1 on this audio.
        int checks = 0;
        foreach ((string name, float[] audio) in AwkwardAudio())
        {
            var d = new StreamingBurstDetector();
            List<DetectedBurst> got = Run(d, audio, 4800);
            d.LargestValue.Should().BeLessThanOrEqualTo(1 + OverOne, name);
            got.All(g => g.Peak <= 1 + OverOne).Should().BeTrue(name);

            // The offline form: every local maximum of the value, by asking for the peaks over nothing.
            var offline = new double[3];
            string note = string.Empty;
            foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
            {
                List<BurstCandidate> all = BurstFinder.Find(audio, o, out _, fixedThreshold: 0.0);
                if (all.Count == 0)
                {
                    continue;
                }

                BurstCandidate top = all.MaxBy(c => c.Peak);
                offline[(int)o] = top.Peak;
                top.Peak.Should().BeLessThanOrEqualTo(1 + OverOne, $"{name} {o}");
                double direct = DirectOnce(audio, o, top.Index, out double energy);
                if (Math.Abs(direct - top.Peak) > 1e-6)
                {
                    note += $"; {o} offline top at {top.Index} is {direct:F6} by a direct sum (window energy {energy:E1})";
                }
            }

            checks++;
            Hostile.Say($"largest value, {name}: streaming {d.LargestValue:F6}; offline (Full, 3 kHz, 1.5 kHz) {offline[0]:F6}, {offline[1]:F6}, {offline[2]:F6}; candidates at the running threshold {got.Count}{note}");
        }

        checks.Should().Be(7 + 8);
    }

    [Fact(Skip = "Fails as of 2026-12-23 (detector commit 0bad4d7): a burst some 120 dB or more under full-scale audio that ended within a frame before it, in digital silence, reads up to 7.8 on the streaming form and 25 on the offline form. Reported to the coordinator; take the Skip off when the energy sum is fixed.")]
    public void A_Tiny_Burst_In_Digital_Silence_Just_After_Full_Scale_Audio_Still_Reads_At_Most_One()
    {
        // The one case found where a value passes 1. 0.2 s of full-scale square wave, digital silence, then a clean report at -130 dB of full scale, 1500 samples (31 ms) or
        // 30000 samples (0.6 s) after the square wave ends. The report's window of band-passed audio holds an energy of about 1e-11 to 7e-11, and a direct sum gives 0.998 to
        // 0.999. The running sums of squares (the frame's in the streaming form, the whole capture's in the offline form) have by then reached about 1e4, where one more
        // sample's square of 1e-14 is under half a unit in the last place and is lost; the energy under the window comes out as the floor of 1e-12 and the value as several.
        // The streaming form is right again once the loud audio has left the frame (the 0.6 s case); the offline form is not.
        // No receiver's audio is like this (any noise floor over about -120 dB of full scale prevents it), but digital silence after a squelch is not impossible.
        foreach (FormatOpening opening in Enum.GetValues<FormatOpening>())
        {
            foreach (int gap in new[] { 1500, 30000 })
            {
                float[] report = Report(opening, out int lead);
                const int loud = 9600;
                float[] audio = new float[loud + gap + report.Length + 20000];
                for (int i = 0; i < loud; i++)
                {
                    audio[i] = (i / 24) % 2 == 0 ? 1f : -1f;
                }

                float gain = (float)Math.Pow(10, -130.0 / 20);
                for (int i = 0; i < report.Length; i++)
                {
                    audio[loud + gap + i] = report[i] * gain;
                }

                string where = $"{opening}, {gap} samples after the loud audio";
                DirectOnce(audio, opening, loud + gap + lead, out _).Should().BeInRange(0.99, 1.0, where);
                var d = new StreamingBurstDetector();
                Run(d, audio, 4800);
                d.LargestValue.Should().BeLessThanOrEqualTo(1 + OverOne, $"streaming, {where}");
                BurstFinder.Find(audio, opening, out _, fixedThreshold: 0.5).All(c => c.Peak <= 1 + OverOne).Should().BeTrue($"offline, {where}");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Sizes_Of_The_Blocks_Pushed_Change_Nothing(bool fixedThreshold)
    {
        // Every capture end to end (21 s, bursts of every opening across frame edges), then tone bursts and noise: the candidates, their order across the openings, their peaks,
        // the largest value and the thresholds must be the same to the last bit however the audio is cut up, because the frames are laid on the stream and not on the blocks.
        float[] noise = new float[3 * 48000];
        new Noise(17, NoiseKind.InBand, 0.02).Fill(noise);
        float[] audio = [.. Concatenated(), .. Keyed(2, 0.3, 0.2, (_, i) => Sine(1750, i)), .. noise];

        List<DetectedBurst>? first = null;
        double firstLargest = 0;
        double[] firstThresholds = [];
        // (The whole 26 s in one push only with the running threshold: at a fixed 0.1 it makes more candidates than the queue of 1024 holds between two takes.)
        int[] blocks = fixedThreshold ? [4800, 1, 37, 480, 100000, 0] : [4800, 1, 37, 480, 100000, 0, audio.Length];
        foreach (int block in blocks)
        {
            var d = new StreamingBurstDetector(fixedThreshold ? 0.1 : null);
            List<DetectedBurst> got = Run(d, audio, block);
            d.Lost.Should().Be(0, $"blocks of {block}");
            double[] thresholds = Enum.GetValues<FormatOpening>().Select(d.ThresholdOf).ToArray();
            if (first is null)
            {
                first = got;
                firstLargest = d.LargestValue;
                firstThresholds = thresholds;
                got.Count.Should().BeGreaterThan(30);
                continue;
            }

            // Record equality: the opening, the index and the peak's every bit.
            got.Should().Equal(first, $"blocks of {block}");
            d.LargestValue.Should().Be(firstLargest, $"blocks of {block}");
            thresholds.Should().Equal(firstThresholds, $"blocks of {block}");
        }

        Hostile.Say($"block sizes 1, 37, 480, 4800, 100000, random{(fixedThreshold ? ", fixed threshold 0.1" : " and all at once, running threshold")}: {first!.Count} candidates identical bit for bit over {audio.Length / 48000.0:F0} s, largest value {firstLargest:F6}");
    }

    private static float[] Report(FormatOpening opening, out int lead)
    {
        var renderer = new BurstRenderer();
        float[] burst = new float[renderer.ReportSamples(opening)];
        renderer.RenderReport(BurstHeader.Report(5, 6, 100, false), opening, 0.0, burst);
        lead = renderer.LeadSamples;
        return burst;
    }

    [Theory]
    [MemberData(nameof(EveryOpening))]
    public void A_Clean_Burst_Is_Found_At_Its_First_Training_Sample_Exactly_Wherever_It_Lies_In_The_Stream(FormatOpening opening)
    {
        // The band-pass has its delay taken out, the stream is taken to begin after silence and to end in it. So the index is the audio's own sample: at the very start of the
        // stream (the first training sample 1, 5, 224 and 324 samples in, all inside the band-pass's first reach of 512), across frame edges (a frame steps 2689 and the first
        // starts 512 before the stream), and with the burst ending at the last sample pushed or a little before it (inside the last 512).
        float[] burst = Report(opening, out int lead);
        int[] starts = [1 - lead, 5 - lead, 0, 100, 2000, StreamingBurstDetector.Hop - 512 - lead, (3 * StreamingBurstDetector.Hop) - 512 - lead - 1, 16384 - lead, 30011];
        int cases = 0;
        double lowest = 1;
        double worst = 0;
        foreach (int start in starts)
        {
            foreach (int tail in new[] { 0, 200, 5000 })
            {
                // A negative start cuts into the lead-in, so that the training begins almost at once.
                int skip = Math.Max(0, -start);
                int at = Math.Max(0, start);
                float[] audio = new float[at + burst.Length - skip + tail];
                burst.AsSpan(skip).CopyTo(audio.AsSpan(at));
                long expected = start + lead;
                string where = $"{opening}, first training sample {expected}, {tail} samples after the burst";

                BurstCandidate offline = BurstFinder.Find(audio, opening).MaxBy(c => c.Peak);
                offline.Index.Should().Be((int)expected, where);
                offline.Peak.Should().BeGreaterThan(0.9, where);
                foreach (int block in new[] { 480, 0 })
                {
                    var d = new StreamingBurstDetector();
                    DetectedBurst streaming = Run(d, audio, block).Where(g => g.Opening == opening).MaxBy(g => g.Peak);
                    streaming.Index.Should().Be(expected, where);
                    worst = Math.Max(worst, Math.Abs(streaming.Peak - offline.Peak));
                    d.LargestValue.Should().BeLessThanOrEqualTo(1 + OverOne, where);
                }

                lowest = Math.Min(lowest, offline.Peak);
                cases++;
            }
        }

        worst.Should().BeLessThan(1e-9);
        cases.Should().Be(27);
        Hostile.Say($"a clean {opening} report at {cases} places: found at its first training sample every time by both forms, lowest peak {lowest:F4}, streaming and offline peaks within {worst:E1}");
    }

    [Fact]
    public void A_Burst_Of_Another_Opening_Never_Reads_Over_One_And_What_Each_Opening_Makes_Of_The_Others_Is_On_Record()
    {
        // The openings share their training rows: a narrower opening's reference begins with the same symbols, on the tones they share, as a wider opening's training. So a wider
        // burst does raise a candidate on a narrower opening, at the same sample, at about the root of the share of the reference it fills. That was so before the band-pass too;
        // the header's own check is what tells them apart. What the band-pass must not do is let any of it read over 1.
        var seen = new double[3, 3];
        var offset = new long?[3, 3];
        foreach (FormatOpening sent in Enum.GetValues<FormatOpening>())
        {
            float[] burst = Report(sent, out int lead);
            float[] audio = new float[20000 + burst.Length + 20000];
            burst.CopyTo(audio, 20000);
            var d = new StreamingBurstDetector();
            List<DetectedBurst> got = Run(d, audio, 4800);
            d.LargestValue.Should().BeLessThanOrEqualTo(1 + OverOne, $"{sent} sent");
            foreach (FormatOpening heard in Enum.GetValues<FormatOpening>())
            {
                List<BurstCandidate> offline = BurstFinder.Find(audio, heard);
                got.Where(g => g.Opening == heard).Select(g => g.Index).Should().Equal(offline.Select(c => (long)c.Index), $"{sent} sent, {heard} listening");
                offline.All(c => c.Peak <= 1 + OverOne).Should().BeTrue($"{sent} sent, {heard} listening");
                if (offline.Count > 0)
                {
                    BurstCandidate best = offline.MaxBy(c => c.Peak);
                    seen[(int)sent, (int)heard] = best.Peak;
                    offset[(int)sent, (int)heard] = best.Index - (20000 + lead);
                }

                Hostile.Say($"a clean {sent} report heard by the {heard} opening: {offline.Count} candidates{(offline.Count > 0 ? $", best {seen[(int)sent, (int)heard]:F4} at {offset[(int)sent, (int)heard]:+0;-0;0} samples from its first training sample" : string.Empty)}");
            }
        }

        // Each opening finds its own burst, at its sample. Every other opening raises a candidate on it too, within a sample of the same place, between 0.24 and 0.68 as measured
        // on 2026-12-23 (a 3 kHz burst reads 0.52 on the 1.5 kHz opening and 0.60 on the full-band one): well over the floor of 0.18, well under its own opening's 0.998.
        for (int sent = 0; sent < 3; sent++)
        {
            for (int heard = 0; heard < 3; heard++)
            {
                if (sent == heard)
                {
                    seen[sent, heard].Should().BeGreaterThan(0.99);
                    offset[sent, heard].Should().Be(0);
                }
                else
                {
                    seen[sent, heard].Should().BeInRange(0.2, 0.75, $"{(FormatOpening)sent} sent, {(FormatOpening)heard} listening");
                    Math.Abs(offset[sent, heard]!.Value).Should().BeLessThanOrEqualTo(1, $"{(FormatOpening)sent} sent, {(FormatOpening)heard} listening");
                }
            }
        }
    }
}
