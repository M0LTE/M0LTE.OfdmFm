namespace M0LTE.OfdmFm;

// Carrier sense from the receiver's own audio (packet-net/pdn-soundmodem#966): the modem's second way of knowing that another station is on the air, for radios that give no carrier indication.
//
// An FM receiver with its squelch open gives loud hiss with no carrier, and the hiss drops sharply when any carrier arrives, whatever the carrier carries. The station measures the top of the audio band,
// above the highest carrier the modem uses, where a carrier shows only as the hiss falling: the modem's own signal is not there, so the fall lasts for the whole carrier, the lead-in, the burst and the Morse
// tail included. The floor is the hiss level the station measures for itself, all the time, from steady and unoccupied stretches of the band (M0LTE.OfdmFm#169): it goes up to a louder steady level at once, and
// comes down only to a level that has been steady for five seconds, is less than 20 dB down and has the hiss's own share of the whole audio, so that a receive level turned down is followed and a carrier is
// not (following a carrier down is the mistake behind packet-net/pdn-soundmodem#961). A receiver that gives no usable floor (squelched, or passing nothing above the band) is left to burst detection alone.

public sealed partial class Station
{
    /// <summary>The top of the band the station listens to for the hiss, Hz: above the highest carrier the modem uses (8 kHz), so the modem's own signal does not arrive there.</summary>
    internal const double CarrierSenseHighPassHz = 10000.0;

    /// <summary>The top of the band the station listens to for the hiss, Hz: the FM receiver's audio band, above which a sound card's own noise does not follow the carrier.</summary>
    internal const double CarrierSenseLowPassHz = 16000.0;

    /// <summary>The longest a quieting holds the channel, in samples (60 s): longer than the longest legitimate carrier (a burst of 11.5 s and a 25.5 s announced Morse tail), so that a stuck carrier
    /// or a receiver that has gone quiet for another reason cannot silence the station for ever. At the bound the station stops holding, says so, and does not trust the sense again until the band has come back up.</summary>
    internal const int CarrierSenseBound = 60 * 48000;

    /// <summary>Below this share of the floor's power the band is quiet: 20 dB down. The bench's hiss falls by 30 to 47 dB when a carrier arrives; plain hiss varies by 1 to 2 dB.</summary>
    private const double QuietPowerShare = 0.01;

    /// <summary>However far the floor has just come down, the band is never called quiet above this share of the floor's power: 0.158, 8 dB down, which plain hiss does not reach for 5 ms.</summary>
    private const double QuietEntryCeilingShare = 0.158;

    /// <summary>
    /// Audio whose samples all lie within this of each other (4e-5, one step of a 16-bit sound card) for <see cref="ConfirmSamples"/> is silence: no receiver is on the other end of the lead, which is a closed
    /// squelch (or a muted source, or a radio still deaf after transmitting), not a carrier. It is the spread and not the distance from zero, so a card's offset does not matter. A carrier leaves the receiver's own noise in
    /// the audio, but with the receive level 12 dB down the bench radio is this still for up to 9 ms as a carrier arrives (30 ms and more at two steps), so silence never ends a quieting by itself: see <see cref="SilenceHoldSamples"/>. A closed squelch behind a sound card whose own noise is above
    /// the line is not recognised: it reads as a carrier, as before.
    /// </summary>
    private const double SilenceSpread = 4e-5;

    /// <summary>
    /// How long silence straight after a quieting, with no hiss between, keeps the channel: 2 s. A squelch gives a tail of hiss as a carrier drops and then closes; a host whose sound system fills a dropout with zeros goes
    /// straight from the carrier to silence and back. Two seconds cover a dropout and a stream that restarts. The cost is two seconds more of busy after each carrier on a receiver whose squelch closes with no tail.
    /// </summary>
    private const int SilenceHoldSamples = 96000;

    /// <summary>At or above this share of the floor's power the band is not quiet: 10 dB down. The 10 dB between the two is the hysteresis that keeps a marginal carrier from flapping.</summary>
    private const double ReleasePowerShare = 0.1;

    /// <summary>When the quiet level is above 20 dB under the floor (<see cref="SetQuietLevels"/>), the level that ends a quieting moves up with it, 10 dB above it but never above this share of the floor's power: 0.4, 4 dB down,
    /// which the hiss passes at once when it returns.</summary>
    private const double ReleaseCeilingShare = 0.4;

    /// <summary>Samples the band must stay quiet (or not quiet) before the channel changes: 5 ms. The bench's edge completes in about 5 ms.</summary>
    private const int ConfirmSamples = 240;

    /// <summary>Samples the hiss's own share of the whole audio must last for a quieting to end at a level above the floor, where a carrier's signal is the other thing it could be: 20 ms. In the repository's recordings a
    /// burst's splatter has that share for up to 3.9 ms at a time.</summary>
    private const int HissReturnSamples = 960;

    /// <summary>Samples of unmuted, unquiet audio before the floor is trusted: 5 s, the same start-up the detector's own estimate uses. On a busy channel, where no 5 s comes without a carrier, five seconds of
    /// steady hiss gathered from the gaps do as well (<see cref="FloorFallBlocks"/>).</summary>
    private const int FloorWarmSamples = 5 * 48000;

    /// <summary>The length of a block the floor's steadiness is judged over: 100 ms.</summary>
    private const int FloorBlockSamples = 4800;

    /// <summary>Blocks in the steady stretch the floor is read from: 20, two seconds. Long enough that a burst or an impulse cannot pass for hiss, short enough that a station started under a carrier recovers soon after it goes.</summary>
    private const int FloorWindowBlocks = 20;

    /// <summary>Blocks that must be steady before the floor comes down to them: 50, five seconds, the time a level must last to be believed as hiss (<see cref="FloorWarmSamples"/>). A carrier with nothing on it that lasts
    /// less than this cannot move the floor however shallow its quieting; one that lasts longer, is less than 20 dB down and is steady to 3 dB cannot be told from the receive level being turned down, and is followed.</summary>
    private const int FloorFallBlocks = 50;

