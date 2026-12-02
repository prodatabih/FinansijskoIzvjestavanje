namespace FinIzv.Domain.Entities;

/// <summary>
/// Lični MCP token korisnika — u bazi se čuva isključivo SHA-256 otisak.
/// </summary>
public sealed class McpToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string TokenPrefix { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>
/// Log svakog poziva MCP alata (retencija 90 dana).
/// </summary>
public sealed class McpCallLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CalledAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid UserId { get; set; }
    public string UserEmail { get; set; } = string.Empty;
    public Guid? McpTokenId { get; set; }
    public string? TokenName { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public int DurationMs { get; set; }
    public int RowCount { get; set; }
    public string Outcome { get; set; } = "ok";
    public string? CorrelationId { get; set; }
}

/// <summary>
/// Revizijski trag svih značajnih izmjena u aplikaciji (uključujući obrazloženje iz ReasonDialog-a).
/// </summary>
public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UserId { get; set; }
    public string? UserEmail { get; set; }
    public Guid? TenantId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? ChangesJson { get; set; }
    public string? CorrelationId { get; set; }
}
