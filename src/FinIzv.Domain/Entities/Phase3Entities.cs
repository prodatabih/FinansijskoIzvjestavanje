namespace FinIzv.Domain.Entities;

/// <summary>
/// Sačuvani ad-hoc analitički upit (šablon izvještaja za ponovnu mjesečnu upotrebu).
/// </summary>
public sealed class SavedAnalysis
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string NaturalLanguagePrompt { get; set; } = string.Empty;
    public string QueryDslJson { get; set; } = "{}";
    public string ChartType { get; set; } = "table"; // "table" | "bar"
    public Guid CreatedByUserId { get; set; }
    public bool IsSharedWithTenant { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
