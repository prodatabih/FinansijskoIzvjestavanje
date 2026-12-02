using System.Data.Common;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FinIzv.Infrastructure.Persistence;

/// <summary>
/// Postavlja PostgreSQL sesijske postavke (app.all_tenants, app.allowed_tenants) na svakoj konekciji
/// kako bi nativne Row-Level Security (RLS) politike izolovale klijente na nivou baze podataka.
/// </summary>
public sealed class PostgresRlsConnectionInterceptor(IHttpContextAccessor httpContextAccessor) : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await ApplyRlsContextAsync(connection, cancellationToken);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ApplyRlsContextAsync(connection, CancellationToken.None).GetAwaiter().GetResult();
        base.ConnectionOpened(connection, eventData);
    }

    private async Task ApplyRlsContextAsync(DbConnection connection, CancellationToken ct)
    {
        var user = httpContextAccessor.HttpContext?.User;
        var hasAll = user?.Identity?.IsAuthenticated == true &&
                     user.FindAll(Permissions.ClaimType)
                         .Any(c => c.Value is Permissions.TenantsAllRead or Permissions.TenantsAllWrite);

        var allowedIds = user?.Identity?.IsAuthenticated == true
            ? string.Join(',', user.FindAll(AppUserClaimsPrincipalFactory.AllowedTenantClaimType).Select(c => c.Value))
            : string.Empty;

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT set_config('app.all_tenants', @all, false), set_config('app.allowed_tenants', @allowed, false);";

        var pAll = cmd.CreateParameter();
        pAll.ParameterName = "@all";
        pAll.Value = hasAll ? "true" : "false";
        cmd.Parameters.Add(pAll);

        var pAllowed = cmd.CreateParameter();
        pAllowed.ParameterName = "@allowed";
        pAllowed.Value = allowedIds;
        cmd.Parameters.Add(pAllowed);

        await cmd.ExecuteNonQueryAsync(ct);
    }
}
