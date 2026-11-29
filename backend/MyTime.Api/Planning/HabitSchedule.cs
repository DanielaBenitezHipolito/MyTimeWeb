using MyTime.Api.Domain;

namespace MyTime.Api.Planning;

public static class HabitSchedule
{
    public static IEnumerable<Interval> Occurrences(Habit habit, DateTime fromUtc, DateTime toUtc, TimeZoneInfo zone)
    {
        if (!habit.Active || !Zones.TryParseTime(habit.StartTime, out var time)) yield break;

        // Se arranca un día antes para no perder ocurrencias que cruzan la medianoche.
        var last = Zones.Today(toUtc, zone);
        for (var date = Zones.Today(fromUtc, zone).AddDays(-1); date <= last; date = date.AddDays(1))
        {
            if (!habit.DaysOfWeek.Contains((int)date.DayOfWeek)) continue;
            var start = Zones.ToUtc(date, time, zone);
            var end = start.AddMinutes(habit.DurationMinutes);
            if (end > fromUtc && start < toUtc) yield return new Interval(start, end);
        }
    }

    /// <summary>
    /// Días programados consecutivos cumplidos. Que hoy siga sin marcar no rompe la racha.
    /// </summary>
    public static int Streak(IReadOnlyCollection<int> daysOfWeek, ISet<string> checkins, DateOnly today)
    {
        if (daysOfWeek.Count == 0) return 0;
        var streak = 0;
        for (var offset = 0; offset < 400; offset++)
        {
            var date = today.AddDays(-offset);
            if (!daysOfWeek.Contains((int)date.DayOfWeek)) continue;
            if (checkins.Contains(date.ToString("yyyy-MM-dd"))) streak++;
            else if (offset > 0) break;
        }
        return streak;
    }
}
