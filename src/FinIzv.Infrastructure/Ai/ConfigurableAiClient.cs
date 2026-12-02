using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace FinIzv.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";
    public string Provider { get; set; } = "Mock"; // Mock | OpenAI | Anthropic | Gemini
    public string? ApiKey { get; set; }
    public string? Model { get; set; }
    public string? BaseUrl { get; set; }
}

/// <summary>
/// Konfigurabilan AI klijent (Anthropic / OpenAI / Gemini / Mock) sa podrškom za zamjenu provajdera bez izmjene koda.
/// </summary>
public sealed class ConfigurableAiClient(
    IOptions<AiOptions> optionsAccessor,
    IHttpClientFactory httpClientFactory) : IAiClient
{
    private readonly AiOptions _options = optionsAccessor.Value;

    public string ProviderName => _options.Provider;

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        var provider = (_options.Provider ?? "Mock").Trim();

        if (string.Equals(provider, "Mock", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            return $"[Mock AI odgovor] Primljen zahtjev dužine {userPrompt.Length} znakova. Konfigurišite Ai:Provider i Ai:ApiKey za produkcijski LLM.";
        }

        if (string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase))
            return await CallOpenAiAsync(systemPrompt, userPrompt, ct);

        if (string.Equals(provider, "Anthropic", StringComparison.OrdinalIgnoreCase))
            return await CallAnthropicAsync(systemPrompt, userPrompt, ct);

        if (string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase))
            return await CallGeminiAsync(systemPrompt, userPrompt, ct);

        throw new InvalidOperationException($"Nepoznat AI provajder: {provider}");
    }

    private async Task<string> CallOpenAiAsync(string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient("AiClient");
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? "https://api.openai.com/v1" : _options.BaseUrl.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(_options.Model) ? "gpt-4o-mini" : _options.Model;

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        var payload = new
        {
            model,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }

    private async Task<string> CallAnthropicAsync(string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient("AiClient");
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? "https://api.anthropic.com/v1" : _options.BaseUrl.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(_options.Model) ? "claude-3-5-sonnet-latest" : _options.Model;

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/messages");
        req.Headers.Add("x-api-key", _options.ApiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        var payload = new
        {
            model,
            max_tokens = 2048,
            system = systemPrompt,
            messages = new[] { new { role = "user", content = userPrompt } }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
    }

    private async Task<string> CallGeminiAsync(string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient("AiClient");
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? "https://generativelanguage.googleapis.com/v1beta" : _options.BaseUrl.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(_options.Model) ? "gemini-2.0-flash" : _options.Model;

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/models/{model}:generateContent?key={Uri.EscapeDataString(_options.ApiKey!)}");
        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents = new[] { new { parts = new[] { new { text = userPrompt } } } }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? string.Empty;
    }
}
