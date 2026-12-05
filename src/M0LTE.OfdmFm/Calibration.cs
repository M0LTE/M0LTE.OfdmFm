namespace M0LTE.OfdmFm;

/// <summary>
/// The two on-air items of docs/self-tuning-design.md section 3: the station's own calibrated deviation (the Transmit
/// item's calibration bytes) and a neighbour's measurement of a sounding (the Calibration item). Tags are assigned in
/// docs/adaptation-protocol.md. Values are fixed-width and rounded as the design says: peak deviation in 0.05 kHz
/// units, the anchor as a class and a hop count, the onset of limiting in tenths of a decibel below full scale, and each
/// response as a signed nibble of decibels.
/// </summary>
internal static class CalibrationCodec
{
    /// <summary>The Transmit item's tag: the sender's calibrated peak deviation at full scale and how it is anchored. Two bytes.</summary>
    public const byte TransmitTag = 4;

    /// <summary>The Calibration item's tag: a sounding's result, from its measuree back to the sender. Four bytes.</summary>
    public const byte CalibrationTag = 5;

    /// <summary>The capability word's flag for "measures soundings".</summary>
    public const int FeatureMeasuresSoundings = CapabilityFlags.MeasuresSoundings;

    /// <summary>The capability word's flag for "tuning": the station sends the Tune item and may use an advised drive offset. Bit 1.</summary>
    public const int FeatureTuning = CapabilityFlags.Tuning;

    /// <summary>Anchor class: no anchor, so any figure is only a ratio.</summary>
    public const int AnchorNone = 0;

    /// <summary>Anchor class: the receiver's audio layer is its own FM demodulator on IQ, and the host gave the scale.</summary>
    public const int AnchorDemodulator = 1;

    /// <summary>Anchor class: the receiver calibrated its own scale from a transmitter whose deviation it was told.</summary>
    public const int AnchorTransmitter = 2;

    /// <summary>Anchor class: the receiver used its own open-squelch noise (not built; carries a 3 dB guard).</summary>
    public const int AnchorNoise = 3;

    /// <summary>Bytes of each deviation/anchor item's value.</summary>
    public const int DeviationBytes = 2;

    /// <summary>Bytes of the calibration item's value.</summary>
    public const int CalibrationBytes = 4;

    /// <summary>The guard one hop adds to a figure's uncertainty, dB. The figure itself is not changed; callers that put it to work add this for each hop.</summary>
    public const double HopGuardDb = 0.5;

    public static void WriteDeviation(Span<byte> value, double peakDeviationKhz, int anchorClass, int hops)
    {
        value[0] = EncodeDeviation(peakDeviationKhz);
        value[1] = (byte)(((anchorClass & 3) << 4) | (Math.Clamp(hops, 0, 15) & 15));
    }

    public static bool TryReadDeviation(ReadOnlySpan<byte> value, out double peakDeviationKhz, out int anchorClass, out int hops)
    {
        peakDeviationKhz = 0;
        anchorClass = 0;
        hops = 0;
        if (value.Length < DeviationBytes)
        {
            return false;
        }

        // The design's Transmit item begins with slice 1's four band-limit nibbles and then these two bytes, so a
        // longer item is read from its end and any future addition before the figure is skipped.
        ReadOnlySpan<byte> tail = value[^DeviationBytes..];
        peakDeviationKhz = tail[0] * 0.05;
        anchorClass = tail[1] >> 4;
        hops = tail[1] & 15;
        return anchorClass <= AnchorNoise;
    }

    /// <summary>Writes a neighbour's measurement of our sounding: four bytes as the design lays them out.</summary>
    public static void WriteCalibration(Span<byte> value, SoundingMeasurement measurement, int anchorClass, int hops)
    {
        value[0] = measurement.PeakDeviationKhz is { } khz && measurement.Anchored ? EncodeDeviation(khz) : (byte)0;
        value[1] = (byte)(((anchorClass & 3) << 4) | (Math.Clamp(hops, 0, 15) & 15));
        value[2] = measurement.OnsetDbfs is { } onset ? (byte)Math.Clamp((int)Math.Round(-onset * 10.0), 1, 255) : (byte)0;
        value[3] = (byte)((EncodeResponse(measurement.Response3KhzDb) << 4) | EncodeResponse(measurement.ResponseTopDb));
    }

    public static bool TryReadCalibration(ReadOnlySpan<byte> value, out double peakDeviationKhz, out int anchorClass, out int hops, out double? onsetDbfs, out double response3KhzDb, out double responseTopDb)
    {
        peakDeviationKhz = 0;
        anchorClass = 0;
        hops = 0;
        onsetDbfs = null;
        response3KhzDb = 0;
        responseTopDb = 0;
        if (value.Length < CalibrationBytes)
        {
            return false;
        }

        // The four bytes are the figure; anything a later version appends is ignored, as the design's readers take the
        // bytes they know and ignore the rest.
        peakDeviationKhz = value[0] * 0.05;
        anchorClass = value[1] >> 4;
        hops = value[1] & 15;
        if (anchorClass > AnchorNoise)
        {
            return false;
        }

        onsetDbfs = value[2] == 0 ? null : -value[2] / 10.0;
        response3KhzDb = DecodeResponse(value[3] >> 4);
        responseTopDb = DecodeResponse(value[3] & 15);
        return true;
    }

    private static byte EncodeDeviation(double khz) => (byte)Math.Clamp((int)Math.Round(khz / 0.05), 0, 255);

    private static int EncodeResponse(double db) => double.IsNaN(db) ? 0 : Math.Clamp((int)Math.Round(db), -8, 7) & 15;

    private static double DecodeResponse(int nibble)
    {
        int v = nibble >= 8 ? nibble - 16 : nibble;
        return v;
    }
}
