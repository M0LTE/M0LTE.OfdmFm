using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Audio a receiver hears that is not this modem and not steady noise, for holding the burst search to account (the review of M0LTE.OfdmFm#162, item 8): an unsquelched receiver's hiss giving way to a
/// carrier and back, tone bursts, sub-audible tones, hum, other modems, speech, Morse, digital silence, squelch tails, and this modem's own payload joined after its opening. Every one is made from seeded sources. Levels are the bench's: hiss about -21 dBFS rms, white to 9 kHz
/// (<see cref="OpenReceiverModel"/>); a carrier quiets it to FM-shaped noise at the residual given.
/// </summary>
internal static class NoiseShapes
{
    /// <summary>Seconds at the start of every shape that are plain hiss (or the shape's own steady noise), so the detector's estimate and the carrier sense's floor are warm before anything happens.</summary>
    public const int WarmSeconds = 20;

    public sealed record Shape(string Name, Func<int, int, float[]> Make);

    public static readonly Shape[] All =
    [
        new("hiss", Hiss),
        new("carrier on and off, 3 s each", (s, t) => Keyed(s, t, 3, 3, 0.003, null)),
        new("weak carrier on and off (residual 0.03)", (s, t) => Keyed(s, t, 3, 3, 0.03, null)),
        new("hiss for 60 s then carrier noise for good", (s, t) => Switch(Hiss(s, t), Fm(s, t, 0.03))),
        new("carrier noise for 60 s then hiss for good", (s, t) => Switch(Fm(s, t, 0.03), Hiss(s, t))),
        new("AFSK 1200 packets", (s, t) => { double[] x = Afsk(s, t * 48000, 0.4); return Keyed(s, t, 1.5, 5, 0.003, i => x[i]); }),
        new("9600 packets", (s, t) => { double[] x = Nrz(s, t * 48000, 0.3); return Keyed(s, t, 1, 5, 0.003, i => x[i]); }),
        new("voice", (s, t) => { double[] x = Voice(s, t * 48000, 0.4); return Keyed(s, t, 6, 6, 0.003, i => x[i]); }),
        new("Morse at 800 Hz", (s, t) => { double[] x = Morse(s, t * 48000, 0.3); return Keyed(s, t, 8, 8, 0.003, i => x[i]); }),
        new("1750 Hz tone bursts", (s, t) => Keyed(s, t, 0.7, 6, 0.003, i => Tone(1750, 0.4, i))),
        new("CTCSS 250.3 Hz under carrier spells", (s, t) => Keyed(s, t, 6, 6, 0.003, i => Tone(250.3, 0.08, i))),
        new("CTCSS 88.5 Hz under carrier spells", (s, t) => Keyed(s, t, 6, 6, 0.003, i => Tone(88.5, 0.08, i))),
        new("steady hum, 50 to 450 Hz, on hiss", (s, t) => Plus(Hiss(s, t), i => HumAt(i))),
        new("steady 1000 Hz tone on hiss", (s, t) => Plus(Hiss(s, t), i => Tone(1000, 0.13, i))),
        new("steady 1000 Hz tone on carrier noise", (s, t) => Plus(Fm(s, t, 0.03), i => Tone(1000, 0.05, i))),
        new("steady 6 kHz tone on hiss, 10 dB over it", (s, t) => Plus(Hiss(s, t), i => Tone(6000, 0.41, i))),
        new("6 and 6.8 kHz tone bursts", (s, t) => Keyed(s, t, 1, 5, 0.003, i => Tone(6000, 0.2, i) + Tone(6800, 0.2, i))),
        new("1600 Hz tone bursts (just above the 1.5 kHz opening)", (s, t) => Keyed(s, t, 1, 5, 0.003, i => Tone(1600, 0.3, i))),
        new("digital silence between spells of hiss", (s, t) => Silenced(Hiss(s, t))),
        new("digital silence after full-scale audio", (s, t) => LoudThenSilence(s, t)),
        new("squelch tails, digital silence between AFSK packets", SquelchTails),
        new("our own payload joined late, 1.5 kHz", (s, t) => JoinedLate(s, t, StandardFormats.FirstContact)),
        new("our own payload joined late, full band", (s, t) => JoinedLate(s, t, 0)),
    ];

    /// <summary>
    /// The ones that run on every build: those that a search whose energy was taken from a narrower band than its correlation failed, the ordinary ones beside them, and the two a real channel adds.
    /// </summary>
    public static readonly string[] Quick =
    [
        "hiss", "carrier on and off, 3 s each", "1750 Hz tone bursts", "6 and 6.8 kHz tone bursts", "digital silence after full-scale audio", "squelch tails, digital silence between AFSK packets",
        "our own payload joined late, 1.5 kHz",
    ];

    private static void White(float[] s, int seed, double rms, double band)
    {
        var o = new OpenReceiverNoise(seed, band, 4800);
        for (int at = 0; at < s.Length; at += 4800)
        {
            o.AddTo(s.AsSpan(at, Math.Min(4800, s.Length - at)), rms);
        }
    }

    /// <summary>An unsquelched receiver's hiss.</summary>
    public static float[] Hiss(int seed, int seconds)
    {
        var s = new float[seconds * 48000];
        White(s, (seed * 31) + 1, 0.092, 9000);
        return s;
    }

    /// <summary>What a receiver gives under a carrier: FM-shaped noise at <paramref name="rms"/>, through 9 kHz.</summary>
    public static float[] Fm(int seed, int seconds, double rms)
    {
        var s = new float[seconds * 48000];
        new FmNoise((seed * 17) + 3, rms).AddTo(s);
        new Filter(9000).Process(s);
        return s;
    }

    private static float[] Switch(float[] first, float[] then)
    {
        Array.Copy(then, 60 * 48000, first, 60 * 48000, first.Length - (60 * 48000));
        return first;
    }

    private static float[] Plus(float[] s, Func<int, double> f)
    {
        for (int i = 0; i < s.Length; i++)
        {
            s[i] += (float)f(i);
        }

        return s;
    }

    private static float[] Silenced(float[] s)
    {
        for (int i = WarmSeconds * 48000; i < s.Length; i++)
        {
            if (i / 48000 / 4 % 2 == 1)
            {
                s[i] = 0;
            }
        }

        return s;
    }

    // Hiss, then from the warm-up on: a second of a full-scale square wave at 440 Hz, three of exact silence, and again.
    private static float[] LoudThenSilence(int seed, int seconds)
    {
        float[] s = Hiss(seed, seconds);
        for (int i = WarmSeconds * 48000; i < s.Length; i++)
        {
            int phase = (i - (WarmSeconds * 48000)) % (4 * 48000);
            s[i] = phase < 48000 ? (i * 440 / 24000 % 2 == 0 ? 1f : -1f) : 0f;
        }

        return s;
    }

    // A receiver whose squelch closes to digital silence: from the warm-up on, a packet of AFSK under a carrier, 0.2 s of full hiss before the squelch closes on it, and exact silence until the next.
    private static float[] SquelchTails(int seed, int seconds)
    {
        int len = seconds * 48000;
        float[] s = Hiss(seed, seconds);
        float[] quiet = Fm(seed, seconds, 0.003);
        double[] packet = Afsk(seed, len, 0.4);
        var rng = new Random(seed * 103);
        int at = WarmSeconds * 48000;
        while (at < len)
        {
            int on = (int)((0.7 + (0.6 * rng.NextDouble())) * 1.2 * 48000);
            for (int i = at; i < Math.Min(len, at + on); i++)
            {
                s[i] = quiet[i] + (float)packet[i];
            }

            at += on + 9600;
            int off = (int)((0.7 + (0.6 * rng.NextDouble())) * 3 * 48000);
            if (at < len)
            {
                Array.Clear(s, at, Math.Min(off, len - at));
            }

            at += off;
        }

        return s;
    }

    // This modem's own bursts with their openings cut off, as a station hears one it joined after it had begun: from the warm-up on, a payload under a carrier, half a second of hiss, and again.
    private static float[] JoinedLate(int seed, int seconds, int format)
    {
        float[] s = Hiss(seed, seconds);
        float[] quiet = Fm(seed, seconds, 0.003);
        var rng = new Random(seed * 107);
        int at = WarmSeconds * 48000;
        for (int n = 1; at < s.Length; n++)
        {
            var datagram = new byte[60];
            rng.NextBytes(datagram);
            TestBurst burst = TestBurst.Data(1 + (n % 60), 9, format, [datagram]);
            for (int i = burst.Lead + (12 * BurstRenderer.SymbolSamples); i < burst.Audio.Length && at < s.Length; i++, at++)
            {
                s[at] = quiet[at] + burst.Audio[i];
            }

            at += 24000;
        }

        return s;
    }

    private static double Tone(double hz, double amp, int i) => amp * Math.Sin(2 * Math.PI * hz * i / 48000);

    private static double HumAt(int i)
    {
        double sum = 0;
        for (int h = 1; h <= 9; h++)
        {
            sum += Tone(50 * h, 0.03 / h, i);
        }

        return sum;
    }

    /// <summary>
    /// Hiss with no carrier and, in spells after the warm-up, a carrier: the residual FM-shaped noise and whatever it carries. The spells are about <paramref name="onSeconds"/> long and
    /// <paramref name="offSeconds"/> apart (each 0.7 to 1.3 times that, seeded).
    /// </summary>
    public static float[] Keyed(int seed, int seconds, double onSeconds, double offSeconds, double residual, Func<int, double>? carried)
    {
        int len = seconds * 48000;
        float[] hiss = Hiss(seed, seconds);
        float[] quiet = Fm(seed, seconds, residual);
        var rng = new Random(seed * 101);
        int at = WarmSeconds * 48000;
        while (at < len)
        {
            int on = (int)(onSeconds * (0.7 + (0.6 * rng.NextDouble())) * 48000);
            for (int i = at; i < Math.Min(len, at + on); i++)
            {
                hiss[i] = quiet[i] + (float)(carried?.Invoke(i) ?? 0);
            }

            at += on + (int)(offSeconds * (0.7 + (0.6 * rng.NextDouble())) * 48000);
        }

        return hiss;
    }

    private static double[] Afsk(int seed, int len, double amp)
    {
        var r = new Random(seed);
        var x = new double[len];
        double phase = 0;
        bool mark = true;
        for (int i = 0; i < len; i++)
        {
            if (i % 40 == 0 && r.Next(2) == 0)
            {
                mark = !mark;
            }

            phase += 2 * Math.PI * (mark ? 1200 : 2200) / 48000;
            x[i] = amp * Math.Sin(phase);
        }

        return x;
    }

    private static double[] Morse(int seed, int len, double amp)
    {
        var r = new Random(seed);
        var x = new double[len];
        int i = 0;
        const int dit = 2880;
        while (i < len)
        {
            int on = (r.Next(2) == 0 ? 1 : 3) * dit;
            for (int k = 0; k < on && i + k < len; k++)
            {
                x[i + k] = amp * Math.Sin(2 * Math.PI * 800 * (i + k) / 48000.0) * Math.Min(1, Math.Min(k, on - k) / 240.0);
            }

            i += on + ((r.Next(4) == 0 ? 3 : 1) * dit);
        }

        return x;
    }

    private static double[] Nrz(int seed, int len, double amp)
    {
        var r = new Random(seed);
        var x = new float[len];
        float v = 1;
        for (int i = 0; i < len; i++)
        {
            if (i % 5 == 0)
            {
                v = r.Next(2) == 0 ? 1 : -1;
            }

            x[i] = v;
        }

        new Filter(4800).Process(x);
        var y = new double[len];
        for (int i = 0; i < len; i++)
        {
            y[i] = amp * x[i];
        }

        return y;
    }

    // Speech-like: a gliding pitch's harmonics through two moving resonances, in syllables with gaps, plus hissy consonants.
    private static double[] Voice(int seed, int len, double amp)
    {
        var r = new Random(seed);
        var x = new double[len];
        int i = 0;
        double phase = 0;
        while (i < len)
        {
            int d = r.Next(5000, 16000);
            double f0 = 95 + (r.NextDouble() * 70);
            double glide = (r.NextDouble() - 0.5) * 30;
            double f1 = 300 + (r.NextDouble() * 500);
            double f2 = 900 + (r.NextDouble() * 1400);
            bool voiced = r.Next(5) != 0;
            for (int k = 0; k < d && i + k < len; k++)
            {
                double envelope = Math.Sin(Math.PI * k / d);
                double y = 0;
                if (voiced)
                {
                    double f = f0 + (glide * k / d);
                    phase += 2 * Math.PI * f / 48000;
                    for (int h = 1; h < 28; h++)
                    {
                        double hf = h * f;
                        if (hf < 250 || hf > 3200)
                        {
                            continue;
                        }

                        y += ((1 / (1 + Math.Pow((hf - f1) / 90, 2))) + (0.5 / (1 + Math.Pow((hf - f2) / 120, 2))) + 0.02) * Math.Sin(h * phase);
                    }
                }
                else
                {
                    y = 0.3 * ((2 * r.NextDouble()) - 1);
                }

                x[i + k] = amp * envelope * y;
            }

            i += d + r.Next(1000, 9000);
        }

        return x;
    }
}
