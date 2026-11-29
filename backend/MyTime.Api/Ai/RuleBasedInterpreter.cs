using System.Globalization;
using System.Text.RegularExpressions;
using MyTime.Api.Planning;

namespace MyTime.Api.Ai;

/// <summary>Elemento interpretado del texto del usuario. Las fechas van en UTC.</summary>
public sealed record InterpretedItem(
    string Kind, string Title, DateTime? DueUtc, DateTime? StartUtc, int Minutes, bool Important,
    string? Category = null, DateTime? AvailableUtc = null);

/// <summary>
/// Intérprete de respaldo en español para cuando la IA no está disponible.
/// Cubre las expresiones frecuentes; el LLM es quien maneja el lenguaje libre.
/// </summary>
public static partial class RuleBasedInterpreter
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string DurationLead = @"\b(?:(?:me\s+)?(?:toma|demora|dura)\s+)?(?:por\s+|durante\s+)?(?:unas?\s+|como\s+|aprox\w*\s+)?";
    private const string Prefix =@"(?:\b(?:para|antes\s+del?|este|el|del?)\s+)*";

    private static readonly string[] Months =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    // La coma no separa cuando lo que sigue complementa al mismo pendiente ("..., me toma 2 horas").
    [GeneratedRegex(@"\r?\n|;|,\s+(?!(?:me\s+toma|me\s+demora|toma|dura|demora|son|unas?|como|aprox\w*|urgente|importante|prioritari[oa]|es\s+urgente|es\s+importante)\b)|\.\s+", Opts)] private static partial Regex Separator();
    [GeneratedRegex(Prefix + @"\bpasado\s+ma[ñn]ana\b", Opts)] private static partial Regex DayAfterTomorrow();
    [GeneratedRegex(Prefix + @"\bhoy\b", Opts)] private static partial Regex TodayWord();
    [GeneratedRegex(Prefix + @"(?<!\bla\s)\bma[ñn]ana\b", Opts)] private static partial Regex Tomorrow();
    [GeneratedRegex(Prefix + @"\b(lunes|martes|mi[eé]rcoles|jueves|viernes|s[aá]bado|domingo)\b", Opts)] private static partial Regex Weekday();
    [GeneratedRegex(Prefix + @"\b(\d{1,2})[/-](\d{1,2})(?:[/-](\d{4}))?\b", Opts)] private static partial Regex NumericDate();
    [GeneratedRegex(Prefix + @"\b(\d{1,2})\s+de\s+(enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|octubre|noviembre|diciembre)\b", Opts)] private static partial Regex LongDate();

    [GeneratedRegex(@"\b(?:a\s+las?|desde\s+las?)\s+(\d{1,2})(?::(\d{2}))?(?:\s*(am|pm|a\.\s?m\.?|p\.\s?m\.?))?(?:\s+de\s+la\s+(ma[ñn]ana|tarde|noche))?", Opts)] private static partial Regex TimeWithPrefix();
    [GeneratedRegex(@"\b(\d{1,2})(?::(\d{2}))?\s*(am|pm|a\.\s?m\.?|p\.\s?m\.?)(?=\s|$)()", Opts)] private static partial Regex TimeWithMeridiem();
    [GeneratedRegex(@"\b(\d{1,2}):(\d{2})\b()()", Opts)] private static partial Regex TimeClock();

    [GeneratedRegex(DurationLead + @"(\d+)\s*horas?\s+y\s+media\b", Opts)] private static partial Regex HoursAndHalf();
    [GeneratedRegex(DurationLead + @"(\d+(?:[.,]\d+)?)\s*(?:h|hrs?|horas?)\b", Opts)] private static partial Regex Hours();
    [GeneratedRegex(DurationLead + @"(\d+)\s*(?:mins?|minutos?)\b", Opts)] private static partial Regex MinutesWord();
    [GeneratedRegex(DurationLead + @"media\s+hora\b", Opts)] private static partial Regex HalfHour();

    [GeneratedRegex(@"\b(?:es\s+|muy\s+)*(urgente|importante|prioritari[oa]|prioridad\s+alta)\b", Opts)] private static partial Regex ImportantWord();
    [GeneratedRegex(@"\b(parcial|examen|entrega|sustentaci[oó]n|quiz)\b", Opts)] private static partial Regex ImportantTopic();
    [GeneratedRegex(@"\b(reuni[oó]n|cita|clase|llamada|almuerzo|cena|cumplea[ñn]os|consulta|turno|partido|vuelo)\b", Opts)] private static partial Regex EventWord();
    [GeneratedRegex(@"^(?:tengo\s+que|tengo|debo|necesito|hay\s+que|quiero|recordar|recuerda)\s+", Opts)] private static partial Regex LeadingVerb();
    [GeneratedRegex(@"\s+(?:para|el|la|a|de|del|por|en|y)$", Opts)] private static partial Regex TrailingWord();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();

    public static IReadOnlyList<InterpretedItem> Interpret(string text, DateTime nowUtc, TimeZoneInfo zone) =>
        Separator().Split(text)
            .Select(line => ParseLine(line, nowUtc, zone))
            .OfType<InterpretedItem>()
            .ToList();

    private static InterpretedItem? ParseLine(string raw, DateTime nowUtc, TimeZoneInfo zone)
    {
        var line = raw.Trim(' ', '\t', '-', '*', '•', '.');
        if (line.Length == 0) return null;

        var today = Zones.Today(nowUtc, zone);
        var important = ImportantTopic().IsMatch(line);
        var duration = ExtractDuration(ref line);
        var date = ExtractDate(ref line, today);
        var time = ExtractTime(ref line);

        if (ImportantWord().IsMatch(line))
        {
            important = true;
            line = ImportantWord().Replace(line, " ");
        }

        var title = CleanTitle(line);
        if (title is null) return null;

        var isEvent = time is not null && EventWord().IsMatch(title);
        DateTime? due = null, start = null;

        if (isEvent)
        {
            start = Resolve(date, time!.Value, nowUtc, today, zone);
        }
        else if (date is not null || time is not null)
        {
            due = Resolve(date, time ?? new TimeOnly(23, 59), nowUtc, today, zone);
        }

        return new InterpretedItem(isEvent ? "event" : "task", title, due, start, duration ?? 60, important);
    }

    private static DateTime Resolve(DateOnly? date, TimeOnly time, DateTime nowUtc, DateOnly today, TimeZoneInfo zone)
    {
        if (date is { } known) return Zones.ToUtc(known, time, zone);
        var candidate = Zones.ToUtc(today, time, zone);
        return candidate > nowUtc ? candidate : Zones.ToUtc(today.AddDays(1), time, zone);
    }

    private static DateOnly? ExtractDate(ref string line, DateOnly today)
    {
        Match m;
        if ((m = DayAfterTomorrow().Match(line)).Success) { line = Cut(line, m); return today.AddDays(2); }
        if ((m = TodayWord().Match(line)).Success) { line = Cut(line, m); return today; }
        if ((m = Tomorrow().Match(line)).Success) { line = Cut(line, m); return today.AddDays(1); }

        if ((m = Weekday().Match(line)).Success)
        {
            line = Cut(line, m);
            var target = WeekdayIndex(m.Groups[1].Value);
            var delta = ((target - (int)today.DayOfWeek) + 7) % 7;
            return today.AddDays(delta == 0 ? 7 : delta);
        }

        if ((m = LongDate().Match(line)).Success)
        {
            var month = Array.IndexOf(Months, m.Groups[2].Value.ToLowerInvariant()) + 1;
            var date = Build(int.Parse(m.Groups[1].Value), month, null, today);
            if (date is not null) line = Cut(line, m);
            return date;
        }

        if ((m = NumericDate().Match(line)).Success)
        {
            int? year = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : null;
            var date = Build(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), year, today);
            if (date is not null) line = Cut(line, m);
            return date;
        }

        return null;
    }

    private static DateOnly? Build(int day, int month, int? year, DateOnly today)
    {
        if (month is < 1 or > 12 || day < 1) return null;
        var y = year ?? today.Year;
        if (day > DateTime.DaysInMonth(y, month)) return null;
        var date = new DateOnly(y, month, day);
        if (year is null && date < today)
        {
            if (day > DateTime.DaysInMonth(y + 1, month)) return null;
            date = date.AddYears(1);
        }
        return date;
    }

    private static int WeekdayIndex(string name) => name.ToLowerInvariant()[..2] switch
    {
        "lu" => 1, "ma" => 2, "mi" => 3, "ju" => 4, "vi" => 5, "sá" or "sa" => 6, _ => 0,
    };

    private static TimeOnly? ExtractTime(ref string line)
    {
        foreach (var regex in new[] { TimeWithPrefix(), TimeWithMeridiem(), TimeClock() })
        {
            var m = regex.Match(line);
            if (!m.Success) continue;
            var time = ResolveTime(m);
            if (time is null) continue;
            line = Cut(line, m);
            return time;
        }
        return null;
    }

    private static TimeOnly? ResolveTime(Match m)
    {
        var hour = int.Parse(m.Groups[1].Value);
        var minute = m.Groups[2].Success && m.Groups[2].Length > 0 ? int.Parse(m.Groups[2].Value) : 0;
        var meridiem = m.Groups[3].Value.ToLowerInvariant();
        var dayPart = m.Groups[4].Value.ToLowerInvariant();
        if (hour > 23 || minute > 59) return null;

        var pm = meridiem.StartsWith('p') || dayPart is "tarde" or "noche";
        var am = meridiem.StartsWith('a') || dayPart.StartsWith("ma");

        if (pm && hour < 12) hour += 12;
        else if (am && hour == 12) hour = 0;
        // Sin indicación, "a las 3" en una agenda suele referirse a la tarde.
        else if (!pm && !am && hour is >= 1 and <= 7) hour += 12;

        return new TimeOnly(hour, minute);
    }

    private static int? ExtractDuration(ref string line)
    {
        Match m;
        if ((m = HoursAndHalf().Match(line)).Success) { line = Cut(line, m); return Clamp(int.Parse(m.Groups[1].Value) * 60 + 30); }
        if ((m = HalfHour().Match(line)).Success) { line = Cut(line, m); return 30; }
        if ((m = Hours().Match(line)).Success)
        {
            line = Cut(line, m);
            return Clamp((int)(double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * 60));
        }
        if ((m = MinutesWord().Match(line)).Success) { line = Cut(line, m); return Clamp(int.Parse(m.Groups[1].Value)); }
        return null;
    }

    private static int Clamp(int minutes) => Math.Clamp(minutes, 5, 480);

    private static string Cut(string line, Match m) => line.Remove(m.Index, m.Length).Insert(m.Index, " ");

    private static string? CleanTitle(string line)
    {
        var title = Spaces().Replace(line, " ").Trim(' ', ',', '.', ':', '-');
        title = LeadingVerb().Replace(title, "");
        string previous;
        do { previous = title; title = TrailingWord().Replace(title, "").Trim(); } while (title != previous);
        if (title.Length == 0) return null;
        if (title.Length > 200) title = title[..200];
        return char.ToUpper(title[0], CultureInfo.GetCultureInfo("es-CO")) + title[1..];
    }
}
