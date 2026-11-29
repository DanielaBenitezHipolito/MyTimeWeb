using System.Security.Claims;
using MongoDB.Driver;
using MyTime.Api.Contracts;
using MyTime.Api.Data;
using MyTime.Api.Domain;
using MyTime.Api.Infrastructure;
using MyTime.Api.Planning;

namespace MyTime.Api.Endpoints;

public static class HabitGoalEndpoints
{
    /// <summary>Alcanza para una jornada laboral larga o para la noche de sueño.</summary>
    private const int MaxRoutineMinutes = 960;

    public static void MapHabitsAndGoals(this RouteGroupBuilder api)
    {
        var habits = api.MapGroup("/habits").WithTags("Hábitos");

        habits.MapGet("/", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync(ct);
            if (user is null) return Web.Unauthorized("La cuenta ya no existe.");

            var today = Zones.Today(DateTime.UtcNow, Zones.Find(user.TimeZone));
            var items = await db.Habits.Find(h => h.UserId == id).SortBy(h => h.StartTime).ToListAsync(ct);
            var checkins = (await db.Checkins.Find(c => c.UserId == id).ToListAsync(ct))
                .GroupBy(c => c.HabitId)
                .ToDictionary(g => g.Key, g => g.Select(c => c.Date).ToHashSet());

            return Results.Ok(items.Select(h => ToDto(h, checkins.GetValueOrDefault(h.Id) ?? [], today)));
        });

        habits.MapPost("/", async (HabitInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var habit = new Habit { UserId = p.Id(), CreatedAt = DateTime.UtcNow };
            Apply(habit, r);
            await db.Habits.InsertOneAsync(habit, cancellationToken: ct);
            return Results.Created($"/api/habits/{habit.Id}", new { habit.Id });
        });

        habits.MapPut("/{habitId:oid}", async (string habitId, HabitInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var id = p.Id();
            var habit = await db.Habits.Find(h => h.Id == habitId && h.UserId == id).FirstOrDefaultAsync(ct);
            if (habit is null) return Results.NotFound();
            Apply(habit, r);
            await db.Habits.ReplaceOneAsync(h => h.Id == habitId && h.UserId == id, habit, cancellationToken: ct);
            return Results.NoContent();
        });

        habits.MapDelete("/{habitId:oid}", async (string habitId, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var result = await db.Habits.DeleteOneAsync(h => h.Id == habitId && h.UserId == id, ct);
            if (result.DeletedCount == 0) return Results.NotFound();
            await db.Checkins.DeleteManyAsync(c => c.UserId == id && c.HabitId == habitId, ct);
            return Results.NoContent();
        });

        habits.MapPut("/{habitId:oid}/checkins/{date}", async (string habitId, string date, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (!Zones.TryParseDate(date, out _)) return Web.Bad("La fecha debe tener formato yyyy-MM-dd.");
            var id = p.Id();
            if (!await db.Habits.Find(h => h.Id == habitId && h.UserId == id).AnyAsync(ct)) return Results.NotFound();

            await db.Checkins.UpdateOneAsync(
                c => c.UserId == id && c.HabitId == habitId && c.Date == date,
                Builders<HabitCheckin>.Update
                    .SetOnInsert(c => c.UserId, id).SetOnInsert(c => c.HabitId, habitId).SetOnInsert(c => c.Date, date),
                new UpdateOptions { IsUpsert = true }, ct);
            return Results.NoContent();
        });

        habits.MapDelete("/{habitId:oid}/checkins/{date}", async (string habitId, string date, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            await db.Checkins.DeleteOneAsync(c => c.UserId == id && c.HabitId == habitId && c.Date == date, ct);
            return Results.NoContent();
        });

        var goals = api.MapGroup("/goals").WithTags("Metas");

