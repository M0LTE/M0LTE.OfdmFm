using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>The level a host may send a tone of its own at, such as its Morse, under the occupied-bandwidth cap (packet-net/pdn-soundmodem#1121).</summary>
public class HostToneTests
{
    /// <summary>Keyed Morse and the bare tone, measured by the FM model at the level allowed: both inside the cap, and the tone over it, guard counted, a little louder.</summary>
    [Fact]
    public void Morse_at_the_level_allowed_is_inside_the_cap_and_no_lower_than_it_need_be()
    {
        int limited = 0;
        foreach (double cap in new[] { 8.5, 11, 12.5, 16 })
        {
            foreach (double deviation in new[] { 2.5, 4, 5.85, 7, 8.5, 10, 12.75 })
            {
                foreach (double hz in new[] { 600.0, 800, 1500, 2100 })
                {
                    double level = OccupiedBandwidth.LoudestToneDbfs(hz, cap, deviation);
                    level.Should().BeLessThanOrEqualTo(0);
                    double tone = LabMeter.WholeKhz(Tone(hz, level, keyed: false), deviation);
                    double morse = LabMeter.WholeKhz(Tone(hz, level, keyed: true), deviation);
                    string at = FormattableString.Invariant($"{hz} Hz at {level:F2} dB, cap {cap}, deviation {deviation}");
                    tone.Should().BeLessThanOrEqualTo(cap - 0.6, at);
                    morse.Should().BeLessThanOrEqualTo(cap - 0.4, at);
                    if (level < 0)
                    {
                        limited++;
                        LabMeter.WholeKhz(Tone(hz, level + 0.2, keyed: false), deviation).Should().BeGreaterThan(cap - OccupiedBandwidth.GuardKhz, at);
                    }
                }
            }
        }

        limited.Should().BeGreaterThan(20);
    }

    // The highest whole or half decibel at which keyed Morse at 1500 Hz measured inside the cap with the guard, before this function was written, in steps
    // of half a decibel. The function goes by a steady tone, without the plain carrier between the dots and dashes, so it answers a little lower.
    [Theory]
    [InlineData(8.5, 5.85, -7.5)]
    [InlineData(11, 4, -0.5)]
    [InlineData(11, 5.85, -3.5)]
    [InlineData(11, 8.5, -7.0)]
    [InlineData(11, 10, -8.5)]
    [InlineData(16, 5.85, 0)]
    [InlineData(16, 10, -3.5)]
    public void It_agrees_with_the_measured_Morse(double cap, double deviation, double measuredDb) =>
        OccupiedBandwidth.LoudestToneDbfs(1500, cap, deviation).Should().BeInRange(measuredDb - 0.8, Math.Min(0, measuredDb + 0.5));

    [Fact]
    public void The_station_answers_for_the_cap_and_the_deviation_it_has_when_asked()
    {
        var station = new Station(new Random(1));
        station.LoudestToneDbfs(1500).Should().Be(0, "there is no cap");
        station.OccupiedBandwidthKhz = 11;
        station.LoudestToneDbfs(1500).Should().Be(OccupiedBandwidth.LoudestToneDbfs(1500, 11, OccupiedBandwidth.AssumedPeakDeviationKhz)).And.BeLessThan(-3);
        station.TellOwnDeviationForTest(63, 10);
        station.LoudestToneDbfs(1500).Should().Be(OccupiedBandwidth.LoudestToneDbfs(1500, 11, 10));
        station.OccupiedBandwidthKhz = 16;
        station.LoudestToneDbfs(1500).Should().Be(OccupiedBandwidth.LoudestToneDbfs(1500, 16, 10));
        station.OccupiedBandwidthKhz = 1000;
        station.LoudestToneDbfs(100).Should().Be(0, "a cap nothing reaches");
        station.OccupiedBandwidthKhz = null;
        station.LoudestToneDbfs(1500).Should().Be(0);
        foreach (double hz in new[] { double.NaN, 0, 99, 8001, double.PositiveInfinity })
        {
            ((Action)(() => station.LoudestToneDbfs(hz))).Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    [Fact]
    public void An_answer_is_kept_until_the_cap_or_the_deviation_changes()
    {
        var station = new Station(new Random(1)) { OccupiedBandwidthKhz = 11 };
        void Asked(int workedOut, double cap, double deviation)
        {
            for (int i = 0; i < 3; i++)
            {
                station.LoudestToneDbfs(1500).Should().Be(OccupiedBandwidth.LoudestToneDbfs(1500, cap, deviation));
                station.LoudestToneDbfs(800).Should().Be(OccupiedBandwidth.LoudestToneDbfs(800, cap, deviation));
            }

            station.ToneLevelsWorkedOut.Should().Be(workedOut, "two tones, asked three times each, at each cap and deviation");
        }

        Asked(2, 11, OccupiedBandwidth.AssumedPeakDeviationKhz);
        station.TellOwnDeviationForTest(63, 10);
        Asked(4, 11, 10);
        station.OccupiedBandwidthKhz = 9;
        Asked(6, 9, 10);
        station.OccupiedBandwidthKhz = 9;
        Asked(6, 9, 10);
        for (int hz = 1000; hz < 1100; hz++)
        {
            station.LoudestToneDbfs(hz).Should().Be(OccupiedBandwidth.LoudestToneDbfs(hz, 9, 10));
        }
    }

    // A tone, bare or keyed as M0LTE at 20 words a minute with 5 ms raised-cosine edges, as the host program keys it.
    private static double[] Tone(double hz, double dbfs, bool keyed)
    {
        const int Dot = 2880;
        const int Edge = 240;
        var envelope = new List<double>();
        foreach (char key in keyed ? "-- ----- .-.. - ." : "=")
        {
            int length = key switch { '-' => 3 * Dot, '.' => Dot, '=' => 48000, _ => 0 };
            for (int i = 0; i < length; i++)
            {
                int from = Math.Min(i, length - 1 - i);
                envelope.Add(keyed && from < Edge ? 0.5 - (0.5 * Math.Cos(Math.PI * from / Edge)) : 1);
            }

            envelope.AddRange(new double[!keyed ? 0 : key == ' ' ? 2 * Dot : Dot]);
        }

        double peak = Math.Pow(10, dbfs / 20);
        return [.. envelope.Select((e, i) => peak * e * Math.Cos(2 * Math.PI * hz * i / BurstRenderer.SampleRate))];
    }
}
