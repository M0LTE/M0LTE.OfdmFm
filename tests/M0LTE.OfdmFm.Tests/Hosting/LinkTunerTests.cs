using M0LTE.OfdmFm;
using M0LTE.OfdmFm.Hosting;

namespace M0LTE.OfdmFm.Tests.Hosting;

public class LinkTunerTests
{
    private const int FrameBytes = 273;

    private static Tuning At(double outKbit, double backKbit, int burstRoomBytes = 4096, double replyUpper = 2.203, bool located = true) =>
        LinkTuner.Compute(new LinkView(located, outKbit * 1000, backKbit * 1000, burstRoomBytes, replyUpper), FrameBytes);

    [Fact]
    public void Until_the_link_is_located_and_both_rates_are_known_it_is_one_frame_and_thirty_seconds()
    {
        LinkTuner.Compute(new LinkView(false, null, null, 0, null), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)));
        LinkTuner.Compute(new LinkView(false, 70400, 70400, 4096, 2.203), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)), "not located: the rates are not about this peer yet");
        LinkTuner.Compute(new LinkView(true, 70400, null, 4096, 2.203), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)), "the way back is not known");
        LinkTuner.Compute(new LinkView(true, null, 70400, 4096, 2.203), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)));
        LinkTuner.Compute(new LinkView(true, 0, 70400, 4096, 2.203), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)));
        LinkTuner.Compute(new LinkView(true, 70400, 70400, 4096, null), FrameBytes).Should().Be(new Tuning(1, TimeSpan.FromSeconds(30)), "no reply wait: no path to time yet");
    }

    [Fact]
    public void The_window_is_the_frames_one_burst_carries()
    {
        At(12.5, 12.5, burstRoomBytes: 3574).K.Should().Be(12, "3574 bytes hold 12 frames of 275");
        At(26.1, 26.1, burstRoomBytes: 7456).K.Should().Be(27, "7456 bytes hold 27 frames of 275");
        At(70.4, 70.4, burstRoomBytes: 44).K.Should().Be(1, "first contact carries less than one full frame");
    }

    [Fact]
    public void The_window_is_the_burst_room_divided_by_a_frame_and_its_length()
    {
        At(70.4, 70.4, burstRoomBytes: 0).K.Should().Be(1);
        At(70.4, 70.4, burstRoomBytes: 274).K.Should().Be(1, "one frame needs 275 bytes, the frame and its two-byte length");
        At(70.4, 70.4, burstRoomBytes: 275).K.Should().Be(1);
        At(70.4, 70.4, burstRoomBytes: 550).K.Should().Be(2);
        At(70.4, 70.4, burstRoomBytes: 275 * LinkTuner.MostFrames).K.Should().Be(LinkTuner.MostFrames);
        At(70.4, 70.4, burstRoomBytes: 1_000_000).K.Should().Be(LinkTuner.MostFrames);
    }

    [Fact]
    public void The_window_is_the_frames_one_burst_carries_at_every_rate()
    {
        // The library's documented burst room: the payload's capacity at the airtime ceiling, less the prelude to a located address and
        // one From run. Its own real-burst test proves this figure; here it is the input the host divides.
        for (int format = 0; format < StandardFormats.Count; format++)
        {
            int room = BurstRoomFor(format);
            int expected = Math.Clamp(room / (FrameBytes + 2), 1, LinkTuner.MostFrames);
            double rate = StandardFormats.Rate(format) * 1000;
            rate.Should().BeGreaterThan(0);

            LinkTuner.Compute(new LinkView(true, rate, rate, room, 2.203), FrameBytes).K.Should().Be(
                expected, $"format {format} carries {room} bytes a burst");
        }
    }

    [Fact]
    public void The_timer_is_the_upper_wait_plus_a_full_reply_burst_and_our_decode_of_it()
    {
        At(70.4, 70.4).T1V.Should().Be(ExpectedTimer(2.203, 70400));
        At(70.4, 0.25).T1V.Should().Be(ExpectedTimer(2.203, 250));
    }

    [Fact]
    public void The_timer_follows_the_rate_back_only()
    {
        At(70.4, 70.4).T1V.Should().Be(At(0.25, 70.4).T1V, "the window follows the rate out, the timer the rate back");
        At(70.4, 0.25).T1V.Should().BeGreaterThan(At(70.4, 12.5).T1V, "a long frame at the slow back rate makes the reply burst longer");
    }

    [Fact]
    public void The_timer_never_falls_under_the_upper_reply_wait()
    {
        foreach (double rate in new[] { 250.0, 12500.0, 26100.0, 70400.0, 1e9 })
        {
            At(70.4, rate / 1000).T1V.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2.203));
        }
    }

    [Fact]
    public void The_timer_for_the_burst_that_just_went_is_its_own_upper_wait_plus_a_full_reply_burst_and_our_decode()
    {
        LinkTuner.Timer(5.0, 70400, FrameBytes).Should().Be(ExpectedTimer(5.0, 70400));
        LinkTuner.Timer(5.0, 250, FrameBytes).Should().Be(ExpectedTimer(5.0, 250));
        LinkTuner.Timer(-1, 70400, FrameBytes).Should().Be(ExpectedTimer(0, 70400), "a nonsensical figure is held at no wait");
        Action nullBack = () => LinkTuner.Timer(5.0, null, FrameBytes);
        nullBack.Should().Throw<ArgumentOutOfRangeException>("a timer for an unknown back rate would cover the wrong burst");
    }

    private static TimeSpan ExpectedTimer(double upperSeconds, double backBitsPerSecond)
    {
        double fullBurst = Math.Max(2.5, ((FrameBytes + 2) * 8 / backBitsPerSecond) + 0.5);
        return TimeSpan.FromSeconds(upperSeconds + fullBurst + (ReplyWait.PeerDecodeFactor * fullBurst));
    }

    [Fact]
    public void A_falling_rate_shrinks_the_window_and_lengthens_the_timer()
    {
        Tuning fast = At(70.4, 70.4, burstRoomBytes: 20112);
        Tuning middle = At(26.1, 26.1, burstRoomBytes: 7456);
        Tuning slow = At(12.5, 0.25, burstRoomBytes: 3574);

        fast.K.Should().BeGreaterThan(middle.K);
        middle.K.Should().BeGreaterThan(slow.K);
        slow.T1V.Should().BeGreaterThan(fast.T1V);
    }

    /// <summary>The library's documented burst room at <paramref name="format"/>, mirroring <c>Station.BurstRoomFor</c>.</summary>
    private static int BurstRoomFor(int format)
    {
        int opening = StandardFormats.Describe(format).Opening switch
        {
            FormatOpening.Full => 2,
            FormatOpening.UpTo3000Hz => 5,
            _ => 9,
        };

        int symbols = 4;
        for (int s = 8; s <= StandardFormats.MaxSymbols; s += 4)
        {
            if (BurstRenderer.DefaultLeadSamples + ((opening + s) * BurstRenderer.SymbolSamples) > 120000)
            {
                break;
            }

            symbols = s;
        }

        return Math.Max(0, PayloadCodec.Capacity(format, symbols) - 4 - PayloadCodec.AddressBlockSize(1, false));
    }

    [Fact]
    public void The_frame_size_is_the_callers()
    {
        LinkTuner.Compute(new LinkView(true, 70400, 70400, 1020, 2.203), 100).K.Should().Be(10, "1020 bytes hold 10 frames of 100 and their two-byte lengths");
        LinkTuner.Timer(2.0, 1000, 1000).Should().BeGreaterThan(LinkTuner.Timer(2.0, 1000, 100), "at 1 kbit/s a 1002-byte frame outlasts the 2.5 s ceiling, a 102-byte one does not");
    }

    [Fact]
    public void A_frame_size_below_one_byte_is_refused()
    {
        Action compute = () => LinkTuner.Compute(new LinkView(true, 70400, 70400, 4096, 2.203), 0);
        Action timer = () => LinkTuner.Timer(2.0, 70400, 0);
        compute.Should().Throw<ArgumentOutOfRangeException>();
        timer.Should().Throw<ArgumentOutOfRangeException>();
    }
}
