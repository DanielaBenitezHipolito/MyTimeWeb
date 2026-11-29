using MyTime.Api.Domain;

namespace MyTime.Api.Planning;

public sealed record Interval(DateTime Start, DateTime End);

public sealed record PlanTask(
    string Id, string Title, DateTime? DueUtc, int RemainingMinutes, bool Important, DateTime CreatedUtc, DateTime? AvailableUtc = null);

public sealed record PlanInput(
    IReadOnlyList<PlanTask> Tasks,
    IReadOnlyList<Interval> Busy,
    DateTime NowUtc,
    TimeZoneInfo Zone,
    TimeOnly WorkdayStart,
    TimeOnly WorkdayEnd,
    int Days,
    IReadOnlyCollection<int>? WorkDays = null,
    DateOnly? StartDate = null);

public sealed record PlannedBlock(
    string TaskId, string Title, DateTime Start, DateTime End, Quadrant Quadrant, bool AtRisk);

public sealed record PlanOutcome(
    IReadOnlyList<PlannedBlock> Blocks, IReadOnlyList<(string TaskId, string Title, int RemainingMinutes)> Unscheduled);

/// <summary>
/// Planificador determinista: ordena por matriz de urgencia e importancia y asigna
/// bloques libres del calendario respetando eventos y hábitos. No depende del LLM,
/// por lo que las recomendaciones siguen funcionando aunque la API de IA falle.
/// </summary>
public static class PlannerEngine
{
    public const int MaxBlockMinutes = 120;
    public const int MinBlockMinutes = 25;
    public const int BufferMinutes = 10;
    public static readonly TimeSpan UrgencyWindow = TimeSpan.FromHours(48);

    public static Quadrant Classify(DateTime? dueUtc, bool important, DateTime nowUtc)
    {
        var urgent = dueUtc is { } due && due - nowUtc <= UrgencyWindow;
        return (urgent, important) switch
        {
            (true, true) => Quadrant.UrgentImportant,
            (false, true) => Quadrant.Important,
            (true, false) => Quadrant.Urgent,
            _ => Quadrant.Neither,
        };
    }

    public static PlanOutcome Build(PlanInput input)
    {
        var free = FreeIntervals(input);
        var blocks = new List<PlannedBlock>();
        var unscheduled = new List<(string, string, int)>();

        var ordered = input.Tasks
            .Where(t => t.RemainingMinutes > 0)
            .Select(t => (Task: t, Quadrant: Classify(t.DueUtc, t.Important, input.NowUtc)))
            .OrderBy(x => x.Quadrant)
            .ThenBy(x => x.Task.DueUtc ?? DateTime.MaxValue)
            .ThenBy(x => x.Task.CreatedUtc);

        foreach (var (task, quadrant) in ordered)
        {
            var remaining = task.RemainingMinutes;
            while (remaining > 0)
            {
                // Primero busca un espacio donde el bloque quepa completo y a tiempo;
                // solo fragmenta la tarea si no existe ninguno.
                var ideal = Math.Min(remaining, MaxBlockMinutes);
                var index = free.FindIndex(i =>
                    Room(task, i) >= ideal && (task.DueUtc is not { } limit || From(task, i).AddMinutes(ideal) <= limit));
                if (index < 0)
                {
                    var required = Math.Min(remaining, MinBlockMinutes);
                    index = free.FindIndex(i => Room(task, i) >= required);
                }
                if (index < 0) break;

                var slot = free[index];
                var start = From(task, slot);
                var chunk = Math.Min(Math.Min(remaining, MaxBlockMinutes), (int)Room(task, slot));
                var end = start.AddMinutes(chunk);
                blocks.Add(new PlannedBlock(task.Id, task.Title, start, end, quadrant, task.DueUtc is { } due && end > due));
                remaining -= chunk;

                // El tiempo libre antes del bloque sigue disponible para otras tareas.
                var pieces = new List<Interval>();
                if (start > slot.Start) pieces.Add(slot with { End = start });
                var next = end.AddMinutes(BufferMinutes);
                if (next < slot.End) pieces.Add(slot with { Start = next });
                free.RemoveAt(index);
                free.InsertRange(index, pieces);
            }

            if (remaining > 0) unscheduled.Add((task.Id, task.Title, remaining));
        }

        return new PlanOutcome(blocks.OrderBy(b => b.Start).ToList(), unscheduled);
    }

    /// <summary>Una tarea no se agenda antes de la fecha en que abre.</summary>
    private static DateTime From(PlanTask task, Interval slot) =>
        task.AvailableUtc is { } opens && opens > slot.Start ? opens : slot.Start;

    private static double Room(PlanTask task, Interval slot) => (slot.End - From(task, slot)).TotalMinutes;

    private static List<Interval> FreeIntervals(PlanInput input)
    {
        var earliest = RoundUp(input.NowUtc, 5);
        var first = input.StartDate ?? Zones.Today(input.NowUtc, input.Zone);
        var busy = Merge(input.Busy);
        var result = new List<Interval>();

        for (var day = 0; day < input.Days; day++)
        {
            var date = first.AddDays(day);
            if (input.WorkDays is not null && !input.WorkDays.Contains((int)date.DayOfWeek)) continue;

            var start = Zones.ToUtc(date, input.WorkdayStart, input.Zone);
            var end = Zones.ToUtc(date, input.WorkdayEnd, input.Zone);
            if (start < earliest) start = earliest;

            foreach (var b in busy)
            {
                if (b.End <= start) continue;
                if (b.Start >= end) break;
                if (b.Start > start) result.Add(new Interval(start, b.Start));
                start = b.End;
            }

            if (start < end) result.Add(new Interval(start, end));
        }

        return result;
    }

    private static List<Interval> Merge(IEnumerable<Interval> intervals)
    {
        var merged = new List<Interval>();
        foreach (var i in intervals.OrderBy(i => i.Start))
        {
            if (merged.Count > 0 && i.Start <= merged[^1].End)
            {
                if (i.End > merged[^1].End) merged[^1] = merged[^1] with { End = i.End };
            }
            else merged.Add(i);
        }
        return merged;
    }

    private static DateTime RoundUp(DateTime utc, int minutes)
    {
        var ticks = TimeSpan.FromMinutes(minutes).Ticks;
        var remainder = utc.Ticks % ticks;
        return remainder == 0 ? utc : new DateTime(utc.Ticks + ticks - remainder, DateTimeKind.Utc);
    }
}
