using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MyTime.Api.Contracts;
using MyTime.Api.Domain;

namespace MyTime.Api.Infrastructure;

public sealed class JwtOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "mytime";
    public int ExpiryDays { get; set; } = 7;

    public SymmetricSecurityKey SigningKey => new(Encoding.UTF8.GetBytes(Key));
}

public sealed class TokenService(JwtOptions options)
{
    public string Create(User user) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, user.Id)]),
        Issuer = options.Issuer,
        Audience = options.Issuer,
        Expires = DateTime.UtcNow.AddDays(options.ExpiryDays),
        SigningCredentials = new SigningCredentials(options.SigningKey, SecurityAlgorithms.HmacSha256),
    });
}

/// <summary>Restringe un segmento de ruta a un ObjectId válido; lo demás responde 404.</summary>
public sealed class ObjectIdRouteConstraint : IRouteConstraint
{
    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection) =>
        values.TryGetValue(routeKey, out var value) && ObjectId.TryParse(value?.ToString(), out _);
}

public static class Web
{
    public static string Id(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
        ?? throw new InvalidOperationException("Token sin identificador de usuario.");

    public static IResult Bad(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
    public static IResult Conflict(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status409Conflict);
    public static IResult Unauthorized(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status401Unauthorized);

    public static UserDto ToDto(this User u) => new(u.Id, u.Name, u.Email, u.TimeZone, u.WorkdayStart, u.WorkdayEnd, u.WorkDays, u.FocusMinutes, u.BreakMinutes);
}
