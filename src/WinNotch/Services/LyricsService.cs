using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using WinNotch.Core;

namespace WinNotch.Services;

/// <summary>
/// Shows the line being sung. Lyrics come from lrclib.net, a free public database, and only while the setting is on:
/// the request holds the song's title, artist and length, and nothing about the person.
/// </summary>
internal sealed class LyricsService
{
    private static readonly HttpClient Http = new() { BaseAddress = new("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(15) };
    private readonly IMediaService _media;
    private readonly Func<bool> _enabled;
    private readonly Func<string, Task<string?>> _fetch;
    private readonly Dictionary<string, Lyrics?> _cache = [];
    private readonly DispatcherTimer _next = new();
    private Lyrics? _lyrics;
    private string? _song;

    /// <summary>The current line, or empty when there is nothing to show.</summary>
    public string Line { get; private set; } = "";
    /// <summary>Timed lyrics exist for this song, even if this moment has no words.</summary>
    public bool Available => _lyrics is not null;
    public event Action? Changed;

    static LyricsService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinNotch/{typeof(LyricsService).Assembly.GetName().Version?.ToString(3)}");

    public LyricsService(IMediaService media, Func<bool> enabled, bool demo)
    {
        (_media, _enabled) = (media, enabled);
        _fetch = demo ? _ => Task.FromResult<string?>(DemoLines()) : Fetch;
        media.Changed += Update;
        _next.Tick += (_, _) => Update();
    }

    public async void Update()
    {
        _next.Stop();
        var m = _enabled() ? _media.Current : null;
        // The length arrives a moment after the title, and the site needs it to pick the right recording.
        var song = m is { Title.Length: > 0, Artist.Length: > 0 } && m.Duration > TimeSpan.Zero
            ? $"api/get?track_name={Uri.EscapeDataString(m.Title)}&artist_name={Uri.EscapeDataString(m.Artist)}&duration={Math.Round(m.Duration.TotalSeconds)}" : null;
        if (song != _song)
        {
            _song = song;
            _lyrics = null;
            if (song is not null && !_cache.TryGetValue(song, out _lyrics))
            {
                Show("");
                try
                {
                    var found = Lyrics.Parse(await _fetch(song));
                    if (_cache.Count >= 100) _cache.Clear();
                    _cache[song] = found;
                    if (song != _song) return;   // the song changed while waiting
                    _lyrics = found;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { Log.Error("Getting lyrics", e); return; }
            }
        }
        if (_lyrics is null || _media.Current is not { } now) { Show(""); return; }
        var (text, nextAt) = _lyrics.At(now.CurrentPosition);
        Show(text);
        if (now.Playing && nextAt is { } at)
        {
            // Wake once, when the next line starts.
            _next.Interval = TimeSpan.FromMilliseconds(Math.Clamp((at - now.CurrentPosition).TotalMilliseconds / Math.Max(0.1, now.Rate) + 15, 15, 600_000));
            _next.Start();
        }
    }

    private void Show(string line)
    {
        if (line == Line) return;
        Line = line;
        Changed?.Invoke();
    }

    private static async Task<string?> Fetch(string request)
    {
        using var response = await Http.GetAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        return json.RootElement.TryGetProperty("syncedLyrics", out var s) ? s.GetString() : null;
    }

    private static string DemoLines() => string.Join('\n', Enumerable.Range(0, 70).Select(i =>
        $"[{i * 3 / 60:00}:{i * 3 % 60:00}.00]" + (i % 2 == 0 ? "This is a sample line, in time with the music" : "And here comes the next one")));
}
