using System.Text;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Replays captures made on real radios through a listening station and holds each to what its send log says went out: one clip per
/// burst, each a few seconds long, so that the repository carries a handful of megabytes. The clips are in <c>Recordings/real-radio</c>;
/// <c>docs/real-radio-corpus.md</c> describes what each one is and how to add another.
/// <para>
/// The expected text is the part of the sent datagram that follows the sender's own prefix, and its length is the byte count the send
/// log gives, so the capture and the test stay anonymous: no site, station or callsign is named. A clip recorded as failing today is
/// held there: when a change decodes it, this test fails and the clip's expectation is moved, which is how an improvement shows.
/// </para>
/// </summary>
public class RealRadioCorpusTests
{
    private const int Rate = 48000;

    /// <summary>One burst in one clip: the format its header named, whether the library decoded it (null where it is not pinned either way), a text fragment of the datagram and its length in bytes, and what the capture is.</summary>
    private sealed record Capture(string Name, int Format, bool? Decoded, string? TextFragment, int DatagramBytes, bool Identified, string What);

    private static readonly Capture[] Captures =
    [
        // A narrow FM data port, sloped and filtered above 2.6 kHz, with the receiver's key-up attack: the 2026-11-30 ladder.
        new("unlike-160", FirstList.Old(160), true, "ladder format 160 try 1", 23, false, "narrow rung, 0.35 kbit/s"),
        new("unlike-174", FirstList.Old(174), true, "ladder format 174 try 1", 23, false, "narrow ceiling, 1.98 kbit/s"),
        new("unlike-175-ok", FirstList.Old(175), true, "ladder format 175 try 1", 23, false, "marginal rung, first send"),
        new("unlike-175-fail", FirstList.Old(175), false, "ladder format 175 try 2", 23, false, "marginal rung, second send"),
        new("unlike-176-fail", FirstList.Old(176), false, "ladder format 176 try 1", 23, false, "above the ceiling, 2.54 kbit/s"),
        new("unlike-180-fail", FirstList.Old(180), false, "ladder format 180 try 1", 23, false, "above the ceiling, 4.17 kbit/s"),

        // A flat discriminator on IQ, the same ladder at a much better path: 2026-12-02 08:49.
        new("flat-160", FirstList.Old(160), true, "ladder format 160 try 1", 30, false, "flat discriminator, 0.35 kbit/s"),
        new("flat-184", FirstList.Old(184), true, "ladder format 184 try 1", 30, false, "flat discriminator ceiling, 6.84 kbit/s"),
        new("flat-188-fail", FirstList.Old(188), false, "ladder format 188 try 1", 30, false, "flat discriminator, 11.22 kbit/s"),
        new("flat-191-fail", FirstList.Old(191), false, "ladder format 191 try 1", 30, false, "flat discriminator, 16.28 kbit/s"),

        // The same flat discriminator with the transmitter at full drive, three bands: 2026-12-02 13:54.
        new("full-188", FirstList.Old(188), true, "ladder3 format 188 try 1", 31, false, "full drive, 2 kHz band, 11.22 kbit/s"),
        new("full-122", FirstList.Old(122), true, "ladder3 format 122 try 1", 31, false, "full drive, 4 kHz band, 18.43 kbit/s"),
        // The first send at the boundary did not decode on the day, nor from the found start since. It is a boundary burst: of thirteen window positions from 48 samples early to 8 late
        // it decodes at nine, with no pattern to which (23 December 2026, M0LTE.OfdmFm#152), so any change to timing flips it. It is found and its header read; whether it decodes is not pinned.
        new("full-189-a", FirstList.Old(189), null, "ladder3 format 189 try 1", 31, false, "full drive, boundary, first send"),
        new("full-189-b", FirstList.Old(189), true, "ladder3 format 189 try 2", 31, false, "full drive, boundary, second send"),
        new("full-190-fail", FirstList.Old(190), false, "ladder3 format 190 try 1", 31, false, "full drive, above the ceiling"),
        new("full-90-fail", FirstList.Old(90), false, "ladder3 format 90 try 1", 30, false, "full drive, 5 kHz band, 23.33 kbit/s"),

        // A ping reply at the top rung, 62.2 kbit/s, on two Tait radios: 28 to 32 dB of signal and the burst still failed. The
        // opening measured 5.8 dB of GMI margin, and the last two payload symbols fell 5 to 7 dB below the first two while the
        // audio level and the clock stayed put: a fast fade inside a short 1024-QAM block, not clipping, timing or the clock.
        new("toprate-62-fail", 30, false, null, 32, false, "bench ping reply, a fast fade inside the top rung"),

        // A one-way run at the first-contact format: an identification and a datagram.
        new("oneway-ident", FirstList.Old(192), false, null, 0, true, "identification, 0.25 kbit/s"),
        new("oneway-192", FirstList.Old(192), true, "one way test 1", 26, false, "one-way datagram, 0.25 kbit/s"),
    ];

