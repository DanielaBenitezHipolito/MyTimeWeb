using MyTime.Api.Domain;
using MyTime.Api.Planning;

namespace MyTime.Tests;

public class PlannerEngineTests
{
    private static readonly TimeZoneInfo Bogota = TimeZoneInfo.FindSystemTimeZoneById("America/Bogota");
    // Lunes 9 nov 2026, 08:00 en Bogotá (UTC-5).
    private static readonly DateTime Now = new(2026, 11, 9, 13, 0, 0, DateTimeKind.Utc);

    private static DateTime Local(int day, int hour, int minute = 0) =>
        new DateTime(2026, 11, day, hour, minute, 0, DateTimeKind.Utc).AddHours(5);

    private static PlanTask Task(string id, int minutes = 60, DateTime? due = null, bool important = false) =>
        new(id, id, due, minutes, important, Now);

    private static PlanInput Input(IReadOnlyList<PlanTask> tasks, IReadOnlyList<Interval>? busy = null, int days = 1) =>
        new(tasks, busy ?? [], Now, Bogota, new TimeOnly(8, 0), new TimeOnly(20, 0), days);

    [Fact]
    public void Orders_by_urgency_importance_matrix()
    {
        var soon = Now.AddHours(24);
        var far = Now.AddDays(10);

        var plan = PlannerEngine.Build(Input([
            Task("nada", due: far),
            Task("urgente", due: soon),
            Task("importante", due: far, important: true),
            Task("ambas", due: soon, important: true),
        ]));

        Assert.Equal(["ambas", "importante", "urgente", "nada"], plan.Blocks.Select(b => b.TaskId));
    }

    [Fact]
    public void Never_overlaps_events_and_keeps_inside_workday()
    {
        var busy = new Interval(Local(9, 9), Local(9, 12));
        var plan = PlannerEngine.Build(Input([Task("a", 90), Task("b", 90), Task("c", 90)], [busy]));

        Assert.All(plan.Blocks, b =>
        {
            Assert.True(b.End <= busy.Start || b.Start >= busy.End);
            Assert.True(b.Start >= Local(9, 8) && b.End <= Local(9, 20));
        });
    }

    [Fact]
    public void Blocks_are_separated_by_buffer()
    {
        var plan = PlannerEngine.Build(Input([Task("a"), Task("b")]));
        Assert.Equal(PlannerEngine.BufferMinutes, (plan.Blocks[1].Start - plan.Blocks[0].End).TotalMinutes);
    }

    [Fact]
    public void Splits_long_tasks_across_blocks()
    {
        var plan = PlannerEngine.Build(Input([Task("largo", 300)]));
        Assert.True(plan.Blocks.Count > 1);
        Assert.All(plan.Blocks, b => Assert.True((b.End - b.Start).TotalMinutes <= PlannerEngine.MaxBlockMinutes));
        Assert.Equal(300, plan.Blocks.Sum(b => (b.End - b.Start).TotalMinutes));
    }

    [Fact]
    public void Starts_on_the_requested_date()
    {
        var input = Input([Task("mañana")]) with { StartDate = new DateOnly(2026, 11, 10) };
        var plan = PlannerEngine.Build(input);
        Assert.Equal(Local(10, 8), plan.Blocks[0].Start);
    }

    [Fact]
    public void Skips_days_that_are_not_work_days()
    {
        // El lunes 9 no se trabaja: el primer bloque debe caer el martes 10.
        var input = Input([Task("a")], days: 3) with { WorkDays = [2, 3, 4, 5] };
        var plan = PlannerEngine.Build(input);
        Assert.Equal(Local(10, 8), plan.Blocks[0].Start);
    }

    [Fact]
    public void Days_count_from_the_start_date_including_non_work_days()
    {
        // Solo se trabaja el domingo y el periodo de 2 días (lun-mar) no lo incluye.
        var input = Input([Task("a")], days: 2) with { WorkDays = [0] };
        var plan = PlannerEngine.Build(input);
        Assert.Empty(plan.Blocks);
        Assert.Single(plan.Unscheduled);
    }

    [Fact]
    public void Starting_after_the_deadline_is_flagged()
    {
        var input = Input([Task("tarde", due: Local(9, 23, 59))]) with { StartDate = new DateOnly(2026, 11, 10) };
        Assert.True(PlannerEngine.Build(input).Blocks[0].AtRisk);
    }

