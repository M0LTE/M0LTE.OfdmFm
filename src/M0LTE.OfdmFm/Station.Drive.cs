namespace M0LTE.OfdmFm;

// Slice 3 of docs/self-tuning-design.md: the Tune item, the drive offset a receiver advises, and the sender's rule that turns
// the advice into a rendering. The receiver's trial judgement lives in LinkAdaptation, with the rest of its per-neighbour
// state; this file holds the station's side of the exchange and the clamps that the station alone knows: its own occupied-
// bandwidth limits and the onset of limiting a neighbour measured on its sounding.

public sealed partial class Station
{
    /// <summary>The Tune item's size in the extension block: its tag and length and one byte.</summary>
    internal const int TuneItemBytes = 2 + DriveTuningCodec.ValueBytes;

    /// <summary>The most payload symbols a drive trial may have, so that a trial is one short burst: eight, about 0.35 s.</summary>
    internal const int DriveTrialMaxSymbols = 8;

    private readonly byte[] _tuneItemValue = new byte[DriveTuningCodec.ValueBytes];

    /// <summary>Tune items built into data bursts so far. For tests.</summary>
    internal long TuneItemsSent { get; private set; }

    /// <summary>Drive trials built so far. For tests.</summary>
    internal long TrialBursts { get; private set; }

    /// <summary>Tune items read from neighbours so far. For tests.</summary>
    internal long TuneItemsRead { get; private set; }

    /// <summary>The advice in the last Tune item this station wrote, and when. For tests.</summary>
    internal int LastTuneAdvisedDb { get; private set; } = -1;

    internal double LastTuneAt { get; private set; } = -1;

    /// <summary>The advice in the last Tune item this station read, and when. For tests.</summary>
    internal int LastTuneHeardDb { get; private set; } = -2;

    internal double LastTuneHeardAt { get; private set; } = -1;

    /// <summary>The onset of limiting a neighbour measured on this station's sounding, dB below full scale, or null when none did.</summary>
    private double? OwnOnsetDbfs => _ownOnsetDbfs;

    /// <summary>
    /// Whether adaptive drive is on. It is off in this release: the mechanism is in the code, but a station behaves exactly as
    /// 0.5.7 unless a test turns it on. Internal, not a host setting.
    /// </summary>
    internal const bool AdaptiveDriveOnByDefault = false;

    /// <summary>Whether this station uses the adaptive drive. Off in the release; the drive proofs turn it on. Not a host setting.</summary>
    internal bool DriveEnabled { get; set; } = AdaptiveDriveOnByDefault;

    /// <summary>
    /// True when this station and <paramref name="who"/> may exchange Tune items. The lower station number starts, once it has
    /// decoded a burst from the other and the path has no learned edge; the higher one answers after it has heard the first
    /// item. From then on either may send. The item is self-announcing: an older station skips an unknown tag, as the protocol
    /// says, so a lost or absent "tuning" capability flag does not leave the exchange unable to start.
    /// </summary>
    private bool CanTune(int who)
    {
        if (!DriveEnabled || DriveIgnored || !_link.TryGetNeighbour(who, out LinkNeighbour? nb) || nb is null)
        {
            return false;
        }

        if (nb.TuneHeard)
        {
            return true;
        }

        return _number != 0
            && _number < who
            && nb.LastDecodedAt is not null
            && nb.BandTop == 0
            && nb.OpeningFailures < LinkAdaptation.DriveFailureReportsToStop
            && !_link.TuneGivenUp(who, Seconds);
    }

    /// <summary>A test's seam: the station behaves as one built before the tuning flag, so a proof can separate the drive's cost from the rest. Not for a host.</summary>
    internal bool DriveIgnored { get; set; }

    /// <summary>
    /// True when a Tune item carries news: the burst uses extra drive, or the advice differs from the last one written for
    /// this station, or the "no trials" state it carries differs. A data burst at offset 0 with the same advice carries no
    /// item and its three bytes stay free.
    /// </summary>
    private bool ShouldSendTune(int dest, int usedOffsetDb, int format, bool shutdown)
    {
        if (!CanTune(dest) && !shutdown)
        {
            return false;
        }

        if (usedOffsetDb > 0)
        {
            return true;
        }

        if (!_link.TryGetNeighbour(dest, out LinkNeighbour? nb) || nb is null)
        {
            return false;
        }

        if (!nb.TuneHeard && _number > dest)
        {
            // One side starts the exchange: the lower station number. The other waits, so a station that cannot be
            // decoded never has Tune items put into its impaired bursts before anyone has answered.
            return false;
        }

        int? advised = _link.DriveAdviceFor(dest);
        bool barred = shutdown || TrialsBarredFor(nb, format);
        if (advised is null && !barred)
        {
            // No advice yet and nothing barred: nothing to say. A trial carries its own offset and the receiver
            // measures it; an unchanged no-advice burst must not spend three bytes on an item that only says 15.
            return usedOffsetDb > 0;
        }

        if (nb.TuneBurstsSinceSent >= 8)
        {
            return true;
        }

        int high = TuneHigh(advised, barred);
        return high != nb.TuneSentAdvice;
    }

