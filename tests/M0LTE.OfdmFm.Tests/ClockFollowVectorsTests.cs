using System.Globalization;
using System.Text;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The library's own values for the BPSK and QPSK vector cases (<see cref="ClockFollowVectors"/>): that the file covers exactly those cases, how its outcomes stand
/// against the prototype's, and the command that writes it.
/// </summary>
public class ClockFollowVectorsTests
{
    private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    [Fact]
    public void The_File_Holds_Every_BPSK_And_QPSK_Case_And_No_Other()
    {
        int payload = PayloadReceiverTests.AllCases.Count(c => c.BitsPerCarrier <= PayloadPass.ClockFollowedBits);
        int tracked = TrackedVectors.Cases.Value.Count(c => c.BitsPerCarrier <= PayloadPass.ClockFollowedBits);
        payload.Should().BeGreaterThan(5);
        tracked.Should().BeGreaterThan(5);
        ClockFollowVectors.PayloadCount.Should().Be(payload);
        ClockFollowVectors.TrackedCount.Should().Be(tracked);
        foreach (PayloadReceiverTests.Case c in PayloadReceiverTests.AllCases)
        {
            (ClockFollowVectors.Payload(c.Index) is not null).Should().Be(c.BitsPerCarrier <= PayloadPass.ClockFollowedBits, c.Name);
        }

        foreach (TrackedCase c in TrackedVectors.Cases.Value)
        {
            (ClockFollowVectors.Tracked(c.Index) is not null).Should().Be(c.BitsPerCarrier <= PayloadPass.ClockFollowedBits, c.Name);
        }
    }

    [Fact]
    public void No_Case_The_Prototype_Decoded_Is_Lost()
    {
        // The clock filter may decode what the prototype's follower lost; it must lose nothing the prototype decoded.
        foreach (PayloadReceiverTests.Case c in PayloadReceiverTests.AllCases.Where(c => c.PrototypeCheck))
        {
            c.Check.Should().BeTrue(c.Name);
        }

        foreach (TrackedCase c in TrackedVectors.Cases.Value.Where(c => c.PrototypeCheck))
        {
            c.Check.Should().BeTrue(c.Name);
            c.Payload.Should().Equal(c.PrototypePayload, c.Name);
        }
    }

    [Fact]
    public void The_Tracked_Cases_That_Decode_Settle_In_No_More_Passes_Than_The_Prototype_Took()
    {
        foreach (TrackedCase c in TrackedVectors.Cases.Value.Where(c => c.Check && c.BitsPerCarrier <= PayloadPass.ClockFollowedBits))
        {
            c.SymbolPasses.Should().BeLessThanOrEqualTo(c.PrototypeSymbolPasses, c.Name);
        }
    }

