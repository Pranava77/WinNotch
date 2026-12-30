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
