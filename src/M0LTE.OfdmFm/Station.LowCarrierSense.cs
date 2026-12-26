namespace M0LTE.OfdmFm;

// Carrier sense on a receiver whose audio stops below 10 kHz (M0LTE.OfdmFm#205): a handheld's speaker connector, or any radio with a voice filter in its receive audio.
//
// The sense in Station.CarrierSense.cs listens between 10 and 16 kHz, where such a receiver gives nothing but the sound card's own noise. Its hiss is there lower down, and falls away steeply. This sense finds the highest band
// in which the hiss stands clear of the card's noise and listens there. It runs only while the other one has no floor to use, so a data port is not affected.
//
// The modem's own signal can reach into a band this low, so the band alone does not say when a carrier has gone. Two things do the work. A carrier arrives with nothing on it, for the length of the sender's lead-in, and then the
// whole of the audio falls, by about 40 dB on the handhelds this was found on: that is the edge. And the quieting ends only when the hiss is back, in the band and in the whole audio at once.
//
// After its own transmission such a radio can stay deaf for half a second, which looks the same as a carrier. Until the hiss has been heard again, quiet audio is a carrier only once it has lasted a second.

public sealed partial class Station
{
    /// <summary>The bands the hiss is looked for in, Hz, highest first. None lower: from 3 to 4 kHz the edge of an ordinary burst was taken for hiss.</summary>
    internal static readonly (double Low, double High)[] LowSenseBands = [(7000, 10000), (5000, 7000), (4000, 5000)];

    /// <summary>
    /// The band the hiss must also be back in before a carrier is taken to have gone, Hz. A Morse tone's third harmonic falls in the band in use, and the tone is nearly as loud as the hiss: it brings both of those back, and leaves this one 20 dB down.
    /// </summary>
    internal static readonly (double Low, double High) LowSenseCheckBand = (2000, 3000);

    /// <summary>The index of <see cref="LowSenseCheckBand"/> after those of <see cref="LowSenseBands"/>, wherever a block's bands are kept.</summary>
    private static readonly int s_lowCheck = LowSenseBands.Length;

    /// <summary>
    /// A band-pass of eight poles (Butterworth) for each of <see cref="LowSenseBands"/>, as four sections of b0, b1, b2, a1, a2 at 48 kHz. Steep, because the hiss of these receivers falls by about 20 dB in 1 kHz and the modem's
    /// signal may end at the band's edge: the gentler filters of the 10 to 16 kHz sense would measure what is below the band.
    /// </summary>
    private static readonly double[][] s_lowSenseSections = [.. LowSenseBands.Append(LowSenseCheckBand).Select(b => BandPassSections(b.Low, b.High))];

    /// <summary>How far a band's hiss must stand above the audio at 10 to 16 kHz, per hertz, to be used: 15.8 times, 12 dB. A carrier then has room to quiet it by more than <see cref="LowQuietShare"/>.</summary>
    private const double LowStandShare = 15.8;

    /// <summary>The band is quiet below this share of its hiss: 0.2, 7 dB down. During data the band stays 10 dB or more down on both handhelds.</summary>
    private const double LowQuietShare = 0.2;

    /// <summary>The whole audio has fallen too, below this share of its hiss: 0.1, 10 dB down. That is a carrier with nothing on it, as each one begins.</summary>
    private const double LowBareShare = 0.1;

    /// <summary>The band is back above this share of its hiss: 0.4, 4 dB down.</summary>
    private const double LowReturnShare = 0.4;

    /// <summary>The check band is back within this share of its hiss: 0.2, 7 dB either way. Its hiss, averaged over 5 ms, all but never dips so far.</summary>
    private const double LowCheckShare = 0.2;

    /// <summary>The whole audio is back within this ratio of its hiss: 2, 3 dB either way.</summary>
    private const double LowOverallShare = 2.0;

    /// <summary>Samples the band and the whole audio must both be quiet for a carrier: 10 ms.</summary>
    private const int LowBareSamples = 480;

    /// <summary>Samples the band alone must be quiet for a carrier: 40 ms. Its hiss is spiky and dips further than the whole audio does.</summary>
    private const int LowQuietSamples = 1920;