    /// <summary>Unoccupied blocks kept: the five-second stretch, the two detector frames (1.4 s) that settle a candidate's start, and room for blocks a candidate struck out.</summary>
    private const int FloorBlocksKept = 96;

    /// <summary>Steady, unoccupied stretches of hiss the floor would not come down to, in blocks, before they are the floor all the same: 600, a minute of them with no reading at the floor between (the same minute as
    /// <see cref="CarrierSenseBound"/>). The receiver has changed (its level fell by 20 dB or more while the sense was waiting, or its hiss changed shape), and a floor that is no longer the hiss must not stay trusted.</summary>
    private const int FloorStaleBlocks = 600;

    /// <summary>The largest ratio between the loudest and quietest block in the window: 2 (3 dB). Plain hiss is far steadier; a burst or an impulse is not.</summary>
    private const double FloorSteadyShare = 2.0;

    /// <summary>The largest ratio between the loudest and quietest block in the five seconds the floor comes down to: 1.41 (1.5 dB). The bench's hiss spreads about 1 dB over five seconds of 100 ms blocks (a standard
    /// deviation of 0.21 dB); a carrier that comes up, or a level that is still moving, spreads more. It bounds how fast the floor can be led down by something that deepens steadily: about 0.3 dB a second.</summary>
    private const double FloorFallSteadyShare = 1.41;

    /// <summary>The largest ratio between a block's peak smoothed power and its mean: 8 (9 dB). A short impulse is a spike; plain hiss is not.</summary>
    private const double FloorPeakShare = 8.0;

    /// <summary>While no floor is trusted, the largest ratio between the whole audio's loudest and quietest smoothed power in a block: 4 (6 dB). Hiss holds within it; a signal 6 dB or more over the hiss that comes or goes
    /// in the block does not.</summary>
    private const double FloorEdgeShare = 4.0;

    /// <summary>Samples after a gap in the audio before a block's lowest levels count: 25 ms, five times the slower average's time constant, for the averages to come up from what was there before.</summary>
    private const int FloorSettleSamples = 1200;

    /// <summary>The band must be at least this share of the whole audio's power for a floor to be hiss rather than a carrier: 0.005 (-23 dB). The bench's hiss is about -18 dB; a bare carrier's residual is far below it.</summary>
    private const double FloorBandShare = 0.005;

    /// <summary>The band may be at most this share of the whole audio's power for a floor to be hiss: 0.5 (-3 dB). The bench's hiss is -11 dB and noise flat to the top of the card's range is -6 dB; a steady tone in the band that
    /// stands 11 dB or more over the hiss there has a larger share.</summary>
    private const double FloorBandCeiling = 0.5;

    /// <summary>Blocks of steady hiss louder than the floor, with the floor's own share of the whole audio, that end a quieting: 150, fifteen seconds. Longer than any burst, because data that fills the audio band as the hiss
    /// does looks the same: ended sooner, such a burst would clear the channel and then be read as the floor.</summary>
    private const int LouderHissBlocks = 150;

    /// <summary>Blocks the level a floor came down from is kept for: 6000, ten minutes of listening. A weak carrier taken for the level turned down may last that long before it deepens. The cost is that a second step down of
    /// the receive level within that time reads as a carrier, for the 60 s of the bound.</summary>
    private const int FloorBeforeBlocks = 6000;

    /// <summary>Blocks of the hiss back at the level it was last known at before a floor given up is trusted again: 10, one second. Gaps between long overs are too short for a floor to be read afresh.</summary>
    private const int FloorReturnBlocks = 10;

    /// <summary>A lower level is the same hiss turned down only if the band's share of the whole audio is within this ratio of the floor's own: 2 (3 dB). A gain change keeps the share exactly; a carrier with a tone,
    /// speech or data on it does not.</summary>
    private const double FloorShareShift = 2.0;

    /// <summary>If a floor has not become trusted within this many samples (30 s), it is read again from a later steady stretch. A station that started under a long carrier, or read a level that was not hiss, gets another chance.</summary>
    private const int FloorRetrySamples = 30 * 48000;

    /// <summary>Samples of the band back at the floor after the station's own transmission (and the mute that follows) before the sense says it is ready again: 0.5 s. A carrier already on when the mute ends does not
    /// wait for this: with a floor known it holds the channel at once (M0LTE.OfdmFm#169).</summary>
    private const int RearmSamples = 24000;

    /// <summary>A floor below this root mean square (5e-3, about -46 dBFS) is not a usable hiss floor: a squelched or very quiet receiver gives no step worth trusting, so the station behaves as it did before.</summary>
    private const double MinimumFloorRms = 5e-3;

    /// <summary>The one-pole average of the band's power, seconds.</summary>
    private const double SmoothSeconds = 0.001;

    /// <summary>The one-pole average of the whole audio's power, seconds: slower, because it is only used to tell a carrier carrying a signal from one that has gone.</summary>
    private const double OverallSmoothSeconds = 0.005;

    /// <summary>The whole audio counts as carrying a signal at this share of its hiss power (3 dB): a full-band burst is 8 dB over the bench's hiss, and the model's splatter above the band is about its hiss.</summary>
    private const double SignalPowerShare = 2.0;

    private readonly (double B0, double B1, double B2, double A1, double A2)[] _bandSections = new (double, double, double, double, double)[4];
    private readonly double[] _bandState = new double[8];
    private double _bandPower;
    private double _overallPower;
    private double _floorPower;
    private double _overallFloorPower;
    private bool _floorWarm;
    private bool _floorUsable;
    private bool _quiet;
    /// <summary>Whether the start of the current quieting was heard, so that it dates a carrier's edge: false when the carrier was already on as the station's own transmission ended.</summary>
    private bool _quietEdgeSeen;
    /// <summary>The sample the current run of quiet began: the smoothed band's first sample below a twentieth of the floor, not the sample the confirmation completed at.</summary>
    private long _quietAt;
    private int _belowRun;
    private int _aboveRun;
    private int _goodSamples;
    private int _rearmRun;
    private int _silentRun;
    private double _silentLow;
    private double _silentHigh;
    private int _silentHeld;
    private int _hissRun;
    private bool _rearming;
    /// <summary>The first sample of audio after whatever set the sense waiting (the end of the mute after the station's own transmission, or dropped audio): a steady stretch of hiss that began at or after it ends the wait.</summary>
    private long _rearmFrom = long.MinValue;
    private bool _transition;
    private bool _announce;
    private bool _boundAnnounce;
    private long _boundHeld;
    private long _ownMuteFrom = long.MaxValue;
    private long _ownMuteUntil = long.MinValue;

