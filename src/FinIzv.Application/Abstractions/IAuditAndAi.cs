namespace FinIzv.Application.Abstractions;

/// <summary>
/// Upis revizijskih tragova u bazu podataka.
/// </summary>
public interface IAuditService
{
    Task LogAsync(
        string entityType,
        string entityId,
        string action,
        Guid? tenantId = null,
        string? reason = null,
        object? changes = null,
        CancellationToken ct = default);
}

/// <summary>
/// Konfigurabilna apstrakcija LLM provajdera (Anthropic / OpenAI / Gemini / Mock).
/// LLM nikada ne radi finansijske obračune — koristi se za semantičke zadatke i narative.
/// </summary>
public interface IAiClient
{
    string ProviderName { get; }
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
}
