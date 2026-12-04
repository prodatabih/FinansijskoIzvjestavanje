namespace FinIzv.Domain.Entities;

public enum AnomalyReviewStatus
{
    Open = 1,
    Reviewed = 2,
    Dismissed = 3
}

public enum BudgetVersionType
{
    Budget = 1,
    Reforecast = 2
}

public enum BudgetStatus
{
    Draft = 1,
    Approved = 2
}

public enum BudgetTargetType
{
    PnlCategory = 1,
    AccountPrefix = 2
}

public enum DimensionType
{
    ProfitCenter = 1,
    CostCenter = 2,
    Project = 3
}

public enum OverheadAllocationMethod
{
    RevenueShare = 1,
    Headcount = 2,
    FixedPercentage = 3
}

/// <summary>
/// Pravilo mapiranja konta (po prefiksu) u upravljačku P&amp;L kategoriju za firmu.
/// </summary>
public sealed class ManagementPnlRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string CategoryCode { get; set; } = string.Empty;
    public string CategoryLabel { get; set; } = string.Empty;
    public string AccountPrefix { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Revizorski trag pregleda detektovane anomalije (Otvoreno / Provjereno / Odbačeno uz komentar).
/// </summary>
public sealed class AnomalyReview
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public string AnomalyKey { get; set; } = string.Empty;
    public AnomalyReviewStatus Status { get; set; } = AnomalyReviewStatus.Reviewed;
    public string? Comment { get; set; }
    public Guid ReviewedByUserId { get; set; }
    public DateTimeOffset ReviewedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Konfiguracija semafor pragova (zeleno / žuto / crveno) za Executive KPI pokazatelje po firmi.
/// </summary>
public sealed class KpiThresholdConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string MetricKey { get; set; } = string.Empty;
    public bool HigherIsBetter { get; set; } = true;
    public decimal GreenThreshold { get; set; }
    public decimal YellowThreshold { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Verzija budžeta ili reforecast plana za firmu i fiskalnu godinu.
/// </summary>
public sealed class BudgetVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public int FiscalYear { get; set; }
    public string Name { get; set; } = string.Empty;
    public BudgetVersionType VersionType { get; set; } = BudgetVersionType.Budget;
    public BudgetStatus Status { get; set; } = BudgetStatus.Draft;
    public bool IsActive { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ApprovedAt { get; set; }
    public ICollection<BudgetLine> Lines { get; set; } = new List<BudgetLine>();
}

/// <summary>
/// Mjesečna stavka budžeta (Jan–Dec) po upravljačkoj P&amp;L kategoriji ili sintetičkom kontu.
/// </summary>
public sealed class BudgetLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BudgetVersionId { get; set; }
    public BudgetVersion BudgetVersion { get; set; } = null!;
    public Guid TenantId { get; set; }
    public BudgetTargetType TargetType { get; set; } = BudgetTargetType.PnlCategory;
    public string TargetCode { get; set; } = string.Empty;
    public string TargetLabel { get; set; } = string.Empty;
    public string? DimensionCode { get; set; }
    public decimal M01 { get; set; }
    public decimal M02 { get; set; }
    public decimal M03 { get; set; }
    public decimal M04 { get; set; }
    public decimal M05 { get; set; }
    public decimal M06 { get; set; }
    public decimal M07 { get; set; }
    public decimal M08 { get; set; }
    public decimal M09 { get; set; }
    public decimal M10 { get; set; }
    public decimal M11 { get; set; }
    public decimal M12 { get; set; }

    public decimal GetMonth(int month) => month switch
    {
        1 => M01, 2 => M02, 3 => M03, 4 => M04, 5 => M05, 6 => M06,
        7 => M07, 8 => M08, 9 => M09, 10 => M10, 11 => M11, 12 => M12,
        _ => 0m
    };

    public decimal AnnualTotal => M01 + M02 + M03 + M04 + M05 + M06 + M07 + M08 + M09 + M10 + M11 + M12;
}

/// <summary>
/// Sačuvani "Šta-ako" (What-If) simulacioni scenario direktora / kontrolera.
/// </summary>
public sealed class WhatIfScenario
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ParametersJson { get; set; } = "{}";
    public string ResultSummaryJson { get; set; } = "{}";
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Šifarnik profitnih centara, troškovnih centara i projekata za firmu.
/// </summary>
public sealed class ControllingDimension
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public DimensionType DimensionType { get; set; } = DimensionType.ProfitCenter;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal? Headcount { get; set; }
    public bool IsOverheadCenter { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Pravilo alokacije zajedničkih troškova (Overhead) sa troškovnih centara/konta na profitne centre.
/// </summary>
public sealed class OverheadAllocationRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? SourceCostCenter { get; set; }
    public string? SourceAccountPrefixes { get; set; }
    public OverheadAllocationMethod Method { get; set; } = OverheadAllocationMethod.RevenueShare;
    public string FixedWeightsJson { get; set; } = "{}";
    public bool IsActive { get; set; } = true;
}