    // The steady stretches the floor is read from (docs/station-design.md, "Carrier sense from the receiver's audio"). Only unoccupied blocks are kept: unmuted, nothing holding the channel, no spike. A stretch is
    // the newest so many of them, whatever the station's own transmissions and other stations' bursts took out between, and is used only if they are steady; a burst or strong candidate strikes out the blocks from
    // its first sample on, and the two detector frames after a block are left for one to be found before the block is used.
    private readonly double[] _floorBlockBand = new double[FloorBlocksKept];
    private readonly double[] _floorBlockOverall = new double[FloorBlocksKept];
    private readonly long[] _floorBlockEnd = new long[FloorBlocksKept];
    private readonly bool[] _floorBlockClean = new bool[FloorBlocksKept];
    private int _floorUnconfirmed;

    // The level the floor came down from, kept for ten minutes of listening (and for as long as the floor keeps falling): a carrier is still heard by its depth below that level, so that a weak carrier taken for the
    // level turned down does not hide a stronger one that follows or grows out of it.
    private double _floorBefore;
    private double _floorBeforeMark;
    private int _floorBeforeBlocks;
    private double _quietEntryPower;
    private double _quietReleasePower;

    // Hiss the station has trusted and no longer has as its floor: given up at the bound. The levels run from the floor to the level it had lately come down from. The hiss
    // back between them for a second is the floor again.
    private double _knownLow;
    private double _knownHigh;
    private double _knownOverallShare;
    private int _returnBlocks;
    private double _returnBand;
    private double _returnOverall;
    private double _returnBandMin;
    private double _returnBandMax;
    private int _backBlocks;
    private double _backMin;
    private double _backMax;
    private double _floorAnnounced;
    private int _floorBlockNext;
    private int _floorBlocksStored;
    private long _floorBlockLastIndex = long.MinValue;
    private int _floorBlockCount;
    private double _floorBlockBandSum;
    private double _floorBlockOverallSum;
    private double _floorBlockBandMax;
    private double _floorBlockBandMin;
    private double _floorBlockOverallMin;
    private int _floorSettle;
    private double _floorBlockOverallMax;
    private bool _floorBlockCleanNow;
    private bool _floorBlockStruck;
    private long _floorJudgedEnd = long.MinValue;
    private long _floorReadAt;

    /// <summary>The measure of the band now, dBFS (10 times the logarithm of its mean square). For tests.</summary>
    internal double CarrierSenseBandDb => 10 * Math.Log10(Math.Max(_bandPower, 1e-30));

    /// <summary>The hiss floor the station established, dBFS, or negative infinity before one. For tests.</summary>
    internal double CarrierSenseFloorDb => _floorPower > 0 ? 10 * Math.Log10(_floorPower) : double.NegativeInfinity;

    /// <summary>The whole audio's level now, dBFS. For tests.</summary>
    internal double CarrierSenseOverallDb => 10 * Math.Log10(Math.Max(_overallPower, 1e-30));

    /// <summary>The whole audio's hiss floor, dBFS. For tests.</summary>
    internal double CarrierSenseOverallFloorDb => _overallFloorPower > 0 ? 10 * Math.Log10(_overallFloorPower) : double.NegativeInfinity;

    /// <summary>Whether the whole audio is loud enough to be a carrier carrying a signal rather than the hiss. For tests.</summary>
    internal bool CarrierSenseSignalHigh => _overallFloorPower > 0 && _overallPower >= _overallFloorPower * SignalPowerShare;

    /// <summary>Whether the station trusts the sense: the floor is warm and usable, and the station is not waiting out its own transmission or a bound. For tests.</summary>
    internal bool CarrierSenseReady => _floorWarm && _floorUsable && !_rearming;

    /// <summary>Whether the station is waiting for the band to come back after its own transmission or dropped audio. For tests.</summary>
    internal bool CarrierSenseRearming => _rearming;

    /// <summary>Whether the band is quiet now. For tests.</summary>
    internal bool CarrierSenseQuiet => _quiet;

    /// <summary>
    /// A test's seam: false turns the sense off entirely, so that a comparison can run the station as it was before packet-net/pdn-soundmodem#966. Never a host's setting.
    /// </summary>
    internal bool CarrierSenseEnabled { get; set; } = true;

    private void InitialiseCarrierSense()
    {
        int at = 0;
        foreach (double q in (double[])[0.5411961, 1.3065630])
        {
            _bandSections[at++] = HighPassSection(CarrierSenseHighPassHz, q);
            _bandSections[at++] = LowPassSection(CarrierSenseLowPassHz, q);
        }
    }

    private static (double, double, double, double, double) HighPassSection(double hz, double q)
    {
        double w = 2 * Math.PI * hz / SampleRate;
        double alpha = Math.Sin(w) / (2 * q);
        double cos = Math.Cos(w);
        double a0 = 1 + alpha;
        double b = (1 + cos) / 2 / a0;
        return (b, -(1 + cos) / a0, b, -2 * cos / a0, (1 - alpha) / a0);
    }

    private static (double, double, double, double, double) LowPassSection(double hz, double q)
    {
        double w = 2 * Math.PI * hz / SampleRate;
        double alpha = Math.Sin(w) / (2 * q);
        double cos = Math.Cos(w);
        double a0 = 1 + alpha;
        double b = (1 - cos) / 2 / a0;
        return (b, (1 - cos) / a0, b, -2 * cos / a0, (1 - alpha) / a0);
    }

