using AwesomeAssertions;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// Channel occupancy (packet-net/pdn-soundmodem#910 and #974): the share of the last minute and last ten minutes the channel was busy, split into this station's own transmissions, other stations' bursts
/// that were found and read, and the rest. The counters are on the sample clock in the channel-access rules; these tests drive that clock and the station's own.
/// </summary>
public class ChannelOccupancyTests
{
    private const long Second = 48000;

    [Fact]
    public void A_station_that_hears_nothing_reports_zero()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(70 * Second);
        ChannelOccupancyShare minute = rig.Access.OccupancyAt(rig.Clock.Now).LastMinute;
        minute.Busy.Should().Be(0);
        minute.Own.Should().Be(0);
        minute.OthersRead.Should().Be(0);
        minute.Unreadable.Should().Be(0);
    }

    [Fact]
    public void This_stations_own_transmission_counts_as_own_for_its_length()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(6 * Second);
        rig.Access.Enqueue(new float[100], TransmitClass.Expedited);
        rig.Access.Update();
        rig.Access.Active.Should().NotBeNull("the channel has been clear");
        rig.PlayActive((int)Second);

        ChannelOccupancyShare minute = rig.Access.OccupancyAt(rig.Clock.Now).LastMinute;
        minute.Own.Should().BeApproximately(1.0 / 7.0, 1.0 / 7.0 * 0.10, "one second of the station's seven");
        minute.OthersRead.Should().Be(0);
        minute.Unreadable.Should().Be(0);
    }

    [Fact]
    public void Another_stations_read_burst_counts_as_read_traffic_for_its_length()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(6 * Second);
        rig.Access.HoldUntil(11 * Second);
        rig.Clock.AdvanceTo(12 * Second);
        ChannelOccupancyShare minute = rig.Access.OccupancyAt(12 * Second).LastMinute;
        minute.OthersRead.Should().BeApproximately(5.0 / 12.0, 5.0 / 12.0 * 0.10);
        minute.Own.Should().Be(0);
        minute.Unreadable.Should().Be(0);
    }

    [Fact]
    public void An_unreadable_signal_and_a_carrier_indication_count_as_the_rest()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(6 * Second);
        rig.Access.HoldUnreadableUntil(11 * Second);
        rig.Clock.AdvanceTo(12 * Second);
        ChannelOccupancyShare afterUnreadable = rig.Access.OccupancyAt(12 * Second).LastMinute;
        afterUnreadable.Unreadable.Should().BeApproximately(5.0 / 12.0, 5.0 / 12.0 * 0.10);

        var carrier = new AccessRig(1);
        carrier.Clock.AdvanceTo(6 * Second);
        carrier.Access.SetExternal(true);
        carrier.Clock.AdvanceTo(11 * Second);
        ChannelOccupancyShare withCarrier = carrier.Access.OccupancyAt(11 * Second).LastMinute;
        withCarrier.Unreadable.Should().BeApproximately(5.0 / 11.0, 5.0 / 11.0 * 0.10);
        withCarrier.Own.Should().Be(0);
        withCarrier.OthersRead.Should().Be(0);
    }

    [Fact]
    public void A_candidate_being_judged_that_comes_to_nothing_counts_as_none()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(6 * Second);
        rig.Access.SetPending(true);
        rig.Access.Update();
        rig.Clock.AdvanceTo(11 * Second);
        rig.Access.SetPending(false);
        rig.Access.Update();
        rig.Clock.AdvanceTo(12 * Second);
        ChannelOccupancyShare minute = rig.Access.OccupancyAt(12 * Second).LastMinute;
        minute.Busy.Should().Be(0, "a possible burst that was checked and came to nothing was not busy");
    }

    [Fact]
    public void A_burst_read_after_being_judged_is_credited_from_the_candidates_first_sample()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(6 * Second);
        rig.Access.SetPending(true);
        rig.Access.Update();
        rig.Clock.AdvanceTo(7 * Second);
        rig.Access.HoldUntil(8 * Second);
        rig.Access.SetPending(false);
        rig.Clock.AdvanceTo(9 * Second);
        ChannelOccupancyShare minute = rig.Access.OccupancyAt(9 * Second).LastMinute;
        minute.OthersRead.Should().BeApproximately(2.0 / 9.0, 2.0 / 9.0 * 0.10, "from the candidate's first sample to the burst's end");
    }

    [Fact]
    public void The_minute_and_ten_minute_windows_roll_off_at_their_edges()
    {
        var rig = new AccessRig(1);
        rig.Clock.AdvanceTo(10 * Second);
        rig.Access.Enqueue(new float[100], TransmitClass.Expedited);
        rig.Access.Update();
        rig.PlayActive((int)(10 * Second));

        // The whole burst is in the last minute at 69 s and out of it at 81 s; it stays in the ten minutes until just after 620 s.
        rig.Clock.AdvanceTo(69 * Second);
        rig.Access.OccupancyAt(rig.Clock.Now).LastMinute.Own.Should().BeGreaterThan(0.1);
        rig.Clock.AdvanceTo(81 * Second);
        rig.Access.OccupancyAt(rig.Clock.Now).LastMinute.Own.Should().Be(0);
        rig.Access.OccupancyAt(rig.Clock.Now).LastTenMinutes.Own.Should().BeGreaterThan(0.1);
        rig.Clock.AdvanceTo(621 * Second);
        rig.Access.OccupancyAt(rig.Clock.Now).LastTenMinutes.Own.Should().Be(0);
    }

    [Fact]
    public void The_station_raises_the_report_at_the_fixed_interval_and_the_snapshot_has_the_same_figures()
    {
        var channel = new SimChannel(4800, 1);
        var station = new Station(new Random(1), runJobsInline: true);
        SimNode node = channel.Add(station, "L");
        var reports = new List<ChannelOccupancyEvent>();
        station.ChannelOccupancyReported += reports.Add;
        channel.Run(31 * Second);

        reports.Select(r => r.TimeSeconds).Should().Equal(10, 20, 30);
        reports.Should().OnlyContain(r => r.LastMinute.Busy == 0 && r.LastTenMinutes.Busy == 0, "nothing was on the air");
        ChannelOccupancySnapshot snapshot = station.ChannelOccupancy;
        snapshot.TimeSeconds.Should().Be(31);
        snapshot.LastMinute.Busy.Should().Be(0);
        _ = node;
    }

    [Fact]
    public void Open_channel_noise_on_an_open_receiver_reports_close_to_zero()
    {
        var channel = new SimChannel(4800, 2);
        var station = new Station(new Random(2), runJobsInline: true);
        SimNode node = channel.Add(station, "L");
        node.OpenReceiver = new OpenReceiverModel(0.092, 0.003, 9000);
        channel.Run(70 * Second);
        station.ChannelOccupancy.LastMinute.Busy.Should().BeLessThan(0.02, "hiss alone is not a busy channel");
    }

    [Fact]
    public void Pushing_quiet_audio_allocates_nothing_with_and_without_an_occupancy_subscriber()
    {
        Station station = QuietStation();
        var block = new float[4800];
        station.Push(block);
        AllocationMeasure.Minimum(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                station.Push(block);
            }
        }).Should().Be(0);

        station.ChannelOccupancyReported += _ => { };
        AllocationMeasure.Minimum(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                station.Push(block);
            }
        }).Should().Be(0, "the event's value is a struct and is only built when there is a subscriber");
    }

    private static Station QuietStation()
    {
        var station = new Station(new Random(1), runJobsInline: true);
        station.WithIdentity("M0AAA");
        station.IdentificationSuspended = true;
        return station;
    }
}
