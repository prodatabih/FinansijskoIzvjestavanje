using FinIzv.Application.Abstractions;
using FinIzv.Domain.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Infrastructure.Persistence;

/// <summary>
/// Glavni EF Core kontekst za PostgreSQL sa ASP.NET Core Identity, računovodstvenim jezgrom i RLS podrškom.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, AppRole, Guid>(options), IAppDbContext
{
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<UserTenantAccess> UserTenantAccesses => Set<UserTenantAccess>();
    public DbSet<McpToken> McpTokens => Set<McpToken>();
    public DbSet<McpCallLog> McpCallLogs => Set<McpCallLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    // Faza 1: Računovodstveno jezgro
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<ImportTemplate> ImportTemplates => Set<ImportTemplate>();
    public DbSet<TrialBalanceImport> TrialBalanceImports => Set<TrialBalanceImport>();
    public DbSet<TrialBalanceLine> TrialBalanceLines => Set<TrialBalanceLine>();
    public DbSet<ReportSchema> ReportSchemas => Set<ReportSchema>();
    public DbSet<ReportSchemaLine> ReportSchemaLines => Set<ReportSchemaLine>();
    public DbSet<AccountMapping> AccountMappings => Set<AccountMapping>();
    public DbSet<ReportSnapshot> ReportSnapshots => Set<ReportSnapshot>();

    // Faza 2: Politike, kartice konta i bilješke
    public DbSet<AccountingPolicy> AccountingPolicies => Set<AccountingPolicy>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<FinancialNotesDraft> FinancialNotes => Set<FinancialNotesDraft>();

    // Faza 3: Ad-hoc analitika
    public DbSet<SavedAnalysis> SavedAnalyses => Set<SavedAnalysis>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(e => e.Property(u => u.FullName).HasMaxLength(150).IsRequired());
        builder.Entity<AppRole>(e => e.Property(r => r.Description).HasMaxLength(300));

        builder.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions");
            e.HasKey(rp => new { rp.RoleId, rp.Permission });
            e.Property(rp => rp.Permission).HasMaxLength(100).IsRequired();
            e.HasOne(rp => rp.Role).WithMany(r => r.RolePermissions).HasForeignKey(rp => rp.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserPermissionOverride>(e =>
        {
            e.ToTable("user_permission_overrides");
            e.HasKey(x => x.Id);
            e.Property(x => x.Permission).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.UserId, x.Permission }).IsUnique();
            e.HasOne(x => x.User).WithMany(u => u.PermissionOverrides).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Tenant>(e =>
        {
            e.ToTable("tenants");
            e.HasKey(t => t.Id);
            e.Property(t => t.Code).HasMaxLength(20).IsRequired();
            e.Property(t => t.Name).HasMaxLength(200).IsRequired();
            e.Property(t => t.TaxIdJib).HasMaxLength(16).IsRequired();
            e.Property(t => t.Currency).HasMaxLength(3).IsRequired();
            e.Property(t => t.InternalNotes).HasMaxLength(2000);
            e.HasIndex(t => t.Code).IsUnique();
            e.HasIndex(t => t.TaxIdJib).IsUnique();
        });

        builder.Entity<UserTenantAccess>(e =>
        {
            e.ToTable("user_tenant_accesses");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.TenantId }).IsUnique();
            e.HasOne(x => x.User).WithMany(u => u.TenantAccesses).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Tenant).WithMany(t => t.UserAccesses).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<McpToken>(e =>
        {
            e.ToTable("mcp_tokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.TokenPrefix).HasMaxLength(32).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.RevokedAt });
            e.HasOne(x => x.User).WithMany(u => u.McpTokens).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<McpCallLog>(e =>
        {
            e.ToTable("mcp_calls");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserEmail).HasMaxLength(256).IsRequired();
            e.Property(x => x.TokenName).HasMaxLength(100);
            e.Property(x => x.ToolName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.HasIndex(x => x.CalledAt);
            e.HasIndex(x => new { x.UserId, x.CalledAt });
        });

        builder.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserEmail).HasMaxLength(256);
            e.Property(x => x.EntityType).HasMaxLength(100).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(100).IsRequired();
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.HasIndex(x => x.OccurredAt);
            e.HasIndex(x => new { x.TenantId, x.OccurredAt });
        });

        // ─── Faza 1 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<FiscalPeriod>(e =>
        {
            e.ToTable("fiscal_periods");
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.TenantId, p.Year, p.Month }).IsUnique();
            e.HasOne(p => p.Tenant).WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ImportTemplate>(e =>
        {
            e.ToTable("import_templates");
            e.HasKey(t => t.Id);
            e.Property(t => t.Name).HasMaxLength(120).IsRequired();
            e.Property(t => t.ErpName).HasMaxLength(80).IsRequired();
            e.Property(t => t.Delimiter).HasMaxLength(4).IsRequired();
            e.Property(t => t.DecimalSeparator).HasMaxLength(2).IsRequired();
            e.HasOne(t => t.Tenant).WithMany().HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TrialBalanceImport>(e =>
        {
            e.ToTable("trial_balance_imports");
            e.HasKey(i => i.Id);
            e.Property(i => i.FileName).HasMaxLength(260).IsRequired();
            e.Property(i => i.TotalOpenDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalOpenCredit).HasPrecision(18, 2);
            e.Property(i => i.TotalPeriodDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalPeriodCredit).HasPrecision(18, 2);
            e.Property(i => i.TotalCloseDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalCloseCredit).HasPrecision(18, 2);
            e.HasIndex(i => new { i.TenantId, i.FiscalPeriodId, i.IsActiveVersion });
            e.HasOne(i => i.Tenant).WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.FiscalPeriod).WithMany().HasForeignKey(i => i.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TrialBalanceLine>(e =>
        {
            e.ToTable("trial_balance_lines");
            e.HasKey(l => l.Id);
            e.Property(l => l.AccountCode).HasMaxLength(32).IsRequired();
            e.Property(l => l.AccountName).HasMaxLength(300).IsRequired();
            e.Property(l => l.OpenDebit).HasPrecision(18, 2);
            e.Property(l => l.OpenCredit).HasPrecision(18, 2);
            e.Property(l => l.PeriodDebit).HasPrecision(18, 2);
            e.Property(l => l.PeriodCredit).HasPrecision(18, 2);
            e.Property(l => l.CloseDebit).HasPrecision(18, 2);
            e.Property(l => l.CloseCredit).HasPrecision(18, 2);
            e.HasIndex(l => new { l.ImportId, l.AccountCode });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.AccountCode });
            e.HasOne(l => l.Import).WithMany(i => i.Lines).HasForeignKey(l => l.ImportId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReportSchema>(e =>
        {
            e.ToTable("report_schemas");
            e.HasKey(s => s.Id);
            e.Property(s => s.Code).HasMaxLength(40).IsRequired();
            e.Property(s => s.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(s => s.Code).IsUnique();
        });

        builder.Entity<ReportSchemaLine>(e =>
        {
            e.ToTable("report_schema_lines");
            e.HasKey(l => l.Id);
            e.Property(l => l.AopCode).HasMaxLength(16).IsRequired();
            e.Property(l => l.Label).HasMaxLength(300).IsRequired();
            e.Property(l => l.Section).HasMaxLength(40).IsRequired();
            e.Property(l => l.FormulaExpression).HasMaxLength(300);
            e.HasIndex(l => new { l.SchemaId, l.AopCode }).IsUnique();
            e.HasOne(l => l.Schema).WithMany(s => s.Lines).HasForeignKey(l => l.SchemaId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AccountMapping>(e =>
        {
            e.ToTable("account_mappings");
            e.HasKey(m => m.Id);
            e.Property(m => m.AccountPattern).HasMaxLength(20).IsRequired();
            e.Property(m => m.AiConfidence).HasPrecision(5, 4);
            e.Property(m => m.AiRationale).HasMaxLength(500);
            e.HasIndex(m => new { m.TenantId, m.SchemaId, m.AccountPattern });
            e.HasOne(m => m.Tenant).WithMany().HasForeignKey(m => m.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.Schema).WithMany().HasForeignKey(m => m.SchemaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.SchemaLine).WithMany().HasForeignKey(m => m.SchemaLineId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReportSnapshot>(e =>
        {
            e.ToTable("report_snapshots");
            e.HasKey(s => s.Id);
            e.HasIndex(s => new { s.TenantId, s.FiscalPeriodId, s.StatementType, s.Version }).IsUnique();
            e.HasOne(s => s.Tenant).WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.FiscalPeriod).WithMany().HasForeignKey(s => s.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        // ─── Faza 2 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<AccountingPolicy>(e =>
        {
            e.ToTable("accounting_policies");
            e.HasKey(p => p.Id);
            e.Property(p => p.FileName).HasMaxLength(260);
            e.HasIndex(p => new { p.TenantId, p.FiscalYear, p.Version }).IsUnique();
            e.HasOne(p => p.Tenant).WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger_entries");
            e.HasKey(l => l.Id);
            e.Property(l => l.AccountCode).HasMaxLength(32).IsRequired();
            e.Property(l => l.DocumentNumber).HasMaxLength(80);
            e.Property(l => l.PartnerId).HasMaxLength(64);
            e.Property(l => l.PartnerName).HasMaxLength(200);
            e.Property(l => l.Description).HasMaxLength(500);
            e.Property(l => l.Debit).HasPrecision(18, 2);
            e.Property(l => l.Credit).HasPrecision(18, 2);
            e.Property(l => l.RunningBalance).HasPrecision(18, 2);
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.AccountCode, l.PostingDate });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.PartnerName, l.DueDate });
            e.HasOne(l => l.Tenant).WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.FiscalPeriod).WithMany().HasForeignKey(l => l.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FinancialNotesDraft>(e =>
        {
            e.ToTable("financial_notes");
            e.HasKey(n => n.Id);
            e.HasIndex(n => new { n.TenantId, n.FiscalPeriodId, n.Version }).IsUnique();
            e.HasOne(n => n.Tenant).WithMany().HasForeignKey(n => n.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.FiscalPeriod).WithMany().HasForeignKey(n => n.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        // ─── Faza 3 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<SavedAnalysis>(e =>
        {
            e.ToTable("saved_analyses");
            e.HasKey(a => a.Id);
            e.Property(a => a.Name).HasMaxLength(150).IsRequired();
            e.Property(a => a.Description).HasMaxLength(500);
            e.Property(a => a.ChartType).HasMaxLength(20).IsRequired();
            e.HasIndex(a => new { a.TenantId, a.CreatedAt });
            e.HasOne(a => a.Tenant).WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
