using System.Collections.Concurrent;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

public partial class ReachBench
{
    private static Case CaseNamed(string n) => Cases.Single(c => c.Name == n);

    [Fact]
    public void Review()
    {
        string part = Env("REVIEW_PART", "");
        Assert.SkipWhen(part.Length == 0, "set REVIEW_PART");
        if (part == "payload") Payloads();
        if (part == "shape") Shapes();
        if (part == "miss") Misses();
        if (part == "strong") Strongs();
    }

    // Why the payload curve is shallow: the same bursts through the receiver as it is, with the timing following off, with a known channel and noise, and both.
    private void Payloads()
    {
        double[] levels = Levels("-22:-10:1");
        string[] cases = Env("SM_REACH_CASES", "flat-lp8").Split(',');
        string[] modes = ["asis", "notrack", "genieHV+notrack", "loop"];
        Hostile.Say("PAYLOAD case | level | bursts | " + string.Join(" | ", modes) + " | asis: rms spread of the delay followed (us) in decoded, failed bursts | failed asis but decoded notrack, the reverse | asis outcomes");
        foreach (string cn in cases)
        {
            Case c = CaseNamed(cn);
            foreach (double level in levels)
            {
                var ok = new int[modes.Length];
                double sdOk = 0, sdBad = 0;
                int nOk = 0, nBad = 0, rescued = 0, lost = 0, n = 0;
                var marks = new char[9 * BurstsPerSeed];
                object gate = new();
                Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                {
                    Laid full = Build(c, level, seed, BurstsPerSeed);
                    Laid clean = Build(c, level, seed, BurstsPerSeed, noise: false);
                    Laid noise = Build(c, level, seed, BurstsPerSeed, signal: false);
                    var receiver = new TrackedReceiver();
                    var recN = new ReviewGenie { RecordN = true, NoTrack = true };
                    ReviewGenie.Current = recN;
                    foreach ((int start, TestBurst b) in noise.Bursts) SuddenBench.Receive(receiver, b, noise.Audio, start);
                    double[] v = recN.RecN.Select(x => x / Math.Max(1, recN.RecRows)).ToArray();
                    int i = 0;
                    foreach ((int start, TestBurst b) in full.Bursts)
                    {
                        var recH = new ReviewGenie { RecordH = true, NoTrack = true };
                        ReviewGenie.Current = recH;
                        SuddenBench.Receive(receiver, b, clean.Audio, start);
                        double[] hr = recH.RecHRe, hi = recH.RecHIm;
                        var r = new bool[modes.Length];
                        double sd = 0;
                        for (int m = 0; m < modes.Length; m++)
                        {
                            var g = new ReviewGenie { NoTrack = modes[m].Contains("notrack") };
                            if (modes[m].Contains('V')) g.Var = v;
                            if (modes[m].Contains('H')) { g.HRe = hr; g.HIm = hi; }
                            if (modes[m] == "loop") { g.Gain = 0.15; g.GainDrift = 0.01; }
                            ReviewGenie.Current = g;
                            r[m] = SuddenBench.Receive(receiver, b, full.Audio, start).Decoded;
                            if (m == 0)
                            {
                                double[] cv = receiver.Curve.ToArray();
                                double mean = cv.Average();
                                sd = Math.Sqrt(cv.Average(x => (x - mean) * (x - mean))) * 1e6;
                            }
                        }

                        ReviewGenie.Current = null;
                        lock (gate)
                        {
                            n++;
                            marks[((seed - 1) * BurstsPerSeed) + i] = r[0] ? '1' : '0';
                            for (int m = 0; m < modes.Length; m++) ok[m] += r[m] ? 1 : 0;
                            if (r[0]) { sdOk += sd; nOk++; } else { sdBad += sd; nBad++; }
                            rescued += !r[0] && r[1] ? 1 : 0;
                            lost += r[0] && !r[1] ? 1 : 0;
                        }

                        i++;
                    }
                });
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"PAYLOAD {cn} | {level} | {n} | {string.Join(" | ", ok)} | {sdOk / Math.Max(1, nOk):F1}, {sdBad / Math.Max(1, nBad):F1} | {rescued}, {lost} | {new string(marks, 0, 8 * BurstsPerSeed)}"));
            }
        }
    }

    // ---- noise and signals that change shape ----

    private static void White(float[] s, int seed, double rms, double band)
    {
        var o = new OpenReceiverNoise(seed, band, 4800);
        for (int at = 0; at < s.Length; at += 4800) o.AddTo(s.AsSpan(at, Math.Min(4800, s.Length - at)), rms);
    }

    // Hiss with no carrier (white to 9 kHz, 0.092) and, in the spells on(t), a carrier: the residual FM-shaped noise and whatever it carries.
    private static float[] Keyed(int seed, int seconds, double onSec, double offSec, double residual, Func<int, double>? carried)
    {
        int len = seconds * 48000;
        var hiss = new float[len];
        White(hiss, seed * 31 + 1, 0.092, 9000);
        var quiet = new float[len];
        new FmNoise(seed * 17 + 3, residual).AddTo(quiet);
        new Filter(9000).Process(quiet);
        var rng = new Random(seed * 101);
        int at = 20 * 48000;
        while (at < len)
        {
            int on = (int)((onSec * (0.7 + 0.6 * rng.NextDouble())) * 48000);
            for (int i = at; i < Math.Min(len, at + on); i++) hiss[i] = quiet[i] + (float)(carried?.Invoke(i) ?? 0);
            at += on + (int)((offSec * (0.7 + 0.6 * rng.NextDouble())) * 48000);
        }

        return hiss;
    }

    private static double[] Afsk(int seed, int len, double amp)
    {
        var r = new Random(seed); var x = new double[len]; double ph = 0; bool mark = true;
        for (int i = 0; i < len; i++) { if (i % 40 == 0 && r.Next(2) == 0) mark = !mark; ph += 2 * Math.PI * (mark ? 1200 : 2200) / 48000; x[i] = amp * Math.Sin(ph); }
        return x;
    }

    private static double[] Morse(int seed, int len, double amp)
    {
        var r = new Random(seed); var x = new double[len]; int i = 0; const int dit = 2880;
        while (i < len) { int on = (r.Next(2) == 0 ? 1 : 3) * dit; for (int k = 0; k < on && i + k < len; k++) x[i + k] = amp * Math.Sin(2 * Math.PI * 800 * (i + k) / 48000.0) * Math.Min(1, Math.Min(k, on - k) / 240.0); i += on + (r.Next(4) == 0 ? 3 : 1) * dit; }
        return x;
    }

    private static double[] Nrz(int seed, int len, double amp)
    {
        var r = new Random(seed); var x = new float[len]; float v = 1;
        for (int i = 0; i < len; i++) { if (i % 5 == 0) v = r.Next(2) == 0 ? 1 : -1; x[i] = v; }
        new Filter(4800).Process(x);
        return x.Select(y => amp * y).ToArray();
    }

    // Speech-like: a gliding pitch's harmonics through two moving resonances, in syllables with gaps, plus hissy consonants.
    private static double[] Voice(int seed, int len, double amp)
    {
        var r = new Random(seed); var x = new double[len]; int i = 0; double ph = 0;
        while (i < len)
        {
            int d = r.Next(5000, 16000); double f0 = 95 + (r.NextDouble() * 70), g = (r.NextDouble() - 0.5) * 30, f1 = 300 + (r.NextDouble() * 500), f2 = 900 + (r.NextDouble() * 1400);
            bool voiced = r.Next(5) != 0;
            for (int k = 0; k < d && i + k < len; k++)
            {
                double env = Math.Sin(Math.PI * k / d), y = 0;
                if (voiced)
                {
                    double f = f0 + (g * k / d); ph += 2 * Math.PI * f / 48000;
                    for (int h = 1; h < 28; h++) { double hf = h * f; if (hf < 250 || hf > 3200) continue; y += (1 / (1 + Math.Pow((hf - f1) / 90, 2)) + (0.5 / (1 + Math.Pow((hf - f2) / 120, 2))) + 0.02) * Math.Sin(h * ph); }
                }
                else y = 0.3 * ((2 * r.NextDouble()) - 1);
                x[i + k] = amp * env * y;
            }

            i += d + r.Next(1000, 9000);
        }

        return x;
    }

    private sealed record Shape(string Name, Func<int, int, float[]> Make);

    private static float[] Plus(float[] s, Func<int, double> f) { for (int i = 0; i < s.Length; i++) s[i] += (float)f(i); return s; }

    private static float[] Hiss(int seed, int seconds) { var s = new float[seconds * 48000]; White(s, seed * 31 + 1, 0.092, 9000); return s; }

    private static float[] Fm(int seed, int seconds, double rms) { var s = new float[seconds * 48000]; new FmNoise(seed * 17 + 3, rms).AddTo(s); new Filter(9000).Process(s); return s; }

    private static double Tone(double hz, double amp, int i) => amp * Math.Sin(2 * Math.PI * hz * i / 48000);

    private void Shapes()
    {
        const int secs = 140;
        Shape[] shapes =
        [
            new("hiss", Hiss),
            new("carrier on/off 3 s/3 s", (s, t) => Keyed(s, t, 3, 3, 0.003, null)),
            new("weak carrier on/off (residual 0.03)", (s, t) => Keyed(s, t, 3, 3, 0.03, null)),
            new("hiss 60 s then carrier noise for good", (s, t) => { var a = Hiss(s, t); var b = Fm(s, t, 0.03); Array.Copy(b, 60 * 48000, a, 60 * 48000, a.Length - (60 * 48000)); return a; }),
            new("carrier noise 60 s then hiss for good", (s, t) => { var a = Fm(s, t, 0.03); var b = Hiss(s, t); Array.Copy(b, 60 * 48000, a, 60 * 48000, a.Length - (60 * 48000)); return a; }),
            new("AFSK 1200 packets", (s, t) => { var x = Afsk(s, t * 48000, 0.4); return Keyed(s, t, 1.5, 5, 0.003, i => x[i]); }),
            new("9600 packets", (s, t) => { var x = Nrz(s, t * 48000, 0.3); return Keyed(s, t, 1, 5, 0.003, i => x[i]); }),
            new("voice", (s, t) => { var x = Voice(s, t * 48000, 0.4); return Keyed(s, t, 6, 6, 0.003, i => x[i]); }),
            new("Morse 800 Hz", (s, t) => { var x = Morse(s, t * 48000, 0.3); return Keyed(s, t, 8, 8, 0.003, i => x[i]); }),
            new("1750 Hz tone bursts", (s, t) => Keyed(s, t, 0.7, 6, 0.003, i => Tone(1750, 0.4, i))),
            new("CTCSS 250.3 Hz carrier spells", (s, t) => Keyed(s, t, 6, 6, 0.003, i => Tone(250.3, 0.08, i))),
            new("steady hum 50-450 Hz on hiss", (s, t) => Plus(Hiss(s, t), i => Enumerable.Range(1, 9).Sum(h => Tone(50 * h, 0.03 / h, i)))),
            new("steady 1000 Hz tone on hiss, +0 dB", (s, t) => Plus(Hiss(s, t), i => Tone(1000, 0.13, i))),
            new("steady 1000 Hz tone on FM noise", (s, t) => Plus(Fm(s, t, 0.03), i => Tone(1000, 0.05, i))),
            new("steady 6 kHz tone on hiss, +10 dB", (s, t) => Plus(Hiss(s, t), i => Tone(6000, 0.41, i))),
            new("two tones 6 and 6.8 kHz bursts", (s, t) => Keyed(s, t, 1, 5, 0.003, i => Tone(6000, 0.2, i) + Tone(6800, 0.2, i))),
            new("digital silence between hiss", (s, t) => { var a = Hiss(s, t); for (int i = 0; i < a.Length; i++) if (i / 48000 / 4 % 2 == 1) a[i] = 0; return a; }),
        ];
        Hostile.Say("SHAPE shape | variant | candidates a minute after 20 s: full, 3k, 1.5k | of them at twice the threshold, a minute: full, 3k, 1.5k | headers passed | station, carrier sense off: busy % after 20 s, longest busy s | with carrier sense: busy %, floor taken at s");
        foreach (Variant v in Variants.Where(x => Wanted("SM_REACH_VARIANTS", x.Name)).Take(3))
        {
            WithExperiment(v, () =>
            {
                foreach (Shape shape in shapes)
                {
                    if (Env("REVIEW_SHAPES", "") is { Length: > 0 } w && !w.Split(',').Any(shape.Name.Contains)) continue;
                    var highest = new double[3]; var all = new int[3]; var strong = new int[3]; int passed = 0; double busyOff = 0, longest = 0, busyOn = 0; var floors = new string[9]; object gate = new();
                    Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                    {
                        float[] s = shape.Make(seed, secs);
                        var det = new StreamingBurstDetector(); var reader = new HeaderReader();
                        var a = new int[3]; var g = new int[3]; int p = 0; var top = new double[3];
                        for (int at = 0; at < s.Length;)
                        {
                            int n = Math.Min(det.SamplesToNextFrame, s.Length - at);
                            det.Push(s.AsSpan(at, n)); at += n;
                            while (det.TryTake(out DetectedBurst d))
                            {
                                if (d.Index < 20 * 48000) continue;
                                a[(int)d.Opening]++;
                                top[(int)d.Opening] = Math.Max(top[(int)d.Opening], d.Peak);
                                if (d.Peak >= 2 * det.ThresholdOf(d.Opening)) g[(int)d.Opening]++;
                                if (reader.TryRead(s, (int)d.Index, d.Opening, out _)) p++;
                            }
                        }

                        (double share, double lng, string floor) RunStation(bool sense)
                        {
                            var st = new Station(new Random(seed), runJobsInline: true) { CarrierSenseEnabled = sense };
                            long since = -1, total = 0, most = 0; string fl = "-";
                            void End(long t) { if (since >= 0) { long d = t - Math.Max(since, 20 * 48000); if (d > 0) { total += d; most = Math.Max(most, d); } since = -1; } }
                            st.ChannelBusy += e => { if (e.Busy) { if (since < 0) since = st.SampleCount; } else End(st.SampleCount); };
                            for (int at = 0; at < s.Length; at += 480) { st.Push(s.AsSpan(at, Math.Min(480, s.Length - at))); if (fl == "-" && st.CarrierSenseReady) fl = (at / 48000.0).ToString("F0", CultureInfo.InvariantCulture); }
                            End(s.Length);
                            return (100.0 * total / (s.Length - (20 * 48000)), most / 48000.0, fl);
                        }

                        var off = RunStation(false); var on = RunStation(true);
                        lock (gate)
                        {
                            for (int o = 0; o < 3; o++) { all[o] += a[o]; strong[o] += g[o]; }
                            for (int o = 0; o < 3; o++) highest[o] = Math.Max(highest[o], top[o]); passed += p; busyOff += off.share / 8; longest = Math.Max(longest, off.lng); busyOn += on.share / 8; floors[seed] = on.floor;
                        }
                    });
                    double min = 8 * (secs - 20) / 60.0;
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"SHAPE {shape.Name} | {v.Name} | {all[0] / min:F1}, {all[1] / min:F1}, {all[2] / min:F1} | {strong[0] / min:F2}, {strong[1] / min:F2}, {strong[2] / min:F2} | {passed} | {busyOff:F1}, {longest:F1} | {busyOn:F1}, {string.Join(",", floors.Skip(1))} | highest peak {highest[0]:F2} {highest[1]:F2} {highest[2]:F2}"));
                }
            });
        }
    }

    // First-contact bursts missed because of a strong signal beside them: bursts at a level in FM-shaped noise through 8 kHz, with something else added (level relative to the burst's own rms, dB).
    private void Misses()
    {
        double[] levels = Levels("-18:0:3");
        (string Name, Func<int, double, double> F)[] add =
        [
            ("nothing", (_, _) => 0),
            ("6 kHz tone", (i, r) => Tone(6000, r * Math.Sqrt(2), i)),
            ("1750 Hz tone", (i, r) => Tone(1750, r * Math.Sqrt(2), i)),
            ("1600 Hz tone", (i, r) => Tone(1600, r * Math.Sqrt(2), i)),
            ("1000 Hz tone", (i, r) => Tone(1000, r * Math.Sqrt(2), i)),
            ("250.3 Hz tone", (i, r) => Tone(250.3, r * Math.Sqrt(2), i)),
            ("150 Hz tone", (i, r) => Tone(150, r * Math.Sqrt(2), i)),
            ("100 Hz tone", (i, r) => Tone(100, r * Math.Sqrt(2), i)),
            ("50 Hz tone", (i, r) => Tone(50, r * Math.Sqrt(2), i)),
        ];
        Hostile.Say("MISS added | dB on the burst | variant | bursts found of 200 / headers read, by level " + string.Join(" ", levels) + " | candidates a minute away from bursts at the last level");
        foreach (var (name, f) in add)
        {
            foreach (double rel in name == "nothing" ? new double[] { 0 } : [-10, 0, 10, 20])
            {
                foreach (Variant v in Variants.Where(x => Wanted("SM_REACH_VARIANTS", x.Name)).Take(3))
                {
                    WithExperiment(v, () =>
                    {
                        var cells = new List<string>(); double away = 0;
                        foreach (double level in levels)
                        {
                            int found = 0, read = 0, off = 0; double mins = 0; object gate = new();
                            Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                            {
                                Laid l = Build(CaseNamed("flat-lp8"), level, seed, BurstsPerSeed);
                                double rms = 0.44 * Math.Pow(10, rel / 20);
                                for (int i = 0; i < l.Audio.Length; i++) l.Audio[i] += (float)f(i, rms);
                                var d = Detect(l.Audio, out _); var reader = new HeaderReader(); int a = 0, h = 0;
                                foreach ((int start, TestBurst b) in l.Bursts)
                                {
                                    var near = d.Where(x => x.Opening == Opening && Math.Abs(x.Index - start) < Sym).ToArray();
                                    a += near.Length > 0 ? 1 : 0;
                                    h += near.Any(x => reader.TryRead(l.Audio, (int)x.Index, Opening, out BurstHeader hh) && hh == b.Header) ? 1 : 0;
                                }

                                int o = d.Count(x => x.Index > WarmSamples && !l.Bursts.Any(b => x.Index > b.Start - Sym && x.Index < b.Start + b.Burst.Length));
                                lock (gate) { found += a; read += h; off += o; mins += l.Audio.Length / 48000.0 / 60; }
                            });
                            cells.Add($"{found}/{read}"); away = off / mins;
                        }

                        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"MISS {name} | {rel} | {v.Name} | {string.Join(" ", cells)} | {away:F1}"));
                    });
                }
            }
        }
    }

    // Bursts heard clear of the noise (twice the threshold) whose header will not read: each holds the channel for the opening and a second.
    private void Strongs()
    {
        foreach (string cn in Env("SM_REACH_CASES", "flat-lp8").Split(','))
        foreach (Variant v in Variants.Where(x => Wanted("SM_REACH_VARIANTS", x.Name)))
        {
            WithExperiment(v, () =>
            {
                foreach (double level in Levels("-26:-6:2"))
                {
                    int strong = 0, unread = 0; object gate = new();
                    Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = Threads }, seed =>
                    {
                        Laid l = Build(CaseNamed(cn), level, seed, BurstsPerSeed); var d = Detect(l.Audio, out double thr); var reader = new HeaderReader(); int a = 0, b = 0;
                        foreach ((int start, TestBurst t) in l.Bursts)
                        {
                            var near = d.Where(x => x.Opening == Opening && Math.Abs(x.Index - start) < Sym && x.Peak >= 2 * thr).ToArray();
                            if (near.Length == 0) continue;
                            a++; if (!near.Any(x => reader.TryRead(l.Audio, (int)x.Index, Opening, out _))) b++;
                        }

                        lock (gate) { strong += a; unread += b; }
                    });
                    Hostile.Say($"STRONG {cn} | {v.Name} | {level} | clear of the noise {strong} | of them header unread {unread}");
                }
            });
        }
    }
}