        goals.MapGet("/", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var items = await db.Goals.Find(g => g.UserId == id).SortBy(g => g.TargetDate).ToListAsync(ct);
            var linked = await db.Tasks.Find(t => t.UserId == id && t.GoalId != null).ToListAsync(ct);
            return items.Select(g =>
            {
                var tasks = linked.Where(t => t.GoalId == g.Id).ToList();
                var done = tasks.Count(t => t.Done);
                var progress = tasks.Count == 0 ? 0 : (int)Math.Round(100.0 * done / tasks.Count);
                return new GoalDto(g.Id, g.Title, g.Description, g.TargetDate, tasks.Count, done, progress);
            });
        });

        goals.MapPost("/", async (GoalInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var goal = new Goal { UserId = p.Id(), Title = r.Title.Trim(), Description = r.Description, TargetDate = Blank(r.TargetDate), CreatedAt = DateTime.UtcNow };
            await db.Goals.InsertOneAsync(goal, cancellationToken: ct);
            return Results.Created($"/api/goals/{goal.Id}", new GoalDto(goal.Id, goal.Title, goal.Description, goal.TargetDate, 0, 0, 0));
        });

        goals.MapPut("/{goalId:oid}", async (string goalId, GoalInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var id = p.Id();
            var result = await db.Goals.UpdateOneAsync(g => g.Id == goalId && g.UserId == id,
                Builders<Goal>.Update.Set(g => g.Title, r.Title.Trim()).Set(g => g.Description, r.Description).Set(g => g.TargetDate, Blank(r.TargetDate)),
                cancellationToken: ct);
            return result.MatchedCount == 0 ? Results.NotFound() : Results.NoContent();
        });

        goals.MapDelete("/{goalId:oid}", async (string goalId, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var result = await db.Goals.DeleteOneAsync(g => g.Id == goalId && g.UserId == id, ct);
            if (result.DeletedCount == 0) return Results.NotFound();
            await db.Tasks.UpdateManyAsync(t => t.UserId == id && t.GoalId == goalId,
                Builders<TaskItem>.Update.Set(t => t.GoalId, null), cancellationToken: ct);
            return Results.NoContent();
        });
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static HabitDto ToDto(Habit h, HashSet<string> checkins, DateOnly today)
    {
        var key = today.ToString("yyyy-MM-dd");
        var recent = Enumerable.Range(0, 28).Select(i => today.AddDays(-i).ToString("yyyy-MM-dd")).Where(checkins.Contains).ToList();
        return new HabitDto(h.Id, h.Title, h.DaysOfWeek, h.StartTime, h.DurationMinutes, h.Active,
            HabitSchedule.Streak(h.DaysOfWeek, checkins, today), h.DaysOfWeek.Contains((int)today.DayOfWeek), checkins.Contains(key), key, recent, h.Tracked);
    }

    private static void Apply(Habit habit, HabitInput r)
    {
        habit.Title = r.Title.Trim();
        habit.DaysOfWeek = r.DaysOfWeek.Distinct().Order().ToArray();
        habit.StartTime = r.StartTime;
        habit.DurationMinutes = r.DurationMinutes;
        habit.Active = r.Active;
        habit.Tracked = r.Tracked;
    }

    private static IResult? Validate(HabitInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) return Web.Bad("El título es obligatorio (máximo 200 caracteres).");
        if (r.DaysOfWeek is null || r.DaysOfWeek.Length == 0 || r.DaysOfWeek.Any(d => d is < 0 or > 6)) return Web.Bad("Elige al menos un día de la semana.");
        if (!Zones.TryParseTime(r.StartTime, out _)) return Web.Bad("La hora debe tener formato HH:mm.");
        if (r.DurationMinutes is < 5 or > MaxRoutineMinutes) return Web.Bad("La duración debe estar entre 5 minutos y 16 horas.");
        return null;
    }

    private static IResult? Validate(GoalInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) return Web.Bad("El título es obligatorio (máximo 200 caracteres).");
        if (r.Description?.Length > 2000) return Web.Bad("La descripción no puede superar 2000 caracteres.");
        if (!string.IsNullOrWhiteSpace(r.TargetDate) && !Zones.TryParseDate(r.TargetDate, out _)) return Web.Bad("La fecha debe tener formato yyyy-MM-dd.");
        return null;
    }
}
