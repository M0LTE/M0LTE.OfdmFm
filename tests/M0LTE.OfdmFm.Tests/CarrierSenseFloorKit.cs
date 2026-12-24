using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>A carrier at the scripted receiver: while it is on, the hiss is replaced by the receiver's quieted noise and whatever the carrier carries.</summary>
/// <param name="Start">Its first sample (a multiple of <see cref="ScriptedReceiver.Block"/>).</param>
/// <param name="End">The sample after its last.</param>
/// <param name="DepthDb">How far the top of the audio band falls below the hiss while it is on, dB. The bench's radios quiet by 30 to 47 dB; a weak carrier by far less.</param>
/// <param name="Carried">The audio on the carrier, by sample index, or null for a bare carrier.</param>
/// <param name="FmShaped">True: the quieted noise rises with frequency, as an FM receiver's does above threshold. False: it keeps the hiss's own shape, as a weak carrier's partial quieting does.</param>
/// <param name="FadeDbPerSecond">Above zero, the quieting deepens from nothing at this rate until it reaches <paramref name="DepthDb"/>: a carrier that comes up slowly.</param>
internal sealed record ScriptedCarrier(long Start, long End, double DepthDb, Func<long, double>? Carried = null, bool FmShaped = true, double FadeDbPerSecond = 0);

/// <summary>
/// The audio of one FM receiver, made a block at a time from a script (M0LTE.OfdmFm#169): hiss with no carrier, quieted noise and the carried audio under each carrier, the receiver's hiss level and the receive gain
/// stepping when the script says, and a squelch that gives digital silence between carriers with a short tail of hiss as each one drops. Everything is seeded and on the sample clock.
/// </summary>
internal sealed class ScriptedReceiver
{
    public const int Block = 480;
    public const long Second = 48000;

    /// <summary>The bench's open receivers: about -21 dBFS rms hiss.</summary>
    public const double BenchHiss = 0.092;

    private static readonly Lazy<(double Hiss, double Fm)> s_band = new(Calibrate);

    private readonly OpenReceiverNoise _hiss;
    private readonly FmNoise _fm;
    private readonly Filter _fmFilter = new(9000);
    private readonly Random _card;
    private readonly float[] _scratch = new float[Block];

    public ScriptedReceiver(int seed)
    {
        _hiss = new OpenReceiverNoise((seed * 31) + 1, 9000, Block);
        _fm = new FmNoise((seed * 17) + 3, 1.0);
        _card = new Random((seed * 13) + 9);
    }

    /// <summary>The receiver's hiss, root mean square, from each time on. Before the first entry: <see cref="BenchHiss"/>.</summary>
    public List<(long At, double Rms)> HissSteps { get; } = [];

    /// <summary>The receive gain (the sound card's level) from each time on: it scales everything. Before the first entry: 1.</summary>
    public List<(long At, double Gain)> GainSteps { get; } = [];

    /// <summary>Whether the squelch is closed from each time on. Before the first entry: open.</summary>
    public List<(long At, bool Closed)> SquelchSteps { get; } = [];

    public List<ScriptedCarrier> Carriers { get; } = [];

    /// <summary>Audio that is there whatever the carrier does (hum picked up in the audio lead), by sample index, before the gain.</summary>
    public Func<long, double>? Added { get; set; }

    /// <summary>The hiss a closed squelch lets through as a carrier drops, samples: 150 ms.</summary>
    public long SquelchTail { get; set; } = 7200;

    /// <summary>The sound card's own noise, white, root mean square, whatever the receiver does and whatever the gain: what is left behind a closed squelch. None by default.</summary>
    public double CardNoise { get; set; }

    /// <summary>A constant the sound card adds to every sample, whatever the receiver does. None by default.</summary>
    public double CardOffset { get; set; }

    /// <summary>Stretches the host's sound system fills with zeros without telling the station it dropped audio.</summary>
    public List<(long Start, long End)> Zeros { get; } = [];

    public double HissAt(long at) => Last(HissSteps, at, BenchHiss);

    public double GainAt(long at) => Last(GainSteps, at, 1.0);

    public bool SquelchedAt(long at) => Last(SquelchSteps, at, false);

    public ScriptedCarrier? CarrierAt(long at)
    {
        foreach (ScriptedCarrier c in Carriers)
        {
            if (at >= c.Start && at < c.End)
            {
                return c;
            }
        }

        return null;
    }

