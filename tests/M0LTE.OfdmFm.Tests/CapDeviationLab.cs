using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The occupied-bandwidth table by drive and by the transmitter's own peak deviation (M0LTE.OfdmFm#164). The first table was measured at one peak
/// deviation and read at others by root mean square deviation alone, which leaves out that a burst is clipped at full scale: the same root mean square from less
/// drive and more deviation has higher peaks, and is wider. Here every row is measured at the deviation it is for.
/// Behind <c>SM_CAP_LAB=1</c>; the files go into the directory <c>SM_CAP_LAB_DIR</c> names. Model figures, no guard.
/// </summary>
public class CapDeviationLabTests
{
    // Trial 0 is the first table's own method (the top rung, datagram 1, burst 0); the rest vary the rung, the payload and the burst number.
    private static readonly int[] Rungs = [31, 0, 4, 12, 20, 26, 31, 31];

    private static readonly ThreadLocal<BurstRenderer> Renderer = new(() => new BurstRenderer(0));

    /// <summary>A burst of any standard format at a total drive, as the library renders it, without a lead-in.</summary>
    internal static double[] Burst(int format, double driveDb, int symbols, int tag, int burstNumber)
    {
        BurstRenderer renderer = Renderer.Value!;
        renderer.ExtraDriveDb = driveDb - StandardFormats.Describe(format).DriveDb;
        renderer.DriveOffsetDb = 0;
        renderer.MaxDriveDb = null;
        var packed = new byte[2000];
        int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(SimRig.Datagram(tag, 30))], packed);
        length = Math.Min(length, PayloadCodec.Capacity(format, symbols));
        var audio = new float[renderer.SamplesFor(format, symbols)];
        renderer.RenderData(BurstHeader.Data(1, 2, format, symbols, burstNumber), packed.AsSpan(0, length), audio);
        return Array.ConvertAll(audio, v => (double)v);
    }

    /// <summary>Every top, low edge and drive from 0 to 9 at every deviation of the table: the mean of eight bursts of 64 symbols, and the largest.</summary>
    [Fact]
    public void Measure_the_rows_at_every_deviation()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        double[] deviations = OccupiedBandwidth.DeviationsKhz.ToArray();
        string columns = string.Join(",", deviations.Select(d => CapTableLabTests.Csv($"{d}")));
        using var means = new CapTableLabTests.ResumableCsv("deviation-rows.csv", "topHz,lowEdge,driveDb," + columns);
        using var most = new CapTableLabTests.ResumableCsv("deviation-rows-max.csv", "topHz,lowEdge,driveDb," + columns);
        for (int top = 0; top < StandardFormats.Tops; top++)
        {
            if (means.Has(top))
            {
                continue;
            }

            const int Drives = 10;
            var khz = new double[StandardFormats.Lows * Drives, deviations.Length, Rungs.Length];
            Parallel.For(0, StandardFormats.Lows * Drives * Rungs.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                int trial = i % Rungs.Length;
                int row = i / Rungs.Length;
                double[] body = Burst(StandardFormats.Number(row / Drives, top, Rungs[trial]), row % Drives, 64, trial + 1, trial);
                for (int d = 0; d < deviations.Length; d++)
                {
                    khz[row, d, trial] = LabMeter.WholeKhz(body, deviations[d]);
                }
            });

            IEnumerable<string> Lines(Func<IEnumerable<double>, double> of) => Enumerable.Range(0, StandardFormats.Lows * Drives).Select(row =>
                CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},{row / Drives},{row % Drives},")
                + string.Join(",", Enumerable.Range(0, deviations.Length).Select(d => CapTableLabTests.Csv($"{of(Enumerable.Range(0, Rungs.Length).Select(t => khz[row, d, t])):F3}"))));
            most.Add(Lines(v => v.Max()));
            means.Add(Lines(v => v.Average()));
        }
    }

    /// <summary>The probe's own width for every top at every deviation: the widest of its whole and of any one symbol, two symbol and 50 ms window.</summary>
    [Fact]
    public void Measure_the_probe_at_every_deviation()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        double[] deviations = OccupiedBandwidth.DeviationsKhz.ToArray();
        var khz = new double[StandardFormats.Tops, deviations.Length];
        Parallel.For(0, StandardFormats.Tops * deviations.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            int d = i % deviations.Length;
            int top = i / deviations.Length;
            double[] body = CapProbeLabTests.Probe(ProbeRenderer.Render, ProbeRenderer.Symbols, ProbeTones(top));
            khz[top, d] = new[] { BurstRenderer.SymbolSamples, 2 * BurstRenderer.SymbolSamples, 2400 }
                .Max(length => CapProbeLabTests.Widest(body, deviations[d], length));
            khz[top, d] = Math.Max(khz[top, d], LabMeter.WholeKhz(body, deviations[d]));
        });
        using var file = new CapTableLabTests.ResumableCsv("probe-deviation-rows.csv", "topHz," + string.Join(",", deviations.Select(d => CapTableLabTests.Csv($"{d}"))), fresh: true);
        file.Add(Enumerable.Range(0, StandardFormats.Tops).Select(top =>
            CapTableLabTests.Csv($"{CapLabWave.TopHz[top]},") + string.Join(",", Enumerable.Range(0, deviations.Length).Select(d => CapTableLabTests.Csv($"{khz[top, d]:F3}")))));
    }

    /// <summary>The tones of a probe up to a top edge.</summary>
    internal static int ProbeTones(int top) => StandardFormats.Describe(StandardFormats.Number(0, top, 0)).Carriers;

    /// <summary>
    /// Whether 48 kHz is enough to model the transmitter at high deviation, where the signal reaches past 24 kHz from the carrier: the same bursts
    /// measured at 48 kHz and with the audio taken to 192 kHz first.
    /// </summary>
    [Fact]
    public void Compare_the_meter_with_one_at_four_times_the_rate()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        using var file = new CapTableLabTests.ResumableCsv("meter-rate.csv", "topHz,driveDb,deviationKhz,khzAt48k,khzAt192k", fresh: true);
        var cells = (from top in new[] { 0, 7, 13 } from drive in new[] { 0, 3, 6, 9 } select (top, drive)).ToArray();
        var lines = new string[cells.Length][];
        Parallel.For(0, cells.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            double[] body = Burst(StandardFormats.Number(0, cells[i].top, 31), cells[i].drive, 60, 1, 0);
            double[] fine = LabMeter.FourTimes(body);
            lines[i] = new[] { 5.85, 8.0, 10.0, 12.75 }.Select(d => CapTableLabTests.Csv(
                $"{CapLabWave.TopHz[cells[i].top]},{cells[i].drive},{d},{LabMeter.WholeKhz(body, d):F3},{LabMeter.WholeKhz(fine, d, 4):F3}")).ToArray();
        });
        file.Add(lines.SelectMany(l => l));
    }
}

