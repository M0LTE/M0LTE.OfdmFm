using System.IO.Compression;
using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

public partial class StreamingBurstDetectorTests
{
    private static readonly Lazy<(JsonElement Root, float[] Samples)> Vectors = new(Load);

    private static (JsonElement, float[]) Load()
    {
        JsonElement root = LinkVectorFile.Load("find_vectors.json");
        string path = Path.Combine(AppContext.BaseDirectory, "Vectors", "find_captures.bin.gz");
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return (root, samples);
    }

    private static IEnumerable<(string Name, float[] Capture)> Captures()
    {
        (JsonElement root, float[] all) = Vectors.Value;
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
        {
            yield return (c.GetProperty("name").GetString()!, all.AsSpan(c.GetProperty("offset").GetInt32(), c.GetProperty("samples").GetInt32()).ToArray());
        }
    }

    public enum NoiseKind
    {
        White,

        /// <summary>White noise rising 20 dB a decade above 300 Hz, as an FM receiver's audio noise does.</summary>
        Rising,

        /// <summary>White noise confined to the modem's band (about 300 Hz to 8 kHz). Up to 0.8.4 the worst case, since all of its energy is where the reference is; through the band-pass every noise is like it.</summary>
        InBand,

        /// <summary>White noise confined to about 300 Hz to 2.5 kHz: the audio of a narrow receiver. It is far from flat across the full-band opening, so there the correlation's median stands well above what flat noise gives.</summary>
        Narrow,
    }

    /// <summary>A seeded noise source that can be drawn from in blocks of any size, so that minutes of it never exist at once.</summary>
    private sealed class Noise
    {
        private const double RiseAlpha = 48000.0 / (2 * Math.PI * 300);

        private readonly Random _rng;
        private readonly NoiseKind _kind;
        private readonly double[] _state = new double[8];
        private readonly (double B0, double B1, double B2, double A1, double A2)[] _sections;
        private readonly double _scale;
        private double _previous;
        private bool _haveSpare;
        private double _spare;

        /// <summary>A source of the given shape and (roughly) standard deviation; the in-band shape is scaled by its measured gain.</summary>
        public Noise(int seed, NoiseKind kind, double rms = 0.1)
        {
            _rng = new Random(seed);
            _kind = kind;
            _scale = kind switch
            {
                NoiseKind.Rising => rms / Math.Sqrt(((1 + RiseAlpha) * (1 + RiseAlpha)) + (RiseAlpha * RiseAlpha)),
                NoiseKind.InBand => rms / Math.Sqrt(0.3),
                NoiseKind.Narrow => rms / Math.Sqrt(0.09),
                _ => rms,
            };

            _sections = kind switch
            {
                NoiseKind.InBand => [Biquad(300, high: true), Biquad(300, high: true), Biquad(8000, high: false), Biquad(8000, high: false)],
                NoiseKind.Narrow => [Biquad(300, high: true), Biquad(300, high: true), Biquad(2500, high: false), Biquad(2500, high: false)],
                _ => [],
            };
        }

        private static (double, double, double, double, double) Biquad(double hz, bool high)
        {
            double w = 2 * Math.PI * hz / 48000;
            double alpha = Math.Sin(w) / (2 * Math.Sqrt(0.5));
            double cos = Math.Cos(w);
            double a0 = 1 + alpha;
            double b0 = high ? (1 + cos) / 2 : (1 - cos) / 2;
            double b1 = high ? -(1 + cos) : 1 - cos;
            return (b0 / a0, b1 / a0, b0 / a0, -2 * cos / a0, (1 - alpha) / a0);
        }

        private double Gauss()
        {
            if (_haveSpare)
            {
                _haveSpare = false;
                return _spare;
            }

            double u1 = 1 - _rng.NextDouble();
            double u2 = _rng.NextDouble();
            double r = Math.Sqrt(-2 * Math.Log(u1));
            _spare = r * Math.Sin(2 * Math.PI * u2);
            _haveSpare = true;
            return r * Math.Cos(2 * Math.PI * u2);
        }

        public void Fill(Span<float> samples)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                double x = Gauss();
                double y = x;
                if (_kind == NoiseKind.Rising)
                {
                    y = ((1 + RiseAlpha) * x) - (RiseAlpha * _previous);
                    _previous = x;
                }
                else if (_sections.Length > 0)
                {
                    for (int k = 0; k < _sections.Length; k++)
                    {
                        (double b0, double b1, double b2, double a1, double a2) = _sections[k];
                        double o = (b0 * y) + _state[k * 2];
                        _state[k * 2] = (b1 * y) - (a1 * o) + _state[(k * 2) + 1];
                        _state[(k * 2) + 1] = (b2 * y) - (a2 * o);
                        y = o;
                    }
                }