    /// <summary>Samples the hiss must be back for: 20 ms.</summary>
    private const int LowReturnSamples = 960;

    /// <summary>How far the smoothed band lags a carrier's edge when it crosses <see cref="LowQuietShare"/>, samples: the 5 ms time constant times the logarithm of five, 8 ms.</summary>
    private const int LowEdgeLag = 386;

    /// <summary>How long quiet audio after the station's own transmission may be the radio still deaf, samples: 1 s. The handhelds take up to half a second.</summary>
    private const int LowDeafSamples = 48000;

    /// <summary>Blocks of 100 ms the hiss is read from: 30, three seconds, gathered from the gaps on a busy channel.</summary>
    private const int LowFloorBlocks = 30;

    /// <summary>Blocks kept: the three seconds, the detector frames left for a burst found late, and room for blocks a burst struck out.</summary>
    private const int LowBlocksKept = 64;

    /// <summary>The largest ratio between the loudest and quietest block of the band in the stretch: 4 (6 dB). A speaker's hiss is spiky this high up.</summary>
    private const double LowSteadyShare = 4.0;

    /// <summary>Blocks averaged before the shape is compared: 10, one second. A speaker's hiss is too spiky to compare a block at a time.</summary>
    private const int LowShapeBlocks = 10;

    /// <summary>The same, where the band is above the level that reads as a carrier: 2. The hiss came back at another level while the carrier was on.</summary>
    private const int LowBackSeconds = 2;

    /// <summary>Blocks in a row 6 dB or more over the level read, with no burst on the air, that show it was never the hiss: 10, one second. A station that starts under a signal can read that instead.</summary>
    private const int LowWrongBlocks = 10;

    /// <summary>Six decibels.</summary>
    private const double LowWrongShare = 4.0;

    /// <summary>Samples of audio at the top at a level the other sense can use before this one gives way to it: 20 ms. No carrier raises the top that far.</summary>
    private const int LowTopSamples = 960;

    /// <summary>The largest ratio between the whole audio's loudest and quietest in a block: 10 (10 dB). A carrier arriving or going moves it further.</summary>
    private const double LowEdgeShare = 10.0;

    /// <summary>How far some band must stand clear in a block for it to be kept: 6.3 times, 8 dB. Less is a carrier.</summary>
    private const double LowBlockStandShare = 6.3;

    /// <summary>Seconds in a row with the hiss's own shape during a quieting before it is the receive level that moved and not a carrier: 15, longer than any burst.</summary>
    private const int LowMovedSeconds = 15;

    /// <summary>The largest change in the band's share of the whole audio, over the fifteen seconds, for the shape to be the hiss's own: 1.41 (1.5 dB). A gain change keeps the share; data on the weaker of the handhelds shifts it by 4 dB.</summary>
    private const double LowShapeShare = 1.41;

    /// <summary>The largest change in any one of those seconds: 2 (3 dB), room for a crackle.</summary>
    private const double LowShapeSecond = 2.0;

    /// <summary>Unoccupied blocks of hiss with no band to use before the station says so: 100, ten seconds.</summary>
    private const int LowNothingBlocks = 100;

    /// <summary>Quiet, steady blocks in a row that end a hold on a level no burst has confirmed: 200, twenty seconds, longer than any burst. The level may have been a signal's, and the quiet the signal gone.</summary>
    private const int LowIdleBlocks = 200;

    /// <summary>The same once that has happened, until a burst confirms the level: 50, five seconds.</summary>
    private const int LowIdleAgainBlocks = 50;

    /// <summary>Blocks in a row well over the level, while a carrier is held on a level no burst has confirmed, that show it was not the hiss: 150, fifteen seconds, longer than any burst.</summary>
    private const int LowWrongHeldBlocks = 150;

    /// <summary>How many more blocks of hiss than of quiet a receiver that has had hiss at the top must give before its hiss is believed: 150, fifteen seconds, longer than any burst.</summary>
    private const int LowWaryBlocks = 150;

