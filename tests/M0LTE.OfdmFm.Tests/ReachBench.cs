using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#153): what fails first at the edge of reach. First-contact bursts (format 192) are laid in a long stream of the simulator's FM-shaped noise, through the
/// same filters in the same order as <see cref="SimChannel"/> applies them, and each stage of the receive chain is scored on its own: the streaming detector the station runs (with its running threshold),
/// where it put the start, the header read from there, the header read from the true start, and the payload decoded with the true header at the true start. See <c>docs/dev/reach-investigation.md</c>.
/// <para>Set <c>SM_REACH_BENCH=1</c>. <c>SM_REACH_PARTS</c> picks the parts (calib, stages, false, offset, station, subband; default all but station). <c>SM_REACH_LEVELS</c> is from:to:step,
/// <c>SM_REACH_CASES</c> and <c>SM_REACH_VARIANTS</c> filter by name, <c>SM_REACH_BURSTS</c> is the bursts per seed (default 25, so 200 a point over seeds 1 to 8), <c>SM_REACH_THREADS</c> the runs side by side.</para>
/// </summary>
public partial class ReachBench
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = BurstRenderer.FftSize;
    private const int Cp = BurstRenderer.CyclicPrefix;
    /// <summary>The format under test: the first-contact format unless <c>SM_REACH_FORMAT</c> names another (to set these figures beside docs/sensitivity.md's slow wide formats).</summary>
    private static readonly int Format = int.TryParse(Environment.GetEnvironmentVariable("SM_REACH_FORMAT"), out int f) ? f : StandardFormats.FirstContact;
    private static readonly FormatOpening Opening = StandardFormats.Describe(Format).Opening;
    private static readonly int Tones = HeaderReader.OpeningCarriers(Opening);
    private static readonly int OpeningSymbols = HeaderReader.TrainingSymbolCount(Opening) + HeaderReader.HeaderSymbolCount(Opening);

    /// <summary>
    /// <c>SM_REACH_NOISE=white</c>: white noise (before the receiver's filters) in place of the FM-shaped noise, with the same density at 1 kHz, so the level still means the signal to noise ratio on a tone at 1 kHz
    /// for a full-band burst at full drive. The FM-shaped noise's density at 1 kHz is 12.53 / 1348.4 of its mean density (its shape is 1 + 2a(1+a)(1 - cos w), a = 48000 / (2 pi 300)).
    /// </summary>
    private static readonly int DatagramBytes = int.TryParse(Environment.GetEnvironmentVariable("SM_REACH_BYTES"), out int n) ? n : 20;

    private static readonly bool WhiteNoise = Environment.GetEnvironmentVariable("SM_REACH_NOISE") == "white";
    private static readonly double WhiteShare = Math.Sqrt(12.53 / 1348.4);

    private static void AddNoise(float[] s, int seed, double rms)
    {
        if (!WhiteNoise)
        {
            new FmNoise(seed, rms).AddTo(s);
            return;
        }

        var rng = new Random(seed);
        double sigma = rms * WhiteShare;
        for (int i = 0; i < s.Length; i++)
        {
            double u = 1.0 - rng.NextDouble();
            double v = rng.NextDouble();
            s[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * v));
        }
    }
    private const int WarmSamples = 6 * 48000;

    /// <summary>The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive: 0.004 rms of the sim's FM-shaped noise is 60.36 dB (the calib part checks it).</summary>
    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    /// <summary>How a transmit-side high-pass is applied: as a real filter, or to each symbol's tones (nothing rings into the next symbol) with or without its phase.</summary>
    private enum TxMode
    {
        Real,
        Circular,
        MagnitudeOnly,
    }

    private sealed record Case(string Name, double? TxHighPass = null, double? RxHighPass = null, double? RxLowPass = 8000, TxMode Mode = TxMode.Real);

    private static readonly Case[] Cases =
    [
        new("flat-lp8"),
        new("flat-wide", RxLowPass: null),
        new("txhp300-lp8", TxHighPass: 300),
        new("rxhp300-lp8", RxHighPass: 300),
        new("txhp400-lp8", TxHighPass: 400),
        new("rxhp400-lp8", RxHighPass: 400),

        // The same magnitude response with no ringing, and with no phase either: which part of a low cut costs the detector.
        new("txhp300circ-lp8", TxHighPass: 300, Mode: TxMode.Circular),
        new("txhp300mag-lp8", TxHighPass: 300, Mode: TxMode.MagnitudeOnly),
        new("txhp400circ-lp8", TxHighPass: 400, Mode: TxMode.Circular),
        new("txhp400mag-lp8", TxHighPass: 400, Mode: TxMode.MagnitudeOnly),
        new("txhp300-wide", TxHighPass: 300, RxLowPass: null),
    ];

    private sealed record Variant(string Name, ReachExperiment? Experiment);

    private static readonly Variant[] Variants =
    [
        new("current", null),

        // Q2: the same detector with the energy taken in the opening's band; the floor moved to where the 7 x median rule puts the threshold, so the first five seconds are not a storm.
        new("band", new ReachExperiment(BandLimitEnergy: true, Floor: 0.18)),

        new("bandboth", new ReachExperiment(BandLimitEnergy: true, Floor: 0.18, MaskCorrelation: true)),

        // Q2: the same detector with only the floor moved: the 7 x median rule alone sets the threshold once it is warm.
        new("nofloor", new ReachExperiment(BandLimitEnergy: false, Floor: 0.01)),

        // What a floor of 0.1 does once the energy is in band (the start-up storm).
        new("band-floor0.1", new ReachExperiment(BandLimitEnergy: true, Floor: 0.1)),
    ];

    private static readonly object ExperimentGate = new();

    private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    private static double[] Levels(string fallback)
    {
        string[] p = Env("SM_REACH_LEVELS", fallback).Split(':');
        double from = double.Parse(p[0], CultureInfo.InvariantCulture);
        double to = double.Parse(p[1], CultureInfo.InvariantCulture);
        double step = p.Length > 2 ? double.Parse(p[2], CultureInfo.InvariantCulture) : 1;
        var list = new List<double>();
        for (double v = from; v <= to + 1e-9; v += step)
        {
            list.Add(v);
        }

        return [.. list];
    }

    private static bool Wanted(string env, string name)
    {
        string[] only = Env(env, "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        return only.Length == 0 || only.Contains(name);
    }

    private static int Threads => int.TryParse(Environment.GetEnvironmentVariable("SM_REACH_THREADS"), out int t) ? t : 20;

    private static int BurstsPerSeed => int.TryParse(Environment.GetEnvironmentVariable("SM_REACH_BURSTS"), out int b) ? b : 25;

    private static string F(double v, string format = "F1") => double.IsNaN(v) ? "-" : v.ToString(format, CultureInfo.InvariantCulture);

    // ---- building a stream ----

    private sealed class Laid
    {
        public float[] Audio = [];
        public List<(int Start, TestBurst Burst)> Bursts = [];
    }

    private static Complex[] Response(double hz, bool magnitudeOnly)
    {
        var h = new float[16384];
        h[0] = 1;
        new HighPass(hz).Process(h);
        var r = new Complex[Fft];
        for (int k = 0; k <= Fft / 2; k++)
        {
            Complex sum = Complex.Zero;
            for (int n = 0; n < h.Length; n++)
            {
                sum += h[n] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * n / Fft);
            }

            if (magnitudeOnly)
            {
                sum = sum.Magnitude;
            }

            r[k] = sum;
            if (k > 0 && k < Fft / 2)
            {
                r[Fft - k] = Complex.Conjugate(sum);
            }
        }

        return r;
    }

    private static readonly ConcurrentDictionary<(double, bool), Complex[]> Responses = new();

    private static void Circular(float[] s, int start, int symbols, Complex[] response)
    {
        var re = new double[Fft];
        var im = new double[Fft];
        for (int k = 0; k < symbols; k++)
        {
            int at = start + (k * Sym) + Cp;
            for (int i = 0; i < Fft; i++)
            {
                re[i] = s[at + i];
                im[i] = 0;
            }

            RealFft.Forward(re, im);
            for (int i = 0; i < Fft; i++)
            {
                Complex v = new Complex(re[i], im[i]) * response[i];
                re[i] = v.Real;
                im[i] = v.Imaginary;
            }

            RealFft.Inverse(re, im);
            for (int i = 0; i < Fft; i++)
            {
                s[at + i] = (float)re[i];
            }

            for (int i = 0; i < Cp; i++)
            {
                s[at - Cp + i] = s[at + Fft - Cp + i];
            }
        }
    }

    /// <summary>A first-contact data burst as a station sends one: a 20-byte datagram (or <c>SM_REACH_BYTES</c>) to one station, the fewest symbols that carry it.</summary>
    private static TestBurst FirstContactBurst(int seed)
    {
        var datagram = new byte[DatagramBytes];
        new Random(seed).NextBytes(datagram);
        return TestBurst.Data(2, 1, Format, [datagram]);
    }

    /// <summary>The burst as the transmitter radiates it: through the case's transmit filter, with room after it for the filter to ring.</summary>
    private static float[] Radiated(Case c, TestBurst burst)
    {
        var tx = new float[burst.Audio.Length + 2400];
        burst.Audio.CopyTo(tx, 0);
        if (c.TxHighPass is { } hp)
        {
            if (c.Mode == TxMode.Real)
            {
                new HighPass(hp).Process(tx);
            }
            else
            {
                Complex[] r = Responses.GetOrAdd((hp, c.Mode == TxMode.MagnitudeOnly), k => Response(k.Item1, k.Item2));
                Circular(tx, burst.Lead, burst.Length / Sym, r);
            }
        }

        return Ppm == 0 ? tx : SimChannel.Resample(tx, Ppm, 1.0);
    }

    private static readonly double Ppm = double.Parse(Env("SM_REACH_PPM", "0"), CultureInfo.InvariantCulture);

    /// <summary>
    /// Six seconds of noise (so the running threshold is warm, as on a station that has been listening), then <paramref name="bursts"/> first-contact bursts two seconds or more apart (so the noise, not the bursts, sets the running median) at starts that fall anywhere
    /// in the detector's frame, in noise at <paramref name="levelDb"/>, through the receiver's high-pass and low-pass as the sim applies them. <paramref name="signal"/> and <paramref name="noise"/> switch each off (for the calibration).
    /// </summary>
    private static Laid Build(Case c, double levelDb, int seed, int bursts, bool signal = true, bool noise = true, int tailSamples = 48000)
    {
        var rng = new Random((seed * 7919) + 13);
        var made = new List<(int At, TestBurst Burst, float[] Tx)>();
        int at = WarmSamples;
        for (int b = 0; b < bursts; b++)
        {
            TestBurst burst = FirstContactBurst((seed * 1000) + b);
            at += rng.Next(0, 4096);
            made.Add((at, burst, Radiated(c, burst)));
            at += burst.Audio.Length + 96000;
        }

        var s = new float[at + tailSamples];
        var stream = new Laid { Audio = s };
        foreach ((int start, TestBurst burst, float[] tx) in made)
        {
            if (signal)
            {
                for (int i = 0; i < tx.Length && start + i < s.Length; i++)
                {
                    s[start + i] += tx[i];
                }
            }

            stream.Bursts.Add((start + burst.Lead, burst));
        }

        if (noise)
        {
            AddNoise(s, (seed * 104729) + 7, NoiseFor(levelDb));
        }

        if (c.RxHighPass is { } rxHp)
        {
            new HighPass(rxHp).Process(s);
        }

        if (c.RxLowPass is { } rxLp)
        {
            new Filter(rxLp).Process(s);
        }

        return stream;
    }

    private static List<DetectedBurst> Detect(float[] audio, out double threshold)
    {
        var detector = new StreamingBurstDetector();
        var found = new List<DetectedBurst>();
        for (int at = 0; at < audio.Length; at += 4800)
        {
            detector.Push(audio.AsSpan(at, Math.Min(4800, audio.Length - at)));
            while (detector.TryTake(out DetectedBurst d))
            {
                found.Add(d);
            }
        }

        threshold = detector.ThresholdOf(Opening);
        detector.Finish();
        while (detector.TryTake(out DetectedBurst d))
        {
            found.Add(d);
        }

        return found;
    }

    /// <summary>The largest normalised correlation (whole-band energy, as the standing detector computes it) within 32 samples of <paramref name="start"/>, and where it is.</summary>
    private static (double Rho, int Offset) RhoNear(float[] audio, int start, double[] reference)
    {
        int from = start - 64;
        int length = reference.Length + 128;
        var x = new double[length];
        for (int i = 0; i < length; i++)
        {
            x[i] = audio[from + i];
        }

        double[] corr = BurstFinder.Correlate(x, reference);
        double[] energy = BurstFinder.Energy(x, reference.Length, corr.Length);
        double refEnergy = 0;
        foreach (double v in reference)
        {
            refEnergy += v * v;
        }

        double best = 0;
        int where = 0;
        for (int j = 32; j <= 96; j++)
        {
            double rho = Math.Abs(corr[j]) / Math.Sqrt(Math.Max(energy[j], 1e-12) * refEnergy);
            if (rho > best)
            {
                best = rho;
                where = j - 64;
            }
        }

        return (best, where);
    }

    private static void WithExperiment(Variant v, Action run)
    {
        lock (ExperimentGate)
        {
            ReachExperiment.Current = v.Experiment;
            try
            {
                run();
            }
            finally
            {
                ReachExperiment.Current = null;
            }
        }
    }

    // ---- the parts ----

    [Fact]
    public void Bench()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_REACH_BENCH") != "1", "set SM_REACH_BENCH=1");
        string[] parts = Env("SM_REACH_PARTS", "calib,stages,false,offset,subband").Split(',');
        if (parts.Contains("calib"))
        {
            Calibrate();
        }

        if (parts.Contains("stages"))
        {
            Stages();
        }

        if (parts.Contains("false"))
        {
            FalseCandidates();
        }

        if (parts.Contains("offset"))
        {
            Offsets();
        }

        if (parts.Contains("station"))
        {
            Stations();
        }

        if (parts.Contains("subband"))
        {
            SubBands();
        }
    }

    /// <summary>Tone powers of the symbols starting at <paramref name="start"/> (each symbol's transform window, past its prefix), averaged over the symbols.</summary>
    private static double[] TonePowers(float[] audio, int start, int symbols, int tones)
    {
        var re = new double[Fft];
        var im = new double[Fft];
        var p = new double[tones];
        for (int s = 0; s < symbols; s++)
        {
            int at = start + (s * Sym) + Cp;
            for (int i = 0; i < Fft; i++)
            {
                re[i] = audio[at + i];
                im[i] = 0;
            }

            RealFft.Forward(re, im);
            for (int c = 0; c < tones; c++)
            {
                int k = BurstRenderer.FirstBin + c;
                p[c] += ((re[k] * re[k]) + (im[k] * im[k])) / symbols;
            }
        }

        return p;
    }

    /// <summary>
    /// The level's definition checked, then for each case at level 0: the signal to noise ratio on each of the first-contact opening's 56 tones (signal and noise measured apart through the same filters),
    /// and what the case's filters do to the noise-free correlation peak (its height against the flat path's, and where it lands).
    /// </summary>
    private void Calibrate()
    {
        // A full-band burst at full drive (format 31: 8 kHz, drive 0) against the sim's default noise.
        {
            byte[] d = new byte[200];
            TestBurst full = TestBurst.Data(2, 1, 31, [d]);
            double[] sig = TonePowers(full.Audio, full.Lead + (2 * Sym), full.Header.PayloadSymbols, 333);
            var n = new float[48000 * 20];
            new FmNoise(99, 0.004).AddTo(n);
            double[] noise = TonePowers(n, 0, (n.Length / Sym) - 1, 333);
            int tone = (int)Math.Round(1000.0 * Fft / 48000) - BurstRenderer.FirstBin;
            double snr = 10 * Math.Log10((sig[tone - 1] + sig[tone] + sig[tone + 1]) / (noise[tone - 1] + noise[tone] + noise[tone + 1]));
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"CALIB level: full-band burst at full drive against FM noise of 0.004 rms reads {snr:F2} dB at 1 kHz (the level's definition says 60.36)"));
        }

        double[] reference = BurstFinder.Reference(Opening);
        double flatPeak = 0;
        foreach (Case c in Cases)
        {
            if (!Wanted("SM_REACH_CASES", c.Name))
            {
                continue;
            }

            Laid sig = Build(c, 0, 1, 4, noise: false);
            Laid noise = Build(c, 0, 1, 12, signal: false);
            var s = new double[Tones];
            foreach ((int start, TestBurst _) in sig.Bursts)
            {
                double[] p = TonePowers(sig.Audio, start, OpeningSymbols, Tones);
                for (int i = 0; i < Tones; i++)
                {
                    s[i] += p[i] / sig.Bursts.Count;
                }
            }

            double[] nz = TonePowers(noise.Audio, 48000, (noise.Audio.Length / Sym) - 30, Tones);
            var snr = new double[Tones];
            double mean = 0;
            for (int i = 0; i < Tones; i++)
            {
                snr[i] = 10 * Math.Log10(s[i] / nz[i]);
                mean += s[i] / nz[i] / Tones;
            }

            // The noise-free peak: the raw correlation at its best lag near the start, against the flat path's.
            double peak = 0;
            int where = 0;
            {
                (int start, TestBurst _) = sig.Bursts[0];
                int from = start - 64;
                var x = new double[reference.Length + 128];
                for (int i = 0; i < x.Length; i++)
                {
                    x[i] = sig.Audio[from + i];
                }

                double[] corr = BurstFinder.Correlate(x, reference);
                for (int j = 0; j < corr.Length; j++)
                {
                    if (Math.Abs(corr[j]) > peak)
                    {
                        peak = Math.Abs(corr[j]);
                        where = j - 64;
                    }
                }
            }

            if (c.Name == "flat-lp8")
            {
                flatPeak = peak;
            }

            // The share of the noise the detector's energy sum sees that lies in the opening's band.
            double total = 0;
            for (int i = 48000; i < noise.Audio.Length; i++)
            {
                total += (double)noise.Audio[i] * noise.Audio[i];
            }

            total /= noise.Audio.Length - 48000;
            double inBand = 0;
            for (int i = 0; i < Tones; i++)
            {
                inBand += nz[i];
            }

            // TonePowers is |X_k|^2 with an unscaled forward transform: the sum over all 2048 bins is 2048 times the window's energy, so power in these tones (both signs) is 2 * sum / 2048^2.
            double inBandPower = 2 * inBand / ((double)Fft * Fft);
            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"CALIB {c.Name} | level 0 | tone snr dB: mean of ratios {10 * Math.Log10(mean):F2} | bottom {snr[0]:F1} {snr[1]:F1} {snr[2]:F1} {snr[3]:F1} {snr[4]:F1} {snr[5]:F1} {snr[6]:F1} {snr[7]:F1} | 500 Hz {snr[12]:F1} | 750 Hz {snr[23]:F1} | 1 kHz {snr[34]:F1} | 1.25 kHz {snr[44]:F1} | 1.5 kHz {snr[55]:F1} | top tone {snr[Tones - 1]:F1} | noise in the opening's band is {10 * Math.Log10(inBandPower / total):F1} dB of what the energy sum sees | noise-free peak {(flatPeak > 0 ? 20 * Math.Log10(peak / flatPeak) : 0):F2} dB against flat, at {where:+0;-0;0} samples"));
            Hostile.Say("CALIBTONES " + c.Name + " " + string.Join(",", snr.Select(v => v.ToString("F2", CultureInfo.InvariantCulture))));
        }
    }

    private sealed class Tally
    {
        public int Trials;
        public int Candidate;
        public int InTolerance;
        public int HeaderFromCandidate;
        public int HeaderAtTrue;
        public int PayloadAtTrue;
        public int WholeChain;
        public double RhoSum;
        public double ThresholdSum;
        public int Streams;
        public List<int> Errors = [];
        public int[] CandidateBySeed = new int[9];
        public int[] ChainBySeed = new int[9];

        public void Add(Tally o)
        {
            Trials += o.Trials;
            Candidate += o.Candidate;
            InTolerance += o.InTolerance;
            HeaderFromCandidate += o.HeaderFromCandidate;
            HeaderAtTrue += o.HeaderAtTrue;
            PayloadAtTrue += o.PayloadAtTrue;
            WholeChain += o.WholeChain;
            RhoSum += o.RhoSum;
            ThresholdSum += o.ThresholdSum;
            Streams += o.Streams;
            Errors.AddRange(o.Errors);
            for (int i = 0; i < 9; i++)
            {
                CandidateBySeed[i] += o.CandidateBySeed[i];
                ChainBySeed[i] += o.ChainBySeed[i];
            }
        }
    }

    /// <summary>The start is "in tolerance" from 24 samples early to 3 late: the range #152 found free on a flat path (the offset part measures what it costs the header outside it).</summary>
    private const int EarlyTolerance = 24;
    private const int LateTolerance = 3;

    private static Tally RunStages(Case c, double level, int seed, int bursts)
    {
        Laid stream = Build(c, level, seed, bursts);
        List<DetectedBurst> found = Detect(stream.Audio, out double threshold);
        var reader = new HeaderReader();
        var receiver = new TrackedReceiver();
        double[] reference = BurstFinder.Reference(Opening);
        var t = new Tally { Streams = 1, ThresholdSum = threshold };
        foreach ((int start, TestBurst burst) in stream.Bursts)
        {
            t.Trials++;
            t.RhoSum += RhoNear(stream.Audio, start, reference).Rho;

            // The station reads the header at each candidate of the opening; a burst is found if one of them is within a symbol of its start.
            DetectedBurst? best = null;
            bool headerFromCandidate = false;
            int goodIndex = 0;
            foreach (DetectedBurst d in found)
            {
                if (d.Opening != Opening || Math.Abs(d.Index - start) >= Sym)
                {
                    continue;
                }

                if (best is not { } b || Math.Abs(d.Index - start) < Math.Abs(b.Index - start))
                {
                    best = d;
                }

                if (!headerFromCandidate && reader.TryRead(stream.Audio, (int)d.Index, Opening, out BurstHeader h) && h == burst.Header)
                {
                    headerFromCandidate = true;
                    goodIndex = (int)d.Index;
                }
            }

            if (best is { } hit)
            {
                t.Candidate++;
                t.CandidateBySeed[seed]++;
                int error = (int)(hit.Index - start);
                t.Errors.Add(error);
                if (error >= -EarlyTolerance && error <= LateTolerance)
                {
                    t.InTolerance++;
                }
            }

            if (headerFromCandidate)
            {
                t.HeaderFromCandidate++;
                if (SuddenBench.Receive(receiver, burst, stream.Audio, goodIndex).Decoded)
                {
                    t.WholeChain++;
                    t.ChainBySeed[seed]++;
                }
            }

            if (reader.TryRead(stream.Audio, start, Opening, out BurstHeader atTrue) && atTrue == burst.Header)
            {
                t.HeaderAtTrue++;
            }

            if (SuddenBench.Receive(receiver, burst, stream.Audio, start).Decoded)
            {
                t.PayloadAtTrue++;
            }
        }

        return t;
    }

    /// <summary>The main table: each stage's share of the bursts, by case, detector variant and level.</summary>
    private void Stages()
    {
        double[] levels = Levels("-36:8:1");
        int bursts = BurstsPerSeed;
        Hostile.Say("STAGE case | variant | level | bursts | candidate | start in tolerance | header from the candidate | header at the true start | payload at the true start with the true header | whole chain | start error 5% median 95% | mean rho at the start | mean threshold | candidates by seed | whole chain by seed");
        foreach (Variant v in Variants)
        {
            if (!Wanted("SM_REACH_VARIANTS", v.Name) || (v.Name == "band-floor0.1" && !Env("SM_REACH_VARIANTS", "").Contains(v.Name)))
            {
                continue;
            }

            WithExperiment(v, () =>
            {
                var jobs = new List<(Case C, double Level, int Seed)>();
                foreach (Case c in Cases)
                {
                    if (!Wanted("SM_REACH_CASES", c.Name))
                    {
                        continue;
                    }

                    foreach (double level in levels)
                    {
                        for (int seed = 1; seed <= 8; seed++)
                        {
                            jobs.Add((c, level, seed));
                        }
                    }
                }

                var results = new ConcurrentDictionary<(string, double), Tally>();
                Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Threads }, job =>
                {
                    Tally t = RunStages(job.C, job.Level, job.Seed, bursts);
                    Tally sum = results.GetOrAdd((job.C.Name, job.Level), _ => new Tally());
                    lock (sum)
                    {
                        sum.Add(t);
                    }
                });

                foreach (Case c in Cases)
                {
                    foreach (double level in levels)
                    {
                        if (!results.TryGetValue((c.Name, level), out Tally? t))
                        {
                            continue;
                        }

                        t.Errors.Sort();
                        string err = t.Errors.Count == 0 ? "-" : $"{t.Errors[(int)(0.05 * (t.Errors.Count - 1))]} {t.Errors[t.Errors.Count / 2]} {t.Errors[(int)(0.95 * (t.Errors.Count - 1))]}";
                        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"STAGE {c.Name} | {v.Name} | {level} | {t.Trials} | {t.Candidate} | {t.InTolerance} | {t.HeaderFromCandidate} | {t.HeaderAtTrue} | {t.PayloadAtTrue} | {t.WholeChain} | {err} | {t.RhoSum / t.Trials:F4} | {t.ThresholdSum / t.Streams:F4} | {string.Join(",", t.CandidateBySeed.Skip(1))} | {string.Join(",", t.ChainBySeed.Skip(1))}"));
                    }
                }
            });
        }
    }

    private sealed record NoiseKind(string Name, Action<float[], int> Fill);

    private static void FmInto(float[] s, int seed, double? highPass, double? lowPass)
    {
        AddNoise(s, (seed * 104729) + 7, 1.0);
        if (highPass is { } hp)
        {
            new HighPass(hp).Process(s);
        }

        if (lowPass is { } lp)
        {
            new Filter(lp).Process(s);
        }
    }

    private static void WhiteInto(float[] s, int seed, double bandHz)
    {
        var noise = new OpenReceiverNoise(seed, bandHz, 4800);
        for (int at = 0; at < s.Length; at += 4800)
        {
            noise.AddTo(s.AsSpan(at, Math.Min(4800, s.Length - at)), 0.092);
        }
    }

    /// <summary>
    /// Candidates the detector raises on noise alone, per minute and per opening: in the first five seconds (only the floor applies) and after. Two minutes a seed, seeds 1 to 8.
    /// The noises: the sim's FM-shaped noise through an 8 kHz receiver, wide, with a 300 Hz cut, through a 3 kHz receiver; and an unsquelched receiver's hiss as <see cref="OpenReceiverModel"/> has it (white to 9 kHz).
    /// Every false candidate costs a header read; the last column is how many of them passed the header's own check.
    /// </summary>
    private void FalseCandidates()
    {
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("SM_REACH_FALSE_SECONDS"), out int sec) ? sec : 120;
        NoiseKind[] kinds =
        [
            new("fm-lp8", (s, seed) => FmInto(s, seed, null, 8000)),
            new("fm-wide", (s, seed) => FmInto(s, seed, null, null)),
            new("fm-rxhp300-lp8", (s, seed) => FmInto(s, seed, 300, 8000)),
            new("fm-lp3", (s, seed) => FmInto(s, seed, null, 3000)),
            new("hiss-white-9k", (s, seed) => WhiteInto(s, seed, 9000)),
            new("hiss-white-3k", (s, seed) => WhiteInto(s, seed, 3000)),
        ];
        Hostile.Say("FALSE noise | variant | minutes after warm-up | per minute after warm-up: full, 3 kHz, 1.5 kHz | in the first 5 s (count over 8 seeds): full, 3 kHz, 1.5 kHz | thresholds at the end: full, 3 kHz, 1.5 kHz | headers that passed their check");
        foreach (Variant v in Variants)
        {
            if (!Wanted("SM_REACH_VARIANTS", v.Name))
            {
                continue;
            }

            WithExperiment(v, () =>
            {
                foreach (NoiseKind kind in kinds)
                {
                    if (!Wanted("SM_REACH_CASES", kind.Name))
                    {
                        continue;
                    }

                    var after = new int[3];
                    var early = new int[3];
                    var thresholds = new double[3];
                    int passed = 0;
                    object gate = new();
                    Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                    {
                        var s = new float[seconds * 48000];
                        kind.Fill(s, seed);
                        var detector = new StreamingBurstDetector();
                        var reader = new HeaderReader();
                        var a = new int[3];
                        var e = new int[3];
                        int p = 0;
                        var held = new List<DetectedBurst>();
                        for (int at = 0; at < s.Length; at += 4800)
                        {
                            detector.Push(s.AsSpan(at, 4800));
                            while (detector.TryTake(out DetectedBurst d))
                            {
                                held.Add(d);
                            }
                        }

                        foreach (DetectedBurst d in held)
                        {
                            if (d.Index < 5 * 48000)
                            {
                                e[(int)d.Opening]++;
                            }
                            else
                            {
                                a[(int)d.Opening]++;
                            }

                            if (reader.TryRead(s, (int)d.Index, d.Opening, out _))
                            {
                                p++;
                            }
                        }

                        lock (gate)
                        {
                            for (int o = 0; o < 3; o++)
                            {
                                after[o] += a[o];
                                early[o] += e[o];
                                thresholds[o] += detector.ThresholdOf((FormatOpening)o) / 8;
                            }

                            passed += p;
                        }
                    });

                    double minutes = 8 * (seconds - 5) / 60.0;
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"FALSE {kind.Name} | {v.Name} | {minutes:F1} | {after[0] / minutes:F2}, {after[1] / minutes:F2}, {after[2] / minutes:F2} | {early[0]}, {early[1]}, {early[2]} | {thresholds[0]:F4}, {thresholds[1]:F4}, {thresholds[2]:F4} | {passed}"));
                }
            });
        }
    }

    /// <summary>What a misplaced start costs the header and the payload at the edge of reach: the true start moved by an offset, by case and level.</summary>
    private void Offsets()
    {
        int[] offsets = [-96, -64, -48, -32, -24, -16, -8, -4, 0, 2, 4, 8, 16, 24, 32, 48, 64];
        double[] levels = Env("SM_REACH_OFFSET_LEVELS", "-24,-22,-20,-18,-14").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        int bursts = BurstsPerSeed;
        Hostile.Say("OFFSET case | level | bursts | header read, by start offset " + string.Join(" ", offsets) + " | payload decoded, by the same offsets");
        foreach (Case c in Cases)
        {
            if (!Wanted("SM_REACH_CASES", c.Name) || c.Mode != TxMode.Real || c.RxLowPass is null)
            {
                continue;
            }

            foreach (double level in levels)
            {
                var header = new int[offsets.Length];
                var payload = new int[offsets.Length];
                int trials = 0;
                object gate = new();
                Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                {
                    Laid stream = Build(c, level, seed, bursts);
                    var reader = new HeaderReader();
                    var receiver = new TrackedReceiver();
                    var h = new int[offsets.Length];
                    var p = new int[offsets.Length];
                    foreach ((int start, TestBurst burst) in stream.Bursts)
                    {
                        for (int o = 0; o < offsets.Length; o++)
                        {
                            if (reader.TryRead(stream.Audio, start + offsets[o], Opening, out BurstHeader read) && read == burst.Header)
                            {
                                h[o]++;
                            }

                            if (SuddenBench.Receive(receiver, burst, stream.Audio, start + offsets[o]).Decoded)
                            {
                                p[o]++;
                            }
                        }
                    }

                    lock (gate)
                    {
                        trials += stream.Bursts.Count;
                        for (int o = 0; o < offsets.Length; o++)
                        {
                            header[o] += h[o];
                            payload[o] += p[o];
                        }
                    }
                });
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"OFFSET {c.Name} | {level} | {trials} | {string.Join(" ", header)} | {string.Join(" ", payload)}"));
            }
        }
    }

    /// <summary>
    /// The same streams through a whole listening <see cref="Station"/> (its detector, its candidate handling, its header reads from its ring, its receive jobs), to check that the stage figures are the station's:
    /// candidates it raised within a symbol of a burst, headers it read there, and bursts it decoded.
    /// </summary>
    private void Stations()
    {
        double[] levels = Levels("-36:8:2");
        int bursts = BurstsPerSeed;
        Hostile.Say("STATION case | variant | level | bursts | candidate raised | header read | burst decoded | candidates away from any burst");
        foreach (Variant v in Variants)
        {
            if (!Wanted("SM_REACH_VARIANTS", v.Name) || v.Name is "band-floor0.1" or "nofloor")
            {
                continue;
            }

            WithExperiment(v, () =>
            {
                var jobs = new List<(Case C, double Level, int Seed)>();
                foreach (Case c in Cases)
                {
                    if (!Wanted("SM_REACH_CASES", c.Name) || c.Mode != TxMode.Real)
                    {
                        continue;
                    }

                    foreach (double level in levels)
                    {
                        for (int seed = 1; seed <= 8; seed++)
                        {
                            jobs.Add((c, level, seed));
                        }
                    }
                }

                var results = new ConcurrentDictionary<(string, double), int[]>();
                Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Threads }, job =>
                {
                    Laid stream = Build(job.C, job.Level, job.Seed, bursts);
                    var station = new Station(new Random(job.Seed), runJobsInline: true);
                    var found = new List<long>();
                    var read = new List<long>();
                    int decoded = 0;
                    station.CandidateFound = (index, opening, _) =>
                    {
                        if (opening == Opening)
                        {
                            found.Add(index);
                        }
                    };
                    station.CandidateJudged = (index, opening, ok, _) =>
                    {
                        if (ok && opening == Opening)
                        {
                            read.Add(index);
                        }
                    };
                    station.AdaptationCalled = call =>
                    {
                        if (!call.IsReport && call.Sender == 2 && call.Decoded)
                        {
                            decoded++;
                        }
                    };
                    for (int at = 0; at < stream.Audio.Length; at += 4800)
                    {
                        station.Push(stream.Audio.AsSpan(at, Math.Min(4800, stream.Audio.Length - at)));
                    }

                    int raised = 0;
                    int headers = 0;
                    foreach ((int start, TestBurst _) in stream.Bursts)
                    {
                        raised += found.Any(i => Math.Abs(i - start) < Sym) ? 1 : 0;
                        headers += read.Any(i => Math.Abs(i - start) < Sym) ? 1 : 0;
                    }

                    int away = found.Count(i => !stream.Bursts.Any(b => i > b.Start - Sym && i < b.Start + b.Burst.Length));
                    int[] sum = results.GetOrAdd((job.C.Name, job.Level), _ => new int[5]);
                    lock (sum)
                    {
                        sum[0] += stream.Bursts.Count;
                        sum[1] += raised;
                        sum[2] += headers;
                        sum[3] += decoded;
                        sum[4] += away;
                    }
                });

                foreach (Case c in Cases)
                {
                    foreach (double level in levels)
                    {
                        if (results.TryGetValue((c.Name, level), out int[]? r))
                        {
                            Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"STATION {c.Name} | {v.Name} | {level} | {r[0]} | {r[1]} | {r[2]} | {r[3]} | {r[4]}"));
                        }
                    }
                }
            });
        }
    }

    // ---- a detector that does not need the tones to line up in phase: bench only, to size a proposal ----

    /// <summary>
    /// A sketch of a detector that sums the correlation of <paramref name="bands"/> slices of the opening's band by magnitude, so a path that turns the phase differently across the band (a high-pass, a
    /// real radio's audio response) does not make the slices cancel. The energy under the window is taken in the opening's band. Offline, on a short stretch of audio, with a fixed threshold; it is here to
    /// size a proposal, not to be the implementation.
    /// </summary>
    private sealed class SubBandDetector
    {
        private readonly double[][] _slices;
        private readonly double[] _sliceEnergy;
        private readonly double[] _bandpass;
        private readonly int _length;

        public SubBandDetector(int bands)
        {
            int training = HeaderReader.TrainingSymbolCount(Opening);
            int tones = HeaderReader.OpeningCarriers(Opening);
            _length = training * Sym;
            _slices = new double[bands][];
            _sliceEnergy = new double[bands];
            var re = new double[Fft];
            var im = new double[Fft];
            var rowRe = new double[TrainingSymbols.Carriers];
            var rowIm = new double[TrainingSymbols.Carriers];
            for (int b = 0; b < bands; b++)
            {
                int from = b * tones / bands;
                int to = (b + 1) * tones / bands;
                var wave = new double[_length];
                for (int s = 0; s < training; s++)
                {
                    Array.Clear(re);
                    Array.Clear(im);
                    TrainingSymbols.Points(s, rowRe, rowIm);
                    for (int c = from; c < to; c++)
                    {
                        int k = BurstRenderer.FirstBin + c;
                        re[k] = rowRe[c];
                        im[k] = rowIm[c];
                        re[Fft - k] = rowRe[c];
                        im[Fft - k] = -rowIm[c];
                    }

                    RealFft.Inverse(re, im);
                    re.AsSpan(Fft - Cp, Cp).CopyTo(wave.AsSpan(s * Sym, Cp));
                    re.CopyTo(wave.AsSpan((s * Sym) + Cp, Fft));
                }

                _slices[b] = wave;
                foreach (double x in wave)
                {
                    _sliceEnergy[b] += x * x;
                }
            }

            // A windowed-sinc band-pass over the opening's band for the energy sum.
            const int taps = 4097;
            _bandpass = new double[taps];
            double lo = (BurstRenderer.FirstBin - 2.2) / Fft;
            double hi = (BurstRenderer.FirstBin + tones + 1.2) / Fft;
            for (int i = 0; i < taps; i++)
            {
                int n = i - (taps / 2);
                double ideal = n == 0 ? 2 * (hi - lo) : (Math.Sin(2 * Math.PI * hi * n) - Math.Sin(2 * Math.PI * lo * n)) / (Math.PI * n);
                double w = 0.42 - (0.5 * Math.Cos(2 * Math.PI * i / (taps - 1))) + (0.08 * Math.Cos(4 * Math.PI * i / (taps - 1)));
                _bandpass[i] = ideal * w;
            }
        }

        /// <summary>The statistic at every start in <paramref name="x"/> where the reference fits: the root of the summed squared slice correlations over the in-band energy times the reference's.</summary>
        public double[] Statistic(double[] x)
        {
            int n = x.Length - _length + 1;
            var sum = new double[n];
            double refEnergy = 0;
            for (int b = 0; b < _slices.Length; b++)
            {
                double[] corr = BurstFinder.Correlate(x, _slices[b]);
                for (int j = 0; j < n; j++)
                {
                    sum[j] += corr[j] * corr[j];
                }

                refEnergy += _sliceEnergy[b];
            }

            // In-band energy: x through the band-pass (by transform), then the running sum.
            double[] filtered = BurstFinder.Correlate(Pad(x, _bandpass.Length / 2), _bandpass);
            double[] energy = BurstFinder.Energy(filtered, _length, n);
            for (int j = 0; j < n; j++)
            {
                sum[j] = Math.Sqrt(sum[j] / (Math.Max(energy[j], 1e-12) * refEnergy / _slices.Length));
            }

            return sum;
        }

        private static double[] Pad(double[] x, int each)
        {
            var p = new double[x.Length + (2 * each)];
            x.CopyTo(p, each);
            return p;
        }
    }

    /// <summary>
    /// Sizes the proposal: for 1 (the present coherent correlation, in-band energy), 2, 4 and 8 slices, the threshold that gives the same false-candidate rate on noise (taken from noise-only audio: the
    /// largest value in each of many symbol-long stretches, the level exceeded once in about 200 s), then the share of bursts whose statistic near the true start clears it, by case and level.
    /// </summary>
    private void SubBands()
    {
        int[] bandCounts = [1, 2, 4, 8];
        double[] levels = Levels("-36:-16:1");
        int bursts = BurstsPerSeed;
        Hostile.Say("SUBBAND case | slices | threshold | false per minute at it (noise only) | level | bursts | found | start error 5% median 95%");
        foreach (Case c in Cases)
        {
            if (!Wanted("SM_REACH_CASES", c.Name) || c.Mode != TxMode.Real || c.RxLowPass is null)
            {
                continue;
            }

            foreach (int bands in bandCounts)
            {
                var detector = new SubBandDetector(bands);

                // Noise only: 8 seeds of 100 s. The threshold is the value the peaks (largest in each symbol-long stretch) exceed 8 times in all, so about 0.6 a minute.
                var maxima = new ConcurrentBag<double>();
                Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                {
                    var s = new float[100 * 48000];
                    FmInto(s, seed + 50, c.RxHighPass, c.RxLowPass);
                    const int chunk = 48000 * 5;
                    for (int at = 0; at + chunk + (6 * Sym) <= s.Length; at += chunk)
                    {
                        var x = new double[chunk + (6 * Sym)];
                        for (int i = 0; i < x.Length; i++)
                        {
                            x[i] = s[at + i];
                        }

                        double[] stat = detector.Statistic(x);
                        for (int j = 0; j + Sym <= chunk; j += Sym)
                        {
                            double m = 0;
                            for (int i = 0; i < Sym; i++)
                            {
                                m = Math.Max(m, stat[j + i]);
                            }

                            maxima.Add(m);
                        }
                    }
                });
                double[] sorted = [.. maxima.OrderByDescending(v => v)];
                double threshold = sorted[8];
                double perMinute = 8 / (8 * 100 / 60.0);

                foreach (double level in levels)
                {
                    int found = 0;
                    int trials = 0;
                    var errors = new List<int>();
                    object gate = new();
                    Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                    {
                        Laid stream = Build(c, level, seed, bursts);
                        int f = 0;
                        var e = new List<int>();
                        foreach ((int start, TestBurst _) in stream.Bursts)
                        {
                            int from = start - Sym;
                            var x = new double[(6 * Sym) + (2 * Sym)];
                            for (int i = 0; i < x.Length; i++)
                            {
                                x[i] = stream.Audio[from + i];
                            }

                            double[] stat = detector.Statistic(x);
                            double best = 0;
                            int where = 0;
                            for (int j = 0; j < stat.Length; j++)
                            {
                                if (stat[j] > best)
                                {
                                    best = stat[j];
                                    where = j - Sym;
                                }
                            }

                            if (best >= threshold && Math.Abs(where) <= 128)
                            {
                                f++;
                                e.Add(where);
                            }
                        }

                        lock (gate)
                        {
                            found += f;
                            trials += stream.Bursts.Count;
                            errors.AddRange(e);
                        }
                    });
                    errors.Sort();
                    string err = errors.Count == 0 ? "-" : $"{errors[(int)(0.05 * (errors.Count - 1))]} {errors[errors.Count / 2]} {errors[(int)(0.95 * (errors.Count - 1))]}";
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"SUBBAND {c.Name} | {bands} | {threshold:F4} | {perMinute:F1} | {level} | {trials} | {found} | {err}"));
                }
            }
        }
    }
}
