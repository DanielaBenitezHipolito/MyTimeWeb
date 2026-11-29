using System.Security.Claims;
using MongoDB.Driver;
using MyTime.Api.Contracts;
using MyTime.Api.Data;
using MyTime.Api.Domain;
using MyTime.Api.Infrastructure;
using MyTime.Api.Planning;

namespace MyTime.Api.Endpoints;

public static class CalendarEndpoints
{
    private const int MaxRangeDays = 62;

    public static async Task<List<Interval>> BusyAsync(
        MongoContext db, string userId, DateTime from, DateTime to, TimeZoneInfo zone, CancellationToken ct, string? ignoreEventId = null)
    {
        var events = await db.Events.Find(e => e.UserId == userId && e.Start < to && e.End > from && e.Id != ignoreEventId).ToListAsync(ct);
        var habits = await db.Habits.Find(h => h.UserId == userId && h.Active).ToListAsync(ct);
        return events.Select(e => new Interval(e.Start, e.End))
            .Concat(habits.SelectMany(h => HabitSchedule.Occurrences(h, from, to, zone)))
            .ToList();
    }

    public static void MapCalendar(this RouteGroupBuilder api)
    {
        var calendar = api.MapGroup("/calendar").WithTags("Calendario");

        calendar.MapGet("/", async (DateTimeOffset from, DateTimeOffset to, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (to <= from || (to - from).TotalDays > MaxRangeDays) return Web.Bad($"El rango debe ser válido y de máximo {MaxRangeDays} días.");

            var id = p.Id();
            var (fromUtc, toUtc) = (from.UtcDateTime, to.UtcDateTime);
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync(ct);
            if (user is null) return Web.Unauthorized("La cuenta ya no existe.");
            var zone = Zones.Find(user.TimeZone);

            var events = await db.Events.Find(e => e.UserId == id && e.Start < toUtc && e.End > fromUtc).ToListAsync(ct);
            var habits = await db.Habits.Find(h => h.UserId == id && h.Active).ToListAsync(ct);

            var items = events
                .Select(e => new CalendarItemDto(e.Id, e.Title, e.Start, e.End, e.Kind == EventKind.Block ? "block" : "event", e.TaskId))
                .Concat(habits.SelectMany(h => HabitSchedule.Occurrences(h, fromUtc, toUtc, zone)
                    .Select(o => new CalendarItemDto(h.Id, h.Title, o.Start, o.End, "habit", null))))
                .OrderBy(i => i.Start);

            return Results.Ok(items);
        });

        calendar.MapPost("/events", async (EventInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var ev = new CalendarEvent { UserId = p.Id(), Title = r.Title.Trim(), Start = r.Start.UtcDateTime, End = r.End.UtcDateTime };
            await db.Events.InsertOneAsync(ev, cancellationToken: ct);
            return Results.Created($"/api/calendar/events/{ev.Id}", new CalendarItemDto(ev.Id, ev.Title, ev.Start, ev.End, "event", null));
        });

        calendar.MapPut("/events/{eventId:oid}", async (string eventId, EventInput r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (Validate(r) is { } problem) return problem;
            var id = p.Id();
            var ev = await db.Events.FindOneAndUpdateAsync(e => e.Id == eventId && e.UserId == id,
                Builders<CalendarEvent>.Update.Set(e => e.Title, r.Title.Trim()).Set(e => e.Start, r.Start.UtcDateTime).Set(e => e.End, r.End.UtcDateTime),
                new FindOneAndUpdateOptions<CalendarEvent> { ReturnDocument = ReturnDocument.After }, ct);
            return ev is null
                ? Results.NotFound()
                : Results.Ok(new CalendarItemDto(ev.Id, ev.Title, ev.Start, ev.End, ev.Kind == EventKind.Block ? "block" : "event", ev.TaskId));
        });

        calendar.MapDelete("/events/{eventId:oid}", async (string eventId, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var result = await db.Events.DeleteOneAsync(e => e.Id == eventId && e.UserId == id, ct);
            return result.DeletedCount == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    private static IResult? Validate(EventInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) return Web.Bad("El título es obligatorio (máximo 200 caracteres).");
        if (r.End <= r.Start) return Web.Bad("La hora de fin debe ser posterior a la de inicio.");
        if (r.End - r.Start > TimeSpan.FromHours(24)) return Web.Bad("Un evento no puede durar más de 24 horas.");
        return null;
    }
}
