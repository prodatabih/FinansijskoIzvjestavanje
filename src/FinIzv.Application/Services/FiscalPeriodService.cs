using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record FiscalPeriodDto(
    Guid Id,
    Guid TenantId,
    int Year,
    int Month,
    string Label,
    FiscalPeriodStatus Status,
    DateTimeOffset? LockedAt,
    DateTimeOffset CreatedAt);

public sealed record CreateFiscalPeriodRequest(Guid TenantId, int Year, int Month);
public sealed record UnlockFiscalPeriodRequest(string Reason);

/// <summary>
/// Upravljanje fiskalnim periodima klijenata (otvaranje, zaključavanje i otključavanje uz obavezno obrazloženje).
/// </summary>
public sealed class FiscalPeriodService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    IAuditService audit)
{
    public async Task<IReadOnlyList<FiscalPeriodDto>> ListAsync(Guid tenantId, int? year = null, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);

        var query = db.FiscalPeriods.AsNoTracking().Where(p => p.TenantId == tenantId);
        if (allowedYear.HasValue)
            query = query.Where(p => p.Year == allowedYear.Value);
        if (year.HasValue)
            query = query.Where(p => p.Year == year.Value);

        var items = await query
            .OrderByDescending(p => p.Year)
            .ThenByDescending(p => p.Month)
            .ToListAsync(ct);

        return items.Select(ToDto).ToList();
    }

    public async Task<FiscalPeriodDto> CreateAsync(CreateFiscalPeriodRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (request.Year is < 2000 or > 2100)
            throw DomainException.Validation("PERIOD_YEAR_INVALID", "Fiskalna godina mora biti između 2000 i 2100.");

        if (request.Month is < 0 or > 12)
            throw DomainException.Validation("PERIOD_MONTH_INVALID", "Mjesec mora biti 0 (godišnji period) ili između 1 i 12.");

        var exists = await db.FiscalPeriods.AnyAsync(
            p => p.TenantId == request.TenantId && p.Year == request.Year && p.Month == request.Month, ct);

        if (exists)
            throw DomainException.Conflict("PERIOD_EXISTS", "Odabrani fiskalni period već postoji za ovu firmu.");

        var period = new FiscalPeriod
        {
            TenantId = request.TenantId,
            Year = request.Year,
            Month = request.Month,
            Status = FiscalPeriodStatus.Open,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.FiscalPeriods.Add(period);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Created", period.TenantId,
            changes: new { period.Year, period.Month }, ct: ct);

        return ToDto(period);
    }

    public async Task<FiscalPeriodDto> LockAsync(Guid periodId, CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(period.TenantId, ct))
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            return ToDto(period);

        period.Status = FiscalPeriodStatus.Locked;
        period.LockedByUserId = currentUser.UserId;
        period.LockedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Locked", period.TenantId,
            changes: new { period.DisplayLabel }, ct: ct);

        return ToDto(period);
    }

    public async Task<FiscalPeriodDto> UnlockAsync(Guid periodId, string reason, CancellationToken ct = default)
    {
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length < 5)
            throw DomainException.Validation("UNLOCK_REASON_REQUIRED", "Za otključavanje perioda obavezno je obrazloženje od najmanje 5 znakova.");

        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(period.TenantId, ct))
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Open)
            return ToDto(period);

        period.Status = FiscalPeriodStatus.Open;
        period.LockedByUserId = null;
        period.LockedAt = null;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Unlocked", period.TenantId,
            reason: cleanReason,
            changes: new { period.DisplayLabel }, ct: ct);

        return ToDto(period);
    }

    private static FiscalPeriodDto ToDto(FiscalPeriod p) => new(
        p.Id, p.TenantId, p.Year, p.Month, p.DisplayLabel, p.Status, p.LockedAt, p.CreatedAt);
}
