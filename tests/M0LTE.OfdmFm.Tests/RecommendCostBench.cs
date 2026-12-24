using System.Diagnostics;
using System.Globalization;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>A measurement, not a test (M0LTE.OfdmFm#158): what one walk of the 2048 formats costs, on paths where it ends early and where it goes to the bottom. Set SM_RECOMMEND_COST=1.</summary>
public class RecommendCostBench
{
    [Fact]
    public void Cost()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("SM_RECOMMEND_COST") != "1", "set SM_RECOMMEND_COST=1");
        foreach (double level in new[] { 50.0, 30, 10, -5, -15, -30 })
        {
            double[] flat = EdgeRulesTests.Path(_ => level);
            double[] wall = EdgeRulesTests.Path(hz => hz <= 2500 ? level : double.NegativeInfinity);
            foreach ((string name, double[] path) in new[] { ("flat", flat), ("wall at 2.5 kHz", wall) })
            {
                foreach (bool old in new[] { false, true })
                {
                    var from = new StandardFormats.Choosing(AsStation: true, FirstListOnly: old);
                    int n = 0;
                    for (int i = 0; i < 200; i++)
                    {
                        n = StandardFormats.Recommend(path, 3.0, 0.0, null, from);
                    }

                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 400; i++)
                    {
                        n = StandardFormats.Recommend(path, 3.0, 0.0, null, from);
                    }

                    double each = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 400;
                    Hostile.Say(string.Create(CultureInfo.InvariantCulture, $"COST {name} level {level} {(old ? "the first list's 256" : "all 2048")}: {each * 1000:F0} us, format {n}"));
                }
            }
        }
    }
}
