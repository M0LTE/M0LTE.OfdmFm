using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A measurement, not a test: every margin and recommendation of the prototype's function vectors that this library no longer gives, one line each, so that what a rule change moves can be
/// listed before any vector is regenerated. Set SM_VECTOR_INVENTORY=1.
/// </summary>
public class PinnedVectorInventory
{
    private static readonly double[] MarginSteps = [0.0, 1.5, 3.0, 6.0];

    [Fact]
    public void Inventory()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_VECTOR_INVENTORY") != "1", "set SM_VECTOR_INVENTORY=1");
        var cases = StationVectorFile.Functions.GetProperty("cases").EnumerateArray().ToArray();
        int margins = 0;
        int marginsMoved = 0;
        int recommends = 0;
        int recommendsMoved = 0;
        for (int index = 0; index < cases.Length; index++)
        {
            var c = cases[index];
            string kind = c.GetProperty("kind").GetString()!;
            double drive = c.GetProperty("drive").GetDouble();
            int cap = c.GetProperty("cap").OldFormat();
            ReadOnlySpan<double> profile = StationVectorFile.Profile(index);
            int dead = 0;
            double min = double.PositiveInfinity;
            double max = double.NegativeInfinity;
            foreach (double q in profile)
            {
                double db = 10 * Math.Log10(Math.Max(q, 1e-30));
                min = Math.Min(min, db);
                max = Math.Max(max, db);
                if (db < -10)
                {
                    dead++;
                }
            }

            var formats = c.GetProperty("formats").EnumerateArray().Select(e => e.OldFormat()).ToArray();
            var expectedMargins = c.GetProperty("margins").EnumerateArray().Select(e => e.GetDouble()).ToArray();
            for (int i = 0; i < formats.Length; i++)
            {
                margins++;
                double got = StandardFormats.MarginDb(formats[i], profile, drive);
                if (got != expectedMargins[i])
                {
                    marginsMoved++;
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"MARGINMOVED profile {index} kind {kind} carriers under -10 dB {dead} min {min:F1} max {max:F1} | format {formats[i]} heard drive {drive} | prototype {expectedMargins[i]} now {got} | change {got - expectedMargins[i]:F5}"));
                }
            }

            var expected = c.GetProperty("recommend").EnumerateArray().Select(e => e.OldFormat()).ToArray();
            for (int m = 0; m < MarginSteps.Length; m++)
            {
                recommends += 2;
                int plain = StandardFormats.Recommend(profile, MarginSteps[m], drive);
                int capped = StandardFormats.Recommend(profile, MarginSteps[m], drive, cap);
                foreach ((int got, int was, string what) in new[] { (plain, expected[2 * m], "no ceiling"), (capped, expected[(2 * m) + 1], $"no faster than {cap}") })
                {
                    if (got != was)
                    {
                        recommendsMoved++;
                        Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"RECOMMENDMOVED profile {index} kind {kind} carriers under -10 dB {dead} min {min:F1} max {max:F1} | margin {MarginSteps[m]} {what} heard drive {drive} | prototype {was} ({StandardFormats.Rate(was):F3} kbit/s) now {got} ({StandardFormats.Rate(got):F3} kbit/s)"));
                    }
                }
            }
        }

        foreach (var e in StationVectorFile.Functions.GetProperty("extra").EnumerateArray())
        {
            int profile = e.GetProperty("profile").GetInt32();
            double margin = e.GetProperty("margin").GetDouble();
            int winner = StandardFormats.Recommend(StationVectorFile.Profile(profile), margin);
            int atWinner = StandardFormats.Recommend(StationVectorFile.Profile(profile), margin, 0.0, winner);
            int stricter = StandardFormats.Recommend(StationVectorFile.Profile(profile), 6.0);
            int below = StandardFormats.Recommend(StationVectorFile.Profile(profile), margin, 0.0, stricter);
            foreach ((string field, int got) in new[] { ("winner", winner), ("at_winner", atWinner), ("below_winner", below) })
            {
                int was = e.GetProperty(field).OldFormat();
                if (got != was)
                {
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"EXTRAMOVED profile {profile} margin {margin} field {field} | prototype {was} ({StandardFormats.Rate(was):F3} kbit/s) now {got} ({StandardFormats.Rate(got):F3} kbit/s)"));
                }
            }
        }

        Hostile.Say($"INVENTORY margins {marginsMoved} of {margins} moved, recommendations {recommendsMoved} of {recommends} moved, over {cases.Length} profiles");
    }
}
