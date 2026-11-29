using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MyTime.Api.Infrastructure;

/// <summary>
/// Documenta la API en OpenAPI y la publica con Swagger UI en /swagger, con el botón
/// "Authorize" para probar los endpoints protegidos con el token JWT.
/// </summary>
public static class OpenApiSetup
{
    private const string Scheme = "Bearer";

    public static IServiceCollection AddMyTimeOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "MyTime API",
                Version = "v1",
                Description = "API REST de MyTime. Para los endpoints de /api, inicia sesión con POST /api/auth/login, " +
                              "copia el token y pégalo en el botón Authorize.",
            };
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[Scheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Token que devuelve /api/auth/login o /api/auth/register.",
            };
            document.Security ??= [];
            document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Scheme, document)] = [] });
            return Task.CompletedTask;
        }));

    public static void UseMyTimeSwagger(this WebApplication app)
    {
        app.MapOpenApi();
        app.UseSwaggerUI(o =>
        {
            o.SwaggerEndpoint("/openapi/v1.json", "MyTime API v1");
            o.RoutePrefix = "swagger";
            o.DocumentTitle = "MyTime API";
        });
    }
}
