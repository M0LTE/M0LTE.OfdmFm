using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#158, the safety margin): how often a burst is lost against the margin the arithmetic gives its format on the true path. Two whole stations in the
/// simulator; station 1 sends every burst at one named format, so nothing adapts, and station 2 finds, times, reads and decodes each as it would on the air. A burst lost because its header
/// was not read is counted apart from one whose payload failed. Set SM_MARGIN_CURVE=1 and SM_MC_OUT to a file: one line a run is appended as it ends and a rerun skips what the file holds.
/// SM_MC_THREADS (4), SM_MC_BURSTS (15 a seed), SM_MC_PATHS, SM_MC_WIDTHS, SM_MC_LEVELS, SM_MC_LENGTHS, SM_MC_MARGINS and SM_MC_SEEDS narrow or widen it. Every switch is this probe's alone.
/// </summary>
public class MarginCurveProbe
{
    private const int Tones = StandardFormats.FullBandCarriers;

    // The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive, with the path's own gain at 1 kHz counted: 0.004 rms of the simulator's noise is 60.36 dB.
    internal static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    internal static double ToneHz(int tone) => (9 + tone) * 48000.0 / 2048;

    private static readonly (string Name, AudioCurve? Curve)[] Paths =
    [
        ("flat", null),
        ("wall", UnlikeRadioCase.ReadingCurve),
        ("slope", UnlikeRadioCase.WinchesterCurve),
    ];

    /// <summary>The power gain of a transmit curve on each tone, from the simulator's own filter.</summary>
    internal static double[] Response(AudioCurve? curve)
    {
        var gain = new double[Tones];
        Array.Fill(gain, 1.0);
        if (curve is null)
        {
            return gain;
        }

        var h = new float[1024];
        h[0] = 1;
        curve.Build().Process(h);
        for (int c = 0; c < Tones; c++)
        {
            double re = 0;
            double im = 0;
            double w = 2 * Math.PI * ToneHz(c) / 48000;
            for (int i = 0; i < h.Length; i++)
            {
                re += h[i] * Math.Cos(w * i);
                im -= h[i] * Math.Sin(w * i);
            }

            gain[c] = (re * re) + (im * im);
        }

        return gain;
    }

    /// <summary>The simulator's noise on each tone against its noise at 1 kHz (flat to about 300 Hz, then rising 20 dB a decade).</summary>
    internal static double NoiseShape(double hz)
    {
        const double A = 48000.0 / (2 * Math.PI * 300);
        static double G(double f) => 1 + (2 * A * (1 + A) * (1 - Math.Cos(2 * Math.PI * f / 48000)));
        return G(hz) / G(1000.0);
    }

    /// <summary>The true signal to noise on each tone for a full-band burst at full drive.</summary>
    internal static double[] TrueQuality(double levelDb, double[] response)
    {
        var q = new double[Tones];
        for (int c = 0; c < Tones; c++)
        {
            q[c] = Math.Pow(10, levelDb / 10) * response[c] / NoiseShape(ToneHz(c));
        }

        return q;
    }

    /// <summary>
    /// The margin with dead tones counted as nothing (the rule in docs/dev/on-air-change-158.md): below the bits table's first point a tone's bits fall with its signal. On the library's lattice.
    /// </summary>
    internal static double HonestMargin(int format, double[] quality)
    {
        FormatSpec s = StandardFormats.Describe(format);
        int n = s.Carriers;
        double lift = (double)Tones / n * Math.Pow(10, s.DriveDb / 10);
        double need = s.InfoBitsPerCarrier * n;
        double floor = StandardFormats.Carried(s.ConstellationBits, -10.0);
        bool Holds(double reductionDb)
        {
            double scale = Math.Pow(10, -reductionDb / 10);
            double sum = 0;
            for (int c = 0; c < n; c++)
            {
                double snr = lift * quality[c] * scale;
                sum += snr < 0.1 ? floor * snr / 0.1 : StandardFormats.Carried(s.ConstellationBits, 10 * Math.Log10(snr));
            }

            return sum >= need;
        }

        const double Step = 80.0 / 512;
        if (!Holds(-40))
        {
            return -40;
        }

        int lo = 0;
        int hi = 512;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (Holds(-40 + (mid * Step)))
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return -40 + (lo * Step);
    }

    /// <summary>The fastest format that holds with this margin on the true path, by the honest arithmetic: what a recommender that knew the path exactly would name. Null when none does.</summary>
    internal static int? Fastest(double[] quality, double marginDb)
    {
        int? best = null;
        double bestMargin = 0;
        for (int f = 0; f < StandardFormats.Count; f++)
        {
            if (StandardFormats.Rate(f) < StandardFormats.Rate(StandardFormats.FirstContact))
            {
                continue;
            }

            double m = HonestMargin(f, quality);
            if (m < marginDb)
            {
                continue;
            }

            if (best is not int b || StandardFormats.RateInThousandths(f) > StandardFormats.RateInThousandths(b) || (StandardFormats.RateInThousandths(f) == StandardFormats.RateInThousandths(b) && m > bestMargin))
            {
                best = f;
                bestMargin = m;
            }
        }

        return best;
    }

