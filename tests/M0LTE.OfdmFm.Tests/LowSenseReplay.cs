using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>What a listening station's carrier sense made of a handheld's receive audio (M0LTE.OfdmFm#205). The recorder wrote zeros while the radio transmitted, and the station is told of those as audio that never came.</summary>
internal sealed class LowSenseReplay
{
    public List<(long At, bool Quiet)> Changes { get; } = [];

    public List<string> Trace { get; } = [];

    public IReadOnlyList<SenderKeyUp> Leads { get; private set; } = [];

    public (double Low, double High)? Band { get; private set; }

    public bool TopReady { get; private set; }

    public bool Ready { get; private set; }

    public double FloorDb { get; private set; }

    public static LowSenseReplay Play(ReadOnlySpan<float> audio, int block = 1440, int seed = 1)
    {
        var r = new LowSenseReplay();
        var station = new Station(new Random(seed), runJobsInline: true) { TraceLevel = TraceLevel.Detail };
        station.Trace += e => r.Trace.Add(string.Create(CultureInfo.InvariantCulture, $"{station.SampleCount / 48000.0:0.000} {e.Text}"));
        bool quiet = false;
        int at = 0;
        while (at < audio.Length)
        {
            int zeros = 0;
            while (at + zeros < audio.Length && audio[at + zeros] == 0)
            {
                zeros++;
            }

            if (zeros >= 4800)
            {
                station.Skip(zeros);
                at += zeros;
            }
            else
            {
                int n = Math.Min(block, audio.Length - at);
                station.Push(audio.Slice(at, n));
                at += n;
            }

            if (station.LowCarrierSenseQuiet != quiet)
            {
                quiet = station.LowCarrierSenseQuiet;
                r.Changes.Add((station.SampleCount, quiet));
            }
        }

        r.Leads = station.KeyUpLeads;
        r.FloorDb = station.LowCarrierSenseFloorDb;
        r.Band = station.LowCarrierSenseBand;
        r.TopReady = station.CarrierSenseReady;
        r.Ready = station.LowCarrierSenseReady;
        return r;
    }
}
