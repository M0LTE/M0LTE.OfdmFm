using System.Collections.Concurrent;

namespace M0LTE.OfdmFm.Hosting;

/// <summary>
/// A <see cref="LinkTuner"/> that remembers the figures of each peer, so that a reconnect to a peer the modem has since forgotten does not start on the blind <see cref="LinkTuner.FirstContactT1"/>.
/// </summary>
/// <remarks>
/// <para>The modem forgets a peer after ten minutes unheard and then says only "not located" (<see cref="LinkStateEvent.Gone"/>), with no rates or reply wait: the host interface gives it nothing else to say. This class holds the last complete figures
/// the host was told for each address, with the time they were last seen on the injected clock. Call <see cref="Remember"/> for every link state, or <see cref="Compute"/> (which remembers).</para>
/// <para><b>Rule.</b> With complete figures now, the tuning is <see cref="LinkTuner.Compute(LinkView, int)"/> unchanged. Without them (not located, or located with a figure missing) and with remembered figures no older than <see cref="MaxAge"/>, the window is one frame and the
/// timer is the remembered upper reply wait, a full reply burst at the remembered rate back and its decode (<see cref="LinkTuner.Timer"/>), plus <see cref="ColdMargin"/> for the identification each side may owe on a cold exchange, and never more than
/// <see cref="LinkTuner.FirstContactT1"/>. The remembered rates and waits are the last measured, not a prediction: after a long idle they may be a little out, which the margin and the usual doubling of the timer on a retry absorb, and past
/// <see cref="MaxAge"/> the path may have changed altogether, so the blind first-contact timer is used. Nothing is a user setting.</para>
/// </remarks>
public sealed class LinkTunerMemory
{
    /// <summary>The oldest remembered figures that are still used: one hour. Older, and the peer may have moved or changed radios, so the first-contact timer applies.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    /// <summary>What a cold exchange adds to the timer: an identification burst from each side, each at most the station's burst ceiling.</summary>
    public static readonly TimeSpan ColdMargin = TimeSpan.FromSeconds(2 * LinkTuner.BurstCeiling.TotalSeconds);

    private readonly record struct Figures(double BackBitsPerSecond, double ReplyWaitUpperSeconds, DateTimeOffset At);

    private readonly ConcurrentDictionary<uint, Figures> _figures = new();
    private readonly TimeProvider _clock;

    /// <summary>A memory on a clock.</summary>
    /// <param name="clock">The clock the age of figures is read from. Null: the system clock.</param>
    public LinkTunerMemory(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Notes a link state: keeps its figures if they are complete. Does nothing for an address with no key.</summary>
    public void Remember(LinkStateEvent link)
    {
        if (link.Address.IsEveryone || link.Address.IsEmpty)
        {
            return;
        }

        LinkView view = LinkView.From(link);
        if (LinkTuner.HasFigures(view))
        {
            _figures[link.Address.Key] = new Figures(view.BackBitsPerSecond!.Value, view.ReplyWaitUpperSeconds!.Value, _clock.GetUtcNow());
        }
    }

    /// <summary>The tuning for a link state, remembering its figures. See the class remarks for the rule.</summary>
    /// <param name="link">What the modem says about the link.</param>
    /// <param name="frameBytes">One host frame as handed to the modem, in bytes. At least 1.</param>
    public Tuning Compute(LinkStateEvent link, int frameBytes)
    {
        Remember(link);
        Tuning plain = LinkTuner.Compute(link, frameBytes);
        if (LinkTuner.HasFigures(LinkView.From(link)) || link.Address.IsEveryone || link.Address.IsEmpty || !_figures.TryGetValue(link.Address.Key, out Figures last))
        {
            return plain;
        }

        if (_clock.GetUtcNow() - last.At > MaxAge)
        {
            return plain;
        }

        TimeSpan timer = LinkTuner.Timer(last.ReplyWaitUpperSeconds, last.BackBitsPerSecond, frameBytes) + ColdMargin;
        return new Tuning(1, timer < LinkTuner.FirstContactT1 ? timer : LinkTuner.FirstContactT1);
    }
}
