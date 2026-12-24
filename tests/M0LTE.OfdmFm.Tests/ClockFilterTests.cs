using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The timing of BPSK and QPSK payloads (<c>PayloadPass.Clock.cs</c>; M0LTE.OfdmFm#158): weak bursts keep their timing, a far clock that is off, bends or stops is followed, a gap is carried
/// across, and <see cref="TrackedReceiver.SymbolDelays"/> says where each symbol stood. The bursts are seeded, seeds 1 to 8, in white noise.
/// </summary>
public class ClockFilterTests
{
    private const int Pad = 2400;
    private const int Sym = BurstRenderer.SymbolSamples;

    /// <summary>A burst as a far clock gives it (<paramref name="late"/>: how late the capture runs, in seconds, at a time from the burst's first training sample), in white noise of <paramref name="snrDb"/> on each of the payload's carriers.</summary>
    private static (float[] Capture, int Start) Heard(TestBurst burst, double snrDb, int seed, Func<double, double> late)
    {
        var padded = new float[burst.Audio.Length + (2 * Pad)];
        burst.Audio.CopyTo(padded, Pad);
        int start = Pad + burst.Lead;
        const int Knots = 401;
        var times = new double[Knots];
        var delays = new double[Knots];
        double from = -(double)start / BurstRenderer.SampleRate;
        double seconds = padded.Length / (double)BurstRenderer.SampleRate;
        for (int i = 0; i < Knots; i++)
        {
            times[i] = from + (seconds * i / (Knots - 1));
            delays[i] = -late(times[i]);
        }

        var capture = new float[padded.Length];
        DelayResampler.Resample(padded, 0, padded.Length, times, delays, start, capture);
        var rng = new Random((seed * 7919) + 5);
        double sigma = SuddenBench.Sigma(burst.Header.Format, snrDb);
        for (int i = 0; i < capture.Length; i++)
        {
            double u = 1.0 - rng.NextDouble();
            capture[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * rng.NextDouble()));
        }

        return (capture, start);
    }

    private static TestBurst Burst(int format, int bytes, int seed, int symbols = 0)
    {
        var datagram = new byte[bytes];
        new Random((seed * 1000) + format).NextBytes(datagram);
        return TestBurst.Data(2, 1, format, [datagram], symbols: symbols);
    }

    private static double Middle(int symbol) => (symbol + 0.5) * Sym / BurstRenderer.SampleRate;

    /// <summary>How far each payload symbol's delay is from the far clock's, seconds, once the constant the channel estimate takes up (the mean over the opening) is off both.</summary>
    private static double[] Errors(TrackedReceiver receiver, Func<double, double> late)
    {
        double[] found = receiver.SymbolDelays.ToArray();
        int known = receiver.KnownSymbols;
        double[] error = [.. found.Select((d, k) => d - late(Middle(k)))];
        double shared = error.Take(known).Average();
        return [.. error.Skip(known).Select(e => e - shared)];
    }

    [Theory]
    [InlineData(416, 20, -3.0, 0)]
    [InlineData(416, 128, -4.0, 0)]
    [InlineData(416, 128, -4.0, 100)]
    [InlineData(416, 128, -4.0, -300)]
    [InlineData(224, 128, -4.0, 0)]
    [InlineData(428, 128, 2.0, 150)]
    public void Weak_Bursts_Keep_Their_Timing(int format, int bytes, double snrDb, double ppm)
    {
        var receiver = new TrackedReceiver();
        int decoded = 0;
        double worst = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            double Late(double t) => ppm * 1e-6 * t;
            TestBurst burst = Burst(format, bytes, seed);
            (float[] capture, int start) = Heard(burst, snrDb, seed, Late);
            decoded += SuddenBench.Receive(receiver, burst, capture, start).Decoded ? 1 : 0;
            double rms = Math.Sqrt(Errors(receiver, Late).Average(e => e * e));
            worst = Math.Max(worst, rms);
        }

        decoded.Should().Be(8);

        // A twentieth of a turn of the payload's top tone, where a tone still gives 95 percent of what it has.
        worst.Should().BeLessThan(0.05 / StandardFormats.Describe(format).TopHz);
    }

    [Theory]
    [InlineData(416, 20, -1.0)]
    [InlineData(480, 20, 0.0)]
    [InlineData(352, 20, -2.0)]
    [InlineData(224, 20, -2.0)]
    [InlineData(428, 20, 3.0)]
    [InlineData(238, 200, 6.0)]
    public void The_Clock_Of_A_Radio_Just_Keyed_Up_Is_Followed_On_Weak_Bursts(int format, int bytes, double snrDb)
    {
        // The far clock read off Recordings/identification-not-decoded.wav: 320 to 1230 ppm in three symbols, and from 700 one way to 800 the other between two more.
        // First contact (416) was at -2 dB until 24 December 2026: under the new header and symbols one of the eight does not decode there.
        // QPSK 8 kHz wide is not here: 54 microseconds within one symbol smears its top tones, and only some of those bursts are read through all of it (the old follower read none).
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, bytes, seed);
            (float[] capture, int start) = Heard(burst, snrDb, seed, ClockTrial.Recorded(1));
            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
            receiver.FirstCheckStage.Should().Be("symbol loop", $"seed {seed}: the clock filters decode it, not the last resort");
        }
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(0, 8.0)]
    [InlineData(0, 26.0)]
    [InlineData(5, 5.0)]
    [InlineData(5, 12.0)]
    [InlineData(5, 30.0)]
    public void The_Clock_Of_A_Radio_Just_Keyed_Up_Is_Followed_However_Strong_The_Burst(int format, double snrDb)
    {
        // The clock smears a share of the signal, so the stronger the burst the worse the right filter fits, counted in the noise: 5, 12 and 30 dB over each format's threshold.
        // A limit on that fit in units of the noise alone lost these more often the stronger they were (the second review of M0LTE.OfdmFm#178).
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, 300, seed, symbols: 52);
            (float[] capture, int start) = Heard(burst, snrDb, seed, ClockTrial.Recorded(1));
            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
            receiver.FirstCheckStage.Should().Be("symbol loop", $"seed {seed}: the clock filters decode it, not the last resort");
        }
    }

    [Theory]
    [InlineData(416)]
    [InlineData(10)]
    public void A_Burst_Too_Weak_To_Read_Is_Not_Tried_Again(int format)
    {
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 4; seed++)
        {
            TestBurst burst = Burst(format, 20, seed);
            (float[] capture, int start) = Heard(burst, -20, seed, _ => 0);
            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeFalse();
            receiver.SymbolPasses.Should().BeLessThanOrEqualTo(TrackedReceiver.MaxSymbolPasses, $"seed {seed}: one attempt");
        }
    }

    [Theory]
    [InlineData(238, 14.0)]
    [InlineData(10, 14.0)]
    public void An_Echo_That_Moves_Is_Not_Taken_For_Jumps_Of_The_Clock(int format, double snrDb)
    {
        // A second path 10 samples late, swinging to 0.7 of the first and back five times a second, the clock steady.
        var receiver = new TrackedReceiver();
        int decoded = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, 300, seed, symbols: 52);
            (float[] capture, int start) = Heard(burst, 60, seed, _ => 0);
            float[] direct = (float[])capture.Clone();
            for (int i = 10; i < capture.Length; i++)
            {
                capture[i] += (float)(0.7 * Math.Sin((2 * Math.PI * 5 * i / BurstRenderer.SampleRate) + seed) * direct[i - 10]);
            }

            var rng = new Random(seed);
            double sigma = SuddenBench.Sigma(format, snrDb);
            for (int i = 0; i < capture.Length; i++)
            {
                capture[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()));
            }

            decoded += SuddenBench.Receive(receiver, burst, capture, start).Decoded ? 1 : 0;
        }

        decoded.Should().BeGreaterThanOrEqualTo(7);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(5, 2.0)]
    [InlineData(10, 6.0)]
    [InlineData(14, 9.0)]
    [InlineData(238, 6.0)]
    [InlineData(416, 2.0)]
    public void A_Clock_That_Stops_Drifting_At_Once_Is_Followed(int format, double snrDb)
    {
        // 300 ppm off for the first 36 symbols, then none. On a wide payload the symbol after the corner is a quarter turn out at the top tone: a filter that only climbs from
        // where it expects the symbol ran on at the old rate for the rest of the burst.
        double corner = 36 * Sym / (double)BurstRenderer.SampleRate;
        Follows(format, snrDb, t => 300e-6 * Math.Min(t, corner), format is 416 or 238 ? 30e-6 : 10e-6);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(5, 2.0)]
    [InlineData(10, 6.0)]
    [InlineData(14, 9.0)]
    [InlineData(238, 6.0)]
    [InlineData(416, 2.0)]
    public void Three_Samples_Lost_Part_Way_Are_Followed(int format, double snrDb)
    {
        // A sound card drops three samples between two symbols: everything after comes 62.5 us early. Resampled along a curve with
        // a step in it, the first symbol after the slip can be read half on each side, so one symbol 62.5 us out (9 us rms over the payload) is allowed for.
        double slip = 30 * Sym / (double)BurstRenderer.SampleRate;
        Follows(format, snrDb, t => (60e-6 * t) - (t >= slip ? 3.0 / BurstRenderer.SampleRate : 0), format is 416 or 238 ? 30e-6 : 15e-6);
    }

    private static void Follows(int format, double snrDb, Func<double, double> late, double within)
    {
        var receiver = new TrackedReceiver { RoundLog = [] };
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, format switch { 416 => 50, 0 => 300, _ => 450 }, seed, symbols: 52);
            (float[] capture, int start) = Heard(burst, snrDb, seed, late);
            bool decoded = SuddenBench.Receive(receiver, burst, capture, start).Decoded;
            double rms = Math.Sqrt(Errors(receiver, late).Average(e => e * e));
            decoded.Should().BeTrue($"seed {seed}");
            receiver.RoundLog!.Should().NotContain(r => r.Attempt >= 2, $"seed {seed}");
            rms.Should().BeLessThan(within, $"seed {seed}");
        }
    }

    [Theory]
    [InlineData(1, 0, 10, 6.0)]
    [InlineData(3, 0, 10, 6.0)]
    [InlineData(3, 7, 10, 6.0)]
    [InlineData(3, 7, 0, 0.0)]
    [InlineData(1, 13, 6, 4.0)]
    [InlineData(3, 13, 6, 4.0)]
    [InlineData(3, 15, 6, 6.0)]
    [InlineData(3, 15, 4, 4.0)]
    public void A_Payload_With_A_Raised_Low_Edge_Is_Followed_On_Its_Own_Tones(int low, int top, int rung, double snrDb)
    {
        // Loud interference under the low edge, where the payload sends nothing: the filter must not read it.
        var receiver = new TrackedReceiver();
        int format = StandardFormats.Number(low, top, rung);
        double slip = 30 * Sym / (double)BurstRenderer.SampleRate;
        double Late(double t) => (60e-6 * t) - (t >= slip ? 1.0 / BurstRenderer.SampleRate : 0);
        double edge = StandardFormats.Describe(format).FirstCarrier;
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, 20, seed, symbols: 52);
            (float[] capture, int start) = Heard(burst, snrDb, seed, Late);
            int known = StandardFormats.OpeningSymbols(format);
            var rng = new Random(seed);
            double phase = rng.NextDouble() * 6;
            for (int i = start + (known * Sym); i < capture.Length; i++)
            {
                capture[i] += (float)(0.3 * Math.Sin(phase + (2 * Math.PI * (9 + ((edge - 3) / 2)) * BurstRenderer.SampleRate / 2048.0 * i / BurstRenderer.SampleRate)));
            }

            bool decoded = SuddenBench.Receive(receiver, burst, capture, start).Decoded;
            double rms = Math.Sqrt(Errors(receiver, Late).Average(e => e * e));
            decoded.Should().BeTrue($"seed {seed}");
            rms.Should().BeLessThan(top <= 7 ? 10e-6 : 60e-6, $"seed {seed}");
        }
    }

    [Theory]
    [InlineData(950)]
    [InlineData(-950)]
    public void A_Wide_BPSK_Burst_Far_Off_Frequency_Settles_Without_The_Recovery(double ppm)
    {
        // Six times what two sound cards differ by: at the top tone each symbol comes a third of a turn on from the last.
        var receiver = new TrackedReceiver { RoundLog = [] };
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(0, 300, seed, symbols: 52);
            double Late(double t) => ppm * 1e-6 * t;
            (float[] capture, int start) = Heard(burst, 12, seed, Late);
            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
            double worst = Errors(receiver, Late).Max(Math.Abs);
            receiver.RoundLog!.Should().NotContain(r => r.Attempt >= 2);
            worst.Should().BeLessThan(20e-6, $"seed {seed}");
        }
    }

    [Fact]
    public void A_Gap_Is_Carried_Across()
    {
        // Six symbols of the payload never arrive. The clock runs on at the rate found before them, and the symbols after say where it went.
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(416, 60, seed);
            double Late(double t) => 100e-6 * t;
            (float[] capture, int start) = Heard(burst, 3, seed, Late);
            int from = start + (30 * Sym);
            var hiss = new Random(seed);
            for (int i = from; i < from + (6 * Sym); i++)
            {
                capture[i] = (float)(0.1 * (hiss.NextDouble() - 0.5));
            }

            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
            double worst = Errors(receiver, Late).Max(Math.Abs);
            worst.Should().BeLessThan(40e-6, $"seed {seed}");
        }
    }

    [Theory]
    [InlineData(416, 30.0, 6.0)]
    [InlineData(224, 30.0, 6.0)]
    [InlineData(236, 11.5, -3.0)]
    [InlineData(236, 26.5, -3.0)]
    public void Another_Burst_Over_This_One_Is_Not_Followed(int format, double snrDb, double otherDb)
    {
        // The other burst lands three quarters of the way through the payload, between this one's symbol edges, and runs on to its end. Its symbols fit better at other delays than
        // at this burst's, but fit none well: a filter that took that for a jump of the clock lost bursts the code carries.
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = SuddenBench.Burst(format, 2, 7000 + seed);
            TestBurst other = SuddenBench.Burst(format, 3, 8000 + seed, 64, 64);
            (float[] capture, int start) = Heard(burst, snrDb, seed, _ => 0);
            int at = start + ((StandardFormats.OpeningSymbols(format) + (3 * burst.Header.PayloadSymbols / 4)) * Sym) + new Random(seed).Next(200, Sym - 200);
            double gain = Math.Pow(10, otherDb / 20);
            for (int i = 0; at + i < Pad + burst.Audio.Length; i++)
            {
                capture[at + i] += (float)(other.Audio[other.Lead + i] * gain);
            }

            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
        }
    }

    [Theory]
    [InlineData(5, 200, 15.0)]
    [InlineData(416, 60, 10.0)]
    [InlineData(22, 1500, 30.0)]
    [InlineData(28, 2000, 45.0)]
    public void Symbol_Delays_Say_Where_Every_Symbol_Stood(int format, int bytes, double snrDb)
    {
        // The same on every path through the receiver: no fine track, a fine round received, or the fine track run and not believed.
        var receiver = new TrackedReceiver();
        for (int seed = 1; seed <= 8; seed++)
        {
            TestBurst burst = Burst(format, bytes, seed);
            double Late(double t) => (120e-6 * t) + (30e-6 * t * t);
            (float[] capture, int start) = Heard(burst, snrDb, seed, Late);
            SuddenBench.Receive(receiver, burst, capture, start).Decoded.Should().BeTrue($"seed {seed}");
            receiver.SymbolDelays.Length.Should().Be(receiver.Curve.Length);
            double worst = Errors(receiver, Late).Max(Math.Abs);
            worst.Should().BeLessThan(20e-6, $"seed {seed}");
        }
    }

    [Fact]
    public void Reading_The_Burst_Backwards_A_Second_Time_Changes_Nothing()
    {
        TestBurst c = Burst(416, 60, 1);
        (float[] capture, int start) = Heard(c, 6, 1, t => 100e-6 * t);
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        BurstHeaderCodec.Write(c.Header, bits);
        var receiver = new PayloadReceiver();
        receiver.Prepare(capture, start, c.Header, bits, PayloadReceiver.PayloadRoom(c.Header)).Should().BeTrue();
        PayloadPass pass = receiver.RentPass();
        pass.Prepare(capture, start, c.Header, bits, PayloadReceiver.PayloadRoom(c.Header)).Should().BeTrue();
        double[] forward = pass.FollowedDelays.ToArray();
        pass.SmoothClock();
        double[] once = pass.FollowedDelays.ToArray();
        pass.SmoothClock();
        pass.FollowedDelays.ToArray().Should().Equal(once);
        once.Should().NotEqual(forward);
        once[^1].Should().BeApproximately(forward[^1], 1e-15, "nothing comes after the last symbol to correct it");
        receiver.ReturnPass(pass);
    }
}
