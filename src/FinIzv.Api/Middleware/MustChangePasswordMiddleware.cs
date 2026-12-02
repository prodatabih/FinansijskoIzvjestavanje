using FinIzv.Domain.Common;
using FinIzv.Infrastructure.Security;

namespace FinIzv.Api.Middleware;

/// <summary>
/// Serverska brana: kad korisnik ima obaveznu promjenu lozinke, jedini dozvoljeni API pozivi su
/// provjera profila, promjena lozinke i odjava.
/// </summary>
public sealed class MustChangePasswordMiddleware(RequestDelegate next)
{
    private static readonly string[] AllowedPaths =
    [
        "/api/v1/auth/me",
        "/api/v1/auth/change-password",
        "/api/v1/auth/logout",
        "/api/v1/health"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && context.User.Identity?.IsAuthenticated == true)
        {
            var mustChange = string.Equals(
                context.User.FindFirst(AppUserClaimsPrincipalFactory.MustChangePasswordClaimType)?.Value,
                "true",
                StringComparison.OrdinalIgnoreCase);

            if (mustChange && !AllowedPaths.Any(p => context.Request.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
            {
                throw DomainException.Forbidden("PASSWORD_CHANGE_REQUIRED",
                    "Prije nastavka rada morate promijeniti lozinku.");
            }
        }

        await next(context);
    }
}