    /// <summary>
    /// Whether this receiver now tells the neighbour to send no trials, in the band of the burst about to go out: its failures
    /// are at the opening, its learned band is narrower than the full band, or it has barred the next offset in that band for
    /// a while. The Tune item's 4 to 7 forms carry this; without it the neighbour would keep probing a drive that cannot pay.
    /// </summary>
    private bool TrialsBarredFor(LinkNeighbour nb, int format)
    {
        if (nb.OpeningFailures >= LinkAdaptation.DriveFailureReportsToStop || nb.BandTop != 0)
        {
            return true;
        }

        if (nb.DriveAdvice is int advice)
        {
            // The bar was recorded in the band of the neighbour's trial, which is not necessarily the band of our own
            // outgoing burst when the two directions use different bands. The advice is about its transmitter, so ask
            // the band it last used, and fall back to ours only before it has sent anything.
            int band = nb.DriveFormat >= 0
                ? StandardFormats.Describe(nb.DriveFormat).Band
                : StandardFormats.Describe(format).Band;
            return Seconds < nb.DriveBarUntil[band] && nb.DriveBarOffset[band] == advice + 1;
        }

        return false;
    }

    /// <summary>
    /// True when this station has offered the exchange but can no longer tune with <paramref name="dest"/> and has not told it so.
    /// One last item with the no-trials form stops the other side probing a station that has stopped listening.
    /// </summary>
    private bool TuneShutdownDue(int dest)
    {
        if (!DriveEnabled || DriveIgnored || !_link.TryGetNeighbour(dest, out LinkNeighbour? nb) || nb is null)
        {
            return false;
        }

        return nb.TuneStarted && !nb.TuneStoppedTold && !CanTune(dest);
    }

    /// <summary>The Tune item's high nibble: advice 0 to 3, plus 4 when trials are barred (opening failures, a narrow learned band or a bar), or 15 for none.</summary>
    private static int TuneHigh(int? advised, bool barred) =>
        advised is int a ? a + (barred ? 4 : 0) : barred ? 4 : DriveTuningCodec.NoAdvice;

    /// <summary>The Tune item's one byte for a burst to <paramref name="dest"/>: the offset this burst uses and the offset advised for the other direction.</summary>
    private bool TryWriteTune(int dest, int usedOffsetDb, int format, out ReadOnlySpan<byte> value)
    {
        value = default;
        bool shutdown = TuneShutdownDue(dest);
        if (dest == 0 || !ShouldSendTune(dest, usedOffsetDb, format, shutdown))
        {
            return false;
        }

        int? advised = _link.DriveAdviceFor(dest);
        int high = 15;
        if (_link.TryGetNeighbour(dest, out LinkNeighbour? sent) && sent is not null)
        {
            high = TuneHigh(advised, shutdown || TrialsBarredFor(sent, format));
        }

        _tuneItemValue[0] = DriveTuningCodec.Encode(usedOffsetDb, advised is not null ? high & 3 : -1, high is >= 4 and <= 7);
        value = _tuneItemValue;
        TuneItemsSent++;
        LastTuneAdvisedDb = advised ?? -1;
        LastTuneAt = Seconds;
        _link.NoteTuneSent(dest, shutdown, Seconds);
        if (sent is not null)
        {
            sent.TuneSentAdvice = high;
            sent.TuneBurstsSinceSent = 0;
        }

        return true;
    }

    /// <summary>
    /// Reads the Tune item from a decoded data burst. <paramref name="usedOffsetDb"/> is the offset that burst used over its
    /// format's own drive (0 when the item is absent); <paramref name="advisedOffsetDb"/> is the advice for this station, null
    /// when none. The advice is kept against the sender before the sender's own recommendation is worked out.
    /// </summary>
    private void ReadTuneItem(ExtensionReader items, int sender, double now, bool addressedToUs, out int usedOffsetDb, out int? advisedOffsetDb)
    {
        usedOffsetDb = 0;
        advisedOffsetDb = null;
        if (!DriveEnabled || DriveIgnored)
        {
            // A station with the drive off, or one built before it, skips the tag as it skips any tag: it neither reads
            // an offset nor answers the exchange.
            return;
        }

        bool present = false;
        bool trialsBarred = false;
        while (items.TryNext(out byte tag, out ReadOnlySpan<byte> value))
        {
            if (tag == DriveTuningCodec.TuneTag && DriveTuningCodec.TryRead(value, out int used, out int? advised, out bool barred))
            {
                present = true;
                usedOffsetDb = used;
                advisedOffsetDb = advised;
                trialsBarred = barred;
                break;
            }
        }

        if (!present)
        {
            return;
        }

        TuneItemsRead++;
        LastTuneHeardDb = advisedOffsetDb ?? -1;
        LastTuneHeardAt = Seconds;

        // The item itself shows the feature, even if the capability word that carried the flag was lost.
        _link.NoteTuneHeard(sender, now);

        if (addressedToUs)
        {
            _link.HeardDriveAdvice(sender, advisedOffsetDb, trialsBarred, now);
        }
        else
        {
            advisedOffsetDb = null;
        }
    }

