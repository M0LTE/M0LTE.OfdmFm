using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The station vectors in use are the prototype's except where counting dead carriers as nothing, and holding a format to its header, changed the answer (M0LTE.OfdmFm#158, 23 December 2026). The
/// prototype's own files are kept beside them. This proves the two differ only in the entries recorded in station_vectors_changed.txt, each by the amount recorded there, and that every margin
/// moved down and every recommendation to a slower format: a later change to the vectors cannot hide inside this one.
/// </summary>
public class PinnedVectorChangeTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Fact]
    public void The_Vectors_Differ_From_The_Prototypes_Only_In_The_Recorded_Entries_And_Only_Downward()
    {
        var found = new List<string>();
        int margins = 0;
        int recommendations = 0;

        JsonElement was = StationVectorFile.PrototypeFunctions;
        JsonElement now = StationVectorFile.Functions;
        foreach (string same in new[] { "count", "margins", "rate_thousandths", "round3_thousandths", "gmi_check" })
        {
            now.GetProperty(same).GetRawText().Should().Be(was.GetProperty(same).GetRawText(), same);
        }

        double[] steps = was.GetProperty("margins").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        JsonElement[] wasCases = was.GetProperty("cases").EnumerateArray().ToArray();
        JsonElement[] nowCases = now.GetProperty("cases").EnumerateArray().ToArray();
        nowCases.Length.Should().Be(wasCases.Length);
        for (int p = 0; p < wasCases.Length; p++)
        {
            foreach (string same in new[] { "kind", "drive", "cap", "formats" })
            {
                nowCases[p].GetProperty(same).GetRawText().Should().Be(wasCases[p].GetProperty(same).GetRawText(), "profile {0} {1}", p, same);
            }

            int[] formats = wasCases[p].GetProperty("formats").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            double[] a = wasCases[p].GetProperty("margins").EnumerateArray().Select(e => e.GetDouble()).ToArray();
            double[] b = nowCases[p].GetProperty("margins").EnumerateArray().Select(e => e.GetDouble()).ToArray();
            b.Length.Should().Be(a.Length);
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    b[i].Should().BeLessThan(a[i], "a margin only ever falls when weak carriers count for less: profile {0} format {1}", p, formats[i]);
                    margins++;
                    found.Add(string.Create(Inv, $"margin profile {p} format {formats[i]} prototype {Text(a[i])} now {Text(b[i])}"));
                }
            }

            int cap = wasCases[p].GetProperty("cap").GetInt32();
            int[] ra = wasCases[p].GetProperty("recommend").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            int[] rb = nowCases[p].GetProperty("recommend").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            rb.Length.Should().Be(ra.Length);
            for (int k = 0; k < ra.Length; k++)
            {
                if (ra[k] != rb[k])
                {
                    StandardFormats.Rate(FirstList.Old(rb[k])).Should().BeLessThan(StandardFormats.Rate(FirstList.Old(ra[k])), "a recommendation only ever moves to a slower format: profile {0}", p);
                    recommendations++;
                    found.Add(string.Create(Inv, $"recommend profile {p} margin {Text(steps[k / 2])} {(k % 2 == 1 ? "ceiling " + cap.ToString(Inv) : "no ceiling")} prototype {ra[k]} now {rb[k]}"));
                }
            }
        }

        JsonElement[] wasExtra = was.GetProperty("extra").EnumerateArray().ToArray();
        JsonElement[] nowExtra = now.GetProperty("extra").EnumerateArray().ToArray();
        nowExtra.Length.Should().Be(wasExtra.Length);
        for (int i = 0; i < wasExtra.Length; i++)
        {
            nowExtra[i].GetProperty("profile").GetInt32().Should().Be(wasExtra[i].GetProperty("profile").GetInt32());
            nowExtra[i].GetProperty("margin").GetDouble().Should().Be(wasExtra[i].GetProperty("margin").GetDouble());
            foreach (string field in new[] { "winner", "at_winner", "below_winner" })
            {
                int a = wasExtra[i].GetProperty(field).GetInt32();
                int b = nowExtra[i].GetProperty(field).GetInt32();
                if (a != b)
                {
                    StandardFormats.Rate(FirstList.Old(b)).Should().BeLessThan(StandardFormats.Rate(FirstList.Old(a)));
                    found.Add(string.Create(Inv, $"extra profile {wasExtra[i].GetProperty("profile").GetInt32()} margin {Text(wasExtra[i].GetProperty("margin").GetDouble())} {field} prototype {a} now {b}"));
                }
            }
        }

        // the recorded scenarios: none differs (a difference would be found here and is not in the recorded list)
        JsonElement[] wasScenarios = StationVectorFile.PrototypeScenarios.GetProperty("scenarios").EnumerateArray().ToArray();
        JsonElement[] nowScenarios = StationVectorFile.Scenarios.GetProperty("scenarios").EnumerateArray().ToArray();
        nowScenarios.Length.Should().Be(wasScenarios.Length);
        for (int s = 0; s < wasScenarios.Length; s++)
        {
            string name = wasScenarios[s].GetProperty("name").GetString()!;
            if (nowScenarios[s].GetRawText() == wasScenarios[s].GetRawText())
            {
                continue;
            }

            JsonElement[] wasCalls = wasScenarios[s].GetProperty("calls").EnumerateArray().ToArray();
            JsonElement[] nowCalls = nowScenarios[s].GetProperty("calls").EnumerateArray().ToArray();
            nowCalls.Length.Should().Be(wasCalls.Length);
            for (int c = 0; c < wasCalls.Length; c++)
            {
                if (nowCalls[c].GetRawText() == wasCalls[c].GetRawText())
                {
                    continue;
                }

                foreach (JsonProperty property in wasCalls[c].EnumerateObject())
                {
                    if (property.Name is not ("ret" or "state"))
                    {
                        nowCalls[c].GetProperty(property.Name).GetRawText().Should().Be(property.Value.GetRawText(), "{0} call {1} {2}", name, c, property.Name);
                    }
                }

                foreach (JsonProperty property in wasCalls[c].GetProperty("state").EnumerateObject())
                {
                    if (property.Name is not ("recommended" or "told"))
                    {
                        nowCalls[c].GetProperty("state").GetProperty(property.Name).GetRawText().Should().Be(property.Value.GetRawText(), "{0} call {1} state {2}", name, c, property.Name);
                    }
                }

                int a = wasCalls[c].GetProperty("ret")[0].GetInt32();
                int b = nowCalls[c].GetProperty("ret")[0].GetInt32();
                nowCalls[c].GetProperty("ret")[1].GetBoolean().Should().Be(wasCalls[c].GetProperty("ret")[1].GetBoolean());
                wasCalls[c].GetProperty("state").GetProperty("recommended").GetInt32().Should().Be(a);
                wasCalls[c].GetProperty("state").GetProperty("told").GetInt32().Should().Be(a);
                nowCalls[c].GetProperty("state").GetProperty("recommended").GetInt32().Should().Be(b);
                nowCalls[c].GetProperty("state").GetProperty("told").GetInt32().Should().Be(b);
                FirstList.Old(b).Should().Be(StandardFormats.FirstContact);
                StandardFormats.Rate(FirstList.Old(a)).Should().BeLessThan(StandardFormats.Rate(FirstList.Old(b)), "the prototype named a format slower than first contact");
                found.Add(string.Create(Inv, $"scenario {name} call {c} report, recommended and told prototype {a} now {b}"));
            }
        }

        found.Should().Equal(StationVectorFile.RecordedChanges, "the recorded list is every difference, in order, and nothing else");
        margins.Should().Be(1632, "of 8280");
        recommendations.Should().Be(13, "of 1656");
        found.Count.Should().Be(1632 + 13 + 1);
    }

    // a double as the recorded list writes it: the shortest text that reads back as the same double, always with a decimal point
    private static string Text(double v)
    {
        string s = v.ToString("R", Inv);
        return s.Contains('.') || s.Contains('E') ? s : s + ".0";
    }
}
