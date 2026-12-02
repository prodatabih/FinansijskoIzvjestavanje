namespace FinIzv.Application.Abstractions;

/// <summary>
/// Kontekst trenutno prijavljenog korisnika (jednako za cookie i za MCP Bearer token).
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? Email { get; }
    string? FullName { get; }
    Guid? McpTokenId { get; }
    string? McpTokenName { get; }
    string CorrelationId { get; }
    IReadOnlySet<string> Permissions { get; }

    bool HasPermission(string permission);
    bool HasAnyPermission(params string[] permissions);
}
