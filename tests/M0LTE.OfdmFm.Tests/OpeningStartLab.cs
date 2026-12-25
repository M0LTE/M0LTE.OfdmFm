using AwesomeAssertions;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// How often an opening is called cut, and by how much, for the things that can happen to the start of a burst (M0LTE.OfdmFm#133): nothing, a transmitter slow to key, the same with a
/// receiver's hiss where the start should be, a receiver's attack, a fade, another burst over the start, and a path that rings. Gated (SM_CUT_LAB=1): it prints a table and asserts nothing.
/// The header's bits are given, as they are to a station once the header is read; whether a header would be read is not this table's business.
/// </summary>
public class OpeningStartLab
{
    /// <summary>One format for each opening: full band, up to 3 kHz, up to 1.5 kHz.</summary>
    internal static readonly int[] Formats = [FirstList.Old(31), FirstList.Old(146), StandardFormats.FirstContact];

    /// <summary>What is done to the start of a burst before the noise goes on.</summary>
    internal enum Start
    {
        Whole,
        Cut,
        CutWithHiss,
        Attack,
        Fade,
        Collision,
        Ringing,
        Flutter,
        Echo,
    }

    [Fact]
    public void Table()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CUT_LAB") != "1", "set SM_CUT_LAB=1: a table of how often an opening is called cut, 200 bursts a row");
        int bursts = int.TryParse(Environment.GetEnvironmentVariable("SM_CUT_LAB_BURSTS"), out int b) ? b : 200;
        double[] levels = [-6, -3, 0, 3, 6, 12, 20, 40];
        (Start Kind, double Amount, string Name)[] cases =
        [
            (Start.Whole, 0, "whole"),
            (Start.Cut, 5, "first 5 ms lost"),
            (Start.Cut, 12, "first 12 ms lost"),
            (Start.Cut, 30, "first 30 ms lost"),
            (Start.Cut, 62, "first 62 ms lost"),
            (Start.Cut, 112, "first 112 ms lost"),
            (Start.CutWithHiss, 62, "first 62 ms lost, hiss 10 dB over the signal there"),
            (Start.Attack, 0, "receiver's attack (-6.5, -5.5, -3.5, -1 dB)"),
            (Start.Fade, 6, "first 60 ms 6 dB down"),
            (Start.Fade, 3, "first 60 ms 3 dB down"),
            (Start.Collision, 0, "another burst over the first 60 ms, as strong"),
            (Start.Ringing, 0, "whole, through a receiver that cuts off at 2.7 kHz"),
            (Start.Flutter, 0.5, "flutter at 3.17 Hz, reflection at 0.5"),
            (Start.Flutter, 0.9, "flutter at 3.17 Hz, reflection at 0.9"),
            (Start.Echo, 0.7, "an echo at 0.7 whose delay moves from 0.3 to 1.5 ms over the burst"),
        ];

        Console.WriteLine("CUTLAB opening | start | level dB | called cut of bursts | mean cut ms when called | symbols left out (mean) | of them a key-up's shape");
        foreach (int format in Formats)
        {
            FormatOpening opening = StandardFormats.Describe(format).Opening;
            foreach ((Start kind, double amount, string name) in cases)
            {
                foreach (double level in levels)
                {
                    int called = 0;
                    int shaped = 0;
                    double cutMs = 0;
                    double left = 0;
                    var measurer = new OpeningMeasurer();
                    for (int seed = 1; seed <= bursts; seed++)
                    {
                        (float[] capture, int start, byte[] bits) = Make(format, seed, level, kind, amount);
                        measurer.FindStart(capture, start, opening, bits, out int first, out int cut, out bool keyUp).Should().BeTrue();
                        if (first > 0)
                        {
                            called++;
                            shaped += keyUp ? 1 : 0;
                            cutMs += cut / 48.0;
                            left += first;
                        }
                    }

                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"CUTLAB {opening} | {name} | {level:F0} | {called} of {bursts} | {(called == 0 ? 0 : cutMs / called):F1} | {(called == 0 ? 0 : left / called):F2} | {shaped}"));
                }
            }
        }
    }

    /// <summary>A burst of <paramref name="format"/> with its start treated as <paramref name="kind"/> says, in white noise at <paramref name="levelDb"/> a carrier.</summary>
    internal static (float[] Capture, int Start, byte[] Bits) Make(int format, int seed, double levelDb, Start kind, double amount)
    {
        TestBurst burst = SuddenBench.Burst(format, 2, 700_000 + seed, 8, 16);
        const int pad = 9600;
        var s = new float[burst.Audio.Length + (2 * pad)];
        burst.Audio.CopyTo(s, pad);
        int start = burst.Lead + pad;
        var rng = new Random(600_000 + seed);
        double sigma = SuddenBench.Sigma(format, levelDb);
        switch (kind)
        {
            case Start.Cut:
            case Start.CutWithHiss:
                int lost = (int)(amount * 48);
                Array.Clear(s, 0, start + lost);
                if (kind == Start.CutWithHiss)
                {
                    double hiss = BurstRenderer.RmsFull * Math.Pow(10, (StandardFormats.Describe(format).DriveDb + 10) / 20);
                    for (int i = 0; i < start + lost; i++)
                    {
                        s[i] = (float)(hiss * Gauss(rng));
                    }
                }

                break;
            case Start.Attack:
                for (int k = 0; k < OpeningAttackTests.ReadingAttackDb.Length; k++)
                {
                    Scale(s, start + (k * BurstRenderer.SymbolSamples), BurstRenderer.SymbolSamples, OpeningAttackTests.ReadingAttackDb[k]);
                }

                break;
            case Start.Fade:
                Scale(s, start, 2880, -amount);
                break;
            case Start.Collision:
                TestBurst other = SuddenBench.Burst(format, 3, 500_000 + seed, 8, 16);
                for (int i = 0; i < 2880; i++)
                {
                    // the other burst's payload, well inside it, over this one's first 60 ms
                    s[start + i] += other.Audio[other.Lead + (5 * BurstRenderer.SymbolSamples) + i];
                }

                break;
            case Start.Ringing:
                UnlikeRadioCase.ReadingCurve.Build().Process(s);
                break;
            case Start.Flutter:
                // the direct path and one reflection whose phase turns at 3.17 Hz, from a phase of its own for each burst
                double phase = rng.NextDouble() * 2 * Math.PI;
                for (int i = 0; i < s.Length; i++)
                {
                    double th = phase + (2 * Math.PI * 3.17 * i / 48000.0);
                    double re = 1 + (amount * Math.Cos(th));
                    double im = amount * Math.Sin(th);
                    s[i] = (float)(s[i] * Math.Sqrt((re * re) + (im * im)));
                }

                break;
            case Start.Echo:
                var direct = (float[])s.Clone();
                for (int i = 0; i < s.Length; i++)
                {
                    int delay = (int)(48 * (0.3 + (1.2 * i / s.Length)));
                    if (i - delay >= 0)
                    {
                        s[i] += (float)(amount * direct[i - delay]);
                    }
                }

                break;
        }

        for (int i = 0; i < s.Length; i++)
        {
            s[i] += (float)(sigma * Gauss(rng));
        }

        var bits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(burst.Header, bits);
        return (s, start, bits);
    }

    private static void Scale(float[] s, int from, int count, double db)
    {
        double g = Math.Pow(10, db / 20);
        for (int i = from; i < from + count && i < s.Length; i++)
        {
            s[i] = (float)(s[i] * g);
        }
    }

    private static double Gauss(Random rng)
    {
        double u = 1.0 - rng.NextDouble();
        double v = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
    }
}
