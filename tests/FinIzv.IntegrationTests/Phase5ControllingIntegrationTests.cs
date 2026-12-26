using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinIzv.IntegrationTests;

/// <summary>
/// End-to-end PostgreSQL integracioni test Faze 5 (5A + 5B + 5C + 5D):
/// Upravljački P&amp;L (Period/MoM/YTD), Cost Waterfall, Drill-down, Rolling Anomalije + Review,
/// Executive KPI semafori + pragovi, Obrtni kapital CCC, Board Pack PDF/XLSX,
/// Budžeti + Plan vs. Ostvarenje + Rolling Forecast + What-If scenariji,
/// Profitni centri + Overhead alokacija.
/// </summary>
public sealed class Phase5ControllingIntegrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _dbName = null!;
    private HttpClient _adminClient = null!;
    private Guid _tenantId;
    private Guid _period2025Id;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task InitializeAsync()
    {
        _dbName = $"finizv_p5_{Guid.NewGuid():N}"[..26];
        var adminConn = "Host=localhost;Port=5432;Database=postgres;Username=finizv_admin;Password=finizv_dev_password";

        await using (var conn = new Npgsql.NpgsqlConnection(adminConn))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{_dbName}\";";
            await cmd.ExecuteNonQueryAsync();
        }

        var testConn = $"Host=localhost;Port=5432;Database={_dbName};Username=finizv_admin;Password=finizv_dev_password";

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = testConn,
                    ["Database:AutoSeed"] = "true"
                });
            });
        });

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var admin = new AppUser
            {
                UserName = "p5admin@test.local",
                Email = "p5admin@test.local",
                EmailConfirmed = true,
                FullName = "P5 Test Admin",
                IsActive = true,
                MustChangePassword = false,
                IsLinkedToProfile = true
            };
            await userManager.CreateAsync(admin, "Admin123!");
            await userManager.AddToRoleAsync(admin, DbSeeder.AdminRoleName);
        }

        _adminClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var loginResp = await _adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = "p5admin@test.local", password = "Admin123!" });
        loginResp.EnsureSuccessStatusCode();

        // Kreiraj firmu, godišnji period 2025, uravnotežen bruto bilans i mjesečnu glavnu knjigu sa dimenzijama
        var tenantResp = await _adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = "CTRL1",
            name = "Kontroling Test d.o.o.",
            taxIdJib = "4209998887776",
            jurisdiction = "FBiH",
            currency = "BAM"
        });
        tenantResp.EnsureSuccessStatusCode();
        var tenant = await tenantResp.Content.ReadFromJsonAsync<TenantDto>(JsonOpts);
        _tenantId = tenant!.Id;

        var periodResp = await _adminClient.PostAsJsonAsync("/api/v1/periods", new { tenantId = _tenantId, year = 2025, month = 0 });
        periodResp.EnsureSuccessStatusCode();
        var period = await periodResp.Content.ReadFromJsonAsync<FiscalPeriodDto>(JsonOpts);
        _period2025Id = period!.Id;

        // Uravnotežen bruto bilans 2025 (Aktiva = 200.000, Pasiva + rezultat = 200.000)
        var tbRows = new List<ParsedTrialBalanceRow>
        {
            new("0220", "Oprema", 0, 0, 0, 0, 80000m, 0m),
            new("1320", "Roba u skladištu", 0, 0, 0, 0, 30000m, 0m),
            new("2000", "Žiro račun", 0, 0, 0, 0, 50000m, 0m),
            new("2110", "Kupci u zemlji", 0, 0, 0, 0, 40000m, 0m),
            new("3000", "Osnovni kapital", 0, 0, 0, 0, 0m, 100000m),
            new("4140", "Dugoročni krediti", 0, 0, 0, 0, 0m, 40000m),
            new("4320", "Dobavljači u zemlji", 0, 0, 0, 0, 0m, 25000m),
            new("6010", "Prihodi od prodaje", 0, 0, 0, 0, 0m, 120000m),
            new("5010", "Nabavna vrijednost robe", 0, 0, 0, 0, 45000m, 0m),
            new("5200", "Plate zaposlenih", 0, 0, 0, 0, 25000m, 0m),
            new("5350", "Troškovi marketinga", 0, 0, 0, 0, 8000m, 0m),
            new("5400", "Amortizacija", 0, 0, 0, 0, 5000m, 0m),
            new("7210", "Porez na dobit", 0, 0, 0, 0, 2000m, 0m)
        };
        var tbResp = await _adminClient.PostAsJsonAsync("/api/v1/trial-balance/rows", new
        {
            tenantId = _tenantId,
            fiscalPeriodId = _period2025Id,
            fileName = "tb_2025.xlsx",
            importMode = "Cumulative",
            rows = tbRows
        });
        tbResp.EnsureSuccessStatusCode();

        // Glavna knjiga za Jan, Feb, Mar 2025 sa profitnim i troškovnim centrima
        var glRows = new List<ParsedLedgerRow>
        {
            new("6010", new DateOnly(2025, 1, 15), null, null, "RN-1", null, "Kupac A", "Prodaja Jan PC-1", 0m, 30000m, -30000m, null, "PC-1", "PRJ-1"),
            new("6010", new DateOnly(2025, 1, 20), null, null, "RN-2", null, "Kupac B", "Prodaja Jan PC-2", 0m, 10000m, -10000m, null, "PC-2", null),
            new("5010", new DateOnly(2025, 1, 25), null, null, "UL-1", null, "Dobavljač 1", "COGS Jan PC-1", 15000m, 0m, 15000m, null, "PC-1", null),
            new("5200", new DateOnly(2025, 1, 31), null, null, "PL-1", null, null, "Plate uprava Jan", 6000m, 0m, 6000m, "MT-UPR", "MT-UPR", null),
            new("5350", new DateOnly(2025, 1, 28), null, null, "MK-1", null, "Agencija X", "Marketing Jan", 1000m, 0m, 1000m, null, "PC-1", null),

            new("6010", new DateOnly(2025, 2, 15), null, null, "RN-3", null, "Kupac A", "Prodaja Feb PC-1", 0m, 35000m, -35000m, null, "PC-1", null),
            new("5350", new DateOnly(2025, 2, 20), null, null, "MK-2", null, "Agencija X", "Marketing Feb", 1200m, 0m, 1200m, null, "PC-1", null),

            new("6010", new DateOnly(2025, 3, 15), null, null, "RN-4", null, "Kupac A", "Prodaja Mar PC-1", 0m, 45000m, -45000m, null, "PC-1", null),
            new("5350", new DateOnly(2025, 3, 25), null, null, "MK-3", null, "Agencija X", "Marketing Mar skok", 5800m, 0m, 5800m, null, "PC-1", null)
        };
        var glResp = await _adminClient.PostAsJsonAsync("/api/v1/ledger/rows", new
        {
            tenantId = _tenantId,
            fiscalPeriodId = _period2025Id,
            fileName = "gl_2025.xlsx",
            replaceExisting = true,
            rows = glRows
        });
        glResp.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        _adminClient.Dispose();
        await _factory.DisposeAsync();

        var adminConn = "Host=localhost;Port=5432;Database=postgres;Username=finizv_admin;Password=finizv_dev_password";
        await using var conn = new Npgsql.NpgsqlConnection(adminConn);
        await conn.OpenAsync();
        await using (var cmd1 = conn.CreateCommand())
        {
            cmd1.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_dbName}' AND pid <> pg_backend_pid();";
            await cmd1.ExecuteNonQueryAsync();
        }
        await using (var cmd2 = conn.CreateCommand())
        {
            cmd2.CommandText = $"DROP DATABASE IF EXISTS \"{_dbName}\";";
            await cmd2.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task EndToEnd_Phase5A_5B_5C_5D_Controlling_Pipeline_Works()
    {
        // ─── 5A: Upravljački P&L, Cost Waterfall, Drill-down, Rolling anomalije ───
        var pnl = await _adminClient.GetFromJsonAsync<ManagementPnlResultDto>(
            $"/api/v1/controlling/management-pnl?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}&mode=Period", JsonOpts);
        Assert.NotNull(pnl);
        Assert.Equal(120000m, pnl!.Revenue);
        Assert.Equal(75000m, pnl.GrossProfit);
        Assert.Equal(42000m, pnl.Ebitda);
        Assert.Equal(37000m, pnl.Ebit);
        Assert.Equal(35000m, pnl.NetProfit);

        var waterfall = await _adminClient.GetFromJsonAsync<CostWaterfallResultDto>(
            $"/api/v1/controlling/cost-waterfall?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}", JsonOpts);
        Assert.NotNull(waterfall);
        Assert.NotEmpty(waterfall!.Steps);

        var dd = await _adminClient.GetFromJsonAsync<DrillDownResultDto>(
            $"/api/v1/controlling/drilldown?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}&pnlCategory=OPEX_MARKETING", JsonOpts);
        Assert.NotNull(dd);
        Assert.Equal(3, dd!.TotalCount);
        Assert.Equal(5800m, dd.Entries[0].Debit); // sortirano od najvećeg

        var anomalies = await _adminClient.GetFromJsonAsync<List<EnhancedAnomalyDto>>(
            $"/api/v1/controlling/anomalies?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}&thresholdPct=20", JsonOpts);
        Assert.NotNull(anomalies);
        Assert.Contains(anomalies!, a => a.AccountCode == "5350");

        var revResp = await _adminClient.PostAsJsonAsync("/api/v1/controlling/anomalies/review", new
        {
            tenantId = _tenantId,
            fiscalPeriodId = _period2025Id,
            anomalyKey = "ROLLING_DEV:5350",
            status = "Reviewed",
            comment = "Sezonska kampanja u martu — odobreno."
        });
        revResp.EnsureSuccessStatusCode();

        // ─── 5B: Executive KPI semafori, Obrtni kapital CCC, Board Pack PDF & XLSX ───
        var kpis = await _adminClient.GetFromJsonAsync<ExecutiveKpiDashboardDto>(
            $"/api/v1/controlling/executive-kpis?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}", JsonOpts);
        Assert.NotNull(kpis);
        Assert.Contains(kpis!.Cards, c => c.Key == "current_ratio" && c.TrafficLight == "good");
        Assert.Contains(kpis.Cards, c => c.Key == "quick_ratio");
        Assert.Contains(kpis.Cards, c => c.Key == "net_debt_to_ebitda");
        Assert.Contains(kpis.Cards, c => c.Key == "roe");

        var wc = await _adminClient.GetFromJsonAsync<WorkingCapitalDto>(
            $"/api/v1/controlling/working-capital?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}", JsonOpts);
        Assert.NotNull(wc);
        Assert.True(wc!.DsoDays > 0m);
        Assert.True(wc.DioDays > 0m);
        Assert.True(wc.DpoDays > 0m);
        Assert.NotNull(wc.CccDays);

        var pdfBytes = await _adminClient.GetByteArrayAsync(
            $"/api/v1/controlling/board-pack/pdf?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}");
        Assert.True(pdfBytes.Length > 1000);
        Assert.Equal((byte)'%', pdfBytes[0]);
        Assert.Equal((byte)'P', pdfBytes[1]);

        var xlsxBytes = await _adminClient.GetByteArrayAsync(
            $"/api/v1/controlling/board-pack/xlsx?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}");
        Assert.True(xlsxBytes.Length > 1000);
        Assert.Equal((byte)'P', xlsxBytes[0]);
        Assert.Equal((byte)'K', xlsxBytes[1]);

        // ─── 5C: Budžet, Plan vs. Ostvarenje, Rolling Forecast, What-If ───
        var budCreateResp = await _adminClient.PostAsJsonAsync("/api/v1/budgets", new
        {
            tenantId = _tenantId,
            fiscalYear = 2025,
            name = "Plan 2025",
            versionType = "Budget"
        });
        Assert.Equal(HttpStatusCode.Created, budCreateResp.StatusCode);
        var bud = await budCreateResp.Content.ReadFromJsonAsync<BudgetVersionDetailDto>(JsonOpts);

        var linesResp = await _adminClient.PutAsJsonAsync($"/api/v1/budgets/{bud!.Id}/lines", new
        {
            budgetVersionId = bud.Id,
            replaceAll = true,
            lines = new object[]
            {
                new { targetType = "PnlCategory", targetCode = "REVENUE", targetLabel = "Prihodi", annualAmount = 360000m },
                new { targetType = "PnlCategory", targetCode = "COGS", targetLabel = "COGS", annualAmount = 144000m },
                new { targetType = "AccountPrefix", targetCode = "535", targetLabel = "Marketing", annualAmount = 24000m }
            }
        });
        linesResp.EnsureSuccessStatusCode();

        var variance = await _adminClient.GetFromJsonAsync<VarianceAnalysisDto>(
            $"/api/v1/budgets/variance?tenantId={_tenantId}&fiscalYear=2025&budgetVersionId={bud.Id}&scope=YTD&month=3", JsonOpts);
        Assert.NotNull(variance);
        Assert.Equal(120000m, variance!.ActualRevenue); // 40k Jan + 35k Feb + 45k Mar iz GL
        Assert.Equal(90000m, variance.BudgetRevenue);   // 3/12 od 360k

        var reforecast = await _adminClient.GetFromJsonAsync<RollingForecastDto>(
            $"/api/v1/budgets/reforecast?tenantId={_tenantId}&fiscalYear=2025&actualThroughMonth=3&budgetVersionId={bud.Id}", JsonOpts);
        Assert.NotNull(reforecast);
        Assert.Equal(120000m, reforecast!.YtdActualRevenue);
        Assert.Equal(270000m, reforecast.RemainingForecastRevenue); // 9/12 od 360k
        Assert.Equal(390000m, reforecast.FullYearReforecastRevenue);

        var whatIf = await _adminClient.GetFromJsonAsync<WhatIfSimulationResultDto>(
            $"/api/v1/budgets/what-if/simulate?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}&revenueDeltaPct=-10&payrollDeltaPct=5", JsonOpts);
        Assert.NotNull(whatIf);
        Assert.Equal(108000m, whatIf!.SimulatedRevenue);

        var saveScenResp = await _adminClient.PostAsJsonAsync("/api/v1/budgets/what-if/scenarios", new
        {
            tenantId = _tenantId,
            fiscalPeriodId = _period2025Id,
            name = "Stresni scenario",
            description = "Pad prihoda 10%, rast plata 5%",
            parameters = new WhatIfParametersDto(RevenueDeltaPct: -10m, PayrollDeltaPct: 5m)
        });
        Assert.Equal(HttpStatusCode.Created, saveScenResp.StatusCode);

        // ─── 5D: Profitni centri & Alokacija zajedničkih troškova ───
        (await _adminClient.PostAsJsonAsync("/api/v1/controlling/dimensions", new
        {
            tenantId = _tenantId, dimensionType = "ProfitCenter", code = "PC-1", name = "Poslovnica 1", headcount = 10m
        })).EnsureSuccessStatusCode();
        (await _adminClient.PostAsJsonAsync("/api/v1/controlling/dimensions", new
        {
            tenantId = _tenantId, dimensionType = "ProfitCenter", code = "PC-2", name = "Poslovnica 2", headcount = 5m
        })).EnsureSuccessStatusCode();
        (await _adminClient.PostAsJsonAsync("/api/v1/controlling/dimensions", new
        {
            tenantId = _tenantId, dimensionType = "ProfitCenter", code = "MT-UPR", name = "Uprava", isOverheadCenter = true
        })).EnsureSuccessStatusCode();

        (await _adminClient.PostAsJsonAsync("/api/v1/controlling/allocation-rules", new
        {
            tenantId = _tenantId,
            name = "Alokacija uprave po prihodima",
            sourceCostCenter = "MT-UPR",
            method = "RevenueShare",
            isActive = true
        })).EnsureSuccessStatusCode();

        var matrix = await _adminClient.GetFromJsonAsync<DimensionPnlMatrixDto>(
            $"/api/v1/controlling/pnl-by-dimension?tenantId={_tenantId}&fiscalPeriodId={_period2025Id}&dimensionType=ProfitCenter&applyOverheadAllocation=true", JsonOpts);
        Assert.NotNull(matrix);
        Assert.Equal(6000m, matrix!.TotalAllocatedOverhead);
        Assert.Contains(matrix.Columns, c => c.Code == "PC-1" && c.AllocatedOverhead > 0m);
        Assert.Contains(matrix.Columns, c => c.Code == "PC-2" && c.AllocatedOverhead > 0m);

        // ─── Masovno otvaranje perioda (Monthly 12 + Quarterly + Annual) ───
        var bulkResp = await _adminClient.PostAsJsonAsync("/api/v1/periods/bulk", new
        {
            tenantId = _tenantId,
            startYear = 2026,
            frequency = "Monthly",
            count = 12,
            startPeriod = 1,
            includeAnnual = true
        });
        bulkResp.EnsureSuccessStatusCode();
        var bulkResult = await bulkResp.Content.ReadFromJsonAsync<BulkCreatePeriodsResultDto>(JsonOpts);
        Assert.NotNull(bulkResult);
        Assert.Equal(13, bulkResult!.CreatedCount); // 12 mjeseci + godišnji

        // Idempotentnost: ponovni poziv preskače sve postojeće
        var bulkResp2 = await _adminClient.PostAsJsonAsync("/api/v1/periods/bulk", new
        {
            tenantId = _tenantId,
            startYear = 2026,
            frequency = "Quarterly",
            count = 4,
            startPeriod = 1,
            includeAnnual = false
        });
        bulkResp2.EnsureSuccessStatusCode();
        var bulkResult2 = await bulkResp2.Content.ReadFromJsonAsync<BulkCreatePeriodsResultDto>(JsonOpts);
        Assert.Equal(0, bulkResult2!.CreatedCount);
        Assert.Equal(4, bulkResult2.SkippedExistingCount);

        // ─── GL sa početnim stanjem automatski generiše mjesečne + godišnji Bruto bilans ───
        var period2026Annual = bulkResult.CreatedPeriods.Single(p => p.Month == 0);
        var gl2026Resp = await _adminClient.PostAsJsonAsync("/api/v1/ledger/rows", new
        {
            tenantId = _tenantId,
            fiscalPeriodId = period2026Annual.Id,
            fileName = "gl_2026_full.xlsx",
            replaceExisting = true,
            includesOpeningBalance = true,
            rows = new List<ParsedLedgerRow>
            {
                new("2000", new DateOnly(2026, 1, 1), null, null, "PS-0", null, null, "Početno stanje žiro", 50000m, 0m, 50000m),
                new("3000", new DateOnly(2026, 1, 1), null, null, "PS-0", null, null, "Početno stanje kapital", 0m, 50000m, -50000m),
                new("2000", new DateOnly(2026, 2, 10), null, null, "RN-10", null, "Kupac 1", "Naplata", 10000m, 0m, 60000m),
                new("6010", new DateOnly(2026, 2, 10), null, null, "RN-10", null, "Kupac 1", "Prihod", 0m, 10000m, -10000m)
            }
        });
        gl2026Resp.EnsureSuccessStatusCode();
        var gl2026Summary = await gl2026Resp.Content.ReadFromJsonAsync<LedgerImportSummaryDto>(JsonOpts);
        Assert.NotNull(gl2026Summary);
        Assert.True(gl2026Summary!.GeneratedTrialBalancesCount >= 3); // Jan, Feb + godišnji 2026
    }

    [Fact]
    public async Task SelfRegistration_TenantQuota_And_ForgotPassword_Work()
    {
        using var userClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        // 1. Samoregistracija sa obaveznim JIB-om i prvom firmom
        var regResp = await userClient.PostAsJsonAsync("/api/v1/auth/register", new
        {
            fullName = "Samostalni Korisnik",
            email = "selfreg@test.local",
            password = "User1234!",
            tenantName = "Moja Prva Firma d.o.o.",
            taxIdJib = "4201112223334",
            jurisdiction = "RS",
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        // 2. Korisnik vidi samo svoju firmu (ne vidi adminovu CTRL1 firmu)
        var myTenants = await userClient.GetFromJsonAsync<List<TenantDto>>("/api/v1/tenants", JsonOpts);
        Assert.NotNull(myTenants);
        Assert.Single(myTenants!);
        var myFirm = myTenants[0];
        Assert.Equal("Moja Prva Firma d.o.o.", myFirm.Name);

        // 3. Može izmijeniti svoju firmu
        var editResp = await userClient.PutAsJsonAsync($"/api/v1/tenants/{myFirm.Id}", new
        {
            name = "Moja Prva Firma Izmijenjena d.o.o.",
            taxIdJib = myFirm.TaxIdJib,
            jurisdiction = "RS",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM",
            isVip = false,
            isActive = true,
            internalNotes = (string?)null
        });
        editResp.EnsureSuccessStatusCode();

        // 4. Ne može obrisati svoju firmu (403 Forbidden)
        var delResp = await userClient.DeleteAsync($"/api/v1/tenants/{myFirm.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, delResp.StatusCode);

        // 5. Ne može otvoriti 2. firmu jer je MaxTenantsAllowed = 1 (403 Forbidden)
        var secondRespBlocked = await userClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = "DRUGA1",
            name = "Druga Firma d.o.o.",
            taxIdJib = "4205556667778",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM",
            isVip = false
        });
        Assert.Equal(HttpStatusCode.Forbidden, secondRespBlocked.StatusCode);

        // 6. Administrator povećava limit na 2 firme u registru korisnika
        var allUsers = await _adminClient.GetFromJsonAsync<List<AdminUserDto>>("/api/v1/admin/users", JsonOpts);
        var selfUser = allUsers!.Single(u => u.Email == "selfreg@test.local");
        Assert.Equal(1, selfUser.MaxTenantsAllowed);

        var bumpResp = await _adminClient.PutAsJsonAsync($"/api/v1/admin/users/{selfUser.Id}/access", new
        {
            fullName = selfUser.FullName,
            isActive = true,
            roles = selfUser.Roles,
            tenantAccesses = selfUser.TenantAccesses.Select(a => new { tenantId = a.TenantId, accessLevel = a.AccessLevel, allowedFiscalYear = a.AllowedFiscalYear }).ToList(),
            permissionOverrides = selfUser.PermissionOverrides,
            maxTenantsAllowed = 2
        });
        bumpResp.EnsureSuccessStatusCode();

        // 7. Sada korisnik može otvoriti svoju 2. firmu i vidi obje
        var secondRespOk = await userClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = "DRUGA1",
            name = "Druga Firma d.o.o.",
            taxIdJib = "4205556667778",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM",
            isVip = false
        });
        Assert.Equal(HttpStatusCode.Created, secondRespOk.StatusCode);

        var myTenantsAfter = await userClient.GetFromJsonAsync<List<TenantDto>>("/api/v1/tenants", JsonOpts);
        Assert.Equal(2, myTenantsAfter!.Count);

        // 8. Zaboravljena lozinka uredno odgovara bez rušenja i bez otkrivanja postojanja naloga
        var forgotResp = await userClient.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "selfreg@test.local" });
        forgotResp.EnsureSuccessStatusCode();
    }
}
