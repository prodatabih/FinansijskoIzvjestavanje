using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
/// Integracioni testovi Faze 2: poslovne politike, analitičke kartice i aging, indirektni/direktni Cash Flow
/// sa usklađenjem gotovine, Promjene na kapitalu, VIP mjesečni dashboard + PDF/XLSX, AI mapiranja, Bilješke i FIA XML/JSON.
/// </summary>
public sealed class Phase2IntegrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _dbName = null!;
    private HttpClient _client = null!;
    private Guid _tenantId;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task InitializeAsync()
    {
        _dbName = $"finizv_p2_{Guid.NewGuid():N}"[..26];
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

        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var admin = new AppUser
        {
            UserName = "vipadmin@test.local",
            Email = "vipadmin@test.local",
            EmailConfirmed = true,
            FullName = "Test VIP Admin",
            IsActive = true,
            IsLinkedToProfile = true
        };
        await userManager.CreateAsync(admin, "TestPassword1!");
        await userManager.AddToRoleAsync(admin, DbSeeder.AdminRoleName);

        var tenant = new Tenant
        {
            Code = "VIP-01",
            Name = "Test VIP Klijent d.o.o.",
            TaxIdJib = "4200000099001",
            Jurisdiction = Jurisdiction.FBiH,
            SizeCategory = EntitySizeCategory.Medium,
            IsVatPayer = true,
            Currency = "BAM",
            IsVip = true
        };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        _tenantId = tenant.Id;

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "vipadmin@test.local",
            password = "TestPassword1!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        var adminConn = "Host=localhost;Port=5432;Database=postgres;Username=finizv_admin;Password=finizv_dev_password";
        await using var conn = new Npgsql.NpgsqlConnection(adminConn);
        await conn.OpenAsync();
        await using (var t = conn.CreateCommand())
        {
            t.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_dbName}' AND pid <> pg_backend_pid();";
            await t.ExecuteNonQueryAsync();
        }
        await using (var d = conn.CreateCommand())
        {
            d.CommandText = $"DROP DATABASE IF EXISTS \"{_dbName}\";";
            await d.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Full_Phase2_Pipeline_Policy_Ledger_CashFlow_VipDashboard_Notes_And_FiaXml()
    {
        // 1. Kreiraj periode 2024 i 2025 i uvezi uravnotežene bruto bilanse
        var p2024 = await PostAsync<FiscalPeriodDto>("/api/v1/periods", new CreateFiscalPeriodRequest(_tenantId, 2024, 0));
        var p2025 = await PostAsync<FiscalPeriodDto>("/api/v1/periods", new CreateFiscalPeriodRequest(_tenantId, 2025, 0));

        // 2024: Stalna 50.000, Gotovina 30.000, Kupci 20.000 (Aktiva=100.000); Kapital 50.000, Dobavljači 30.000, Prihodi 80.000, Rashodi 60.000 (Neto=20.000, Pasiva=100.000)
        await PostAsync<TrialBalanceImportSummaryDto>("/api/v1/trial-balance/rows",
            new ImportTrialBalanceRowsRequest(_tenantId, p2024.Id, "tb_2024.json", TrialBalanceImportMode.Cumulative,
            [
                new("0220", "Oprema", 0, 0, 0, 0, 50_000m, 0),
                new("2050", "Transakcijski račun", 0, 0, 0, 0, 30_000m, 0),
                new("2110", "Kupci u zemlji", 0, 0, 0, 0, 20_000m, 0),
                new("3020", "Osnovni kapital", 0, 0, 0, 0, 0, 50_000m),
                new("4320", "Dobavljači", 0, 0, 0, 0, 0, 30_000m),
                new("6010", "Prihodi od prodaje", 0, 0, 0, 0, 0, 80_000m),
                new("5010", "Nabavna vrijednost robe", 0, 0, 0, 0, 60_000m, 0)
            ]));

        // 2025: Stalna 55.000, Gotovina 60.000, Kupci 35.000 (Aktiva=150.000);
        // Kapital 50.000 + Neraspoređena 20.000 + Neto dobit 40.000 (Prihodi 140.000 - Nabavna 80.000 - Amortizacija 10.000 - Plate 10.000) + Dobavljači 40.000 (Pasiva=150.000)
        await PostAsync<TrialBalanceImportSummaryDto>("/api/v1/trial-balance/rows",
            new ImportTrialBalanceRowsRequest(_tenantId, p2025.Id, "tb_2025.json", TrialBalanceImportMode.Cumulative,
            [
                new("0220", "Oprema", 0, 0, 0, 0, 55_000m, 0),
                new("2050", "Transakcijski račun", 0, 0, 0, 0, 60_000m, 0),
                new("2110", "Kupci u zemlji", 0, 0, 0, 0, 35_000m, 0),
                new("3020", "Osnovni kapital", 0, 0, 0, 0, 0, 50_000m),
                new("3410", "Neraspoređena dobit", 0, 0, 0, 0, 0, 20_000m),
                new("4320", "Dobavljači", 0, 0, 0, 0, 0, 40_000m),
                new("6010", "Prihodi od prodaje", 0, 0, 0, 0, 0, 140_000m),
                new("5010", "Nabavna vrijednost robe", 0, 0, 0, 0, 80_000m, 0),
                new("5200", "Troškovi plata", 0, 0, 0, 0, 10_000m, 0),
                new("5400", "Amortizacija opreme", 0, 0, 0, 0, 10_000m, 0)
            ]));

        // 2. Upload poslovne politike (.md), provjera ekstrahovanih pravila i odobrenje
        var policyMd = "Poslovna politika 2025: oprema 15%, FIFO metoda za zalihe, MSFI 15 za prihode, prag materijalnosti 3.000 KM.";
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(_tenantId.ToString()), "tenantId");
            form.Add(new StringContent("2025"), "fiscalYear");
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(policyMd)), "file", "politika_2025.md");
            var polResp = await _client.PostAsync("/api/v1/policies/upload", form);
            Assert.Equal(HttpStatusCode.Created, polResp.StatusCode);
            var pol = JsonSerializer.Deserialize<AccountingPolicyDto>(await polResp.Content.ReadAsStringAsync(), JsonOpts)!;
            Assert.Equal(3000m, pol.ExtractedRules.MaterialityThresholdBam);
            Assert.Contains("FIFO", pol.ExtractedRules.InventoryValuationMethod);

            var approvedPol = await PostAsync<AccountingPolicyDto>($"/api/v1/policies/{pol.Id}/approve", new { });
            Assert.Equal(PolicyStatus.Approved, approvedPol.Status);
        }

        // 3. Uvoz analitičke kartice konta (kupci 2110 i banka 2050) putem CSV uploada
        var ledgerCsv = """
            Konto;Datum knjiženja;Datum valute;Broj naloga;Partner;Opis;Duguje;Potražuje
            2110;15.08.2025;15.09.2025;FAK-1;Kupac Veliki d.o.o.;Prodaja robe;25.000,00;0
            2110;20.12.2025;30.12.2025;FAK-2;Kupac Mali d.o.o.;Prodaja robe;10.000,00;0
            2050;10.10.2025;10.10.2025;IZV-1;Kupac Veliki d.o.o.;Uplata po fakturi;45.000,00;0
            2050;15.11.2025;15.11.2025;IZV-2;Dobavljač Oprema d.o.o.;Nabavka opreme;0;15.000,00
            """;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(_tenantId.ToString()), "tenantId");
            form.Add(new StringContent(p2025.Id.ToString()), "fiscalPeriodId");
            form.Add(new StringContent("true"), "replaceExisting");
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(ledgerCsv)), "file", "kartice_2025.csv");
            var lResp = await _client.PostAsync("/api/v1/ledger/upload", form);
            Assert.Equal(HttpStatusCode.Created, lResp.StatusCode);
            var lSum = JsonSerializer.Deserialize<LedgerImportSummaryDto>(await lResp.Content.ReadAsStringAsync(), JsonOpts)!;
            Assert.Equal(4, lSum.ImportedCount);
        }

        // 4. Provjeri Aging & Top 10 kupaca
        var aging = await GetAsync<AgingSummaryDto>($"/api/v1/ledger/aging?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&side=Receivables");
        Assert.Equal(35_000m, aging.GrandTotal);
        Assert.Equal(25_000m, aging.TotalOver90); // 15.09.2025 -> 31.12.2025 = 107 dana
        Assert.Equal(10_000m, aging.Total0To30);

        var topCustomers = await GetAsync<List<TopPartnerDto>>($"/api/v1/ledger/top-partners?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&side=Customers");
        Assert.Equal("Kupac Veliki d.o.o.", topCustomers[0].PartnerName);

        // 5. Provjeri Indirektni Cash Flow — MORA biti 100% usklađen sa promjenom gotovine (30.000 -> 60.000 = +30.000)!
        // Provjera ručno: Neto dobit 40.000 + Amort 10.000 - Rast kupaca 15.000 + Rast dobavljača 10.000 = Operativni +45.000
        // Investicijski = -(55.000 - 50.000 + 10.000) = -15.000; Finansijski = 0
        // Neto promjena = 45.000 - 15.000 = +30.000; 30.000 + 30.000 = 60.000 (usklađeno 0.00!)
        var cfIndirect = await GetAsync<CashFlowResultDto>(
            $"/api/v1/management/cash-flow?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&method=indirect&compareFiscalPeriodId={p2024.Id}");
        Assert.True(cfIndirect.IsCashReconciled);
        Assert.Equal(0m, cfIndirect.ReconciliationDifference);
        Assert.Equal(45_000m, cfIndirect.OperatingCashFlow);
        Assert.Equal(-15_000m, cfIndirect.InvestingCashFlow);
        Assert.Equal(30_000m, cfIndirect.NetCashChange);

        // Direktni Cash Flow iz kartice gotovine 2050 (+45.000 priliv - 15.000 oprema = +30.000 -> usklađen!)
        var cfDirect = await GetAsync<CashFlowResultDto>(
            $"/api/v1/management/cash-flow?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&method=direct&compareFiscalPeriodId={p2024.Id}");
        Assert.True(cfDirect.IsCashReconciled);
        Assert.Equal(45_000m, cfDirect.OperatingCashFlow);
        Assert.Equal(-15_000m, cfDirect.InvestingCashFlow);

        // 6. Promjene na kapitalu (Početni 70.000 -> Krajnji 110.000)
        var eq = await GetAsync<EquityChangesResultDto>(
            $"/api/v1/management/equity-changes?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&compareFiscalPeriodId={p2024.Id}");
        Assert.Equal(70_000m, eq.OpeningTotalEquity);
        Assert.Equal(110_000m, eq.ClosingTotalEquity);

        // 7. VIP Mjesečni pregled + izvoz u PDF i XLSX
        var vip = await GetAsync<MonthlyOverviewDto>(
            $"/api/v1/management/monthly-overview?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&compareFiscalPeriodId={p2024.Id}");
        Assert.Equal(140_000m, vip.Kpis.Revenue);
        Assert.Equal(50_000m, vip.Kpis.Ebitda); // EBIT 40.000 + Amort 10.000
        Assert.Equal(40_000m, vip.Kpis.NetResult);
        Assert.NotEmpty(vip.ExecutiveSummaryBullets);

        var vipPdf = await _client.GetByteArrayAsync($"/api/v1/management/monthly-overview/export/pdf?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&compareFiscalPeriodId={p2024.Id}");
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(vipPdf, 0, 5));
        var vipXlsx = await _client.GetByteArrayAsync($"/api/v1/management/monthly-overview/export/xlsx?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&compareFiscalPeriodId={p2024.Id}");
        Assert.Equal((byte)'P', vipXlsx[0]);

        // 8. AI-asistirane Bilješke uz FI (kombinuju odobrenu politiku + bilanse)
        var notes = await PostAsync<FinancialNotesDto>(
            $"/api/v1/management/notes/generate?tenantId={_tenantId}&fiscalPeriodId={p2025.Id}&compareFiscalPeriodId={p2024.Id}", new { });
        Assert.Contains("FIFO", notes.MarkdownContent);
        Assert.Contains("150", notes.MarkdownContent);

        var approvedNotes = await PutAsync<FinancialNotesDto>(
            $"/api/v1/management/notes/{notes.Id}",
            new SaveNotesRequest(notes.MarkdownContent + "\n\nNapomena računovođe: pregledano.", true));
        Assert.Equal(NotesStatus.Approved, approvedNotes.Status);

        // 9. FIA strukturirani XML i JSON izvoz
        var snap = await PostAsync<ReportSnapshotDto>("/api/v1/reports/snapshots",
            new GenerateSnapshotRequest(_tenantId, p2025.Id, StatementType.BalanceSheet, p2024.Id));
        var xml = await _client.GetStringAsync($"/api/v1/reports/snapshots/{snap.Id}/export/xml");
        Assert.Contains("agencija=\"FIA\"", xml);
        Assert.Contains("4200000099001", xml);

        var json = await _client.GetStringAsync($"/api/v1/reports/snapshots/{snap.Id}/export/json");
        Assert.Contains("\"agencija\": \"FIA\"", json);
    }

    private async Task<T> GetAsync<T>(string url)
    {
        var resp = await _client.GetAsync(url);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"GET {url} failed ({(int)resp.StatusCode}): {body}");
        return JsonSerializer.Deserialize<T>(body, JsonOpts)!;
    }

    private async Task<T> PostAsync<T>(string url, object payload)
    {
        var resp = await _client.PostAsJsonAsync(url, payload);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"POST {url} failed ({(int)resp.StatusCode}): {body}");
        return JsonSerializer.Deserialize<T>(body, JsonOpts)!;
    }

    private async Task<T> PutAsync<T>(string url, object payload)
    {
        var resp = await _client.PutAsJsonAsync(url, payload);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"PUT {url} failed ({(int)resp.StatusCode}): {body}");
        return JsonSerializer.Deserialize<T>(body, JsonOpts)!;
    }
}
