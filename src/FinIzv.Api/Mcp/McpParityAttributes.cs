namespace FinIzv.Api.Mcp;

/// <summary>
/// Povezuje MCP alat sa akcijom REST kontrolera koju zrcali (provjerava se CI testom pariteta).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class McpMirrorsAttribute(Type controllerType, string actionName) : Attribute
{
    public Type ControllerType { get; } = controllerType;
    public string ActionName { get; } = actionName;
}

/// <summary>
/// Označava akciju REST kontrolera koja iz opravdanog razloga nema MCP alat (razlog mora biti rečenica >= 10 znakova).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoMcpAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Označava MCP alat bez odgovarajuće akcije kontrolera (npr. ko_sam_ja).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class McpOwnAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
