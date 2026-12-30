using System.Net.Http;
using System.Text.Json;
using WinNotch.Core;

namespace WinNotch.Services;

/// <summary>
/// The weather in one city that the person typed. It comes from Open-Meteo, only while the setting is on, and only when
/// the notch opens: the request holds the city's position and nothing about the person. The PC's own location is never read.
/// </summary>
internal sealed class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(15), Stale = TimeSpan.FromHours(3), Retry = TimeSpan.FromMinutes(1);
    private readonly Settings _settings;
    private readonly bool _demo;
    private string? _request;
    private DateTime _received, _asked;

    static WeatherService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinNotch/{typeof(WeatherService).Assembly.GetName().Version?.ToString(3)}");

    public WeatherService(Settings settings, bool demo) => (_settings, _demo) = (settings, demo);

    /// <summary>Null while it is off, unknown, or too old to be useful.</summary>
    public Weather? Now { get; private set; }
    public event Action? Changed;

    public static bool UsesFahrenheit(Settings s) => s.Fahrenheit ?? !System.Globalization.RegionInfo.CurrentRegion.IsMetric;

    /// <summary>Asks for the weather if it is on and what is shown is out of date.</summary>
    public async void Update()
    {
        var request = _settings is { Weather: true, WeatherPlace: { } place } ? Weather.ForecastRequest(place, UsesFahrenheit(_settings)) : null;
        var now = DateTime.UtcNow;
        if (request != _request)
        {
            _request = request;
            (_received, _asked) = (default, default);
            Show(null);
        }
        if (request is null || now - _received < Fresh || now - _asked < Retry) return;
        if (now - _received > Stale) Show(null);
        _asked = now;
        try
        {
            var weather = _demo ? new Weather(UsesFahrenheit(_settings) ? 75 : 24, 2, true, 20) : Weather.Parse(await Http.GetStringAsync(request));
            if (request != _request || weather is null) return;   // the city changed while waiting
            _received = DateTime.UtcNow;
            Show(weather);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { Log.Note($"Getting the weather: {e.Message}"); }
    }

    /// <summary>Cities with this name. Null when the site could not be reached.</summary>
    public async Task<List<WeatherPlace>?> Find(string city)
    {
        if (_demo) return [new(city, 18.52, 73.86)];
        try { return Weather.ParsePlaces(await Http.GetStringAsync(Weather.SearchRequest(city))); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { Log.Note($"Finding a city: {e.Message}"); return null; }
    }

    private void Show(Weather? weather) { Now = weather; Changed?.Invoke(); }
}
