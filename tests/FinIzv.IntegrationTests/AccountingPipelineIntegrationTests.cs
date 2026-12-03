using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinIzv.IntegrationTests;

/// <summary>
/// End-to-end integracioni testovi Faze 1 nad stvarnom PostgreSQL bazom:
/// - FBiH (FIA) i RS (APIF) zakonske AOP šeme,
/// - uvoz CSV bruto bilansa i validacija,
/// - deterministički Bilans stanja i Bilans uspjeha sa uporednim periodom,
/// - blokada finalizacije za nemapirana konta,
/// - izvoz u XLSX i PDF,
/// - zaključavanje i otključavanje perioda uz audit log.
/// </summary>
public sealed class AccountingPipelineIntegrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _dbName = null!;
    private HttpClient _client = null!;
    private Guid _fbihTenantId;
    private Guid _rsTenantId;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task InitializeAsync()
    {
        _dbName = $"finizv_p1_{Guid.NewGuid():N}"[..26];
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
            UserName = "glavni@test.local",
            Email = "glavni@test.local",
            EmailConfirmed = true,
            FullName = "Test Glavni Računovođa",
            IsActive = true,
            IsLinkedToProfile = true
        };
        await userManager.CreateAsync(admin, "TestPassword1!");
        await userManager.AddToRoleAsync(admin, DbSeeder.AdminRoleName);

        var fbih = new Tenant
        {
            Code = "FBH-01",
            Name = "Test FBiH Firma d.o.o.",
            TaxIdJib = "4200000010001",
            Jurisdiction = Jurisdiction.FBiH,
            SizeCategory = EntitySizeCategory.Medium,
            IsVatPayer = true,
            Currency = "BAM",
            IsVip = true
        };
        var rs = new Tenant
        {
            Code = "RS-01",
            Name = "Test RS Firma d.o.o.",
            TaxIdJib = "4400000020002",
            Jurisdiction = Jurisdiction.RS,
            SizeCategory = EntitySizeCategory.Small,
            IsVatPayer = true,
            Currency = "BAM"
        };
        db.Tenants.AddRange(fbih, rs);
        await db.SaveChangesAsync();
        _fbihTenantId = fbih.Id;
        _rsTenantId = rs.Id;

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "glavni@test.local",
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
    public async Task FBiH_Full_Pipeline_CsvImport_Statements_FinalizationBlock_And_Exports()
    {
        // 1. Kreiraj fiskalne periode 2024 (uporedni) i 2025 (tekući)
        var p2024 = await PostAsync<FiscalPeriodDto>("/api/v1/periods", new CreateFiscalPeriodRequest(_fbihTenantId, 2024, 0));
        var p2025 = await PostAsync<FiscalPeriodDto>("/api/v1/periods", new CreateFiscalPeriodRequest(_fbihTenantId, 2025, 0));

        // 2. Uvezi CSV bruto bilans za 2024 (Aktiva = 100.000, Pasiva = 100.000, Prihod = 80.000, Rashod = 60.000 -> Neto dobit 20.000)
        var csv2024 = """
            Konto;Naziv konta;Početno stanje D;Početno stanje P;Promet perioda D;Promet perioda P;Zaključni saldo D;Zaključni saldo P
            0220;Oprema;0;0;50.000,00;0;50.000,00;0
            2050;Transakcijski račun;0;0;30.000,00;0;30.000,00;0
            2110;Kupci u zemlji;0;0;20.000,00;0;20.000,00;0
            3020;Osnovni kapital;0;0;0;50.000,00;0;50.000,00
            4320;Dobavljači u zemlji;0;0;0;30.000,00;0;30.000,00
            6010;Prihodi od prodaje robe;0;0;0;80.000,00;0;80.000,00
            5010;Nabavna vrijednost robe;0;0;60.000,00;0;60.000,00;0
            """;
        var imp2024 = await UploadCsvAsync(_fbihTenantId, p2024.Id, "bruto_2024.csv", csv2024);
        Assert.True(imp2024.IsBalanced);
        Assert.Equal(ValidationStatus.Valid, imp2024.ValidationStatus);

        // 3. Uvezi CSV bruto bilans za 2025 (sa jednim nemapiranim kontom 9999 da testiramo blokadu finalizacije!)
        var csv2025 = """
            Konto;Naziv konta;Početno stanje D;Početno stanje P;Promet perioda D;Promet perioda P;Zaključni saldo D;Zaključni saldo P
            0220;Oprema;0;0;60.000,00;0;60.000,00;0
            2050;Transakcijski račun;0;0;55.000,00;0;55.000,00;0
            2110;Kupci u zemlji;0;0;35.000,00;0;35.000,00;0
            7500;Specifično neraspoređeno sredstvo;0;0;5.000,00;0;5.000,00;0
            8800;Vanbilansna aktiva (date garancije);0;0;10.000,00;0;10.000,00;0
            8900;Vanbilansna pasiva (date garancije);0;0;0;10.000,00;0;10.000,00
            3020;Osnovni kapital;0;0;0;50.000,00;0;50.000,00
            3410;Neraspoređena dobit;0;0;0;20.000,00;0;20.000,00
            4320;Dobavljači u zemlji;0;0;0;40.000,00;0;40.000,00
            6010;Prihodi od prodaje robe;0;0;0;120.000,00;0;120.000,00
            5010;Nabavna vrijednost robe;0;0;70.000,00;0;70.000,00;0
            7210;Porez na dobit;0;0;5.000,00;0;5.000,00;0
            """;
        // Provjera zbira: CloseD = 60+55+35+5+10+70+5 = 240.000; CloseP = 10+50+20+40+120 = 240.000 (uravnoteženo!)
        // Vanbilansna klasa 8 (8800/8900) je isključena iz blokade mapiranja za zakonski BS/BU.
        // Neto dobit BU = 120.000 - 70.000 - 5.000 = 45.000
        // Aktiva (nakon mapiranja 7500) = 60+55+35+5 = 155.000; Pasiva = 50+20+45 (kapital) + 40 (dobavljači) = 155.000!
        var imp2025 = await UploadCsvAsync(_fbihTenantId, p2025.Id, "bruto_2025.csv", csv2025);
        Assert.True(imp2025.IsBalanced);

        // 4. Provjeri Bilans uspjeha (2025 vs 2024)
        var bu = await GetAsync<FinancialStatementResult>(
            $"/api/v1/reports/statement?tenantId={_fbihTenantId}&fiscalPeriodId={p2025.Id}&statementType=IncomeStatement&compareFiscalPeriodId={p2024.Id}");

        Assert.Equal(120_000m, bu.Lines.First(l => l.AopCode == "201").CurrentAmount);
        Assert.Equal(80_000m, bu.Lines.First(l => l.AopCode == "201").CompareAmount);
        Assert.Equal(50_000m, bu.Lines.First(l => l.AopCode == "211").CurrentAmount); // EBIT
        Assert.Equal(45_000m, bu.Lines.First(l => l.AopCode == "218").CurrentAmount); // Neto dobitak
        Assert.Equal(20_000m, bu.Lines.First(l => l.AopCode == "218").CompareAmount);

        // 5. Kreiraj nacrt Bilansa stanja dok konto 7500 još nije mapiran -> finalizacija MORA biti blokirana (412)!
        var draft = await PostAsync<ReportSnapshotDto>("/api/v1/reports/snapshots",
            new GenerateSnapshotRequest(_fbihTenantId, p2025.Id, StatementType.BalanceSheet, p2024.Id));
        Assert.Equal(1, draft.UnmappedAccountsCount);
        Assert.False(draft.IsBalanced);

        var blockedResp = await _client.PostAsync($"/api/v1/reports/snapshots/{draft.Id}/finalize", null);
        Assert.Equal(HttpStatusCode.PreconditionFailed, blockedResp.StatusCode);

        // 6. Mapiraj konto 7500 na FBiH BS AOP 014 (Aktivna vremenska razgraničenja)
        var schemas = await GetAsync<List<ReportSchemaSummaryDto>>("/api/v1/mappings/schemas?jurisdiction=FBiH&statementType=BalanceSheet");
        var bsSchema = await GetAsync<ReportSchemaDetailDto>($"/api/v1/mappings/schemas/{schemas[0].Id}");
        var aop014 = bsSchema.Lines.First(l => l.AopCode == "014");

        await PostAsync<AccountMappingDto>("/api/v1/mappings",
            new UpsertAccountMappingRequest(_fbihTenantId, bsSchema.Schema.Id, aop014.Id, "7500", true));

        // 7. Provjeri da je Bilans stanja sada u potpunoj ravnoteži (Aktiva = Pasiva = 155.000) i finalizuj!
        var bs = await GetAsync<FinancialStatementResult>(
            $"/api/v1/reports/statement?tenantId={_fbihTenantId}&fiscalPeriodId={p2025.Id}&statementType=BalanceSheet&compareFiscalPeriodId={p2024.Id}");
        Assert.True(bs.IsStatementBalanced);
        Assert.Equal(0, bs.UnmappedAccountsCount);
        Assert.Equal(155_000m, bs.TotalAssets);
        Assert.Equal(155_000m, bs.TotalLiabilitiesAndEquity);
        Assert.Equal(45_000m, bs.ComputedNetProfitCarryOver);

        var finalized = await PostAsync<ReportSnapshotDto>($"/api/v1/reports/snapshots/{draft.Id}/finalize", new { });
        Assert.Equal(ReportSnapshotStatus.Finalized, finalized.Status);
        Assert.True(finalized.IsBalanced);

        // 8. Izvoz u XLSX i PDF
        var xlsxBytes = await _client.GetByteArrayAsync($"/api/v1/reports/snapshots/{draft.Id}/export/xlsx");
        Assert.True(xlsxBytes.Length > 1000);
        Assert.Equal((byte)'P', xlsxBytes[0]); // ZIP / XLSX potpis
        Assert.Equal((byte)'K', xlsxBytes[1]);

        var pdfBytes = await _client.GetByteArrayAsync($"/api/v1/reports/snapshots/{draft.Id}/export/pdf");
        Assert.True(pdfBytes.Length > 1000);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));

        // 9. Zaključavanje i otključavanje perioda
        var locked = await PostAsync<FiscalPeriodDto>($"/api/v1/periods/{p2025.Id}/lock", new { });
        Assert.Equal(FiscalPeriodStatus.Locked, locked.Status);

        // Pokušaj uvoza u zaključani period -> 412
        var lockedUploadResp = await _client.PostAsJsonAsync("/api/v1/trial-balance/rows",
            new ImportTrialBalanceRowsRequest(_fbihTenantId, p2025.Id, "test.json", TrialBalanceImportMode.Cumulative,
                [new ParsedTrialBalanceRow("2050", "Banka", 0, 0, 0, 0, 100, 0)]));
        Assert.Equal(HttpStatusCode.PreconditionFailed, lockedUploadResp.StatusCode);

        // Otključavanje sa obrazloženjem >= 5 znakova
        var unlocked = await PostAsync<FiscalPeriodDto>($"/api/v1/periods/{p2025.Id}/unlock",
            new UnlockFiscalPeriodRequest("Ispravka knjiženja po nalogu revizora."));
        Assert.Equal(FiscalPeriodStatus.Open, unlocked.Status);

        var auditLogs = await GetAsync<List<AuditLogItemForTest>>("/api/v1/audit?entityType=FiscalPeriod");
        Assert.Contains(auditLogs, a => a.Action == "Unlocked" && a.Reason == "Ispravka knjiženja po nalogu revizora.");
    }

    [Fact]
    public async Task RS_Entity_Uses_RS_Chart_Of_Accounts_Correctly()
    {
        var p2025 = await PostAsync<FiscalPeriodDto>("/api/v1/periods", new CreateFiscalPeriodRequest(_rsTenantId, 2025, 0));

        // U RS: 2010 = Kupci (AOP 009), 2410 = Gotovina (AOP 012)
        await PostAsync<TrialBalanceImportSummaryDto>("/api/v1/trial-balance/rows",
            new ImportTrialBalanceRowsRequest(_rsTenantId, p2025.Id, "rs_2025.json", TrialBalanceImportMode.Cumulative,
            [
                new ParsedTrialBalanceRow("2010", "Kupci u zemlji RS", 0, 0, 0, 0, 15_000m, 0),
                new ParsedTrialBalanceRow("2410", "Žiro račun RS", 0, 0, 0, 0, 25_000m, 0),
                new ParsedTrialBalanceRow("3010", "Osnovni kapital RS", 0, 0, 0, 0, 0, 40_000m)
            ]));

        var bs = await GetAsync<FinancialStatementResult>(
            $"/api/v1/reports/statement?tenantId={_rsTenantId}&fiscalPeriodId={p2025.Id}&statementType=BalanceSheet");

        Assert.Equal("RS_BS_2025", bs.SchemaCode);
        Assert.True(bs.IsStatementBalanced);
        Assert.Equal(15_000m, bs.Lines.First(l => l.AopCode == "009").CurrentAmount); // Kupci u RS
        Assert.Equal(25_000m, bs.Lines.First(l => l.AopCode == "012").CurrentAmount); // Gotovina u RS
        Assert.Equal(40_000m, bs.TotalAssets);
        Assert.Equal(40_000m, bs.TotalLiabilitiesAndEquity);
    }

    private sealed record AuditLogItemForTest(string Action, string? Reason);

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

    private async Task<TrialBalanceImportSummaryDto> UploadCsvAsync(Guid tenantId, Guid periodId, string fileName, string csv)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(tenantId.ToString()), "tenantId");
        form.Add(new StringContent(periodId.ToString()), "fiscalPeriodId");
        form.Add(new StringContent("Cumulative"), "importMode");
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(fileContent, "file", fileName);

        var resp = await _client.PostAsync("/api/v1/trial-balance/upload", form);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"UPLOAD failed ({(int)resp.StatusCode}): {body}");
        return JsonSerializer.Deserialize<TrialBalanceImportSummaryDto>(body, JsonOpts)!;
    }
}
