using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyTime.Api.Endpoints;
using MyTime.Api.Planning;

namespace MyTime.Api.Ai;

/// <summary>
/// Valida la salida del modelo: nada de lo que devuelve llega al sistema sin
/// pasar por aquí, y los valores fuera de rango se corrigen o se descartan.
/// </summary>
public static class LlmOutputMapper
{
    public const int MaxItems = 50;

    private sealed record Output(List<Item>? Items);
    private sealed record Item(string? Kind, string? Title, string? Category, string? DueLocal, string? StartLocal, string? AvailableLocal, int? DurationMinutes, bool? Important);

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<InterpretedItem> Map(string json, TimeZoneInfo zone)
    {
        var output = JsonSerializer.Deserialize<Output>(json, Options);
        var result = new List<InterpretedItem>();

        foreach (var item in (output?.Items ?? []).Take(MaxItems))
        {
            var title = item.Title?.Trim();
            if (string.IsNullOrEmpty(title)) continue;
            if (title.Length > 200) title = title[..200];

            var minutes = Math.Clamp(item.DurationMinutes ?? 60, 5, 480);
            var important = item.Important ?? false;
            var start = ParseLocal(item.StartLocal, zone);
            var category = TaskEndpoints.CleanCategory(item.Category);
            if (category?.Length > TaskEndpoints.MaxCategory) category = category[..TaskEndpoints.MaxCategory].TrimEnd();

            // Un evento sin hora de inicio no se puede ubicar en el calendario: se trata como tarea.
            if (item.Kind == "event" && start is not null)
            {
                result.Add(new InterpretedItem("event", title, null, start, minutes, important, category));
                continue;
            }

            var due = ParseLocal(item.DueLocal, zone);
            var opens = ParseLocal(item.AvailableLocal, zone);
            if (opens is not null && due is not null && opens >= due) opens = null;
            result.Add(new InterpretedItem("task", title, due, null, minutes, important, category, opens));
        }

        return result;
    }

    /// <summary>Deja la explicación como texto plano: sin markdown ni etiquetas internas.</summary>
    public static string CleanExplanation(string text)
    {
        var clean = text.Replace("**", "").Replace("__", "").Replace("`", "");
        clean = Regex.Replace(clean, @"^\s*#+\s*", "", RegexOptions.Multiline);
        clean = Regex.Replace(clean, @"\bUrgentImportant\b", "urgente e importante");
        clean = Regex.Replace(clean, @"\bImportant\b", "importante");
        clean = Regex.Replace(clean, @"\bUrgent\b", "urgente");
        clean = Regex.Replace(clean, @"\bNeither\b", "flexible");
        return clean.Trim();
    }

    private static DateTime? ParseLocal(string? value, TimeZoneInfo zone)
    {
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return null;

        var hasOffset = value!.EndsWith('Z') || value.LastIndexOfAny(['+', '-']) > value.IndexOf('T');
        if (value.Contains('T') && hasOffset) return parsed.UtcDateTime;

        var wall = parsed.UtcDateTime;
        return Zones.ToUtc(DateOnly.FromDateTime(wall), TimeOnly.FromDateTime(wall), zone);
    }
}