    private readonly double[][] _lowState = [new double[8], new double[8], new double[8], new double[8]];
    private readonly double[] _lowSums = new double[LowSenseBands.Length + 1];
    private readonly double[,] _lowBlockBands = new double[LowBlocksKept, LowSenseBands.Length + 1];
    private readonly double[] _lowBlockTop = new double[LowBlocksKept];
    private readonly double[] _lowBlockOverall = new double[LowBlocksKept];
    private readonly long[] _lowBlockEnd = new long[LowBlocksKept];
    private readonly bool[] _lowBlockClean = new bool[LowBlocksKept];
    private int _lowBlockNext;
    private int _lowBlocksStored;
    private int _lowBlockCount;
    private long _lowBlockLastIndex = long.MinValue;
    private double _lowTopSum;
    private double _lowOverallSum;
    private bool _lowBlockOk;

    /// <summary>The band in use, an index into <see cref="LowSenseBands"/>, or -1 with none.</summary>
    private int _lowBand = -1;
    private double _lowPower;
    private double _lowFloor;
    private double _lowCheckPower;
    private double _lowCheckFloor;
    private double _lowOverallFloor;
    private double _lowAnnounced;
    private bool _lowQuiet;
    private bool _lowEdgeSeen;
    private long _lowQuietAt;
    private bool _lowHeard;
    private int _lowBareRun;
    private int _lowBelowRun;
    private int _lowReturnRun;
    private int _lowDeafRun;
    private int _lowSilentHeld;
    private int _lowMoved;
    private int _lowShapeBlocks;
    private int _lowBackSeconds;
    private int _lowWrong;
    private int _lowTopRun;
    private double _lowBlockMin;
    private double _lowBlockMax;
    private bool _lowTouched;
    private bool _lowBlockSilent;

    /// <summary>A burst was timed from an edge this level gave, so the level is the hiss.</summary>
    private bool _lowProven;

    /// <summary>A hold ran out on steady quiet: no carrier is held for again until the hiss is back.</summary>
    private bool _lowSpent;

    /// <summary>One has, since a burst last confirmed the level.</summary>
    private bool _lowSpentBefore;

    /// <summary>The receiver has had hiss at the top of its audio: what is loud lower down may be a signal, and is believed only once it has lasted.</summary>
    private bool _lowWary;
    private int _lowWaryScore;
    private int _lowIdleRun;
    private double _lowIdleMin;
    private double _lowIdleMax;
    private double _lowShapeBand;
    private double _lowShapeOverall;
    private double _lowShapeSum;
    private int _lowNothing;
    private bool _lowTransition;
    private bool _lowAnnounce;
    private bool _lowNothingAnnounce;
    private bool _lowNothingSaid;

    /// <summary>The band the low sense listens in, Hz, or null while it has none. For tests.</summary>
    internal (double Low, double High)? LowCarrierSenseBand => _lowBand < 0 ? null : LowSenseBands[_lowBand];

    /// <summary>The hiss in that band, dBFS. For tests.</summary>
    internal double LowCarrierSenseFloorDb => _lowBand < 0 ? double.NegativeInfinity : 10 * Math.Log10(_lowFloor);

    /// <summary>Whether the low sense holds the channel for a carrier now. For tests.</summary>
    internal bool LowCarrierSenseQuiet => _lowQuiet;

    /// <summary>Whether the low sense can be relied on: it has a band, and the hiss has been heard since the station last transmitted.</summary>
    internal bool LowCarrierSenseReady => _lowBand >= 0 && _lowHeard;

