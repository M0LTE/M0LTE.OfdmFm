using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>Prints what the carrier sense made of every recording in a folder, <c>SM_LOW_SENSE_DIR</c> (M0LTE.OfdmFm#205): each carrier's start and end, each sender's key-up leads, and the lines about the hiss.</summary>
public class LowSenseReplayProbe
{
    [Fact]
    public void Print()
    {
        string? dir = Environment.GetEnvironmentVariable("SM_LOW_SENSE_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "set SM_LOW_SENSE_DIR to a folder of 48 kHz mono recordings");
        foreach (string path in Directory.GetFiles(dir!, "*.wav").Order(StringComparer.Ordinal))
        {
            LowSenseReplay r = LowSenseReplay.Play(BenchRecording.ReadWav(path));
            Hostile.Say($"== {Path.GetFileName(path)}: band {r.Band}, top of the audio usable: {r.TopReady}");
            Hostile.Say(string.Join(" ", r.Changes.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.At / 48000.0:0.00} {(c.Quiet ? "carrier" : "hiss")},"))));
            foreach (SenderKeyUp l in r.Leads)
            {
                Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"leads: {l.Measured} measured, {l.Unmeasured} not, {l.MinimumMilliseconds:0} to {l.MaximumMilliseconds:0} ms, median {l.MedianMilliseconds:0}"));
            }

            foreach (string t in r.Trace.Where(t => t.Contains("iss floor", StringComparison.Ordinal) || t.Contains("Key-up", StringComparison.Ordinal) || t.Contains("Stopped", StringComparison.Ordinal)))
            {
                Hostile.Say(t);
            }
        }
    }

    [Fact]
    public void Started_at_every_second()
    {
        string? dir = Environment.GetEnvironmentVariable("SM_LOW_SENSE_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "set SM_LOW_SENSE_DIR to a folder of 48 kHz mono recordings");
        foreach (string path in Directory.GetFiles(dir!, "*.wav").Order(StringComparer.Ordinal))
        {
            float[] audio = BenchRecording.ReadWav(path);
            var lines = new string[Math.Max(0, (audio.Length / 48000) - 20)];
            Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s =>
            {
                LowSenseReplay r = LowSenseReplay.Play(audio.AsSpan(s * 48000));
                double longest = 0;
                for (int k = 0; k + 1 < r.Changes.Count; k++)
                {
                    longest = r.Changes[k].Quiet ? Math.Max(longest, (r.Changes[k + 1].At - r.Changes[k].At) / 48000.0) : longest;
                }

                string floors = string.Join(", ", r.Trace.Where(t => t.Contains("iss floor", StringComparison.Ordinal)).Select(t => t.Replace(" Hiss floor", "", StringComparison.Ordinal)));
                lines[s] = string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)} from {s} s: measured {r.Leads.Sum(l => l.Measured)}, not {r.Leads.Sum(l => l.Unmeasured)}, least {r.Leads.Where(l => l.Measured > 0).Select(l => l.MinimumMilliseconds).DefaultIfEmpty(0).Min():0} ms, longest hold {longest:0.0} s, floors {floors}");
            });
            foreach (string l in lines)
            {
                Hostile.Say(l);
            }
        }
    }
}