/// <summary>The FM model's meter (<see cref="PeakHandlingLab.FmOccupiedKhz(ReadOnlySpan{double}, double)"/>) with its buffers kept for each thread, and at a multiple of the sample rate.</summary>
internal static class LabMeter
{
    [ThreadStatic]
    private static Dictionary<int, (double[] Re, double[] Im, double[] Window, double[] Power, ComplexFft Fft)>? t_kept;

    /// <summary>The 99 percent occupied bandwidth of a whole burst, kHz: 8192 point (at 48 kHz) half-overlapped Hann frames. A body shorter than a frame is one window.</summary>
    public static double WholeKhz(ReadOnlySpan<double> body, double peakDeviationKhz, int rate = 1)
    {
        int size = 8192 * rate;
        if (body.Length < size)
        {
            return PeakHandlingLab.FmOccupiedKhz(body, peakDeviationKhz * 1000, 0, body.Length);
        }

        t_kept ??= [];
        if (!t_kept.TryGetValue(size, out var kept))
        {
            var hann = new double[size];
            for (int i = 0; i < size; i++)
            {
                hann[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / size));
            }

            t_kept[size] = kept = (new double[size], new double[size], hann, new double[size], new ComplexFft(size));
        }

        (double[] re, double[] im, double[] window, double[] power, ComplexFft fft) = kept;
        Array.Clear(power);
        double sampleRate = BurstRenderer.SampleRate * (double)rate;
        double step = 2 * Math.PI * peakDeviationKhz * 1000 / sampleRate;
        for (int start = 0; start + size <= body.Length; start += size / 2)
        {
            double phase = 0;
            for (int i = 0; i < size; i++)
            {
                phase += step * body[start + i];
                (double sin, double cos) = Math.SinCos(phase);
                re[i] = cos * window[i];
                im[i] = sin * window[i];
            }

            fft.Forward(re, im);
            for (int k = 0; k < size; k++)
            {
                power[k] += (re[k] * re[k]) + (im[k] * im[k]);
            }
        }

        double total = 0;
        foreach (double p in power)
        {
            total += p;
        }

        double inside = power[0];
        int half = 1;
        while (inside < 0.99 * total && half < size / 2)
        {
            inside += power[half] + power[size - half];
            half++;
        }

        return 2.0 * (half - 1) * sampleRate / size / 1000.0;
    }

    /// <summary>The audio at 192 kHz, by padding its spectrum.</summary>
    public static double[] FourTimes(double[] body)
    {
        int size = 1;
        while (size < body.Length)
        {
            size <<= 1;
        }

        var re = new double[size * 4];
        var im = new double[size * 4];
        var low = new double[size];
        var lowIm = new double[size];
        body.CopyTo(low, 0);
        new ComplexFft(size).Forward(low, lowIm);
        for (int k = 0; k < size; k++)
        {
            // The inverse by a forward transform of the conjugate; the result is real, so its real part is all that is needed.
            int to = k < size / 2 ? k : (size * 4) - size + k;
            re[to] = low[k];
            im[to] = -lowIm[k];
        }

        new ComplexFft(size * 4).Forward(re, im);
        var fine = new double[body.Length * 4];
        for (int i = 0; i < fine.Length; i++)
        {
            fine[i] = re[i] / size;
        }

        return fine;
    }
}