    /// <summary>
    /// Takes the audio the station is about to push into the ring and measures the top of the band, sample by sample. Returns the number of samples the caller may feed before the next change of the channel
    /// has to be applied at its own sample (its quieting began or ended, the floor became usable or unusable, or a quieting reached its bound); the caller applies it with <see cref="ApplyCarrierSense"/> after
    /// the clock has advanced by that many. Samples from the station's own transmission are not measured (the receiver is muted then), and neither is audio the audio layer dropped.
    /// </summary>
    private int MeasureCarrierSense(ReadOnlySpan<float> audio, long startIndex)
    {
        if (!CarrierSenseEnabled || audio.IsEmpty)
        {
            return audio.Length;
        }

        double alpha = 1.0 / (SampleRate * SmoothSeconds);
        double overallAlpha = 1.0 / (SampleRate * OverallSmoothSeconds);
        bool hostAuthority = _access.ExternalSupplied;
        for (int i = 0; i < audio.Length; i++)
        {
            long index = startIndex + i;
            if (index >= _ownMuteFrom && index < _ownMuteUntil)
            {
                continue;
            }

            double x = audio[i];
            if (!double.IsFinite(x))
            {
                // A NaN or infinite sample would latch the filter and both averages for good, and the sense would never see the band go quiet again (packet-net/pdn-soundmodem#998). It is not audio: skip it.
                continue;
            }

            bool silent = Silent(x);

            double v = x;
            double[] state = _bandState;
            for (int k = 0; k < 4; k++)
            {
                (double b0, double b1, double b2, double a1, double a2) = _bandSections[k];
                double o = (b0 * v) + state[k * 2];
                state[k * 2] = (b1 * v) - (a1 * o) + state[(k * 2) + 1];
                state[(k * 2) + 1] = (b2 * v) - (a2 * o);
                v = o;
            }

            _bandPower += alpha * ((v * v) - _bandPower);
            _overallPower += overallAlpha * ((x * x) - _overallPower);

            // The steady, unoccupied blocks the floor is read from and then kept to, all the time: the floor is whatever the last such stretch measured (M0LTE.OfdmFm#169).
            AccumulateFloorBlock(index);

            if (_floorPower > 0 && !_floorWarm && index - _floorReadAt >= FloorRetrySamples)
            {
                // The level read has not become hiss in 30 s: something else was on the air or the receiver changed. Drop it and read the newest steady stretch; the sense stays off until one is trusted. The blocks
                // are kept: on a busy channel five seconds of hiss can take longer than this to gather.
                DropFloor(keepBlocks: true);
            }

            // A carrier that carries a signal is loud overall even when the top of the band is full of the modem's own splatter; a carrier that has gone gives the hiss back, at the floor.
            bool signalHigh = _overallFloorPower > 0 && _overallPower >= _overallFloorPower * SignalPowerShare;

            bool below = _floorPower > 0 && _bandPower < _quietEntryPower;
            bool above = _floorPower > 0 && _bandPower >= _quietReleasePower;

            // Silence is no part of a quieting: a signal that opens the squelch begins one, however long the squelch was shut.
            _belowRun = below && !silent ? _belowRun + 1 : 0;
            _aboveRun = above ? _aboveRun + 1 : 0;

            // The hiss itself, back above a floor that had come down (by 3 dB or more: less, and the hiss coming back is not loud): loud overall, as a carrier's signal is, but with the band's own share of the whole audio, which a signal on a carrier does not keep for long.
            _hissRun = _floorBefore >= _floorPower * SignalPowerShare && above && signalHigh && ShareHeld(_bandPower, _overallPower) ? _hissRun + 1 : 0;

            if (!_floorWarm)
            {
                // The floor is trusted after 5 s of unmuted audio that was hiss (not quiet, and not carrying a signal): a carrier already present keeps it waiting.
                _goodSamples = !below && !signalHigh && _floorPower >= MinimumFloorRms * MinimumFloorRms ? _goodSamples + 1 : 0;
                if (_goodSamples >= FloorWarmSamples)
                {
                    _floorWarm = true;
                    _floorUsable = _floorPower >= MinimumFloorRms * MinimumFloorRms;
                    _announce = true;
                }
            }

            if (_rearming && _floorPower > 0)
            {
                // Half a second of the band back within 10 dB of the floor ends the wait; so does a steady stretch of hiss read since (TrackFloor), which is what ends it when there was no floor to compare with or the level has moved.
                if (_bandPower >= _floorPower * ReleasePowerShare)
                {
                    if (++_rearmRun >= RearmSamples)
                    {
                        _rearming = false;
                    }
                }
                else
                {
                    _rearmRun = 0;
                }
            }

            if (_floorWarm)
            {
                bool usable = _floorPower >= MinimumFloorRms * MinimumFloorRms;
                if (usable != _floorUsable)
                {
                    _floorUsable = usable;
                    _announce = true;
                }
            }

            // A receiver with nothing up here is listened to lower down (Station.LowCarrierSense.cs).
            if (MeasureLowSense(x, v, silent, hostAuthority, index))
            {
                return i + 1;
            }

            if (hostAuthority)
            {
                _quiet = false;
                continue;
            }

            if (_quiet)
            {
                _silentHeld = silent ? _silentHeld + 1 : 0;
                if (_silentHeld >= SilenceHoldSamples)
                {
                    // Two seconds of silence with no hiss before it: the squelch closed as the carrier went. That is a clear channel, with the floor kept for when it opens; a signal that opens it is under the floor and is heard as a
                    // carrier.
                    _quiet = false;
                    _transition = true;
                    return i + 1;
                }

                if ((above && !signalHigh && _aboveRun >= ConfirmSamples) || _hissRun >= HissReturnSamples || _backBlocks >= LouderHissBlocks)
                {
                    _quiet = false;
                    _transition = true;
                    return i + 1;
                }

                if (index - _quietAt >= CarrierSenseBound)
                {
                    // Quiet for a minute is not a carrier to wait for: a stuck transmitter, or the receiver itself has changed (its level turned far down, its squelch closed). The floor is given up, so the sense is
                    // off until the hiss is back at the old level for a second, or a steady stretch is read afresh if the receiver now gives another level.
                    _quiet = false;
                    _boundAnnounce = true;
                    _boundHeld = CarrierSenseBound;
                    _transition = true;
                    KeepKnownHiss();
                    DropFloor();
                    return i + 1;
                }
            }
            else if (_floorWarm && _floorUsable && below && _belowRun >= ConfirmSamples && !silent)
            {
                _quiet = true;
                _silentHeld = 0;
                _backBlocks = 0;

                // With a floor already known, the band well under it straight after the station's own transmission (or dropped audio) is a carrier that came up meanwhile, and holds the channel like any other: the
                // wait for the band to come back is only for telling a floor from a deaf radio's silence. Where that carrier began was not seen, so it measures no one's key-up.
                _quietEdgeSeen = !_rearming;
                _rearming = false;

                // The sample the run of quiet began, which is when the smoothed band crossed the threshold, not when the confirmation completed: the bound, and the key-up measurement, are dated from it.
                _quietAt = index - _belowRun + 1;
                _transition = true;
                return i + 1;
            }
        }

        return audio.Length;
    }

