using FinIzv.Api.Mcp;
using FinIzv.Domain.Common;
using Xunit;

namespace FinIzv.IntegrationTests;

public sealed class McpOutputTests
{
    private sealed record SampleRecord(
        string Naziv,
        [property: NotForChat] string TajnaNapomena,
        string DetaljUrl);

    [Fact]
    public void FormatResult_Strips_NotForChat_And_Preserves_Diacritics()
    {
        var item = new SampleRecord("Račun čćšžđ", "INTERNA_TAJNA_123", "https://example.local/1");
        var (json, rows) = McpOutput.FormatResult(item);

        Assert.Equal(1, rows);
        Assert.Contains("Račun čćšžđ", json);
        Assert.DoesNotContain("INTERNA_TAJNA_123", json);
        Assert.DoesNotContain("tajnaNapomena", json, StringComparison.OrdinalIgnoreCase);
        // Kod jednog zapisa ...Url ostaje
        Assert.Contains("detaljUrl", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FormatResult_Caps_Lists_At_500_Rows_And_Strips_Url_Fields()
    {
        var list = Enumerable.Range(1, 550)
            .Select(i => new SampleRecord($"Stavka {i}", "TAJNA", $"https://example.local/{i}"))
            .ToList();

        var (json, rows) = McpOutput.FormatResult(list);

        Assert.Equal(550, rows);
        Assert.Contains("suzi filter", json);
        Assert.DoesNotContain("TAJNA", json);
        Assert.DoesNotContain("detaljUrl", json, StringComparison.OrdinalIgnoreCase);
    }
}
