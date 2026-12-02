using System.ComponentModel;
using System.Text.Json;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp;

/// <summary>
/// MCP Resursi za direktno referenciranje dokumenata u kontekst AI klijenata (Specifikacija 5.3).
/// </summary>
[McpServerResourceType]
public sealed class McpResources(
    AccountingPolicyService policyService,
    ManagementReportingService managementService)
{
    [HasPermission(Permissions.PoliciesAssignedRead)]
    [McpServerResource(UriTemplate = "firma://{firmaId}/politika/{godina}", Name = "Poslovna politika firme", MimeType = "application/json")]
    [Description("Aktivna poslovna i računovodstvena politika firme za odabranu fiskalnu godinu.")]
    public async Task<string> GetPolicyResource(Guid firmaId, int godina, CancellationToken ct = default)
    {
        var policy = await policyService.GetActiveForYearAsync(firmaId, godina, ct);
        return JsonSerializer.Serialize(policy ?? (object)new { poruka = "Poslovna politika nije unesena." }, McpOutput.Json);
    }

    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerResource(UriTemplate = "firma://{firmaId}/izvjestaji/{periodId}/sazetak", Name = "Sažetak finansijskog izvještaja", MimeType = "application/json")]
    [Description("Deterministički sažetak poslovanja (KPI, anomalije i izvršni zaključci) za firmu i fiskalni period.")]
    public async Task<string> GetPeriodSummaryResource(Guid firmaId, Guid periodId, CancellationToken ct = default)
    {
        var overview = await managementService.GetMonthlyOverviewAsync(firmaId, periodId, null, ct);
        return JsonSerializer.Serialize(overview, McpOutput.Json);
    }
}
