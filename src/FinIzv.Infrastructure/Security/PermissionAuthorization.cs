using FinIzv.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace FinIzv.Infrastructure.Security;

/// <summary>
/// Traži tačno navedenu permisiju na akciji kontrolera ili MCP alatu.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "Perm:";

    public string Permission { get; }

    public HasPermissionAttribute(string permission)
    {
        Permission = permission;
        Policy = $"{PolicyPrefix}{permission}";
    }
}

/// <summary>
/// Traži bar jednu od navedenih permisija (logičko ILI). Više atributa na istom članu je logičko I.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasAnyPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "AnyPerm:";

    public IReadOnlyList<string> PermissionsList { get; }

    public HasAnyPermissionAttribute(params string[] permissions)
    {
        PermissionsList = permissions;
        Policy = $"{PolicyPrefix}{string.Join(',', permissions)}";
    }
}

public sealed record PermissionRequirement(IReadOnlyList<string> AnyOfPermissions) : IAuthorizationRequirement;

/// <summary>
/// Dinamički gradi authorization policy iz naziva permisije.
/// Nepoznata permisija ne pravi policy, kako tipfeler ne bi tiho zatvorio ili otvorio vrata.
/// </summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            var perm = policyName[HasPermissionAttribute.PolicyPrefix.Length..];
            if (!Permissions.Exists(perm))
                return Task.FromResult<AuthorizationPolicy?>(null);

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement([perm]))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        if (policyName.StartsWith(HasAnyPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            var raw = policyName[HasAnyPermissionAttribute.PolicyPrefix.Length..];
            var perms = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (perms.Length == 0 || perms.Any(p => !Permissions.Exists(p)))
                return Task.FromResult<AuthorizationPolicy?>(null);

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(perms))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User?.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        var userPermissions = context.User.FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.Ordinal);

        if (requirement.AnyOfPermissions.Any(userPermissions.Contains))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