    /// <summary>No clip is replayed by accident or left out: the test's list and the directory agree.</summary>
    [Fact]
    public void Every_clip_in_the_corpus_has_an_expectation()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Recordings", "real-radio");
        IEnumerable<string> files = Directory.GetFiles(directory, "*.wav")
            .Select(p => Path.GetFileNameWithoutExtension(p)!)
            .Order(StringComparer.Ordinal);
        files.Should().Equal(Captures.Select(c => c.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_capture_is_found_read_and_decoded_as_its_send_log_says()
    {
        // Set SM_CORPUS_OUT to write every clip's trace, read, payload and identification, one line each, for comparing two builds byte for byte.
        string? dump = Environment.GetEnvironmentVariable("SM_CORPUS_OUT");
        var dumpLines = new List<string>();
        var failures = new List<string>();
        int workers = int.TryParse(Environment.GetEnvironmentVariable("SM_STREAM_WORKERS"), out int w) && w > 0 ? w : 0;
        long streamed = 0;
        foreach (Capture capture in Captures)
        {
            try
            {
                streamed += Replay(capture, dump is null ? null : dumpLines, workers);
            }
            catch (Exception e)
            {
                failures.Add($"{capture.Name} ({capture.What}, format {capture.Format}): {e.Message}");
            }
        }

        failures.Should().BeEmpty(string.Join("\n", failures));
        if (workers > 0)
        {
            streamed.Should().BeGreaterThan(0, "the threaded streaming path ran");
            Console.WriteLine($"corpus threaded streaming workers {workers}: {streamed} bursts streamed");
        }

        if (dump is { Length: > 0 })
        {
            File.WriteAllLines(dump, dumpLines, Encoding.ASCII);
            Console.WriteLine($"block decodes by helper threads during the corpus: {BlockDecodePool.HelperBlocks} (helper threads {BlockDecodePool.HelperThreads})");
        }
    }

    private static long Replay(Capture capture, List<string>? dump, int workers)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Recordings", "real-radio", capture.Name + ".wav");
        float[] audio = BenchRecording.ReadWav(path);
        BenchRecording r = BenchRecording.Play(audio, workers: workers);
        if (dump is not null)
        {
            dump.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"CLIP {capture.Name} received={r.Received} identified={r.Identified} payloads={r.Payloads.Count}"));
            foreach ((long index, FormatOpening opening, bool read, long at) in r.Judged)
            {
                dump.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"JUDGED {index} {opening} read={read} at={at}"));
            }

            foreach ((long index, FormatOpening opening, double peak) in r.Found)
            {
                dump.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"FOUND {index} {opening} peak={peak:R}"));
            }

            foreach ((long at, bool busy, string cause) in r.Changes)
            {
                dump.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"CHANGE {at} busy={busy} cause={cause}"));
            }

            foreach ((long now, long until) in r.Holds)
            {
                dump.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"HOLD {now} until={until}"));
            }

            foreach (TraceEvent line in r.Lines)
            {
                dump.Add("TRACE " + line.ToString());
            }

            foreach (string payload in r.Payloads)
            {
                dump.Add("PAYLOAD " + Convert.ToHexString(Encoding.UTF8.GetBytes(payload)));
            }

            foreach (string callsign in r.Callsigns)
            {
                dump.Add("CALLSIGN " + callsign);
            }
        }

        IEnumerable<(long Index, FormatOpening Opening, bool Read, long At)> reads = r.Judged.Where(j => j.Read);
        reads.Should().ContainSingle("the burst is found and its header read");
        if (capture.Identified)
        {
            r.Identified.Should().Be(1, "the identification is decoded");
            r.Received.Should().Be(0, "an identification carries no datagram");
            return r.StreamedBursts;
        }

        if (capture.Decoded is null)
        {
            r.Received.Should().BeLessThanOrEqualTo(1);
            return r.StreamedBursts;
        }

        if (capture.Decoded == true)
        {
            r.Received.Should().Be(1, "the burst decodes");
            r.Payloads.Should().ContainSingle("one datagram was sent");
            string text = r.Payloads[0];
            text.Should().Contain(capture.TextFragment!);
            Encoding.UTF8.GetByteCount(text).Should().Be(capture.DatagramBytes, "the datagram is the length the send log gives");
            return r.StreamedBursts;
        }

        r.Received.Should().Be(0, "this burst did not decode when the corpus was taken, and the baseline says it still does not");
        r.Payloads.Should().BeEmpty();
        return r.StreamedBursts;
    }
}
