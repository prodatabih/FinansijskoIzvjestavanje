namespace FinIzv.Domain.Entities;

public enum FiscalPeriodStatus
{
    Open = 1,
    Locked = 2
}

public enum ImportSourceType
{
    TrialBalance = 1,
    Ledger = 2
}

public enum TrialBalanceImportMode
{
    Cumulative = 1,
    Periodic = 2
}

public enum ValidationStatus
{
    Valid = 1,
    Warnings = 2,
    Invalid = 3
}

public enum StatementType
{
    BalanceSheet = 1,
    IncomeStatement = 2,
    CashFlowIndirect = 3,
    CashFlowDirect = 4,
    EquityChanges = 5
}

public enum SchemaLineType
{
    Header = 1,
    Detail = 2,
    Subtotal = 3,
    Total = 4
}

public enum SignConvention
{
    /// <summary>Aktiva / Rashodi: Saldo = Duguje - Potražuje.</summary>
    NetDebitMinusCredit = 1,

    /// <summary>Pasiva / Prihodi: Saldo = Potražuje - Duguje.</summary>
    NetCreditMinusDebit = 2,

    /// <summary>Samo dugovni zaključni saldo.</summary>
    DebitOnly = 3,

    /// <summary>Samo potražni zaključni saldo.</summary>
    CreditOnly = 4
}

public enum AccountMappingStatus
{
    Suggested = 1,
    Approved = 2
}

public enum ReportSnapshotStatus
{
    Draft = 1,
    Finalized = 2
}

/// <summary>
/// Fiskalni period klijenta (Month = 0 označava godišnji period, 1–12 mjesečni).
/// </summary>
public sealed class FiscalPeriod
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public int Year { get; set; }
    public int Month { get; set; } // 0 = godišnji, 1..12 = mjesečni
    public FiscalPeriodStatus Status { get; set; } = FiscalPeriodStatus.Open;
    public Guid? LockedByUserId { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayLabel => Month == 0 ? $"{Year} (Godišnji)" : $"{Year}-{Month:00}";
}

/// <summary>
/// Sačuvani šablon mapiranja kolona za uvoz fajlova iz eksternog ERP-a.
/// TenantId == null označava zajednički šablon servisa.
/// </summary>
public sealed class ImportTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ErpName { get; set; } = string.Empty;
    public ImportSourceType SourceType { get; set; } = ImportSourceType.TrialBalance;
    public string ColumnMappingJson { get; set; } = "{}";
    public string Delimiter { get; set; } = ";";
    public bool HasHeaderRow { get; set; } = true;
    public string DecimalSeparator { get; set; } = ",";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Zaglavlje jednog uvoza bruto bilansa sa determinističkim kontrolama ravnoteže i upozorenjima.
/// </summary>
public sealed class TrialBalanceImport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public Guid? TemplateId { get; set; }
    public TrialBalanceImportMode ImportMode { get; set; } = TrialBalanceImportMode.Cumulative;
    public string FileName { get; set; } = string.Empty;
    public Guid ImportedByUserId { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsBalanced { get; set; }
    public decimal TotalOpenDebit { get; set; }
    public decimal TotalOpenCredit { get; set; }
    public decimal TotalPeriodDebit { get; set; }
    public decimal TotalPeriodCredit { get; set; }
    public decimal TotalCloseDebit { get; set; }
    public decimal TotalCloseCredit { get; set; }

    public ValidationStatus ValidationStatus { get; set; } = ValidationStatus.Valid;
    public string ValidationIssuesJson { get; set; } = "[]";
    public bool IsActiveVersion { get; set; } = true;

    public ICollection<TrialBalanceLine> Lines { get; set; } = new List<TrialBalanceLine>();
}

/// <summary>
/// Pojedinačna stavka (konto) bruto bilansa — svi iznosi isključivo decimal(18,2).
/// </summary>
public sealed class TrialBalanceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ImportId { get; set; }
    public TrialBalanceImport Import { get; set; } = null!;
    public Guid TenantId { get; set; }
    public Guid FiscalPeriodId { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public decimal OpenDebit { get; set; }
    public decimal OpenCredit { get; set; }
    public decimal PeriodDebit { get; set; }
    public decimal PeriodCredit { get; set; }
    public decimal CloseDebit { get; set; }
    public decimal CloseCredit { get; set; }
}

/// <summary>
/// Verzionisana zakonska šema izvještaja (FBiH – FIA, RS – APIF, Brčko).
/// </summary>
public sealed class ReportSchema
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Jurisdiction Jurisdiction { get; set; }
    public StatementType StatementType { get; set; }
    public int ValidFromYear { get; set; } = 2024;
    public int? ValidToYear { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;

    public ICollection<ReportSchemaLine> Lines { get; set; } = new List<ReportSchemaLine>();
}

/// <summary>
/// Jedna AOP pozicija unutar zakonske šeme izvještaja.
/// </summary>
public sealed class ReportSchemaLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SchemaId { get; set; }
    public ReportSchema Schema { get; set; } = null!;
    public string AopCode { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public int IndentLevel { get; set; }
    public int SortOrder { get; set; }
    public SchemaLineType LineType { get; set; } = SchemaLineType.Detail;
    public SignConvention SignConvention { get; set; } = SignConvention.NetDebitMinusCredit;

    /// <summary>
    /// Deterministička formula za Subtotal/Total redove (npr. "002+003+004" ili "SUM(002..007)").
    /// Posebna oznaka "@NET_PROFIT" prenosi neto rezultat iz Bilansa uspjeha u kapital ako klase 5/6 nisu zatvorene.
    /// </summary>
    public string? FormulaExpression { get; set; }
}

/// <summary>
/// Pravilo mapiranja konta (tačna šifra ili prefiks sa '*') na AOP poziciju.
/// TenantId == null je sistemsko pravilo za entitet; TenantId != null je klijentski override.
/// </summary>
public sealed class AccountMapping
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public Guid SchemaId { get; set; }
    public ReportSchema Schema { get; set; } = null!;
    public Guid SchemaLineId { get; set; }
    public ReportSchemaLine SchemaLine { get; set; } = null!;
    public string AccountPattern { get; set; } = string.Empty; // npr. "20*" ili "2050"
    public AccountMappingStatus Status { get; set; } = AccountMappingStatus.Approved;
    public decimal? AiConfidence { get; set; }
    public string? AiRationale { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
}

/// <summary>
/// Nepromjenjiva verzionisana kopija generisanog ili finalizovanog finansijskog izvještaja.
/// </summary>
public sealed class ReportSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public Guid? CompareFiscalPeriodId { get; set; }
    public Guid SchemaId { get; set; }
    public StatementType StatementType { get; set; }
    public int Version { get; set; } = 1;
    public ReportSnapshotStatus Status { get; set; } = ReportSnapshotStatus.Draft;
    public bool IsBalanced { get; set; }
    public int UnmappedAccountsCount { get; set; }
    public string DataJson { get; set; } = "{}";
    public Guid CreatedByUserId { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinalizedAt { get; set; }
}