    /// <summary>Whether the last 5 ms of audio, this sample included, were silence: all within <see cref="SilenceSpread"/> of each other.</summary>
    private bool Silent(double x)
    {
        double low = Math.Min(_silentLow, x);
        double high = Math.Max(_silentHigh, x);
        if (_silentRun == 0 || high - low > SilenceSpread)
        {
            _silentRun = 1;
            _silentLow = x;
            _silentHigh = x;
        }
        else
        {
            _silentLow = low;
            _silentHigh = high;
            _silentRun = Math.Min(_silentRun + 1, ConfirmSamples);
        }

        return _silentRun >= ConfirmSamples;
    }

    /// <summary>
    /// A burst or a candidate that stood clear of the noise began at <paramref name="index"/>: the band from there to now is not hiss, so no block of it can be part of the floor.
    /// </summary>
    private void CarrierSenseBurstOrCandidate(long index)
    {
        for (int k = 0; k < _floorBlocksStored; k++)
        {
            if (_floorBlockEnd[k] > index)
            {
                _floorBlockClean[k] = false;
            }
        }

        _floorBlockCleanNow = false;
        _floorBlockStruck = true;
        LowSenseBurst(index);
    }

    /// <summary>
    /// Builds the steady stretches the floor is read from, and reads it (<see cref="TrackFloor"/>) as each block completes. A block is 100 ms of samples that follow one another (a gap, the station's own transmission
    /// or dropped audio, starts a new one), and is kept only if it was unoccupied: nothing held the channel during it, a quieting included, and there was no spike in it.
    /// </summary>
    private void AccumulateFloorBlock(long index)
    {
        if (index != _floorBlockLastIndex + 1)
        {
            // A gap (the station's own transmission, or audio the audio layer dropped) says nothing about the band: start again.
            _floorBlockCount = 0;
            _floorSettle = FloorSettleSamples;
        }

        _floorBlockLastIndex = index;
        if (_floorBlockCount == 0)
        {
            _floorBlockBandSum = 0;
            _floorBlockOverallSum = 0;
            _floorBlockBandMax = 0;
            _floorBlockBandMin = double.MaxValue;
            _floorBlockOverallMin = double.MaxValue;
            _floorBlockOverallMax = 0;
            _floorBlockCleanNow = true;
            _floorBlockStruck = false;
        }

        if (_access.Busy || _floorBlockStruck || _silentRun >= ConfirmSamples)
        {
            // Anything that holds the channel, a quieting included, or silence from a closed squelch: what the band reads then is not the hiss.
            _floorBlockCleanNow = false;
        }

        _floorBlockBandSum += _bandPower;
        _floorBlockOverallSum += _overallPower;
        _floorBlockBandMax = Math.Max(_floorBlockBandMax, _bandPower);
        _floorBlockOverallMax = Math.Max(_floorBlockOverallMax, _overallPower);
        if (_floorSettle > 0)
        {
            _floorSettle--;
        }
        else
        {
            _floorBlockBandMin = Math.Min(_floorBlockBandMin, _bandPower);
            _floorBlockOverallMin = Math.Min(_floorBlockOverallMin, _overallPower);
        }

        if (++_floorBlockCount < FloorBlockSamples)
        {
            return;
        }

        _floorBlockCount = 0;
        double band = _floorBlockBandSum / FloorBlockSamples;
        double overall = _floorBlockOverallSum / FloorBlockSamples;
        WatchForHiss(band, overall);
        if (!_floorWarm && (_floorBlockBandMin < band * ReleasePowerShare || _floorBlockOverallMax > _floorBlockOverallMin * FloorEdgeShare || !CouldBeHiss(band, overall)))
        {
            // With no floor trusted yet, nothing holds the channel for a carrier with no burst found on it, so the block a carrier comes or goes in, and the carrier's own, are left out here. Kept, one from each
            // over would leave no steady stretch on a busy channel, and a station that joined one would never have a floor.
            _floorBlockCleanNow = false;
        }

        if (_floorBlockCleanNow && _floorBlockBandMax <= band * FloorPeakShare && _floorBlockOverallMax <= overall * FloorPeakShare)
        {
            _floorBlockBand[_floorBlockNext] = band;
            _floorBlockOverall[_floorBlockNext] = overall;
            _floorBlockEnd[_floorBlockNext] = index + 1;
            _floorBlockClean[_floorBlockNext] = true;
            _floorBlockNext = (_floorBlockNext + 1) % FloorBlocksKept;
            if (_floorBlocksStored < FloorBlocksKept)
            {
                _floorBlocksStored++;
            }
        }

        TrackFloor(index + 1);
    }

