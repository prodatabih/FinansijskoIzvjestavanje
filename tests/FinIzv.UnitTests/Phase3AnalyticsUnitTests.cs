using FinIzv.Application.Engine;
using FinIzv.Domain.Entities;
using Xunit;

namespace FinIzv.UnitTests;

/// <summary>
/// Jedinični testovi za sigurni read-only AnalyticalQueryDsl i bosanski NL-u-DSL parser (Faza 3).
/// </summary>
public sealed class Phase3AnalyticsUnitTests
{
    [Fact]
    public void ParseNaturalLanguageFallback_MarketingOver1000ByMonth_MapsAccurately()
    {
        var dsl = AnalyticalQueryDsl.ParseNaturalLanguageFallback(
            "Prikaži sve troškove marketinga preko 1.000 KM po mjesecima",
            jurisdiction: Jurisdiction.FBiH);

        Assert.Equal("ledger", dsl.Dataset);
        Assert.Equal("month", dsl.GroupBy);
        Assert.Contains("53", dsl.AccountPrefixes!);
        Assert.Equal(1000m, dsl.MinAmount);
    }

    [Fact]
    public void ParseNaturalLanguageFallback_Top5SuppliersByPartner_ExtractsLimitAndPrefix()
    {
        var dsl = AnalyticalQueryDsl.ParseNaturalLanguageFallback(
            "Koji su top 5 dobavljača po partneru?",
            jurisdiction: Jurisdiction.FBiH);

        Assert.Equal("ledger", dsl.Dataset);
        Assert.Equal("partner", dsl.GroupBy);
        Assert.Contains("43", dsl.AccountPrefixes!);
        Assert.Equal(5, dsl.Limit);
    }

    [Fact]
    public void ParseNaturalLanguageFallback_TrialBalanceByClassAndYear_ExtractsYear()
    {
        var dsl = AnalyticalQueryDsl.ParseNaturalLanguageFallback(
            "Prikaži stanje u bruto bilansu po klasama za 2025",
            jurisdiction: Jurisdiction.FBiH);

        Assert.Equal("trial_balance", dsl.Dataset);
        Assert.Equal("account_class", dsl.GroupBy);
        Assert.Equal(2025, dsl.Year);
    }

    [Fact]
    public void ParseNaturalLanguageFallback_JurisdictionDistinguishesFbihAndRsReceivablesAndCash()
    {
        var fbihRec = AnalyticalQueryDsl.ParseNaturalLanguageFallback("potraživanja od kupaca", jurisdiction: Jurisdiction.FBiH);
        var rsRec = AnalyticalQueryDsl.ParseNaturalLanguageFallback("potraživanja od kupaca", jurisdiction: Jurisdiction.RS);
        var fbihCash = AnalyticalQueryDsl.ParseNaturalLanguageFallback("stanje gotovine u banci", jurisdiction: Jurisdiction.FBiH);
        var rsCash = AnalyticalQueryDsl.ParseNaturalLanguageFallback("stanje gotovine u banci", jurisdiction: Jurisdiction.RS);

        Assert.Contains("21", fbihRec.AccountPrefixes!);
        Assert.Contains("20", rsRec.AccountPrefixes!);
        Assert.Contains("20", fbihCash.AccountPrefixes!);
        Assert.Contains("24", rsCash.AccountPrefixes!);
    }

    [Fact]
    public void Normalize_ClampsLimitAndSanitizesInvalidValues()
    {
        var raw = new AnalyticalQueryDsl(
            Dataset: "DROP TABLE tenants;",
            AccountPrefixes: ["53-0!", "   ", "530"],
            GroupBy: "month",
            Metric: "invalid_metric",
            SortDirection: "sideways",
            Limit: 99999);

        var norm = raw.Normalize();

        Assert.Equal("trial_balance", norm.Dataset);
        Assert.Equal("account", norm.GroupBy); // trial_balance ne podržava month
        Assert.Equal("net_balance", norm.Metric);
        Assert.Equal("desc", norm.SortDirection);
        Assert.Equal(500, norm.Limit);
        Assert.Equal(["530"], norm.AccountPrefixes);
    }
}
