using System.Text.Json;
using WardFamilyCalendar.Models;
using Windows.Storage;

namespace WardFamilyCalendar.Services;

public sealed class SettingsStore
{
    private const string FileName = "settings.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public async Task<AppSettings> LoadAsync()
    {
        try
        {
            StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(FileName);
            string json = await FileIO.ReadTextAsync(file);
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(json);
            if (settings != null)
            {
                if (settings.People.Count == 0)
                {
                    settings.People = DefaultPeople();
                }

                settings.DemoMode = settings.DemoMode || string.IsNullOrWhiteSpace(settings.ClientId);
                return settings;
            }
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception)
        {
        }

        return CreateDefault();
    }

    public async Task SaveAsync(AppSettings settings)
    {
        settings.DemoMode = settings.DemoMode || string.IsNullOrWhiteSpace(settings.ClientId);
        StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);
        await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static AppSettings CreateDefault() => new()
    {
        DemoMode = true,
        People = DefaultPeople()
    };

    public static List<FamilyPerson> DefaultPeople() =>
    [
        new() { Id = "gus", Name = "Gus", ColorHex = "#0F6CBD", CalendarName = "Gus" },
        new() { Id = "chloe", Name = "Chloe", ColorHex = "#C239B3", CalendarName = "Chloe" },
        new() { Id = "ezra", Name = "Ezra", ColorHex = "#0E7A0D", CalendarName = "Ezra" },
        new() { Id = "charlotte", Name = "Charlotte", ColorHex = "#CA5010", CalendarName = "Charlotte" },
        new() { Id = "caroline", Name = "Caroline", ColorHex = "#5C2E91", CalendarName = "Caroline" },
        new() { Id = "ivy", Name = "Ivy", ColorHex = "#038387", CalendarName = "Ivy" }
    ];
}
