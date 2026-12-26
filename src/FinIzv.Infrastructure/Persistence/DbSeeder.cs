using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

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
    public const string SelfServiceRoleName = "Samostalni korisnik";

    public static async Task SeedAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        RoleManager<AppRole> roleManager,
        bool isDevelopment,
        IConfiguration? configuration = null,
        CancellationToken ct = default)
    {
        await MigrateDatabaseAsync(db, ct);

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
                Permissions.ControllingAssignedRead,
                Permissions.ControllingAssignedWrite,
                Permissions.BudgetsAssignedWrite,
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
                Permissions.ControllingAssignedRead,
                Permissions.ControllingAssignedWrite,
                Permissions.BudgetsAssignedWrite,
                Permissions.BudgetsAssignedApprove,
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
                Permissions.ReportsAssignedExport,
                Permissions.ControllingAssignedRead
            ], ct);

        await EnsureRoleAsync(db, roleManager, SelfServiceRoleName,
            "Samostalni korisnik registrovan putem aplikacije: upravlja isključivo svojim firmama (u okviru dodijeljene kvote, bez brisanja firmi).",
            [
                Permissions.TenantsAssignedRead,
                Permissions.TenantsAssignedWrite,
                Permissions.PeriodsAssignedRead,
                Permissions.PeriodsAssignedLock,
                Permissions.ImportsAssignedRead,
                Permissions.ImportsAssignedWrite,
                Permissions.PoliciesAssignedRead,
                Permissions.PoliciesAssignedWrite,
                Permissions.PoliciesAssignedApprove,
                Permissions.SchemasAllRead,
                Permissions.MappingsAssignedRead,
                Permissions.MappingsAssignedWrite,
                Permissions.MappingsAssignedApprove,
                Permissions.ReportsAssignedRead,
                Permissions.ReportsAssignedGenerate,
                Permissions.ReportsAssignedApprove,
                Permissions.ReportsAssignedExport,
                Permissions.AnalyticsAssignedQuery,
                Permissions.AnalyticsAssignedSave,
                Permissions.ControllingAssignedRead,
                Permissions.ControllingAssignedWrite,
                Permissions.BudgetsAssignedWrite,
                Permissions.BudgetsAssignedApprove,
                Permissions.McpUse
            ], ct);

        if (isDevelopment)
        {
            await SeedDevelopmentDataAsync(userManager);
        }

        await SeedConfiguredAdminAsync(userManager, configuration);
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

        var existing = (await db.RolePermissions
            .Where(rp => rp.RoleId == role.Id)
            .Select(rp => rp.Permission)
            .ToListAsync(ct))
            .ToHashSet();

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
        UserManager<AppUser> userManager)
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
    }

    private static async Task SeedConfiguredAdminAsync(
        UserManager<AppUser> userManager,
        IConfiguration? configuration)
    {
        if (configuration is null)
            return;

        var email = configuration["Seed:AdminEmail"]?.Trim();
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            return;

        if (await userManager.FindByEmailAsync(email) is not null)
            return;

        var fullName = configuration["Seed:AdminFullName"];
        var admin = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = string.IsNullOrWhiteSpace(fullName) ? "Administrator sistema" : fullName.Trim(),
            IsActive = true,
            MustChangePassword = true,
            IsLinkedToProfile = true
        };

        var created = await userManager.CreateAsync(admin, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(
                $"Kreiranje inicijalnog administratora nije uspjelo: {string.Join(", ", created.Errors.Select(e => e.Description))}");
        }

        var roleResult = await userManager.AddToRoleAsync(admin, AdminRoleName);
        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"Dodjela role {AdminRoleName} inicijalnom administratoru nije uspjela: {string.Join(", ", roleResult.Errors.Select(e => e.Description))}");
        }
    }

    private static async Task MigrateDatabaseAsync(AppDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
        {
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        await EnsurePostgresDatabaseExistsAsync(db, ct);

        // Siguran prelazak ako je razvojna baza ranije kreirana preko EnsureCreated bez __EFMigrationsHistory
        const string baselineSql = """
            DO $$
            BEGIN
                IF to_regclass('public.tenants') IS NOT NULL
                   AND to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
                    CREATE TABLE "__EFMigrationsHistory" (
                        "MigrationId" character varying(150) NOT NULL,
                        "ProductVersion" character varying(32) NOT NULL,
                        CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
                    );
                    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                    VALUES ('20261203124551_InitialCreate', '10.0.15')
                    ON CONFLICT DO NOTHING;
                END IF;
            END
            $$;
            """;

        await db.Database.ExecuteSqlRawAsync(baselineSql, ct);
        await db.Database.MigrateAsync(ct);
    }

    /// <summary>
    /// Automatski kreira PostgreSQL bazu iz DefaultConnection stringa ako još ne postoji
    /// (povezuje se na sistemsku bazu 'postgres' istim korisnikom i lozinkom).
    /// </summary>
    private static async Task EnsurePostgresDatabaseExistsAsync(AppDbContext db, CancellationToken ct)
    {
        var connStr = db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
            return;

        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connStr);
        var targetDb = builder.Database;
        if (string.IsNullOrWhiteSpace(targetDb) || string.Equals(targetDb, "postgres", StringComparison.OrdinalIgnoreCase))
            return;

        // Provjeri sigurnost naziva baze prije CREATE DATABASE
        if (!targetDb.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            return;

        builder.Database = "postgres";
        builder.Pooling = false;

        try
        {
            await using var adminConn = new Npgsql.NpgsqlConnection(builder.ConnectionString);
            await adminConn.OpenAsync(ct);

            await using var checkCmd = adminConn.CreateCommand();
            checkCmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name;";
            checkCmd.Parameters.AddWithValue("name", targetDb);
            var exists = await checkCmd.ExecuteScalarAsync(ct);

            if (exists is null)
            {
                try
                {
                    await using var createCmd = adminConn.CreateCommand();
                    createCmd.CommandText = $"CREATE DATABASE \"{targetDb}\";";
                    await createCmd.ExecuteNonQueryAsync(ct);
                }
                catch (Npgsql.PostgresException ex) when (ex.SqlState == "42501")
                {
                    throw new InvalidOperationException(
                        $"Aplikacija je pokušala automatski kreirati bazu '{targetDb}', ali PostgreSQL korisnik '{builder.Username}' nema pravo CREATEDB. " +
                        $"Upišite administratorski PostgreSQL nalog (npr. Username=postgres) u appsettings.json da bi aplikacija sama kreirala bazu.",
                        ex);
                }
            }
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == "42501")
        {
            // Ako korisnik ne može pristupiti ni sistemskoj bazi 'postgres', nastavi prema MigrateAsync (radi ako baza već postoji)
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
            ALTER TABLE accounting_policies ENABLE ROW LEVEL SECURITY;
            ALTER TABLE ledger_entries ENABLE ROW LEVEL SECURITY;
            ALTER TABLE financial_notes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE saved_analyses ENABLE ROW LEVEL SECURITY;
            ALTER TABLE management_pnl_rules ENABLE ROW LEVEL SECURITY;
            ALTER TABLE anomaly_reviews ENABLE ROW LEVEL SECURITY;
            ALTER TABLE kpi_threshold_configs ENABLE ROW LEVEL SECURITY;
            ALTER TABLE budget_versions ENABLE ROW LEVEL SECURITY;
            ALTER TABLE budget_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE what_if_scenarios ENABLE ROW LEVEL SECURITY;
            ALTER TABLE controlling_dimensions ENABLE ROW LEVEL SECURITY;
            ALTER TABLE overhead_allocation_rules ENABLE ROW LEVEL SECURITY;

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

                FOREACH tbl IN ARRAY ARRAY[
                    'fiscal_periods', 'trial_balance_imports', 'trial_balance_lines', 'report_snapshots',
                    'accounting_policies', 'ledger_entries', 'financial_notes', 'saved_analyses',
                    'management_pnl_rules', 'anomaly_reviews', 'kpi_threshold_configs', 'budget_versions',
                    'budget_lines', 'what_if_scenarios', 'controlling_dimensions', 'overhead_allocation_rules'
                ]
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
