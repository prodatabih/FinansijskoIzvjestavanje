using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Entities;
using Xunit;

namespace FinIzv.UnitTests;

public sealed class AccountingEngineUnitTests
{
    [Fact]
    public void FormulaEvaluator_Computes_Sum_AddSub_Max0_Min0_And_SpecialVars()
    {
        var values = new Dictionary<string, decimal>
        {
            ["002"] = 1000.50m,
            ["003"] = 2500.25m,
            ["004"] = 500.25m,
            ["201"] = 50_000m,
            ["204"] = 38_000m,
            ["217"] = 1_200m
        };
        var order = new[] { "001", "002", "003", "004", "201", "204", "217" };

        Assert.Equal(4001.00m, FormulaEvaluator.Evaluate("SUM(002..004)", values, order));
        Assert.Equal(12_000m, FormulaEvaluator.Evaluate("201-204", values, order));
        Assert.Equal(10_800m, FormulaEvaluator.Evaluate("MAX0(201-204-217)", values, order));
        Assert.Equal(0m, FormulaEvaluator.Evaluate("MIN0(201-204-217)", values, order));
        Assert.Equal(500m, FormulaEvaluator.Evaluate("MIN0(204-201+11500)", values, order));
        Assert.Equal(9876.54m, FormulaEvaluator.Evaluate("@NET_PROFIT", values, order,
            new Dictionary<string, decimal> { ["@NET_PROFIT"] = 9876.54m }));
    }

    [Fact]
    public void AccountPatternMatcher_Prioritizes_Client_And_Longest_Prefix_And_Ignores_Unapproved()
    {
        var tenantId = Guid.NewGuid();
        var sysPrefix = new AccountMapping { TenantId = null, AccountPattern = "20*", Status = AccountMappingStatus.Approved };
        var sysLonger = new AccountMapping { TenantId = null, AccountPattern = "205*", Status = AccountMappingStatus.Approved };
        var clientPrefix = new AccountMapping { TenantId = tenantId, AccountPattern = "205*", Status = AccountMappingStatus.Approved };
        var clientSuggested = new AccountMapping { TenantId = tenantId, AccountPattern = "2050", Status = AccountMappingStatus.Suggested };

        var all = new[] { sysPrefix, sysLonger, clientPrefix, clientSuggested };

        // Nepotvrđeno (Suggested) pravilo se ignoriše; klijentski prefiks pobjeđuje sistemski
        var matched = AccountPatternMatcher.Match("2050", all, tenantId);
        Assert.Same(clientPrefix, matched);

        // Za drugu firmu sistemski duži prefiks (205*) pobjeđuje kraći (20*)
        var matchedOther = AccountPatternMatcher.Match("2050", all, Guid.NewGuid());
        Assert.Same(sysLonger, matchedOther);
    }

    [Fact]
    public void TrialBalanceValidator_Detects_Unbalanced_Duplicates_And_Jurisdiction_Warnings()
    {
        // FBiH: potražni saldo na gotovini 2050 je upozorenje, a ravnoteža prolazi
        var fbihRows = new[]
        {
            new ParsedTrialBalanceRow("2050", "Transakcijski račun", 0, 0, 0, 0, 0, 500m),
            new ParsedTrialBalanceRow("2110", "Kupci", 0, 0, 0, 0, 500m, 0)
        };
        var fbihRes = TrialBalanceValidator.Validate(fbihRows, Jurisdiction.FBiH);
        Assert.True(fbihRes.IsBalanced);
        Assert.Equal(ValidationStatus.Warnings, fbihRes.Status);
        Assert.Contains(fbihRes.Issues, i => i.Code == "ILLOGICAL_CASH_CREDIT" && i.AccountCode == "2050");

        // RS: potražni saldo na 2410 (gotovina u RS) je upozorenje, dok 2010 (kupci u RS) nije gotovina
        var rsRows = new[]
        {
            new ParsedTrialBalanceRow("2410", "Žiro račun RS", 0, 0, 0, 0, 0, 300m),
            new ParsedTrialBalanceRow("2010", "Kupci u zemlji RS", 0, 0, 0, 0, 300m, 0)
        };
        var rsRes = TrialBalanceValidator.Validate(rsRows, Jurisdiction.RS);
        Assert.True(rsRes.IsBalanced);
        Assert.Contains(rsRes.Issues, i => i.Code == "ILLOGICAL_CASH_CREDIT" && i.AccountCode == "2410");

        // Neravnoteža + duplikat -> Invalid
        var badRows = new[]
        {
            new ParsedTrialBalanceRow("2050", "Banka", 0, 0, 0, 0, 1000m, 0),
            new ParsedTrialBalanceRow("2050", "Banka duplikat", 0, 0, 0, 0, 100m, 0)
        };
        var badRes = TrialBalanceValidator.Validate(badRows, Jurisdiction.FBiH);
        Assert.False(badRes.IsBalanced);
        Assert.Equal(ValidationStatus.Invalid, badRes.Status);
        Assert.Contains(badRes.Issues, i => i.Code == "DUPLICATE_ACCOUNT");
        Assert.Contains(badRes.Issues, i => i.Code == "CLOSE_UNBALANCED");
    }
}
