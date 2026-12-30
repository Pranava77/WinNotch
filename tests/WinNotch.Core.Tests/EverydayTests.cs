using System.Globalization;
using WinNotch.Core;
using Xunit;

public class WeatherTests
{
    [Fact]
    public void Reads_a_forecast()
    {
        var w = Weather.Parse("""{"current":{"time":"2026-12-30T11:00","interval":900,"temperature_2m":23.5,"weather_code":61,"is_day":1},"daily":{"time":["2026-12-30"],"precipitation_probability_max":[64]}}""")!;
        Assert.Equal(("24°", "Light rain", "Rain", 64), (w.Degrees, w.Text, w.Icon, w.Rain));
    }

    [Theory]
    [InlineData("""{"error":true,"reason":"no"}""")]
    [InlineData("""{"current":{"temperature_2m":null}}""")]
    [InlineData("[]")]
    public void An_answer_without_a_temperature_is_no_weather(string json) => Assert.Null(Weather.Parse(json));

    [Theory]
    [InlineData("""{"current":{"temperature_2m":1}}""")]
    [InlineData("""{"current":{"temperature_2m":1},"daily":{"precipitation_probability_max":[null]}}""")]
    [InlineData("""{"current":{"temperature_2m":1},"daily":{"precipitation_probability_max":[]}}""")]
    public void The_chance_of_rain_may_be_missing(string json) => Assert.Null(Weather.Parse(json)!.Rain);

    [Fact]
    public void Just_below_zero_has_no_minus_sign() => Assert.Equal("0°", new Weather(-0.3, 0, true, null).Degrees);

    [Fact]
    public void Night_has_a_moon() => Assert.Equal(("Clear", "Moon"), (new Weather(5, 0, false, null).Text, new Weather(5, 0, false, null).Icon));

    [Fact]
    public void Addresses_use_a_decimal_point_in_every_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("de-DE");
            var url = Weather.ForecastRequest(new("Pune", 18.51957, 73.85535), true);
            Assert.Contains("latitude=18.52&longitude=73.86&", url); Assert.EndsWith("temperature_unit=fahrenheit", url);
        }
        finally { CultureInfo.CurrentCulture = before; }
        Assert.Contains("name=S%C3%A3o%20Paulo%26x&", Weather.SearchRequest("São Paulo&x"));
    }

    [Fact]
    public void Reads_the_cities_found()
    {
        var found = Weather.ParsePlaces("""{"results":[{"name":"Pune","latitude":18.5,"longitude":73.8,"country":"India","admin1":"Maharashtra"},{"name":"Singapore","latitude":1.2,"longitude":103.8,"country":"Singapore"},{"name":"Broken"}]}""");
        Assert.Equal(["Pune, Maharashtra, India", "Singapore"], found.Select(p => p.Name));
        Assert.Empty(Weather.ParsePlaces("""{"generationtime_ms":0.5}"""));
    }
}

public class FavouritesTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
    private Favourites Open() => new(new(_file));
    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Are_kept_in_order_and_never_twice()
    {
        var f = Open(); var changes = 0; f.Changed += () => changes++;
        Assert.True(f.Add(new("Paint", @"C:\Paint.exe"))); Assert.True(f.Add(new("Mail", @"shell:AppsFolder\Mail")));
        Assert.False(f.Add(new("Paint again", @"c:\paint.EXE"))); Assert.False(f.Add(new("", "x")));
        Assert.Equal(2, changes); Assert.Equal(["Paint", "Mail"], Open().Items.Select(i => i.Name));
        f.Remove(@"C:\PAINT.exe"); f.Remove("missing");
        Assert.Equal(3, changes); Assert.Equal(["Mail"], Open().Items.Select(i => i.Name));
    }

    [Fact]
    public void Stop_at_the_limit()
    {
        var f = Open();
        for (var i = 0; i < Favourites.Capacity; i++) Assert.True(f.Add(new($"App {i}", $"{i}.exe")));
        Assert.True(f.Full); Assert.False(f.Add(new("One more", "more.exe")));
    }

    [Fact]
    public void Damaged_entries_are_left_out()
    {
        File.WriteAllText(_file, """[null,{"Name":"Ok","Target":"ok.exe"},{"Name":"No target"},{"Target":"no-name.exe"}]""");
        Assert.Equal(["Ok"], Open().Items.Select(i => i.Name));
    }

    [Fact]
    public void Weather_settings_survive_a_restart()
    {
        var store = new JsonStore<Settings>(_file);
        Assert.False(store.Load().Weather);
        store.Save(new() { Weather = true, WeatherPlace = new("Pune", 18.52, 73.86), Fahrenheit = false });
        var s = store.Load();
        Assert.Equal(new("Pune", 18.52, 73.86), s.WeatherPlace); Assert.False(s.Fahrenheit);
    }
}
