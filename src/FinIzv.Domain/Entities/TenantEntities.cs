namespace FinIzv.Domain.Entities;

public enum Jurisdiction
{
    FBiH = 1,
    RS = 2,
    BrckoDistrikt = 3
}

public enum EntitySizeCategory
{
    Micro = 1,
    Small = 2,
    Medium = 3,
    Large = 4
}

public enum TenantAccessLevel
{
    ReadOnly = 1,
    Full = 2
}

/// <summary>
/// Klijent računovodstvenog servisa (tenant).
/// </summary>
public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string TaxIdJib { get; set; } = string.Empty;
    public Jurisdiction Jurisdiction { get; set; } = Jurisdiction.FBiH;
    public EntitySizeCategory SizeCategory { get; set; } = EntitySizeCategory.Small;
    public bool IsVatPayer { get; set; } = true;
    public string Currency { get; set; } = "BAM";
    public bool IsVip { get; set; }
    public bool IsActive { get; set; } = true;
    public string? InternalNotes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<UserTenantAccess> UserAccesses { get; set; } = new List<UserTenantAccess>();
}

/// <summary>
/// Dodjela pristupa korisnika konkretnoj firmi (uz opciono ograničenje na fiskalnu godinu za revizora).
/// </summary>
public sealed class UserTenantAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public TenantAccessLevel AccessLevel { get; set; } = TenantAccessLevel.Full;
    public int? AllowedFiscalYear { get; set; }
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;
}
