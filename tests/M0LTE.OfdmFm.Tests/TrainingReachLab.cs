using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// What the training symbols carry of the modem's reach (#165): whether a burst is found, its header read and its payload decoded, over
/// paths and levels, with the same bursts and the same noise whatever the training table, so that two builds compare burst for burst.
/// The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive; the receiver's audio stops at 8 kHz.
/// </summary>
public class TrainingReachLab
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Lead = BurstRenderer.DefaultLeadSamples;
    private static readonly string[] Paths = ["flat", "hp300", "hp400", "wall"];
    private static readonly int[] Formats = [FirstList.Old(0), FirstList.Old(128), FirstList.Old(192)];

    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static bool Off => Environment.GetEnvironmentVariable("SM_TRAINING_REACH") != "1";

    private static string OutDir => Environment.GetEnvironmentVariable("OUT") ?? ".";

    private static (float[] Clean, int Start) Clean(int format, string path, int symbols)
    {
        var renderer = new BurstRenderer();
        var packed = new byte[4096];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(TestBurst.Datagram(1, 8))], packed);
        length = Math.Min(length, PayloadCodec.Capacity(format, symbols));
        var burst = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(BurstHeader.Data(1, 2, format, symbols, 0), packed.AsSpan(0, length), burst);
        var clean = new float[burst.Length + (4 * Sym)];
        burst.CopyTo(clean, 0);
        int delay = 0;
        if (path is "hp300" or "hp400")
        {
            new HighPass(path == "hp300" ? 300 : 400).Process(clean);
        }
        else if (path == "wall")
        {
            UnlikeRadioCase.ReadingCurve.Build().Process(clean);
            delay = 64;
        }

        return (clean, Lead + delay);
    }

    private static float[] Noisy(float[] clean, double level, int seed)
    {
        var audio = (float[])clean.Clone();
        new FmNoise(7000 + seed, NoiseFor(level)).AddTo(audio);
        new Filter(8000).Process(audio);
        return audio;
    }

    // The finder's correlation with the capture first cut to the opening's band, so that noise outside it does not count against the burst.
    private static double[] InBand(float[] audio, FormatOpening opening, double[] reference)
    {
        int n = 1;
        while (n < audio.Length + reference.Length)
        {
            n <<= 1;
        }

        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < audio.Length; i++)
        {
            re[i] = audio[i];
        }

        RealFft.Forward(re, im);
        int tones = HeaderReader.OpeningCarriers(opening);
        double low = (BurstRenderer.FirstBin - 0.5) / BurstRenderer.FftSize * n;
        double high = (BurstRenderer.FirstBin + tones - 0.5) / BurstRenderer.FftSize * n;
        for (int k = 0; k < n; k++)
        {
            int folded = Math.Min(k, n - k);
            if (folded < low || folded > high)
            {
                re[k] = 0;
                im[k] = 0;
            }
        }

        RealFft.Inverse(re, im);
        var x = re[..audio.Length];
        double[] correlation = BurstFinder.Correlate(x, reference);
        double[] energy = BurstFinder.Energy(x, reference.Length, correlation.Length);
        double referenceEnergy = 0;
        foreach (double v in reference)
        {
            referenceEnergy += v * v;
        }

        var rho = new double[correlation.Length];
        for (int j = 0; j < rho.Length; j++)
        {
            rho[j] = Math.Abs(correlation[j]) / Math.Sqrt(Math.Max(energy[j], 1e-12) * referenceEnergy);
        }

        return rho;
    }

    private const double InBandFloor = 0.18;

    [Fact]
    public void Reach()
    {
        Assert.SkipWhen(Off, "set SM_TRAINING_REACH=1 to measure reach");
        int trials = int.Parse(Environment.GetEnvironmentVariable("SM_TRIALS") ?? "400", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(OutDir);
        string file = Path.Combine(OutDir, "reach.csv");
        var done = File.Exists(file) ? File.ReadLines(file).Skip(1).Select(l => string.Join(",", l.Split(',')[..3])).ToHashSet() : [];
        if (done.Count == 0)
        {
            File.WriteAllText(file, "format,path,level,bursts,found,foundInBand,header,plain,tracked,findError,findErrorInBand\n");
        }

        const int Symbols = 16;
        foreach (int format in (Environment.GetEnvironmentVariable("SM_FORMATS") is { Length: > 0 } named ? named.Split(',').Select(int.Parse).ToArray() : Formats))
        {
            FormatOpening opening = StandardFormats.Describe(format).Opening;
            double[] reference = BurstFinder.Reference(opening, OpeningLayout.Current);
            foreach (string path in Environment.GetEnvironmentVariable("SM_PATHS") is { Length: > 0 } some ? some.Split(',') : Paths)
            {
                (float[] clean, int start) = Clean(format, path, Symbols);
                BurstHeader sent = BurstHeader.Data(1, 2, format, Symbols, 0);
                var bits = new byte[BurstHeaderCodec.HeaderBits];
                BurstHeaderCodec.Write(sent, bits);
                int first = int.Parse(Environment.GetEnvironmentVariable("SM_FIRST_LEVEL") ?? "-18", CultureInfo.InvariantCulture);
                int last = int.Parse(Environment.GetEnvironmentVariable("SM_LAST_LEVEL") ?? "6", CultureInfo.InvariantCulture);
                int early = int.Parse(Environment.GetEnvironmentVariable("SM_EARLY") ?? "0", CultureInfo.InvariantCulture);
                for (int level = first; level <= last; level++)
                {
                    if (done.Contains(string.Create(CultureInfo.InvariantCulture, $"{format},{path},{level}")))
                    {
                        continue;
                    }

                    int found = 0, foundInBand = 0, header = 0, plain = 0, tracked = 0;
                    long error = 0, errorInBand = 0;
                    var receivers = new ThreadLocal<(HeaderReader Reader, PayloadReceiver Plain, TrackedReceiver Tracked, byte[] Room)>(
                        () => (new HeaderReader(), new PayloadReceiver(), new TrackedReceiver(), new byte[100_000]));
                    Parallel.For(0, trials, new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
                    {
                        float[] audio = Noisy(clean, level, seed);
                        var detector = new StreamingBurstDetector();
                        detector.Push(audio);
                        detector.Push(new float[StreamingBurstDetector.TransformSize]);
                        while (detector.TryTake(out DetectedBurst d))
                        {
                            if (d.Opening == opening && Math.Abs(d.Index - start) <= 64)
                            {
                                Interlocked.Increment(ref found);
                                Interlocked.Add(ref error, Math.Abs(d.Index - start));
                                break;
                            }
                        }

                        double[] rho = InBand(audio, opening, reference);
                        int best = start - 32;
                        for (int j = start - 32; j <= start + 32; j++)
                        {
                            best = rho[j] > rho[best] ? j : best;
                        }

                        if (rho[best] >= InBandFloor)
                        {
                            Interlocked.Increment(ref foundInBand);
                            Interlocked.Add(ref errorInBand, Math.Abs(best - start));
                        }

                        var rx = receivers.Value;
                        if (rx.Reader.TryRead(audio, start - early, opening, out BurstHeader read) && read.Format == format && read.PayloadSymbols == Symbols)
                        {
                            Interlocked.Increment(ref header);
                        }

                        if (rx.Plain.Receive(audio, start - early, sent, bits, rx.Room).CheckPassed)
                        {
                            Interlocked.Increment(ref plain);
                        }

                        if (rx.Tracked.Receive(audio, start - early, sent, bits, rx.Room).CheckPassed)
                        {
                            Interlocked.Increment(ref tracked);
                        }
                    });
                    File.AppendAllText(file, string.Create(CultureInfo.InvariantCulture,
                        $"{format},{path},{level},{trials},{found},{foundInBand},{header},{plain},{tracked},{(found > 0 ? (double)error / found : 0):F2},{(foundInBand > 0 ? (double)errorInBand / foundInBand : 0):F2}\n"));
                }
            }
        }
    }

    // Candidates on noise alone, and how many of them pass the header's check.
    [Fact]
    public void False_detections()
    {
        Assert.SkipWhen(Off, "set SM_TRAINING_REACH=1 to measure reach");
        const int Pieces = 360;
        const int PieceSamples = 10 * 48000;
        Directory.CreateDirectory(OutDir);
        var found = new int[3];
        var foundInBand = new int[3];
        var passed = new int[3];
        double[][] references = [BurstFinder.Reference(FormatOpening.Full, OpeningLayout.Current), BurstFinder.Reference(FormatOpening.UpTo3000Hz, OpeningLayout.Current), BurstFinder.Reference(FormatOpening.UpTo1500Hz, OpeningLayout.Current)];
        Parallel.For(0, Pieces, new ParallelOptions { MaxDegreeOfParallelism = 6 }, piece =>
        {
            var audio = new float[PieceSamples];
            new FmNoise(90000 + piece, 0.1).AddTo(audio);
            new Filter(8000).Process(audio);
            var detector = new StreamingBurstDetector();
            var reader = new HeaderReader();
            detector.Push(audio);
            while (detector.TryTake(out DetectedBurst d))
            {
                Interlocked.Increment(ref found[(int)d.Opening]);
                if (reader.TryRead(audio, (int)d.Index, d.Opening, out _))
                {
                    Interlocked.Increment(ref passed[(int)d.Opening]);
                }
            }

            foreach (FormatOpening opening in new[] { FormatOpening.Full, FormatOpening.UpTo3000Hz, FormatOpening.UpTo1500Hz })
            {
                double[] rho = InBand(audio, opening, references[(int)opening]);
                for (int j = 1; j < rho.Length - 1; j++)
                {
                    if (rho[j] >= InBandFloor && rho[j] >= rho[j - 1] && rho[j] > rho[j + 1])
                    {
                        Interlocked.Increment(ref foundInBand[(int)opening]);
                        if (reader.TryRead(audio, j, opening, out _))
                        {
                            Interlocked.Increment(ref passed[(int)opening]);
                        }

                        j += Sym;
                    }
                }
            }
        });
        File.WriteAllLines(Path.Combine(OutDir, "false.csv"), Enumerable.Range(0, 3)
            .Select(o => $"{(FormatOpening)o},{Pieces * 10 / 60},{found[o]},{foundInBand[o]},{passed[o]}")
            .Prepend("opening,minutes,found,foundInBand,headerPassed"));
    }
}
