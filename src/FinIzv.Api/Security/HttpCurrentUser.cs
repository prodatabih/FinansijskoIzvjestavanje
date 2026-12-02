using System.Security.Claims;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Security;

namespace FinIzv.Api.Security;

/// <summary>
/// Čita identitet i permisije iz HttpContext.User (identično za cookie i za McpToken).
/// </summary>
public sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string McpTokenIdClaimType = "mcp_token_id";
    public const string McpTokenNameClaimType = "mcp_token_name";

    private ClaimsPrincipal? User => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var raw = User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? Email => User?.FindFirstValue(ClaimTypes.Email) ?? User?.Identity?.Name;

    public string? FullName => User?.FindFirstValue("full_name");

    public Guid? McpTokenId
    {
        get
        {
            var raw = User?.FindFirstValue(McpTokenIdClaimType);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? McpTokenName => User?.FindFirstValue(McpTokenNameClaimType);

    public string CorrelationId =>
        httpContextAccessor.HttpContext?.Items["CorrelationId"] as string
        ?? httpContextAccessor.HttpContext?.TraceIdentifier
        ?? Guid.NewGuid().ToString("N")[..12];

    public IReadOnlySet<string> Permissions =>
        User?.FindAll(Domain.Security.Permissions.ClaimType)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.Ordinal)
        ?? new HashSet<string>(StringComparer.Ordinal);

    public bool HasPermission(string permission) => Permissions.Contains(permission);

    public bool HasAnyPermission(params string[] permissions) => permissions.Any(Permissions.Contains);
}
