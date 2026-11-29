using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using MyTime.Api.Ai;
using MyTime.Api.Data;
using MyTime.Api.Endpoints;
using MyTime.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Configura Jwt:Key con al menos 32 caracteres.");

var mongo = builder.Configuration.GetSection("Mongo").Get<MongoOptions>() ?? new MongoOptions();
if (string.IsNullOrWhiteSpace(mongo.ConnectionString))
    throw new InvalidOperationException("Configura Mongo:ConnectionString.");

var azureAi = builder.Configuration.GetSection("AzureAI").Get<AzureAiOptions>() ?? new AzureAiOptions();

builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton(mongo);
builder.Services.AddSingleton<MongoContext>();
builder.Services.AddSingleton<AssistantService>();
if (azureAi.IsComplete)
{
    builder.Services.AddSingleton(azureAi);
    builder.Services.AddSingleton<IAiGateway, AzureFoundryGateway>();
}
else
{
    builder.Services.AddSingleton<IAiGateway, NullAiGateway>();
}

builder.Services.Configure<RouteOptions>(o => o.ConstraintMap.Add("oid", typeof(ObjectIdRouteConstraint)));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddMyTimeOpenApi();

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Render termina TLS en su proxy y añade una única entrada propia.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Issuer,
            IssuerSigningKey = jwt.SigningKey,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // Protege el presupuesto de la API del modelo.
    o.AddPolicy("ai", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst("sub")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await app.Services.GetRequiredService<MongoContext>().EnsureIndexesAsync();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.UseMyTimeSwagger();

app.MapGet("/healthz", async (MongoContext db, AssistantService assistant, CancellationToken ct) =>
{
    await db.PingAsync(ct);
    return Results.Ok(new { status = "ok", ai = assistant.AiEnabled ? "azure-foundry" : "rules" });
});

var api = app.MapGroup("/api").RequireAuthorization();
app.MapAuth(api);
api.MapTasks();
api.MapCalendar();
api.MapHabitsAndGoals();
api.MapAssistant();

// Las rutas de API desconocidas son 404; el resto las resuelve React.
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();
