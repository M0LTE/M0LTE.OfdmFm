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

        // The probe at each top. 64 symbols gives the steady figure by the table's method; 2, 4 and 6 are the lengths the design considers,
        // measured as one window because they are too short to average.
        var probe = new List<string> { "lastBin,topHz,tones,driveDb,rms,paprDb,khz64,khz2From0,khz4From0,khz6From0,worstSymbolKhz" };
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

    /// <summary>
    /// How far a sample of bursts reads over the table: every rung, varied headers, payloads and burst numbers, short and long bursts, at
    /// every low edge. Writes <c>spread.csv</c> into <c>SM_CAP_LAB_DIR</c>, a top at a time, and skips the tops already there. The maxima are
    /// those of the sample, not bounds.
    /// </summary>
    [Fact]
    public void Measure_spread_over_many_trials()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        const int Trials = 96;
        int[] drives = [-6, 0, 2, 3, 6, 9];
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new LabRows(lab.Value!);
        using var file = new ResumableCsv(
            "spread.csv", "firstBin,lastBin,topHz,driveDb,trials,khzMin,khzMean,khzMax,overRow,openingOver,onsetOver,short4Over,short8to16Over,long252Over");
        for (int top = 0; top < 16; top++)
        {
            if (file.Has(top))
            {
                continue;
            }

            int lastBin = CapLabWave.TopLastBins[top];
            var lines = new List<string>();
            foreach (int first in CapLabWave.LowFirstBins)
            {
                foreach (int drive in drives)
                {
                    double row = rows.At(top, drive);
                    double cap = rows.Cap(top, drive);
                    var got = new double[Trials, 6];
                    Parallel.For(0, Trials, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
                    {
                        int header = HeaderFormat(lastBin, i * 7 % 32);
                        double[] body = lab.Value!.Burst(first, lastBin, i % 32, drive, 64, 1 + i, i % 16, header);
                        int opening = CapLabWave.OpeningSymbols(CapLabWave.OpeningOf(lastBin)) * BurstRenderer.SymbolSamples;
                        got[i, 0] = PeakHandlingLab.FmOccupiedKhz(body);
                        got[i, 1] = PeakHandlingLab.FmOccupiedKhz(body, 5850.0, 0, opening) - cap;
                        got[i, 2] = PeakHandlingLab.FmOccupiedKhz(body, 5850.0, 0, 2400) - cap;
                        int symbols = new[] { 4, 8, 12, 16 }[i % 4];
                        int rung = Carrying(((i * 5) + (i / 32)) % 32, lastBin - first + 1, symbols);
                        double[] brief = lab.Value!.Burst(first, lastBin, rung, drive, symbols, 1 + i, i % 16, header);
                        got[i, 3] = symbols == 4 ? PeakHandlingLab.FmOccupiedKhz(brief) - cap : double.MinValue;
                        got[i, 4] = symbols != 4 ? PeakHandlingLab.FmOccupiedKhz(brief) - cap : double.MinValue;
                        got[i, 5] = i % 12 == 0
                            ? PeakHandlingLab.FmOccupiedKhz(lab.Value!.Burst(first, lastBin, i % 32, drive, 252, 1 + i, i % 16, header)) - cap
                            : double.MinValue;
                    });
                    double[] Column(int c) => Enumerable.Range(0, Trials).Select(i => got[i, c]).ToArray();
                    double[] whole = Column(0);
                    lines.Add(Csv(
                        $"{first},{lastBin},{CapLabWave.TopHz[top]},{drive},{Trials},{whole.Min():F3},{whole.Average():F3},{whole.Max():F3},{whole.Max() - row:F3},{Column(1).Max():F3},{Column(2).Max():F3},{Column(3).Max():F3},{Column(4).Max():F3},{Column(5).Max():F3}"));
                }
            }

            file.Add(lines);
        }
    }

    /// <summary>
    /// The clip filter of a drive offset against the table: total drives 1 to 9, every low edge, bursts of 4 to 64 symbols, sixteen trials
    /// (four at 64 symbols). The comparison is with the larger of the payload row and the opening row at the same total drive. Writes
    /// <c>clipfilter.csv</c>, a top at a time.
    /// </summary>
    [Fact]
    public void Measure_the_clip_filter()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        var lab = new ThreadLocal<CapLabWave>(() => new CapLabWave());
        var rows = new LabRows(lab.Value!);
        using var file = new ResumableCsv("clipfilter.csv", "firstBin,lastBin,topHz,driveDb,symbols,trials,khzMax,over,trialsOver004");
        for (int top = 0; top < 16; top++)
        {
            if (file.Has(top))
            {
                continue;
            }

            int lastBin = CapLabWave.TopLastBins[top];
            var lines = new List<string>();
            foreach (int first in CapLabWave.LowFirstBins)
            {
                for (int drive = 1; drive <= 9; drive++)
                {
                    foreach (int symbols in new[] { 4, 8, 12, 16, 64 })
                    {
                        var khz = new double[symbols == 64 ? 4 : 16];
                        Parallel.For(0, khz.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, t =>
                        {
                            int rung = Carrying(t % 2 == 0 ? 31 : t * 5 % 32, lastBin - first + 1, symbols);
                            khz[t] = PeakHandlingLab.FmOccupiedKhz(
                                lab.Value!.Burst(first, lastBin, rung, drive, symbols, 1 + t, t, HeaderFormat(lastBin, rung), clipFilter: true));
                        });
                        double cap = rows.Cap(top, drive);
                        lines.Add(Csv(
                            $"{first},{lastBin},{CapLabWave.TopHz[top]},{drive},{symbols},{khz.Length},{khz.Max():F3},{khz.Max() - cap:F3},{khz.Count(k => k - cap > 0.04)}"));
                    }
                }
            }

            file.Add(lines);
        }
    }

    /// <summary>
    /// The widest window of the provisional probe over every starting symbol, at four deviations, against the table row at the probe's drive.
    /// Writes <c>probe-windows.csv</c>.
    /// </summary>
    [Fact]
    public void Measure_probe_windows()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_CAP_LAB") != "1", "set SM_CAP_LAB=1 to measure the occupied-bandwidth tables");
        var lab = new CapLabWave();
        var rows = new LabRows(lab);
        using var file = new ResumableCsv("probe-windows.csv", "topHz,lastBin,deviationKhz,symbols,khzMax,startSymbol,rowKhz,over");
        for (int top = 0; top < 16; top++)
        {
            if (file.Has(top))
            {
                continue;
            }

            int lastBin = CapLabWave.TopLastBins[top];
            double drive = CapLabWave.ProbeDriveDb(lastBin - CapLabWave.FirstBin + 1);
            double[] body = lab.Probe(lastBin, 64);
            var lines = new List<string>();
            foreach (double deviation in new[] { 3.0, 4.0, 5.0, 5.85 })
            {
                double row = rows.At(top, drive, deviation);
                foreach (int symbols in new[] { 1, 2, 4, 6 })
                {
                    double[] windows = Enumerable.Range(0, 64 - symbols + 1)
                        .Select(s => PeakHandlingLab.FmOccupiedKhz(body, deviation * 1000, s * BurstRenderer.SymbolSamples, symbols * BurstRenderer.SymbolSamples))
                        .ToArray();
                    double widest = windows.Max();
                    lines.Add(Csv(
                        $"{CapLabWave.TopHz[top]},{lastBin},{deviation},{symbols},{widest:F3},{Array.IndexOf(windows, widest)},{row:F3},{widest - row:F3}"));
                }
            }

            file.Add(lines);
        }
    }

    // The first rung from this one that carries at least the payload's check in a burst this small.
    private static int Carrying(int rung, int tones, int symbols)
    {
        while ((int)(StandardFormats.Describe(rung).InfoBitsPerCarrier * tones * symbols) / 8 * 8 < 32)
        {
            rung++;
        }

        return rung;
    }

    /// <summary>
    /// The proposed sixteen rows without the guard: the present table's own figures for its eight bands, and for the new tops the same method
    /// rendered here (top rung, 211 Hz, one burst).
    /// </summary>
    private sealed class LabRows
    {
        private readonly double[] _x = CapLabWave.Drives.Select(d => OccupiedBandwidth.RmsDeviationKhz(d, 5.85) / 5.85).ToArray();
        private readonly double[][] _khz = new double[16][];

        public LabRows(CapLabWave lab)
        {
            for (int top = 0; top < 16; top++)
            {
                int band = Array.IndexOf(CapLabWave.OldBandTop, top);
                int lastBin = CapLabWave.TopLastBins[top];
                _khz[top] = CapLabWave.Drives.Select(d => band >= 0
                    ? OccupiedBandwidth.KhzAt(band, OccupiedBandwidth.RmsDeviationKhz(d, 5.85)) - OccupiedBandwidth.TotalGuardKhz
                    : PeakHandlingLab.FmOccupiedKhz(lab.Burst(CapLabWave.FirstBin, lastBin, 31, d, 64, 1, 0, HeaderFormat(lastBin, 31)))).ToArray();
            }
        }

        /// <summary>The top's own row at a drive, for a transmitter of this full-scale peak deviation.</summary>
        public double At(int top, double driveDb, double deviationKhz = 5.85)
        {
            double x = OccupiedBandwidth.RmsDeviationKhz(driveDb, deviationKhz) / 5.85;
            double[] y = _khz[top];
            if (x <= _x[0])
            {
                return y[0] * x / _x[0];
            }

            int i = 0;
            while (i < _x.Length - 2 && _x[i + 1] < x)
            {
                i++;
            }

            return y[i] + ((x - _x[i]) / (_x[i + 1] - _x[i]) * (y[i + 1] - y[i]));
        }

        /// <summary>The figure the cap would use: the larger of the top's row and its opening's row.</summary>
        public double Cap(int top, double driveDb) => Math.Max(At(top, driveDb), At(top <= 6 ? 0 : top <= 12 ? 7 : 13, driveDb));
    }

    // Rows are appended a top at a time, so a run that stops part way carries on from the tops already written.
    private sealed class ResumableCsv : IDisposable
    {
        private readonly StreamWriter _writer;
        private readonly HashSet<string> _done = [];

        public ResumableCsv(string name, string header)
        {
            string dir = Environment.GetEnvironmentVariable("SM_CAP_LAB_DIR") ?? ".";
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, name);
            bool exists = File.Exists(path);
            if (exists)
            {
                int column = Array.IndexOf(header.Split(','), "topHz");
                foreach (string line in File.ReadLines(path).Skip(1))
                {
                    _done.Add(line.Split(',')[column]);
                }
            }

            _writer = new StreamWriter(path, append: true);
            if (!exists)
            {
                _writer.WriteLine(header);
            }
        }

        public bool Has(int top) => _done.Contains(CapLabWave.TopHz[top].ToString(System.Globalization.CultureInfo.InvariantCulture));

        public void Add(IEnumerable<string> lines)
        {
            _writer.Write(string.Concat(lines.Select(l => l + "\n")));
            _writer.Flush();
        }

        public void Dispose() => _writer.Dispose();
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