    /// <summary>
    /// Two ways the hiss is known to be back without a floor read afresh, a 100 ms block at a time, occupied or not. A second of it at a level the station lately trusted, with the share of the whole audio it had then, makes it the
    /// floor again: the gaps between overs longer than the 60 s bound are long enough for that, and not for a floor to be read afresh. And fifteen seconds of it during a quieting, steady, above the floor and with the floor's own share, ends the quieting: the
    /// hiss came back louder than it was (the receive level went up under the carrier), which the whole audio alone reads as a signal on the carrier.
    /// </summary>
    private void WatchForHiss(double band, double overall)
    {
        if (_quiet && _floorPower > 0 && band >= _floorPower && ShareHeld(band, overall))
        {
            _backMin = _backBlocks == 0 ? band : Math.Min(_backMin, band);
            _backMax = _backBlocks == 0 ? band : Math.Max(_backMax, band);
            _backBlocks++;
            if (_backMax > _backMin * FloorSteadyShare)
            {
                // Not steady with what came before: begin again from this block.
                _backBlocks = 1;
                _backMin = band;
                _backMax = band;
            }
        }
        else
        {
            _backBlocks = 0;
        }

        if (_knownHigh <= 0)
        {
            return;
        }

        double was = overall * _knownOverallShare;
        bool known = band * FloorSteadyShare >= _knownLow && band <= _knownHigh * FloorSteadyShare && band <= was * FloorShareShift && was <= band * FloorShareShift;
        if (!known)
        {
            _returnBlocks = 0;
            return;
        }

        _returnBandMin = Math.Min(_returnBandMin, band);
        _returnBandMax = Math.Max(_returnBandMax, band);
        if (_returnBlocks == 0 || _returnBandMax > _returnBandMin * FloorSteadyShare)
        {
            // The first of them, or not steady with those before (a block the carrier ended in): begin from this one.
            _returnBlocks = 0;
            _returnBand = 0;
            _returnOverall = 0;
            _returnBandMin = band;
            _returnBandMax = band;
        }

        _returnBand += band;
        _returnOverall += overall;
        if (++_returnBlocks < FloorReturnBlocks)
        {
            return;
        }

        double high = _knownHigh;
        ForgetKnownHiss();
        _floorPower = _returnBand / FloorReturnBlocks;
        _overallFloorPower = _returnOverall / FloorReturnBlocks;
        _floorWarm = true;
        _floorUsable = true;
        _floorUnconfirmed = 0;
        _floorBefore = high > _floorPower * FloorFallSteadyShare ? high : 0;
        _floorBeforeMark = _floorPower;
        _floorBeforeBlocks = FloorBeforeBlocks;
        _rearming = false;
        _announce = true;

        // The blocks kept are of another level: they must not be read as the floor now.
        _floorBlocksStored = 0;
        _floorBlockNext = 0;
        SetQuietLevels();
    }

    /// <summary>Keeps the hiss the station trusts now, from the floor to the level it lately came down from, for <see cref="WatchForHiss"/>.</summary>
    private void KeepKnownHiss()
    {
        _knownLow = _floorPower;
        _knownHigh = Math.Max(_floorPower, _floorBefore);
        _knownOverallShare = _floorPower / _overallFloorPower;
        _returnBlocks = 0;
    }

    /// <summary>
    /// A floor read at or above the hiss kept from the bound takes its place. A level kept under the floor would make the station deaf to a carrier that quiets the band to about there, taking it for the old hiss each time.
    /// </summary>
    private void ForgetKnownHissBelow(double band)
    {
        if (band * FloorSteadyShare >= _knownHigh)
        {
            ForgetKnownHiss();
        }
    }

    private void ForgetKnownHiss()
    {
        _knownLow = 0;
        _knownHigh = 0;
        _returnBlocks = 0;
    }

    /// <summary>
    /// The floor estimator (M0LTE.OfdmFm#169), run as each 100 ms block completes. It looks at the newest two seconds of unoccupied blocks that ended at least two detector frames (1.4 s) ago, so that a burst found
    /// late could not have begun in them, and uses them only if they are steady: within 3 dB of each other in the band and in the whole audio. The blocks need not follow one another: what the station's own
    /// transmissions and other stations' bursts take out between them is left out, so a busy station still reads its floor from the gaps.
    /// <list type="bullet">
    /// <item>With no floor, a steady stretch of hiss (loud enough, and enough of the whole audio) becomes the floor. It is trusted after five seconds without a carrier, or once the newest five seconds of unoccupied
    /// blocks are steady to 1.5 dB, however many overs they were gathered between: a station that joins a busy channel gets its floor from the gaps.</item>
    /// <item>A steady stretch of hiss at or above the floor becomes the floor at once: 3.4 s after a level steps up on a clear channel. A floor that is too low only makes the station miss carriers, so it is corrected
    /// as fast as a stretch can be trusted.</item>
    /// <item>A steady stretch of hiss below the floor becomes the floor only if it is less than 20 dB down (deeper is a carrier, which holds the channel), has the floor's own share of the whole audio to 3 dB, and the
    /// newest five seconds of unoccupied blocks are steady to 1.5 dB: 6.4 s after a level steps down on a clear channel.</item>
    /// <item>A steady stretch of hiss the floor does not come down to is counted. A minute of them with no reading at the floor between means the receiver is no longer giving the hiss the floor was read from, and
    /// the stretch becomes the floor.</item>
    /// </list>
    /// The floor is the mean of two seconds, so on steady hiss it sits at the hiss's mean (within about 0.1 dB) and does not creep. Nothing here follows a carrier that quiets by 20 dB or more, a burst, a tone,
    /// speech or an impulse: their blocks are occupied, not steady, or have the wrong share. The trade is at the shallow end: a carrier with nothing on it that quiets by less than 20 dB and stays steady through
    /// five seconds of listening is taken for the level turned down. The floor then sits at that carrier until the hiss comes back and it rises again 3.4 s later. A carrier that quiets by less than 20 dB never held
    /// the channel anyway, and one that follows it or grows out of it is still heard, because the level the floor came down from is kept for ten minutes (<see cref="RememberFloorBefore"/>).
    /// </summary>
    private void TrackFloor(long now)
    {
        if (!SteadyStretch(now, FloorWindowBlocks, FloorSteadyShare, out long newest, out long oldest, out double band, out double overall, out bool hiss) || newest == _floorJudgedEnd)
        {
            return;
        }

        _floorJudgedEnd = newest;
        if (_floorPower <= 0)
        {
            if (hiss)
            {
                ReadFloor(now, oldest, band, overall);
                TrustGatheredFloor(now);
            }

            return;
        }

        if (!hiss)
        {
            // A carrier's residual or silence, heard while the sense was waiting after the station's own transmission: it says nothing about the receiver's hiss.
            return;
        }

        bool take = band >= _floorPower
            || (band > _floorPower * QuietPowerShare && ShareHeld(band, overall) && SteadyStretch(now, FloorFallBlocks, FloorFallSteadyShare, out _, out _, out _, out _, out _));

        // Hiss the floor would not come down to, again and again with no reading at the floor between, is the receiver's hiss now: after a minute of it, it is the floor.
        if (take || ++_floorUnconfirmed >= FloorStaleBlocks)
        {
            RememberFloorBefore(band);
            ForgetKnownHissBelow(band);
            _floorPower = band;
            _overallFloorPower = overall;
            _floorUnconfirmed = 0;
            SetQuietLevels();
            if (_rearming && oldest >= _rearmFrom)
            {
                _rearming = false;
            }

            if (_floorWarm && _floorUsable && (band >= _floorAnnounced * FloorSteadyShare || _floorAnnounced >= band * FloorSteadyShare))
            {
                // The floor has moved 3 dB or more from the level last said: say the new one.
                _announce = true;
            }
        }

        TrustGatheredFloor(now);
    }

