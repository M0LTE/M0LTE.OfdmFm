using System.Numerics;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A small model of the format number, written from the tables of docs/dev/on-air-change-158.md and docs/adaptation-protocol.md and from nothing in the
/// library, and the library checked against it for all 2048 formats: the tone set, the tone count, the opening, the information and coded bit counts at
/// every burst length, the rate, and "one step slower". It is the independent check on the vectors this library froze for the tone sets the prototype
/// never had.
/// </summary>
public class FormatModelTests
{
    // Part 1 of the design, "The format number": the low edges and the top edges, as transform bins of 23.4375 Hz.
    private static readonly int[] LowBin = [9, 13, 17, 21];
    private static readonly int[] TopBin = [341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42];
    private static readonly double[] TopNameHz = [8000, 6500, 5750, 5000, 4500, 4000, 3500, 3000, 2750, 2500, 2250, 2000, 1750, 1500, 1250, 1000];

    // The 32 rate steps of the protocol document: the constellation and the drive each has. Information bits a tone are 0.2 x 46.5^(k/31).
    private static readonly int[] StepBits = [1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 4, 4, 4, 4, 4, 4, 6, 6, 6, 8, 8, 10, 10, 10, 10];
    private static readonly int[] StepDriveDb = [6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 3, 3, 3, 3, 3, 0, 0, 0, 0, 0, 0];

    private const double BinHz = 48000.0 / 2048;
    private const double SymbolSeconds = 2112.0 / 48000;

    private sealed record Model(int Number, int Low, int Top, int Step, int FirstBin, int LastBin)
    {
        public int Tones => LastBin - FirstBin + 1;

        public double Eta => Step == 0 ? 0.2 : Step == 31 ? 9.3 : 0.2 * Math.Pow(46.5, Step / 31.0);

        // The opening follows from the top edge: up to 1.5 kHz, up to 3 kHz, or the full band.
        public FormatOpening Opening => TopNameHz[Top] <= 1500 ? FormatOpening.UpTo1500Hz : TopNameHz[Top] <= 3000 ? FormatOpening.UpTo3000Hz : FormatOpening.Full;

        public double Kbit => Eta * Tones / SymbolSeconds / 1000;

        /// <summary>The step's bits a tone, times tones, times payload symbols, rounded down to a whole byte. Exact for the two steps whose bits a tone are rational.</summary>
        public int InfoBits(int symbols)
        {
            if (Step == 0)
            {
                return (int)(new BigInteger(Tones) * symbols / 5) / 8 * 8;
            }

            if (Step == 31)
            {
                return (int)(new BigInteger(93) * Tones * symbols / 10) / 8 * 8;
            }

            double bits = Eta * Tones * symbols;
            (Math.Abs(bits - Math.Round(bits)) > 1e-8).Should().BeTrue("the model's rounding down must not sit on a whole number (format {0}, {1} symbols)", Number, symbols);
            return (int)Math.Floor(bits) / 8 * 8;
        }

        public int CodedBits(int symbols) => Tones * StepBits[Step] * symbols;
    }

    private static Model Of(int number)
    {
        int low = number / 512;
        int top = number / 32 % 16;
        int step = number % 32;
        return new Model(number, low, top, step, LowBin[low], TopBin[top]);
    }

    [Fact]
    public void The_Tables_Are_The_Designs()
    {
        // The frequencies the design gives beside the bins, to the hertz: 211, 305, 398 and 492 Hz, and each top's last bin is the last at or below its name.
        new[] { 211, 305, 398, 492 }.Should().Equal(LowBin.Select(b => (int)Math.Round(b * BinHz)));
        for (int t = 0; t < 16; t++)
        {
            (TopBin[t] * BinHz).Should().BeLessThanOrEqualTo(TopNameHz[t]);
            ((TopBin[t] + 1) * BinHz).Should().BeGreaterThan(TopNameHz[t]);
        }

        // The fewest tones: 492 to 1000 Hz.
        Enumerable.Range(0, 2048).Min(n => Of(n).Tones).Should().Be(22);
        Of(StandardFormats.Number(3, 15, 0)).Tones.Should().Be(22);
        Enumerable.Range(0, 2048).Max(n => Of(n).Tones).Should().Be(333);

        // The step table agrees with the rule it was written from: BPSK under 0.4 bits a tone, then the smallest constellation at a code rate of 0.8 or
        // less; 6 dB of drive up to 2.5 bits a tone, 3 dB up to 5, none above.
        for (int k = 0; k < 32; k++)
        {
            double eta = Of(k).Eta;
            int bits = eta < 0.4 ? 1 : new[] { 2, 4, 6, 8, 10 }.FirstOrDefault(m => eta / m <= 0.8, 10);
            StepBits[k].Should().Be(bits, "step {0}", k);
            StepDriveDb[k].Should().Be(eta <= 2.5 ? 6 : eta <= 5.0 ? 3 : 0, "step {0}", k);
        }
    }

