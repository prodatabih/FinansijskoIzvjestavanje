using FinIzv.Application.Abstractions;
using FinIzv.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record AuditLogDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    string? UserEmail,
    Guid? TenantId,
    string EntityType,
    string EntityId,
    string Action,
    string? Reason,
    string? ChangesJson,
    string? CorrelationId);

/// <summary>
/// Pregled revizijskog traga (AuditLogs).
/// </summary>
public sealed class AuditQueryService(IAppDbContext db)
{
    public async Task<IReadOnlyList<AuditLogDto>> ListAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        string? entityType = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var query = db.AuditLogs.AsNoTracking();

        if (from.HasValue)
            query = query.Where(a => a.OccurredAt >= from.Value);
        if (to.HasValue)
            query = query.Where(a => a.OccurredAt <= to.Value);
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var term = entityType.Trim().ToLower();
            query = query.Where(a => a.EntityType.ToLower().Contains(term));
        }

        return await query
            .OrderByDescending(a => a.OccurredAt)
            .Take(clamped)
            .Select(a => new AuditLogDto(
                a.Id, a.OccurredAt, a.UserEmail, a.TenantId,
                a.EntityType, a.EntityId, a.Action, a.Reason,
                a.ChangesJson, a.CorrelationId))
            .ToListAsync(ct);
    }
}

/// <summary>
/// Implementacija računanja dozvoljenog opsega klijenata na osnovu efektivnih permisija i dodijeljenih firmi.
/// </summary>
public sealed class TenantScopeService(IAppDbContext db, ICurrentUser currentUser) : ITenantScopeService
{
    public async Task<TenantScope> GetScopeAsync(CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return new TenantScope(false, new HashSet<Guid>());

        if (currentUser.HasAnyPermission(Permissions.TenantsAllRead, Permissions.TenantsAllWrite))
            return new TenantScope(true, new HashSet<Guid>());

        var userId = currentUser.UserId.Value;
        var ids = await db.UserTenantAccesses
            .AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => a.TenantId)
            .ToListAsync(ct);

        return new TenantScope(false, ids.ToHashSet());
    }

    public async Task<bool> CanAccessTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        return scope.HasAllTenants || scope.AllowedTenantIds.Contains(tenantId);
    }

    public async Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        if (scope.HasAllTenants || currentUser.UserId is null)
            return null;

        var access = await db.UserTenantAccesses.AsNoTracking()
            .FirstOrDefaultAsync(a => a.UserId == currentUser.UserId.Value && a.TenantId == tenantId, ct);

        return access?.AllowedFiscalYear;
    }
}