    /// <summary>
    /// Trusts a floor on five seconds of steady hiss gathered from the gaps between overs, the same evidence a trusted floor comes down on. On a clear channel the five seconds without a carrier are complete first.
    /// </summary>
    private void TrustGatheredFloor(long now)
    {
        if (_floorWarm || !SteadyStretch(now, FloorFallBlocks, FloorFallSteadyShare, out _, out _, out double band, out _, out bool hiss) || !hiss
            || band * FloorFallSteadyShare < _floorPower || band > _floorPower * FloorFallSteadyShare)
        {
            return;
        }

        _floorWarm = true;
        _floorUsable = true;
        _announce = true;
    }

    /// <summary>
    /// Keeps the level the floor came down from. While it is kept, the band is quiet at 20 dB under that level (but never above 8 dB under the floor), so a carrier that follows a weak one, or grows out of it, is
    /// heard by its depth below the hiss the station last knew. It is dropped when the floor is back within 1.5 dB of it, or after ten minutes of readings in which the floor fell no further than 1.5 dB.
    /// </summary>
    private void RememberFloorBefore(double band)
    {
        if (_floorBefore > 0)
        {
            if (band * FloorFallSteadyShare >= _floorBefore)
            {
                _floorBefore = 0;
            }
            else if (--_floorBeforeBlocks <= 0)
            {
                if (band * FloorFallSteadyShare < _floorBeforeMark)
                {
                    _floorBeforeMark = band;
                    _floorBeforeBlocks = FloorBeforeBlocks;
                }
                else
                {
                    _floorBefore = 0;
                }
            }
        }
        else if (band < _floorPower)
        {
            _floorBefore = _floorPower;
            _floorBeforeMark = band;
            _floorBeforeBlocks = FloorBeforeBlocks;
        }
    }

    /// <summary>
    /// Sets the levels a quieting begins and ends at. It begins 20 dB under the floor, or under the level the floor lately came down from if that is higher, and never above 8 dB under the floor. It ends 10 dB above where it
    /// begins, and never above 4 dB under the floor, so that the two never cross: a band between them changes nothing.
    /// </summary>
    private void SetQuietLevels()
    {
        double entry = _floorPower * QuietPowerShare;
        if (_floorBefore > 0)
        {
            entry = Math.Max(entry, Math.Min(_floorBefore * QuietPowerShare, _floorPower * QuietEntryCeilingShare));
        }

        _quietEntryPower = entry;
        _quietReleasePower = Math.Min(entry * (ReleasePowerShare / QuietPowerShare), _floorPower * ReleaseCeilingShare);
    }

    /// <summary>Whether the band's share of the whole audio is the floor's own, to 3 dB either way: the same hiss at another level.</summary>
    private bool ShareHeld(double band, double overall)
    {
        double was = _floorPower * overall;
        double now = band * _overallFloorPower;
        return now <= was * FloorShareShift && was <= now * FloorShareShift;
    }

    /// <summary>
    /// The newest <paramref name="blocks"/> unoccupied blocks that ended at least two detector frames before <paramref name="now"/>, if they are steady: the loudest within <paramref name="steadyShare"/> of the
    /// quietest, in the band and in the whole audio. <paramref name="newest"/> is the end of the last of them and <paramref name="oldest"/> the start of the first. <paramref name="hiss"/> says whether every block is loud enough, and enough of the
    /// whole audio, to be a receiver's hiss rather than silence or a carrier's residual.
    /// </summary>
    private bool SteadyStretch(long now, int blocks, double steadyShare, out long newest, out long oldest, out double band, out double overall, out bool hiss)
    {
        long guard = 2L * CandidateReach;
        newest = 0;
        oldest = 0;
        band = 0;
        overall = 0;
        hiss = true;
        double bandMin = double.MaxValue;
        double bandMax = 0;
        double overallMin = double.MaxValue;
        double overallMax = 0;
        int found = 0;
        for (int back = 1; back <= _floorBlocksStored && found < blocks; back++)
        {
            int at = ((_floorBlockNext - back) % FloorBlocksKept + FloorBlocksKept) % FloorBlocksKept;
            if (!_floorBlockClean[at] || now - _floorBlockEnd[at] < guard)
            {
                continue;
            }

            if (found++ == 0)
            {
                newest = _floorBlockEnd[at];
            }

            oldest = _floorBlockEnd[at] - FloorBlockSamples;
            double b = _floorBlockBand[at];
            double o = _floorBlockOverall[at];
            bandMin = Math.Min(bandMin, b);
            bandMax = Math.Max(bandMax, b);
            overallMin = Math.Min(overallMin, o);
            overallMax = Math.Max(overallMax, o);
            band += b;
            overall += o;
            hiss &= CouldBeHiss(b, o);
        }

        if (found < blocks || bandMax > bandMin * steadyShare || overallMax > overallMin * steadyShare)
        {
            hiss = false;
            return false;
        }

        band /= blocks;
        overall /= blocks;
        return true;
    }

