namespace FinIzv.Domain.Common;

/// <summary>
/// Označava polje DTO-a koje se nikada ne šalje u MCP izlaz za chat (interni podaci, napomene, osjetljivi podaci).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NotForChatAttribute : Attribute;
