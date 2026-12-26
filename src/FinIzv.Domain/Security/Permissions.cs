using System.Reflection;

namespace FinIzv.Domain.Security;

/// <summary>
/// Jedini izvor istine za sve permisije u aplikaciji (oblik: oblast.opseg.radnja).
/// Isti nazivi se koriste i u web/src/lib/permissions.ts.
/// </summary>
public static class Permissions
{
    public const string ClaimType = "permission";

    // Klijenti (firme)
    public const string TenantsAssignedRead = "tenants.assigned.read";
    public const string TenantsAssignedWrite = "tenants.assigned.write";
    public const string TenantsAllRead = "tenants.all.read";
    public const string TenantsAllWrite = "tenants.all.write";

    // Fiskalni periodi
    public const string PeriodsAssignedRead = "periods.assigned.read";
    public const string PeriodsAssignedLock = "periods.assigned.lock";
    public const string PeriodsAllUnlock = "periods.all.unlock";

    // Uvoz podataka (bruto bilans, kartice, ERP šabloni)
    public const string ImportsAssignedRead = "imports.assigned.read";
    public const string ImportsAssignedWrite = "imports.assigned.write";
    public const string ImportsAllRead = "imports.all.read";
    public const string ImportsAllWrite = "imports.all.write";

    // Poslovne politike
    public const string PoliciesAssignedRead = "policies.assigned.read";
    public const string PoliciesAssignedWrite = "policies.assigned.write";
    public const string PoliciesAssignedApprove = "policies.assigned.approve";

    // AOP šeme i mapiranje konta
    public const string SchemasAllRead = "schemas.all.read";
    public const string SchemasAllWrite = "schemas.all.write";
    public const string MappingsAssignedRead = "mappings.assigned.read";
    public const string MappingsAssignedWrite = "mappings.assigned.write";
    public const string MappingsAssignedApprove = "mappings.assigned.approve";

    // Finansijski izvještaji
    public const string ReportsAssignedRead = "reports.assigned.read";
    public const string ReportsAssignedGenerate = "reports.assigned.generate";
    public const string ReportsAssignedApprove = "reports.assigned.approve";
    public const string ReportsAssignedExport = "reports.assigned.export";

    // Ad-hoc AI analitika
    public const string AnalyticsAssignedQuery = "analytics.assigned.query";
    public const string AnalyticsAssignedSave = "analytics.assigned.save";

    // BI / Kontroling, budžeti, forecast i dimenzije
    public const string ControllingAssignedRead = "controlling.assigned.read";
    public const string ControllingAssignedWrite = "controlling.assigned.write";
    public const string BudgetsAssignedWrite = "budgets.assigned.write";
    public const string BudgetsAssignedApprove = "budgets.assigned.approve";

    // MCP pristup
    public const string McpUse = "mcp.use";
    public const string McpTokensAllManage = "mcp.tokens.all.manage";

    // Administracija i revizija
    public const string UsersAllManage = "users.all.manage";
    public const string RolesAllManage = "roles.all.manage";
    public const string AuditAllRead = "audit.all.read";

    private static readonly HashSet<string> AllSet = typeof(Permissions)
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string) && f.Name != nameof(ClaimType))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyCollection<string> All => AllSet;

    public static bool Exists(string permission) =>
        !string.IsNullOrWhiteSpace(permission) && AllSet.Contains(permission);
}