                samples[i] = (float)(y * _scale);
            }
        }
    }

    private static float[] StrongBurst(out int symbols, out int lead)
    {
        int format = StandardFormats.MostRobust;
        byte[] datagram = new byte[240];
        new Random(77).NextBytes(datagram);
        byte[] payload = new byte[256];
        int length = PayloadCodec.Pack(null, new[] { new ReadOnlyMemory<byte>(datagram) }, payload);
        symbols = PayloadCodec.SymbolsFor(format, length)!.Value;
        var header = BurstHeader.Data(sender: 1, destination: 0, format, symbols, burstNumber: 0);
        var renderer = new BurstRenderer();
        float[] audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(header, payload.AsSpan(0, length), audio);
        lead = renderer.LeadSamples;
        return audio;
    }

    private static float[] WeakReport(FormatOpening opening, out int lead)
    {
        var renderer = new BurstRenderer();
        float[] burst = new float[renderer.ReportSamples(opening)];
        renderer.RenderReport(BurstHeader.Report(5, 6, FirstList.Old(100), false), opening, 0.0, burst);
        lead = renderer.LeadSamples;
        return burst;
    }

    /// <summary>
    /// Pushes audio in blocks of <paramref name="block"/> samples, or when it is 0 in random sizes (log-uniform from 1 to 40000) from a
    /// seeded source, and returns everything that came out; <paramref name="finish"/> ends the stream and takes the rest.
    /// </summary>
    private static List<DetectedBurst> Run(StreamingBurstDetector d, float[] audio, int block, bool finish = true)
    {
        var got = new List<DetectedBurst>();
        var rng = block == 0 ? new Random(2024) : null;
        int at = 0;
        while (at < audio.Length)
        {
            int n = rng is null ? block : Math.Max(1, (int)Math.Exp(rng.NextDouble() * Math.Log(40000)));
            n = Math.Min(n, audio.Length - at);
            d.Push(audio.AsSpan(at, n));
            at += n;
            while (d.TryTake(out DetectedBurst b))
            {
                got.Add(b);
            }
        }

        if (finish)
        {
            d.Finish();
            while (d.TryTake(out DetectedBurst b))
            {
                got.Add(b);
            }
        }

        return got;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<BurstCandidate>[]> OfflineCache = new();

    /// <summary>What <c>BurstFinder.Find</c> reports at a fixed threshold, for the three openings (cached: the offline form is the slow side).</summary>
    private static List<BurstCandidate>[] Offline(string key, float[] audio, double threshold) =>
        OfflineCache.GetOrAdd($"{key}@{threshold}", k => Enum.GetValues<FormatOpening>().Select(o => BurstFinder.Find(PrototypeOpening.Layout, audio, o, out _, fixedThreshold: threshold)).ToArray());

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double[]> FilteredCache = new();
    // The captures and the noise the streaming form is held against the offline one on are searched for the prototype's openings, which the captures hold; bursts rendered here have today's.
    private static readonly double[][] PrototypeReferences = Enum.GetValues<FormatOpening>().Select(o => BurstFinder.Reference(o, PrototypeOpening.Layout)).ToArray();
    private static readonly double[][] References = Enum.GetValues<FormatOpening>().Select(o => BurstFinder.Reference(o, OpeningLayout.Current)).ToArray();

    /// <summary>
    /// A stretch of the audio through the opening's band-pass, the plain way: each output sample is the sum of the 1025 taps times the samples around it, with silence beyond the
    /// audio's ends. No transform, so no transform's rounding: this is what the detector's values are measured against.
    /// </summary>
    private static double[] PlainBandPass(float[] audio, FormatOpening opening, long from, int count)
    {
        double[] taps = OpeningBandFilter.Taps(opening).ToArray();
        var y = new double[count];
        Parallel.For(0, count, n =>
        {
            long centre = from + n;
            int first = (int)Math.Max(0, OpeningBandFilter.HalfLength - centre);
            int last = (int)Math.Min(taps.Length - 1, audio.Length - 1 - centre + OpeningBandFilter.HalfLength);
            double sum = 0;
            for (int i = first; i <= last; i++)
            {
                sum += taps[i] * audio[centre + i - OpeningBandFilter.HalfLength];
            }

            y[n] = sum;
        });
        return y;
    }

    /// <summary>The value of a window of band-passed audio: its sum of products with the reference over the root of its own sum of squares times the reference's, each summed by itself.</summary>
    private static double ValueOf(double[] filtered, long at, double[] reference, out double energy)
    {
        double dot = 0;
        energy = 0;
        double referenceEnergy = 0;
        for (int i = 0; i < reference.Length; i++)
        {
            double x = filtered[at + i];
            dot += x * reference[i];
            energy += x * x;
            referenceEnergy += reference[i] * reference[i];
        }

        return Math.Abs(dot) / Math.Sqrt(Math.Max(energy, 1e-12) * referenceEnergy);
    }

    /// <summary>The value at one start worked out the plain way (<see cref="PlainBandPass"/>, <see cref="ValueOf"/>): no transforms, no running sums, no frames. The filtered audio is kept under the key.</summary>
    private static double Direct(string key, float[] audio, FormatOpening opening, long index)
    {
        double[] filtered = FilteredCache.GetOrAdd($"{key}/{opening}", _ => PlainBandPass(audio, opening, 0, audio.Length));
        return ValueOf(filtered, index, PrototypeReferences[(int)opening], out _);
    }

    /// <summary>The same for one window of audio that is not kept.</summary>
    private static double DirectOnce(float[] audio, FormatOpening opening, long index, out double energy) =>
        ValueOf(PlainBandPass(audio, opening, index, References[(int)opening].Length), 0, References[(int)opening], out energy);

    /// <summary>
    /// How close a streaming peak must be to the value summed directly from its own window of the band-passed audio. The largest difference met on 2026-12-23 is 8.4e-14,
    /// over some 3000 candidates.
    /// </summary>
    private const double DirectTolerance = 1e-12;

    /// <summary>
    /// How close a streaming peak must be to the offline finder's in a capture of 3 s. Was 1e-9 up to 0.8.4. Loosened on 2026-12-23, when both forms began to search through the
    /// opening's band-pass: the largest difference met is then 1.74e-9. The difference is the offline form's own rounding, not the streaming form's: the same streaming peaks are
    /// within 8.4e-14 of a direct sum, and are held to <see cref="DirectTolerance"/> of it in the same tests, which is the tighter claim by four orders. The offline form filters
    /// and correlates the whole capture in one transform each (whose rounding grows with its size) and takes the energy under a window as the difference of two running sums over
    /// the whole capture; with the noise outside the band taken out, a quiet window after a loud burst holds less, so the same rounding is a larger share of it.
    /// </summary>
    private const double OfflineTolerance = 1e-8;

    /// <summary>
    /// The streaming candidates against the offline finder's: the same indexes for every opening, each peak within <paramref name="tolerance"/> of the offline one and within
    /// <see cref="DirectTolerance"/> of the direct sum. Returns the largest difference from each.
    /// </summary>
    private static (double Offline, double Direct) AssertSameAsOffline(List<DetectedBurst> got, List<BurstCandidate>[] offline, string where, string key, float[] audio, double tolerance = OfflineTolerance)
    {
        double worst = 0;
        double worstDirect = 0;
        foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
        {
            List<DetectedBurst> mine = got.Where(g => g.Opening == o).ToList();
            List<BurstCandidate> expected = offline[(int)o];
            mine.Select(g => g.Index).Should().Equal(expected.Select(e => (long)e.Index), $"{where} {o}");
            for (int i = 0; i < mine.Count; i++)
            {
                double diff = Math.Abs(mine[i].Peak - expected[i].Peak);
                worst = Math.Max(worst, diff);
                diff.Should().BeLessThan(tolerance, $"{where} {o} peak {i}");
                double direct = Math.Abs(mine[i].Peak - Direct(key, audio, o, mine[i].Index));
                worstDirect = Math.Max(worstDirect, direct);
                direct.Should().BeLessThan(DirectTolerance, $"{where} {o} peak {i} against the direct sum");
            }
        }

        return (worst, worstDirect);
    }

    private static float[] Concatenated() => Captures().SelectMany(c => c.Capture).ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(480)]
    [InlineData(100000)]
    [InlineData(0)]
    public void At_A_Fixed_Threshold_The_Candidates_Are_Those_Of_The_Offline_Finder_In_Every_Capture(int block)
    {
        int checks = 0;
        int candidates = 0;
        double worst = 0;
        double worstDirect = 0;
        foreach (double threshold in new[] { 0.1, 0.04 })
        {
            foreach ((string name, float[] capture) in Captures())
            {
                List<BurstCandidate>[] offline = Offline(name, capture, threshold);
                List<DetectedBurst> got = Run(new StreamingBurstDetector(PrototypeOpening.Layout, threshold), capture, block);
                (double o, double d) = AssertSameAsOffline(got, offline, $"{name} at {threshold} in blocks of {block}", name, capture);
                worst = Math.Max(worst, o);
                worstDirect = Math.Max(worstDirect, d);
                checks++;
                candidates += got.Count;
            }
        }

        checks.Should().Be(14);
        candidates.Should().BeGreaterThan(150);
        Hostile.Say($"streaming against offline, blocks of {(block == 0 ? "random sizes" : block)}: {checks} captures, {candidates} candidates, largest peak difference from the offline form {worst:E2}, from a direct sum {worstDirect:E2}");
    }

    [Theory]
    [InlineData(480)]
    [InlineData(0)]
    public void The_Same_Holds_Over_A_Stream_Of_Many_Frames(int block)
    {
        // 21 s: every capture end to end, so a burst may sit across a frame edge and a capture join.
        float[] all = Concatenated();
        List<DetectedBurst> got = Run(new StreamingBurstDetector(PrototypeOpening.Layout, 0.1), all, block);
        List<BurstCandidate>[] offline = Offline("concatenated", all, 0.1);

        // Over a million samples the offline form's rounding shows in a quiet window after a loud burst: its transforms span the whole stream, and its running sum of
        // squares, from which it takes the energy under each window by a difference, has drifted by a few parts in 10^9 of a loud burst's energy. The streaming form
        // transforms a frame at a time and sums the energy afresh in every frame. So the peaks are held to 1e-7 of the offline form's (2.1e-8 met), and, to show which side
        // the difference is on, to 1e-12 of a value computed directly from the window of the audio as the opening's band-pass passes it (8.4e-14 met; the value is of that
        // audio since 2026-12-23, not of the audio as pushed).
        (double worst, double worstStreaming) = AssertSameAsOffline(got, offline, $"concatenated in blocks of {block}", "concatenated", all, 1e-7);
        got.Count.Should().BeGreaterThan(30);
        double worstOffline = 0;
        foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
        {
            foreach (BurstCandidate c in offline[(int)o])
            {
                worstOffline = Math.Max(worstOffline, Math.Abs(c.Peak - Direct("concatenated", all, o, c.Index)));
            }
        }

        worstStreaming.Should().BeLessThan(DirectTolerance);
        Hostile.Say($"streaming against offline, 21 s in blocks of {(block == 0 ? "random sizes" : block)}: {got.Count} candidates; peak difference from the offline form {worst:E2}; from a direct sum: streaming {worstStreaming:E2}, offline {worstOffline:E2}");
    }

    [Theory]
    [InlineData(4800)]
    [InlineData(0)]
    public void Dense_Peaks_In_Noise_Follow_The_Greedy_Rule_Of_The_Offline_Finder(int block)
    {
        // A threshold far below what anyone would use, on noise confined to the band: hundreds of peaks, many of them closer than a symbol,
        // so the chains of a lower peak beside a removed higher one that the suppression rule makes are all met.
        var noise = new Noise(31, NoiseKind.InBand, 0.05);
        float[] audio = new float[20 * 48000];
        noise.Fill(audio);
        List<DetectedBurst> got = Run(new StreamingBurstDetector(PrototypeOpening.Layout, 0.06), audio, block);
        List<BurstCandidate>[] offline = Offline("inband20", audio, 0.06);
        (double worst, double worstDirect) = AssertSameAsOffline(got, offline, $"in-band noise in blocks of {block}", "inband20", audio);
        got.Count.Should().BeGreaterThan(500);
        TestContext.Current.SendDiagnosticMessage($"in-band noise at 0.06, blocks of {(block == 0 ? "random sizes" : block)}: {got.Count} candidates, largest peak difference from the offline form {worst:E2}, from a direct sum {worstDirect:E2}");
    }

    [Fact]
    public void Peaks_Closer_Than_A_Symbol_Keep_The_Greedy_Chain_Not_Only_The_Largest_In_Reach()
    {
        // The offline rule removes a peak only when a higher peak that is itself kept lies within a symbol. In the chain 5, 4, 3 spaced
        // 2000 apart the 4 goes (5 is kept and 2000 < 2112) and the 3 stays (its only higher neighbour was removed). The dense noise test
        // meets such chains; this names the case in the offline form's own terms.
        double[] x = new double[10000];
        x[1000] = 0.5;
        x[3000] = 0.4;
        x[5000] = 0.3;
        BurstFinder.Peaks(x, 0.1, 2112).Should().Equal(1000, 5000);
    }

    [Fact]
    public void The_Running_Threshold_On_The_Captures_Pushed_Whole_Finds_What_The_Offline_Finder_Finds()
    {
        // Each capture is 3 s, so the estimate has not started (5 s) and the floor applies: the candidates are the offline finder's with the floor as its threshold, peaks and all.
        // The offline rule's own threshold is the floor, or just over it where 7 times that capture's median comes out higher; what it finds by default is then the candidates that reach it.
        // Up to 0.8.4 this was held against the prototype's vector results. Those pin the search without the band-pass (BurstFinder.FindWholeBand, in BurstFinderTests); since
        // 2026-12-23 both forms search through the opening's band-pass, so the streaming form is held to the offline form itself, whatever the training symbols are.
        (JsonElement root, float[] all) = Vectors.Value;
        int searches = 0;
        int found = 0;
        int hits = 0;
        int fitting = 0;
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            float[] capture = all.AsSpan(c.GetProperty("offset").GetInt32(), c.GetProperty("samples").GetInt32()).ToArray();
            var d = new StreamingBurstDetector(PrototypeOpening.Layout);
            List<DetectedBurst> got = Run(d, capture, capture.Length, finish: false);
            d.Finish();
            while (d.TryTake(out DetectedBurst b))
            {
                got.Add(b);
            }

            foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
            {
                d.EstimateWarm(o).Should().BeFalse();
                d.ThresholdOf(o).Should().Be(BurstFinder.DefaultLeast);
            }

            AssertSameAsOffline(got, Offline(name, capture, BurstFinder.DefaultLeast), $"{name} at the floor", name, capture);
            foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
            {
                List<BurstCandidate> byDefault = BurstFinder.Find(PrototypeOpening.Layout, capture, o, out double threshold);
                threshold.Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling, $"{name} {o}");
                got.Where(g => g.Opening == o && g.Peak >= threshold).Select(g => g.Index).Should().Equal(byDefault.Select(e => (long)e.Index), $"{name} {o} by default");
                searches++;
                found += byDefault.Count;
            }

            foreach (JsonElement b in c.GetProperty("bursts").EnumerateArray())
            {
                if (name == "two_close_bursts")
                {
                    continue;
                }

                var o = (FormatOpening)b.GetProperty("opening").GetInt32();
                long at = b.GetProperty("first_training_sample").GetInt32();
                bool fits = at + BurstFinder.ReferenceLength(o) <= capture.Length;
                bool streaming = got.Any(g => g.Opening == o && Math.Abs(g.Index - at) <= 2);
                streaming.Should().Be(fits, $"{name} burst at {at} ({o})");
                fitting += fits ? 1 : 0;
                hits += streaming ? 1 : 0;
            }
        }

        searches.Should().Be(21);
        fitting.Should().BeGreaterThan(0);
        hits.Should().Be(fitting, "every burst put in whose reference fits in its capture is found");
        found.Should().BeGreaterThanOrEqualTo(hits);
    }

    [Fact]
    public void The_Running_Threshold_Over_The_Captures_End_To_End_Finds_Every_Offline_Candidate_And_More_Only_Where_A_Capture_Ended()
    {
        // 21 s, so the estimate is in use for the last 16 s. On these captures 7 times the median stays at the floor or just over it, so what is found is what the offline finder finds in the
        // whole 21 s with the floor as its threshold, less at most the candidates that lie between the floor and the highest the threshold reached.
        // Against the offline finder capture by capture there may be more, only where the reference does not fit in the capture the candidate starts in, so that the offline finder cannot see it there,
        // and the next capture's audio completes the window.
        var expected = new HashSet<(FormatOpening, long)>();
        var ends = new List<long>();
        long offset = 0;
        foreach ((string _, float[] capture) in Captures())
        {
            foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
            {
                foreach (BurstCandidate c in BurstFinder.Find(PrototypeOpening.Layout, capture, o, out _))
                {
                    expected.Add((o, offset + c.Index));
                }
            }

            offset += capture.Length;
            ends.Add(offset);
        }

        float[] all = Concatenated();
        var d = new StreamingBurstDetector(PrototypeOpening.Layout);
        var got = new List<DetectedBurst>();
        var highest = new double[3];
        for (int at = 0; at < all.Length;)
        {
            // A frame at a time, so that the threshold is read after every frame.
            int n = Math.Min(d.SamplesToNextFrame, all.Length - at);
            d.Push(all.AsSpan(at, n));
            at += n;
            while (d.TryTake(out DetectedBurst b))
            {
                got.Add(b);
            }

            foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
            {
                highest[(int)o] = Math.Max(highest[(int)o], d.ThresholdOf(o));
            }
        }

        d.Finish();
        while (d.TryTake(out DetectedBurst b))
        {
            got.Add(b);
        }

        foreach (FormatOpening o in Enum.GetValues<FormatOpening>())
        {
            d.EstimateWarm(o).Should().BeTrue();
            highest[(int)o].Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling);
        }

        // Held to the offline finder at the floor: what it has between the floor and the highest threshold may be missing, nothing else, and nothing may be extra.
        List<BurstCandidate>[] offline = Offline("concatenated", all, BurstFinder.DefaultLeast);
        var gotSet = got.Select(g => (g.Opening, g.Index)).ToHashSet();
        List<BurstCandidate>[] seen = offline.Select((list, o) => list.Where(c => c.Peak >= highest[o] || gotSet.Contains(((FormatOpening)o, c.Index))).ToList()).ToArray();
        AssertSameAsOffline(got, seen, "concatenated at the floor", "concatenated", all, 1e-7);
        expected.Where(e => !gotSet.Contains(e)).Should().OnlyContain(e => offline[(int)e.Item1].Single(c => c.Index == e.Item2).Peak < highest[(int)e.Item1]);
        foreach ((FormatOpening o, long index) in gotSet.Except(expected))
        {
            long end = ends.First(e => e > index);
            (index + BurstFinder.ReferenceLength(o)).Should().BeGreaterThan(end, $"{o} at {index}: only a window that a capture's end cut off may be new");
        }
    }

    [Fact]
    public void A_Burst_In_The_First_Five_Seconds_Is_Found_At_The_Floor_And_The_Same_Burst_Later_Is_Not_When_The_Estimate_Stands_Above_It()
    {
        // What puts the estimate over the floor changed on 2026-12-23. Up to 0.8.4 it was noise confined to the band (7 times its median was 0.175 against a floor of 0.1). Through
        // the band-pass, steady noise of any shape gives 7 times the median at about 0.18, the floor itself (see the noise tests below): the variance of the value depends on the
        // reference's band and length, not on how the noise is spread in it. What does lift the median is audio that is not noise-like: here a steady tone in the band (a carrier's
        // whistle) 20 dB over a little noise, whose value swings as the tone's phase does instead of scattering as noise's. How far depends on what the reference holds at that frequency, so the
        // tone is the one that lifts it most (LoudestTone). The same weak report is put in at 2 s and at 9 s (a whole number of the tone's cycles apart, so that it
        // meets the tone alike), as strong as puts its peak half way, as a ratio, between the floor and what the tone lifts the threshold to.
        (int hz, double lifted) = LoudestTone();
        lifted.Should().BeGreaterThan(1.2 * BurstFinder.DefaultLeast, "some tone in the band must stand clear of the noise's figure");
        double aim = Math.Sqrt(BurstFinder.DefaultLeast * lifted);
        float[] audio = new float[14 * 48000];
        new Noise(21, NoiseKind.White, 0.002).Fill(audio);
        for (int i = 0; i < audio.Length; i++)
        {
            audio[i] += (float)(0.02 * Math.Sin(2 * Math.PI * hz * i / 48000.0));
        }

        float[] report = WeakReport(FormatOpening.Full, out int lead);
        int early = 2 * 48000;
        int late = 9 * 48000;
        float gain = GainFor(audio, report, late, lead, aim);
        foreach (int at in new[] { early, late })
        {
            for (int i = 0; i < report.Length; i++)
            {
                audio[at + i] += report[i] * gain;
            }
        }

        var d = new StreamingBurstDetector();
        var got = new List<DetectedBurst>();
        d.Push(audio.AsSpan(0, 4 * 48000));
        d.EstimateWarm(FormatOpening.Full).Should().BeFalse();
        d.ThresholdOf(FormatOpening.Full).Should().Be(BurstFinder.DefaultLeast);
        while (d.TryTake(out DetectedBurst b))
        {
            got.Add(b);
        }

        DetectedBurst found = got.Single(g => g.Opening == FormatOpening.Full && Math.Abs(g.Index - (early + lead)) <= 2);
        found.Peak.Should().BeInRange(BurstFinder.DefaultLeast, lifted);

        d.Push(audio.AsSpan(4 * 48000));
        d.Finish();
        while (d.TryTake(out DetectedBurst b))
        {
            got.Add(b);
        }

        d.EstimateWarm(FormatOpening.Full).Should().BeTrue();
        double threshold = d.ThresholdOf(FormatOpening.Full);
        threshold.Should().BeInRange(0.9 * lifted, 1.1 * lifted);
        got.Where(g => g.Opening == FormatOpening.Full && Math.Abs(g.Index - (late + lead)) <= 2).Should().BeEmpty();

        // It is there, as high as the first: the offline finder at the floor sees both.
        List<BurstCandidate> offline = BurstFinder.Find(audio, FormatOpening.Full, out _, fixedThreshold: BurstFinder.DefaultLeast);
        BurstCandidate lateOne = offline.Single(c => Math.Abs(c.Index - (late + lead)) <= 2);
        lateOne.Peak.Should().BeApproximately(aim, 0.005);
        lateOne.Peak.Should().BeLessThan(threshold);

        // The tone alone raises nothing at the floor, before or after: its own value never comes near it.
        got.Count(g => g.Opening == FormatOpening.Full).Should().Be(1);
        Hostile.Say($"a {hz} Hz tone 20 dB over noise: Full threshold {Hostile.F(BurstFinder.DefaultLeast, "F2")} for the first 5 s and {Hostile.F(threshold, "F4")} after; the same weak report reads {Hostile.F(found.Peak, "F4")} at 2 s (found) and {Hostile.F(lateOne.Peak, "F4")} at 9 s (not found); 3 kHz and 1.5 kHz thresholds {Hostile.F(d.ThresholdOf(FormatOpening.UpTo3000Hz), "F4")}, {Hostile.F(d.ThresholdOf(FormatOpening.UpTo1500Hz), "F4")}");
    }

    private sealed record StrongThenWeak(float[] Audio, int StrongAt, int StrongEnd, int WeakAt, int WeakLead);

    /// <summary>
    /// The steady tone in the band that lifts the full-band opening's threshold most, from the reference itself, and what it lifts it to. A tone's value at a start is what the reference holds at that frequency times
    /// the cosine of the phase there, over the root of half the window times the reference's energy; the median of the size of a cosine is the root of a half, so 7 times the median is 7 |R(f)| / sqrt(N E).
    /// The frequencies tried are 10 Hz apart and never a multiple of the detector's own sampling of the values, so every phase is met.
    /// </summary>
    private static (int Hz, double Threshold) LoudestTone()
    {
        double[] reference = References[(int)FormatOpening.Full];
        double energy = reference.Sum(x => x * x);
        (int Hz, double Threshold) best = default;
        for (int hz = 303; hz < 7900; hz += 10)
        {
            double re = 0;
            double im = 0;
            for (int i = 0; i < reference.Length; i++)
            {
                double w = 2 * Math.PI * hz * i / 48000;
                re += reference[i] * Math.Cos(w);
                im += reference[i] * Math.Sin(w);
            }

            double threshold = BurstFinder.DefaultFactor * Math.Sqrt(((re * re) + (im * im)) / (reference.Length * energy));
            if (threshold > best.Threshold)
            {
                best = (hz, threshold);
            }
        }

        return best;
    }

    /// <summary>The gain at which <paramref name="burst"/>, laid into <paramref name="audio"/> at <paramref name="at"/>, reads <paramref name="aim"/> at its first training sample on the full-band opening.</summary>
    private static float GainFor(float[] audio, float[] burst, int at, int lead, double aim)
    {
        // Only the window and the band-pass's reach either side matter.
        int from = at + lead - (2 * OpeningBandFilter.Length);
        var there = audio.AsSpan(from, BurstFinder.ReferenceLength(FormatOpening.Full) + (4 * OpeningBandFilter.Length)).ToArray();
        double low = -80;
        double high = 0;
        for (int step = 0; step < 24; step++)
        {
            double middle = (low + high) / 2;
            float gain = (float)Math.Pow(10, middle / 20);
            float[] mixed = (float[])there.Clone();
            for (int i = 0; i < burst.Length; i++)
            {
                int to = at + i - from;
                if (to >= 0 && to < mixed.Length)
                {
                    mixed[to] += burst[i] * gain;
                }
            }

            if (DirectOnce(mixed, FormatOpening.Full, at + lead - from, out _) > aim)
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }

        return (float)Math.Pow(10, (low + high) / 40);
    }

    private static float[] ToneStretch(double seconds, int hz, double amplitude = 0.3)
    {
        var tone = new float[(int)(seconds * 48000)];
        for (int i = 0; i < tone.Length; i++)
        {
            tone[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / 48000.0));
        }

        return tone;
    }

    private static StrongThenWeak StrongThenWeakScenario(float[] strong, double weakPeak)
    {
        // 40 s of white noise, then something long and loud, then 2 s later a weak report, as strong as makes its peak the one given.
        float[] weak = WeakReport(FormatOpening.Full, out int weakLead);
        int strongAt = 40 * 48000;
        int weakAt = strongAt + strong.Length + (2 * 48000);
        float[] audio = new float[weakAt + weak.Length + 48000];
        new Noise(9, NoiseKind.White, 0.01).Fill(audio);
        for (int i = 0; i < strong.Length; i++)
        {
            audio[strongAt + i] += strong[i];
        }

        float g = GainFor(audio, weak, weakAt, weakLead, weakPeak);
        for (int i = 0; i < weak.Length; i++)
        {
            audio[weakAt + i] += weak[i] * g;
        }

        return new StrongThenWeak(audio, strongAt, strongAt + strong.Length, weakAt, weakLead);
    }

    private static (List<DetectedBurst> Got, double ThresholdBefore, double ThresholdAtWeak) RunStrongThenWeak(StrongThenWeak s, bool pause)
    {
        var d = new StreamingBurstDetector();
        var got = new List<DetectedBurst>();
        void Push(int from, int to)
        {
            for (int a = from; a < to; a += 4800)
            {
                d.Push(s.Audio.AsSpan(a, Math.Min(4800, to - a)));
                while (d.TryTake(out DetectedBurst b))
                {
                    got.Add(b);
                }
            }
        }

        Push(0, s.StrongAt);
        double before = d.ThresholdOf(FormatOpening.Full);
        if (pause)
        {
            d.PauseEstimate();
        }

        Push(s.StrongAt, s.StrongEnd);
        if (pause)
        {
            d.ResumeEstimate();
        }

        Push(s.StrongEnd, s.WeakAt);
        double atWeak = d.ThresholdOf(FormatOpening.Full);
        Push(s.WeakAt, s.Audio.Length);
        d.Finish();
        while (d.TryTake(out DetectedBurst b))
        {
            got.Add(b);
        }

        return (got, before, atWeak);
    }

    private static bool FoundWeak(List<DetectedBurst> got, StrongThenWeak s) => got.Any(g => g.Opening == FormatOpening.Full && Math.Abs(g.Index - (s.WeakAt + s.WeakLead)) <= 2);

    /// <summary>Seven times the median value of a stretch by itself, for the full-band opening, with no floor: what the estimate would come to on that audio alone.</summary>
    private static double SevenMedians(float[] audio, int from, int to)
    {
        BurstFinder.Find(audio.AsSpan(from, to - from), FormatOpening.Full, out double threshold, least: 0);
        return threshold;
    }

    [Fact]
    public void A_Strong_Burst_Does_Not_Hide_A_Weak_One_After_It_When_The_Estimate_Is_Paused_For_It()
    {
        // The weak report reads a little over the floor.
        StrongThenWeak s = StrongThenWeakScenario(StrongBurst(out _, out _), 0.235);
        (List<DetectedBurst> got, double before, double atWeak) = RunStrongThenWeak(s, pause: true);
        atWeak.Should().Be(before);
        DetectedBurst weak = got.Single(g => g.Opening == FormatOpening.Full && Math.Abs(g.Index - (s.WeakAt + s.WeakLead)) <= 2);
        weak.Peak.Should().BeGreaterThan(atWeak);
        weak.Peak.Should().BeLessThan(0.26);
        Hostile.Say($"strong burst then weak report, paused: Full threshold {Hostile.F(before, "F4")} before the strong burst and {Hostile.F(atWeak, "F4")} at the weak one, weak peak {Hostile.F(weak.Peak, "F4")}");
    }

    [Fact]
    public void Without_The_Pause_A_Long_Strong_Burst_No_Longer_Lifts_The_Estimate_Now_That_The_Search_Is_Through_The_Band_Pass()
    {
        // Up to 0.8.4 this pinned the opposite, as the pause's reason: with the whole audio band's energy under the value, a burst's payload (all in the band the reference lives
        // in) read higher than the noise (mostly out of band), and 8 s of it among 30 s lifted the median over a weak burst after it. Since 2026-12-23 the search is through the
        // band-pass, where a payload is as noise-like as the noise: 7 times the median over the burst's own 8 s is what it is over the noise before it, to the third decimal,
        // and both are at the floor. So the estimate hardly moves, and the weak burst is found without the pause as with it. The pause is no longer needed for this;
        // the next test shows what it still does.
        StrongThenWeak s = StrongThenWeakScenario(StrongBurst(out _, out _), 0.235);
        double overNoise = SevenMedians(s.Audio, 0, s.StrongAt);
        double overBurst = SevenMedians(s.Audio, s.StrongAt, s.StrongEnd);
        overBurst.Should().BeApproximately(overNoise, 0.005);

        (List<DetectedBurst> got, double before, double atWeak) = RunStrongThenWeak(s, pause: false);
        before.Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling);
        atWeak.Should().BeApproximately(before, 0.005);
        FoundWeak(got, s).Should().BeTrue();
        Hostile.Say($"strong burst then weak report, not paused: 7 times the median is {Hostile.F(overNoise, "F4")} over the noise and {Hostile.F(overBurst, "F4")} over the burst's {Hostile.F((s.StrongEnd - s.StrongAt) / 48000.0)} s; Full threshold {Hostile.F(before, "F4")} before and {Hostile.F(atWeak, "F4")} at the weak report, which is found");
    }

    [Fact]
    public void Without_The_Pause_A_Long_Tone_In_The_Band_Lifts_The_Estimate_Over_A_Weak_Burst_After_It_And_With_It_Does_Not()
    {
        // What the pause is still for, in the terms the test above had up to 0.8.4: 20 s of a strong tone (the one that lifts it most, LoudestTone), which is not noise-like, moves the median
        // of the last 30 s. A weak report 2 s after it has a peak between the two thresholds: found when the estimate was paused over the tone, lost when it was not.
        (int hz, double lifted) = LoudestTone();
        double aim = Math.Sqrt(BurstFinder.DefaultLeast * lifted);
        StrongThenWeak s = StrongThenWeakScenario(ToneStretch(20, hz), aim);
        SevenMedians(s.Audio, s.StrongAt, s.StrongEnd).Should().BeInRange(0.9 * lifted, 1.1 * lifted);

        (List<DetectedBurst> pausedGot, double before, double pausedAtWeak) = RunStrongThenWeak(s, pause: true);
        pausedAtWeak.Should().Be(before);
        before.Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling);
        double weakPeak = pausedGot.Single(g => g.Opening == FormatOpening.Full && Math.Abs(g.Index - (s.WeakAt + s.WeakLead)) <= 2).Peak;
        weakPeak.Should().BeApproximately(aim, 0.005);

        (List<DetectedBurst> got, double beforeUnpaused, double atWeak) = RunStrongThenWeak(s, pause: false);
        beforeUnpaused.Should().Be(before);
        atWeak.Should().BeGreaterThan(weakPeak);
        FoundWeak(got, s).Should().BeFalse();
        Hostile.Say($"20 s of a {hz} Hz tone then weak report: Full threshold {Hostile.F(before, "F4")} before the tone; at the weak report {Hostile.F(pausedAtWeak, "F4")} paused and {Hostile.F(atWeak, "F4")} not; weak peak {Hostile.F(weakPeak, "F4")} is found paused and lost unpaused");
    }

    private sealed record NoiseRun(long Samples, int[] Startup, int[] Steady, double[] Threshold, double[] Highest);

    /// <summary>Noise through the detector with the running threshold; candidates in the first 6 s (5 s of estimate start-up and a second) are counted apart. The highest threshold is as read after every tenth of a second.</summary>
    private static NoiseRun RunNoise(NoiseKind kind, int seed, double seconds)
    {
        var d = new StreamingBurstDetector();
        var noise = new Noise(seed, kind);
        var block = new float[4800];
        var startup = new int[3];
        var steady = new int[3];
        var highest = new double[3];
        long total = (long)(seconds * 48000);
        for (long done = 0; done < total; done += block.Length)
        {
            noise.Fill(block);
            d.Push(block);
            while (d.TryTake(out DetectedBurst b))
            {
                (b.Index < 6 * 48000 ? startup : steady)[(int)b.Opening]++;
            }

            for (int o = 0; o < 3; o++)
            {
                highest[o] = Math.Max(highest[o], d.ThresholdOf((FormatOpening)o));
            }
        }

        d.LargestValue.Should().BeLessThanOrEqualTo(1 + OverOne);
        return new NoiseRun(total, startup, steady, Enum.GetValues<FormatOpening>().Select(d.ThresholdOf).ToArray(), highest);
    }

    /// <summary>
    /// The most the running threshold may reach in steady noise: the floor of 0.18 and about 5 percent. The highest met on 2026-12-23 is 0.1835, in 72 minutes of noise of four
    /// shapes (the estimate is a median of 30 s of values, so it wanders a little about 0.18 and shows whenever it is over).
    /// </summary>
    private const double NoiseThresholdCeiling = 0.19;

    [Theory]
    [InlineData(NoiseKind.White)]
    [InlineData(NoiseKind.Rising)]
    [InlineData(NoiseKind.InBand)]
    [InlineData(NoiseKind.Narrow)]
    public void Steady_Noise_Of_Any_Shape_Leaves_The_Threshold_At_The_Floor_And_Makes_A_Few_False_Candidates_A_Minute(NoiseKind kind)
    {
        // Up to 0.8.4 the claim here was that noise shaped as an FM receiver's makes no false candidates in a minute, and white noise only on the full-band opening: with the
        // whole audio band's energy under the value, noise that lies mostly outside an opening's band never came near the floor of 0.1. That is no longer so, by design
        // (2026-12-23): each opening searches through its own band-pass, so every opening sees only the noise in its band, whatever lies outside, and is as sensitive in one
        // noise as in another. The price is the same few false candidates a minute in every steady noise. The header's check is what turns them away.
        //
        // What is held instead, for each shape of noise (white; rising 20 dB a decade as an FM receiver's does; confined to the modem's band; confined to under 2.5 kHz), over
        // seeds 1 to 8, a minute each:
        // - The threshold stays at the floor: 7 times the median is about 0.18 for every shape, because the scatter of the value in noise depends on the reference's band and
        //   length (see BurstFinder.DefaultLeast) and not on how the noise is spread within that band. Highest met 0.1835.
        // - Candidates after the first 6 s, in 7.2 minutes (full-band, 3 kHz, 1.5 kHz): white 32/2/5, rising 26/2/4, in-band 36/5/5, under 2.5 kHz 11/3/5. That is 1.5 to 5 a
        //   minute on the full-band opening and 0.3 to 0.7 on the others (seeds 41 and 42, which the old test used, gave 0 to 7 and 0 to 1 in their minute). The ceilings are
        //   twice the highest count met for the opening in any shape, 72 and 10, so that the bound is not the measurement and a change that doubles the rate fails.
        // - The first 6 s are no different from the rest now that the floor is where the estimate settles: 4 to 8 candidates over all openings in the eight starts; ceiling 16.
        var runs = new NoiseRun[8];
        Parallel.For(0, 8, i => runs[i] = RunNoise(kind, i + 1, 60));
        var steady = new int[3];
        var startup = new int[3];
        double highest = 0;
        for (int i = 0; i < 8; i++)
        {
            NoiseRun r = runs[i];
            for (int o = 0; o < 3; o++)
            {
                steady[o] += r.Steady[o];
                startup[o] += r.Startup[o];
                r.Highest[o].Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling, $"{kind} seed {i + 1} opening {o}");
                highest = Math.Max(highest, r.Highest[o]);
            }

            Hostile.Say($"false candidates, {kind} noise, seed {i + 1}, one minute: first 6 s (Full, 3 kHz, 1.5 kHz) {string.Join("/", r.Startup)}, the other 54 s {string.Join("/", r.Steady)}; highest threshold {Hostile.F(r.Highest[0], "F4")}, {Hostile.F(r.Highest[1], "F4")}, {Hostile.F(r.Highest[2], "F4")}");
        }

        Hostile.Say($"false candidates, {kind} noise, seeds 1 to 8, 7.2 min after start-up: {string.Join("/", steady)} ({string.Join(", ", steady.Select(n => Hostile.F(n / 7.2, "F2")))} a minute); in the eight first 6 s: {string.Join("/", startup)}; highest threshold {Hostile.F(highest, "F4")}");
        steady[0].Should().BeLessThanOrEqualTo(72, $"{kind} full-band");
        steady[1].Should().BeLessThanOrEqualTo(10, $"{kind} 3 kHz");
        steady[2].Should().BeLessThanOrEqualTo(10, $"{kind} 1.5 kHz");
        startup.Sum().Should().BeLessThanOrEqualTo(16, $"{kind} start-up");
    }

    [Theory]
    [InlineData(NoiseKind.White)]
    [InlineData(NoiseKind.Rising)]
    [InlineData(NoiseKind.InBand)]
    [InlineData(NoiseKind.Narrow)]
    public void The_False_Candidate_Rate_On_Noise_Is_Measured_Over_Twenty_Minutes_Per_Opening(NoiseKind kind)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_MASK_GATE") != "1", "set SM_MASK_GATE=1 for the twenty-minute noise runs");
        var steady = new int[3];
        var startup = new int[3];
        double seconds = 0;
        double highest = 0;
        foreach (int seed in new[] { 101, 102 })
        {
            NoiseRun r = RunNoise(kind, seed, 600);
            for (int i = 0; i < 3; i++)
            {
                steady[i] += r.Steady[i];
                startup[i] += r.Startup[i];
                highest = Math.Max(highest, r.Highest[i]);
            }

            seconds += (r.Samples / 48000.0) - 6;
        }

        double[] perHour = steady.Select(n => n * 3600.0 / seconds).ToArray();
        Hostile.Say($"false candidates over twenty minutes, {kind} noise: steady-state candidates per hour (Full, 3 kHz, 1.5 kHz) {perHour[0]:F0}, {perHour[1]:F0}, {perHour[2]:F0} (counts {string.Join("/", steady)} in {seconds / 60:F1} min); first 6 s of each run: {string.Join("/", startup)}; highest threshold {Hostile.F(highest, "F4")}");

        // Bounds, over 19.8 minutes. Up to 0.8.4 they said that noise mostly outside an opening's band makes no candidates at all; since 2026-12-23 every opening makes a few a
        // minute in any steady noise (see the one-minute test above). Measured on 2026-12-23 (full-band, 3 kHz, 1.5 kHz): white 71/14/9, rising 51/8/9, in-band 74/17/14,
        // under 2.5 kHz 27/19/16, which is 82 to 224 an hour on the full-band opening and 24 to 58 on the others. The bound for an opening is twice the highest count met for it
        // in any shape (so the bound is not the measurement, and a change that doubles the rate fails it).
        int[] bound = [148, 38, 32];
        for (int i = 0; i < 3; i++)
        {
            steady[i].Should().BeLessThanOrEqualTo(bound[i], $"{kind} opening {i}");
        }

        // The first 6 s are like any other 6 s (0 to 2 candidates met in the two starts); two a start is the one-minute test's ceiling.
        startup.Sum().Should().BeLessThanOrEqualTo(4, $"{kind} start-up");
        highest.Should().BeInRange(BurstFinder.DefaultLeast, NoiseThresholdCeiling);
    }

    [Fact]
    public void A_Candidate_Is_Confirmed_Within_A_Symbol_The_Band_Pass_And_A_Frame_Of_Its_Reference_Being_In()
    {
        // A peak is known once the values of a symbol of starts after it are in. The last of those windows ends a symbol less one sample after the peak's own, and its
        // band-passed audio is exact only once the band-pass's reach beyond it (512 samples) is in the frame: so never sooner than a symbol and 511 samples after the reference's
        // end. From there the wait is for the frame to fill, at most one frame step (2689) less one, and for the block being pushed to end, here 480 less one.
        // Up to 0.8.4 there was no band-pass to wait for and a frame stepped 3713: at least a symbol, at most a symbol and 4192. Now at most a symbol and 3678 (120.6 ms in all).
        const int block = 480;
        (JsonElement root, float[] all) = Vectors.Value;
        JsonElement c = root.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == "strong_mixed");
        float[] capture = all.AsSpan(c.GetProperty("offset").GetInt32(), c.GetProperty("samples").GetInt32()).ToArray();
        var d = new StreamingBurstDetector(PrototypeOpening.Layout);
        long worst = 0;
        long best = long.MaxValue;
        int n = 0;
        for (int a = 0; a < capture.Length; a += block)
        {
            d.Push(capture.AsSpan(a, Math.Min(block, capture.Length - a)));
            while (d.TryTake(out DetectedBurst b))
            {
                long late = d.SamplesPushed - (b.Index + (PrototypeOpening.Layout.TrainingSymbols(b.Opening) * BurstRenderer.SymbolSamples));
                worst = Math.Max(worst, late);
                best = Math.Min(best, late);
                n++;
            }
        }

        const int soonest = BurstRenderer.SymbolSamples + OpeningBandFilter.HalfLength - 1;
        soonest.Should().Be(2623);
        n.Should().BeGreaterThan(2);
        best.Should().BeGreaterThanOrEqualTo(soonest);
        worst.Should().BeLessThanOrEqualTo(soonest + (StreamingBurstDetector.Hop - 1) + (block - 1));
        Hostile.Say($"samples pushed past the reference's end when a candidate came out, {n} candidates in blocks of {block}: {best} to {worst} ({worst / 48.0:F1} ms); the arithmetic allows {soonest} to {soonest + StreamingBurstDetector.Hop - 1 + block - 1}");
    }

    [Fact]
    public void Pushing_Allocates_Nothing_Once_Warm()
    {
        var d = new StreamingBurstDetector();
        float[] audio = new float[12 * 48000];
        new Noise(7, NoiseKind.InBand, 0.1).Fill(audio);
        void PushAll(int from, int to, int block)
        {
            for (int a = from; a < to; a += block)
            {
                d.Push(audio.AsSpan(a, Math.Min(block, to - a)));
                while (d.TryTake(out _))
                {
                }
            }
        }

        PushAll(0, 4 * 48000, 480);
        AllocationMeasure.Minimum(() =>
        {
            PushAll(4 * 48000, 8 * 48000, 480);
            d.PauseEstimate();
            d.ResumeEstimate();
            PushAll(8 * 48000, 10 * 48000, 100000);
            PushAll(10 * 48000, 12 * 48000, 1);
        }).Should().Be(0);
        d.Available.Should().Be(0);
    }

    [Fact]
    public void The_Estimate_Is_The_Floor_Until_Five_Seconds_Of_Values_And_Then_Seven_Times_The_Median_Of_The_Last_Thirty()
    {
        var t = new RunningThreshold();
        for (int i = 0; i < RunningThreshold.WarmUpValues - 1; i++)
        {
            t.Add(0.5);
        }

        BurstFinder.DefaultLeast.Should().Be(0.18);
        t.Warm.Should().BeFalse();
        t.Threshold.Should().Be(BurstFinder.DefaultLeast);
        t.Add(0.5);
        t.Warm.Should().BeTrue();
        t.Threshold.Should().BeApproximately(3.5, 1e-3);

        // 0.03 (0.02 up to 0.8.4, when 7 times it stood over the floor of 0.1; it would be under the floor of 0.18).
        for (int i = 0; i < RunningThreshold.WindowValues; i++)
        {
            t.Add(0.03);
        }

        t.Threshold.Should().BeApproximately(0.21, 1e-3);

        // Thirty seconds on, the 0.03s are gone.
        for (int i = 0; i < RunningThreshold.WindowValues; i++)
        {
            t.Add(0.0001);
        }

        t.Threshold.Should().Be(BurstFinder.DefaultLeast);
        t.Count.Should().Be(RunningThreshold.WindowValues);
    }

    [Fact]
    public void The_Median_Follows_A_Mixed_Window_Within_A_Bin()
    {
        // The values are twice the size they were up to 0.8.4 (2026-12-23): 7 times their median is then about 0.38, clear of the floor of 0.18 at every check, so that it is the
        // median that is held here and never the floor (at the old size it was about 0.19, which the old floor of 0.1 left clear and the new one would mask).
        var rng = new Random(5);
        var t = new RunningThreshold();
        var window = new Queue<double>();
        int checks = 0;
        for (int i = 0; i < 200000; i++)
        {
            double v = Math.Abs((rng.NextDouble() + rng.NextDouble() + rng.NextDouble() - 1.5) * 0.16);
            t.Add(v);
            window.Enqueue(v);
            if (window.Count > RunningThreshold.WindowValues)
            {
                window.Dequeue();
            }

            if (i % 20011 == 0 && window.Count >= RunningThreshold.WarmUpValues)
            {
                double[] sorted = window.Order().ToArray();
                double median = sorted[sorted.Length / 2];
                (7 * median).Should().BeGreaterThan(BurstFinder.DefaultLeast + 0.1, $"at {i}");
                t.Threshold.Should().BeApproximately(7 * median, 7.0 / RunningThreshold.Bins, $"at {i}");
                checks++;
            }
        }

        checks.Should().BeGreaterThan(5);
    }

    [Fact]
    public void Pause_Marks_Must_Not_Go_Backwards_And_A_Fixed_Detector_Ignores_Them()
    {
        var d = new StreamingBurstDetector();
        d.PauseEstimate(5000);
        d.Invoking(x => x.ResumeEstimate(4000)).Should().Throw<ArgumentOutOfRangeException>();
        var fixedOne = new StreamingBurstDetector(0.2);
        for (int i = 0; i < 100; i++)
        {
            fixedOne.PauseEstimate(i);
        }

        fixedOne.ThresholdOf(FormatOpening.Full).Should().Be(0.2);
        fixedOne.EstimateWarm(FormatOpening.UpTo1500Hz).Should().BeTrue();
    }

    [Fact]
    public void A_Finished_Stream_Takes_No_More_Audio_And_Finishing_Twice_Is_Harmless()
    {
        var d = new StreamingBurstDetector(0.1);
        d.Push(new float[1000]);
        d.Finish();
        d.Finish();
        d.Invoking(x => x.Push(new float[10])).Should().Throw<InvalidOperationException>();
        d.TryTake(out _).Should().BeFalse();
        d.SamplesPushed.Should().Be(1000);
    }

    [Fact]
    public void The_Frame_Size_Leaves_The_Longest_Reference_And_The_Band_Pass_Their_Overlap()
    {
        // A frame gives a value for every start whose window lies where its band-passed audio is exact: not within the band-pass's reach (512 samples) of either end of the
        // frame. So of 16384 samples the longest reference (6 symbols of 2112) and twice 512 are overlap, and the frame steps by what is left, plus one: 2689 samples, 56 ms
        // (3713 up to 0.8.4, with no band-pass). 16384 is the smallest power of two that leaves any step at all.
        StreamingBurstDetector.TransformSize.Should().Be(16384);
        BurstFinder.ReferenceLength(FormatOpening.UpTo1500Hz).Should().Be(12672);
        OpeningBandFilter.HalfLength.Should().Be(512);
        StreamingBurstDetector.Hop.Should().Be(StreamingBurstDetector.TransformSize - BurstFinder.ReferenceLength(FormatOpening.UpTo1500Hz) - (2 * OpeningBandFilter.HalfLength) + 1);
        StreamingBurstDetector.Hop.Should().Be(2689);
        (StreamingBurstDetector.TransformSize / 2).Should().BeLessThan(BurstFinder.ReferenceLength(FormatOpening.UpTo1500Hz) + (2 * OpeningBandFilter.HalfLength));
    }

}
