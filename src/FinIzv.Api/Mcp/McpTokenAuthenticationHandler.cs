using System.Security.Claims;
using System.Text.Encodings.Web;
using FinIzv.Api.Security;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Infrastructure.Persistence;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FinIzv.Api.Mcp;

/// <summary>
/// Šema prijave ličnim Bearer tokenom za /mcp endpoint (nikada ne prihvata cookie).
/// Pri svakom pozivu računa svježe permisije istom fabrikom claimova kao prijava lozinkom.
/// Nepoznat, istekao i opozvan token daju identičan 401 odgovor.
/// </summary>
public sealed class McpTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db,
    UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpToken";
    private const string GenericFailureMessage = "Neispravan ili istekao MCP token.";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var headerValues))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var authHeader = headerValues.ToString();
        if (!authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var plaintext = authHeader["Bearer ".Length..].Trim();
        if (string.IsNullOrEmpty(plaintext) || !plaintext.StartsWith(McpTokenService.TokenPrefixMarker, StringComparison.Ordinal))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var hash = McpTokenService.ComputeSha256Hex(plaintext);
        var now = DateTimeOffset.UtcNow;

        var token = await db.McpTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash, Context.RequestAborted);

        if (token is null || !token.IsActive(now))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var user = await userManager.FindByIdAsync(token.UserId.ToString());
        if (user is null || !user.IsActive || !user.IsLinkedToProfile || user.MustChangePassword)
            return AuthenticateResult.Fail(GenericFailureMessage);

        if (await userManager.IsLockedOutAsync(user))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var principal = await claimsFactory.CreateAsync(user);
        if (principal.Identity is ClaimsIdentity identity)
        {
            identity.AddClaim(new Claim(HttpCurrentUser.McpTokenIdClaimType, token.Id.ToString()));
            identity.AddClaim(new Claim(HttpCurrentUser.McpTokenNameClaimType, token.Name));
        }

        // Ažuriraj zadnju upotrebu (ne ruši poziv ako paralelni update zakaže)
        try
        {
            token.LastUsedAt = now;
            await db.SaveChangesAsync(Context.RequestAborted);
        }
        catch
        {
            // namjerno zanemareno
        }

        var ticket = new AuthenticationTicket(principal, SchemeName);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers["WWW-Authenticate"] = "Bearer";
        return Task.CompletedTask;
    }
}
