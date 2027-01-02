using WinNotch.Core;
using WinNotch.Core.Drop;
using Xunit;

public sealed class ControlTests
{
    private static readonly ControlScreen Main = new(new(0, 0, 1920, 1080), 1);

    [Fact]
    public void Input_survives_the_trip()
    {
        ControlEvent[] sent =
        [
            new(ControlKind.Enter, Id: 4_000_000_000, FromRight: true, At: 1), new(ControlKind.Move, X: -300, Y: 32767), new(ControlKind.Button, Code: 1, Down: true),
            new(ControlKind.Scroll, X: 5, Y: -120), new(ControlKind.Key, Code: 0xE01D, Down: true), new(ControlKind.Key, Code: 0x1E), new(ControlKind.Leave), new(ControlKind.Ping),
        ];
        Assert.Equal(sent, ControlEvent.Parse(ControlEvent.Write(sent)));
    }

    /// <summary>The same bytes are in Xotch's self-test, so the two apps cannot drift apart.</summary>
    [Fact]
    public void Input_has_the_agreed_bytes() => Assert.Equal("0100000007008000" + "02FFFB0003" + "030101" + "04000AFF88" + "05E01D01" + "06" + "07",
        Convert.ToHexString(ControlEvent.Write(new(ControlKind.Enter, Id: 7, At: 0.5), new(ControlKind.Move, X: -5, Y: 3), new(ControlKind.Button, Code: 1, Down: true),
            new(ControlKind.Scroll, X: 10, Y: -120), new(ControlKind.Key, Code: 0xE01D, Down: true), new(ControlKind.Leave), new(ControlKind.Ping))));

    [Theory]
    [InlineData("0200")]
    [InlineData("99")]
    [InlineData("0701")]
    public void Broken_input_is_refused(string hex) => Assert.Throws<DropProtocolException>(() => ControlEvent.Parse(Convert.FromHexString(hex)));

    [Theory]
    [InlineData(8, 8, 30)]     // a good connection: hardly any delay
    [InlineData(10, 90, 130)]  // a bad one
    public void Scrolling_is_evened_out(int shortest, int longest, int mostDelay)
    {
        var (glide, random) = (new ControlGlide(), new Random(3));
        var (sent, done, held, next, still, delay, lastMoved) = (0, 0, 0, 0, 0, 0, 0);
        var moves = new List<int>();
        for (var t = 0; t < 2400; t += ControlGlide.Tick)
        {
            if (t < 2000) { held -= 10; sent -= 10; }
            if (t >= next && held != 0) { glide.Add(0, held, t); held = 0; next = t + random.Next(shortest, longest + 1); }
            var up = glide.Next(t).Up;
            done += up;
            moves.Add(up);
            if (up != 0) lastMoved = t;
            if (t is > 500 and < 1900) { if (up == 0) still++; delay = Math.Max(delay, (done - sent) * ControlGlide.Tick / 10); }
        }
        Assert.Equal(sent, done);
        Assert.False(glide.Moving);
        Assert.InRange(still, 0, 3);
        Assert.InRange(delay, 0, mostDelay + longest);
        Assert.InRange(lastMoved, 1990, 2000 + mostDelay + longest);
        Assert.All(moves.Skip(65).Take(170), m => Assert.InRange(m, -45, 0));
    }

    [Fact]
    public void A_glide_scrolls_exactly_as_far_as_was_asked()
    {
        var random = new Random(5);
        for (var round = 0; round < 200; round++)
        {
            var (glide, done, arrives) = (new ControlGlide(), 0, 0.0);
            var left = 60;
            for (var t = 0.0; t < 3000; t += 7.5 + random.NextDouble())
            {
                while (left > 0 && arrives <= t) { glide.Add(0, -6, arrives); left--; arrives += random.Next(1, 30); }
                done += glide.Next(t).Up;
            }
            Assert.Equal(-360, done);
        }
    }

    [Fact]
    public void Turning_around_and_clicking_end_a_glide()
    {
        var glide = new ControlGlide();
        glide.Add(0, -100, 0);
        glide.Next(8);
        glide.Add(0, 30, 10);
        Assert.Equal((0, 30), glide.Finish());
        Assert.False(glide.Moving);
        glide.Add(7, 0, 20);
        Assert.Equal(7, Enumerable.Range(1, 20).Sum(i => glide.Next(20 + i * 8).Right));
    }

    [Fact]
    public void Small_scrolls_become_full_steps()
    {
        var wheel = new ControlWheel();
        Assert.Equal(-360, Enumerable.Range(0, 60).Sum(_ => { var up = wheel.Add(0, -6, exact: false).Up; Assert.True(up is 0 or -120); return up; }));
        Assert.Equal((0, 0), wheel.Add(0, 119, false));
        Assert.Equal((240, 120), wheel.Add(250, 1, false));
        Assert.Equal((0, 0), wheel.Add(-119, 100, false));   // turned around: the 10 left over to the right is gone
        Assert.Equal((-120, -120), wheel.Add(-1, -120, false));
        Assert.Equal((3, -6), wheel.Add(3, -6, exact: true));
        Assert.Equal((0, 0), wheel.Add(0, -119, false));
    }

    [Fact]
    public void It_comes_in_at_the_edge_and_moves()
    {
        var p = new ControlPointer([Main], fromRight: false, at: 0.5);
        Assert.Equal((1, 540), (p.X, p.Y));
        Assert.False(p.Move(100, -40, false));
        Assert.Equal((101, 500), (p.X, p.Y));
        p.Move(5000, 5000, false);
        Assert.Equal((1919, 1079), (p.X, p.Y));
    }

    [Fact]
    public void It_goes_back_only_after_a_push_over_the_edge_it_came_from()
    {
        var p = new ControlPointer([Main], fromRight: false, at: 0.25);
        Assert.False(p.Move(-10, 0, false));
        Assert.False(p.Move(3, 0, false));     // away from the edge, so the push starts again
        Assert.False(p.Move(-20, 0, false));
        Assert.True(p.Move(-20, 0, false));
        Assert.Equal(0.25, p.At, 2);
        var far = new ControlPointer([Main], fromRight: false, at: 0.25);
        for (var i = 0; i < 10; i++) Assert.False(far.Move(1000, 0, false));   // the other side is not the way back
    }

    [Fact]
    public void It_goes_back_from_the_right_too()
    {
        var p = new ControlPointer([Main], fromRight: true, at: 1);
        Assert.Equal((1918, 1079), (p.X, p.Y));
        Assert.True(p.Move(60, 0, false));
        Assert.Equal(1, p.At, 2);
    }

    [Fact]
    public void Dragging_never_goes_back()
    {
        var p = new ControlPointer([Main], fromRight: false, at: 0.5);
        for (var i = 0; i < 20; i++) Assert.False(p.Move(-50, 0, dragging: true));
        Assert.True(p.Move(-50, 0, dragging: false));
    }

    [Fact]
    public void It_crosses_displays_at_the_same_speed_for_the_eye()
    {
        var left = new ControlScreen(new(-3840, 0, 0, 2160), 2);
        var p = new ControlPointer([Main, left], fromRight: false, at: 0);
        Assert.Equal(-3839, p.X);
        p.Move(100, 0, false);
        Assert.Equal(-3639, p.X);
        p.Move(1900, 100, false);
        Assert.Equal((161, 200), (p.X, p.Y));
        Assert.False(p.Move(-200, 0, false));   // the display on the left is there, so this is not the way back
        Assert.Equal(-39, p.X);
    }
}
