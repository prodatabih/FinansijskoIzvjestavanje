using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Infrastructure.Persistence;

/// <summary>
/// Inicijalni seed konfigurabilnih rola, RLS politika na PostgreSQL-u i razvojnog naloga (bez stvarnih imena ljudi).
/// </summary>
public static class DbSeeder
{
    public const string AdminRoleName = "Glavni računovođa";
    public const string BookkeeperRoleName = "Operativni knjigovođa";
    public const string CfoRoleName = "Direktor / CFO";
    public const string AuditorRoleName = "Eksterni revizor";

    public static async Task SeedAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        RoleManager<AppRole> roleManager,
        bool isDevelopment,
        CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        await EnsurePostgresRlsPoliciesAsync(db, ct);
        await AopSchemaSeeder.SeedAsync(db, ct);

        await EnsureRoleAsync(db, roleManager, AdminRoleName,
            "Puni pristup svim klijentima, ulogama, šemama i revizijskom logu.",
            Permissions.All, ct);

        await EnsureRoleAsync(db, roleManager, BookkeeperRoleName,
            "Operativni rad za dodijeljene klijente (uvoz, politike, mapiranje, nacrti izvještaja).",
            [
                Permissions.TenantsAssignedRead,
                Permissions.PeriodsAssignedRead,
                Permissions.ImportsAssignedRead,
                Permissions.ImportsAssignedWrite,
                Permissions.PoliciesAssignedRead,
                Permissions.PoliciesAssignedWrite,
                Permissions.SchemasAllRead,
                Permissions.MappingsAssignedRead,
                Permissions.MappingsAssignedWrite,
                Permissions.ReportsAssignedRead,
                Permissions.ReportsAssignedGenerate,
                Permissions.ReportsAssignedExport,
                Permissions.AnalyticsAssignedQuery,
                Permissions.AnalyticsAssignedSave,
                Permissions.McpUse
            ], ct);

        await EnsureRoleAsync(db, roleManager, CfoRoleName,
            "Pregled izvještaja i ad-hoc AI analitika isključivo za vlastitu firmu.",
            [
                Permissions.TenantsAssignedRead,
                Permissions.PeriodsAssignedRead,
                Permissions.ReportsAssignedRead,
                Permissions.ReportsAssignedExport,
                Permissions.AnalyticsAssignedQuery,
                Permissions.AnalyticsAssignedSave,
                Permissions.McpUse
            ], ct);

        await EnsureRoleAsync(db, roleManager, AuditorRoleName,
            "Read-only pristup dodijeljenoj firmi, bruto bilansu, karticama i zaključanim izvještajima.",
            [
                Permissions.TenantsAssignedRead,
                Permissions.PeriodsAssignedRead,
                Permissions.ImportsAssignedRead,
                Permissions.PoliciesAssignedRead,
                Permissions.ReportsAssignedRead,
                Permissions.ReportsAssignedExport
            ], ct);

        if (isDevelopment)
        {
            await SeedDevelopmentDataAsync(db, userManager, ct);
        }
    }

    private static async Task EnsureRoleAsync(
        AppDbContext db,
        RoleManager<AppRole> roleManager,
        string name,
        string description,
        IEnumerable<string> permissions,
        CancellationToken ct)
    {
        var role = await roleManager.FindByNameAsync(name);
        if (role is null)
        {
            role = new AppRole
            {
                Name = name,
                Description = description,
                IsSystem = true
            };
            var result = await roleManager.CreateAsync(role);
            if (!result.Succeeded)
                throw new InvalidOperationException($"Kreiranje role {name} nije uspjelo: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        var existing = await db.RolePermissions
            .Where(rp => rp.RoleId == role.Id)
            .Select(rp => rp.Permission)
            .ToHashSetAsync(ct);

        foreach (var perm in permissions.Where(Permissions.Exists))
        {
            if (!existing.Contains(perm))
            {
                db.RolePermissions.Add(new RolePermission { RoleId = role.Id, Permission = perm });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedDevelopmentDataAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        CancellationToken ct)
    {
        const string adminEmail = "admin@servis.local";
        if (await userManager.FindByEmailAsync(adminEmail) is null)
        {
            var admin = new AppUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = "Glavni Računovođa (Razvoj)",
                IsActive = true,
                MustChangePassword = false,
                IsLinkedToProfile = true
            };
            var created = await userManager.CreateAsync(admin, "Admin123!");
            if (created.Succeeded)
                await userManager.AddToRoleAsync(admin, AdminRoleName);
        }

        if (!await db.Tenants.AnyAsync(ct))
        {
            db.Tenants.AddRange(
                new Tenant
                {
                    Code = "DEMO-FBH",
                    Name = "Demo Trgovina d.o.o. Sarajevo",
                    TaxIdJib = "4200000000001",
                    Jurisdiction = Jurisdiction.FBiH,
                    SizeCategory = EntitySizeCategory.Medium,
                    IsVatPayer = true,
                    Currency = "BAM",
                    IsVip = true,
                    IsActive = true,
                    InternalNotes = "Interna napomena servisa (ne ide u MCP chat)."
                },
                new Tenant
                {
                    Code = "DEMO-RS",
                    Name = "Demo Proizvodnja d.o.o. Banja Luka",
                    TaxIdJib = "4400000000002",
                    Jurisdiction = Jurisdiction.RS,
                    SizeCategory = EntitySizeCategory.Small,
                    IsVatPayer = true,
                    Currency = "BAM",
                    IsVip = false,
                    IsActive = true,
                    InternalNotes = "Interna napomena za RS entitet."
                });
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Omogućava PostgreSQL Row-Level Security (RLS) nad tabelom tenants za aplikacijsku ulogu.
    /// U Fazi 1 iste politike se primjenjuju na sve tenant-scoped tabele (bruto bilans, kartice, politike, izvještaje).
    /// </summary>
    private static async Task EnsurePostgresRlsPoliciesAsync(AppDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;

        const string sql = """
            ALTER TABLE tenants ENABLE ROW LEVEL SECURITY;
            ALTER TABLE fiscal_periods ENABLE ROW LEVEL SECURITY;
            ALTER TABLE trial_balance_imports ENABLE ROW LEVEL SECURITY;
            ALTER TABLE trial_balance_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE report_snapshots ENABLE ROW LEVEL SECURITY;
            ALTER TABLE import_templates ENABLE ROW LEVEL SECURITY;
            ALTER TABLE account_mappings ENABLE ROW LEVEL SECURITY;

            DO $$
            DECLARE
                tbl text;
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_policies
                    WHERE schemaname = 'public' AND tablename = 'tenants' AND policyname = 'tenants_rls_isolation'
                ) THEN
                    CREATE POLICY tenants_rls_isolation ON tenants
                        USING (
                            current_setting('app.all_tenants', true) = 'true'
                            OR "Id"::text = ANY (string_to_array(coalesce(current_setting('app.allowed_tenants', true), ''), ','))
                        );
                END IF;

                FOREACH tbl IN ARRAY ARRAY['fiscal_periods', 'trial_balance_imports', 'trial_balance_lines', 'report_snapshots']
                LOOP
                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'public' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON %I USING (current_setting(''app.all_tenants'', true) = ''true'' OR "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;

                FOREACH tbl IN ARRAY ARRAY['import_templates', 'account_mappings']
                LOOP
                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'public' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON %I USING ("TenantId" IS NULL OR current_setting(''app.all_tenants'', true) = ''true'' OR "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;
            END
            $$;
            """;

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
