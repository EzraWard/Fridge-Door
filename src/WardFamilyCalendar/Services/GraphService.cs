using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WardFamilyCalendar.Models;

namespace WardFamilyCalendar.Services;

public sealed class GraphService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly AuthService _auth;

    public GraphService(AuthService auth)
    {
        _auth = auth;
    }

    public string LastError { get; private set; } = "";

    public async Task<List<(string Id, string Name)>> GetCalendarsAsync()
    {
        JsonDocument? doc = await GetAsync("https://graph.microsoft.com/v1.0/me/calendars");
        var list = new List<(string, string)>();
        if (doc == null)
        {
            return list;
        }

        foreach (JsonElement item in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            list.Add((item.GetProperty("id").GetString() ?? "", item.GetProperty("name").GetString() ?? "Calendar"));
        }

        return list;
    }

    public async Task<List<CalendarEvent>> GetEventsAsync(IEnumerable<FamilyPerson> people, DateTime start, DateTime end)
    {
        var events = new List<CalendarEvent>();
        foreach (FamilyPerson person in people.Where(p => !string.IsNullOrWhiteSpace(p.CalendarId)))
        {
            string url =
                $"https://graph.microsoft.com/v1.0/me/calendars/{Uri.EscapeDataString(person.CalendarId)}/calendarView" +
                $"?startDateTime={Uri.EscapeDataString(start.ToUniversalTime().ToString("o"))}" +
                $"&endDateTime={Uri.EscapeDataString(end.ToUniversalTime().ToString("o"))}&$top=200";
            JsonDocument? doc = await GetAsync(url);
            if (doc == null)
            {
                continue;
            }

            foreach (JsonElement item in doc.RootElement.GetProperty("value").EnumerateArray())
            {
                events.Add(ReadEvent(item, person.Id));
            }

            if (doc.RootElement.TryGetProperty("@odata.nextLink", out JsonElement next) && next.GetString() is string nextUrl)
            {
                JsonDocument? more = await GetAsync(nextUrl);
                if (more != null)
                {
                    foreach (JsonElement item in more.RootElement.GetProperty("value").EnumerateArray())
                    {
                        events.Add(ReadEvent(item, person.Id));
                    }
                }
            }
        }

        return events;
    }

    public async Task<CalendarEvent?> SaveEventAsync(CalendarEvent item, string calendarId)
    {
        string json = WriteEventPayload(item);
        string url = string.IsNullOrWhiteSpace(item.Id) || item.Id.StartsWith("local-", StringComparison.Ordinal)
            ? $"https://graph.microsoft.com/v1.0/me/calendars/{Uri.EscapeDataString(calendarId)}/events"
            : $"https://graph.microsoft.com/v1.0/me/events/{Uri.EscapeDataString(item.Id)}";
        HttpMethod method = url.Contains("/events/", StringComparison.Ordinal) && !url.EndsWith("/events", StringComparison.Ordinal)
            ? HttpMethod.Patch
            : HttpMethod.Post;
        JsonDocument? doc = await SendAsync(method, url, json);
        return doc == null ? null : ReadEvent(doc.RootElement, item.PersonId);
    }

    public async Task<bool> DeleteEventAsync(string eventId)
    {
        return await SendAsync(HttpMethod.Delete, $"https://graph.microsoft.com/v1.0/me/events/{Uri.EscapeDataString(eventId)}", null) != null
            || LastError.Length == 0;
    }

    public async Task<List<(string Id, string Name)>> GetTodoListsAsync()
    {
        JsonDocument? doc = await GetAsync("https://graph.microsoft.com/v1.0/me/todo/lists");
        var list = new List<(string, string)>();
        if (doc == null)
        {
            return list;
        }

        foreach (JsonElement item in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            list.Add((item.GetProperty("id").GetString() ?? "", item.GetProperty("displayName").GetString() ?? "Tasks"));
        }

        return list;
    }

    public async Task<List<ChoreItem>> GetChoresAsync(IEnumerable<FamilyPerson> people)
    {
        var chores = new List<ChoreItem>();
        foreach (FamilyPerson person in people.Where(p => !string.IsNullOrWhiteSpace(p.TodoListId)))
        {
            JsonDocument? doc = await GetAsync($"https://graph.microsoft.com/v1.0/me/todo/lists/{Uri.EscapeDataString(person.TodoListId)}/tasks");
            if (doc == null)
            {
                continue;
            }

            foreach (JsonElement item in doc.RootElement.GetProperty("value").EnumerateArray())
            {
                chores.Add(new ChoreItem
                {
                    Id = item.GetProperty("id").GetString() ?? "",
                    PersonId = person.Id,
                    Title = item.GetProperty("title").GetString() ?? "",
                    Done = string.Equals(item.GetProperty("status").GetString(), "completed", StringComparison.OrdinalIgnoreCase)
                });
            }
        }

        return chores;
    }

    public async Task SetChoreDoneAsync(string listId, string taskId, bool done)
    {
        string json = WriteStatusPayload(done);
        await SendAsync(HttpMethod.Patch, $"https://graph.microsoft.com/v1.0/me/todo/lists/{Uri.EscapeDataString(listId)}/tasks/{Uri.EscapeDataString(taskId)}", json);
    }

    public async Task AddChoreAsync(string listId, string title)
    {
        string json = WriteTitlePayload(title);
        await SendAsync(HttpMethod.Post, $"https://graph.microsoft.com/v1.0/me/todo/lists/{Uri.EscapeDataString(listId)}/tasks", json);
    }

    public async Task<List<PhotoItem>> DownloadPhotosAsync(string folderPath)
    {
        var photos = new List<PhotoItem>();
        string path = folderPath.Trim().Trim('/');
        JsonDocument? doc = await GetAsync($"https://graph.microsoft.com/v1.0/me/drive/root:/{path}:/children");
        if (doc == null)
        {
            return photos;
        }

        string? token = await _auth.GetTokenAsync(false);
        if (token == null)
        {
            return photos;
        }

        Windows.Storage.StorageFolder cache = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync("photos", Windows.Storage.CreationCollisionOption.OpenIfExists);
        foreach (JsonElement item in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString() ?? "";
            if (!name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string id = item.GetProperty("id").GetString() ?? "";
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://graph.microsoft.com/v1.0/me/drive/items/{id}/content");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                continue;
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync();
            Windows.Storage.StorageFile file = await cache.CreateFileAsync(name, Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
            photos.Add(new PhotoItem { Name = name, LocalPath = file.Path });
        }

        return photos;
    }

    private async Task<JsonDocument?> GetAsync(string url) => await SendAsync(HttpMethod.Get, url, null);

    private async Task<JsonDocument?> SendAsync(HttpMethod method, string url, string? json)
    {
        LastError = "";
        string? token = await _auth.GetTokenAsync(false);
        if (token == null)
        {
            LastError = string.IsNullOrWhiteSpace(_auth.LastError) ? "Not signed in." : _auth.LastError;
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (json != null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            using HttpResponseMessage response = await _http.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent || method == HttpMethod.Delete)
            {
                if (!response.IsSuccessStatusCode)
                {
                    LastError = $"Graph {((int)response.StatusCode)}";
                    return null;
                }

                return JsonDocument.Parse("{}");
            }

            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                LastError = $"Graph {(int)response.StatusCode}: {body}";
                return null;
            }

            return string.IsNullOrWhiteSpace(body) ? JsonDocument.Parse("{}") : JsonDocument.Parse(body);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private static CalendarEvent ReadEvent(JsonElement item, string personId)
    {
        DateTimeOffset start = ReadGraphTime(item.GetProperty("start"));
        DateTimeOffset end = ReadGraphTime(item.GetProperty("end"));
        string location = "";
        if (item.TryGetProperty("location", out JsonElement loc) && loc.TryGetProperty("displayName", out JsonElement name))
        {
            location = name.GetString() ?? "";
        }

        return new CalendarEvent
        {
            Id = item.GetProperty("id").GetString() ?? "",
            Title = item.GetProperty("subject").GetString() ?? "(No title)",
            PersonId = personId,
            Start = start,
            End = end,
            AllDay = item.TryGetProperty("isAllDay", out JsonElement allDay) && allDay.GetBoolean(),
            Location = location
        };
    }

    private static string WriteEventPayload(CalendarEvent item)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("subject", item.Title);
            writer.WriteBoolean("isAllDay", item.AllDay);
            writer.WriteStartObject("location");
            writer.WriteString("displayName", item.Location);
            writer.WriteEndObject();
            WriteGraphTime(writer, "start", item.Start);
            WriteGraphTime(writer, "end", item.End);
            if (item.Repeat == "weekly")
            {
                writer.WriteStartObject("recurrence");
                writer.WriteStartObject("pattern");
                writer.WriteString("type", "weekly");
                writer.WriteNumber("interval", 1);
                writer.WriteStartArray("daysOfWeek");
                writer.WriteStringValue(item.Start.LocalDateTime.DayOfWeek.ToString().ToLowerInvariant());
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteStartObject("range");
                writer.WriteString("type", "noEnd");
                writer.WriteString("startDate", item.Start.LocalDateTime.ToString("yyyy-MM-dd"));
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteGraphTime(Utf8JsonWriter writer, string name, DateTimeOffset value)
    {
        writer.WriteStartObject(name);
        writer.WriteString("dateTime", value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"));
        writer.WriteString("timeZone", "UTC");
        writer.WriteEndObject();
    }

    private static string WriteStatusPayload(bool done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("status", done ? "completed" : "notStarted");
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string WriteTitlePayload(string title)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("title", title);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static DateTimeOffset ReadGraphTime(JsonElement node)
    {
        string raw = node.GetProperty("dateTime").GetString() ?? DateTime.Now.ToString("o");
        string zone = node.TryGetProperty("timeZone", out JsonElement tz) ? tz.GetString() ?? "UTC" : "UTC";
        if (!DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime parsed))
        {
            return DateTimeOffset.Now;
        }

        if (string.Equals(zone, "UTC", StringComparison.OrdinalIgnoreCase))
        {
            return new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Utc)).ToLocalTime();
        }

        return new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Local));
    }
}