    /// <summary>
    /// The most extra drive this station's own cap and measured onset leave for <paramref name="format"/>, 0 to 3 dB. A band
    /// the cap does not use, or any measured onset below full scale, leaves no extra drive. A station that has announced
    /// neither has the design's full 3 dB to try.
    /// </summary>
    private int MaxDriveOffsetFor(int format)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        int max = DriveTuningCodec.MaxOffsetDb;
        if (!TransmitLimitsIgnored && _ownTransmitLimits.Known)
        {
            double? limit = _ownTransmitLimits.DriveFor(format);
            if (limit is null)
            {
                return 0;
            }

            max = Math.Min(max, (int)Math.Floor(limit.Value - spec.DriveDb + 1e-9));
        }

        if (_ownOnsetDbfs is < 0)
        {
            max = 0;
        }

        return Math.Clamp(max, 0, DriveTuningCodec.MaxOffsetDb);
    }

    /// <summary>
    /// The offset a burst of <paramref name="format"/> will actually use after the cap's clamp: the advice or trial, held to
    /// what the format's band leaves. A robust format clamped below its own drive uses 0, never a negative offset.
    /// </summary>
    private int ActualDriveOffset(int format, int requested)
    {
        FormatSpec spec = StandardFormats.Describe(format);
        double drive = spec.DriveDb + Math.Max(0, requested);
        if (!TransmitLimitsIgnored && _ownTransmitLimits.Known)
        {
            double? limit = _ownTransmitLimits.DriveFor(format);
            drive = limit is double at ? Math.Min(drive, at) : spec.DriveDb;
        }

        if (_ownOnsetDbfs is < 0)
        {
            drive = Math.Min(drive, spec.DriveDb);
        }

        return Math.Clamp((int)Math.Floor(drive - spec.DriveDb + 1e-9), 0, DriveTuningCodec.MaxOffsetDb);
    }

    /// <summary>The drive offset this station last sent to <paramref name="dest"/>, 0 to 3. For the trace and the tests.</summary>
    internal int LastDriveOffsetTo(int dest) => _lastDriveOffset[dest];

    /// <summary>The drive offset this station advises <paramref name="who"/>'s transmitter to use, or null. For tests.</summary>
    internal int? DriveAdviceFor(int who) => _link.DriveAdviceFor(who);

    /// <summary>The drive offset <paramref name="who"/> advised this station to use, or null. For tests.</summary>
    internal int? AdvisedDriveFor(int who) => _link.AdvisedDriveFor(who);

    /// <summary>Whether one last no-trials item is due because this station stopped tuning after offering the exchange. For tests.</summary>
    internal bool TuneShutdownDueForTest(int who) => TuneShutdownDue(who);

    /// <summary>Whether a burst at <paramref name="format"/> would be told no trials for <paramref name="who"/>, for the asymmetric-band proof.</summary>
    internal bool TrialsBarredForTest(int who, int format)
    {
        _link.TryGetNeighbour(who, out LinkNeighbour? nb);
        return nb is not null && TrialsBarredFor(nb, format);
    }

    /// <summary>Whether the neighbour says its failures are at the opening, and how many opening failures this receiver has seen from it. For tests.</summary>
    internal (bool Barred, int OpeningFailures) DriveOpeningFor(int who)
    {
        _link.TryGetNeighbour(who, out LinkNeighbour? nb);
        return nb is null ? (false, 0) : (nb.TrialsBarred, nb.OpeningFailures);
    }

    /// <summary>How many drive trials this station has sent to <paramref name="who"/>. For tests.</summary>
    internal int DriveTrialsTo(int who) => _link.SentTrialsFor(who);

    /// <summary>How many drive trials this station has sent to <paramref name="who"/> in all. For the proof.</summary>
    internal int DriveTrialsTotalTo(int who) => _link.SentTrialsTotalFor(who);

    /// <summary>Rises, falls and bars of the advice this receiver gives <paramref name="who"/>, and the advice now. For the proof.</summary>
    internal (int Rises, int Falls, int Bars, int? Advice) DriveHistoryFor(int who) => _link.DriveHistoryFor(who);

    /// <summary>The receiver's trial count, discarded count, last gain and the three qualities it compared, for <paramref name="who"/>. For tests.</summary>
    internal (int Finished, int Discarded, double Gain, double Trial, double Before, double After, int Gains, int Misses, int Advice, int Seen, int Unpaired) DriveTrialStatsFor(int who)
    {
        _link.TryGetNeighbour(who, out LinkNeighbour? nb);
        return nb is null
            ? (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            : (nb.DriveTrialsFinished, nb.DriveTrialsDiscarded, nb.DriveLastGainDb, nb.DriveLastTrialMeanDb, nb.DriveLastBeforeDb, nb.DriveLastAfterDb, nb.DriveBandGains.Sum(), nb.DriveBandMisses.Sum(), nb.DriveAdvice ?? -1, nb.DriveTrialsSeen, nb.DriveTrialsUnpaired);
    }

    private readonly int[] _lastDriveOffset = new int[64];
}
