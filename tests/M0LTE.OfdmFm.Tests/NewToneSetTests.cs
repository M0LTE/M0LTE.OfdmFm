using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The tone sets the first list never had (M0LTE.OfdmFm#158): a payload that starts at any of the four low edges and ends at any of the sixteen tops.
/// The renderer puts the payload on exactly the format's tones, the receiver reads it from them, tones outside them are handed to the rules as not
/// measured, and no station chooses such a format yet. The prototype has no vectors for these, so the grids are held to vectors this library froze
/// (Vectors/tone_sets_v1.json), whose tone sets and bit counts <see cref="FormatModelTests"/> checks from the design's tables.
/// </summary>
public class NewToneSetTests
{
    private const int Carriers = StandardFormats.FullBandCarriers;

    private static readonly Lazy<JsonElement> Frozen = new(() => LinkVectorFile.Load("tone_sets_v1.json"));

    /// <summary>A spread of formats the first list did not have: every low edge with old and new tops, and low edge 0 with the new tops.</summary>
    public static IEnumerable<int> Spread()
    {
        foreach ((int low, int top, int rung) in new[]
        {
            (1, 0, 31), (2, 0, 24), (3, 0, 12), (1, 1, 20), (3, 3, 27),
            (0, 2, 28), (2, 2, 16), (0, 4, 22), (1, 4, 9), (0, 6, 30), (3, 6, 18),
            (1, 7, 26), (3, 7, 14), (0, 8, 21), (2, 9, 25), (0, 10, 13), (1, 11, 29), (3, 11, 6),
            (0, 12, 19), (2, 12, 31), (1, 13, 0), (3, 13, 23), (0, 14, 15), (2, 14, 27), (1, 15, 10), (3, 15, 0), (3, 15, 17), (3, 15, 31),
        })
        {
            yield return StandardFormats.Number(low, top, rung);
        }
    }

    public static IEnumerable<object[]> SpreadData() => Spread().Select(f => new object[] { f });

    private static TestBurst Burst(int format, int seed, int symbols = 0)
    {
        int overhead = 4 + PayloadCodec.AddressBlockSize(1, false) + 2;
        int fewest = PayloadCodec.SymbolsFor(format, 12 + overhead)!.Value;
        int n = symbols == 0 ? fewest : symbols;
        int room = Math.Min(900, PayloadCodec.Capacity(format, n) - overhead);
        var rng = new Random(seed);
        var datagram = new byte[Math.Max(1, room)];
        rng.NextBytes(datagram);
        return TestBurst.Data(2, 1, format, [datagram], symbols: n);
    }

    // The signal to noise ratio over the whole audio that gives this ratio on each of the format's tones.
    private static double WholeBandSnr(int format, double perToneDb) => perToneDb - (10 * Math.Log10(1024.0 / StandardFormats.Describe(format).Carriers));

    [Fact]
    public void The_Payload_Is_On_Exactly_The_Formats_Tones_And_The_Opening_Always_Starts_At_The_First_Tone()
    {
        var renderer = new BurstRenderer();
        var samples = new float[renderer.SamplesFor(StandardFormats.FirstContact, StandardFormats.MaxSymbols)];
        int checkedFormats = 0;
        for (int low = 0; low < StandardFormats.Lows; low++)
        {
            for (int top = 0; top < StandardFormats.Tops; top++)
            {
                foreach (int rung in new[] { 0, 13, 31 })
                {
                    int format = StandardFormats.Number(low, top, rung);
                    FormatSpec spec = StandardFormats.Describe(format);
                    int symbols = PayloadCodec.SymbolsFor(format, 8)!.Value;
                    renderer.RenderData(BurstHeader.Data(3, 5, format, symbols, 1), new byte[6], samples).Should().Be(renderer.SamplesFor(format, symbols));
                    int band = HeaderReader.OpeningCarriers(spec.Opening);
                    int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
                    renderer.GridSymbols.Should().Be(known + symbols);
                    ReadOnlySpan<double> re = renderer.GridReal;
                    ReadOnlySpan<double> im = renderer.GridImaginary;
                    for (int s = 0; s < known + symbols; s++)
                    {
                        int from = s < known ? 0 : spec.FirstCarrier;
                        int to = s < known ? band : spec.FirstCarrier + spec.Carriers;
                        double power = 0;
                        for (int c = 0; c < Carriers; c++)
                        {
                            double p = (re[(s * Carriers) + c] * re[(s * Carriers) + c]) + (im[(s * Carriers) + c] * im[(s * Carriers) + c]);
                            (p > 0).Should().Be(c >= from && c < to, "format {0}, symbol {1}, carrier {2} (bin {3})", format, s, c, c + 9);
                            power += p;
                        }

                        if (s < known)
                        {
                            // The opening is levelled to the payload: its tones together have the power the payload's have, however many of each there are.
                            power.Should().BeApproximately(spec.Carriers, 1e-9 * spec.Carriers, "format {0}, opening symbol {1}", format, s);
                        }
                    }

                    spec.FirstCarrier.Should().Be(spec.FirstBin - 9);
                    (spec.FirstCarrier + spec.Carriers - 1 + 9).Should().Be(spec.LastBin);
                    checkedFormats++;
                }
            }
        }

        checkedFormats.Should().Be(4 * 16 * 3);
    }

    [Theory]
    [MemberData(nameof(SpreadData))]
    public void A_Burst_Of_A_New_Tone_Set_Is_Received_Clean_And_Under_Noise_With_A_Clock_Offset(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        FirstList.Has(format).Should().BeFalse();
        var receiver = new TrackedReceiver();
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        foreach ((double ppm, double perToneDb) in new[] { (0.0, 60.0), (40.0, 34.0), (-120.0, 34.0) })
        {
            TestBurst burst = Burst(format, format);
            float[] capture = TrackedReceiverBenchmark.Impair(burst, ppm, 0, WholeBandSnr(format, perToneDb));
            int start = TrackedReceiverBenchmark.Pad + burst.Lead;
            BurstHeaderCodec.Write(burst.Header, bits);
            var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
            PayloadReceiveResult r = receiver.Receive(capture, start, burst.Header, bits, payload);
            string at = $"format {format} (bins {spec.FirstBin} to {spec.LastBin}, rung {spec.Rung}), {ppm} ppm, {perToneDb} dB a tone";
            r.CheckPassed.Should().BeTrue(at);
            PayloadCodec.TryUnpack(payload.AsSpan(0, r.PayloadBytes), false, out _, out DatagramReader datagrams).Should().BeTrue(at);
            datagrams.TryNext(out ReadOnlySpan<byte> got).Should().BeTrue(at);
            got.SequenceEqual(burst.Datagrams[0]).Should().BeTrue(at);

            // The measurement of the path on the payload's own tones is about what was put there.
            ReadOnlySpan<double> quality = receiver.Quality;
            quality.Length.Should().Be(Carriers);
            double sum = 0;
            for (int c = spec.FirstCarrier; c < spec.FirstCarrier + spec.Carriers; c++)
            {
                double.IsFinite(quality[c]).Should().BeTrue(at);
                sum += 10 * Math.Log10(quality[c]);
            }

            if (perToneDb < 50)
            {
                (sum / spec.Carriers).Should().BeInRange(perToneDb - 6, perToneDb + 3, at + ": the mean measured quality on the payload's tones");
            }
        }
    }

    [Fact]
    public void The_Quality_Of_A_Raised_Low_Edge_Reads_Like_Its_Neighbour_At_The_First_Tone_On_The_Tones_They_Share()
    {
        // The same path and the same noise a tone: a payload that starts at 492 Hz measures the tones it shares with one that starts at 211 Hz the same.
        var receiver = new TrackedReceiver();
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        double[] Measure(int format)
        {
            TestBurst burst = Burst(format, 77, symbols: 40);
            float[] capture = TrackedReceiverBenchmark.Impair(burst, 0, 0, WholeBandSnr(format, 25));
            BurstHeaderCodec.Write(burst.Header, bits);
            receiver.Receive(capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, bits, new byte[PayloadReceiver.PayloadRoom(burst.Header)]).CheckPassed.Should().BeTrue();
            return receiver.Quality.ToArray();
        }

        foreach (int top in new[] { 0, 7, 13 })
        {
            double[] low0 = Measure(StandardFormats.Number(0, top, 20));
            double[] low3 = Measure(StandardFormats.Number(3, top, 20));
            FormatSpec raised = StandardFormats.Describe(StandardFormats.Number(3, top, 20));
            double difference = 0;
            for (int c = raised.FirstCarrier; c < raised.FirstCarrier + raised.Carriers; c++)
            {
                difference += (10 * Math.Log10(low3[c])) - (10 * Math.Log10(low0[c]));
            }

            (difference / raised.Carriers).Should().BeInRange(-1.0, 1.0, "top {0}: a mean over {1} tones", top, raised.Carriers);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(22)]
    public void The_Narrowest_Tone_Set_Holds_Its_Timing_Over_The_Longest_Burst_With_A_Clock_Offset(int rung)
    {
        // 22 tones over 500 Hz (492 to 1000 Hz) say less about a delay than any tone set of the first list: the phase a delay turns a tone by grows with
        // frequency, and these tones span little of it. The longest burst, 252 symbols, with the two sound cards' clocks apart by more than any pair
        // seen on the bench (50 ppm) and by the 250 ppm the prototype's vectors use, at 12 dB over the noise on each tone above the rung's need.
        int format = StandardFormats.Number(3, 15, rung);
        StandardFormats.Describe(format).Carriers.Should().Be(22);
        double perToneDb = rung switch { 0 => 8.0, 12 => 15.0, _ => 26.0 };
        var receiver = new TrackedReceiver();
        var bits = new byte[BurstHeaderCodec.HeaderBits];
        foreach (double ppm in new[] { 50.0, -100.0, 250.0 })
        {
            TestBurst burst = Burst(format, 1000 + rung, symbols: StandardFormats.MaxSymbols);
            float[] capture = TrackedReceiverBenchmark.Impair(burst, ppm, 0, WholeBandSnr(format, perToneDb));
            BurstHeaderCodec.Write(burst.Header, bits);
            var payload = new byte[PayloadReceiver.PayloadRoom(burst.Header)];
            PayloadReceiveResult r = receiver.Receive(capture, TrackedReceiverBenchmark.Pad + burst.Lead, burst.Header, bits, payload);
            r.CheckPassed.Should().BeTrue($"rung {rung}, {ppm} ppm over {burst.Length / 48000.0:F1} s");
        }
    }

    [Fact]
    public void A_Station_Hands_The_Rules_Nothing_For_The_Tones_Outside_A_Payload_Above_Or_Below()
    {
        int[] formats = [StandardFormats.Number(3, 7, 10), StandardFormats.Number(1, 0, 12), StandardFormats.Number(2, 14, 8), StandardFormats.Number(0, 9, 10)];
        using var rig = new ReceiveRig(0);
        var builder = new StreamBuilder().Silence(1.5);
        int n = 0;
        foreach (int format in formats)
        {
            builder.Add(TestBurst.Data(7, 1, format, [TestBurst.Datagram(3, 40)], burstNumber: n++));
            builder.Silence(1.5);
        }

        builder.Silence(1.5);
        rig.Push(builder.ToArray(), () => 480);
        rig.Finish();
        List<Station.AdaptationCall> calls = [.. rig.Calls.Where(c => !c.IsReport)];
        calls.Should().HaveCount(formats.Length);
        rig.Datagrams.Should().HaveCount(formats.Length, "each burst's datagram is delivered");
        for (int i = 0; i < formats.Length; i++)
        {
            FormatSpec spec = StandardFormats.Describe(formats[i]);
            calls[i].Format.Should().Be(formats[i]);
            calls[i].Decoded.Should().BeTrue();
            calls[i].FootingDb.Should().Be(LinkAdaptation.Footing(formats[i]));
            for (int k = 0; k < Carriers; k++)
            {
                bool inside = k >= spec.FirstCarrier && k < spec.FirstCarrier + spec.Carriers;
                double.IsNaN(calls[i].Quality[k]).Should().Be(!inside, "format {0}, carrier {1}: the payload is carriers {2} to {3}", formats[i], k, spec.FirstCarrier, spec.FirstCarrier + spec.Carriers - 1);
            }
        }

        // Hearing such bursts does not make this station recommend one: the rules still choose among the first list's formats.
        rig.Station.Adaptation.TryGetNeighbour(7, out LinkNeighbour? nb).Should().BeTrue();
        nb!.Recommended.Should().NotBeNull();
        FirstList.Has(nb.Recommended!.Value).Should().BeTrue();
    }

    [Fact]
    public void The_Footing_Follows_The_Count_Of_Tones_Between_The_Edges()
    {
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            FormatSpec s = StandardFormats.Describe(n);
            LinkAdaptation.Footing(n).Should().BeApproximately((10 * Math.Log10(333.0 / s.Carriers)) + s.DriveDb, 1e-12, "format {0}", n);
            LinkAdaptation.Footing(n, opening: true).Should().BeApproximately((10 * Math.Log10(333.0 / HeaderReader.OpeningCarriers(s.Opening))) + s.DriveDb, 1e-12, "format {0}'s opening", n);
        }

        // The margin reads a format's own tones: a path dead below 492 Hz carries a payload that starts there as well as a clean one does.
        double[] clean = Enumerable.Repeat(100.0, Carriers).ToArray();
        double[] cut = [.. clean];
        Array.Fill(cut, 1e-9, 0, 12);
        int raised = StandardFormats.Number(3, 7, 20);
        int atFirstTone = StandardFormats.Number(0, 7, 20);
        StandardFormats.MarginDb(raised, cut).Should().Be(StandardFormats.MarginDb(raised, clean));
        StandardFormats.MarginDb(atFirstTone, cut).Should().BeLessThan(StandardFormats.MarginDb(atFirstTone, clean));
        Array.Fill(cut, 1e-9, 12, 30);
        StandardFormats.MarginDb(raised, cut).Should().BeLessThan(StandardFormats.MarginDb(raised, clean), "carrier 12 (bin 21) is the raised payload's first tone, and thirty dead tones from there are felt");
    }

    [Fact]
    public void The_Recommender_Chooses_Only_Among_The_First_Lists_Formats()
    {
        var rng = new Random(2048);
        var quality = new double[Carriers];
        var seen = new HashSet<int>();
        for (int trial = 0; trial < 400; trial++)
        {
            // Flat, tilted and band-limited paths at every level, some cut at the bottom, so that a format with a raised low edge or a top between the
            // old bands would win if it were offered.
            double level = rng.Next(-10, 45);
            double tilt = rng.NextDouble() * 20;
            int lowCut = rng.Next(3) == 0 ? rng.Next(1, 14) : 0;
            int highCut = rng.Next(2) == 0 ? rng.Next(30, Carriers) : Carriers;
            for (int c = 0; c < Carriers; c++)
            {
                double db = c < lowCut || c >= highCut ? -40 : level - (tilt * c / Carriers);
                quality[c] = Math.Pow(10, db / 10);
            }

            foreach (double margin in new[] { 0.0, 3.0 })
            {
                int format = StandardFormats.Recommend(quality, margin);
                FirstList.Has(format).Should().BeTrue("trial {0}: format {1}", trial, format);
                seen.Add(format);
                int capped = StandardFormats.Recommend(quality, margin, 0.0, StandardFormats.Number(2, 6, 20));
                FirstList.Has(capped).Should().BeTrue();
                StandardFormats.Rate(capped).Should().BeLessThanOrEqualTo(StandardFormats.Rate(StandardFormats.Number(2, 6, 20)) + 1e-9, "a ceiling may name any format; its rate is what binds");
            }
        }

        seen.Count.Should().BeGreaterThan(40);
    }

    [Fact]
    public void Two_Stations_Exchanging_Datagrams_Send_Only_The_First_Lists_Formats()
    {
        foreach ((double gain, double? cut, double? highPass) in new (double, double?, double?)[] { (1.0, null, null), (0.05, 3000.0, null), (0.3, null, 450.0) })
        {
            var rig = new SimRig(2, 4800, 3, 0.004, gain);
            rig.Nodes[1].ReceiveLowPassHz = cut;
            rig.Nodes[1].ReceiveHighPassHz = highPass;
            rig.RunTo(6);
            for (int i = 0; i < 8; i++)
            {
                rig.Send(1, 2, 1000 + i).Should().Be(SendResult.Accepted);
                rig.Run(4);
                rig.Send(2, 1, 2000 + i).Should().Be(SendResult.Accepted);
                rig.Run(4);
            }

            rig.Run(10);
            foreach (SimNode node in rig.Nodes)
            {
                node.Transmitted.Should().NotBeEmpty();
                node.Transmitted.Should().OnlyContain(t => FirstList.Has(t.Event.Format!.Value), "no station chooses a format outside the first list yet");
                node.ModemSent.Should().OnlyContain(e => FirstList.Has(e.Format));
            }

            foreach (Station station in rig.Stations)
            {
                for (int who = 1; who <= 2; who++)
                {
                    if (station.Adaptation.TryGetNeighbour(who, out LinkNeighbour? nb) && nb is not null)
                    {
                        (nb.Recommended is null || FirstList.Has(nb.Recommended.Value)).Should().BeTrue();
                        (nb.ReportFormat is null || FirstList.Has(nb.ReportFormat.Value)).Should().BeTrue();
                    }
                }
            }
        }
    }

    // ---- the frozen vectors ----

    private sealed record ToneCase(int Format, int Symbols, int Sender, int Destination, int Burst, byte[] Payload);

    private static IEnumerable<ToneCase> Cases()
    {
        var rng = new Random(20261223);
        ToneCase Make(int format, int symbols)
        {
            int n = symbols == 0 ? PayloadCodec.SymbolsFor(format, 24)!.Value : symbols;
            var payload = new byte[Math.Min(PayloadCodec.Capacity(format, n), 40 + rng.Next(40))];
            rng.NextBytes(payload);
            return new ToneCase(format, n, 1 + rng.Next(63), rng.Next(64), rng.Next(16), payload);
        }

        foreach (int format in Spread())
        {
            yield return Make(format, 0);
        }

        // Long bursts: the narrowest set at its slowest and fastest, and a wide set with a raised low edge.
        yield return Make(StandardFormats.Number(3, 15, 0), StandardFormats.MaxSymbols);
        yield return Make(StandardFormats.Number(3, 15, 31), StandardFormats.MaxSymbols);
        yield return Make(StandardFormats.Number(2, 2, 30), 120);
    }

    // What a rendered case is held to: the grid as whole numbers (each opening tone's quadrant signs, each payload tone's point in units of half the
    // distance between points, which are odd whole numbers), hashed, with the sample count, the samples the peak limit touched and their sum of squares.
    private static (string GridHash, int Samples, int Limited, double SumSquares) Render(BurstRenderer renderer, ToneCase c, float[] buffer)
    {
        FormatSpec spec = StandardFormats.Describe(c.Format);
        int samples = renderer.RenderData(BurstHeader.Data(c.Sender, c.Destination, c.Format, c.Symbols, c.Burst), c.Payload, buffer);
        int known = HeaderReader.TrainingSymbolCount(spec.Opening) + HeaderReader.HeaderSymbolCount(spec.Opening);
        double openingUnit = Math.Sqrt((double)spec.Carriers / HeaderReader.OpeningCarriers(spec.Opening)) / Math.Sqrt(2);
        double payloadUnit = Constellation.For(spec.ConstellationBits).HalfDistance;
        ReadOnlySpan<double> re = renderer.GridReal;
        ReadOnlySpan<double> im = renderer.GridImaginary;
        var whole = new byte[2 * re.Length];
        for (int i = 0; i < re.Length; i++)
        {
            double unit = i < known * Carriers ? openingUnit : payloadUnit;
            double a = re[i] / unit;
            double b = im[i] / unit;
            Math.Abs(a - Math.Round(a)).Should().BeLessThan(1e-6);
            Math.Abs(b - Math.Round(b)).Should().BeLessThan(1e-6);
            whole[2 * i] = (byte)(sbyte)Math.Round(a);
            whole[(2 * i) + 1] = (byte)(sbyte)Math.Round(b);
        }

        double squares = 0;
        for (int i = 0; i < samples; i++)
        {
            squares += (double)buffer[i] * buffer[i];
        }

        return (Convert.ToHexString(SHA256.HashData(whole)).ToLowerInvariant(), samples, renderer.LimitedSamples, squares);
    }

    [Fact]
    public void Every_Frozen_Case_Renders_The_Frozen_Grid()
    {
        var renderer = new BurstRenderer();
        var buffer = new float[renderer.SamplesFor(StandardFormats.FirstContact, StandardFormats.MaxSymbols)];
        int n = 0;
        foreach (JsonElement e in Frozen.Value.GetProperty("cases").EnumerateArray())
        {
            var c = new ToneCase(e.GetProperty("format").GetInt32(), e.GetProperty("symbols").GetInt32(), e.GetProperty("sender").GetInt32(), e.GetProperty("destination").GetInt32(),
                e.GetProperty("burst").GetInt32(), Convert.FromHexString(e.GetProperty("payload").GetString()!));
            FormatSpec spec = StandardFormats.Describe(c.Format);
            string name = $"case {n}: format {c.Format}, {c.Symbols} symbols";
            spec.FirstBin.Should().Be(e.GetProperty("first_bin").GetInt32(), name);
            spec.LastBin.Should().Be(e.GetProperty("last_bin").GetInt32(), name);
            StandardFormats.InfoBits(c.Format, c.Symbols).Should().Be(e.GetProperty("info_bits").GetInt32(), name);
            (spec.Carriers * spec.ConstellationBits * c.Symbols).Should().Be(e.GetProperty("coded_bits").GetInt32(), name);
            (string hash, int samples, int limited, double squares) = Render(renderer, c, buffer);
            hash.Should().Be(e.GetProperty("grid_sha256").GetString(), name);
            samples.Should().Be(e.GetProperty("samples").GetInt32(), name);
            limited.Should().Be(e.GetProperty("limited").GetInt32(), name);
            double frozen = double.Parse(e.GetProperty("sum_squares").GetString()!, CultureInfo.InvariantCulture);
            squares.Should().BeApproximately(frozen, 1e-6 * frozen, name);
            n++;
        }

        n.Should().Be(Cases().Count());
    }

    /// <summary>Writes Vectors/tone_sets_v1.json from this library, for freezing. Run once with SM_FREEZE_DIR naming a directory; the file is then committed.</summary>
    [Fact]
    public void Freeze_The_Tone_Set_Vectors()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_FREEZE_DIR") is not { Length: > 0 }, "set SM_FREEZE_DIR to write the vectors to freeze");
        var renderer = new BurstRenderer();
        var buffer = new float[renderer.SamplesFor(StandardFormats.FirstContact, StandardFormats.MaxSymbols)];
        var cases = new List<object>();
        foreach (ToneCase c in Cases())
        {
            FormatSpec spec = StandardFormats.Describe(c.Format);
            (string hash, int samples, int limited, double squares) = Render(renderer, c, buffer);
            cases.Add(new
            {
                format = c.Format,
                symbols = c.Symbols,
                sender = c.Sender,
                destination = c.Destination,
                burst = c.Burst,
                payload = Convert.ToHexString(c.Payload).ToLowerInvariant(),
                first_bin = spec.FirstBin,
                last_bin = spec.LastBin,
                info_bits = StandardFormats.InfoBits(c.Format, c.Symbols),
                coded_bits = spec.Carriers * spec.ConstellationBits * c.Symbols,
                grid_sha256 = hash,
                samples,
                limited,
                sum_squares = squares.ToString("R", CultureInfo.InvariantCulture),
            });
        }

        var doc = new
        {
            note = "Rendered bursts of tone sets the first list did not have, generated by M0LTE.OfdmFm itself on 23 December 2026 and frozen (M0LTE.OfdmFm#158). Not from the prototype. grid_sha256 is over the grid as signed bytes, real then imaginary for each carrier of each symbol: an opening tone's quadrant signs, a payload tone's point in units of half the distance between points.",
            cases,
        };
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("SM_FREEZE_DIR")!, "tone_sets_v1.json"), JsonSerializer.Serialize(doc));
    }
}
