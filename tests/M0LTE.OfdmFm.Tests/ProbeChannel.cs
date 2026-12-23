using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The paths and receivers the probe is measured over (M0LTE.OfdmFm#158, part 2), one burst at a time as <c>EdgeBench</c> did it: a filter at the transmitter, a clock offset,
/// the simulator's FM-shaped noise, and a receiver band-limited at 8 kHz or wide. Also the true response of each, to judge a measurement against.
/// </summary>
internal sealed class ProbeChannel
{
    private const int Fft = 2048;
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>The paths: name, what the transmitter's audio does to the burst, and the delay that adds in samples.</summary>
    public static readonly string[] Paths = ["flat", "hp300", "hp400", "wall", "slope", "wall+hp400"];

    private readonly string _path;
    private readonly bool _lowPass;
    private readonly double[]? _fir;
    private readonly double? _highPass;
    private readonly double[] _response = new double[BurstRenderer.Carriers];
    private readonly double[] _noiseBin = new double[BurstRenderer.Carriers];

    /// <summary>The level is the signal to noise ratio on a tone at 1 kHz for a full-band burst at full drive: 0.004 rms of the simulator's FM-shaped noise is 60.36 dB.</summary>
    public static double NoiseFor(double levelDb) => 0.004 * Math.Pow(10, (60.36 - levelDb) / 20);

    public ProbeChannel(string path, bool receiverLowPass)
    {
        _path = path;
        _lowPass = receiverLowPass;
        _fir = path switch
        {
            "wall" or "wall+hp400" => CurveTaps(UnlikeRadioCase.ReadingCurve),
            "slope" => CurveTaps(UnlikeRadioCase.WinchesterCurve),
            _ => null,
        };
        _highPass = path switch
        {
            "hp300" => 300,
            "hp400" or "wall+hp400" => 400,
            "flat" or "wall" or "slope" => null,
            _ => throw new ArgumentException("no such path", nameof(path)),
        };
        Delay = _fir is null ? 0 : 64;

        // The response on each tone: an impulse through the transmitter's filter and the receiver's, transformed at the tone's frequency about the delay.
        var h = new float[16384];
        h[0] = 1;
        Transmit(h);
        Receive(h);
        for (int c = 0; c < _response.Length; c++)
        {
            double w = 2 * Math.PI * (BurstRenderer.FirstBin + c) / Fft;
            double re = 0;
            double im = 0;
            for (int n = 0; n < h.Length; n++)
            {
                re += h[n] * Math.Cos(w * n);
                im -= h[n] * Math.Sin(w * n);
            }

            _response[c] = (re * re) + (im * im);
        }

        // The noise in each tone's bin for noise of 1 rms: the mean over many windows of what the receiver passes.
        const int Windows = 600;
        var noise = new float[(Windows + 2) * Fft];
        new FmNoise(424242, 1.0).AddTo(noise);
        Receive(noise);
        var re2 = new double[Fft];
        var im2 = new double[Fft];
        for (int k = 0; k < Windows; k++)
        {
            for (int i = 0; i < Fft; i++)
            {
                re2[i] = noise[((k + 1) * Fft) + i];
                im2[i] = 0;
            }

            RealFft.Forward(re2, im2);
            for (int c = 0; c < _noiseBin.Length; c++)
            {
                int b = BurstRenderer.FirstBin + c;
                _noiseBin[c] += ((re2[b] * re2[b]) + (im2[b] * im2[b])) / Windows;
            }
        }
    }

    public string Name => _path + (_lowPass ? "/lp8" : "/wide");

    /// <summary>Samples of delay the transmitter's filter adds.</summary>
    public int Delay { get; }

    /// <summary>What the path does to the power of each tone (a ratio), transmitter's and receiver's filters together.</summary>
    public ReadOnlySpan<double> Response => _response;

    /// <summary>The true quality on each tone at a level: the signal to noise ratio a tone of a full-band burst at full drive has in the receiver's transform.</summary>
    public double[] Truth(double levelDb)
    {
        double rms = NoiseFor(levelDb);
        double tone = ProbeRenderer.ToneSize / Math.Pow(10, ProbeRenderer.LevelDb / 20);
        var q = new double[_response.Length];
        for (int c = 0; c < q.Length; c++)
        {
            q[c] = tone * tone * _response[c] / (_noiseBin[c] * rms * rms);
        }

        return q;
    }

    /// <summary>What the transmitter's audio does, in place.</summary>
    public void Transmit(float[] s)
    {
        if (_highPass is double hz)
        {
            new HighPass(hz).Process(s);
        }

        if (_fir is { } taps)
        {
            var x = (float[])s.Clone();
            for (int i = 0; i < s.Length; i++)
            {
                double sum = 0;
                int n = Math.Min(taps.Length, i + 1);
                for (int k = 0; k < n; k++)
                {
                    sum += taps[k] * x[i - k];
                }

                s[i] = (float)sum;
            }
        }
    }

    /// <summary>What the receiver's audio does, in place: nothing, or a 4th order low-pass at 8 kHz.</summary>
    public void Receive(float[] s)
    {
        if (_lowPass)
        {
            new Filter(8000).Process(s);
        }
    }

    /// <summary>
    /// A clean capture: an optional burst, then a probe of <paramref name="symbols"/> symbols on <paramref name="tones"/> tones straight after it, through the transmitter's filter, heard on a
    /// sound card whose clock is <paramref name="ppm"/> parts in a million fast. Returns the samples and where the burst's first training sample and the probe's first sample now are.
    /// </summary>
    public (float[] Clean, int BurstStart, int ProbeStart) Clean(TestBurst? burst, int symbols, int tones, double ppm)
    {
        var body = new double[ProbeRenderer.Samples(symbols)];
        ProbeRenderer.Render(ProbeKit.Frozen(), symbols, tones, body);
        return Clean(burst, body, ppm);
    }

    /// <summary>The same for any probe's samples.</summary>
    public (float[] Clean, int BurstStart, int ProbeStart) Clean(TestBurst? burst, double[] probe, double ppm)
    {
        int lead = burst?.Lead ?? BurstRenderer.DefaultLeadSamples;
        int body = burst?.Length ?? 0;
        var s = new float[lead + body + probe.Length + 4800];
        burst?.Audio.CopyTo(s, 0);
        for (int i = 0; i < probe.Length; i++)
        {
            s[lead + body + i] = (float)probe[i];
        }

        Transmit(s);
        int burstStart = lead + Delay;
        int probeStart = burstStart + body;
        if (ppm == 0)
        {
            return (s, burstStart, probeStart);
        }

        // Output sample i reads the input at i + d(i), d growing at the offset from the burst's first sample: what happened at input sample n is heard at n / (1 + offset).
        var o = new float[s.Length];
        double end = s.Length / (double)BurstRenderer.SampleRate;
        DelayResampler.Resample(s, 0, s.Length, [0.0, end], [0.0, ppm * 1e-6 * end], burstStart, o);
        return (o, burstStart, burstStart + (int)Math.Round(body / (1 + (ppm * 1e-6))));
    }

    /// <summary>Where the finder puts the burst's start: the candidate nearest <paramref name="expected"/> within a symbol of it, or null.</summary>
    public static int? Found(float[] heard, FormatOpening opening, int expected)
    {
        int? best = null;
        foreach (BurstCandidate c in BurstFinder.Find(heard, opening))
        {
            if (Math.Abs(c.Index - expected) < Sym && (best is null || Math.Abs(c.Index - expected) < Math.Abs(best.Value - expected)))
            {
                best = c.Index;
            }
        }

        return best;
    }

    /// <summary>
    /// Where a probe starts after a burst the receiver has just tracked: the burst's found start, the burst's symbols, and the delay the payload's tracking ended on
    /// (the curve it resampled along and what its last pass found beyond that), carried one symbol on. With nothing tracked, the nominal place.
    /// </summary>
    public static int TrackedStart(TrackedReceiver receiver, int found, int burstSymbols)
    {
        ReadOnlySpan<double> curve = receiver.Curve;
        ReadOnlySpan<double> beyond = receiver.Delays;
        double delay = 0;
        if (curve.Length >= 2 && beyond.Length == curve.Length)
        {
            double last = curve[^1] + beyond[^1];
            double before = curve[^2] + beyond[^2];
            delay = (2 * last) - before;
        }

        return found + (burstSymbols * Sym) + (int)Math.Round(delay * BurstRenderer.SampleRate);
    }

    /// <summary>The capture a receiver has: the clean samples with the level's noise of this seed, through the receiver's filter.</summary>
    public float[] Heard(float[] clean, double levelDb, int noiseSeed)
    {
        var s = (float[])clean.Clone();
        if (!double.IsPositiveInfinity(levelDb))
        {
            new FmNoise(noiseSeed, NoiseFor(levelDb)).AddTo(s);
        }

        Receive(s);
        return s;
    }

    // The 129 taps of the test suite's curve filter, held to the curve's target at 1 kHz (0 dB for both curves used here) instead of at zero: a curve with a deep low cut otherwise has its whole passband pulled down.
    private static double[] CurveTaps(AudioCurve curve)
    {
        var h = new float[CurveFilter.Taps];
        h[0] = 1;
        curve.Build().Process(h);
        double re = 0;
        double im = 0;
        for (int i = 0; i < h.Length; i++)
        {
            re += h[i] * Math.Cos(2 * Math.PI * 1000.0 * i / 48000);
            im -= h[i] * Math.Sin(2 * Math.PI * 1000.0 * i / 48000);
        }

        double scale = 1.0 / Math.Sqrt((re * re) + (im * im));
        return h.Select(v => v * scale).ToArray();
    }

    public static double Hz(int tone) => (BurstRenderer.FirstBin + tone) * 48000.0 / Fft;

    public static double Db(double ratio) => 10 * Math.Log10(Math.Max(ratio, 1e-30));
}
