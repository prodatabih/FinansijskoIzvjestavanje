using FinIzv.Api.Mcp;
using FinIzv.Application.Services;
using FinIzv.Domain.Common;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/policies")]
public sealed class PoliciesController(AccountingPolicyService policies) : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.PoliciesAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<AccountingPolicyDto>>> List(
        [FromQuery] Guid tenantId,
        CancellationToken ct = default)
    {
        return Ok(await policies.ListAsync(tenantId, ct));
    }

    [HttpGet("active")]
    [HasPermission(Permissions.PoliciesAssignedRead)]
    public async Task<ActionResult<AccountingPolicyDto?>> GetForYear(
        [FromQuery] Guid tenantId,
        [FromQuery] int fiscalYear,
        CancellationToken ct = default)
    {
        return Ok(await policies.GetActiveForYearAsync(tenantId, fiscalYear, ct));
    }

    [HttpPost]
    [HasPermission(Permissions.PoliciesAssignedWrite)]
    public async Task<ActionResult<AccountingPolicyDto>> SaveDraft(
        [FromBody] SaveAccountingPolicyRequest request,
        CancellationToken ct = default)
    {
        var saved = await policies.SaveDraftAsync(request, ct);
        return Created(string.Empty, saved);
    }

    [HttpPost("{policyId:guid}/approve")]
    [HasPermission(Permissions.PoliciesAssignedApprove)]
    public async Task<ActionResult<AccountingPolicyDto>> Approve(Guid policyId, CancellationToken ct = default)
    {
        return Ok(await policies.ApproveAsync(policyId, ct));
    }

    [HttpPost("upload")]
    [HasPermission(Permissions.PoliciesAssignedWrite)]
    [NoMcp("Učitavanje PDF/DOCX/MD/TXT dokumenta politike vrši se kroz aplikaciju; za tekstualni unos postoji alat sacuvaj_poslovnu_politiku.")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    public async Task<ActionResult<AccountingPolicyDto>> Upload(
        [FromForm] Guid tenantId,
        [FromForm] int fiscalYear,
        [FromForm] IFormFile file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite PDF, DOCX, MD ili TXT dokument poslovne politike.");

        await using var stream = file.OpenReadStream();
        var saved = await policies.UploadDocumentAsync(tenantId, fiscalYear, stream, file.FileName, ct);
        return Created(string.Empty, saved);
    }
}
