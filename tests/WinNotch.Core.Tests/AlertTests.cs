using WinNotch.Core;
using Xunit;

public class PowerAlertTests
{
    [Theory]
    [InlineData(false, 50, true, 50, PowerAlert.PluggedIn)]
    [InlineData(true, 50, true, 51, PowerAlert.None)]
    [InlineData(false, 21, false, 20, PowerAlert.Low)]
    [InlineData(false, 20, false, 19, PowerAlert.None)]
    [InlineData(false, 11, false, 10, PowerAlert.Critical)]
    [InlineData(false, 25, false, 8, PowerAlert.Critical)]
    [InlineData(true, 15, false, 15, PowerAlert.Low)]     // unplugged while already low
    [InlineData(true, 80, false, 80, PowerAlert.None)]
    public void Alerts_once_per_crossing(bool wasIn, int was, bool isIn, int now, PowerAlert expected) =>
        Assert.Equal(expected, PowerAlerts.Between(new(wasIn, was), new(isIn, now)));

    [Fact] public void Silent_at_startup_and_without_a_battery()
    {
        Assert.Equal(PowerAlert.None, PowerAlerts.Between(null, new(false, 5)));
        Assert.Equal(PowerAlert.None, PowerAlerts.Between(new(false, null), new(true, null)));
    }
}

public class CaptureUseTests
{
    [Fact] public void In_use_only_while_there_is_no_stop_time()
    {
        Assert.True(CaptureUse.InUse(133, 0)); Assert.False(CaptureUse.InUse(133, 140));
        Assert.False(CaptureUse.InUse(0, 0)); Assert.False(CaptureUse.InUse(null, null));
    }
    [Theory, InlineData("C:#Program Files#Zoom#bin#Zoom.exe", "Zoom"), InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe", "WindowsCamera"), InlineData("MSTeams_8wekyb3d8bbwe", "MSTeams")]
    public void Names_the_app(string key, string name) => Assert.Equal(name, CaptureUse.AppName(key));
}

public class LyricsTests
{
    [Fact] public void Follows_the_song()
    {
        var l = Lyrics.Parse("[ar:Someone]\n[00:10.50]First\r\n[00:20.00]\n[00:30.00][01:00.00]Chorus\n")!;
        Assert.Equal(("", TimeSpan.FromSeconds(10.5)), l.At(TimeSpan.FromSeconds(3)));
        Assert.Equal(("First", TimeSpan.FromSeconds(20)), l.At(TimeSpan.FromSeconds(10.5)));
        Assert.Equal("", l.At(TimeSpan.FromSeconds(25)).Text);
        Assert.Equal(("Chorus", TimeSpan.FromSeconds(60)), l.At(TimeSpan.FromSeconds(31)));
        Assert.Equal(("Chorus", null), l.At(TimeSpan.FromMinutes(5)));
    }
    [Theory, InlineData(null), InlineData(""), InlineData("just words\nno times"), InlineData("[00:01.00]\n[00:02.00] ")]
    public void Nothing_timed_gives_null(string? text) => Assert.Null(Lyrics.Parse(text));
}

public class NewPresentationTests
{
    [Fact] public void Notice_beats_volume_and_lyrics_replace_the_title()
    {
        Assert.Equal(NotchKind.Notice, Presentation.Choose(new(HudActive: true, NoticeActive: true)).Kind);
        Assert.Equal(new NotchView(NotchKind.Lyrics, true), Presentation.Choose(new(TimerActive: true, MediaPlaying: true, LyricLine: true)));
        Assert.Equal(NotchKind.Idle, Presentation.Choose(new(LyricLine: true)).Kind);
    }
    [Fact] public void Capture_dots_keep_the_pill_tall_enough() =>
        Assert.Equal(NotchKind.Idle, Presentation.Choose(new(OverMaximized: true, CaptureInUse: true)).Kind);
}
