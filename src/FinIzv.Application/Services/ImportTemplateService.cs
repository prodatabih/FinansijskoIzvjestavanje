using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record ImportTemplateDto(
    Guid Id,
    Guid? TenantId,
    string Name,
    string ErpName,
    ImportSourceType SourceType,
    TrialBalanceColumnMap ColumnMap,
    string Delimiter,
    bool HasHeaderRow,
    string DecimalSeparator,
    DateTimeOffset CreatedAt);

public sealed record CreateImportTemplateRequest(
    Guid? TenantId,
    string Name,
    string ErpName,
    ImportSourceType SourceType,
    TrialBalanceColumnMap ColumnMap,
    string Delimiter = ";",
    bool HasHeaderRow = true,
    string DecimalSeparator = ",");

/// <summary>
/// Upravljanje sačuvanim ERP šablonima mapiranja kolona za uvoz bruto bilansa i kartica.
/// </summary>
public sealed class ImportTemplateService(
    IAppDbContext db,
    ITenantScopeService tenantScope,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<IReadOnlyList<ImportTemplateDto>> ListAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        if (tenantId.HasValue && !await tenantScope.CanAccessTenantAsync(tenantId.Value, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var query = db.ImportTemplates.AsNoTracking();
        if (tenantId.HasValue)
            query = query.Where(t => t.TenantId == null || t.TenantId == tenantId.Value);
        else
        {
            var scope = await tenantScope.GetScopeAsync(ct);
            if (!scope.HasAllTenants)
            {
                var ids = scope.AllowedTenantIds.ToList();
                query = query.Where(t => t.TenantId == null || (t.TenantId != null && ids.Contains(t.TenantId.Value)));
            }
        }

        var items = await query.OrderBy(t => t.Name).ToListAsync(ct);
        return items.Select(ToDto).ToList();
    }

    public async Task<ImportTemplateDto> CreateAsync(CreateImportTemplateRequest request, CancellationToken ct = default)
    {
        if (request.TenantId.HasValue && !await tenantScope.CanAccessTenantAsync(request.TenantId.Value, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 120)
            throw DomainException.Validation("TEMPLATE_NAME_INVALID", "Naziv šablona je obavezan (najviše 120 znakova).");

        if (string.IsNullOrWhiteSpace(request.ErpName) || request.ErpName.Trim().Length > 80)
            throw DomainException.Validation("TEMPLATE_ERP_INVALID", "Naziv ERP sistema je obavezan.");

        var entity = new ImportTemplate
        {
            TenantId = request.TenantId,
            Name = request.Name.Trim(),
            ErpName = request.ErpName.Trim(),
            SourceType = request.SourceType,
            ColumnMappingJson = JsonSerializer.Serialize(request.ColumnMap ?? new TrialBalanceColumnMap(), JsonOpts),
            Delimiter = string.IsNullOrEmpty(request.Delimiter) ? ";" : request.Delimiter,
            HasHeaderRow = request.HasHeaderRow,
            DecimalSeparator = request.DecimalSeparator is "." or "," ? request.DecimalSeparator : ",",
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ImportTemplates.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("ImportTemplate", entity.Id.ToString(), "Created", entity.TenantId,
            changes: new { entity.Name, entity.ErpName, entity.SourceType }, ct: ct);

        return ToDto(entity);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await db.ImportTemplates.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw DomainException.NotFound("TEMPLATE_NOT_FOUND", "Šablon uvoza nije pronađen.");

        if (entity.TenantId.HasValue && !await tenantScope.CanAccessTenantAsync(entity.TenantId.Value, ct))
            throw DomainException.NotFound("TEMPLATE_NOT_FOUND", "Šablon uvoza nije pronađen.");

        db.ImportTemplates.Remove(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("ImportTemplate", id.ToString(), "Deleted", entity.TenantId,
            changes: new { entity.Name }, ct: ct);

        return true;
    }

    internal static TrialBalanceColumnMap DeserializeMap(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<TrialBalanceColumnMap>(json, JsonOpts) ?? new TrialBalanceColumnMap();
        }
        catch
        {
            return new TrialBalanceColumnMap();
        }
    }

    private static ImportTemplateDto ToDto(ImportTemplate t) => new(
        t.Id, t.TenantId, t.Name, t.ErpName, t.SourceType,
        DeserializeMap(t.ColumnMappingJson), t.Delimiter, t.HasHeaderRow, t.DecimalSeparator, t.CreatedAt);
}
