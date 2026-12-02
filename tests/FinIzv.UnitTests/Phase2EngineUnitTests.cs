using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using Xunit;

namespace FinIzv.UnitTests;

public sealed class Phase2EngineUnitTests
{
    [Fact]
    public void Aging_Computes_Exact_Fifo_Buckets_0_30_31_60_61_90_Over90()
    {
        var asOf = new DateOnly(2025, 12, 31);
        var entries = new List<LedgerEntry>
        {
            // Najstarija faktura (100 dana stara): 1.000 KM, uplata 400 KM pokriva dio -> 600 KM ostaje u 90+
            new() { AccountCode = "2110", PartnerName = "Kupac Alpha", PostingDate = new(2025, 9, 1), DueDate = new(2025, 9, 22), Debit = 1000m, Credit = 0m },
            // Faktura stara 70 dana: 500 KM -> 61-90
            new() { AccountCode = "2110", PartnerName = "Kupac Alpha", PostingDate = new(2025, 10, 1), DueDate = new(2025, 10, 22), Debit = 500m, Credit = 0m },
            // Faktura stara 40 dana: 300 KM -> 31-60
            new() { AccountCode = "2110", PartnerName = "Kupac Alpha", PostingDate = new(2025, 11, 1), DueDate = new(2025, 11, 21), Debit = 300m, Credit = 0m },
            // Faktura stara 10 dana: 200 KM -> 0-30
            new() { AccountCode = "2110", PartnerName = "Kupac Alpha", PostingDate = new(2025, 12, 1), DueDate = new(2025, 12, 21), Debit = 200m, Credit = 0m },
            // Uplata 400 KM
            new() { AccountCode = "2110", PartnerName = "Kupac Alpha", PostingDate = new(2025, 12, 15), Debit = 0m, Credit = 400m }
        };

        var aging = LedgerService.ComputeAgingPure(entries, isReceivables: true, asOf);

        Assert.Equal(200m, aging.Total0To30);
        Assert.Equal(300m, aging.Total31To60);
        Assert.Equal(500m, aging.Total61To90);
        Assert.Equal(600m, aging.TotalOver90);
        Assert.Equal(1600m, aging.GrandTotal);
    }

    [Fact]
    public void PolicyHeuristicExtractor_Parses_Depreciation_Fifo_And_Materiality()
    {
        const string text = """
            Poslovna politika za 2025. godinu.
            Amortizacija se obračunava linearno: građevinski objekti 5%, oprema 15%, računarska oprema 25%.
            Zalihe robe se vrednuju po FIFO metodi. Prihodi se priznaju u skladu sa MSFI 15.
            Prag materijalnosti za bilješke i reklasifikacije iznosi 5.000 KM.
            Primljeni i dati avansi se posebno iskazuju.
            """;

        var rules = AccountingPolicyService.ExtractRulesHeuristically(text);

        Assert.Contains("FIFO", rules.InventoryValuationMethod);
        Assert.Contains("MSFI 15", rules.RevenueRecognitionPolicy);
        Assert.Equal(5000m, rules.MaterialityThresholdBam);
        Assert.Contains(rules.DepreciationRules, d => d.AnnualRatePct == 5m);
        Assert.Contains(rules.DepreciationRules, d => d.AnnualRatePct == 15m);
        Assert.Contains(rules.DepreciationRules, d => d.AnnualRatePct == 25m);
        Assert.NotEmpty(rules.SpecificAccountRules);
    }
}
