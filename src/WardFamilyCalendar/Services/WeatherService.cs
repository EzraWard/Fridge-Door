using System.Text.Json;
using WardFamilyCalendar.Models;

namespace WardFamilyCalendar.Services;

public sealed class WeatherService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public async Task<WeatherSnapshot> GetAsync(double latitude, double longitude)
    {
        string url =
            $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.###}&longitude={longitude:0.###}" +
            "&current=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min" +
            "&temperature_unit=fahrenheit&timezone=America%2FNew_York&forecast_days=5";

        using HttpResponseMessage response = await _http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument doc = await JsonDocument.ParseAsync(stream);
        JsonElement root = doc.RootElement;
        JsonElement current = root.GetProperty("current");
        JsonElement daily = root.GetProperty("daily");

        var snapshot = new WeatherSnapshot
        {
            TemperatureF = current.GetProperty("temperature_2m").GetDouble(),
            Summary = Describe(current.GetProperty("weather_code").GetInt32()),
            HighF = daily.GetProperty("temperature_2m_max")[0].GetDouble(),
            LowF = daily.GetProperty("temperature_2m_min")[0].GetDouble()
        };

        JsonElement times = daily.GetProperty("time");
        JsonElement highs = daily.GetProperty("temperature_2m_max");
        JsonElement codes = daily.GetProperty("weather_code");
        for (int i = 1; i < times.GetArrayLength() && i <= 4; i++)
        {
            DateTime day = DateTime.Parse(times[i].GetString() ?? DateTime.Today.ToString("yyyy-MM-dd"));
            snapshot.Days.Add(new DailyForecast
            {
                DayLabel = day.ToString("ddd"),
                HighF = highs[i].GetDouble(),
                Summary = Describe(codes[i].GetInt32())
            });
        }

        return snapshot;
    }

    public static WeatherSnapshot Fallback() => new()
    {
        TemperatureF = 38,
        Summary = "Partly cloudy",
        HighF = 41,
        LowF = 29,
        Days =
        [
            new() { DayLabel = "Thu", HighF = 41, Summary = "Rain" },
            new() { DayLabel = "Fri", HighF = 36, Summary = "Cloudy" },
            new() { DayLabel = "Sat", HighF = 33, Summary = "Snow" },
            new() { DayLabel = "Sun", HighF = 29, Summary = "Snow" }
        ]
    };

    private static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 or 2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        51 or 53 or 55 or 61 or 63 or 65 or 80 or 81 or 82 => "Rain",
        71 or 73 or 75 or 77 or 85 or 86 => "Snow",
        95 or 96 or 99 => "Storms",
        _ => "Mixed"
    };
}