    /// <summary>How far the carrier on at <paramref name="at"/> quiets the hiss, dB, or 0 with none.</summary>
    public double DepthAt(long at) =>
        CarrierAt(at) is { } c ? (c.FadeDbPerSecond > 0 ? Math.Min(c.DepthDb, c.FadeDbPerSecond * (at - c.Start) / Second) : c.DepthDb) : 0;

    /// <summary>The level the top of the band reads on this receiver's hiss at <paramref name="at"/>, dBFS: what a right floor is. Negative infinity while the squelch is closed.</summary>
    public double TrueFloorDb(long at)
    {
        if (SquelchedAt(at))
        {
            return double.NegativeInfinity;
        }

        double rms = HissAt(at) * GainAt(at);
        return 10 * Math.Log10(s_band.Value.Hiss * rms * rms);
    }

    private static T Last<T>(List<(long At, T Value)> steps, long at, T first)
    {
        T value = first;
        foreach ((long when, T v) in steps)
        {
            if (when <= at)
            {
                value = v;
            }
        }

        return value;
    }

    /// <summary>Fills <paramref name="block"/> with the receiver's audio from sample <paramref name="at"/>. Calls must follow one another; script times are multiples of <see cref="Block"/>.</summary>
    public void Fill(Span<float> block, long at)
    {
        block.Clear();
        double hiss = HissAt(at);
        double gain = GainAt(at);
        bool squelched = SquelchedAt(at);
        ScriptedCarrier? carrier = CarrierAt(at);
        Span<float> scratch = _scratch.AsSpan(0, block.Length);

        // Both generators run every block, used or not, so that a script's noise does not depend on where its carriers are.
        scratch.Clear();
        _fm.AddTo(scratch);
        _fmFilter.Process(scratch);
        if (carrier is { } c)
        {
            double depth = c.FadeDbPerSecond > 0 ? Math.Min(c.DepthDb, c.FadeDbPerSecond * (at - c.Start) / Second) : c.DepthDb;
            double bandRms = hiss * Math.Pow(10, -depth / 20);
            if (c.FmShaped)
            {
                double scale = bandRms * Math.Sqrt(s_band.Value.Hiss / s_band.Value.Fm);
                for (int i = 0; i < block.Length; i++)
                {
                    block[i] = (float)(scratch[i] * scale);
                }

                _hiss.AddTo(scratch, 0);
            }
            else
            {
                _hiss.AddTo(block, bandRms);
            }

            if (c.Carried is { } carried)
            {
                for (int i = 0; i < block.Length; i++)
                {
                    block[i] += (float)carried(at + i);
                }
            }
        }
        else
        {
            bool tail = false;
            if (squelched)
            {
                foreach (ScriptedCarrier ended in Carriers)
                {
                    if (at >= ended.End && at < ended.End + SquelchTail)
                    {
                        tail = true;
                    }
                }
            }

            _hiss.AddTo(block, squelched && !tail ? 0 : hiss);
        }

        if (Added is { } added)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] += (float)added(at + i);
            }
        }

        if (gain != 1.0)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] = (float)(block[i] * gain);
            }
        }

        if (CardNoise > 0)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] += (float)(CardNoise * Math.Sqrt(-2 * Math.Log(1 - _card.NextDouble())) * Math.Cos(2 * Math.PI * _card.NextDouble()));
            }
        }

        if (CardOffset != 0)
        {
            for (int i = 0; i < block.Length; i++)
            {
                block[i] += (float)CardOffset;
            }
        }

        foreach ((long start, long end) in Zeros)
        {
            if (at >= start && at < end)
            {
                block.Clear();
            }
        }
    }

    /// <summary>What the station's band reads, as a power, for each noise shape at a root mean square of 1: measured once with a station's own filter.</summary>
    private static (double Hiss, double Fm) Calibrate()
    {
        static double Measure(Action<float[]> fill)
        {
            var station = new Station(new Random(1), runJobsInline: true) { CarrierSenseEnabled = true };
            var block = new float[Block];
            double sum = 0;
            int count = 0;
            for (int k = 0; k < 4000; k++)
            {
                Array.Clear(block);
                fill(block);
                station.Push(block);
                if (k >= 100)
                {
                    sum += Math.Pow(10, station.CarrierSenseBandDb / 10);
                    count++;
                }
            }

            return sum / count;
        }

        var hiss = new OpenReceiverNoise(12345, 9000, Block);
        var fm = new FmNoise(54321, 1.0);
        var fmFilter = new Filter(9000);

        // The station's band is measured at 0.01 so that nothing clips or reads as anything but noise; the figure is scaled back to a root mean square of 1.
        double h = Measure(b => hiss.AddTo(b, 0.01)) / 1e-4;
        double f = Measure(b =>
        {
            fm.AddTo(b);
            fmFilter.Process(b);
            for (int i = 0; i < b.Length; i++)
            {
                b[i] *= 0.01f;
            }
        }) / 1e-4;
        return (h, f);
    }
}

