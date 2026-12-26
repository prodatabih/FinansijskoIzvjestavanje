using Microsoft.AspNetCore.Identity;

namespace FinIzv.Domain.Entities;

/// <summary>
/// Korisnički nalog u aplikaciji.
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public bool IsLinkedToProfile { get; set; } = true;
    public int MaxTenantsAllowed { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<UserPermissionOverride> PermissionOverrides { get; set; } = new List<UserPermissionOverride>();
    public ICollection<UserTenantAccess> TenantAccesses { get; set; } = new List<UserTenantAccess>();
    public ICollection<McpToken> McpTokens { get; set; } = new List<McpToken>();
}

/// <summary>
/// Dinamička rola — imenovani skup permisija.
/// </summary>
public sealed class AppRole : IdentityRole<Guid>
{
    public string Description { get; set; } = string.Empty;
    public bool IsSystem { get; set; }

    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

/// <summary>
/// Veza između role i permisije.
/// </summary>
public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public AppRole Role { get; set; } = null!;
    public string Permission { get; set; } = string.Empty;
}

/// <summary>
/// Pojedinačna dodjela ili oduzimanje permisije korisniku. Oduzimanje (IsGrant = false) uvijek pobjeđuje.
/// </summary>
public sealed class UserPermissionOverride
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Permission { get; set; } = string.Empty;
    public bool IsGrant { get; set; }
}