    private static double[] BandPassSections(double low, double high)
    {
        // The analogue prototype's poles, moved to the band and then to the z plane (bilinear, with both edges pre-warped). Each section has one zero at 0 Hz and one at half the sample rate.
        double w1 = 2 * SampleRate * Math.Tan(Math.PI * low / SampleRate);
        double w2 = 2 * SampleRate * Math.Tan(Math.PI * high / SampleRate);
        double width = w2 - w1;
        double centre = Math.Sqrt(w1 * w2);
        double middle = 2 * Math.Atan(centre / (2 * SampleRate));
        var unit = System.Numerics.Complex.FromPolarCoordinates(1, -middle);
        var sections = new double[20];
        int at = 0;
        for (int k = 0; k < 2; k++)
        {
            System.Numerics.Complex p = System.Numerics.Complex.FromPolarCoordinates(width / 2, Math.PI * (5 + (2 * k)) / 8);
            System.Numerics.Complex root = System.Numerics.Complex.Sqrt((p * p) - (centre * centre));
            foreach (System.Numerics.Complex s in (System.Numerics.Complex[])[p + root, p - root])
            {
                System.Numerics.Complex z = ((2 * SampleRate) + s) / ((2 * SampleRate) - s);
                double a1 = -2 * z.Real;
                double a2 = (z.Real * z.Real) + (z.Imaginary * z.Imaginary);
                double gain = System.Numerics.Complex.Abs((1 + (a1 * unit) + (a2 * unit * unit)) / (1 - (unit * unit)));
                sections[at++] = gain;
                sections[at++] = 0;
                sections[at++] = -gain;
                sections[at++] = a1;
                sections[at++] = a2;
            }
        }

        return sections;
    }

    private static double Filter(double[] c, double[] state, double v)
    {
        for (int k = 0; k < 4; k++)
        {
            int c0 = k * 5;
            double o = (c[c0] * v) + state[k * 2];
            state[k * 2] = (c[c0 + 1] * v) - (c[c0 + 3] * o) + state[(k * 2) + 1];
            state[(k * 2) + 1] = (c[c0 + 2] * v) - (c[c0 + 4] * o);
            v = o;
        }

        return v;
    }

    /// <summary>
    /// One sample for the low sense, after the 10 to 16 kHz sense has measured it: <paramref name="x"/> is the audio and <paramref name="top"/> what the 10 to 16 kHz filter made of it. Returns true when the channel changes at this sample.
    /// </summary>
    private bool MeasureLowSense(double x, double top, bool silent, bool hostAuthority, long index)
    {
        if (_floorWarm && _floorUsable)
        {
            // The top of the audio carries the receiver's hiss after all: that sense has the channel.
            _lowWary = true;
            _lowWaryScore = 0;
            return _lowBand >= 0 && DropLowSense();
        }

        double alpha = 1.0 / (SampleRate * OverallSmoothSeconds);
        if (_lowBand < 0)
        {
            for (int b = 0; b <= s_lowCheck; b++)
            {
                double v = Filter(s_lowSenseSections[b], _lowState[b], x);
                _lowSums[b] += v * v;
            }
        }
        else
        {
            double v = Filter(s_lowSenseSections[_lowBand], _lowState[_lowBand], x);
            _lowSums[_lowBand] += v * v;
            _lowPower += alpha * ((v * v) - _lowPower);
            double c = Filter(s_lowSenseSections[s_lowCheck], _lowState[s_lowCheck], x);
            _lowSums[s_lowCheck] += c * c;
            _lowCheckPower += alpha * ((c * c) - _lowCheckPower);
        }

        _lowTouched = false;
        bool changed = AccumulateLowBlock(top, silent, index);
        if (changed || _lowBand < 0)
        {
            return changed || _lowTouched;
        }

        _lowTopRun = _bandPower >= MinimumFloorRms * MinimumFloorRms ? _lowTopRun + 1 : 0;
        if (_lowTopRun >= LowTopSamples)
        {
            // There is a receiver's hiss at the top. What was read down here, before it was heard, was a signal.
            DropLowSense();
            return true;
        }

        if (hostAuthority)
        {
            // The radio is the authority, and the channel has let go of this sense already.
            _lowQuiet = false;
            return _lowTouched;
        }

        bool below = !silent && _lowPower < _lowFloor * LowQuietShare;
        bool back = _lowPower >= _lowFloor * LowReturnShare && _lowCheckPower >= _lowCheckFloor * LowCheckShare && _lowCheckPower * LowCheckShare <= _lowCheckFloor && _overallPower * LowOverallShare >= _lowOverallFloor && _overallPower <= _lowOverallFloor * LowOverallShare;
        _lowBelowRun = below ? _lowBelowRun + 1 : 0;
        _lowBareRun = below && _overallPower < _lowOverallFloor * LowBareShare ? _lowBareRun + 1 : 0;
        _lowReturnRun = back ? _lowReturnRun + 1 : 0;
        bool returned = _lowReturnRun >= LowReturnSamples;
        if (_lowQuiet)
        {
            _lowSilentHeld = silent ? _lowSilentHeld + 1 : 0;
            if (returned || _lowSilentHeld >= SilenceHoldSamples)
            {
                _lowHeard |= returned;
                return EndLowQuiet();
            }

            if (index - _lowQuietAt >= CarrierSenseBound)
            {
                _boundAnnounce = true;
                _boundHeld = CarrierSenseBound;
                return DropLowSense();
            }

            return false;
        }

        _lowSpent &= !returned;
        if (returned && !_lowHeard)
        {
            // Applied at this sample: the reply turns follow it.
            _lowHeard = true;
            return true;
        }

        _lowDeafRun = _lowHeard ? 0 : _lowDeafRun + 1;
        if (!_lowSpent && (_lowBareRun >= LowBareSamples || _lowBelowRun >= LowQuietSamples) && (_lowHeard || _lowDeafRun >= LowDeafSamples))
        {
            // Where the hiss has not been heard since the station's own transmission, the carrier's start was not seen, so it times no one's key-up.
            _lowQuiet = true;
            _lowEdgeSeen = _lowHeard;
            _lowHeard = true;
            _lowQuietAt = index - _lowBelowRun + 1 - LowEdgeLag;
            _lowSilentHeld = 0;
            _lowMoved = 0;
            _lowBackSeconds = 0;
            _lowShapeBlocks = 0;
            _lowShapeBand = 0;
            _lowShapeOverall = 0;
            _lowShapeSum = 0;
            _lowTransition = true;
            return true;
        }

        return _lowTouched;
    }