/// <summary>Signals a carrier may carry, by sample index. Each is made once for a run and seeded.</summary>
internal static class ScriptedSignals
{
    public static Func<long, double> Tone(double hz, double amp) => i => amp * Math.Sin(2 * Math.PI * hz * i / 48000.0);

    public static Func<long, double> Sum(params Func<long, double>[] parts) => i =>
    {
        double y = 0;
        foreach (Func<long, double> p in parts)
        {
            y += p(i);
        }

        return y;
    };

    public static Func<long, double> From(double[] samples) => i => samples[(int)(i % samples.Length)];

    /// <summary>1200 baud AFSK, Bell 202 tones, random bits.</summary>
    public static double[] Afsk(int seed, int length, double amp)
    {
        var r = new Random(seed);
        var x = new double[length];
        double phase = 0;
        bool mark = true;
        for (int i = 0; i < length; i++)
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

    /// <summary>9600 baud data as a receiver's discriminator gives it: random two-level symbols through a 4.8 kHz low-pass.</summary>
    public static double[] Nrz(int seed, int length, double amp)
    {
        var r = new Random(seed);
        var x = new float[length];
        float v = 1;
        for (int i = 0; i < length; i++)
        {
            if (i % 5 == 0)
            {
                v = r.Next(2) == 0 ? 1 : -1;
            }

            x[i] = v;
        }

        new Filter(4800).Process(x);
        var y = new double[length];
        for (int i = 0; i < length; i++)
        {
            y[i] = amp * x[i];
        }

        return y;
    }

    /// <summary>Morse at 800 Hz, random dits and dahs with shaped edges.</summary>
    public static double[] Morse(int seed, int length, double amp)
    {
        var r = new Random(seed);
        var x = new double[length];
        const int dit = 2880;
        int i = 0;
        while (i < length)
        {
            int on = (r.Next(2) == 0 ? 1 : 3) * dit;
            for (int k = 0; k < on && i + k < length; k++)
            {
                x[i + k] = amp * Math.Sin(2 * Math.PI * 800 * (i + k) / 48000.0) * Math.Min(1, Math.Min(k, on - k) / 240.0);
            }

            i += on + ((r.Next(4) == 0 ? 3 : 1) * dit);
        }

        return x;
    }

    /// <summary>Speech-like: a gliding pitch's harmonics through two moving resonances, in syllables with gaps, plus hissy consonants.</summary>
    public static double[] Voice(int seed, int length, double amp)
    {
        var r = new Random(seed);
        var x = new double[length];
        int i = 0;
        double phase = 0;
        while (i < length)
        {
            int d = r.Next(5000, 16000);
            double f0 = 95 + (r.NextDouble() * 70);
            double glide = (r.NextDouble() - 0.5) * 30;
            double f1 = 300 + (r.NextDouble() * 500);
            double f2 = 900 + (r.NextDouble() * 1400);
            bool voiced = r.Next(5) != 0;
            for (int k = 0; k < d && i + k < length; k++)
            {
                double env = Math.Sin(Math.PI * k / d);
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

                x[i + k] = amp * env * y;
            }

            i += d + r.Next(1000, 9000);
        }

        return x;
    }
}

/// <summary>
/// One station on a <see cref="ScriptedReceiver"/>, with a stand-in audio layer that keys each request at the first block boundary at or after its earliest sample and mutes the receiver while it is keyed. It records
/// what the carrier sense did against the script's own truth.
/// </summary>
internal sealed class FloorRun
{
    private const int Block = ScriptedReceiver.Block;
    private readonly float[] _block = new float[Block];
    private readonly SortedDictionary<long, TransmitRequestEvent> _pending = [];
    private readonly List<long> _unpaired = [];
    private long _transmittingId = -1;
    private long _transmitEnd;
    private int _sendNext;
    private int _dropNext;
    private int _tag;

