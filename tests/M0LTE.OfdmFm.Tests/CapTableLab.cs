using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Prints the occupied-bandwidth table the cap is built from: for each standard band, a burst of that band rendered at a range of total
/// drives, the root mean square of its body (opening included) and the 99 percent FM occupied bandwidth the peak lab's model gives at
/// 5.85 kHz of full-scale peak deviation. Not a test of a rule: the output is the table's evidence.
/// </summary>
public class CapTableLabTests
{
    [Fact]
    public void Print_the_table()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to print the occupied-bandwidth table");

        Hostile.Say("CAPHEAD band rung totalDrive extraDb rmsAudio fm99@5.85 fm99@5.0");
        for (int band = 0; band < 8; band++)
        {
            foreach (int rung in new[] { 31, 0 })
            {
                int format = (band * StandardFormats.Rungs) + rung;
                FormatSpec spec = StandardFormats.Describe(format);
                for (int extra = -30; extra <= 9; extra += 3)
                {
                    if (extra > 0 && spec.DriveDb > 0)
                    {
                        continue;
                    }

                    double totalDrive = spec.DriveDb + extra;
                    var renderer = new BurstRenderer { ExtraDriveDb = extra };
                    int symbols = 64;
                    byte[] datagram = SimRig.Datagram(1, 30);
                    byte[] packed = new byte[200_000];
                    int length = PayloadCodec.Pack(new PayloadPrelude(false, null, false, null), [new ReadOnlyMemory<byte>(datagram)], packed);
                    BurstHeader header = BurstHeader.Data(1, 2, format, symbols, 0);
                    float[] audio = new float[renderer.SamplesFor(format, symbols)];
                    renderer.RenderData(header, packed.AsSpan(0, length), audio);
                    int lead = renderer.LeadSamples;
                    var body = new double[audio.Length - lead];
                    for (int i = 0; i < body.Length; i++)
                    {
                        body[i] = audio[lead + i];
                    }

                    (double rms, _, _) = PeakHandlingLab.Levels(body);
                    double fm585 = PeakHandlingLab.FmOccupiedKhz(body);
                    double fm500 = PeakHandlingLab.FmOccupiedKhz(body, 5000.0);
                    Hostile.Say(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"CAPROW {band} {rung} {totalDrive:F0} {extra} {rms:F6} {fm585:F3} {fm500:F3}"));
                }
            }
        }
    }

    /// <summary>
    /// The sixteen tops, the four low edges and the probe (#158), by the same method: the same FM model over the whole body at 5.85 kHz of
    /// full-scale peak deviation, the same drives, a payload of 64 symbols. Writes one CSV into the directory <c>SM_CAP_LAB_DIR</c> names (or
    /// the working directory) for each kind of measurement. All figures are the model's own, without the table's guard.
    /// </summary>
    [Fact]
    public void Measure_sixteen_tops_low_edges_and_probe()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        string dir = Environment.GetEnvironmentVariable("SM_CAP_LAB_DIR") ?? ".";
        Directory.CreateDirectory(dir);
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var options = new ParallelOptions { MaxDegreeOfParallelism = 5 };

        // Trial 0 is the present table's own method: the top rung, datagram 1, burst 0. The rest vary the rung, the payload and the burst number.
        int[] rungs = [31, 0, 4, 12, 20, 26, 31, 31];
        var table = new (double Rms, double Khz)[4, 16, 17, 8];
        var cells = new List<(int Low, int Top, int Drive, int Trial)>();
        for (int low = 0; low < 4; low++)
        {
            for (int top = 0; top < 16; top++)
            {
                for (int d = 0; d < CapLabWave.Drives.Length; d++)
                {
                    for (int trial = 0; trial < rungs.Length; trial++)
                    {
                        cells.Add((low, top, d, trial));
                    }
                }
            }
        }

        Parallel.ForEach(cells, options, cell =>
        {
            int lastBin = CapLabWave.TopLastBins[cell.Top];
            int rung = rungs[cell.Trial];
            double[] body = lab.Value!.Burst(
                CapLabWave.LowFirstBins[cell.Low], lastBin, rung, CapLabWave.Drives[cell.Drive], 64, cell.Trial + 1, cell.Trial, HeaderFormat(lastBin, rung));
            (double rms, _, _) = PeakHandlingLab.Levels(body);
            table[cell.Low, cell.Top, cell.Drive, cell.Trial] = (rms, PeakHandlingLab.FmOccupiedKhz(body));
        });

        var lines = new List<string> { "firstBin,lastBin,topHz,driveDb,rms,khz,khzMin,khzMean,khzMax" };
        for (int low = 0; low < 4; low++)
        {
            for (int top = 0; top < 16; top++)
            {
                for (int d = 0; d < CapLabWave.Drives.Length; d++)
                {
                    double[] khz = Enumerable.Range(0, rungs.Length).Select(t => table[low, top, d, t].Khz).ToArray();
                    lines.Add(Csv(
                        $"{CapLabWave.LowFirstBins[low]},{CapLabWave.TopLastBins[top]},{CapLabWave.TopHz[top]},{CapLabWave.Drives[d]},{table[low, top, d, 0].Rms:F6},{khz[0]:F3},{khz.Min():F3},{khz.Average():F3},{khz.Max():F3}"));
                }
            }
        }

        File.WriteAllLines(Path.Combine(dir, "bursts.csv"), lines);
        Hostile.Say($"CAPLAB bursts {lines.Count - 1}");

        // The opening window of the same bursts, as the cap proof measures it, and the 50 ms onset, and whole bursts of other lengths.
        var openings = new System.Collections.Concurrent.ConcurrentDictionary<(int, int, int), string>();
        Parallel.For(0, 4 * 16 * CapLabWave.Drives.Length, options, i =>
        {
            int d = i % CapLabWave.Drives.Length;
            int top = i / CapLabWave.Drives.Length % 16;
            int low = i / CapLabWave.Drives.Length / 16;
            int lastBin = CapLabWave.TopLastBins[top];
            int first = CapLabWave.LowFirstBins[low];
            double drive = CapLabWave.Drives[d];
            double[] body = lab.Value!.Burst(first, lastBin, 31, drive, 64, 1, 0, HeaderFormat(lastBin, 31));
            int opening = CapLabWave.OpeningSymbols(CapLabWave.OpeningOf(lastBin)) * BurstRenderer.SymbolSamples;
            double window = PeakHandlingLab.FmOccupiedKhz(body, 5850.0, 0, opening);
            double onset = PeakHandlingLab.FmOccupiedKhz(body, 5850.0, 0, 2400);
            var whole = new List<double>();
            foreach (int symbols in new[] { 4, 16, 252 })
            {
                whole.Add(PeakHandlingLab.FmOccupiedKhz(lab.Value!.Burst(first, lastBin, 31, drive, symbols, 1, 0, HeaderFormat(lastBin, 31))));
            }

            openings[(low, top, d)] = Csv(
                $"{first},{lastBin},{CapLabWave.TopHz[top]},{CapLabWave.Drives[d]},{window:F3},{onset:F3},{whole[0]:F3},{whole[1]:F3},{whole[2]:F3}");
        });
        File.WriteAllLines(
            Path.Combine(dir, "openings.csv"),
            openings.OrderBy(o => o.Key).Select(o => o.Value).Prepend("firstBin,lastBin,topHz,driveDb,openingKhz,onset50msKhz,burst4Khz,burst16Khz,burst252Khz"));
        Hostile.Say($"CAPLAB openings {openings.Count}");

        // A drive offset above zero is rendered with the clip filter, which sets the level by the peak: measured for comparison with the table.
        var clipped = new System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int), string>();
        Parallel.For(0, 16 * 9 * 2 * 3, options, i =>
        {
            int symbols = new[] { 8, 16, 64 }[i % 3];
            int rung = i / 3 % 2 == 0 ? 31 : 0;
            int drive = (i / 6 % 9) + 1;
            int top = i / 54;
            int lastBin = CapLabWave.TopLastBins[top];
            double[] body = lab.Value!.Burst(CapLabWave.FirstBin, lastBin, rung, drive, symbols, 1, 0, HeaderFormat(lastBin, rung), clipFilter: true);
            (double rms, _, _) = PeakHandlingLab.Levels(body);
            clipped[(top, drive, rung, symbols)] = Csv(
                $"{lastBin},{CapLabWave.TopHz[top]},{drive},{rung},{symbols},{rms:F6},{PeakHandlingLab.FmOccupiedKhz(body):F3}");
        });
        File.WriteAllLines(
            Path.Combine(dir, "clipfilter.csv"),
            clipped.OrderBy(o => o.Key).Select(o => o.Value).Prepend("lastBin,topHz,driveDb,rung,symbols,rms,khz"));
        Hostile.Say($"CAPLAB clipfilter {clipped.Count}");

        // The probe at each top. 64 symbols gives the steady figure by the table's method; 2, 4 and 6 are the lengths the design considers,
        // measured as one window because they are too short to average.
        var probe = new List<string> { "lastBin,topHz,tones,driveDb,rms,paprDb,khz64,khz2,khz4,khz6,worstSymbolKhz" };
        CapLabWave wave = lab.Value!;
        for (int top = 0; top < 16; top++)
        {
            int lastBin = CapLabWave.TopLastBins[top];
            int tones = lastBin - CapLabWave.FirstBin + 1;
            double[] body = wave.Probe(lastBin, 64);
            (double rms, _, double papr) = PeakHandlingLab.Levels(body);
            double Window(int symbols)
            {
                double[] p = wave.Probe(lastBin, symbols);
                return PeakHandlingLab.FmOccupiedKhz(p, 5850.0, 0, p.Length);
            }

            double worst = Enumerable.Range(0, 64).Max(s => PeakHandlingLab.FmOccupiedKhz(body, 5850.0, s * BurstRenderer.SymbolSamples, BurstRenderer.SymbolSamples));
            probe.Add(Csv(
                $"{lastBin},{CapLabWave.TopHz[top]},{tones},{CapLabWave.ProbeDriveDb(tones):F3},{rms:F6},{papr:F2},{PeakHandlingLab.FmOccupiedKhz(body):F3},{Window(2):F3},{Window(4):F3},{Window(6):F3},{worst:F3}"));
        }

        File.WriteAllLines(Path.Combine(dir, "probe.csv"), probe);
        Hostile.Say($"CAPLAB probe {probe.Count - 1}");
    }

    // The header only sets the bits of the header's symbols: the library format of the same opening and rung stands in for one it does not have.
    private static int HeaderFormat(int lastBin, int rung) => CapLabWave.OpeningOf(lastBin) switch
    {
        FormatOpening.Full => rung,
        FormatOpening.UpTo3000Hz => (4 * StandardFormats.Rungs) + rung,
        _ => (6 * StandardFormats.Rungs) + rung,
    };

    private static string Csv(FormattableString row) => row.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
