using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// The RF evidence behind the cap's opening-band rule (packet-net/pdn-soundmodem#887). A three-band ladder was recorded as 48 kHz IQ from a
/// measured narrow FM data port whose transmitter is linear to full scale, and every burst was measured with the ITU 99 percent definition on the
/// constant-envelope signal. The figures are the medians of the two sends (one for the identification), in kHz, at the measured full scale of
/// 5.85 kHz peak deviation. They pin the two rows the cap uses: the payload band for the whole burst and the opening band for the start.
/// <para>
/// This is field evidence, not a simulation: the test fails if a table row is lowered under what the radio measured. It names no site or station.
/// </para>
/// </summary>
public class CapRfEvidenceTests
{
    private const double PeakDeviationKhz = OccupiedBandwidth.AssumedPeakDeviationKhz;

    // band, drive, whole burst, opening (training and header), first 50 ms, last 50 ms. Medians over the sends. The band is the first list's (0 the
    // 8 kHz band to 7 the 1 kHz one) and the format numbers in the notes are that list's, as measured; FirstList gives each band's top edge.
    private static readonly (int Band, double Drive, double Whole, double Opening, double First50, double Last50)[] Measured =
    [
        (5, 6, 13.51, 13.84, 14.25, 10.11), // 2 kHz, +6, format 180
        (5, 3, 10.93, 11.34, 12.42, 7.75),  // 2 kHz, +3, format 184
        (5, 0, 8.37, 8.73, 9.87, 6.16),     // 2 kHz, 0, formats 186 to 191
        (3, 3, 12.10, 14.83, 15.25, 9.92),  // 4 kHz, +3, formats 118 and 120
        (3, 0, 9.57, 12.69, 12.94, 7.48),   // 4 kHz, 0, formats 122, 124 and 126
        (2, 6, 15.19, 17.11, 17.20, 13.08), // 5 kHz, +6, format 84
        (2, 3, 12.77, 14.84, 15.29, 11.99), // 5 kHz, +3, format 87
        (2, 0, 10.20, 12.97, 12.96, 8.50),  // 5 kHz, 0, formats 90 and 93
        (6, 6, 12.82, 12.93, 13.32, 12.72), // the identification, 1.5 kHz, format 192
    ];

    [Fact]
    public void The_payload_row_bounds_the_measured_whole_burst()
    {
        foreach (var (band, drive, whole, _, _, _) in Measured)
        {
            double table = OccupiedBandwidth.KhzAt(FirstList.TopOfBand[band], OccupiedBandwidth.RmsDeviationKhz(drive, PeakDeviationKhz));
            table.Should().BeGreaterThanOrEqualTo(whole - 0.15, "band {0} at {1} dB: the whole-burst row covers the radio's {2:F2} kHz", band, drive, whole);
        }
    }

    [Fact]
    public void The_opening_band_row_bounds_the_measured_opening()
    {
        foreach (var (band, drive, _, opening, _, _) in Measured)
        {
            double row = OccupiedBandwidth.KhzAt(OccupiedBandwidth.OpeningTop(FirstList.TopOfBand[band]), OccupiedBandwidth.RmsDeviationKhz(drive, PeakDeviationKhz));
            row.Should().BeGreaterThanOrEqualTo(opening, "band {0} at {1} dB: the opening-band row covers the radio's {2:F2} kHz", band, drive, opening);
        }
    }

    [Fact]
    public void The_opening_band_row_is_the_start_allowance_and_the_end_needs_none()
    {
        foreach (var (band, drive, whole, _, first50, last50) in Measured)
        {
            double row = OccupiedBandwidth.KhzAt(OccupiedBandwidth.OpeningTop(FirstList.TopOfBand[band]), OccupiedBandwidth.RmsDeviationKhz(drive, PeakDeviationKhz));
            row.Should().BeGreaterThanOrEqualTo(first50 - 1.5, "band {0} at {1} dB: the 50 ms onset is within 1.5 kHz of the opening-band row", band, drive);
            last50.Should().BeLessThanOrEqualTo(whole, "band {0} at {1} dB: the end is no wider than the whole burst", band, drive);
        }
    }

    [Fact]
    public void The_full_band_opening_is_what_the_payload_row_misses()
    {
        // The payload row is within half a kilohertz of the opening in the 2 kHz and 1.5 kHz bands, whose openings are only one band wider; it is far
        // under it in the 4 and 5 kHz bands, whose openings are on the full 8 kHz band. That is why the cap uses the opening band's row.
        foreach (var (band, drive, _, opening, _, _) in Measured)
        {
            double payload = OccupiedBandwidth.KhzAt(FirstList.TopOfBand[band], OccupiedBandwidth.RmsDeviationKhz(drive, PeakDeviationKhz));
            if (band is 2 or 3)
            {
                opening.Should().BeGreaterThan(payload, "band {0}: the full-band opening is wider than the payload row", band);
            }
            else
            {
                opening.Should().BeGreaterThan(payload - 0.5, "band {0}: the opening is at most a little wider than the payload row", band);
            }
        }
    }
}