    /// <summary>Writes the file from this build. Set <c>SM_CLOCK_VECTORS_OUT</c> to where it goes (the source tree's Vectors folder), then build again: see <see cref="ClockFollowVectors"/>.</summary>
    [Fact]
    public void Write()
    {
        string? path = Environment.GetEnvironmentVariable("SM_CLOCK_VECTORS_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "set SM_CLOCK_VECTORS_OUT to write the library's own vector values");
        var text = new StringBuilder();
        text.Append("{\n  \"note\": \"This library's own values for the BPSK and QPSK vector cases, whose payload timing is the library's and not the prototype's. Written by ClockFollowVectorsTests.Write; see ClockFollowVectors.cs.\",\n  \"payload\": [\n");
        var receiver = new PayloadReceiver { Layout = PrototypeOpening.Layout };
        var payload = new byte[8000];
        var entries = new List<string>();
        var candidate = new byte[2 * 333];
        var re = new double[4][];
        var im = new double[4][];
        foreach (PayloadReceiverTests.Case c in PayloadReceiverTests.AllCases.Where(c => c.BitsPerCarrier <= PayloadPass.ClockFollowedBits))
        {
            PayloadReceiveResult r = c.Run(receiver, payload);
            FormatSpec spec = StandardFormats.Describe(c.Header.Format);
            var loading = new byte[333];
            loading.AsSpan(0, spec.Carriers).Fill((byte)spec.ConstellationBits);
            int bits = spec.ConstellationBits;
            int per = spec.Carriers * bits;

            // The decided bits, from the decided symbols: each carrier's point matched against the point each bit pattern maps to.
            for (int pattern = 0; pattern < 1 << bits; pattern++)
            {
                for (int i = 0; i < per; i++)
                {
                    candidate[i] = (byte)((pattern >> (bits - 1 - (i % bits))) & 1);
                }

                re[pattern] = new double[333];
                im[pattern] = new double[333];
                Constellation.MapSymbol(candidate.AsSpan(0, per), loading, re[pattern], im[pattern]);
            }

            var decided = new byte[c.Header.PayloadSymbols * per];
            for (int s = 0; s < c.Header.PayloadSymbols; s++)
            {
                for (int k = 0; k < spec.Carriers; k++)
                {
                    int found = -1;
                    for (int pattern = 0; pattern < 1 << bits; pattern++)
                    {
                        if (receiver.DecidedReal[(s * 333) + k] == re[pattern][k] && receiver.DecidedImaginary[(s * 333) + k] == im[pattern][k])
                        {
                            found = pattern;
                        }
                    }

                    found.Should().BeGreaterThanOrEqualTo(0, c.Name);
                    for (int b = 0; b < bits; b++)
                    {
                        decided[(s * per) + (k * bits) + b] = (byte)((found >> (bits - 1 - b)) & 1);
                    }
                }
            }

            entries.Add($"    {{\"case\": {c.Index}, \"converged\": {(r.AllBlocksSatisfied ? "true" : "false")}, \"check\": {(r.CheckPassed ? "true" : "false")}, \"guarded\": {r.GuardedCarriers}, \"sudden\": {(receiver.Sudden ? "true" : "false")}, \"payload\": \"{Convert.ToHexString(payload.AsSpan(0, r.PayloadBytes))}\", \"coded_bits\": {decided.Length},\n"
                + $"     \"delays\": [{string.Join(", ", receiver.Delays.ToArray().Select(v => $"\"{R(v)}\""))}],\n"
                + $"     \"miss\": [{string.Join(", ", receiver.Miss.ToArray().Select(v => $"\"{R(v)}\""))}],\n"
                + $"     \"quality\": [{string.Join(", ", receiver.Quality.ToArray().Select(v => $"\"{R(v)}\""))}],\n"
                + $"     \"decided\": \"{LinkVectorFile.Hex(decided)}\"}}");
        }

        text.Append(string.Join(",\n", entries)).Append("\n  ],\n  \"tracked\": [\n");
        entries.Clear();
        var tracked = new TrackedReceiver { Layout = PrototypeOpening.Layout };
        var big = new byte[20000];
        foreach (TrackedCase c in TrackedVectors.Cases.Value.Where(c => c.BitsPerCarrier <= PayloadPass.ClockFollowedBits))
        {
            PayloadReceiveResult r = tracked.Receive(c.Capture, c.Start, c.Header, c.HeaderBits, big);
            entries.Add($"    {{\"case\": {c.Index}, \"converged\": {(r.AllBlocksSatisfied ? "true" : "false")}, \"check\": {(r.CheckPassed ? "true" : "false")}, \"passes\": {tracked.Passes}, \"symbol_passes\": {tracked.SymbolPasses}, \"payload\": \"{Convert.ToHexString(big.AsSpan(0, r.PayloadBytes))}\",\n"
                + $"     \"curve\": [{string.Join(", ", tracked.Curve.ToArray().Select(v => $"\"{R(v)}\""))}]}}");
        }

        text.Append(string.Join(",\n", entries)).Append("\n  ]\n}\n");
        File.WriteAllText(path!, text.ToString());
    }
}
