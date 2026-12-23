namespace WardFamilyCalendar.Models;

public enum ThemePreference
{
    Light,
    Dark,
    Automatic
}

public enum CalendarViewKind
{
    Month,
    Week,
    Day
}

public sealed class FamilyPerson
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ColorHex { get; set; } = "#0F6CBD";
    public string CalendarId { get; set; } = "";
    public string CalendarName { get; set; } = "";
    public string TodoListId { get; set; } = "";
    public bool Visible { get; set; } = true;
}

public sealed class CalendarEvent
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string PersonId { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public bool AllDay { get; set; }
    public string Location { get; set; } = "";
    public string Repeat { get; set; } = "none";
}

public sealed class ChoreItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string PersonId { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class WeatherSnapshot
{
    public double TemperatureF { get; set; }
    public string Summary { get; set; } = "";
    public double HighF { get; set; }
    public double LowF { get; set; }
    public List<DailyForecast> Days { get; set; } = [];
}

public sealed class DailyForecast
{
    public string DayLabel { get; set; } = "";
    public double HighF { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class PhotoItem
{
    public string Name { get; set; } = "";
    public string LocalPath { get; set; } = "";
}

public sealed class AppSettings
{
    public string ClientId { get; set; } = "";
    public string TenantId { get; set; } = "common";
    public bool DemoMode { get; set; } = true;
    public string LocationName { get; set; } = "Williamstown, WV";
    public double Latitude { get; set; } = 39.4006;
    public double Longitude { get; set; } = -81.4482;
    public int IdleSeconds { get; set; } = 120;
    public bool NightDimEnabled { get; set; } = true;
    public int NightDimStartHour { get; set; } = 21;
    public int NightDimEndHour { get; set; } = 6;
    public ThemePreference Theme { get; set; } = ThemePreference.Light;
    public string OneDriveFolder { get; set; } = "Pictures/FamilyCalendar";
    public List<FamilyPerson> People { get; set; } = [];
}
