namespace M0LTE.OfdmFm;

// Carrier sense from the receiver's own audio (packet-net/pdn-soundmodem#966): the modem's second way of knowing that another station is on the air, for radios that give no carrier indication.
//
// An FM receiver with its squelch open gives loud hiss with no carrier, and the hiss drops sharply when any carrier arrives, whatever the carrier carries. The station measures the top of the audio band,
// above the highest carrier the modem uses, where a carrier shows only as the hiss falling: the modem's own signal is not there, so the fall lasts for the whole carrier, the lead-in, the burst and the Morse
// tail included. The floor is the hiss level the station has measured for itself while nothing was quiet; it is never moved down by a carrier, which is the mistake behind packet-net/pdn-soundmodem#961. A
// receiver that gives no usable floor (squelched, or passing nothing above the band) is left to burst detection alone, exactly as before.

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

    /// <summary>At or above this share of the floor's power the band is not quiet: 10 dB down. The 10 dB between the two is the hysteresis that keeps a marginal carrier from flapping.</summary>
    private const double ReleasePowerShare = 0.1;

    /// <summary>Samples the band must stay quiet (or not quiet) before the channel changes: 5 ms. The bench's edge completes in about 5 ms.</summary>
    private const int ConfirmSamples = 240;

    /// <summary>Samples of unmuted, unquiet audio before the floor is trusted: 5 s, the same start-up the detector's own estimate uses.</summary>
    private const int FloorWarmSamples = 5 * 48000;

    /// <summary>Samples after the station's own transmission (and the mute that follows) before the sense is trusted again: 0.5 s. The radio may still be deaf then, and its silence would otherwise look like a carrier.</summary>
    private const int RearmSamples = 24000;

    /// <summary>A floor below this root mean square (5e-3, about -46 dBFS) is not a usable hiss floor: a squelched or very quiet receiver gives no step worth trusting, so the station behaves as it did before.</summary>
    private const double MinimumFloorRms = 5e-3;

    /// <summary>The one-pole average of the band's power, seconds.</summary>
    private const double SmoothSeconds = 0.001;

    /// <summary>The one-pole average of the whole audio's power, seconds: slower, because it is only used to tell a carrier carrying a signal from one that has gone.</summary>
    private const double OverallSmoothSeconds = 0.005;

    /// <summary>The whole audio counts as carrying a signal at this share of its hiss power (3 dB): a full-band burst is 8 dB over the bench's hiss, and the model's splatter above the band is about its hiss.</summary>
    private const double SignalPowerShare = 2.0;

    /// <summary>The floor follows the band upward this slowly once it is trusted, seconds: a slow drift of the receiver's hiss, not a signal.</summary>
    private const double FloorRiseSeconds = 10.0;

    private readonly (double B0, double B1, double B2, double A1, double A2)[] _bandSections = new (double, double, double, double, double)[4];
    private readonly double[] _bandState = new double[8];
    private double _bandPower;
    private double _overallPower;
    private double _floorPower;
    private double _overallFloorPower;
    private bool _floorWarm;
    private bool _floorUsable;
    private bool _quiet;
    private bool _quietExpired;
    private long _quietAt;
    private int _belowRun;
    private int _aboveRun;
    private int _goodSamples;
    private int _observedSamples;
    private bool _floorAttempted;
    private int _rearmRun;
    private bool _rearming;
    private bool _transition;
    private bool _announce;
    private bool _boundAnnounce;
    private long _ownMuteFrom = long.MaxValue;
    private long _ownMuteUntil = long.MinValue;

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

            // The floors: taken from the levels themselves once 0.25 s is in, then followed upward slowly and never down. A carrier is below the band's floor by construction, so it can never pull it down.
            if (_observedSamples++ < SampleRate / 4)
            {
                continue;
            }

            if (!_floorAttempted)
            {
                // The floor is read once, from the receiver's level at start-up. If it is too quiet then, the receiver has no usable hiss and the station keeps to burst detection: it must not
                // pick up a later burst or impulse as its floor, which would make the ordinary noise look like a carrier.
                _floorAttempted = true;
                if (_bandPower >= MinimumFloorRms * MinimumFloorRms)
                {
                    _floorPower = _bandPower;
                    _overallFloorPower = _overallPower;
                }
            }

            // A carrier that carries a signal is loud overall even when the top of the band is full of the modem's own splatter; a carrier that has gone gives the hiss back, at the floor.
            bool signalHigh = _overallFloorPower > 0 && _overallPower >= _overallFloorPower * SignalPowerShare;

            if (_floorPower > 0 && _bandPower > _floorPower && !signalHigh && (_floorWarm || _bandPower < _floorPower * 4))
            {
                double rise = _floorWarm ? 1.0 / (SampleRate * FloorRiseSeconds) : 1.0 / SampleRate;
                _floorPower += rise * (_bandPower - _floorPower);
            }

            if (_overallFloorPower > 0 && _overallPower > _overallFloorPower && _overallPower < _overallFloorPower * 4)
            {
                double rise = _floorWarm ? 1.0 / (SampleRate * FloorRiseSeconds) : 1.0 / SampleRate;
                _overallFloorPower += rise * (_overallPower - _overallFloorPower);
            }

            bool below = _floorPower > 0 && _bandPower < _floorPower * QuietPowerShare;
            bool above = _floorPower > 0 && _bandPower >= _floorPower * ReleasePowerShare;
            _belowRun = below ? _belowRun + 1 : 0;
            _aboveRun = above ? _aboveRun + 1 : 0;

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
            else if (_rearming)
            {
                if (above)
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

            if (hostAuthority)
            {
                _quiet = false;
                continue;
            }

            if (_quiet)
            {
                if (_quietExpired)
                {
                    continue;
                }

                if (above && !signalHigh && _aboveRun >= ConfirmSamples)
                {
                    _quiet = false;
                    _transition = true;
                    return i + 1;
                }

                if (index - _quietAt >= CarrierSenseBound)
                {
                    _quiet = false;
                    _quietExpired = true;
                    _boundAnnounce = true;
                    _transition = true;
                    return i + 1;
                }
            }
            else if (_quietExpired)
            {
                // After the bound, the sense is trusted again only once the band has really come back up (a second of it, not a moment).
                if (_aboveRun >= SampleRate)
                {
                    _quietExpired = false;
                }
            }
            else if (_floorWarm && _floorUsable && !_rearming && below && _belowRun >= ConfirmSamples && _bandPower > 1e-12)
            {
                _quiet = true;
                _quietAt = index;
                _transition = true;
                return i + 1;
            }
        }

        return audio.Length;
    }

    /// <summary>
    /// Applies what <see cref="MeasureCarrierSense"/> found, at the sample the clock now reads: the channel busy or clear, and the lines about the floor and the bound.
    /// </summary>
    private void ApplyCarrierSense()
    {
        _access.SetAudioNoticeReady(CarrierSenseEnabled && CarrierSenseReady && !_quietExpired);
        if (_announce)
        {
            _announce = false;
            if (WantsDetail())
            {
                Detail(_floorUsable ? TraceText.HissFloor(CarrierSenseFloorDb) : TraceText.NoHissFloor());
            }
        }

        if (_boundAnnounce)
        {
            _boundAnnounce = false;
            if (WantsDetail())
            {
                Detail(TraceText.QuietingEnded(CarrierSenseBound / (double)SampleRate));
            }
        }

        if (_transition)
        {
            _transition = false;
            _access.SetCarrierSense(_quiet);
        }
    }

    /// <summary>The station's own transmission is starting at <paramref name="sampleIndex"/>: its receiver is muted from a symbol before, so a quieting seen so far ends here and nothing is measured until it ends.</summary>
    private void CarrierSenseOwnTransmissionStarted(long sampleIndex)
    {
        _ownMuteFrom = sampleIndex - MuteBeforeOwnTransmission;
        _ownMuteUntil = long.MaxValue;
        _rearming = true;
        _rearmRun = 0;
        if (_quiet)
        {
            _quiet = false;
            _access.SetCarrierSense(false);
        }
    }

    /// <summary>The station's own transmission ended at <paramref name="sampleIndex"/>: its receiver stays muted (and the radio deaf) for a while, so the sense waits for the band to come back before it is trusted.</summary>
    private void CarrierSenseOwnTransmissionEnded(long sampleIndex)
    {
        _ownMuteUntil = sampleIndex + MuteAfterOwnTransmission;
        _rearming = true;
        _rearmRun = 0;
    }

    /// <summary>Audio the audio layer dropped passed as silence: it says nothing about the band, so the sense waits for real audio again.</summary>
    private void CarrierSenseSkipped()
    {
        _rearming = true;
        _rearmRun = 0;
        if (_quiet)
        {
            _quiet = false;
            _access.SetCarrierSense(false);
        }
    }
}
