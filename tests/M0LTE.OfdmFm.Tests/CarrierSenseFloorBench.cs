using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>One noise shape of the standing set: a name, how long it runs, and the script that builds the receiver's audio and the host's sends for a seed.</summary>
internal sealed record FloorCase(string Name, int Seconds, Action<FloorRun, int> Build);

/// <summary>
/// What one run of a <see cref="FloorCase"/> measured. Times are seconds; shares are of the time after the first 15 s. "No floor" is the share of the time the receiver was giving hiss (its squelch open) in which the
/// sense was not trusted, leaving out the station's own transmissions and the 0.7 s after each. The error is the floor less the level the receiver's hiss truly reads, whenever there is a floor. "Settles" is how long
/// after the script's last level step the floor came within 1 dB of the truth and stayed there to the end. A deep carrier is one that quiets the hiss by 20 dB or more at that moment, which is what the sense is
/// meant to hear; "clear under" is the share of such time the channel read clear, leaving out the station's own transmissions.
/// </summary>
internal sealed record FloorFigures(
    double NoFloorShare,
    double ErrorMedianDb,
    double ErrorWorstDb,
    double SettleSeconds,
    double ReadyWhileSquelchedShare,
    double BusyShare,
    double FalseBusyShare,
    double LongestFalseBusy,
    double MissedBusyShare,
    double MissedDeepShare,
    int Sends,
    int Unsent,
    double SendMedian,
    double SendLongest,
    int Transmissions,
    int OverCarrier,
    int OverDeepCarrier,
    int Changes);

/// <summary>
/// The standing set of noise shapes for the carrier sense's hiss floor (M0LTE.OfdmFm#169), eight seeds each, against the script's own truth: how far the floor is from the receiver's hiss and for how long there is none,
/// how much of the time the channel reads busy with nothing on it and clear with a carrier on it, how long a datagram waits, and how many transmissions began over a carrier. Gated (SM_FLOOR_BENCH=1): minutes of audio a case.
/// SM_FLOOR_CASES picks cases by a part of their name; SM_FLOOR_PART="0/3" runs every third case from the first, so that the set can be split across processes; SM_FLOOR_THREADS sets how many seeds run at once.
/// </summary>
public class CarrierSenseFloorBench
{
    private const long Second = ScriptedReceiver.Second;

    private static long S(double seconds) => (long)Math.Round(seconds * Second / ScriptedReceiver.Block) * ScriptedReceiver.Block;

    /// <summary>The host asks to send every 9 to 15 s from 8 s, at times drawn from the seed.</summary>
    private static void SendsEvery(FloorRun run, int seed, int seconds, double from = 8, double least = 9, double spread = 6)
    {
        var r = new Random((seed * 977) + 5);
        for (double t = from; t < seconds - 10; t += least + (spread * r.NextDouble()))
        {
            run.Sends.Add(S(t));
        }
    }