    /// <summary>Gathers 100 ms blocks and, as each completes, reads the hiss from the unoccupied ones. Returns true when the channel changes.</summary>
    private bool AccumulateLowBlock(double top, bool silent, long index)
    {
        if (index != _lowBlockLastIndex + 1)
        {
            // A gap: the station's own transmission, or dropped audio. The averages settle over the first block after it.
            _lowBlockCount = 0;
            _lowBlockOk = false;
            Array.Clear(_lowSums);
            _lowTopSum = 0;
            _lowOverallSum = 0;
        }
        else if (_lowBlockCount == 0)
        {
            _lowBlockOk = true;
        }

        if (_lowBlockCount == 0)
        {
            _lowBlockMin = double.MaxValue;
            _lowBlockMax = 0;
            _lowBlockSilent = false;
        }

        _lowBlockMin = Math.Min(_lowBlockMin, _overallPower);
        _lowBlockMax = Math.Max(_lowBlockMax, _overallPower);

        _lowBlockLastIndex = index;
        _lowBlockSilent |= silent;
        if (_access.Busy || silent)
        {
            _lowBlockOk = false;
        }

        _lowTopSum += top * top;
        _lowOverallSum += _overallPower;
        if (++_lowBlockCount < FloorBlockSamples)
        {
            return false;
        }

        _lowBlockCount = 0;
        double overall = _lowOverallSum / FloorBlockSamples;
        bool stands = LowBlockStands();
        bool idle = LowIdleQuiet(stands, overall);
        bool moved = _lowBand >= 0 && (LowLevelWrong(_lowSums[_lowBand] / FloorBlockSamples) || (_lowQuiet && LowLevelMoved(_lowSums[_lowBand] / FloorBlockSamples, overall)));
        bool whole = _lowBlockOk && overall >= MinimumFloorRms * MinimumFloorRms && _lowBlockMax <= _lowBlockMin * LowEdgeShare;
        if (whole && !stands && _lowBand < 0 && !_lowNothingSaid && _lowTopSum < MinimumFloorRms * MinimumFloorRms * FloorBlockSamples && ++_lowNothing >= LowNothingBlocks)
        {
            _lowNothingSaid = true;
            _lowNothingAnnounce = true;
        }

        if (whole && stands)
        {
            int at = _lowBlockNext;
            for (int b = 0; b <= s_lowCheck; b++)
            {
                _lowBlockBands[at, b] = _lowSums[b] / FloorBlockSamples;
            }

            _lowBlockTop[at] = _lowTopSum / FloorBlockSamples;
            _lowBlockOverall[at] = overall;
            _lowBlockEnd[at] = index + 1;
            _lowBlockClean[at] = true;
            _lowBlockNext = (at + 1) % LowBlocksKept;
            _lowBlocksStored = Math.Min(_lowBlocksStored + 1, LowBlocksKept);
            ReadLowFloor(index + 1);
        }

        Array.Clear(_lowSums);
        _lowTopSum = 0;
        _lowOverallSum = 0;
        if (moved)
        {
            DropLowSense();
        }

        return moved || idle;
    }