    /// <summary>Whether a block is loud enough, and enough of the whole audio, to be a receiver's hiss rather than silence, a tone or a carrier's residual.</summary>
    private static bool CouldBeHiss(double band, double overall) =>
        band >= MinimumFloorRms * MinimumFloorRms && band >= overall * FloorBandShare && band <= overall * FloorBandCeiling;

    /// <summary>A steady stretch of hiss becomes the floor where there was none.</summary>
    private void ReadFloor(long now, long windowStart, double band, double overall)
    {
        _floorPower = band;
        _overallFloorPower = overall;
        _floorReadAt = now;
        _floorUnconfirmed = 0;
        _floorBefore = 0;
        ForgetKnownHissBelow(band);
        SetQuietLevels();

        // The stretch, and the wait for candidates to settle after it, count towards the five seconds the floor must be trusted over, so the start-up is not delayed by that wait.
        _goodSamples = (int)Math.Clamp(now - windowStart, 0, (FloorWindowBlocks * FloorBlockSamples) + (2L * CandidateReach) + FloorBlockSamples);
        if (_rearming && windowStart >= _rearmFrom)
        {
            // Two seconds of steady hiss since the station's own transmission (or dropped audio) is the radio hearing again: with no floor before, nothing else could say so (M0LTE.OfdmFm#169).
            _rearming = false;
        }
    }

    /// <summary>Gives the floor up, and the blocks kept with it unless <paramref name="keepBlocks"/>: the sense is off until a steady stretch of hiss is read afresh and has been trusted over five seconds again.</summary>
    private void DropFloor(bool keepBlocks = false)
    {
        if (_floorWarm && _floorUsable)
        {
            _announce = true;
        }

        _floorPower = 0;
        _overallFloorPower = 0;
        _floorWarm = false;
        _floorUsable = false;
        _goodSamples = 0;
        _floorUnconfirmed = 0;
        _floorBefore = 0;
        _quietEntryPower = 0;
        _quietReleasePower = 0;
        _belowRun = 0;
        _aboveRun = 0;
        _floorJudgedEnd = long.MinValue;
        if (keepBlocks)
        {
            return;
        }

        _floorBlocksStored = 0;
        _floorBlockNext = 0;
        _floorBlockLastIndex = long.MinValue;
        _floorBlockCount = 0;
    }

    /// <summary>
    /// Applies what <see cref="MeasureCarrierSense"/> found, at the sample the clock now reads: the channel busy or clear, and the lines about the floor and the bound.
    /// </summary>
    private void ApplyCarrierSense()
    {
        _access.SetAudioNoticeReady(CarrierSenseEnabled && (CarrierSenseReady || LowCarrierSenseReady));
        if (_boundAnnounce)
        {
            _boundAnnounce = false;
            if (WantsDetail())
            {
                Detail(TraceText.QuietingEnded(_boundHeld / (double)SampleRate));
            }
        }

        if (_announce)
        {
            _announce = false;
            _floorAnnounced = _floorUsable ? _floorPower : 0;
            if (WantsDetail())
            {
                Detail(_floorUsable ? TraceText.HissFloor(CarrierSenseFloorDb) : TraceText.NoHissFloor());
            }
        }

        if (_transition)
        {
            _transition = false;
            _access.SetCarrierSense(_quiet);
            if (_quiet)
            {
                if (_quietEdgeSeen)
                {
                    CarrierArrived(_quietAt);
                }
            }
            else
            {
                CarrierGone(SampleCount);
            }
        }

        ApplyLowSense();
    }

    /// <summary>The station's own transmission is starting at <paramref name="sampleIndex"/>: its receiver is muted from a symbol before, so a quieting seen so far ends here and nothing is measured until it ends.</summary>
    private void CarrierSenseOwnTransmissionStarted(long sampleIndex)
    {
        _ownMuteFrom = sampleIndex - MuteBeforeOwnTransmission;
        _ownMuteUntil = long.MaxValue;
        _rearming = true;
        _rearmRun = 0;
        _rearmFrom = long.MaxValue;
        if (_quiet)
        {
            _quiet = false;
            _access.SetCarrierSense(false);
        }

        LowSenseInterrupted();
        CarrierGone(sampleIndex);
    }

    /// <summary>The station's own transmission ended at <paramref name="sampleIndex"/>: its receiver stays muted (and the radio deaf) for a while, so the sense waits for the band to come back before it is trusted.</summary>
    private void CarrierSenseOwnTransmissionEnded(long sampleIndex)
    {
        _ownMuteUntil = sampleIndex + MuteAfterOwnTransmission;
        _rearming = true;
        _rearmRun = 0;
        _rearmFrom = _ownMuteUntil;
    }

    /// <summary>Audio the audio layer dropped passed as silence: it says nothing about the band, so the sense waits for real audio again.</summary>
    private void CarrierSenseSkipped()
    {
        _rearming = true;
        _rearmRun = 0;
        _rearmFrom = SampleCount;
        if (_quiet)
        {
            _quiet = false;
            _access.SetCarrierSense(false);
        }

        LowSenseInterrupted();
        CarrierGone(SampleCount);
    }
}
