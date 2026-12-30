using System.Globalization;
using System.Text.Json;

namespace WinNotch.Core;

/// <summary>A city chosen in Settings.</summary>
public sealed record WeatherPlace(string Name, double Latitude, double Longitude);

/// <param name="Rain">The highest chance of rain today in percent, or null when unknown.</param>
public sealed record Weather(double Temperature, int Code, bool Day, int? Rain)
{
    public string Degrees => $"{Math.Round(Temperature, MidpointRounding.AwayFromZero) + 0.0:0}°";
    public string Text => Describe(Code, Day).Text;
    /// <summary>The name of an icon in App.xaml.</summary>
    public string Icon => Describe(Code, Day).Icon;

    // The numbers are the WMO weather codes that Open-Meteo lists in its documentation.
    private static (string Text, string Icon) Describe(int code, bool day) => code switch
    {
        0 => (day ? "Sunny" : "Clear", day ? "Sun" : "Moon"),
        1 => (day ? "Mostly sunny" : "Mostly clear", day ? "Sun" : "Moon"),
        2 => ("Partly cloudy", day ? "PartCloud" : "Cloud"),
        3 => ("Cloudy", "Cloud"),
        45 or 48 => ("Fog", "Fog"),
        51 or 53 or 55 => ("Drizzle", "Rain"),
        56 or 57 or 66 or 67 => ("Freezing rain", "Rain"),
        61 => ("Light rain", "Rain"),
        63 => ("Rain", "Rain"),
        65 => ("Heavy rain", "Rain"),
        71 => ("Light snow", "Snow"),
        73 or 77 => ("Snow", "Snow"),
        75 => ("Heavy snow", "Snow"),
        80 or 81 or 82 => ("Showers", "Rain"),
        85 or 86 => ("Snow showers", "Snow"),
        95 or 96 or 99 => ("Thunderstorm", "Storm"),
        _ => ("Weather", "Cloud"),
    };

    public static string ForecastRequest(WeatherPlace place, bool fahrenheit) => string.Create(CultureInfo.InvariantCulture,
        $"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude:0.##}&longitude={place.Longitude:0.##}&current=temperature_2m,weather_code,is_day&daily=precipitation_probability_max&forecast_days=1&timezone=auto{(fahrenheit ? "&temperature_unit=fahrenheit" : "")}");

    public static string SearchRequest(string city) =>
        $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=5&language=en&format=json";

    /// <summary>Reads a forecast. Null when the answer is not one.</summary>
    public static Weather? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!Get(doc.RootElement, "current", out var now) || Number(now, "temperature_2m") is not { } temperature) return null;
        int? rain = Get(doc.RootElement, "daily", out var daily) && Get(daily, "precipitation_probability_max", out var days)
            && days.ValueKind == JsonValueKind.Array && days.GetArrayLength() > 0 && days[0].ValueKind == JsonValueKind.Number ? (int)days[0].GetDouble() : null;
        return new(temperature, (int)(Number(now, "weather_code") ?? -1), Number(now, "is_day") != 0, rain);
    }

    /// <summary>Reads the cities found, such as "Pune, Maharashtra, India". The list is left out when nothing matches.</summary>
    public static List<WeatherPlace> ParsePlaces(string json)
    {
        var places = new List<WeatherPlace>();
        using var doc = JsonDocument.Parse(json);
        if (!Get(doc.RootElement, "results", out var results) || results.ValueKind != JsonValueKind.Array) return places;
        foreach (var r in results.EnumerateArray())
        {
            if (Word(r, "name") is not { } name || Number(r, "latitude") is not { } latitude || Number(r, "longitude") is not { } longitude) continue;
            var parts = new[] { name, Word(r, "admin1"), Word(r, "country") }.Where(p => !string.IsNullOrEmpty(p)).Distinct();
            places.Add(new(string.Join(", ", parts), latitude, longitude));
        }
        return places;
    }

    private static bool Get(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value);
    }
    private static double? Number(JsonElement e, string name) => Get(e, name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    private static string? Word(JsonElement e, string name) => Get(e, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