    /// <summary>Whether any band stands clear of the top of the audio in this block. With none, under a carrier or on a receiver with nothing to use, the block says nothing of the hiss.</summary>
    private bool LowBlockStands()
    {
        double perHertz = Math.Max(_lowTopSum, 1e-14 * FloorBlockSamples) / (CarrierSenseLowPassHz - CarrierSenseHighPassHz);
        for (int b = 0; b < LowSenseBands.Length; b++)
        {
            if (_lowSums[b] >= perHertz * LowBlockStandShare * (LowSenseBands[b].High - LowSenseBands[b].Low))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Counts what the receiver sounds like with no burst on the air. Returns true when a hold has been quiet and steady for so long, on a level no burst has confirmed, that it ends. On a receiver with its squelch closed a signal can be
    /// read as hiss, and what then reads as a carrier is the signal gone. The level is kept, for where it was right: the next carrier after the hiss is back is held for.
    /// </summary>
    private bool LowIdleQuiet(bool stands, double overall)
    {
        if (_lowBlockSilent || _access.BurstOnAir)
        {
            _lowIdleRun = 0;
            return false;
        }

        _lowWaryScore = stands ? Math.Min(_lowWaryScore + 1, LowWaryBlocks) : Math.Max(_lowWaryScore - 1, 0);
        if (stands || !_lowQuiet)
        {
            _lowIdleRun = 0;
            return false;
        }

        _lowIdleMin = _lowIdleRun == 0 ? overall : Math.Min(_lowIdleMin, overall);
        _lowIdleMax = _lowIdleRun == 0 ? overall : Math.Max(_lowIdleMax, overall);
        _lowIdleRun = _lowIdleMax > _lowIdleMin * FloorSteadyShare ? 0 : _lowIdleRun + 1;
        int most = _lowSpentBefore ? LowIdleAgainBlocks : LowIdleBlocks;
        if (_lowProven || _lowIdleRun < most)
        {
            return false;
        }

        _boundAnnounce = true;
        _boundHeld = (long)most * FloorBlockSamples;
        _lowSpent = true;
        _lowSpentBefore = true;
        _lowIdleRun = 0;
        return EndLowQuiet();
    }

    /// <summary>A burst was timed against the carrier edge at <paramref name="edge"/>. If this sense gave it, its level is the hiss: a level read from a signal gives no edge just before a burst.</summary>
    private void LowSenseTimed(long edge)
    {
        if (_lowBand >= 0 && edge == _lowQuietAt)
        {
            _lowProven = true;
            _lowSpentBefore = false;
        }
    }

    /// <summary>
    /// Whether the band has been well over the level read for a second with no burst on the air, or for fifteen while a carrier is held: the level was not the hiss, and is read afresh. A level a burst has confirmed stays, whatever another mode
    /// puts in the band.
    /// </summary>
    private bool LowLevelWrong(double band)
    {
        _lowWrong = band > _lowFloor * LowWrongShare && !_access.BurstOnAir && !_lowProven ? _lowWrong + 1 : 0;
        return _lowWrong >= (_lowQuiet ? LowWrongHeldBlocks : LowWrongBlocks);
    }

    /// <summary>
    /// Whether what reads as a carrier is the receive level turned down, or the hiss is back at another level: the band has kept its share of the whole audio for fifteen seconds. Then the hiss is read afresh.
    /// </summary>
    private bool LowLevelMoved(double band, double overall)
    {
        _lowShapeBand += band;
        _lowShapeOverall += overall;
        if (++_lowShapeBlocks < LowShapeBlocks)
        {
            return false;
        }

        bool above = _lowShapeBand >= _lowFloor * LowQuietShare * LowShapeBlocks;

        // This second's share of the whole audio against the hiss's own.
        double share = _lowShapeBand * _lowOverallFloor / (_lowFloor * Math.Max(_lowShapeOverall, 1e-30));
        _lowShapeBlocks = 0;
        _lowShapeBand = 0;
        _lowShapeOverall = 0;
        if (share > LowShapeSecond || share * LowShapeSecond < 1)
        {
            _lowMoved = 0;
            _lowBackSeconds = 0;
            _lowShapeSum = 0;
            return false;
        }

        _lowShapeSum += share;
        _lowBackSeconds = above ? _lowBackSeconds + 1 : 0;
        if (_lowBackSeconds >= LowBackSeconds && Math.Max(share, 1 / share) <= LowShapeShare)
        {
            return true;
        }

        if (++_lowMoved < LowMovedSeconds)
        {
            return false;
        }

        double mean = _lowShapeSum / LowMovedSeconds;
        _lowMoved = 0;
        _lowShapeSum = 0;
        return mean <= LowShapeShare && mean * LowShapeShare >= 1;
    }

    /// <summary>A burst began at <paramref name="index"/>: no block from there on is hiss.</summary>
    private void LowSenseBurst(long index)
    {
        for (int k = 0; k < _lowBlocksStored; k++)
        {
            if (_lowBlockEnd[k] > index)
            {
                _lowBlockClean[k] = false;
            }
        }

        _lowBlockOk = false;
    }

    /// <summary>
    /// Reads the hiss from the newest three seconds of unoccupied blocks that ended two detector frames ago or more, if they are steady. With no band in use it picks the highest one that stands clear of the audio at 10 to 16 kHz;
    /// with one, it follows the level.
    /// </summary>
    private void ReadLowFloor(long now)
    {
        Span<double> bands = stackalloc double[LowSenseBands.Length];
        Span<double> min = stackalloc double[LowSenseBands.Length];
        Span<double> max = stackalloc double[LowSenseBands.Length];
        bands.Clear();
        min.Fill(double.MaxValue);
        max.Clear();
        double top = 0;
        double check = 0;
        double overall = 0;
        double overallMin = double.MaxValue;
        double overallMax = 0;
        int found = 0;

        // With no level yet, blocks with the edge of a carrier in them are quieter than the hiss, and a crackle's are louder: both are passed over. The hiss is taken from the upper quarter of what is kept.
        double hiss = 0;
        if (_lowBand < 0)
        {
            if (_lowWary && _lowWaryScore < LowWaryBlocks)
            {
                return;
            }

            Span<double> kept = stackalloc double[LowBlocksKept];
            int count = 0;
            for (int k = 0; k < _lowBlocksStored; k++)
            {
                if (_lowBlockClean[k])
                {
                    kept[count++] = _lowBlockOverall[k];
                }
            }

            kept = kept[..count];
            kept.Sort();
            hiss = count == 0 ? 0 : kept[count * 3 / 4];
        }

        for (int back = 1; back <= _lowBlocksStored && found < LowFloorBlocks; back++)
        {
            int at = (_lowBlockNext - back + LowBlocksKept) % LowBlocksKept;
            if (!_lowBlockClean[at] || now - _lowBlockEnd[at] < 2L * CandidateReach || (_lowBand < 0 && (_lowBlockOverall[at] * FloorSteadyShare < hiss || _lowBlockOverall[at] > hiss * FloorSteadyShare)))
            {
                continue;
            }

            found++;
            top += _lowBlockTop[at];
            overall += _lowBlockOverall[at];
            check += _lowBlockBands[at, s_lowCheck];
            overallMin = Math.Min(overallMin, _lowBlockOverall[at]);
            overallMax = Math.Max(overallMax, _lowBlockOverall[at]);
            for (int b = 0; b < bands.Length; b++)
            {
                double p = _lowBlockBands[at, b];
                bands[b] += p;
                min[b] = Math.Min(min[b], p);
                max[b] = Math.Max(max[b], p);
            }
        }

        if (found < LowFloorBlocks || overallMax > overallMin * FloorSteadyShare)
        {
            return;
        }

        top /= found;
        overall /= found;
        if (top >= MinimumFloorRms * MinimumFloorRms)
        {
            // There is audio enough at the top for the other sense to judge.
            return;
        }

        double perHertz = Math.Max(top, 1e-14) / (CarrierSenseLowPassHz - CarrierSenseHighPassHz);
        int first = _lowBand < 0 ? 0 : _lowBand;
        int last = _lowBand < 0 ? bands.Length - 1 : _lowBand;
        for (int b = first; b <= last; b++)
        {
            double level = bands[b] / found;
            if (level < perHertz * LowStandShare * (LowSenseBands[b].High - LowSenseBands[b].Low) || max[b] > min[b] * LowSteadyShare)
            {
                continue;
            }

            if (_lowBand < 0)
            {
                _lowBand = b;
                _lowPower = level;
                _lowCheckPower = check / found;
                _lowHeard = true;
                _lowTouched = true;
                _lowWrong = 0;
                _lowProven = false;
                _lowIdleRun = 0;
                _lowTopRun = 0;
                _lowDeafRun = 0;
                _lowAnnounced = 0;
                _lowBareRun = 0;
                _lowBelowRun = 0;
                _lowReturnRun = 0;
            }

            _lowFloor = level;
            _lowOverallFloor = overall;
            _lowCheckFloor = check / found;
            if (level >= _lowAnnounced * FloorSteadyShare || _lowAnnounced >= level * FloorSteadyShare)
            {
                _lowAnnounced = level;
                _lowAnnounce = true;
            }

            return;
        }
    }

    private bool EndLowQuiet()
    {
        if (!_lowQuiet)
        {
            return false;
        }

        _lowQuiet = false;
        _lowTransition = true;
        return true;
    }

    /// <summary>Gives up the band and its level, to be read afresh. Returns true when that ends a quieting.</summary>
    private bool DropLowSense()
    {
        _lowBand = -1;
        _lowFloor = 0;
        _lowOverallFloor = 0;
        _lowProven = false;
        _lowSpent = false;
        _lowSpentBefore = false;
        _lowIdleRun = 0;
        _lowWrong = 0;
        _lowBlocksStored = 0;
        _lowBlockNext = 0;
        _lowHeard = false;
        foreach (double[] state in _lowState)
        {
            Array.Clear(state);
        }

        return EndLowQuiet();
    }

    /// <summary>The station's own transmission began, or audio was dropped: a quieting ends here (the caller tells the channel), and the hiss must be heard again.</summary>
    private void LowSenseInterrupted()
    {
        _lowHeard = false;
        _lowDeafRun = 0;
        _lowBareRun = 0;
        _lowBelowRun = 0;
        _lowReturnRun = 0;
        if (_lowQuiet)
        {
            _lowQuiet = false;
            _lowTransition = false;
            _access.SetCarrierSense(false);
        }
    }

    /// <summary>Applies what <see cref="MeasureLowSense"/> found, at the sample the clock now reads.</summary>
    private void ApplyLowSense()
    {
        if (_lowAnnounce)
        {
            _lowAnnounce = false;
            if (_lowBand >= 0 && WantsDetail())
            {
                Detail(TraceText.HissFloorBetween(LowCarrierSenseFloorDb, LowSenseBands[_lowBand].Low, LowSenseBands[_lowBand].High));
            }
        }

        if (_lowNothingAnnounce)
        {
            _lowNothingAnnounce = false;
            if (WantsDetail())
            {
                Detail(TraceText.NoHissFloor());
            }
        }

        if (!_lowTransition)
        {
            return;
        }

        _lowTransition = false;
        _access.SetCarrierSense(_lowQuiet);
        if (!_lowQuiet)
        {
            CarrierGone(SampleCount);
        }
        else if (_lowEdgeSeen)
        {
            CarrierArrived(_lowQuietAt);
        }
    }
}
