using System.Security.Claims;
using MongoDB.Driver;
using MyTime.Api.Contracts;
using MyTime.Api.Data;
using MyTime.Api.Domain;
using MyTime.Api.Infrastructure;
using MyTime.Api.Planning;

namespace MyTime.Api.Endpoints;

public static class TaskEndpoints
{
    public static TaskDto ToDto(this TaskItem t, DateTime now) => new(
        t.Id, t.Title, t.Notes, t.DueAt, t.EstimatedMinutes, t.Important, t.GoalId, t.Done,
        PlannerEngine.Classify(t.DueAt, t.Important, now), t.Category, t.AvailableAt);

    public const int MaxCategory = 80;

    /// <summary>Limpia el nombre de la materia; vacío equivale a sin clasificar.</summary>
    public static string? CleanCategory(string? category)
    {
        var clean = string.Join(' ', (category ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>Materias que la persona ya usa, para que la IA las reutilice con el mismo nombre.</summary>
    public static async Task<IReadOnlyList<string>> CategoriesAsync(MongoContext db, string userId, CancellationToken ct)
    {
        var values = await db.Tasks.Distinct(t => t.Category, t => t.UserId == userId && t.Category != null).ToListAsync(ct);
        return values.OfType<string>().Order(StringComparer.CurrentCultureIgnoreCase).Take(40).ToList();
    }

    public static void MapTasks(this RouteGroupBuilder api)
    {
        var tasks = api.MapGroup("/tasks").WithTags("Tareas");

        tasks.MapGet("/", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var now = DateTime.UtcNow;
            var items = await db.Tasks.Find(t => t.UserId == id).SortBy(t => t.Done).ThenBy(t => t.DueAt).ToListAsync(ct);
            return items.Select(t => t.ToDto(now));
        });

        tasks.MapPost("/", async (TaskInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            if (await ValidateAsync(r, id, db, ct) is { } problem) return problem;

            var now = DateTime.UtcNow;
            var task = new TaskItem { UserId = id, CreatedAt = now };
            Apply(task, r, now);
            await db.Tasks.InsertOneAsync(task, cancellationToken: ct);
            return Results.Created($"/api/tasks/{task.Id}", task.ToDto(now));
        });

        tasks.MapPut("/{taskId:oid}", async (string taskId, TaskInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            if (await ValidateAsync(r, id, db, ct) is { } problem) return problem;

            var task = await db.Tasks.Find(t => t.Id == taskId && t.UserId == id).FirstOrDefaultAsync(ct);
            if (task is null) return Results.NotFound();

            var now = DateTime.UtcNow;
            var completing = r.Done && !task.Done;
            Apply(task, r, now);
            await db.Tasks.ReplaceOneAsync(t => t.Id == taskId && t.UserId == id, task, cancellationToken: ct);
            if (completing) await ReleaseScheduleAsync(db, id, taskId, now, ct);
            return Results.Ok(task.ToDto(now));
        });

        tasks.MapDelete("/{taskId:oid}", async (string taskId, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var result = await db.Tasks.DeleteOneAsync(t => t.Id == taskId && t.UserId == id, ct);
            if (result.DeletedCount == 0) return Results.NotFound();
            await ReleaseScheduleAsync(db, id, taskId, DateTime.UtcNow, ct);
            return Results.NoContent();
        });
    }

    /// <summary>Libera los bloques futuros de una tarea que ya no necesita tiempo.</summary>
    private static async Task ReleaseScheduleAsync(MongoContext db, string userId, string taskId, DateTime now, CancellationToken ct)
    {
        await db.Events.DeleteManyAsync(e => e.UserId == userId && e.TaskId == taskId && e.Start > now, ct);
        await db.Suggestions.UpdateManyAsync(
            s => s.UserId == userId && s.TaskId == taskId && s.Status == SuggestionStatus.Pending,
            Builders<Suggestion>.Update.Set(s => s.Status, SuggestionStatus.Superseded), cancellationToken: ct);
    }

    private static async Task<IResult?> ValidateAsync(TaskInput r, string userId, MongoContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) return Web.Bad("El título es obligatorio (máximo 200 caracteres).");
        if (r.Notes?.Length > 2000) return Web.Bad("Las notas no pueden superar 2000 caracteres.");
        if (r.EstimatedMinutes is < 5 or > 1440) return Web.Bad("La duración estimada debe estar entre 5 minutos y 24 horas.");
        if (CleanCategory(r.Category)?.Length > MaxCategory) return Web.Bad($"La materia o proyecto no puede superar {MaxCategory} caracteres.");
        if (r.AvailableAt is { } opens && r.DueAt is { } due && opens >= due) return Web.Bad("La fecha en que abre debe ser anterior a la fecha límite.");
        if (r.GoalId is { } goalId && await db.Goals.Find(g => g.Id == goalId && g.UserId == userId).AnyAsync(ct) is false)
            return Web.Bad("La meta indicada no existe.");
        return null;
    }

    private static void Apply(TaskItem task, TaskInput r, DateTime now)
    {
        task.Title = r.Title.Trim();
        task.Notes = r.Notes;
        task.DueAt = r.DueAt?.UtcDateTime;
        task.EstimatedMinutes = r.EstimatedMinutes;
        task.Important = r.Important;
        task.GoalId = r.GoalId;
        task.Category = CleanCategory(r.Category);
        task.AvailableAt = r.AvailableAt?.UtcDateTime;
        if (r.Done && !task.Done) task.CompletedAt = now;
        if (!r.Done) task.CompletedAt = null;
        task.Done = r.Done;
    }
}