    public FloorRun(int seed, ScriptedReceiver receiver)
    {
        Receiver = receiver;
        Station = new Station(1, new Random((seed * 10) + 1), runJobsInline: true).WithIdentity("M0AAA");
        Station.IdentificationSuspended = true;
        Station.Locate(LinkAddress.FromAscii("S2"), 2);
        Station.TransmitRequest += r => _pending[r.Id] = r;
        Station.WithdrawRequest += w => _pending.Remove(w.Id);
        Station.ChannelBusy += e => BusyChanges.Add((Station.SampleCount, e.Busy));
    }

    public Station Station { get; }

    public ScriptedReceiver Receiver { get; }

    /// <summary>When the host asks to send a 20-byte datagram, in order.</summary>
    public List<long> Sends { get; } = [];

    /// <summary>Audio the audio layer drops (<see cref="Station.Skip"/>): where and how many samples, in order.</summary>
    public List<(long At, int Count)> Drops { get; } = [];

    public SendPriority Priority { get; set; } = SendPriority.Ordinary;

    /// <summary>The radio hears nothing for this long after the station unkeys, samples.</summary>
    public int DeafSamples { get; set; }

    public List<(long At, bool Busy)> BusyChanges { get; } = [];

    public List<(long Start, long End)> Transmissions { get; } = [];

    /// <summary>For each datagram that went: when it was asked for and when the transmission carrying it began.</summary>
    public List<(long Asked, long Started)> Sent { get; } = [];

    /// <summary>Called after every block, with the clock.</summary>
    public Action<long>? Tick { get; set; }

    /// <summary>Blocks at whose end the station's sense read a carrier (the band quiet).</summary>
    public long QuietBlocks { get; set; }

    public long Clock => Station.SampleCount;

    public int Unsent => _unpaired.Count;

    public void Run(long until)
    {
        long deafUntil = long.MinValue;
        while (Clock < until)
        {
            long now = Clock;
            if (_transmittingId >= 0 && now >= _transmitEnd)
            {
                Station.TransmitEnded(_transmittingId, now);
                Transmissions[^1] = (Transmissions[^1].Start, now);
                _transmittingId = -1;
                deafUntil = now + DeafSamples;
            }

            while (_sendNext < Sends.Count && Sends[_sendNext] <= now)
            {
                _sendNext++;
                if (Station.Send(TestBurst.Datagram(1, 20), LinkAddress.FromAscii("S2"), LinkAddress.FromAscii("S1"), LinkProtocol.NoLayer3, new HostTag(++_tag), priority: Priority) == SendResult.Accepted)
                {
                    _unpaired.Add(now);
                }
            }

            if (_transmittingId < 0 && _pending.Count > 0)
            {
                KeyValuePair<long, TransmitRequestEvent> first = _pending.First();
                if (now >= first.Value.EarliestSample)
                {
                    _pending.Remove(first.Key);
                    _transmittingId = first.Key;
                    _transmitEnd = now + (((first.Value.Samples.Length + Block - 1) / Block) * Block);
                    Station.TransmitStarted(first.Key, now);
                    Transmissions.Add((now, _transmitEnd));
                    foreach (long asked in _unpaired)
                    {
                        Sent.Add((asked, now));
                    }

                    _unpaired.Clear();
                }
            }

            if (_dropNext < Drops.Count && Drops[_dropNext].At <= now)
            {
                // The receiver's audio goes on while the audio layer drops it: the generators are stepped, and the station is told only the count.
                int count = Drops[_dropNext++].Count;
                for (int done = 0; done < count; done += Block)
                {
                    Receiver.Fill(_block, now + done);
                }

                Station.Skip(count);
                QuietBlocks += Station.CarrierSenseQuiet ? 1 : 0;
                Tick?.Invoke(Clock);
                continue;
            }

            Receiver.Fill(_block, now);
            if (_transmittingId >= 0 || now < deafUntil)
            {
                Array.Clear(_block);
            }

            Station.Push(_block);
            QuietBlocks += Station.CarrierSenseQuiet ? 1 : 0;
            Tick?.Invoke(Clock);
        }
    }
}
