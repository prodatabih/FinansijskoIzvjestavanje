using System.Reflection;
using FinIzv.Api.Mcp;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using ModelContextProtocol.Server;
using Xunit;

namespace FinIzv.IntegrationTests;

/// <summary>
/// Obavezni refleksijski test MCP pariteta (SKILL.md 4.9).
/// Novi endpoint bez MCP alata ili sa drugačijim pravima ruši build.
/// </summary>
public sealed class McpParityTests
{
    private static readonly Assembly ApiAssembly = typeof(McpRegistration).Assembly;

    [Fact]
    public void Every_Tool_Class_Is_Registered_In_McpServer()
    {
        var allToolClasses = ApiAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .ToList();

        Assert.NotEmpty(allToolClasses);

        foreach (var toolClass in allToolClasses)
        {
            Assert.True(
                McpRegistration.RegisteredToolTypes.Contains(toolClass),
                $"Klasa alata '{toolClass.Name}' nije registrovana u McpRegistration.RegisteredToolTypes.");
        }
    }

    [Fact]
    public void Controllers_And_McpTools_Maintain_Full_Parity()
    {
        var controllers = ApiAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

        var toolMethods = McpRegistration.RegisteredToolTypes
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null))
            .ToList();

        var mirrorsByAction = new Dictionary<(Type Controller, string Action), List<MethodInfo>>();

        // 1. Provjeri svaki MCP alat
        foreach (var toolMethod in toolMethods)
        {
            var toolAttr = toolMethod.GetCustomAttribute<McpServerToolAttribute>()!;
            var toolName = toolAttr.Name ?? toolMethod.Name;

            var mirrors = toolMethod.GetCustomAttributes<McpMirrorsAttribute>().ToList();
            var own = toolMethod.GetCustomAttribute<McpOwnAttribute>();

            Assert.True(
                mirrors.Count > 0 || own is not null,
                $"MCP alat '{toolName}' mora imati [McpMirrors(…)] ili [McpOwn(\"razlog\")].");

            if (own is not null)
            {
                Assert.True(
                    own.Reason.Trim().Length >= 10,
                    $"Razlog izuzeća za [McpOwn] na alatu '{toolName}' mora biti rečenica (najmanje 10 znakova).");
            }

            foreach (var mirror in mirrors)
            {
                var actionMethod = mirror.ControllerType.GetMethod(
                    mirror.ActionName,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

                Assert.True(
                    actionMethod is not null,
                    $"'{toolName}' — zrcali {mirror.ControllerType.Name}.{mirror.ActionName}, a ta akcija ne postoji.");

                // Javna akcija se ne smije zrcaliti
                var isAnonymous = actionMethod!.GetCustomAttribute<AllowAnonymousAttribute>() is not null
                                  || mirror.ControllerType.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
                Assert.False(
                    isAnonymous,
                    $"'{toolName}' zrcali {mirror.ControllerType.Name}.{mirror.ActionName}, ali javne akcije se označe sa [NoMcp].");

                // ReadOnly == akcija je GET
                var isHttpGet = actionMethod.GetCustomAttribute<HttpGetAttribute>() is not null;
                Assert.True(
                    toolAttr.ReadOnly == isHttpGet,
                    $"'{toolName}' — ReadOnly = {toolAttr.ReadOnly}, a {mirror.ControllerType.Name}.{mirror.ActionName} {(isHttpGet ? "je GET" : "nije GET")}.");

                // Skup prava alata == skup prava akcije
                var actionPerms = ExtractNormalizedPermissionGroups(mirror.ControllerType, actionMethod);
                var toolPerms = ExtractNormalizedPermissionGroups(toolMethod.DeclaringType!, toolMethod);

                Assert.True(
                    PermissionSetsEqual(actionPerms, toolPerms),
                    $"'{toolName}' — prava [{FormatGroups(toolPerms)}], a {mirror.ControllerType.Name}.{mirror.ActionName} traži [{FormatGroups(actionPerms)}]. Kopirajte atribut prava sa akcije.");

                var key = (mirror.ControllerType, mirror.ActionName);
                if (!mirrorsByAction.TryGetValue(key, out var list))
                {
                    list = new List<MethodInfo>();
                    mirrorsByAction[key] = list;
                }
                list.Add(toolMethod);
            }
        }

        // 2. Provjeri svaku akciju svakog kontrolera
        foreach (var controller in controllers)
        {
            var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .ToList();

            foreach (var action in actions)
            {
                var noMcp = action.GetCustomAttribute<NoMcpAttribute>();
                var hasMirror = mirrorsByAction.ContainsKey((controller, action.Name));

                Assert.True(
                    hasMirror || noMcp is not null,
                    $"{controller.Name}.{action.Name} — dodajte MCP alat sa [McpMirrors(…)] ili [NoMcp(\"razlog\")].");

                if (noMcp is not null)
                {
                    Assert.True(
                        noMcp.Reason.Trim().Length >= 10,
                        $"{controller.Name}.{action.Name} — Razlog izuzeća mora biti rečenica (najmanje 10 znakova).");
                }
            }
        }
    }

    private static List<HashSet<string>> ExtractNormalizedPermissionGroups(Type type, MethodInfo method)
    {
        var groups = new List<HashSet<string>>();

        void Collect(MemberInfo member)
        {
            foreach (var p in member.GetCustomAttributes<HasPermissionAttribute>(inherit: true))
                groups.Add(new HashSet<string>(StringComparer.Ordinal) { p.Permission });

            foreach (var any in member.GetCustomAttributes<HasAnyPermissionAttribute>(inherit: true))
                groups.Add(new HashSet<string>(any.PermissionsList, StringComparer.Ordinal));
        }

        Collect(type);
        Collect(method);

        return groups;
    }

    private static bool PermissionSetsEqual(List<HashSet<string>> a, List<HashSet<string>> b)
    {
        if (a.Count != b.Count) return false;
        var normA = a.Select(g => string.Join('|', g.OrderBy(x => x))).OrderBy(x => x).ToList();
        var normB = b.Select(g => string.Join('|', g.OrderBy(x => x))).OrderBy(x => x).ToList();
        return normA.SequenceEqual(normB, StringComparer.Ordinal);
    }

    private static string FormatGroups(List<HashSet<string>> groups) =>
        string.Join(" I ", groups.Select(g => string.Join(",", g.OrderBy(x => x))));
}
