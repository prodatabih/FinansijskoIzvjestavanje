using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace FinIzv.IntegrationTests;

/// <summary>
/// Integracioni MCP i sigurnosni testovi nad stvarnom PostgreSQL bazom sa generičkim korisnicima
/// (citac, radnik, bez.chata, cfo.a) po SKILL.md 4.9.
/// </summary>
public sealed class McpIntegrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _dbName = null!;
    private string _citacToken = null!;
    private string _radnikToken = null!;
    private string _bezChataToken = null!;
    private string _cfoAToken = null!;
    private Guid _firmaAId;
    private Guid _firmaBId;

    public async Task InitializeAsync()
    {
        _dbName = $"finizv_test_{Guid.NewGuid():N}"[..28];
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

        // Pokreni server i kreiraj generičke test korisnike i firme
        _ = _factory.CreateClient();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var firmaA = new Tenant
        {
            Code = "FIRMA-A",
            Name = "Test Firma A d.o.o.",
            TaxIdJib = "4200000000101",
            Jurisdiction = Jurisdiction.FBiH,
            SizeCategory = EntitySizeCategory.Medium,
            IsVatPayer = true,
            Currency = "BAM",
            IsVip = true,
            InternalNotes = "POVERLJIVA_NAPOMENA_NE_SMIJES_U_CHAT"
        };
        var firmaB = new Tenant
        {
            Code = "FIRMA-B",
            Name = "Test Firma B d.o.o.",
            TaxIdJib = "4400000000202",
            Jurisdiction = Jurisdiction.RS,
            SizeCategory = EntitySizeCategory.Small,
            IsVatPayer = true,
            Currency = "BAM",
            IsVip = false,
            InternalNotes = "TAJNA_FIRMA_B"
        };
        db.Tenants.AddRange(firmaA, firmaB);
        await db.SaveChangesAsync();
        _firmaAId = firmaA.Id;
        _firmaBId = firmaB.Id;

        // 1. citac — samo čitanje firmi + mcp.use
        var citac = await CreateUserWithPermsAsync(db, userManager, "citac@test.local", "Test Čitač",
            [Permissions.TenantsAllRead, Permissions.McpUse]);
        _citacToken = await CreateTokenForUserAsync(db, citac.Id, "citac-test");

        // 2. radnik — čitanje + upis firmi + mcp.use
        var radnik = await CreateUserWithPermsAsync(db, userManager, "radnik@test.local", "Test Radnik",
            [Permissions.TenantsAllRead, Permissions.TenantsAllWrite, Permissions.McpUse]);
        _radnikToken = await CreateTokenForUserAsync(db, radnik.Id, "radnik-test");

        // 3. bez.chata — ima čitanje firmi, ali NEMA mcp.use
        var bezChata = await CreateUserWithPermsAsync(db, userManager, "bez.chata@test.local", "Test Bez Chata",
            [Permissions.TenantsAllRead]);
        _bezChataToken = await CreateTokenForUserAsync(db, bezChata.Id, "bezchata-test");

        // 4. cfo.a — dodijeljena samo Firma A + mcp.use
        var cfoA = await CreateUserWithPermsAsync(db, userManager, "cfo.a@test.local", "Test CFO A",
            [Permissions.TenantsAssignedRead, Permissions.McpUse]);
        db.UserTenantAccesses.Add(new UserTenantAccess
        {
            UserId = cfoA.Id,
            TenantId = firmaA.Id,
            AccessLevel = TenantAccessLevel.ReadOnly
        });
        await db.SaveChangesAsync();
        _cfoAToken = await CreateTokenForUserAsync(db, cfoA.Id, "cfo-a-test");
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        var adminConn = "Host=localhost;Port=5432;Database=postgres;Username=finizv_admin;Password=finizv_dev_password";
        await using var conn = new Npgsql.NpgsqlConnection(adminConn);
        await conn.OpenAsync();
        await using (var terminate = conn.CreateCommand())
        {
            terminate.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_dbName}' AND pid <> pg_backend_pid();";
            await terminate.ExecuteNonQueryAsync();
        }
        await using (var drop = conn.CreateCommand())
        {
            drop.CommandText = $"DROP DATABASE IF EXISTS \"{_dbName}\";";
            await drop.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Citac_Sees_Only_Read_Tools_And_Radnik_Sees_Write_Tools()
    {
        await using var citacClient = await ConnectMcpAsync(_citacToken);
        var citacTools = (await citacClient.ListToolsAsync()).Select(t => t.Name).ToHashSet();

        Assert.Contains("ko_sam_ja", citacTools);
        Assert.Contains("firme", citacTools);
        Assert.Contains("firma", citacTools);
        Assert.DoesNotContain("kreiraj_firmu", citacTools);
        Assert.DoesNotContain("izmijeni_firmu", citacTools);
        Assert.DoesNotContain("obrisi_firmu", citacTools);

        await using var radnikClient = await ConnectMcpAsync(_radnikToken);
        var radnikTools = (await radnikClient.ListToolsAsync()).Select(t => t.Name).ToHashSet();

        Assert.Contains("firme", radnikTools);
        Assert.Contains("kreiraj_firmu", radnikTools);
        Assert.Contains("izmijeni_firmu", radnikTools);
        Assert.Contains("obrisi_firmu", radnikTools);
    }

    [Fact]
    public async Task Citac_Cannot_Call_Write_Tool_Even_Knowing_Its_Name()
    {
        await using var citacClient = await ConnectMcpAsync(_citacToken);

        var ex = await Record.ExceptionAsync(() => citacClient.CallToolAsync(
            "kreiraj_firmu",
            new Dictionary<string, object?>
            {
                ["sifra"] = "HACK-01",
                ["naziv"] = "Nedozvoljena firma",
                ["jib"] = "4299999999999"
            }).AsTask());

        // MCP authorization filter mora odbiti poziv (ili vratiti IsError=true / izuzetak)
        Assert.NotNull(ex);
    }

    [Fact]
    public async Task NotForChat_Field_Is_Never_Returned_In_Mcp_Response()
    {
        await using var citacClient = await ConnectMcpAsync(_citacToken);

        var result = await citacClient.CallToolAsync("firme", new Dictionary<string, object?>());
        var text = ExtractText(result);

        Assert.Contains("Test Firma A d.o.o.", text);
        Assert.DoesNotContain("POVERLJIVA_NAPOMENA_NE_SMIJES_U_CHAT", text);
        Assert.DoesNotContain("internalNotes", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Token_Without_McpUse_Permission_Gets_401_Or_403_Rejected()
    {
        using var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _bezChataToken);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" })
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var resp = await http.SendAsync(req);
        Assert.True(
            resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"Očekivan 401 ili 403 za korisnika bez mcp.use, dobijen {(int)resp.StatusCode}.");
    }

    [Fact]
    public async Task Cookie_Authentication_Is_Rejected_On_Mcp_Endpoint()
    {
        using var http = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        // Prijava lozinkom (dobija cookie)
        var loginResp = await http.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "radnik@test.local",
            password = "TestPassword1!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // Pokušaj poziva /mcp samo sa cookie-jem — MORA biti odbijen sa 401!
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" })
        };
        var mcpResp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, mcpResp.StatusCode);
    }

    [Fact]
    public async Task MultiTenant_Isolation_Prevents_CfoA_From_Seeing_FirmaB()
    {
        await using var cfoClient = await ConnectMcpAsync(_cfoAToken);

        var listRes = await cfoClient.CallToolAsync("firme", new Dictionary<string, object?>());
        var listText = ExtractText(listRes);
        Assert.Contains("Test Firma A d.o.o.", listText);
        Assert.DoesNotContain("Test Firma B d.o.o.", listText);

        // Direktan poziv po ID-u tuđe firme vraća „Firma nije pronađena.“ (isto kao nepostojeća)
        var getRes = await cfoClient.CallToolAsync("firma", new Dictionary<string, object?>
        {
            ["id"] = _firmaBId.ToString()
        });
        var getText = ExtractText(getRes);
        Assert.Contains("Firma nije pronađena", getText);
        Assert.DoesNotContain("Test Firma B", getText);
    }

    private async Task<McpClient> ConnectMcpAsync(string bearerToken)
    {
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, http);
        return await McpClient.CreateAsync(transport);
    }

    private static string ExtractText(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static async Task<AppUser> CreateUserWithPermsAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        string email,
        string fullName,
        string[] permissions)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            IsActive = true,
            IsLinkedToProfile = true
        };
        var res = await userManager.CreateAsync(user, "TestPassword1!");
        if (!res.Succeeded)
            throw new InvalidOperationException(string.Join(", ", res.Errors.Select(e => e.Description)));

        foreach (var perm in permissions)
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                UserId = user.Id,
                Permission = perm,
                IsGrant = true
            });
        }
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<string> CreateTokenForUserAsync(AppDbContext db, Guid userId, string name)
    {
        var plaintext = $"{McpTokenService.TokenPrefixMarker}{Guid.NewGuid():N}{Guid.NewGuid():N}";
        db.McpTokens.Add(new McpToken
        {
            UserId = userId,
            Name = name,
            TokenPrefix = plaintext[..16],
            TokenHash = McpTokenService.ComputeSha256Hex(plaintext),
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(90)
        });
        await db.SaveChangesAsync();
        return plaintext;
    }
}
