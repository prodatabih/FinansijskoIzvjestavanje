using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Entities;
using FinIzv.Infrastructure.Persistence;

namespace FinIzv.Infrastructure.Services;

public sealed class AuditService(AppDbContext db, ICurrentUser currentUser) : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task LogAsync(
        string entityType,
        string entityId,
        string action,
        Guid? tenantId = null,
        string? reason = null,
        object? changes = null,
        CancellationToken ct = default)
    {
        var entry = new AuditLog
        {
            OccurredAt = DateTimeOffset.UtcNow,
            UserId = currentUser.UserId,
            UserEmail = currentUser.Email,
            TenantId = tenantId,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            ChangesJson = changes is null ? null : JsonSerializer.Serialize(changes, JsonOptions),
            CorrelationId = currentUser.CorrelationId
        };

        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync(ct);
    }
}
