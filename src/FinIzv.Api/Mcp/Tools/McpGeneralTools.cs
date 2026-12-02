using System.ComponentModel;
using FinIzv.Application.Abstractions;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpGeneralTools(McpToolRunner runner, ICurrentUser currentUser)
{
    [McpOwn("Alat bez ekrana koji chatu vraća današnji datum, prijavljenog korisnika i njegova prava.")]
    [McpServerTool(Name = "ko_sam_ja", ReadOnly = true, Title = "Ko sam ja")]
    [Description("Vraća današnji datum (ISO), ime i e-mail prijavljenog korisnika te listu njegovih permisija u aplikaciji.")]
    public Task<string> KoSamJa(CancellationToken ct = default) =>
        runner.RunAsync("ko_sam_ja", null, () => Task.FromResult(new
        {
            danasnjiDatum = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"),
            korisnik = new
            {
                ime = currentUser.FullName,
                email = currentUser.Email
            },
            permisije = currentUser.Permissions.OrderBy(p => p).ToArray()
        }), ct);
}
