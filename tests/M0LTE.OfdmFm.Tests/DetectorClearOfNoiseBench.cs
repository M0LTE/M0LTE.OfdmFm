using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: what the "clear of the noise" factor (<see cref="Station.ClearOfNoise"/>) does to a station that hears one weak distant station it cannot always read. A candidate that
/// stands at least that many times the threshold and whose header will not read holds the channel for its opening and a second more. Too low a factor and a station defers to bursts it has no use for; too high
/// and it talks over bursts it could nearly read. With the search taken through the opening's band (M0LTE.OfdmFm#158) the threshold means something else than it did, so the factor is chosen again here.
/// <para>
/// One listening station, carrier sense off, steady noise through an 8 kHz receiver (the simulator's FM-shaped noise, or white with <c>SM_CLEAR_NOISE=white</c>). The distant station sends a 20-byte
/// first-contact burst to a third station every four seconds or so for three minutes. Seeds 1 to 8. The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive.
/// Set <c>SM_CLEAR_BENCH=1</c>; <c>SM_CLEAR_LEVELS</c> is from:to:step, <c>SM_CLEAR_FACTORS</c> a list.
/// </para>
/// </summary>
public class DetectorClearOfNoiseBench
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int WarmSamples = 10 * 48000;

    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static float[] Build(double level, int seed, bool white, out List<(int Start, int Length)> bursts)
    {
        var rng = new Random((seed * 7919) + 13);
        bursts = [];
        var made = new List<(int At, TestBurst Burst)>();
        int at = WarmSamples;
        while (at < 180 * 48000)
        {
            var datagram = new byte[20];
            rng.NextBytes(datagram);
            TestBurst burst = TestBurst.Data(2, 9, StandardFormats.FirstContact, [datagram]);
            at += rng.Next(0, 4096);
            made.Add((at, burst));
            at += burst.Audio.Length + (int)(2.5 * 48000);
        }

        var s = new float[at + 48000];
        foreach ((int start, TestBurst burst) in made)
        {
            burst.Audio.CopyTo(s, start);
            bursts.Add((start + burst.Lead, burst.Length));
        }

        if (white)
        {
            // The same density at 1 kHz as the FM-shaped noise at this level (12.53 / 1348.4 of its mean density).
            double sigma = NoiseFor(level) * Math.Sqrt(12.53 / 1348.4);
            var r = new Random((seed * 104729) + 7);
            for (int i = 0; i < s.Length; i++)
            {
                double u = 1.0 - r.NextDouble();
                double v = r.NextDouble();
                s[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * v));
            }
        }
        else
        {
            new FmNoise((seed * 104729) + 7, NoiseFor(level)).AddTo(s);
        }

        new Filter(8000).Process(s);
        return s;
    }

    [Fact]
    public void Bench()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CLEAR_BENCH") != "1", "set SM_CLEAR_BENCH=1");
        string[] lv = (Environment.GetEnvironmentVariable("SM_CLEAR_LEVELS") ?? "-27:-13:1").Split(':');
        double[] factors = (Environment.GetEnvironmentVariable("SM_CLEAR_FACTORS") ?? "2,2.5,3,1000").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        bool white = Environment.GetEnvironmentVariable("SM_CLEAR_NOISE") == "white";
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_CLEAR_THREADS"), out int t) ? t : 20;
        var levels = new List<double>();
        for (double v = double.Parse(lv[0], CultureInfo.InvariantCulture); v <= double.Parse(lv[1], CultureInfo.InvariantCulture) + 1e-9; v += lv.Length > 2 ? double.Parse(lv[2], CultureInfo.InvariantCulture) : 1)
        {
            levels.Add(v);
        }

        Hostile.Say("CLEAR noise | level | factor | bursts | read % | not read but channel held over at least half the burst % | neither % | busy % of all time | busy with nothing on the air % | mean wait for the channel at a random moment, s | longest busy spell s");
        var jobs = new List<(double Level, double Factor, int Seed)>();
        foreach (double level in levels)
        {
            foreach (double factor in factors)
            {
                for (int seed = 1; seed <= 8; seed++)
                {
                    jobs.Add((level, factor, seed));
                }
            }
        }

        var sums = new ConcurrentDictionary<(double, double), double[]>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            float[] s = Build(job.Level, job.Seed, white, out List<(int Start, int Length)> bursts);
            var station = new Station(new Random(job.Seed), runJobsInline: true) { CarrierSenseEnabled = false, ClearOfNoiseFactor = job.Factor };
            var read = new List<long>();
            var spells = new List<(long From, long To)>();
            long since = -1;
            station.CandidateJudged = (index, _, ok, _) =>
            {
                if (ok)
                {
                    read.Add(index);
                }
            };
            station.ChannelBusy += e =>
            {
                if (e.Busy)
                {
                    if (since < 0)
                    {
                        since = station.SampleCount;
                    }
                }
                else if (since >= 0)
                {
                    spells.Add((since, station.SampleCount));
                    since = -1;
                }
            };
            for (int at = 0; at < s.Length; at += 480)
            {
                station.Push(s.AsSpan(at, Math.Min(480, s.Length - at)));
            }

            if (since >= 0)
            {
                spells.Add((since, s.Length));
            }

            long Overlap(long a, long b)
            {
                long sum = 0;
                foreach ((long from, long to) in spells)
                {
                    sum += Math.Max(0, Math.Min(b, to) - Math.Max(a, from));
                }

                return sum;
            }

            int got = 0;
            int held = 0;
            long onAir = 0;
            foreach ((int start, int length) in bursts)
            {
                // "On the air" allows the frame or two a station takes to say so after a burst ends.
                onAir += Overlap(start, start + length + 9600);
                if (read.Any(i => Math.Abs(i - start) < Sym))
                {
                    got++;
                }
                else if (Overlap(start, start + length) * 2 >= length)
                {
                    held++;
                }
            }

            long total = s.Length - WarmSamples;
            long busy = Overlap(WarmSamples, s.Length);
            double wait = 0;
            double longest = 0;
            foreach ((long from, long to) in spells)
            {
                double d = (to - Math.Max(from, WarmSamples)) / 48000.0;
                if (d > 0)
                {
                    wait += d * d / 2;
                    longest = Math.Max(longest, d);
                }
            }

            double[] sum = sums.GetOrAdd((job.Level, job.Factor), _ => new double[8]);
            lock (sum)
            {
                sum[0] += bursts.Count;
                sum[1] += got;
                sum[2] += held;
                sum[3] += busy;
                sum[4] += busy - onAir;
                sum[5] += total;
                sum[6] += wait;
                sum[7] = Math.Max(sum[7], longest);
            }
        });

        foreach (double level in levels)
        {
            foreach (double factor in factors)
            {
                double[] r = sums[(level, factor)];
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"CLEAR {(white ? "white" : "fm")} | {level} | {factor} | {r[0]:F0} | {100 * r[1] / r[0]:F0} | {100 * r[2] / r[0]:F0} | {100 * (r[0] - r[1] - r[2]) / r[0]:F0} | {100 * r[3] / r[5]:F1} | {100 * Math.Max(0, r[4]) / r[5]:F1} | {r[6] / (r[5] / 48000.0):F2} | {r[7]:F1}"));
            }
        }
    }
}
