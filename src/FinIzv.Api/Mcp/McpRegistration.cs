using System.ComponentModel;
using System.Reflection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using FinIzv.Api.Mcp.Tools;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp;

public sealed record AvailableMcpToolDto(
    string Name,
    string Title,
    string Description,
    bool ReadOnly,
    bool Destructive);

/// <summary>
/// Centralna registracija MCP servera, uputa za AI klijente, ograničenja brzine (60/min) i dinamičkog popisa alata.
/// </summary>
public static class McpRegistration
{
    public const string McpPolicyName = "Mcp";
    public const string McpRateLimitPolicyName = "mcp";

    /// <summary>
    /// Jedini popis registrovanih klasa MCP alata — koristi ga i integracioni test pariteta.
    /// </summary>
    public static readonly IReadOnlyList<Type> RegisteredToolTypes =
    [
        typeof(McpGeneralTools),
        typeof(McpTenantTools),
        typeof(McpAuditTools),
        typeof(McpPeriodTools),
        typeof(McpImportTemplateTools),
        typeof(McpTrialBalanceTools),
        typeof(McpMappingTools),
        typeof(McpReportTools),
        typeof(McpPolicyTools),
        typeof(McpLedgerTools),
        typeof(McpManagementTools),
        typeof(McpAnalyticsTools),
        typeof(McpAdminTools),
        typeof(McpControllingTools),
        typeof(McpBudgetTools)
    ];

    public const string ServerInstructions = """
        Finansijsko izvještavanje vodi registar firmi, fiskalne periode, bruto bilanse, analitičke kartice konta, poslovne politike, AOP mapiranja (FBiH – FIA i RS – APIF), zakonske izvještaje (BS, BU, Cash Flow, Promjene na kapitalu, Bilješke), VIP mjesečne preglede, ad-hoc analitiku ("Pitaj podatke") i administraciju korisnika i uloga.
        Odgovaraj na bosanskom (ijekavica).
        Zapise korisniku navodi nazivom i oznakom (šifrom), a interne Id-eve ne prikazuj osim kad su potrebni za tehničku provjeru.
        Za današnji datum, prijavljenog korisnika i njegova prava pozovi alat ko_sam_ja.
        Nikada ne računaj sume, razlike, pokazatelje ili AOP pozicije napamet — oslanjaj se isključivo na determinističke podatke koje vraćaju alati.
        Kad alat odbije poziv zbog prava, ne pokušavaj zaobići drugim alatom.
        Liste su ograničene na najviše 500 redova — kad je rezultat skraćen, suzi filter.
        Prije SVAKOG alata koji upisuje, mijenja ili briše pokaži korisniku tačno šta se mijenja (staro i novo) i traži izričitu potvrdu. Bez potvrde ne pozivaj.
        """;

    public static IServiceCollection AddFinIzvMcp(this IServiceCollection services)
    {
        services.AddScoped<McpToolRunner>();
        services.AddScoped<McpToolCatalogService>();

        services.AddAuthorizationBuilder()
            .AddPolicy(McpPolicyName, policy =>
            {
                policy.AddAuthenticationSchemes(McpTokenAuthenticationHandler.SchemeName);
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new PermissionRequirement([Permissions.McpUse]));
            });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(McpRateLimitPolicyName, httpContext =>
            {
                var tokenKey = httpContext.User.FindFirst("mcp_token_id")?.Value
                               ?? httpContext.Connection.RemoteIpAddress?.ToString()
                               ?? "anon";

                return RateLimitPartition.GetFixedWindowLimiter(tokenKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        var mcpBuilder = services.AddMcpServer(o =>
            {
                o.ServerInfo = new()
                {
                    Name = "finizv",
                    Title = "Finansijsko izvještavanje",
                    Version = "1.0.0"
                };
                o.ServerInstructions = ServerInstructions;
            })
            .WithHttpTransport(o => o.Stateless = true)
            .AddAuthorizationFilters();

        mcpBuilder
            .WithTools<McpGeneralTools>(McpOutput.Json)
            .WithTools<McpTenantTools>(McpOutput.Json)
            .WithTools<McpAuditTools>(McpOutput.Json)
            .WithTools<McpPeriodTools>(McpOutput.Json)
            .WithTools<McpImportTemplateTools>(McpOutput.Json)
            .WithTools<McpTrialBalanceTools>(McpOutput.Json)
            .WithTools<McpMappingTools>(McpOutput.Json)
            .WithTools<McpReportTools>(McpOutput.Json)
            .WithTools<McpPolicyTools>(McpOutput.Json)
            .WithTools<McpLedgerTools>(McpOutput.Json)
            .WithTools<McpManagementTools>(McpOutput.Json)
            .WithTools<McpAnalyticsTools>(McpOutput.Json)
            .WithTools<McpAdminTools>(McpOutput.Json)
            .WithTools<McpControllingTools>(McpOutput.Json)
            .WithTools<McpBudgetTools>(McpOutput.Json)
            .WithPrompts<McpPrompts>()
            .WithResources<McpResources>();

        return services;
    }
}

/// <summary>
/// Računa listu MCP alata koje trenutni korisnik smije pozvati istom provjerom kao tools/list.
/// Koristi se na ekranu „Pristup iz chata“ (GET /api/v1/mcp/tools).
/// </summary>
public sealed class McpToolCatalogService(IAuthorizationService authorizationService)
{
    public async Task<IReadOnlyList<AvailableMcpToolDto>> GetAvailableForUserAsync(ClaimsPrincipal user)
    {
        var result = new List<AvailableMcpToolDto>();

        foreach (var toolType in McpRegistration.RegisteredToolTypes)
        {
            var classPolicies = ExtractPolicies(toolType);

            foreach (var method in toolType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                if (toolAttr is null) continue;

                var policies = classPolicies.Concat(ExtractPolicies(method)).ToList();
                var authorized = true;
                foreach (var policyName in policies)
                {
                    var authResult = await authorizationService.AuthorizeAsync(user, policyName);
                    if (!authResult.Succeeded)
                    {
                        authorized = false;
                        break;
                    }
                }

                if (!authorized) continue;

                var description = method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
                var isDestructive = !toolAttr.ReadOnly &&
                    method.GetCustomAttributes<McpMirrorsAttribute>().Any(m =>
                        m.ControllerType.GetMethod(m.ActionName)?.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpDeleteAttribute>() is not null);

                result.Add(new AvailableMcpToolDto(
                    Name: toolAttr.Name ?? method.Name,
                    Title: toolAttr.Title ?? toolAttr.Name ?? method.Name,
                    Description: description,
                    ReadOnly: toolAttr.ReadOnly,
                    Destructive: isDestructive));
            }
        }

        return result.OrderBy(t => t.ReadOnly ? 0 : 1).ThenBy(t => t.Name).ToList();
    }

    private static IEnumerable<string> ExtractPolicies(MemberInfo member) =>
        member.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Select(a => a.Policy)
            .Where(p => !string.IsNullOrWhiteSpace(p))!;
}
