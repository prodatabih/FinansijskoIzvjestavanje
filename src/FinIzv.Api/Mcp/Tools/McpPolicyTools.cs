using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpPolicyTools(McpToolRunner runner, AccountingPolicyService policies)
{
    [McpMirrors(typeof(PoliciesController), nameof(PoliciesController.List))]
    [HasPermission(Permissions.PoliciesAssignedRead)]
    [McpServerTool(Name = "poslovne_politike", ReadOnly = true, Title = "Poslovne politike")]
    [Description("Vraća sve verzije poslovnih i računovodstvenih politika klijenta po fiskalnim godinama.")]
    public Task<string> PoslovnePolitike(
        [Description("Id firme (GUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("poslovne_politike", new { firmaId }, () => policies.ListAsync(firmaId, ct), ct);

    [McpMirrors(typeof(PoliciesController), nameof(PoliciesController.GetForYear))]
    [HasPermission(Permissions.PoliciesAssignedRead)]
    [McpServerTool(Name = "poslovna_politika", ReadOnly = true, Title = "Aktivna poslovna politika")]
    [Description("Vraća aktivnu poslovnu politiku i ekstrahovana računovodstvena pravila (amortizacija, zalihe, prihodi, prag materijalnosti) za firmu i godinu.")]
    public Task<string> PoslovnaPolitika(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina (npr. 2025).")] int godina,
        CancellationToken ct = default) =>
        runner.RunAsync("poslovna_politika", new { firmaId, godina }, () => policies.GetActiveForYearAsync(firmaId, godina, ct), ct);

    [McpMirrors(typeof(PoliciesController), nameof(PoliciesController.SaveDraft))]
    [HasPermission(Permissions.PoliciesAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_poslovnu_politiku", ReadOnly = false, Title = "Sačuvaj nacrt poslovne politike")]
    [Description("Čuva novu verziju teksta poslovne politike i pokreće ekstrakciju računovodstvenih pravila. Prije poziva pokaži korisniku firmu, godinu i sažetak teksta i traži izričitu potvrdu.")]
    public Task<string> SacuvajPoslovnuPolitiku(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina (npr. 2025).")] int godina,
        [Description("Tekst poslovne i računovodstvene politike.")] string tekst,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_poslovnu_politiku", new { firmaId, godina, duzinaTeksta = tekst.Length },
            () => policies.SaveDraftAsync(new SaveAccountingPolicyRequest(firmaId, godina, tekst), ct), ct);

    [McpMirrors(typeof(PoliciesController), nameof(PoliciesController.Approve))]
    [HasPermission(Permissions.PoliciesAssignedApprove)]
    [McpServerTool(Name = "odobri_poslovnu_politiku", ReadOnly = false, Title = "Odobri poslovnu politiku")]
    [Description("Odobrava nacrt poslovne politike i ekstrahovana pravila za zvaničnu primjenu u Bilješkama uz FI. Prije poziva pokaži korisniku verziju i pravila i traži izričitu potvrdu.")]
    public Task<string> OdobriPoslovnuPolitiku(
        [Description("Id poslovne politike (GUID).")] Guid politikaId,
        CancellationToken ct = default) =>
        runner.RunAsync("odobri_poslovnu_politiku", new { politikaId }, () => policies.ApproveAsync(politikaId, ct), ct);
}
