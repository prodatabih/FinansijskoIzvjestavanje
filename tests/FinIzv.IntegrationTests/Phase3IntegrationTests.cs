using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace FinIzv.IntegrationTests;

/// <summary>
/// Integracioni testovi Faze 3: Ad-hoc AI analitika ("Pitaj podatke"), SavedAnalyses šabloni,
/// dinamički RBAC (role/permisije/korisnici), izolacija Eksternog revizora po fiskalnoj godini i MCP analitički alati.
/// </summary>
public sealed class Phase3IntegrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _dbName = null!;
    private HttpClient _adminClient = null!;
    private Guid _firmaAId;
    private Guid _firmaBId;
    private Guid _period2024Id;
    private Guid _period2025Id;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task InitializeAsync()
    {
        _dbName = $"finizv_p3_{Guid.NewGuid():N}"[..26];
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

        _adminClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var admin = new AppUser
        {
            UserName = "p3admin@test.local",
            Email = "p3admin@test.local",
            EmailConfirmed = true,
            FullName = "Test P3 Admin",
            IsActive = true,
            IsLinkedToProfile = true
        };
        await userManager.CreateAsync(admin, "TestPassword1!");
        await userManager.AddToRoleAsync(admin, DbSeeder.AdminRoleName);

        var firmaA = new Tenant
        {
            Code = "P3-A",
            Name = "Analitika Firma A d.o.o.",
            TaxIdJib = "4200000033001",
            Jurisdiction = Jurisdiction.FBiH,
            SizeCategory = EntitySizeCategory.Medium,
            IsVatPayer = true,
            Currency = "BAM",
            IsVip = true
        };
        var firmaB = new Tenant
        {
            Code = "P3-B",
            Name = "Druga Firma B d.o.o.",
            TaxIdJib = "4400000033002",
            Jurisdiction = Jurisdiction.RS,
            SizeCategory = EntitySizeCategory.Small,
            IsVatPayer = true,
            Currency = "BAM"
        };
        db.Tenants.AddRange(firmaA, firmaB);
        await db.SaveChangesAsync();
        _firmaAId = firmaA.Id;
        _firmaBId = firmaB.Id;

        var login = await _adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "p3admin@test.local",
            password = "TestPassword1!",
            rememberMe = false
        });
        login.EnsureSuccessStatusCode();

        // Kreiraj 2024 i 2025 periode za Firmu A + uvezi bruto bilanse i kartice konta
        var p2024Resp = await _adminClient.PostAsJsonAsync("/api/v1/periods", new { tenantId = _firmaAId, year = 2024, month = 0 });
        p2024Resp.EnsureSuccessStatusCode();
        _period2024Id = (await p2024Resp.Content.ReadFromJsonAsync<FiscalPeriodDto>(JsonOpts))!.Id;

        var p2025Resp = await _adminClient.PostAsJsonAsync("/api/v1/periods", new { tenantId = _firmaAId, year = 2025, month = 0 });
        p2025Resp.EnsureSuccessStatusCode();
        _period2025Id = (await p2025Resp.Content.ReadFromJsonAsync<FiscalPeriodDto>(JsonOpts))!.Id;

        var tbRows2024 = new[]
        {
            new ParsedTrialBalanceRow("2000", "Žiro račun", 0, 0, 50000, 0, 50000, 0),
            new ParsedTrialBalanceRow("3000", "Osnovni kapital", 0, 0, 0, 50000, 0, 50000)
        };
        var tb2024 = await _adminClient.PostAsJsonAsync("/api/v1/trial-balance/rows", new
        {
            tenantId = _firmaAId,
            fiscalPeriodId = _period2024Id,
            fileName = "bb-2024.json",
            importMode = TrialBalanceImportMode.Cumulative,
            rows = tbRows2024
        });
        tb2024.EnsureSuccessStatusCode();

        var tbRows2025 = new[]
        {
            new ParsedTrialBalanceRow("2000", "Žiro račun", 50000, 0, 70000, 30000, 90000, 0),
            new ParsedTrialBalanceRow("2110", "Kupci u zemlji", 0, 0, 20000, 0, 20000, 0),
            new ParsedTrialBalanceRow("3000", "Osnovni kapital", 0, 50000, 0, 0, 0, 50000),
            new ParsedTrialBalanceRow("4320", "Dobavljači u zemlji", 0, 0, 0, 15000, 0, 15000),
            new ParsedTrialBalanceRow("5350", "Troškovi reklame i marketinga", 0, 0, 4500, 0, 4500, 0),
            new ParsedTrialBalanceRow("6010", "Prihodi od prodaje usluga", 0, 0, 0, 49500, 0, 49500)
        };
        var tb2025 = await _adminClient.PostAsJsonAsync("/api/v1/trial-balance/rows", new
        {
            tenantId = _firmaAId,
            fiscalPeriodId = _period2025Id,
            fileName = "bb-2025.json",
            importMode = TrialBalanceImportMode.Cumulative,
            rows = tbRows2025
        });
        tb2025.EnsureSuccessStatusCode();

        var ledgerRows = new[]
        {
            new ParsedLedgerRow("5350", new DateOnly(2025, 1, 15), new DateOnly(2025, 1, 15), new DateOnly(2025, 2, 14), "UF-01", "P-1", "Agencija Alfa d.o.o.", "Digitalni marketing januar", 800m, 0m, 800m),
            new ParsedLedgerRow("5350", new DateOnly(2025, 2, 18), new DateOnly(2025, 2, 18), new DateOnly(2025, 3, 20), "UF-02", "P-1", "Agencija Alfa d.o.o.", "Kampanja februar", 1500m, 0m, 2300m),
            new ParsedLedgerRow("5350", new DateOnly(2025, 3, 10), new DateOnly(2025, 3, 10), new DateOnly(2025, 4, 10), "UF-03", "P-2", "Studio Beta d.o.o.", "TV i radio oglasi mart", 2200m, 0m, 4500m),
            new ParsedLedgerRow("4320", new DateOnly(2025, 3, 12), new DateOnly(2025, 3, 12), new DateOnly(2025, 4, 12), "UF-04", "P-2", "Studio Beta d.o.o.", "Obaveza dobavljač", 0m, 15000m, -15000m)
        };
        var ledResp = await _adminClient.PostAsJsonAsync("/api/v1/ledger/rows", new
        {
            tenantId = _firmaAId,
            fiscalPeriodId = _period2025Id,
            fileName = "kartice-2025.json",
            replaceExisting = true,
            rows = ledgerRows
        });
        ledResp.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        _adminClient.Dispose();
        await _factory.DisposeAsync();

        var adminConn = "Host=localhost;Port=5432;Database=postgres;Username=finizv_admin;Password=finizv_dev_password";
        await using var conn = new Npgsql.NpgsqlConnection(adminConn);
        await conn.OpenAsync();
        await using (var terminateCmd = conn.CreateCommand())
        {
            terminateCmd.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_dbName}' AND pid <> pg_backend_pid();";
            await terminateCmd.ExecuteNonQueryAsync();
        }
        await using (var dropCmd = conn.CreateCommand())
        {
            dropCmd.CommandText = $"DROP DATABASE IF EXISTS \"{_dbName}\";";
            await dropCmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task AskData_StructuredQuery_And_SavedAnalysisLifecycle_WorkDeterministically()
    {
        // 1. Prirodni jezik: troškovi marketinga preko 1.000 KM po mjesecima (januar 800 mora biti isključen)
        var question = Uri.EscapeDataString("Prikaži sve troškove marketinga preko 1.000 KM po mjesecima");
        var askResp = await _adminClient.GetAsync($"/api/v1/analytics/ask?tenantId={_firmaAId}&fiscalPeriodId={_period2025Id}&question={question}");
        askResp.EnsureSuccessStatusCode();
        var askResult = await askResp.Content.ReadFromJsonAsync<AnalyticalQueryResultDto>(JsonOpts);

        Assert.NotNull(askResult);
        Assert.Equal("ledger", askResult!.ExecutedDsl.Dataset);
        Assert.Equal("month", askResult.ExecutedDsl.GroupBy);
        Assert.Contains("5350", askResult.UsedAccounts);
        Assert.Equal(2, askResult.Rows.Count); // februar (1500) i mart (2200)
        Assert.Equal(3700m, askResult.TotalDebit);
        Assert.Equal(3700m, askResult.TotalNetAmount);
        Assert.Contains("53*", askResult.FormulaExplanation);

        // 2. Strukturisani upit na bruto bilansu po klasama konta
        var tbQueryResp = await _adminClient.GetAsync(
            $"/api/v1/analytics/query?tenantId={_firmaAId}&fiscalPeriodId={_period2025Id}&dataset=trial_balance&groupBy=account_class");
        tbQueryResp.EnsureSuccessStatusCode();
        var tbResult = await tbQueryResp.Content.ReadFromJsonAsync<AnalyticalQueryResultDto>(JsonOpts);
        Assert.NotNull(tbResult);
        Assert.Contains(tbResult!.Rows, r => r.GroupKey == "5" && r.Debit == 4500m);
        Assert.Contains(tbResult.Rows, r => r.GroupKey == "6" && r.Credit == 49500m);

        // 3. Sačuvaj šablon, izlistaj, ponovo pokreni i obriši
        var saveResp = await _adminClient.PostAsJsonAsync("/api/v1/analytics/saved", new SaveAnalysisRequest(
            TenantId: _firmaAId,
            Name: "Marketing preko 1.000 KM mjesečno",
            Description: "Kontrola marketinških kampanja",
            NaturalLanguagePrompt: "Prikaži sve troškove marketinga preko 1.000 KM po mjesecima",
            QueryDsl: askResult.ExecutedDsl,
            ChartType: "bar",
            IsSharedWithTenant: true));
        saveResp.EnsureSuccessStatusCode();
        var saved = await saveResp.Content.ReadFromJsonAsync<SavedAnalysisDto>(JsonOpts);
        Assert.NotNull(saved);

        var listResp = await _adminClient.GetFromJsonAsync<List<SavedAnalysisDto>>($"/api/v1/analytics/saved?tenantId={_firmaAId}", JsonOpts);
        Assert.Contains(listResp!, a => a.Id == saved!.Id);

        var rerunResp = await _adminClient.GetFromJsonAsync<AnalyticalQueryResultDto>(
            $"/api/v1/analytics/saved/{saved!.Id}/run?fiscalPeriodId={_period2025Id}", JsonOpts);
        Assert.Equal(3700m, rerunResp!.TotalDebit);

        var delResp = await _adminClient.DeleteAsync($"/api/v1/analytics/saved/{saved.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }

    [Fact]
    public async Task DynamicRbac_And_ExternalAuditorFiscalYearIsolation_EnforcedStrictly()
    {
        // 1. Kreiraj prilagođenu ulogu, izmijeni permisije, obriši je
        var createRoleResp = await _adminClient.PostAsJsonAsync("/api/v1/admin/roles", new CreateRoleRequest(
            Name: "Kontrolor kvaliteta",
            Description: "Pregled izvještaja i ad-hoc upiti",
            Permissions: [Permissions.TenantsAssignedRead, Permissions.ReportsAssignedRead]));
        createRoleResp.EnsureSuccessStatusCode();
        var createdRole = await createRoleResp.Content.ReadFromJsonAsync<AdminRoleDto>(JsonOpts);
        Assert.NotNull(createdRole);
        Assert.False(createdRole!.IsSystem);

        var updateRoleResp = await _adminClient.PutAsJsonAsync($"/api/v1/admin/roles/{createdRole.Id}/permissions",
            new UpdateRolePermissionsRequest("Ažurirani opis", [Permissions.TenantsAssignedRead, Permissions.AnalyticsAssignedQuery]));
        updateRoleResp.EnsureSuccessStatusCode();
        var updatedRole = await updateRoleResp.Content.ReadFromJsonAsync<AdminRoleDto>(JsonOpts);
        Assert.Contains(Permissions.AnalyticsAssignedQuery, updatedRole!.Permissions);

        var delCustomRole = await _adminClient.DeleteAsync($"/api/v1/admin/roles/{createdRole.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delCustomRole.StatusCode);

        // Sistemska uloga se ne smije obrisati (412)
        var allRoles = await _adminClient.GetFromJsonAsync<List<AdminRoleDto>>("/api/v1/admin/roles", JsonOpts);
        var systemRole = allRoles!.First(r => r.IsSystem);
        var delSystemResp = await _adminClient.DeleteAsync($"/api/v1/admin/roles/{systemRole.Id}");
        Assert.Equal(HttpStatusCode.PreconditionFailed, delSystemResp.StatusCode);

        // 2. Kreiraj Eksternog revizora ograničenog ISKLJUČIVO na Firmu A i 2025. godinu
        var createAuditorResp = await _adminClient.PostAsJsonAsync("/api/v1/admin/users", new CreateAdminUserRequest(
            Email: "revizor2025@test.local",
            FullName: "Eksterni Revizor 2025",
            TemporaryPassword: "TempPassword1!",
            Roles: [DbSeeder.AuditorRoleName],
            TenantAccesses: [new AssignTenantAccessInput(_firmaAId, TenantAccessLevel.ReadOnly, 2025)]));
        createAuditorResp.EnsureSuccessStatusCode();
        var auditorDto = await createAuditorResp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOpts);
        Assert.True(auditorDto!.MustChangePassword);

        // Prijavi se kao revizor — prvo mora promijeniti lozinku
        using var auditorClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var auditorLogin = await auditorClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "revizor2025@test.local",
            password = "TempPassword1!",
            rememberMe = false
        });
        auditorLogin.EnsureSuccessStatusCode();

        // Prije promjene lozinke svaki API poziv je blokiran (403)
        var blockedBeforeChange = await auditorClient.GetAsync($"/api/v1/periods?tenantId={_firmaAId}");
        Assert.Equal(HttpStatusCode.Forbidden, blockedBeforeChange.StatusCode);

        var changePwd = await auditorClient.PostAsJsonAsync("/api/v1/auth/change-password", new
        {
            currentPassword = "TempPassword1!",
            newPassword = "NewAuditorPassword1!"
        });
        changePwd.EnsureSuccessStatusCode();

        // Sada revizor vidi SAMO 2025. period za Firmu A (NE 2024!)
        var visiblePeriods = await auditorClient.GetFromJsonAsync<List<FiscalPeriodDto>>($"/api/v1/periods?tenantId={_firmaAId}", JsonOpts);
        Assert.Single(visiblePeriods!);
        Assert.Equal(2025, visiblePeriods![0].Year);

        // 2025 bruto bilans -> 200 OK
        var tb2025Access = await auditorClient.GetAsync($"/api/v1/trial-balance?tenantId={_firmaAId}&fiscalPeriodId={_period2025Id}");
        Assert.Equal(HttpStatusCode.OK, tb2025Access.StatusCode);

        // 2024 bruto bilans -> 404 NotFound (stroga izolacija godine!)
        var tb2024Access = await auditorClient.GetAsync($"/api/v1/trial-balance?tenantId={_firmaAId}&fiscalPeriodId={_period2024Id}");
        Assert.Equal(HttpStatusCode.NotFound, tb2024Access.StatusCode);

        // 2024 Bilans stanja -> 404 NotFound
        var bs2024Access = await auditorClient.GetAsync($"/api/v1/reports/statement?tenantId={_firmaAId}&fiscalPeriodId={_period2024Id}&statementType=BalanceSheet");
        Assert.Equal(HttpStatusCode.NotFound, bs2024Access.StatusCode);

        // Firma B -> 404 NotFound (stroga izolacija klijenta!)
        var firmaBAccess = await auditorClient.GetAsync($"/api/v1/periods?tenantId={_firmaBId}");
        Assert.Equal(HttpStatusCode.NotFound, firmaBAccess.StatusCode);
    }

    [Fact]
    public async Task McpAnalyticsTools_WorkOverRealMcpProtocol()
    {
        var tokenResp = await _adminClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "P3 Analytics MCP" });
        tokenResp.EnsureSuccessStatusCode();
        var created = await tokenResp.Content.ReadFromJsonAsync<CreatedMcpTokenDto>(JsonOpts);
        Assert.NotNull(created);

        var mcpHttp = _factory.CreateClient();
        mcpHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created!.PlaintextToken);

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(mcpHttp.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp
            },
            mcpHttp,
            ownsHttpClient: false);

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "analiticki_upit");
        Assert.Contains(tools, t => t.Name == "pitaj_podatke");
        Assert.Contains(tools, t => t.Name == "korisnici");
        Assert.Contains(tools, t => t.Name == "uloge");

        var call = await mcpClient.CallToolAsync("pitaj_podatke", new Dictionary<string, object?>
        {
            ["firmaId"] = _firmaAId,
            ["periodId"] = _period2025Id,
            ["pitanje"] = "Prikaži sve troškove marketinga preko 1.000 KM po mjesecima"
        });

        Assert.NotEqual(true, call.IsError);
        var text = call.Content.OfType<TextContentBlock>().First().Text;
        Assert.Contains("3700", text);
        Assert.Contains("5350", text);
    }
}