    internal static string[] List(string name, string fallback) => (Environment.GetEnvironmentVariable(name) ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries);

    private sealed record Job(string Path, AudioCurve? Curve, bool BandLimited, double Level, int Format, double Honest, double Library, bool Long, int Seed)
    {
        public string Key => string.Create(CultureInfo.InvariantCulture, $"MC {Path} {(BandLimited ? "lp8" : "wide")} level {Level} fmt {Format} {(Long ? "long" : "short")} seed {Seed} ");
    }

    [Fact]
    public void Probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MARGIN_CURVE") != "1", "set SM_MARGIN_CURVE=1");
        string? outPath = Environment.GetEnvironmentVariable("SM_MC_OUT");
        Assert.False(string.IsNullOrEmpty(outPath), "set SM_MC_OUT to the results file");
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_MC_THREADS"), out int t) ? t : 4;
        int bursts = int.TryParse(Environment.GetEnvironmentVariable("SM_MC_BURSTS"), out int b) ? b : 15;
        string[] paths = List("SM_MC_PATHS", "flat,wall,slope");
        string[] widths = List("SM_MC_WIDTHS", "lp8,wide");
        string[] lengths = List("SM_MC_LENGTHS", "short,long");
        double[] levels = [.. List("SM_MC_LEVELS", "-8,0,8,16,28").Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        double[] margins = [.. List("SM_MC_MARGINS", "-1,0,1,2,3,4,5,6,7").Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        int[] seeds = [.. List("SM_MC_SEEDS", "1,2,3,4,5,6,7,8").Select(int.Parse)];

        var done = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(outPath))
        {
            foreach (string line in File.ReadLines(outPath))
            {
                int bar = line.IndexOf('|', StringComparison.Ordinal);
                if (line.StartsWith("MC ", StringComparison.Ordinal) && bar > 0)
                {
                    done.Add(line[..bar]);
                }
            }
        }

        var jobs = new List<Job>();
        var gate = new object();
        foreach ((string name, AudioCurve? curve) in Paths)
        {
            if (!paths.Contains(name))
            {
                continue;
            }

            double[] response = Response(curve);
            foreach (double level in levels)
            {
                double[] quality = TrueQuality(level, response);
                var formats = new SortedDictionary<int, double>();
                foreach (double margin in margins)
                {
                    if (Fastest(quality, margin) is int f)
                    {
                        formats[f] = HonestMargin(f, quality);
                    }
                }

                foreach ((int format, double honest) in formats)
                {
                    double library = StandardFormats.MarginDb(format, quality);
                    lock (gate)
                    {
                        File.AppendAllText(outPath!, string.Create(CultureInfo.InvariantCulture, $"FORMAT {name} level {level} fmt {format} rate {StandardFormats.Rate(format):F2} honest {honest:F2} library {library:F2}\n"));
                    }

                    foreach (string width in widths)
                    {
                        foreach (string length in lengths)
                        {
                            foreach (int seed in seeds)
                            {
                                var job = new Job(name, curve, width == "lp8", level, format, honest, library, length == "long", seed);
                                if (!done.Contains(job.Key))
                                {
                                    jobs.Add(job);
                                }
                            }
                        }
                    }
                }
            }
        }

        // the long runs first, so the pool stays even
        jobs = [.. jobs.OrderBy(j => j.Seed).ThenBy(j => j.Level)];
        Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            string line = Run(job, bursts);
            lock (gate)
            {
                File.AppendAllText(outPath!, line + "\n");
            }
        });
    }

    private static string Run(Job job, int bursts)
    {
        using var rig = new SimRig(2, seed: job.Seed, noise: NoiseFor(job.Level), bandLimitedReceiveAudio: job.BandLimited);
        rig.Nodes[0].TransmitCurve = job.Curve;
        Station sender = rig.Stations[0];
        Station receiver = rig.Stations[1];
        SimNode node = rig.Nodes[0];
        int decoded = 0;
        int failed = 0;
        var loss = new SortedDictionary<string, int>(StringComparer.Ordinal);
        double measuredSum = 0;
        int measured = 0;
        double footingSum = 0;
        double estimatedSum = 0;
        int estimated = 0;
        var gate = new object();
        receiver.AdaptationCalled = c =>
        {
            if (c.IsReport || c.Sender != 1 || c.Format != job.Format)
            {
                return;
            }

            lock (gate)
            {
                if (c.Decoded)
                {
                    decoded++;
                    var around = new List<double>();
                    for (int tone = 0; tone < c.Quality.Length; tone++)
                    {
                        double hz = ToneHz(tone);
                        if (hz >= 800 && hz <= 1200 && !double.IsNaN(c.Quality[tone]) && c.Quality[tone] > 0)
                        {
                            around.Add(10 * Math.Log10(c.Quality[tone]));
                        }
                    }

                    // the margin this burst's own measurement gives its format, on the common footing: what the receiver believes, beside the true figure
                    int used = StandardFormats.Describe(job.Format).Carriers;
                    if (c.FootingDb is double foot && c.Quality.Length == Tones)
                    {
                        var own = new double[Tones];
                        bool whole = true;
                        for (int tone = 0; tone < used; tone++)
                        {
                            whole &= !double.IsNaN(c.Quality[tone]);
                            own[tone] = c.Quality[tone] / Math.Pow(10, foot / 10);
                        }

                        if (whole)
                        {
                            estimatedSum += HonestMargin(job.Format, own);
                            estimated++;
                        }
                    }

                    if (around.Count > 0)
                    {
                        around.Sort();
                        measuredSum += around[around.Count / 2];
                        footingSum += c.FootingDb ?? 0;
                        measured++;
                    }
                }
                else
                {
                    failed++;
                    string name = c.Loss.ToString();
                    loss[name] = loss.GetValueOrDefault(name) + 1;
                }
            }
        };

        // A realistic burst: up to seven 200-byte frames, no more than fits about 1.5 s of payload. A short one: a single 30-byte datagram, as the other simulator cases send.
        int count = 1;
        int size = 30;
        if (job.Long)
        {
            int room = PayloadCodec.Capacity(job.Format, 34) - 24;
            size = Math.Clamp(room, 30, 200);
            count = Math.Clamp(room / (size + 4), 1, 7);
        }

        int Sent()
        {
            long last = long.MinValue;
            int n = 0;
            foreach ((long clock, TransmittedEvent e) in node.Transmitted)
            {
                if (e.Format == job.Format && clock != last)
                {
                    n++;
                    last = clock;
                }
            }

            return n;
        }

        rig.RunTo(6);
        int tag = 0;
        int notFound = 0;
        int unreadable = 0;
        int unsent = 0;
        double symbols = 0;
        for (int k = 0; k < bursts; k++)
        {
            int sentBefore = Sent();
            int heardBefore;
            lock (gate)
            {
                heardBefore = decoded + failed;
            }

            long readsBefore = receiver.HeaderReads;
            sender.Adaptation.HeardReport(2, job.Format, failed: false, now: sender.Seconds);
            bool accepted = true;
            for (int d = 0; d < count && accepted; d++)
            {
                tag++;
                int attempts = 0;
                while (sender.Send(SimRig.Datagram(tag, size), SimRig.Address(2), SimRig.Address(1), LinkProtocol.NoLayer3, new HostTag(tag), reportWanted: false, SendPriority.Ordinary, job.Format) != SendResult.Accepted)
                {
                    rig.Run(1);
                    if (++attempts > 30)
                    {
                        accepted = false;
                        break;
                    }
                }
            }

            double deadline = sender.Seconds + 40;
            while (Sent() == sentBefore && sender.Seconds < deadline)
            {
                rig.Run(0.25);
            }

            // long enough for the receive job to finish and any report to go back
            rig.Run(2.0);
            int sent = Sent() - sentBefore;
            if (sent == 0)
            {
                unsent++;
                continue;
            }

            symbols += node.Transmitted[^1].Event.AirtimeSeconds;
            int heard;
            lock (gate)
            {
                heard = decoded + failed - heardBefore;
            }

            if (heard < sent)
            {
                if (receiver.HeaderReads == readsBefore)
                {
                    notFound += sent - heard;
                }
                else
                {
                    unreadable += sent - heard;
                }
            }
        }

        int total = Sent();
        string classes = loss.Count == 0 ? "-" : string.Join(",", loss.Select(kv => $"{kv.Key}:{kv.Value}"));
        return job.Key + string.Create(CultureInfo.InvariantCulture,
            $"| rate {StandardFormats.Rate(job.Format):F2} honest {job.Honest:F2} library {job.Library:F2} | sent {total} decoded {decoded} payload {failed} notfound {notFound} unreadable {unreadable} unsent {unsent} | air {(total == 0 ? 0 : symbols / Math.Max(1, total - 0)):F2} | loss {classes} | q1k {(measured == 0 ? double.NaN : measuredSum / measured):F1} footing {(measured == 0 ? double.NaN : footingSum / measured):F1} est {(estimated == 0 ? double.NaN : estimatedSum / estimated):F2}");
    }
}