    [Fact]
    public void Prefers_a_later_whole_slot_over_fragmenting()
    {
        // Solo quedan 30 minutos libres hoy; mañana hay jornada completa.
        var busy = new Interval(Local(9, 8), Local(9, 19, 30));
        var plan = PlannerEngine.Build(Input([Task("recado", 60)], [busy], days: 2));

        var block = Assert.Single(plan.Blocks);
        Assert.Equal(Local(10, 8), block.Start);
    }

    [Fact]
    public void Fragments_when_a_whole_slot_would_miss_the_deadline()
    {
        var busy = new Interval(Local(9, 8), Local(9, 19, 30));
        var due = Local(9, 20);
        var plan = PlannerEngine.Build(Input([Task("urgente", 60, due: due)], [busy], days: 2));

        Assert.Equal(Local(9, 19, 30), plan.Blocks[0].Start);
        Assert.False(plan.Blocks[0].AtRisk);
    }

    [Fact]
    public void Reports_what_does_not_fit()
    {
        var plan = PlannerEngine.Build(Input([Task("enorme", 2000)]));
        var missing = Assert.Single(plan.Unscheduled);
        Assert.Equal("enorme", missing.TaskId);
        Assert.Equal(2000, plan.Blocks.Sum(b => (b.End - b.Start).TotalMinutes) + missing.RemainingMinutes);
    }

    [Fact]
    public void Flags_blocks_finishing_after_deadline()
    {
        var plan = PlannerEngine.Build(Input([Task("tarde", 120, due: Now.AddMinutes(30))]));
        Assert.True(plan.Blocks[0].AtRisk);
    }

    [Fact]
    public void Starts_from_now_on_a_day_already_in_progress()
    {
        var input = Input([Task("a")]) with { NowUtc = Local(9, 15, 2) };
        var plan = PlannerEngine.Build(input);
        Assert.Equal(Local(9, 15, 5), plan.Blocks[0].Start);
    }

    [Fact]
    public void Ignores_tasks_already_fully_scheduled()
    {
        var plan = PlannerEngine.Build(Input([Task("hecha", 0)]));
        Assert.Empty(plan.Blocks);
        Assert.Empty(plan.Unscheduled);
    }

    [Fact]
    public void Habit_occurrences_respect_days_and_zone()
    {
        var habit = new Habit { DaysOfWeek = [1], StartTime = "07:00", DurationMinutes = 30, Active = true };
        var occurrences = HabitSchedule.Occurrences(habit, Now.AddDays(-1), Now.AddDays(6), Bogota).ToList();
        var single = Assert.Single(occurrences);
        Assert.Equal(Local(9, 7), single.Start);
    }

    [Fact]
    public void Inactive_habits_do_not_block_time()
    {
        var habit = new Habit { DaysOfWeek = [0, 1, 2, 3, 4, 5, 6], Active = false };
        Assert.Empty(HabitSchedule.Occurrences(habit, Now, Now.AddDays(7), Bogota));
    }

    [Theory]
    [InlineData(new[] { "2026-11-09", "2026-11-06", "2026-11-04" }, 3)]
    [InlineData(new[] { "2026-11-06", "2026-11-04" }, 2)]  // hoy sin marcar no rompe la racha
    [InlineData(new[] { "2026-11-09", "2026-11-04" }, 1)]  // falló el viernes
    public void Streak_counts_only_scheduled_days(string[] checkins, int expected)
    {
        int[] days = [1, 3, 5]; // lunes, miércoles, viernes
        Assert.Equal(expected, HabitSchedule.Streak(days, checkins.ToHashSet(), new DateOnly(2026, 11, 9)));
    }

    [Fact]
    public void Does_not_schedule_before_task_opens()
    {
        var opens = Local(9, 14);
        var plan = PlannerEngine.Build(Input([
            new PlanTask("abre-tarde", "abre-tarde", null, 60, true, Now, opens),
            Task("normal"),
        ]));

        var late = Assert.Single(plan.Blocks, b => b.TaskId == "abre-tarde");
        Assert.Equal(opens, late.Start);
        // La mañana libre se usa para lo que ya está disponible.
        Assert.Equal(Local(9, 8), Assert.Single(plan.Blocks, b => b.TaskId == "normal").Start);
    }

    [Fact]
    public void Task_that_opens_after_the_period_stays_unscheduled()
    {
        var plan = PlannerEngine.Build(Input([new PlanTask("futura", "futura", null, 60, false, Now, Local(12, 8))]));
        Assert.Empty(plan.Blocks);
        Assert.Single(plan.Unscheduled);
    }
}
