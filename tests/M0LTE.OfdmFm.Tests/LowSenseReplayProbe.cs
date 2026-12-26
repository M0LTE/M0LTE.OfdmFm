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
}
