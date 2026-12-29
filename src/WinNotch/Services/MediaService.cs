using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace WinNotch.Services;

internal sealed record MediaInfo(string Title, string Artist, BitmapSource? Art, bool Playing,
    TimeSpan Position, TimeSpan Duration, DateTime PositionAt, double Rate, bool CanSeek)
{
    /// <summary>Where playback is now, worked out from the last reported position.</summary>
    public TimeSpan CurrentPosition
    {
        get
        {
            var p = Playing ? Position + (DateTime.UtcNow - PositionAt) * Rate : Position;
            return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }
}

internal interface IMediaService
{
    MediaInfo? Current { get; }
    event Action? Changed;
    void Start();
    void PlayPause();
    void Next();
    void Previous();
    void Seek(TimeSpan position);
}

/// <summary>
/// Follows whatever Windows calls the current media session: Spotify, browsers, and any other app that
/// shows up in the Windows media controls. Event driven, with no polling.
/// </summary>
internal sealed class MediaService(Dispatcher ui) : IMediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _trackVersion;

    public MediaInfo? Current { get; private set; }
    public event Action? Changed;

    public async void Start()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => ui.BeginInvoke(Attach);
            await ui.InvokeAsync(Attach);
        }
        catch (Exception e) { Log.Error("Media controls unavailable", e); }
    }

    private void Attach()
    {
        if (_session is { } old)
        {
            old.MediaPropertiesChanged -= OnTrack;
            old.PlaybackInfoChanged -= OnPlayback;
            old.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = _manager?.GetCurrentSession();
        Current = null;
        _trackVersion++;
        if (_session is { } s)
        {
            s.MediaPropertiesChanged += OnTrack;
            s.PlaybackInfoChanged += OnPlayback;
            s.TimelinePropertiesChanged += OnTimeline;
            LoadTrack();
        }
        else Changed?.Invoke();
    }

    private void OnTrack(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => ui.BeginInvoke(LoadTrack);
    private void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => ui.BeginInvoke(LoadState);
    private void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => ui.BeginInvoke(LoadState);

    private async void LoadTrack()
    {
        var version = ++_trackVersion;
        if (_session is not { } session) return;
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (version != _trackVersion || props is null) return;
            var sameTrack = Current is { } c && c.Title == props.Title && c.Artist == props.Artist;
            Current = new(props.Title ?? "", props.Artist ?? "", sameTrack ? Current!.Art : null,
                false, default, default, DateTime.UtcNow, 1, false);
            LoadState();

            if (props.Thumbnail is null) return;
            using var stream = await props.Thumbnail.OpenReadAsync();
            using var copy = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(copy);
            var art = await Task.Run(() => Decode(copy));
            // A newer track may have arrived while this picture was loading.
            if (version != _trackVersion || Current is null) return;
            Current = Current with { Art = art };
            Changed?.Invoke();
        }
        catch (Exception e) { Log.Error("Reading the current track", e); }
    }

    private void LoadState()
    {
        if (_session is not { } session || Current is null) return;
        try
        {
            var info = session.GetPlaybackInfo();
            var time = session.GetTimelineProperties();
            Current = Current with
            {
                Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Position = time.Position - time.StartTime,
                Duration = time.EndTime - time.StartTime,
                PositionAt = time.LastUpdatedTime.Year < 2000 ? DateTime.UtcNow : time.LastUpdatedTime.UtcDateTime,
                Rate = info.PlaybackRate ?? 1,
                CanSeek = info.Controls.IsPlaybackPositionEnabled,
            };
            Changed?.Invoke();
        }
        catch (Exception e) { Log.Error("Reading playback state", e); }
    }

    private static BitmapSource Decode(MemoryStream data)
    {
        data.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 240;
        image.StreamSource = data;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public void PlayPause() => Send(s => s.TryTogglePlayPauseAsync());
    public void Next() => Send(s => s.TrySkipNextAsync());
    public void Previous() => Send(s => s.TrySkipPreviousAsync());
    public void Seek(TimeSpan position) => Send(s =>
        s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + position).Ticks));

    private async void Send(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (_session is { } s) await command(s); }
        catch (Exception e) { Log.Error("Sending a media command", e); }
    }
}

/// <summary>Sample playback for "WinNotch.exe --demo", so the app can be tried without a player.</summary>
internal sealed class DemoMediaService : IMediaService
{
    private static readonly (string Title, string Artist, uint A, uint B)[] Tracks =
    [
        ("Midnight Drive", "The Sample Band", 0xFFFF7A59, 0xFF7A3CFF),
        ("Paper Lanterns and a Very Long Title to Shorten", "Demo Artist", 0xFF35D0BA, 0xFF1B5CFF),
    ];
    private int _track;

    public MediaInfo? Current { get; private set; }
    public event Action? Changed;
    public void Start() => Load(true);
    public void PlayPause() => Set(Current! with { Playing = !Current.Playing, Position = Current.CurrentPosition, PositionAt = DateTime.UtcNow });
    public void Next() => Step(1);
    public void Previous() => Step(-1);
    public void Seek(TimeSpan p) => Set(Current! with { Position = p, PositionAt = DateTime.UtcNow });

    private void Step(int by) { _track = (_track + by + Tracks.Length) % Tracks.Length; Load(Current!.Playing); }
    private void Set(MediaInfo m) { Current = m; Changed?.Invoke(); }

    private void Load(bool playing)
    {
        var t = Tracks[_track];
        var px = new uint[64 * 64];
        for (var i = 0; i < px.Length; i++)
        {
            var f = (i % 64 + i / 64) / 126.0;
            uint Mix(int shift) => (uint)(((t.A >> shift) & 255) * (1 - f) + ((t.B >> shift) & 255) * f) << shift;
            px[i] = 0xFF000000 | Mix(16) | Mix(8) | Mix(0);
        }
        var art = BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, 256);
        art.Freeze();
        Set(new(t.Title, t.Artist, art, playing, TimeSpan.FromSeconds(48), TimeSpan.FromSeconds(214), DateTime.UtcNow, 1, true));
    }
}
