namespace FinIzv.Application.Abstractions;

/// <summary>
/// Računa opseg klijenata (tenanta) kojima trenutni korisnik ima pristup.
/// </summary>
public sealed record TenantScope(
    bool HasAllTenants,
    IReadOnlySet<Guid> AllowedTenantIds);

public interface ITenantScopeService
{
    Task<TenantScope> GetScopeAsync(CancellationToken ct = default);
    Task<bool> CanAccessTenantAsync(Guid tenantId, CancellationToken ct = default);
    Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default);
}
