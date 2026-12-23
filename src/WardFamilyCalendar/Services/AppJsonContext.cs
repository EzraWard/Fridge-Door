using System.Text.Json.Serialization;
using WardFamilyCalendar.Models;

namespace WardFamilyCalendar.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(FamilyPerson))]
[JsonSerializable(typeof(List<FamilyPerson>))]
[JsonSerializable(typeof(ThemePreference))]
internal partial class AppJsonContext : JsonSerializerContext
{
}
