using System.Diagnostics;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Not a test of behaviour: replays raw receive captures (a node's rawCapture chunks, which keep one sample clock by recording keyed time as silence) through a listening station and prints, on the sample clock,
/// how long after each burst's first sample its header was read and how long after its last sample its result was applied. Workers are synced, so a job takes no audio time: what is left is the wait the
/// detector and the pipeline add. Skipped unless <c>SM_REPLAY_DIR</c> names a directory of WAV chunks, or a directory of such directories (each replayed as one stream, chunks in filename order).
/// <c>SM_REPLAY_BLOCK</c> sets the block size (default 960, the host's 20 ms), <c>SM_REPLAY_SHORT</c> the most payload symbols a short burst has (default 8), and <c>SM_REPLAY_OUT</c> a file to append every line to
/// (with one BURST line per burst).
/// </summary>
public sealed class CaptureReplayLatency
{
    private sealed record Applied(long Start, long End, BurstHeader Header, bool Streamed, long At, long? HeaderAt);

    private sealed record Totals(long Samples, long Candidates, long CameToNothing, long BareCandidates, double DetectorMs, long Busy, long Judging);

    [Fact]
    public void Header_Read_And_Result_Times_Of_The_Bursts_In_SM_REPLAY_DIR()
    {
        string? root = Environment.GetEnvironmentVariable("SM_REPLAY_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(root), "set SM_REPLAY_DIR to a directory of raw receive captures");
        int block = int.TryParse(Environment.GetEnvironmentVariable("SM_REPLAY_BLOCK"), out int b) && b > 0 ? b : 960;
        int shortSymbols = int.TryParse(Environment.GetEnvironmentVariable("SM_REPLAY_SHORT"), out int s) && s >= 0 ? s : 8;
        List<string> streams = Directory.GetFiles(root!, "*.wav").Length > 0
            ? [root!]
            : [.. Directory.GetDirectories(root!).Where(d => Directory.GetFiles(d, "*.wav").Length > 0).Order(StringComparer.Ordinal)];
        Say($"capture replay: detector frame {StreamingBurstDetector.TransformSize}, step {StreamingBurstDetector.Hop}; block {block}; short is {shortSymbols} payload symbols or fewer");
        var all = new List<Applied>();
        foreach (string dir in streams)
        {
            List<Applied> bursts = Replay(dir, block, out Totals t);
            all.AddRange(bursts);
            double seconds = t.Samples / 48000.0;
            Say($"{Path.GetFileName(dir)}: {seconds:F0} s of audio, {t.Candidates} candidates, {t.CameToNothing} came to nothing, {bursts.Count} bursts applied, {bursts.Count(x => x.Header.Kind == BurstKind.Report)} reports");
            Say($"  busy {t.Busy / 48000.0:F1} s, {t.Judging / 48000.0:F1} s of it in spells that began with a signal being checked; a bare detector (no pauses) gave {t.BareCandidates} candidates and took {t.DetectorMs:F0} ms CPU ({t.DetectorMs / seconds:F2} ms a second of audio)");
            Summarise(Path.GetFileName(dir), bursts, shortSymbols);
        }

        if (streams.Count > 1)
        {
            Summarise("all", all, shortSymbols);
        }
    }

    private static List<Applied> Replay(string dir, int block, out Totals totals)
    {
        var station = new Station(new Random(1), runJobsInline: false) { WorkerCount = 2, TraceLevel = TraceLevel.Detail, ReceiveLayout = PrototypeOpening.Layout }; // the recording predates header version 1: read its 51-bit headers
        using var synced = new SyncedWorkers(station, 2);
        var detector = new StreamingBurstDetector();
        var detectorTime = new Stopwatch();
        var headerAt = new Dictionary<long, long>();
        var applied = new List<Applied>();
        station.CandidateJudged = (index, _, read, at) =>
        {
            if (read)
            {
                headerAt.TryAdd(index, at);
            }
        };
        // Busy time, and the share of it whose cause was a signal being checked (the cause is said in the trace after the change).
        long busy = 0, judging = 0, busySince = 0, bareCandidates = 0;
        bool busyNow = false, judgingNow = false;
        station.ChannelBusy += e =>
        {
            if (busyNow)
            {
                busy += station.SampleCount - busySince;
                judging += judgingNow ? station.SampleCount - busySince : 0;
            }

            busyNow = e.Busy;
            judgingNow = false;
            busySince = station.SampleCount;
        };
        station.Trace += e => judgingNow |= busyNow && e.Text.StartsWith("Channel busy: a signal is being checked", StringComparison.Ordinal);
        station.BurstApplied = (start, end, header, streamed) =>
            applied.Add(new Applied(start, end, header, streamed, station.SampleCount, headerAt.TryGetValue(start, out long h) ? h : null));
        long samples = 0;
        foreach (string path in Directory.GetFiles(dir, "*.wav").Order(StringComparer.Ordinal))
        {
            float[] audio = BenchRecording.ReadWav(path);
            for (int at = 0; at < audio.Length; at += block)
            {
                int n = Math.Min(block, audio.Length - at);
                station.Push(audio.AsSpan(at, n));
                detectorTime.Start();
                detector.Push(audio.AsSpan(at, n));
                detectorTime.Stop();
                while (detector.TryTake(out _))
                {
                    bareCandidates++;
                }
            }

            samples += audio.Length;
        }

        synced.Errors.Should().BeEmpty();
        totals = new Totals(samples, station.CandidatesSeen, station.CandidatesCameToNothing, bareCandidates, detectorTime.Elapsed.TotalMilliseconds, busy, judging);
        string name = Path.GetFileName(dir);
        foreach (Applied a in applied)
        {
            Say(string.Create(
                CultureInfo.InvariantCulture,
                $"BURST {name} start={a.Start} end={a.End} kind={a.Header.Kind} format={a.Header.Format} symbols={a.Header.PayloadSymbols} streamed={a.Streamed} header_ms={Ms(a.HeaderAt - a.Start)} end_to_header_ms={Ms(a.HeaderAt - a.End)} end_to_applied_ms={Ms(a.At - a.End)}"),
                fileOnly: true);
        }

        return applied;
    }

    private static void Summarise(string name, List<Applied> bursts, int shortSymbols)
    {
        void Line(string label, List<Applied> set)
        {
            if (set.Count == 0)
            {
                return;
            }

            List<double> header = [.. set.Where(x => x.HeaderAt is not null).Select(x => (double)(x.HeaderAt!.Value - x.Start))];
            List<double> result = [.. set.Select(x => (double)(x.At - x.End))];
            int afterEnd = set.Count(x => x.HeaderAt is { } h && h >= x.End);
            Say($"  {name} {label}: n {set.Count}, streamed {set.Count(x => x.Streamed)}, header read after the burst ended {afterEnd}");
            Say($"    header read after the burst's first sample: {Spread(header)}");
            Say($"    burst end to result applied: {Spread(result)}");
        }

        Line("reports", [.. bursts.Where(x => x.Header.Kind == BurstKind.Report)]);
        Line($"short data (1 to {shortSymbols} symbols)", [.. bursts.Where(x => x.Header.Kind != BurstKind.Report && x.Header.PayloadSymbols <= shortSymbols)]);
        Line("longer data", [.. bursts.Where(x => x.Header.Kind != BurstKind.Report && x.Header.PayloadSymbols > shortSymbols)]);
    }

    private static string Spread(List<double> samples)
    {
        if (samples.Count == 0)
        {
            return "none";
        }

        double[] v = [.. samples.Order()];
        double P(double q) => v[(int)Math.Min(v.Length - 1, Math.Floor(q * v.Length))] / 48.0;
        return string.Create(CultureInfo.InvariantCulture, $"min {v[0] / 48.0:F0} ms, p10 {P(0.1):F0}, median {P(0.5):F0}, mean {v.Average() / 48.0:F0}, p90 {P(0.9):F0}, max {v[^1] / 48.0:F0} ms");
    }

    private static string Ms(long? samples) => samples is { } x ? (x / 48.0).ToString("F1", CultureInfo.InvariantCulture) : "-";

    private static void Say(string line, bool fileOnly = false)
    {
        if (!fileOnly)
        {
            Console.WriteLine(line);
        }

        if (Environment.GetEnvironmentVariable("SM_REPLAY_OUT") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + Environment.NewLine, System.Text.Encoding.ASCII);
        }
    }
}
