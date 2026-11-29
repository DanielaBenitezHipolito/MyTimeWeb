using System.Security.Claims;
using MongoDB.Driver;
using MyTime.Api.Contracts;
using MyTime.Api.Data;
using MyTime.Api.Domain;
using MyTime.Api.Infrastructure;
using MyTime.Api.Planning;

namespace MyTime.Api.Endpoints;

public static class AuthEndpoints
{
    private const int MinPassword = 8;
    private const int MaxPassword = 72; // límite de bcrypt

    public static void MapAuth(this IEndpointRouteBuilder app, RouteGroupBuilder api)
    {
        var auth = app.MapGroup("/api/auth").RequireRateLimiting("auth").WithTags("Auth");

        auth.MapPost("/register", async (RegisterRequest r, MongoContext db, TokenService tokens, CancellationToken ct) =>
        {
            if (!r.AcceptPrivacy) return Web.Bad("Debes aceptar la política de tratamiento de datos.");
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return Web.Bad("Escribe tu nombre.");
            var email = (r.Email ?? "").Trim().ToLowerInvariant();
            if (email.Length is < 3 or > 254 || !email.Contains('@')) return Web.Bad("El correo no es válido.");
            if ((r.Password ?? "").Length is < MinPassword or > MaxPassword)
                return Web.Bad($"La contraseña debe tener entre {MinPassword} y {MaxPassword} caracteres.");

            var now = DateTime.UtcNow;
            var user = new User
            {
                Name = r.Name.Trim(),
                Email = email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password),
                TimeZone = Zones.IsValid(r.TimeZone) ? r.TimeZone! : Zones.Default,
                PrivacyAcceptedAt = now,
                CreatedAt = now,
            };

            try { await db.Users.InsertOneAsync(user, cancellationToken: ct); }
            catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return Web.Conflict("Ya existe una cuenta con ese correo.");
            }

            return Results.Ok(new AuthResponse(tokens.Create(user), user.ToDto()));
        });

        auth.MapPost("/login", async (LoginRequest r, MongoContext db, TokenService tokens, CancellationToken ct) =>
        {
            var email = (r.Email ?? "").Trim().ToLowerInvariant();
            var user = await db.Users.Find(u => u.Email == email).FirstOrDefaultAsync(ct);
            if (user is null || (r.Password ?? "").Length > MaxPassword || !BCrypt.Net.BCrypt.Verify(r.Password, user.PasswordHash))
                return Web.Unauthorized("Correo o contraseña incorrectos.");
            return Results.Ok(new AuthResponse(tokens.Create(user), user.ToDto()));
        });

        var me = api.MapGroup("/me").WithTags("Cuenta");

        me.MapGet("/", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync(ct);
            return user is null ? Web.Unauthorized("La cuenta ya no existe.") : Results.Ok(user.ToDto());
        });

        me.MapPut("/settings", async (SettingsRequest r, ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return Web.Bad("Escribe tu nombre.");
            if (!Zones.IsValid(r.TimeZone)) return Web.Bad("La zona horaria no es válida.");
            if (!Zones.TryParseTime(r.WorkdayStart, out var start) || !Zones.TryParseTime(r.WorkdayEnd, out var end) || end <= start)
                return Web.Bad("El horario de tu jornada no es válido.");
            if (r.WorkDays is { } days && (days.Length == 0 || days.Any(d => d is < 0 or > 6)))
                return Web.Bad("Elige al menos un día de trabajo.");
            if (r.FocusMinutes is < 5 or > 90) return Web.Bad("El pomodoro debe durar entre 5 y 90 minutos.");
            if (r.BreakMinutes is < 1 or > 30) return Web.Bad("El descanso debe durar entre 1 y 30 minutos.");

            var id = p.Id();
            var update = Builders<User>.Update
                .Set(u => u.Name, r.Name.Trim()).Set(u => u.TimeZone, r.TimeZone)
                .Set(u => u.WorkdayStart, r.WorkdayStart).Set(u => u.WorkdayEnd, r.WorkdayEnd);
            if (r.WorkDays is not null) update = update.Set(u => u.WorkDays, r.WorkDays.Distinct().Order().ToArray());
            if (r.FocusMinutes is { } focus) update = update.Set(u => u.FocusMinutes, focus);
            if (r.BreakMinutes is { } rest) update = update.Set(u => u.BreakMinutes, rest);

            var user = await db.Users.FindOneAndUpdateAsync(u => u.Id == id, update,
                new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.After }, ct);
            return user is null ? Web.Unauthorized("La cuenta ya no existe.") : Results.Ok(user.ToDto());
        });

        // Derecho de supresión (Ley 1581 de 2012): las métricas son anónimas y no se vinculan a la cuenta.
        me.MapDelete("/", async (ClaimsPrincipal p, MongoContext db, CancellationToken ct) =>
        {
            var id = p.Id();
            await Task.WhenAll(
                db.Tasks.DeleteManyAsync(x => x.UserId == id, ct),
                db.Events.DeleteManyAsync(x => x.UserId == id, ct),
                db.Habits.DeleteManyAsync(x => x.UserId == id, ct),
                db.Checkins.DeleteManyAsync(x => x.UserId == id, ct),
                db.Goals.DeleteManyAsync(x => x.UserId == id, ct),
                db.Plans.DeleteManyAsync(x => x.UserId == id, ct),
                db.Suggestions.DeleteManyAsync(x => x.UserId == id, ct));
            await db.Users.DeleteOneAsync(x => x.Id == id, ct);
            return Results.NoContent();
        });
    }
}
