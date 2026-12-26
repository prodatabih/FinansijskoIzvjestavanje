using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record TenantDto(
    Guid Id,
    string Code,
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    bool IsVatPayer,
    string Currency,
    bool IsVip,
    bool IsActive,
    [property: NotForChat] string? InternalNotes,
    DateTimeOffset CreatedAt);

public sealed record CreateTenantRequest(
    string Code,
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    bool IsVatPayer,
    string Currency,
    bool IsVip,
    string? InternalNotes);

public sealed record UpdateTenantRequest(
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    bool IsVatPayer,
    string Currency,
    bool IsVip,
    bool IsActive,
    string? InternalNotes);

/// <summary>
/// Jedinstveni servis za upravljanje firmama (klijentima). Koriste ga i REST kontroler i MCP alati.
/// </summary>
public sealed class TenantService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    IAuditService audit)
{
    public async Task<IReadOnlyList<TenantDto>> ListAsync(string? search = null, bool includeInactive = false, CancellationToken ct = default)
    {
        var scope = await tenantScope.GetScopeAsync(ct);

        IQueryable<Tenant> query = db.Tenants.AsNoTracking();

        if (!scope.HasAllTenants)
        {
            var ids = scope.AllowedTenantIds.ToList();
            query = query.Where(t => ids.Contains(t.Id));
        }

        if (!includeInactive)
            query = query.Where(t => t.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t =>
                t.Name.ToLower().Contains(term) ||
                t.Code.ToLower().Contains(term) ||
                t.TaxIdJib.ToLower().Contains(term));
        }

        return await query
            .OrderBy(t => t.Name)
            .Select(t => ToDto(t))
            .ToListAsync(ct);
    }

    public async Task<TenantDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        // Tuđi zapis bez prava vraća isti 404 odgovor kao nepostojeći da se ne otkrije šta postoji
        if (!await tenantScope.CanAccessTenantAsync(id, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        return ToDto(tenant);
    }

    public async Task<TenantDto> CreateAsync(CreateTenantRequest request, CancellationToken ct = default)
    {
        ValidateTenantFields(request.Code, request.Name, request.TaxIdJib, request.Currency);

        var isAllAdmin = currentUser.HasPermission(Permissions.TenantsAllWrite);
        if (!isAllAdmin)
        {
            var userId = currentUser.UserId ?? throw DomainException.Forbidden();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
                ?? throw DomainException.Forbidden();
            var currentCount = await db.UserTenantAccesses.AsNoTracking().CountAsync(a => a.UserId == userId, ct);
            if (currentCount >= user.MaxTenantsAllowed)
                throw DomainException.Forbidden("TENANT_LIMIT_REACHED",
                    $"Dosegnut je maksimalan broj firmi ({user.MaxTenantsAllowed}) koje možete otvoriti. Obratite se administratoru za povećanje limita.");
        }

        var normalizedCode = request.Code.Trim().ToUpperInvariant();
        var normalizedJib = request.TaxIdJib.Trim();

        if (await db.Tenants.AnyAsync(t => t.Code == normalizedCode, ct))
            throw DomainException.Conflict("TENANT_CODE_EXISTS", "Šifra firme već postoji — izaberite drugu.");

        if (await db.Tenants.AnyAsync(t => t.TaxIdJib == normalizedJib, ct))
            throw DomainException.Conflict("TENANT_JIB_EXISTS", "JIB već postoji u registru firmi.");

        var tenant = new Tenant
        {
            Code = normalizedCode,
            Name = request.Name.Trim(),
            TaxIdJib = normalizedJib,
            Jurisdiction = request.Jurisdiction,
            SizeCategory = request.SizeCategory,
            IsVatPayer = request.IsVatPayer,
            Currency = request.Currency.Trim().ToUpperInvariant(),
            IsVip = isAllAdmin && request.IsVip,
            IsActive = true,
            InternalNotes = string.IsNullOrWhiteSpace(request.InternalNotes) ? null : request.InternalNotes.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Tenants.Add(tenant);

        if (!isAllAdmin && currentUser.UserId.HasValue)
        {
            db.UserTenantAccesses.Add(new UserTenantAccess
            {
                UserId = currentUser.UserId.Value,
                TenantId = tenant.Id,
                AccessLevel = TenantAccessLevel.Full,
                AssignedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("Tenant", tenant.Id.ToString(), "Created", tenant.Id,
            changes: new { tenant.Code, tenant.Name, tenant.TaxIdJib, tenant.Jurisdiction, tenant.IsVip }, ct: ct);

        return ToDto(tenant);
    }

    public async Task<TenantDto> UpdateAsync(Guid id, UpdateTenantRequest request, CancellationToken ct = default)
    {
        ValidateTenantFields("VALID", request.Name, request.TaxIdJib, request.Currency);

        if (!await tenantScope.CanAccessTenantAsync(id, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var normalizedJib = request.TaxIdJib.Trim();
        if (await db.Tenants.AnyAsync(t => t.Id != id && t.TaxIdJib == normalizedJib, ct))
            throw DomainException.Conflict("TENANT_JIB_EXISTS", "JIB već pripada drugoj firmi.");

        var isAllAdmin = currentUser.HasPermission(Permissions.TenantsAllWrite);

        tenant.Name = request.Name.Trim();
        tenant.TaxIdJib = normalizedJib;
        tenant.Jurisdiction = request.Jurisdiction;
        tenant.SizeCategory = request.SizeCategory;
        tenant.IsVatPayer = request.IsVatPayer;
        tenant.Currency = request.Currency.Trim().ToUpperInvariant();
        if (isAllAdmin)
        {
            tenant.IsVip = request.IsVip;
            tenant.IsActive = request.IsActive;
        }
        tenant.InternalNotes = string.IsNullOrWhiteSpace(request.InternalNotes) ? null : request.InternalNotes.Trim();

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("Tenant", tenant.Id.ToString(), "Updated", tenant.Id,
            changes: new { tenant.Name, tenant.TaxIdJib, tenant.Jurisdiction, tenant.IsVip, tenant.IsActive }, ct: ct);

        return ToDto(tenant);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(Permissions.TenantsAllWrite))
            throw DomainException.Forbidden();

        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        db.Tenants.Remove(tenant);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("Tenant", id.ToString(), "Deleted", id,
            changes: new { tenant.Code, tenant.Name }, ct: ct);

        return true;
    }

    private static void ValidateTenantFields(string code, string name, string jib, string currency)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
            throw DomainException.Validation("TENANT_CODE_INVALID", "Šifra firme je obavezna i može imati najviše 20 znakova.");

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
            throw DomainException.Validation("TENANT_NAME_INVALID", "Naziv firme je obavezan i može imati najviše 200 znakova.");

        var cleanJib = jib?.Trim() ?? string.Empty;
        if (cleanJib.Length is < 8 or > 16 || !cleanJib.All(char.IsDigit))
            throw DomainException.Validation("TENANT_JIB_INVALID", "JIB mora sadržavati između 8 i 16 cifara.");

        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3)
            throw DomainException.Validation("TENANT_CURRENCY_INVALID", "Valuta mora biti troslovna ISO oznaka (npr. BAM ili EUR).");
    }

    private static TenantDto ToDto(Tenant t) => new(
        t.Id, t.Code, t.Name, t.TaxIdJib, t.Jurisdiction,
        t.SizeCategory, t.IsVatPayer, t.Currency, t.IsVip, t.IsActive,
        t.InternalNotes, t.CreatedAt);
}
