using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158, #180): is the first format a fresh link chooses one that decodes? One first-contact burst from a station nothing is known of, with a probe behind it and without,
/// through each path at each level, given to the rules as the station gives it; then eight bursts of the format they recommend, over the same path at the same level. Set SM_FIRST_PICK=1; SM_FIRST_LEVELS
/// and SM_FIRST_SEEDS (how many) pick the levels and seeds, SM_FIRST_THREADS how many paths go side by side, SM_FIRST_PPM the clocks' offset.
/// </summary>
public class FirstPickBench
{
    private const int Sym = BurstRenderer.SymbolSamples;

    [Fact]
    public void Bench()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_FIRST_PICK") != "1", "set SM_FIRST_PICK=1");
        double[] levels = [.. (Environment.GetEnvironmentVariable("SM_FIRST_LEVELS") ?? "-8,0,8,20,28,35").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("SM_FIRST_SEEDS"), out int s) ? s : 8;
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_FIRST_THREADS"), out int t) ? t : 4;
        double ppm = double.TryParse(Environment.GetEnvironmentVariable("SM_FIRST_PPM"), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : 50;
        var jobs = ProbeChannel.Paths.SelectMany(path => levels.Select(level => (path, level))).ToArray();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            var channel = new ProbeChannel(job.path, receiverLowPass: true);
            var receiver = new TrackedReceiver();
            foreach (bool withProbe in new[] { true, false })
            {
                int decoded = 0;
                int bursts = 0;
                int none = 0;
                double rate = 0;
                var picks = new List<string>();
                for (int seed = 1; seed <= seeds; seed++)
                {
                    if (Pick(channel, receiver, job.level, seed, ppm, withProbe) is not int format)
                    {
                        none++;
                        continue;
                    }

                    int ok = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        TestBurst burst = SuddenBench.Burst(format, 2, 910_000 + (100 * seed) + i, 8, 16);
                        ok += Receive(channel, receiver, burst, null, job.level, 920_000 + (100 * seed) + i, ppm, out _, out _, out _) ? 1 : 0;
                    }

                    decoded += ok;
                    bursts += 8;
                    rate += StandardFormats.Rate(format);
                    FormatSpec spec = StandardFormats.Describe(format);
                    picks.Add(string.Create(CultureInfo.InvariantCulture, $"{spec.LowHz:F0}-{spec.TopHz:F0}/{spec.Rung}:{ok}"));
                }

                double best = StandardFormats.Rate(StandardFormats.Recommend(channel.Truth(job.level), 3.0, 0.0, null, new StandardFormats.Choosing(AsStation: true)));
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"FIRST {job.path} level {job.level} {(withProbe ? "probe" : "none ")} | not heard {none} | decoded {decoded}/{bursts} | rate {rate / Math.Max(1, seeds - none):F2} of {best:F2} | {string.Join(" ", picks)}"));
            }
        });
    }

    private static int? Pick(ProbeChannel channel, TrackedReceiver receiver, double level, int seed, double ppm, bool withProbe)
    {
        int format = StandardFormats.FirstContact;
        TestBurst burst = SuddenBench.Burst(format, 2, 900_000 + seed, 8, 16);
        bool decoded = Receive(channel, receiver, burst, withProbe ? 333 : null, level, 930_000 + seed, ppm, out float[] heard, out int found, out int probeAt);
        var quality = new double[StandardFormats.FullBandCarriers];
        double footing = LinkAdaptation.Footing(format);
        var station = new LinkAdaptation(1);
        if (decoded)
        {
            receiver.Quality.CopyTo(quality);
            quality.AsSpan(StandardFormats.Describe(format).Carriers).Fill(double.NaN);
        }
        else
        {
            var bits = new byte[BurstHeaderCodec.HeaderBits];
            BurstHeaderCodec.Write(burst.Header, bits);
            if (!receiver.MeasureOpening(heard, found - ReceiveWindow.Slack, burst.Header, bits, quality))
            {
                return null;
            }
        }

        ProbeReading probe = default;
        if (withProbe)
        {
            var q = new double[StandardFormats.FullBandCarriers];
            var bound = new double[StandardFormats.FullBandCarriers];
            if (new ProbeMeasurer().Measure(heard, probeAt, ProbeRenderer.Symbols, q, bound))
            {
                probe = new ProbeReading(q, bound);
            }
        }

        station.HeardDataClassified(2, 1, format, decoded, quality, 0, footing, false, null, null, decoded ? LossClass.Decoded : LossClass.WeakerPath, probe: probe);
        return station.ReportFor(2);
    }

    private static bool Receive(ProbeChannel channel, TrackedReceiver receiver, TestBurst burst, int? probeTones, double level, int noiseSeed, double ppm, out float[] heard, out int found, out int probeAt)
    {
        (float[] clean, int start, _) = probeTones is int tones ? channel.Clean(burst, ProbeRenderer.Symbols, tones, ppm) : channel.Clean(burst, [], ppm);
        heard = channel.Heard(clean, level, noiseSeed);
        FormatOpening opening = StandardFormats.Describe(burst.Header.Format).Opening;
        found = ProbeChannel.Found(heard, opening, start) ?? start;
        bool ok = SuddenBench.Receive(receiver, burst, heard, found - ReceiveWindow.Slack).Decoded;
        int symbols = StandardFormats.OpeningSymbols(burst.Header.Format) + burst.Header.PayloadSymbols;
        probeAt = found + (symbols * Sym) + (receiver.TryTrackedEnd(out double delay, out _) ? (int)Math.Round(delay * BurstRenderer.SampleRate) : 0);
        return ok;
    }
}
