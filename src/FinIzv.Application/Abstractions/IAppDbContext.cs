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

    // Faza 1: Računovodstveno jezgro
    DbSet<FiscalPeriod> FiscalPeriods { get; }
    DbSet<ImportTemplate> ImportTemplates { get; }
    DbSet<TrialBalanceImport> TrialBalanceImports { get; }
    DbSet<TrialBalanceLine> TrialBalanceLines { get; }
    DbSet<ReportSchema> ReportSchemas { get; }
    DbSet<ReportSchemaLine> ReportSchemaLines { get; }
    DbSet<AccountMapping> AccountMappings { get; }
    DbSet<ReportSnapshot> ReportSnapshots { get; }

    // Faza 2: Politike, kartice konta i bilješke
    DbSet<AccountingPolicy> AccountingPolicies { get; }
    DbSet<LedgerEntry> LedgerEntries { get; }
    DbSet<FinancialNotesDraft> FinancialNotes { get; }

    // Faza 3: Ad-hoc analitika
    DbSet<SavedAnalysis> SavedAnalyses { get; }

    // Faza 5: BI / Kontroling, budžeti, forecast i dimenzije
    DbSet<ManagementPnlRule> ManagementPnlRules { get; }
    DbSet<AnomalyReview> AnomalyReviews { get; }
    DbSet<KpiThresholdConfig> KpiThresholdConfigs { get; }
    DbSet<BudgetVersion> BudgetVersions { get; }
    DbSet<BudgetLine> BudgetLines { get; }
    DbSet<WhatIfScenario> WhatIfScenarios { get; }
    DbSet<ControllingDimension> ControllingDimensions { get; }
    DbSet<OverheadAllocationRule> OverheadAllocationRules { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