    [Fact]
    public void Every_Format_Has_The_Models_Tones_Opening_Rate_And_Step()
    {
        StandardFormats.Count.Should().Be(2048);
        var distinctRates = new HashSet<long>();
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            Model m = Of(n);
            FormatSpec s = StandardFormats.Describe(n);
            s.Number.Should().Be(n);
            StandardFormats.Number(m.Low, m.Top, m.Step).Should().Be(n);
            s.Low.Should().Be(m.Low, "format {0}", n);
            s.Top.Should().Be(m.Top, "format {0}", n);
            s.Rung.Should().Be(m.Step, "format {0}", n);
            s.FirstBin.Should().Be(m.FirstBin, "format {0}", n);
            s.LastBin.Should().Be(m.LastBin, "format {0}", n);
            s.FirstCarrier.Should().Be(m.FirstBin - 9, "format {0}", n);
            s.Carriers.Should().Be(m.Tones, "format {0}", n);
            s.TopHz.Should().Be(TopNameHz[m.Top], "format {0}", n);
            s.LowHz.Should().Be(m.FirstBin * BinHz, "format {0}", n);
            s.Opening.Should().Be(m.Opening, "format {0}", n);
            s.ConstellationBits.Should().Be(StepBits[m.Step], "format {0}", n);
            s.DriveDb.Should().Be(StepDriveDb[m.Step], "format {0}", n);
            s.InfoBitsPerCarrier.Should().BeApproximately(m.Eta, 1e-13, "format {0}", n);
            s.CodeRate.Should().BeApproximately(m.Eta / StepBits[m.Step], 1e-13, "format {0}", n);
            s.KbitPerSecond.Should().BeApproximately(m.Kbit, 1e-9 * m.Kbit, "format {0}", n);
            StandardFormats.Rate(n).Should().Be(s.KbitPerSecond);
            distinctRates.Add(StandardFormats.RateInThousandths(n));

            // The opening always starts at the first tone and reaches at least the payload's last.
            (9 + HeaderReader.OpeningCarriers(s.Opening) - 1).Should().BeGreaterThanOrEqualTo(m.LastBin, "format {0}: the opening covers the payload", n);
        }

        // The design counts 1873 distinct rates among the 2048.
        distinctRates.Count.Should().Be(1873);
    }

    [Fact]
    public void Every_Format_Carries_The_Models_Information_And_Coded_Bits_At_Every_Length()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, StandardFormats.Count, n =>
        {
            Model m = Of(n);
            FormatSpec s = StandardFormats.Describe(n);
            for (int symbols = 4; symbols <= StandardFormats.MaxSymbols; symbols += 4)
            {
                int info = StandardFormats.InfoBits(n, symbols);
                if (info != m.InfoBits(symbols))
                {
                    failures.Add($"format {n} at {symbols} symbols: {info} information bits, the model {m.InfoBits(symbols)}");
                }

                if (s.Carriers * s.ConstellationBits * symbols != m.CodedBits(symbols))
                {
                    failures.Add($"format {n} at {symbols} symbols: coded bits");
                }

                if (PayloadCodec.Capacity(n, symbols) != (m.InfoBits(symbols) - 32) >> 3)
                {
                    failures.Add($"format {n} at {symbols} symbols: capacity");
                }
            }
        });

        failures.Should().BeEmpty();
    }

    [Fact]
    public void One_Step_Slower_Keeps_The_Edges_And_Ends_At_The_Most_Robust_Format()
    {
        Model robust = Of(416);
        (robust.Low, robust.Top, robust.Step).Should().Be((0, 13, 0), "the most robust format is low 0, top 1.5 kHz, step 0: number 416");
        StandardFormats.MostRobust.Should().Be(416);
        StandardFormats.FirstContact.Should().Be(416);
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            Model m = Of(n);
            for (int steps = 0; steps <= 34; steps++)
            {
                int expected = steps <= m.Step
                    ? n - steps
                    : robust.Kbit <= m.Kbit ? 416 : n - m.Step;
                StandardFormats.Slower(n, steps).Should().Be(expected, "format {0} by {1}", n, steps);
            }
        }
    }

    [Fact]
    public void The_First_Lists_256_Formats_Are_Low_Edge_0_And_Its_Eight_Tops()
    {
        // Version 0's bands reached 8, 6.5, 5, 4, 3, 2, 1.5 and 1 kHz.
        double[] oldTops = [8000, 6500, 5000, 4000, 3000, 2000, 1500, 1000];
        int count = 0;
        for (int n = 0; n < StandardFormats.Count; n++)
        {
            Model m = Of(n);
            bool first = m.Low == 0 && oldTops.Contains(TopNameHz[m.Top]);
            FirstList.Has(n).Should().Be(first, "format {0}", n);
            if (first)
            {
                int old = (32 * Array.IndexOf(oldTops, TopNameHz[m.Top])) + m.Step;
                FirstList.Old(old).Should().Be(n);
                count++;
            }
        }

        count.Should().Be(256);
        FirstList.Old(192).Should().Be(416, "the first-contact format was 192");
    }
}
