using System.Globalization;
using System.Numerics;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test (M0LTE.OfdmFm#152): one burst at a time through a filter at the transmitter or the receiver, applied either as a real filter in time or
/// "circularly" (each symbol's tones multiplied by the filter's response, so nothing rings from one symbol into the next), to separate what the filter removes from what its
/// ringing costs. Set SM_EDGE_BENCH=1.
/// </summary>
public class EdgeBench
{
    private const int Sym = BurstRenderer.SymbolSamples;
    private const int Fft = 2048;
    private const int Cp = 64;

    private static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    private static Complex[] Response(Action<float[]> filter, int delay)
    {
        var h = new float[16384];
        h[0] = 1;
        filter(h);
        var r = new Complex[Fft];
        for (int k = 0; k <= Fft / 2; k++)
        {
            Complex sum = Complex.Zero;
            for (int n = 0; n < h.Length; n++)
            {
                sum += h[n] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * (n - delay) / Fft);
            }

            r[k] = sum;
            if (k > 0 && k < Fft / 2)
            {
                r[Fft - k] = Complex.Conjugate(sum);
            }
        }

        return r;
    }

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

    private static readonly int StartOffset = int.TryParse(Environment.GetEnvironmentVariable("SM_EDGE_OFFSET"), out int o) ? o : 0;

    private sealed record Variant(string Name, Action<float[], int, int>? Tx, Action<float[]>? Rx, int Delay);

    [Fact]
    public void Bench()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_EDGE_BENCH") != "1", "set SM_EDGE_BENCH=1");
        Environment.SetEnvironmentVariable("SM_CURVE_NORM_1K", "1");
        int[] formats = (Environment.GetEnvironmentVariable("SM_EDGE_FORMATS") ?? "20,152,185,192").Split(',').Select(int.Parse).ToArray();
        double[] levels = (Environment.GetEnvironmentVariable("SM_EDGE_LEVELS") ?? "20,35,50").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        string[] only = (Environment.GetEnvironmentVariable("SM_EDGE_CASES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

        Action<float[]> hp400 = a => new HighPass(400).Process(a);
        Action<float[]> hp300 = a => new HighPass(300).Process(a);
        Action<float[]> fir = a => UnlikeRadioCase.ReadingCurve.Build().Process(a);
        Action<float[]> lp4k = a => new Filter(4000).Process(a);
        Complex[] hp400R = Response(hp400, 0);
        Complex[] hp300R = Response(hp300, 0);
        Complex[] firR = Response(fir, 64);
        Action<float[], int, int> T(Action<float[]> f) => (a, _, _) => f(a);
        Action<float[], int, int> C(Complex[] r) => (a, start, symbols) => Circular(a, start, symbols, r);
        Variant[] variants =
        [
            new("flat", null, null, 0),
            new("tx-hp400", T(hp400), null, 0),
            new("tx-hp400-circular", C(hp400R), null, 0),
            new("rx-hp400", null, hp400, 0),
            new("tx-hp300", T(hp300), null, 0),
            new("tx-hp300-circular", C(hp300R), null, 0),
            new("tx-wall", T(fir), null, 64),
            new("tx-wall-circular", C(firR), null, 0),
            new("rx-wall", null, fir, 64),
            new("tx-wall+rx-lp4k", T(fir), lp4k, 64),
            new("tx-wall-circular+rx-lp4k", C(firR), lp4k, 0),
            new("rx-lp4k", null, lp4k, 0),
        ];

        (string Name, double From, double To)[] regions = [("211-290", 200, 290), ("300-500", 300, 500), ("600-1800", 600, 1800), ("2.0-2.4k", 2000, 2400), ("2.4-2.6k", 2400, 2600), ("2.6-3.0k", 2600, 3000)];
        Hostile.Say("BENCH variant | level | format | found | decoded | start error | " + string.Join(" | ", regions.Select(r => r.Name)));
        var receiver = new TrackedReceiver();
        foreach (Variant v in variants)
        {
            if (only.Length > 0 && !only.Contains(v.Name))
            {
                continue;
            }

            foreach (double level in levels)
            {
                foreach (int format in formats)
                {
                    FormatSpec spec = StandardFormats.Describe(format);
                    int found = 0;
                    int decoded = 0;
                    var errors = new List<int>();
                    var sums = new List<double>[regions.Length];
                    for (int i = 0; i < sums.Length; i++)
                    {
                        sums[i] = [];
                    }

                    for (int seed = 1; seed <= 8; seed++)
                    {
                        TestBurst burst = SuddenBench.Burst(format, 2, 900_000 + seed, 8, 16);
                        var s = new float[burst.Audio.Length + 4800];
                        burst.Audio.CopyTo(s, 0);
                        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
                        v.Tx?.Invoke(s, burst.Lead, known + burst.Header.PayloadSymbols);
                        new FmNoise(7000 + seed, NoiseFor(level)).AddTo(s);
                        v.Rx?.Invoke(s);
                        int expected = burst.Lead + v.Delay;
                        int start = expected;
                        BurstCandidate? best = null;
                        foreach (BurstCandidate c in BurstFinder.Find(s, spec.Opening))
                        {
                            if (Math.Abs(c.Index - expected) < Sym && (best is not { } b || Math.Abs(c.Index - expected) < Math.Abs(b.Index - expected)))
                            {
                                best = c;
                            }
                        }

                        if (best is { } hit)
                        {
                            found++;
                            start = hit.Index;
                            errors.Add(hit.Index - expected);
                        }

                        start += StartOffset;
                        SuddenBench.Heard heard = SuddenBench.Receive(receiver, burst, s, start);
                        if (!heard.Decoded)
                        {
                            continue;
                        }

                        decoded++;
                        ReadOnlySpan<double> q = receiver.Quality;
                        for (int r = 0; r < regions.Length; r++)
                        {
                            var vals = new List<double>();
                            for (int c = 0; c < spec.Carriers; c++)
                            {
                                double hz = (9 + c) * 48000.0 / 2048;
                                if (hz >= regions[r].From && hz <= regions[r].To && !double.IsNaN(q[c]))
                                {
                                    vals.Add(10 * Math.Log10(Math.Max(q[c], 1e-12)));
                                }
                            }

                            if (vals.Count > 0)
                            {
                                vals.Sort();
                                sums[r].Add(vals[vals.Count / 2]);
                            }
                        }
                    }

                    string cells = string.Join(" | ", sums.Select(x => x.Count == 0 ? "-" : x.Average().ToString("F1", CultureInfo.InvariantCulture)));
                    string err = errors.Count == 0 ? "-" : $"{errors.Min()}..{errors.Max()}";
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"BENCH {v.Name} | {level} | {format} ({spec.TopHz / 1000:0.#}k r{spec.Rung}) | {found}/8 | {decoded}/8 | {err} | {cells}"));
                }
            }
        }
    }
}
