using WinNotch.Core;
using Xunit;

namespace WinNotch.Core.Tests;

public class MascotTests
{
    [Theory]
    [InlineData(300, 0, 5)]
    [InlineData(300, 300, 8)]
    [InlineData(0, 300, 7)]
    [InlineData(-300, 300, 6)]
    [InlineData(-300, 0, 3)]
    [InlineData(-300, -0.001, 3)]
    [InlineData(-300, -300, 0)]
    [InlineData(0, -300, 1)]
    [InlineData(300, -300, 2)]
    [InlineData(40, 40, 4)]
    public void Looks_toward_the_pointer(double dx, double dy, int pose) => Assert.Equal(pose, Mascot.Direction(dx, dy, Mascot.Ahead));

    [Fact]
    public void Does_not_flicker_on_a_boundary()
    {
        // The boundary between right and down-right is at 22.5 degrees.
        static int At(double degrees, int previous) => Mascot.Direction(300 * Math.Cos(degrees * Math.PI / 180), 300 * Math.Sin(degrees * Math.PI / 180), previous);
        Assert.Equal(5, At(25, 5));
        Assert.Equal(8, At(25, 8));
        Assert.Equal(8, At(20, 8));
        Assert.Equal(8, At(32, 5));
        Assert.Equal(3, At(-178, 3));
    }

    [Fact]
    public void Turns_one_step_at_a_time()
    {
        Assert.Equal([4, 5], Mascot.Path(3, 5));
        Assert.Equal([4, 8], Mascot.Path(0, 8));
        Assert.Equal([7, 8], Mascot.Path(3, 8));
        Assert.Empty(Mascot.Path(4, 4));
    }

    [Fact]
    public void Four_quick_boops_make_it_dizzy()
    {
        var boops = new BoopCounter();
        var t = new DateTime(2026, 1, 1);
        Assert.Equal(MascotReaction.Heart, boops.Boop(t));
        Assert.Equal(MascotReaction.Sparkle, boops.Boop(t.AddSeconds(0.3)));
        Assert.Equal(MascotReaction.Delighted, boops.Boop(t.AddSeconds(0.6)));
        Assert.Equal(MascotReaction.Dizzy, boops.Boop(t.AddSeconds(0.9)));
        Assert.Equal(MascotReaction.Heart, boops.Boop(t.AddSeconds(1.2)));
        Assert.Equal(MascotReaction.Heart, boops.Boop(t.AddSeconds(9)));
    }

    [Fact]
    public void Unknown_characters_become_the_fox()
    {
        Assert.Equal("fox", Mascot.Known("dragon"));
        Assert.Equal("fox", Mascot.Known(null));
        Assert.Equal("deer", Mascot.Known("deer"));
        Assert.Equal("CRT", Mascot.NameOf("crt"));
        Assert.Equal("Fox", Mascot.NameOf("fox"));
    }

    [Fact]
    public void Makes_room_only_where_it_shows()
    {
        Assert.Equal(Presentation.SizeOf(NotchKind.Media), Presentation.SizeOf(NotchKind.Media, false, true));
        Assert.True(Presentation.SizeOf(NotchKind.Media, true, false).Width > Presentation.SizeOf(NotchKind.Media).Width);
        Assert.True(Presentation.SizeOf(NotchKind.Expanded, false, true).Width > Presentation.SizeOf(NotchKind.Expanded).Width);
        foreach (var kind in new[] { NotchKind.Sliver, NotchKind.Hidden, NotchKind.Alert, NotchKind.Expanded })
            Assert.Equal(Presentation.SizeOf(kind), Presentation.SizeOf(kind, true, false));
    }
}