    /// <summary>Carriers in spells of about <paramref name="on"/> s with gaps of about <paramref name="off"/> s (each 0.7 to 1.3 times), from <paramref name="from"/> s.</summary>
    private static void Spells(FloorRun run, int seed, int seconds, double from, double on, double off, double depthDb, Func<long, double>? carried = null, bool fmShaped = true, double until = double.MaxValue)
    {
        var r = new Random((seed * 101) + 7);
        double t = from;
        while (t < Math.Min(seconds, until))
        {
            double length = on * (0.7 + (0.6 * r.NextDouble()));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(Math.Min(t + length, seconds)), depthDb, carried, fmShaped));
            t += length + (off * (0.7 + (0.6 * r.NextDouble())));
        }
    }

    private static FloorCase Step(double db) => new($"level steps {db:+0;-0} dB at 60 s", 180, (run, seed) =>
    {
        run.Receiver.GainSteps.Add((S(60), Math.Pow(10, db / 20)));
        SendsEvery(run, seed, 180);
    });

    private static FloorCase FadeIn(double rate) => new(string.Create(CultureInfo.InvariantCulture, $"bare carrier comes up at {rate:0.##} dB/s to 40 dB, 20 s at full depth"), 240, (run, seed) =>
    {
        // Three carriers, each fading in and then staying 20 s at its full 40 dB, with 30 s of hiss between.
        double ramp = 40 / rate;
        double t = 30;
        while (t + ramp + 20 < 235)
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(t + ramp + 20), 40, null, FmShaped: false, FadeDbPerSecond: rate));
            t += ramp + 20 + 30;
        }

        SendsEvery(run, seed, 240);
    });

    private static FloorCase Deepening(double weak, double depth, double seconds) => new(string.Create(CultureInfo.InvariantCulture, $"weak carrier, 12 dB for {weak} s, deepening to {depth} dB for {seconds} s"), (int)(2 * (weak + seconds + 30)) + 30, (run, seed) =>
    {
        for (int k = 0; k < 2; k++)
        {
            double t = 30 + (k * (weak + seconds + 30));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(t + weak), 12, null, FmShaped: false));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t + weak), S(t + weak + seconds), depth, null, FmShaped: false));
        }

        SendsEvery(run, seed, (int)(2 * (weak + seconds + 30)) + 30);
    });

    private static FloorCase Birdie(double db) => new($"a steady 12 kHz tone, {db} dB over the band's hiss, 60 to 90 s", 240, (run, seed) =>
    {
        double hiss = Math.Pow(10, (run.Receiver.TrueFloorDb(0) + db) / 20) * Math.Sqrt(2);
        run.Receiver.Added = i => i >= S(60) && i < S(90) ? hiss * Math.Sin(2 * Math.PI * 12000 * i / 48000.0) : 0;
        SendsEvery(run, seed, 240);
    });

    private static FloorCase HotStep(double db) => new($"receiver 12 dB hot, level steps {db} dB at 60 s", 240, (run, seed) =>
    {
        run.Receiver.GainSteps.Add((0, 4.0));
        run.Receiver.GainSteps.Add((S(60), 4.0 * Math.Pow(10, db / 20)));
        SendsEvery(run, seed, 240);
    });

    private static void LongSilences(FloorRun run, int seed, double every)
    {
        Func<long, double> afsk = ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4));
        run.Receiver.SquelchSteps.Add((S(30), true));
        for (double t = 30 + every; t + 4 < 600; t += every)
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(t + 4), 40, afsk));
        }

        SendsEvery(run, seed, 600);
    }

    private static void Overs(FloorRun run, int seed, double on, double gap, Func<long, double>? carried)
    {
        for (double t = 20; t < 600; t += on + gap)
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(Math.Min(t + on, 600)), 40, carried));
        }

        SendsEvery(run, seed, 600);
    }

    /// <summary>The same script with nothing sent: what the sense hears when the station's own transmissions do not get in its way.</summary>
    private static FloorCase Listening(FloorCase c) => new(c.Name + ", nothing sent", c.Seconds, (run, seed) =>
    {
        c.Build(run, seed);
        run.Sends.Clear();
    });

    private static FloorCase[]? s_cases;

    internal static FloorCase[] Cases => s_cases ??= Build();

    private static FloorCase[] Build()
    {
        var cases = new List<FloorCase>();
        foreach (FloorCase c in Scripts)
        {
            cases.Add(c);
            if (c.Name.Contains("carrier", StringComparison.Ordinal) || c.Name.Contains("packets", StringComparison.Ordinal) || c.Name.Contains("voice", StringComparison.Ordinal) || c.Name.Contains("Morse", StringComparison.Ordinal) || c.Name.Contains("1750", StringComparison.Ordinal) || c.Name.Contains("AFSK", StringComparison.Ordinal))
            {
                cases.Add(Listening(c));
            }
        }

        return [.. cases];
    }

    private static readonly FloorCase[] Scripts =
    [
        new("hiss", 240, (run, seed) => SendsEvery(run, seed, 240)),
        new("hiss, nothing sent, 10 min", 600, (_, _) => { }),
        Step(-3), Step(-6), Step(-12), Step(+3), Step(+6), Step(+12),
        new("level steps -18 dB at 60 s", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((S(60), Math.Pow(10, -18 / 20.0)));
            SendsEvery(run, seed, 240);
        }),
        new("level steps -24 dB at 60 s", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((S(60), Math.Pow(10, -24 / 20.0)));
            SendsEvery(run, seed, 240);
        }),
        new("level down 3 dB every 4 s, four times, from 60 s", 180, (run, seed) =>
        {
            for (int k = 1; k <= 4; k++)
            {
                run.Receiver.GainSteps.Add((S(56 + (4 * k)), Math.Pow(10, -3.0 * k / 20)));
            }

            SendsEvery(run, seed, 180);
        }),
        new("level steps -6 dB at 60 s while sending every 3 s", 180, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((S(60), 0.5));
            SendsEvery(run, seed, 180, from: 8, least: 3, spread: 0.5);
        }),
        new("a send at once, carrier until 4 s", 120, (run, seed) =>
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(0, S(4), 40));
            run.Sends.Add(0);
            SendsEvery(run, seed, 120, from: 30);
        }),
        new("audio dropped at 1 s", 120, (run, seed) =>
        {
            run.Drops.Add((S(1), 4800));
            SendsEvery(run, seed, 120, from: 30);
        }),
        new("squelch closed, a send at once, squelch opens at 20 s", 120, (run, seed) =>
        {
            run.Receiver.SquelchSteps.Add((0, true));
            run.Receiver.SquelchSteps.Add((S(20), false));
            run.Sends.Add(0);
            SendsEvery(run, seed, 120, from: 40);
        }),
        new("bare carrier 3 s on, 3 s off, 40 dB", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 3, 3, 40);
            SendsEvery(run, seed, 240);
        }),
        new("bare carriers back to back for 3 min, 10 s on, 0.06 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 10, 0.06, 40, until: 200);
            SendsEvery(run, seed, 240);
        }),
        new("busy for 2 min (AFSK, 4 s on, 0.4 s off), then hiss", 240, (run, seed) =>
        {
            Func<long, double> afsk = ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4));
            Spells(run, seed, 240, 20, 4, 0.4, 40, afsk, until: 140);
            SendsEvery(run, seed, 240);
        }),
        new("busy for 2 min (AFSK), level -6 dB at 80 s, then hiss", 240, (run, seed) =>
        {
            Func<long, double> afsk = ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4));
            Spells(run, seed, 240, 20, 4, 0.4, 40, afsk, until: 140);
            run.Receiver.GainSteps.Add((S(80), 0.5));
            SendsEvery(run, seed, 240);
        }),
        new("weak bare carrier, 10 dB, 3 s spells", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 3, 3, 10, null, fmShaped: false);
            SendsEvery(run, seed, 240);
        }),
        new("weak bare carrier, 12 dB for 20 s, then a 28 dB carrier 2 s later", 240, (run, seed) =>
        {
            for (double t = 30; t + 30 < 240; t += 50)
            {
                run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(t + 20), 12, null, FmShaped: false));
                run.Receiver.Carriers.Add(new ScriptedCarrier(S(t + 22), S(t + 27), 28, null, FmShaped: false));
            }

            SendsEvery(run, seed, 240);
        }),
        new("weak bare carrier, 12 dB for 20 s, deepening at once to 28 dB for 5 s", 240, (run, seed) =>
        {
            for (double t = 30; t + 30 < 240; t += 50)
            {
                run.Receiver.Carriers.Add(new ScriptedCarrier(S(t), S(t + 20), 12, null, FmShaped: false));
                run.Receiver.Carriers.Add(new ScriptedCarrier(S(t + 20), S(t + 25), 28, null, FmShaped: false));
            }

            SendsEvery(run, seed, 240);
        }),
        FadeIn(0.25), FadeIn(0.5), FadeIn(1), FadeIn(2), FadeIn(5), FadeIn(20),
        new("bare carrier for good from 60 s, 40 dB", 240, (run, seed) =>
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(60), S(240), 40));
            SendsEvery(run, seed, 240);
        }),
        new("hot receiver (+15 dB), carrier 25 dB for 100 s from 30 s, then hiss", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((0, 5.62));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(30), S(130), 25, null, FmShaped: false));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(160), S(165), 40));
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(200), S(205), 40));
            SendsEvery(run, seed, 240);
        }),
        new("1750 Hz bursts, 0.7 s every 6 s", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 0.7, 6, 40, ScriptedSignals.Tone(1750, 0.4));
            SendsEvery(run, seed, 240);
        }),
        new("CTCSS 88.5 Hz carriers, 6 s on, 6 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 6, 6, 40, ScriptedSignals.Tone(88.5, 0.08));
            SendsEvery(run, seed, 240);
        }),
        new("CTCSS 250.3 Hz on a weak carrier (12 dB), 20 s on, 10 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 20, 10, 12, ScriptedSignals.Tone(250.3, 0.08), fmShaped: false);
            SendsEvery(run, seed, 240);
        }),
        new("hum 50 to 450 Hz on the hiss, bare carriers 3 s on, 9 s off", 240, (run, seed) =>
        {
            run.Receiver.Added = i =>
            {
                double y = 0;
                for (int h = 1; h <= 9; h++)
                {
                    y += 0.03 / h * Math.Sin(2 * Math.PI * 50 * h * i / 48000.0);
                }

                return y;
            };
            Spells(run, seed, 240, 20, 3, 9, 40);
            SendsEvery(run, seed, 240);
        }),
        new("AFSK 1200 packets, 1.5 s on, 5 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("9600 packets, 1 s on, 5 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 1, 5, 40, ScriptedSignals.From(ScriptedSignals.Nrz(seed, 20 * 48000, 0.3)));
            SendsEvery(run, seed, 240);
        }),
        new("voice, 6 s on, 6 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 6, 6, 40, ScriptedSignals.From(ScriptedSignals.Voice(seed, 60 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("Morse 800 Hz, 8 s on, 8 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 8, 8, 40, ScriptedSignals.From(ScriptedSignals.Morse(seed, 60 * 48000, 0.3)));
            SendsEvery(run, seed, 240);
        }),
        new("squelched receiver: digital silence, AFSK packets with squelch tails", 240, (run, seed) =>
        {
            run.Receiver.SquelchSteps.Add((0, true));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("squelch closes at 60 s (hiss, then digital silence), AFSK packets", 240, (run, seed) =>
        {
            run.Receiver.SquelchSteps.Add((S(60), true));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("squelch closes at 60 s onto a sound card's own noise (-86 dBFS), AFSK packets", 240, (run, seed) =>
        {
            run.Receiver.CardNoise = 5e-5;
            run.Receiver.SquelchSteps.Add((S(60), true));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("squelch closes at 60 s onto a sound card's own noise (-86 dBFS), nothing on", 240, (run, seed) =>
        {
            run.Receiver.CardNoise = 5e-5;
            run.Receiver.SquelchSteps.Add((S(60), true));
            SendsEvery(run, seed, 240);
        }),
        new("squelch opens at 60 s (digital silence, then hiss), AFSK packets", 240, (run, seed) =>
        {
            run.Receiver.SquelchSteps.Add((0, true));
            run.Receiver.SquelchSteps.Add((S(60), false));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("hiss with 4 s of digital silence every 8 s", 240, (run, seed) =>
        {
            for (int t = 20; t < 240; t += 8)
            {
                run.Receiver.SquelchSteps.Add((S(t), true));
                run.Receiver.SquelchSteps.Add((S(t + 4), false));
            }

            run.Receiver.SquelchTail = 0;
            SendsEvery(run, seed, 240);
        }),
        new("squelch shut at 30 s, AFSK packets of 4 s, one every 30 s", 600, (run, seed) => LongSilences(run, seed, 30)),
        new("squelch shut at 30 s, AFSK packets of 4 s, one every 70 s", 600, (run, seed) => LongSilences(run, seed, 70)),
        new("squelch shut at 30 s, AFSK packets of 4 s, one every 120 s", 600, (run, seed) => LongSilences(run, seed, 120)),
        new("bare carrier, overs of 90 s with 3 s gaps", 600, (run, seed) => Overs(run, seed, 90, 3, null)),
        new("bare carrier, overs of 90 s with 8 s gaps", 600, (run, seed) => Overs(run, seed, 90, 8, null)),
        new("AFSK carrier, overs of 90 s with 3 s gaps", 600, (run, seed) => Overs(run, seed, 90, 3, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)))),
        Deepening(20, 20.5, 20), Deepening(20, 21, 20), Deepening(20, 24, 20), Deepening(100, 28, 20), Deepening(100, 40, 5),
        new("level steps -12 dB at 40 s, then 9 dB carriers, 6 s on, 6 s off", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((S(40), Math.Pow(10, -12 / 20.0)));
            Spells(run, seed, 240, 50, 6, 6, 9, fmShaped: false);
            SendsEvery(run, seed, 240);
        }),
        new("bare carrier 10 s on, 5 s off, 0.3 s of zeros in each second", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 10, 5, 40);
            for (int t = 20; t < 240; t++)
            {
                run.Receiver.Zeros.Add((S(t + 0.5), S(t + 0.8)));
            }

            SendsEvery(run, seed, 240);
        }),
        new("AFSK carrier 10 s on, 5 s off, one 2 s stretch of zeros in each", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 20, 10, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            foreach (ScriptedCarrier c in run.Receiver.Carriers)
            {
                run.Receiver.Zeros.Add((c.Start + S(3), c.Start + S(5)));
            }

            SendsEvery(run, seed, 240);
        }),
        new("squelch closes at 60 s and gives no tail of hiss, AFSK packets", 240, (run, seed) =>
        {
            run.Receiver.SquelchTail = 0;
            run.Receiver.SquelchSteps.Add((S(60), true));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("squelch closes at 60 s, sound card offset of two steps, AFSK packets", 240, (run, seed) =>
        {
            run.Receiver.CardOffset = 2 / 32768.0;
            run.Receiver.SquelchSteps.Add((S(60), true));
            Spells(run, seed, 240, 20, 1.5, 5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)));
            SendsEvery(run, seed, 240);
        }),
        new("level steps +6 dB during a 10 s carrier", 240, (run, seed) =>
        {
            run.Receiver.Carriers.Add(new ScriptedCarrier(S(60), S(70), 40));
            run.Receiver.GainSteps.Add((S(65), 2.0));
            SendsEvery(run, seed, 240);
        }),
        new("level up 22 dB for 8 s at 60 s and back", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((0, 0.7));
            run.Receiver.GainSteps.Add((S(60), 0.7 * Math.Pow(10, 22 / 20.0)));
            run.Receiver.GainSteps.Add((S(68), 0.7));
            SendsEvery(run, seed, 240);
        }),
        Birdie(15), Birdie(22),
        HotStep(-18), HotStep(-22),
        new("level up 20 dB at 40 s, then 22 dB carriers, 6 s on, 6 s off", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((S(40), 10.0));
            Spells(run, seed, 240, 60, 6, 6, 22, fmShaped: false);
            SendsEvery(run, seed, 240);
        }),
        new("receiver 15 dB hot, started under a 22 dB carrier of 30 s, then 6 s on, 6 s off", 240, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((0, 5.62));
            run.Receiver.Carriers.Add(new ScriptedCarrier(0, S(30), 22, null, FmShaped: false));
            Spells(run, seed, 240, 45, 6, 6, 22, fmShaped: false);
            SendsEvery(run, seed, 240);
        }),
        new("wide data shaped as the hiss is, carriers 8 s on, 8 s off, 0.2 s bare first", 240, (run, seed) =>
        {
            var wide = new float[12 * 48000];
            new OpenReceiverNoise((seed * 41) + 7, 9000, wide.Length).AddTo(wide, 0.25);
            Spells(run, seed, 240, 20, 8, 8, 40);
            for (int k = 0; k < run.Receiver.Carriers.Count; k++)
            {
                ScriptedCarrier c = run.Receiver.Carriers[k];
                run.Receiver.Carriers[k] = c with { Carried = i => i < c.Start + S(0.2) ? 0 : wide[(int)(i - c.Start)] };
            }

            SendsEvery(run, seed, 240);
        }),
        new("receiver 12 dB hot, level steps -12 dB at 40 s and again at 200 s", 360, (run, seed) =>
        {
            run.Receiver.GainSteps.Add((0, 4.0));
            run.Receiver.GainSteps.Add((S(40), 1.0));
            run.Receiver.GainSteps.Add((S(200), 0.25));
            SendsEvery(run, seed, 360);
        }),
        new("cold start in AFSK packets for 2 min, 1.5 s on, 0.5 s off", 240, (run, seed) =>
        {
            Spells(run, seed, 240, 0, 1.5, 0.5, 40, ScriptedSignals.From(ScriptedSignals.Afsk(seed, 20 * 48000, 0.4)), until: 120);
            SendsEvery(run, seed, 240);
        }),
    ];

    /// <summary>Runs one case on one seed and measures it against the script.</summary>
    internal static FloorFigures Measure(FloorCase floorCase, int seed)
    {
        var run = new FloorRun(seed, new ScriptedReceiver(seed));
        floorCase.Build(run, seed);
        ScriptedReceiver rx = run.Receiver;
        long end = floorCase.Seconds * Second;
        long from = 15 * Second;
        long lastStep = Math.Max(rx.GainSteps.Count > 0 ? rx.GainSteps[^1].At : 0, rx.HissSteps.Count > 0 ? rx.HissSteps[^1].At : 0);

        var errors = new List<double>();
        long open = 0, noFloor = 0, squelched = 0, readySquelched = 0;
        long busy = 0, clearTruth = 0, falseBusy = 0, carrierTruth = 0, missed = 0, total = 0, deepTruth = 0, missedDeep = 0;
        long falseRun = 0, falseLongest = 0;
        long settledAt = -1;
        run.Tick = now =>
        {
            long at = now - ScriptedReceiver.Block;
            if (at < from)
            {
                return;
            }

            total++;
            bool transmitting = run.Transmissions.Count > 0 && at >= run.Transmissions[^1].Start && at < run.Transmissions[^1].End;
            bool carrier = rx.CarrierAt(at) is not null;
            bool isBusy = run.Station.IsChannelBusy;
            double truth = rx.TrueFloorDb(at);
            bool ready = run.Station.CarrierSenseReady;
            if (double.IsNegativeInfinity(truth))
            {
                squelched++;
                readySquelched += ready ? 1 : 0;
            }
            else
            {
                // The station's own transmission, its mute and the half second the sense then waits are not counted as time without a floor: 0.7 s from the end.
                bool waiting = transmitting || (run.Transmissions.Count > 0 && at < run.Transmissions[^1].End + 33600);
                if (!waiting)
                {
                    open++;
                    noFloor += ready ? 0 : 1;
                }

                if (!double.IsNegativeInfinity(run.Station.CarrierSenseFloorDb))
                {
                    errors.Add(run.Station.CarrierSenseFloorDb - truth);
                }

                if (lastStep > 0 && at >= lastStep)
                {
                    if (Math.Abs(run.Station.CarrierSenseFloorDb - truth) <= 1.0)
                    {
                        if (settledAt < 0)
                        {
                            settledAt = at;
                        }
                    }
                    else
                    {
                        // It has to stay right, not pass through: the time given is when it last became right.
                        settledAt = -1;
                    }
                }
            }

            if (transmitting)
            {
                falseRun = 0;
                return;
            }

            busy += isBusy ? 1 : 0;
            if (carrier)
            {
                carrierTruth++;
                missed += isBusy ? 0 : 1;
                if (rx.DepthAt(at) >= 20)
                {
                    deepTruth++;
                    missedDeep += isBusy ? 0 : 1;
                }

                falseRun = 0;
            }
            else
            {
                clearTruth++;
                if (isBusy)
                {
                    falseBusy++;
                    falseRun++;
                    falseLongest = Math.Max(falseLongest, falseRun);
                }
                else
                {
                    falseRun = 0;
                }
            }
        };
        run.Run(end);

        errors.Sort();
        double median = errors.Count == 0 ? double.NaN : errors[errors.Count / 2];
        double worst = errors.Count == 0 ? double.NaN : Math.Abs(errors[0]) > Math.Abs(errors[^1]) ? errors[0] : errors[^1];
        var waits = run.Sent.Select(s => (s.Started - s.Asked) / (double)Second).OrderBy(x => x).ToList();
        int over = run.Transmissions.Count(t => rx.CarrierAt(t.Start) is not null);
        int overDeep = run.Transmissions.Count(t => rx.DepthAt(t.Start) >= 20);
        double block = ScriptedReceiver.Block / (double)Second;
        return new FloorFigures(
            open == 0 ? double.NaN : (double)noFloor / open,
            median,
            worst,
            lastStep == 0 ? double.NaN : settledAt < 0 ? double.PositiveInfinity : (settledAt - lastStep) / (double)Second,
            squelched == 0 ? double.NaN : (double)readySquelched / squelched,
            total == 0 ? 0 : (double)busy / total,
            clearTruth == 0 ? double.NaN : (double)falseBusy / clearTruth,
            falseLongest * block,
            carrierTruth == 0 ? double.NaN : (double)missed / carrierTruth,
            deepTruth == 0 ? double.NaN : (double)missedDeep / deepTruth,
            run.Sends.Count,
            run.Unsent,
            waits.Count == 0 ? double.NaN : waits[waits.Count / 2],
            waits.Count == 0 ? double.NaN : waits[^1],
            run.Transmissions.Count,
            over,
            overDeep,
            run.BusyChanges.Count);
    }

    private static string N(double value, string format = "0.0") =>
        double.IsNaN(value) ? "-" : double.IsPositiveInfinity(value) ? "never" : value.ToString(format, CultureInfo.InvariantCulture);

    private static string P(double share) => double.IsNaN(share) ? "-" : (share * 100).ToString("0.0", CultureInfo.InvariantCulture);

    [Fact]
    public void Standing_noise_shapes()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_FLOOR_BENCH") != "1", "set SM_FLOOR_BENCH=1: the standing noise shapes for the hiss floor, eight seeds, minutes of audio a case");
        string label = Environment.GetEnvironmentVariable("SM_FLOOR_LABEL") ?? "run";
        string? wanted = Environment.GetEnvironmentVariable("SM_FLOOR_CASES");
        int threads = int.TryParse(Environment.GetEnvironmentVariable("SM_FLOOR_THREADS"), out int t) ? t : 4;
        Hostile.Say("FLOOR label | case | seed | no floor % | floor error dB: median, worst | settles s after the last step | ready while squelched % | busy % | busy with nothing on % (longest s) | clear under a carrier %: any, deep | sends, unsent | wait s: median, longest | transmissions, of them begun over a carrier: any, deep | busy or clear changes");
        string[]? part = Environment.GetEnvironmentVariable("SM_FLOOR_PART")?.Split('/');
        for (int k = 0; k < Cases.Length; k++)
        {
            FloorCase c = Cases[k];
            if (part is [string which, string of] && k % int.Parse(of, CultureInfo.InvariantCulture) != int.Parse(which, CultureInfo.InvariantCulture))
            {
                continue;
            }

            if (wanted is { Length: > 0 } && !wanted.Split(',').Any(c.Name.Contains))
            {
                continue;
            }

            var figures = new FloorFigures[9];
            Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = threads }, seed => figures[seed] = Measure(c, seed));
            for (int seed = 1; seed <= 8; seed++)
            {
                FloorFigures f = figures[seed];
                Hostile.Say($"FLOOR {label} | {c.Name} | {seed} | {P(f.NoFloorShare)} | {N(f.ErrorMedianDb, "0.00")}, {N(f.ErrorWorstDb, "0.00")} | {N(f.SettleSeconds)} | {P(f.ReadyWhileSquelchedShare)} | {P(f.BusyShare)} | {P(f.FalseBusyShare)} ({N(f.LongestFalseBusy)}) | {P(f.MissedBusyShare)}, {P(f.MissedDeepShare)} | {f.Sends}, {f.Unsent} | {N(f.SendMedian, "0.00")}, {N(f.SendLongest, "0.00")} | {f.Transmissions}, {f.OverCarrier}, {f.OverDeepCarrier} | {f.Changes}");
            }

            FloorFigures[] all = figures.Skip(1).ToArray();
            static double Mean(IEnumerable<double> x)
            {
                var v = x.Where(y => !double.IsNaN(y)).ToList();
                return v.Count == 0 ? double.NaN : v.Average();
            }

            static double Most(IEnumerable<double> x)
            {
                var v = x.Where(y => !double.IsNaN(y)).ToList();
                return v.Count == 0 ? double.NaN : v.Max();
            }

            double worstError = all.Select(f => f.ErrorWorstDb).Where(e => !double.IsNaN(e)).DefaultIfEmpty(double.NaN).MaxBy(e => double.IsNaN(e) ? -1 : Math.Abs(e));
            Hostile.Say($"FLOORSUM {label} | {c.Name} | no floor {P(Mean(all.Select(f => f.NoFloorShare)))} % (most {P(Most(all.Select(f => f.NoFloorShare)))}) | error median {N(Mean(all.Select(f => f.ErrorMedianDb)), "0.00")} worst {N(worstError, "0.00")} dB | settles mean {N(Mean(all.Select(f => f.SettleSeconds)))} longest {N(Most(all.Select(f => f.SettleSeconds)))} s | ready while squelched {P(Mean(all.Select(f => f.ReadyWhileSquelchedShare)))} % | busy {P(Mean(all.Select(f => f.BusyShare)))} % | busy with nothing on {P(Mean(all.Select(f => f.FalseBusyShare)))} % (longest {N(Most(all.Select(f => f.LongestFalseBusy)))} s) | clear under a carrier {P(Mean(all.Select(f => f.MissedBusyShare)))} %, a deep one {P(Mean(all.Select(f => f.MissedDeepShare)))} % (most {P(Most(all.Select(f => f.MissedDeepShare)))}) | sends {all.Sum(f => f.Sends)}, unsent {all.Sum(f => f.Unsent)} | wait median {N(Mean(all.Select(f => f.SendMedian)), "0.00")} longest {N(Most(all.Select(f => f.SendLongest)), "0.00")} s | transmissions {all.Sum(f => f.Transmissions)}, over a carrier {all.Sum(f => f.OverCarrier)}, a deep one {all.Sum(f => f.OverDeepCarrier)} | busy or clear changes mean {N(all.Average(f => (double)f.Changes))} most {all.Max(f => f.Changes)}");
        }
    }
}
