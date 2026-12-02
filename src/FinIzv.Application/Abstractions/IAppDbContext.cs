using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Abstractions;

/// <summary>
/// Apstrakcija konteksta baze podataka za aplikacijski sloj.
/// </summary>
public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<AppRole> Roles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserPermissionOverride> UserPermissionOverrides { get; }
    DbSet<Tenant> Tenants { get; }
    DbSet<UserTenantAccess> UserTenantAccesses { get; }
    DbSet<McpToken> McpTokens { get; }
    DbSet<McpCallLog> McpCallLogs { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
