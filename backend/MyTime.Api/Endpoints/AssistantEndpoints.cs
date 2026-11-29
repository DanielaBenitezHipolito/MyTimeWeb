using System.Security.Claims;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using MyTime.Api.Ai;
using MyTime.Api.Contracts;
using MyTime.Api.Data;
using MyTime.Api.Domain;
using MyTime.Api.Infrastructure;
using MyTime.Api.Planning;

namespace MyTime.Api.Endpoints;

public static class AssistantEndpoints
{
    private const int MaxCaptureLength = 12000;
    private const int MaxPlanLeadDays = 90;
    private static readonly TimeSpan MaxBlock = TimeSpan.FromHours(8);

    public static void MapAssistant(this RouteGroupBuilder api)
    {
        var capture = api.MapGroup("/capture").WithTags("Captura");

        capture.MapPost("/", async (CaptureRequest r, ClaimsPrincipal p, MongoContext db, AssistantService assistant, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Text)) return Web.Bad("Escribe al menos un pendiente.");
            if (r.Text.Length > MaxCaptureLength) return Web.Bad($"El texto no puede superar {MaxCaptureLength} caracteres.");

            var user = await FindUserAsync(db, p, ct);
            if (user is null) return Web.Unauthorized("La cuenta ya no existe.");

            var categories = await TaskEndpoints.CategoriesAsync(db, user.Id, ct);
            var (items, source) = await assistant.InterpretAsync(r.Text, DateTime.UtcNow, Zones.Find(user.TimeZone), categories, ct);
            return Results.Ok(new CaptureResponse(source,
                items.Select(i => new CaptureDraft(i.Kind, i.Title, i.DueUtc, i.StartUtc, i.Minutes, i.Important, i.Category, i.AvailableUtc)).ToList()));
        }).RequireRateLimiting("ai");

        // Nada se guarda hasta que la persona confirma los borradores.
        capture.MapPost("/confirm", async (ConfirmRequest r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (r.Drafts is null || r.Drafts.Count == 0) return Web.Bad("No hay elementos para guardar.");
            if (r.Drafts.Count > LlmOutputMapper.MaxItems) return Web.Bad($"Máximo {LlmOutputMapper.MaxItems} elementos a la vez.");
            if (r.Drafts.Any(d => string.IsNullOrWhiteSpace(d.Title) || d.Title.Length > 200)) return Web.Bad("Todos los elementos necesitan un título.");
            if (r.Drafts.Any(d => d.Minutes is < 5 or > 1440)) return Web.Bad("La duración debe estar entre 5 minutos y 24 horas.");
            if (r.Drafts.Any(d => d.Kind == "event" && d.StartAt is null)) return Web.Bad("Los eventos necesitan fecha y hora de inicio.");
            if (r.Drafts.Any(d => TaskEndpoints.CleanCategory(d.Category)?.Length > TaskEndpoints.MaxCategory))
                return Web.Bad($"La materia o proyecto no puede superar {TaskEndpoints.MaxCategory} caracteres.");
            if (r.Drafts.Any(d => d.Kind != "event" && d.AvailableAt is { } opens && d.DueAt is { } due && opens >= due))
                return Web.Bad("La fecha en que abre debe ser anterior a la fecha límite.");

            var id = p.Id();
            var now = DateTime.UtcNow;

            var tasks = r.Drafts.Where(d => d.Kind != "event").Select(d => new TaskItem
            {
                UserId = id, Title = d.Title.Trim(), DueAt = d.DueAt?.UtcDateTime,
                EstimatedMinutes = d.Minutes, Important = d.Important, CreatedAt = now,
                Category = TaskEndpoints.CleanCategory(d.Category), AvailableAt = d.AvailableAt?.UtcDateTime,
            }).ToList();

            var events = r.Drafts.Where(d => d.Kind == "event").Select(d => new CalendarEvent
            {
                UserId = id, Title = d.Title.Trim(), Start = d.StartAt!.Value.UtcDateTime,
                End = d.StartAt!.Value.UtcDateTime.AddMinutes(d.Minutes),
            }).ToList();

            if (tasks.Count > 0) await db.Tasks.InsertManyAsync(tasks, cancellationToken: ct);
            if (events.Count > 0) await db.Events.InsertManyAsync(events, cancellationToken: ct);
            return Results.Ok(new ConfirmResponse(tasks.Count, events.Count));
        });

        var plans = api.MapGroup("/plans").WithTags("Plan");

        plans.MapPost("/generate", async (GeneratePlanRequest r, ClaimsPrincipal p, MongoContext db, AssistantService assistant, CancellationToken ct) =>
        {
            if (r.Days is < 1 or > 14) return Web.Bad("El plan debe cubrir entre 1 y 14 días.");
            var user = await FindUserAsync(db, p, ct);
            if (user is null) return Web.Unauthorized("La cuenta ya no existe.");

            var id = user.Id;
            var zone = Zones.Find(user.TimeZone);
            var now = DateTime.UtcNow;

            var today = Zones.Today(now, zone);
            var start = today;
            if (!string.IsNullOrWhiteSpace(r.StartDate))
            {
                if (!Zones.TryParseDate(r.StartDate, out start)) return Web.Bad("La fecha de inicio debe tener formato yyyy-MM-dd.");
                if (start < today) return Web.Bad("El plan no puede empezar en una fecha pasada.");
                if (start > today.AddDays(MaxPlanLeadDays)) return Web.Bad($"El plan puede empezar máximo en {MaxPlanLeadDays} días.");
            }
            var windowEnd = Zones.ToUtc(start.AddDays(r.Days), TimeOnly.MinValue, zone);

            var open = await db.Tasks.Find(t => t.UserId == id && !t.Done).ToListAsync(ct);
            var openIds = open.Select(t => t.Id).ToList();
            // El tiempo ya agendado de una tarea no se vuelve a proponer.
            var scheduled = (await db.Events.Find(e => e.UserId == id && e.TaskId != null && openIds.Contains(e.TaskId)).ToListAsync(ct))
                .GroupBy(e => e.TaskId!)
                .ToDictionary(g => g.Key, g => (int)g.Sum(e => (e.End - e.Start).TotalMinutes));

            Zones.TryParseTime(user.WorkdayStart, out var workStart);
            Zones.TryParseTime(user.WorkdayEnd, out var workEnd);

            var outcome = PlannerEngine.Build(new PlanInput(
                // Lo que abre después del periodo todavía no se planea.
                open.Where(t => t.AvailableAt is not { } opens || opens < windowEnd)
                    .Select(t => new PlanTask(t.Id, t.Title, t.DueAt, t.EstimatedMinutes - scheduled.GetValueOrDefault(t.Id), t.Important, t.CreatedAt, t.AvailableAt)).ToList(),
                await CalendarEndpoints.BusyAsync(db, id, now, windowEnd, zone, ct),
                now, zone, workStart, workEnd, r.Days, user.WorkDays, start));

            var (summary, source) = await assistant.ExplainAsync(outcome.Blocks, outcome.Unscheduled.Count, zone, ct);

            await db.Suggestions.UpdateManyAsync(s => s.UserId == id && s.Status == SuggestionStatus.Pending,
                Builders<Suggestion>.Update.Set(s => s.Status, SuggestionStatus.Superseded), cancellationToken: ct);

            var plan = new Plan
            {
                UserId = id, CreatedAt = now, Summary = summary, SummarySource = source,
                Unscheduled = outcome.Unscheduled.Select(u => new UnscheduledTask { TaskId = u.TaskId, Title = u.Title, RemainingMinutes = u.RemainingMinutes }).ToList(),
            };
            await db.Plans.InsertOneAsync(plan, cancellationToken: ct);

            var suggestions = outcome.Blocks.Select(b => new Suggestion
            {
                UserId = id, PlanId = plan.Id, TaskId = b.TaskId, TaskTitle = b.Title,
                Start = b.Start, End = b.End, Quadrant = b.Quadrant, AtRisk = b.AtRisk, SummarySource = source,
            }).ToList();
            if (suggestions.Count > 0) await db.Suggestions.InsertManyAsync(suggestions, cancellationToken: ct);

            return Results.Ok(ToDto(plan, suggestions));
        }).RequireRateLimiting("ai");

        plans.MapGet("/current", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var plan = await db.Plans.Find(x => x.UserId == id).SortByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            if (plan is null) return Results.Ok(new PlanDto(null, null, "", null, [], []));
            var pending = await db.Suggestions.Find(s => s.UserId == id && s.PlanId == plan.Id && s.Status == SuggestionStatus.Pending)
                .SortBy(s => s.Start).ToListAsync(ct);
            return Results.Ok(ToDto(plan, pending));
        });

        var suggestionsGroup = api.MapGroup("/suggestions").WithTags("Plan");

        suggestionsGroup.MapPost("/{suggestionId:oid}/accept", async (string suggestionId, AcceptRequest? r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var user = await FindUserAsync(db, p, ct);
            if (user is null) return Web.Unauthorized("La cuenta ya no existe.");
            var id = user.Id;

            var suggestion = await db.Suggestions.Find(s => s.Id == suggestionId && s.UserId == id).FirstOrDefaultAsync(ct);
            if (suggestion is null) return Results.NotFound();
            if (suggestion.Status != SuggestionStatus.Pending) return Web.Conflict("Esta sugerencia ya fue atendida.");

            var start = r?.Start?.UtcDateTime ?? suggestion.Start;
            var end = r?.End?.UtcDateTime ?? suggestion.End;
            if (end <= start || end - start > MaxBlock) return Web.Bad("El horario del bloque no es válido.");

            var edited = start != suggestion.Start || end != suggestion.End;
            var busy = await CalendarEndpoints.BusyAsync(db, id, start, end, Zones.Find(user.TimeZone), ct);
            if (busy.Count > 0) return Web.Conflict("Ese horario se cruza con otro evento o hábito.");

            var status = edited ? SuggestionStatus.Edited : SuggestionStatus.Accepted;
            if (!await ClaimAsync(db, suggestion, status, ct)) return Web.Conflict("Esta sugerencia ya fue atendida.");

            var ev = new CalendarEvent { UserId = id, Title = suggestion.TaskTitle, Start = start, End = end, Kind = EventKind.Block, TaskId = suggestion.TaskId };
            await db.Events.InsertOneAsync(ev, cancellationToken: ct);
            await RecordAsync(db, status, suggestion.SummarySource, ct);
            return Results.Ok(new CalendarItemDto(ev.Id, ev.Title, ev.Start, ev.End, "block", ev.TaskId));
        });

        suggestionsGroup.MapPost("/{suggestionId:oid}/discard", async (string suggestionId, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var suggestion = await db.Suggestions.Find(s => s.Id == suggestionId && s.UserId == id).FirstOrDefaultAsync(ct);
            if (suggestion is null) return Results.NotFound();
            if (!await ClaimAsync(db, suggestion, SuggestionStatus.Discarded, ct)) return Web.Conflict("Esta sugerencia ya fue atendida.");
            await RecordAsync(db, SuggestionStatus.Discarded, suggestion.SummarySource, ct);
            return Results.NoContent();
        });

        api.MapGet("/metrics/suggestions", async (MongoContext db, CancellationToken ct) =>
        {
            var groups = await db.Metrics.AsQueryable()
                .GroupBy(m => new { m.Action, m.Source })
                .Select(g => new { g.Key.Action, g.Key.Source, Count = g.Count() })
                .ToListAsync(ct);
            return groups.Select(g => new MetricCount(g.Action, g.Source, g.Count));
        }).WithTags("Métricas");
    }

    private static async Task<User?> FindUserAsync(MongoContext db, ClaimsPrincipal p, CancellationToken ct)
    {
        var id = p.Id();
        return await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync(ct);
    }

    /// <summary>Transición atómica: una sugerencia solo puede atenderse una vez.</summary>
    private static async Task<bool> ClaimAsync(MongoContext db, Suggestion s, SuggestionStatus status, CancellationToken ct)
    {
        var result = await db.Suggestions.UpdateOneAsync(
            x => x.Id == s.Id && x.Status == SuggestionStatus.Pending,
            Builders<Suggestion>.Update.Set(x => x.Status, status), cancellationToken: ct);
        return result.ModifiedCount == 1;
    }

    private static Task RecordAsync(MongoContext db, SuggestionStatus action, AiSource source, CancellationToken ct) =>
        db.Metrics.InsertOneAsync(new SuggestionMetric { Action = action, Source = source, Day = DateTime.UtcNow.ToString("yyyy-MM-dd") }, cancellationToken: ct);

    private static PlanDto ToDto(Plan plan, List<Suggestion> suggestions) => new(
        plan.Id, plan.CreatedAt, plan.Summary, plan.SummarySource,
        suggestions.Select(s => new SuggestionDto(s.Id, s.TaskId, s.TaskTitle, s.Start, s.End, s.Quadrant, s.AtRisk)).ToList(),
        plan.Unscheduled.Select(u => new UnscheduledDto(u.TaskId, u.Title, u.RemainingMinutes)).ToList());
}
