using System.Globalization;
using M0LTE.Fm;
using M0LTE.OfdmFm;

internal static class Review
{
    // review FORMAT BYTES LINK from:to:step threads
    public static void Run(string[] a)
    {
        int format = int.Parse(a[0]), bytes = int.Parse(a[1]), threads = int.Parse(a[4]);
        FmLinkProfile basic = FmLinkProfile.DataPort(5000, ifBandwidthHz: 16000) with { LimitAtDeviationHz = 5000 };
        FmLinkProfile link = a[2] switch
        {
            "lp8" => basic,
            "wide" => basic with { RxAudioHighHz = 23000 },
            "wide-if12" => basic with { RxAudioHighHz = 23000, IfBandwidthHz = 14000 },
            "low14" => basic with { DeviationErrorDb = -14 },
            "low14-wide" => basic with { DeviationErrorDb = -14, RxAudioHighHz = 23000 },
            "low26" => basic with { DeviationErrorDb = -26 },
            "low26-wide" => basic with { DeviationErrorDb = -26, RxAudioHighHz = 23000 },
            "cut300" => basic with { TxAudioLowHz = 300 },
            "cut300-both" => basic with { TxAudioLowHz = 300, RxAudioLowHz = 300 },
            "cut400" => basic with { TxAudioLowHz = 400 },
            "low14-cut300" => basic with { DeviationErrorDb = -14, TxAudioLowHz = 300 },
            _ => throw new ArgumentException(a[2]),
        };
        double[] lv = [.. a[3].Split(':').Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        FormatOpening opening = StandardFormats.Describe(format).Opening;
        double fixedNow = opening == FormatOpening.Full ? 0.165 : 0.1;

        (float[] Audio, BurstHeader H, byte[] P, int L) Burst(int seed, int frame)
        {
            var d = new byte[bytes]; new Random((seed * 100003) + frame).NextBytes(d);
            var p = new byte[bytes + 64]; int l = PayloadCodec.Pack(null, new[] { new ReadOnlyMemory<byte>(d) }, p);
            int sy = PayloadCodec.SymbolsFor(format, l)!.Value; var h = BurstHeader.Data(1, 2, format, sy, 0);
            var r = new BurstRenderer(); var au = new float[r.SamplesFor(format, sy)]; r.RenderData(h, p.AsSpan(0, l), au); return (au, h, p, l);
        }

        List<DetectedBurst> Find(float[] x, bool band)
        {
            StreamingBurstDetector det;
            lock (typeof(Review)) { ReachExperiment.Current = band ? new ReachExperiment(true, 0.18) : null; det = new StreamingBurstDetector(band ? 0.18 : fixedNow); ReachExperiment.Current = null; }
            det.Push(x); det.Finish(); var l = new List<DetectedBurst>();
            while (det.TryTake(out DetectedBurst d)) if (d.Opening == opening) l.Add(d);
            return l;
        }

        var (ca, ch, _, _) = Burst(1, 0);
        float[] cleanHeard = new FmChannel(link with { DeviationErrorDb = 0 }, 48000, 1).Apply(ca, 60, 0.5, 0.5);
        int start = (int)Find(cleanHeard, true).OrderByDescending(d => d.Peak).First().Index;
        Console.WriteLine($"REVIEW format {format} bytes {bytes} link {a[2]} start {start} | cnr | bursts | found now | found band | header at the start | payload at the start: as is, no following, smoothed loop | whole chain: now, band, band+loop | noise in opening / whole dB, rho now median");
        for (double cnr = lv[0]; cnr <= lv[1] + 1e-9; cnr += lv[2])
        {
            var t = new int[9]; double nr = 0; object gate = new(); var rhos = new List<double>();
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = threads }, k =>
            {
                int seed = 1 + (k % 8), frame = k / 8; var (au, h, p, l) = Burst(seed, frame);
                float[] x = new FmChannel(link, 48000, (seed * 1000003) + frame).Apply(au, cnr, 0.5, 0.5);
                var hr = new HeaderReader(); var rx = new TrackedReceiver(); var r = new bool[9];
                var now = Find(x, false).Where(d => Math.Abs(d.Index - start) < 2112).ToArray(); var bd = Find(x, true).Where(d => Math.Abs(d.Index - start) < 2112).ToArray();
                r[0] = now.Length > 0; r[1] = bd.Length > 0;
                bool Head(int at) => hr.TryRead(x, at, opening, out BurstHeader g) && g == h;
                bool Pay(int at, ReviewGenie? g)
                {
                    ReviewGenie.Current = g; var bits = new byte[BurstHeaderCodec.HeaderBits]; BurstHeaderCodec.Write(h, bits); var o = new byte[PayloadReceiver.PayloadRoom(h)];
                    PayloadReceiveResult res = rx.Receive(x, at, h, bits, o); ReviewGenie.Current = null; return res.CheckPassed && o.AsSpan(0, l).SequenceEqual(p.AsSpan(0, l));
                }

                var loop = new ReviewGenie { Gain = 0.15, GainDrift = 0.01 };
                r[2] = Head(start); r[3] = Pay(start, null); r[4] = Pay(start, new ReviewGenie { NoTrack = true }); r[5] = Pay(start, loop);
                r[6] = now.Any(d => Head((int)d.Index) && Pay((int)d.Index, null)); r[7] = bd.Any(d => Head((int)d.Index) && Pay((int)d.Index, null)); r[8] = bd.Any(d => Head((int)d.Index) && Pay((int)d.Index, loop));
                // the noise beside the burst (the unmodulated carrier before it), its share in the opening's band
                double tot = 0, inb = 0; int n = 16384; var re = new double[n]; for (int i = 0; i < n; i++) { re[i] = x[4000 + i]; tot += re[i] * re[i]; }
                int hi = 9 + HeaderReader.OpeningCarriers(opening);
                var im = new double[n]; new ComplexFft(n).Forward(re, im); for (int b = 9 * 8; b < hi * 8; b++) inb += 2 * ((re[b] * re[b]) + (im[b] * im[b])) / n;
                lock (gate) { for (int i = 0; i < 9; i++) t[i] += r[i] ? 1 : 0; nr += inb / tot / 200; if (r[0]) rhos.Add(now.Max(d => d.Peak)); }
            });
            rhos.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"R {format}/{bytes}/{a[2]} | {cnr:F1} | 200 | {t[0]} | {t[1]} | {t[2]} | {t[3]}, {t[4]}, {t[5]} | {t[6]}, {t[7]}, {t[8]} | {10 * Math.Log10(nr):F1}, {(rhos.Count > 0 ? rhos[rhos.Count / 2] : 0):F2}"));
        }
    }
}
