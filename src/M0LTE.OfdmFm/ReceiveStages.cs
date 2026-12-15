namespace M0LTE.OfdmFm;

/// <summary>
/// The receive pipeline's timed stages, for the opt-in instrumentation the slice 1 benchmark sets on <see cref="TrackedReceiver.StageTicks"/>.
/// Each stage is one entry of a long[] of <see cref="Count"/> stopwatch-tick totals, accumulated in the same way as <see cref="BlockTracker.PhaseTicks"/>.
/// </summary>
internal enum ReceiveStage
{
    SymbolResample = 0,
    SymbolTransform,
    SymbolChannelNoise,
    SymbolFollow,
    SymbolDemap,
    SymbolScatter,
    SymbolToneGuard,
    SymbolDeinterleave,
    SymbolDecode,
    SymbolRemap,
    SymbolCheck,
    SymbolMeasure,

    RecoveryResample,
    RecoveryTransform,
    RecoveryChannelNoise,
    RecoveryFollow,
    RecoveryDemap,
    RecoveryScatter,
    RecoveryToneGuard,
    RecoveryDeinterleave,
    RecoveryDecode,
    RecoveryRemap,
    RecoveryCheck,
    RecoveryMeasure,

    FineReference,
    FineResample,
    FineTransform,
    FineChannelNoise,
    FineFollow,
    FineDemap,
    FineScatter,
    FineToneGuard,
    FineDeinterleave,
    FineDecode,
    FineRemap,
    FineCheck,
    FineMeasure,

    Count
}

/// <summary>What one recorded round was: a pass of the symbol loop, the check after a symbol-loop attempt, or a round of the fine track.</summary>
internal enum RoundKind
{
    SymbolPass,
    SymbolLoopCheck,
    FineRound,
}

/// <summary>
/// One entry of a <see cref="TrackedReceiver.RoundLog"/>: what a symbol pass or a fine round came to, for the per-round outcome dump.
/// For a <see cref="RoundKind.SymbolPass"/>, <see cref="LargestResidual"/> and <see cref="Settled"/> are meaningful. For a
/// <see cref="RoundKind.SymbolLoopCheck"/>, <see cref="CheckPassed"/> and <see cref="UnsatisfiedBlocks"/> are. For a
/// <see cref="RoundKind.FineRound"/>, <see cref="CorrectionSpan"/>, <see cref="Believed"/>, <see cref="Blocks"/>, <see cref="Checked"/>,
/// <see cref="CheckPassed"/> and <see cref="UnsatisfiedBlocks"/> are.
/// </summary>
internal readonly record struct RoundOutcome(
    RoundKind Kind,
    int Attempt,
    int Index,
    double LargestResidual,
    bool Settled,
    double CorrectionSpan,
    bool Believed,
    int Blocks,
    bool Checked,
    bool CheckPassed,
    int UnsatisfiedBlocks);

/// <summary>One pass's residuals, in symbol order, for the per-pass dump and the random-schedule identity tests.</summary>
internal sealed record PassResiduals(int Attempt, int Pass, double[] Values);

internal static class ReceiveStageInfo
{
    /// <summary>Whether the stage's work can move before the burst's last sample (or, for a Finish stage, is streamable for the candidate last pass).</summary>
    internal static bool DuringArrival(ReceiveStage stage) => stage is
        ReceiveStage.SymbolResample or ReceiveStage.SymbolTransform or ReceiveStage.SymbolChannelNoise or ReceiveStage.SymbolFollow
        or ReceiveStage.SymbolDemap or ReceiveStage.SymbolScatter;

    internal static string Name(ReceiveStage stage) => stage switch
    {
        ReceiveStage.SymbolResample => "symbol loop: resample",
        ReceiveStage.SymbolTransform => "symbol loop: FFTs",
        ReceiveStage.SymbolChannelNoise => "symbol loop: channel and noise",
        ReceiveStage.SymbolFollow => "symbol loop: Follow",
        ReceiveStage.SymbolDemap => "symbol loop: demap",
        ReceiveStage.SymbolScatter => "symbol loop: tone guard scatter sums",
        ReceiveStage.SymbolToneGuard => "symbol loop: tone guard decisions and hot re-demap",
        ReceiveStage.SymbolDeinterleave => "symbol loop: de-interleave",
        ReceiveStage.SymbolDecode => "symbol loop: decode",
        ReceiveStage.SymbolRemap => "symbol loop: re-map",
        ReceiveStage.SymbolCheck => "symbol loop: check",
        ReceiveStage.SymbolMeasure => "symbol loop: Measure",
        ReceiveStage.RecoveryResample => "recovery: resample",
        ReceiveStage.RecoveryTransform => "recovery: FFTs",
        ReceiveStage.RecoveryChannelNoise => "recovery: channel and noise",
        ReceiveStage.RecoveryFollow => "recovery: Follow",
        ReceiveStage.RecoveryDemap => "recovery: demap",
        ReceiveStage.RecoveryScatter => "recovery: tone guard scatter sums",
        ReceiveStage.RecoveryToneGuard => "recovery: tone guard decisions and hot re-demap",
        ReceiveStage.RecoveryDeinterleave => "recovery: de-interleave",
        ReceiveStage.RecoveryDecode => "recovery: decode",
        ReceiveStage.RecoveryRemap => "recovery: re-map",
        ReceiveStage.RecoveryCheck => "recovery: check",
        ReceiveStage.RecoveryMeasure => "recovery: Measure",
        ReceiveStage.FineReference => "fine round: rebuild reference",
        ReceiveStage.FineResample => "fine round: resample",
        ReceiveStage.FineTransform => "fine round: FFTs",
        ReceiveStage.FineChannelNoise => "fine round: channel and noise",
        ReceiveStage.FineFollow => "fine round: Follow",
        ReceiveStage.FineDemap => "fine round: demap",
        ReceiveStage.FineScatter => "fine round: tone guard scatter sums",
        ReceiveStage.FineToneGuard => "fine round: tone guard decisions and hot re-demap",
        ReceiveStage.FineDeinterleave => "fine round: de-interleave",
        ReceiveStage.FineDecode => "fine round: decode",
        ReceiveStage.FineRemap => "fine round: re-map",
        ReceiveStage.FineCheck => "fine round: check",
        ReceiveStage.FineMeasure => "fine round: Measure",
        _ => stage.ToString(),
    };
}
