using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The training table as it was before #165, for audio recorded from radios then: those recordings are evidence and cannot be made again
/// without the radios. A test that plays one back reads this table for as long as it holds what <see cref="Use"/> returns. The table's file
/// is the earlier resource unchanged.
/// </summary>
internal static class EarlierTraining
{
    public static IDisposable Use() =>
        TrainingSymbols.UseForRecordings(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "link-training-before-165.txt")));
}
