/**
 * API klijent sa RFC 7807 ProblemDetails obradom, mapiranjem poruka po kodu i X-Correlation-Id praćenjem.
 */
export class ApiError extends Error {
  status: number;
  code: string;
  correlationId?: string;

  constructor(status: number, code: string, message: string, correlationId?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.correlationId = correlationId;
  }
}

const MESSAGES_BY_CODE: Record<string, string> = {
  SESSION_EXPIRED: 'Sesija je istekla — prijavite se ponovo.',
  INVALID_CREDENTIALS: 'Neispravan e-mail ili lozinka.',
  FORBIDDEN: 'Nemate pravo za ovu radnju.',
  TENANT_CODE_EXISTS: 'Šifra firme već postoji — izaberite drugu.',
  TENANT_JIB_EXISTS: 'JIB već postoji u registru firmi.',
  TENANT_NOT_FOUND: 'Firma nije pronađena.',
  TOKEN_LIMIT_REACHED: 'Dosegnut je limit od 10 aktivnih tokena. Opozovite neki stari token.',
  PASSWORD_CHANGE_REQUIRED: 'Prije nastavka rada morate promijeniti lozinku.',
  PERIOD_EXISTS: 'Odabrani fiskalni period već postoji za ovu firmu.',
  PERIOD_LOCKED: 'Fiskalni period je zaključan. Otključajte period prije izmjena.',
  NO_TRIAL_BALANCE: 'Za odabrani period još nije uvezen bruto bilans.',
  UNMAPPED_ACCOUNTS_EXIST: 'Finalizacija je blokirana jer postoje nemapirana konta sa saldom različitim od nule.',
  BALANCE_SHEET_UNBALANCED: 'Finalizacija je blokirana jer Aktiva i Pasiva nisu u ravnoteži.',
  TRIAL_BALANCE_UNBALANCED: 'Finalizacija nije dozvoljena jer bruto bilans nije u ravnoteži.',
  MISSING_ACCOUNT_COLUMN: 'U fajlu nije pronađena kolona za šifru konta. Provjerite zaglavlje ili ERP šablon.',
  UNSUPPORTED_FILE_FORMAT: 'Podržani formati su XLSX, CSV i XML.',
  INTERNAL_SERVER_ERROR: 'Došlo je do neočekivane greške na serveru. Pokušajte ponovo.',
};

type SessionExpiredListener = () => void;
let onSessionExpired: SessionExpiredListener | null = null;

export function registerSessionExpiredHandler(handler: SessionExpiredListener) {
  onSessionExpired = handler;
}

export async function apiFetch<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(path, {
      credentials: 'same-origin',
      ...init,
      headers: {
        ...(init?.body && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
        ...init?.headers,
      },
    });
  } catch {
    throw new ApiError(0, 'NETWORK_ERROR', 'Nije moguće uspostaviti vezu sa serverom. Provjerite mrežu i pokušajte ponovo.');
  }

  const headerCorrId = response.headers.get('X-Correlation-Id') ?? undefined;

  if (!response.ok) {
    let code = `HTTP_${response.status}`;
    let detail = 'Zahtjev nije uspio. Pokušajte ponovo.';
    let correlationId = headerCorrId;

    try {
      const problem = await response.json();
      if (problem && typeof problem === 'object') {
        if (typeof problem.code === 'string') code = problem.code;
        if (typeof problem.detail === 'string' && problem.detail.trim()) detail = problem.detail;
        if (typeof problem.correlationId === 'string') correlationId = problem.correlationId;
      }
    } catch {
      // odgovor nije JSON ProblemDetails
    }

    if (response.status === 401 && path !== '/api/v1/auth/login' && path !== '/api/v1/auth/me') {
      onSessionExpired?.();
    }

    const mapped = MESSAGES_BY_CODE[code] ?? detail;
    throw new ApiError(response.status, code, mapped, correlationId);
  }

  if (response.status === 204) {
    return null as T;
  }

  const text = await response.text();
  if (!text.trim()) {
    return null as T;
  }

  return JSON.parse(text) as T;
}

/** Pravilo ponavljanja (SKILL.md 5): 4xx se ne ponavljaju, mreža i 5xx dobijaju 2 pokušaja */
export function shouldRetryQuery(failureCount: number, error: unknown): boolean {
  if (failureCount >= 2) return false;
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
    return false;
  }
  return true;
}

/** Čita lokalni fajl u base64 string (radi pouzdano i kroz Preview proxy i ako je fajl otvoren u Excelu). */
export async function fileToBase64(file: File): Promise<string> {
  const buf = await file.arrayBuffer();
  const bytes = new Uint8Array(buf);
  const chunkSize = 0x8000;
  let binary = '';
  for (let i = 0; i < bytes.length; i += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunkSize));
  }
  return btoa(binary);
}

// Tipovi API odgovora
export interface CurrentUser {
  id: string;
  email: string;
  fullName: string;
  mustChangePassword: boolean;
  isLinkedToProfile: boolean;
  permissions: string[];
  maxTenantsAllowed?: number;
}

export interface ForgotPasswordResponse {
  sent: boolean;
  smtpConfigured: boolean;
  message: string;
}

export type Jurisdiction = 'FBiH' | 'RS' | 'BrckoDistrikt';
export type EntitySizeCategory = 'Micro' | 'Small' | 'Medium' | 'Large';

export interface TenantItem {
  id: string;
  code: string;
  name: string;
  taxIdJib: string;
  jurisdiction: Jurisdiction;
  sizeCategory: EntitySizeCategory;
  isVatPayer: boolean;
  currency: string;
  isVip: boolean;
  isActive: boolean;
  internalNotes?: string | null;
  createdAt: string;
}

export interface McpTokenItem {
  id: string;
  name: string;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
  lastUsedAt?: string | null;
  revokedAt?: string | null;
  status: 'aktivan' | 'opozvan' | 'istekao';
}

export interface CreatedMcpToken {
  id: string;
  name: string;
  plaintextToken: string;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
}

export interface AvailableMcpTool {
  name: string;
  title: string;
  description: string;
  readOnly: boolean;
  destructive: boolean;
}

export interface McpCallItem {
  id: string;
  calledAt: string;
  userEmail: string;
  tokenName?: string | null;
  toolName: string;
  argumentsJson: string;
  durationMs: number;
  rowCount: number;
  outcome: string;
  correlationId?: string | null;
}

export interface AuditLogItem {
  id: string;
  occurredAt: string;
  userEmail?: string | null;
  tenantId?: string | null;
  entityType: string;
  entityId: string;
  action: string;
  reason?: string | null;
  changesJson?: string | null;
  correlationId?: string | null;
}

// ─── Faza 1 tipovi ────────────────────────────────────────────────────────────────────────

export type FiscalPeriodStatus = 'Open' | 'Locked';
export type StatementType = 'BalanceSheet' | 'IncomeStatement';
export type ValidationStatus = 'Valid' | 'Warnings' | 'Invalid';

export interface FiscalPeriodItem {
  id: string;
  tenantId: string;
  year: number;
  month: number;
  label: string;
  status: FiscalPeriodStatus;
  lockedAt?: string | null;
  createdAt: string;
}

export interface ImportTemplateItem {
  id: string;
  tenantId?: string | null;
  name: string;
  erpName: string;
  sourceType: 'TrialBalance' | 'Ledger';
  delimiter: string;
  hasHeaderRow: boolean;
  decimalSeparator: string;
  createdAt: string;
}

export interface TrialBalanceValidationIssue {
  severity: 'error' | 'warning';
  code: string;
  accountCode?: string | null;
  message: string;
}

export interface TrialBalanceImportSummary {
  id: string;
  tenantId: string;
  fiscalPeriodId: string;
  periodLabel: string;
  importMode: 'Cumulative' | 'Periodic';
  fileName: string;
  importedAt: string;
  isBalanced: boolean;
  validationStatus: ValidationStatus;
  totalOpenDebit: number;
  totalOpenCredit: number;
  totalPeriodDebit: number;
  totalPeriodCredit: number;
  totalCloseDebit: number;
  totalCloseCredit: number;
  isActiveVersion: boolean;
  lineCount: number;
  issues: TrialBalanceValidationIssue[];
}

export interface TrialBalanceLineItem {
  id: string;
  accountCode: string;
  accountName: string;
  openDebit: number;
  openCredit: number;
  periodDebit: number;
  periodCredit: number;
  closeDebit: number;
  closeCredit: number;
}

export interface ActiveTrialBalance {
  import: TrialBalanceImportSummary | null;
  lines: TrialBalanceLineItem[];
}

export interface ReportSchemaSummary {
  id: string;
  code: string;
  name: string;
  jurisdiction: Jurisdiction;
  statementType: StatementType;
  validFromYear: number;
  validToYear?: number | null;
  version: number;
  isActive: boolean;
}

export interface ReportSchemaLineItem {
  id: string;
  aopCode: string;
  label: string;
  section: string;
  indentLevel: number;
  sortOrder: number;
  lineType: 'Header' | 'Detail' | 'Subtotal' | 'Total';
  formulaExpression?: string | null;
}

export interface ReportSchemaDetail {
  schema: ReportSchemaSummary;
  lines: ReportSchemaLineItem[];
}

export interface AccountMappingItem {
  id: string;
  tenantId?: string | null;
  isClientOverride: boolean;
  schemaId: string;
  schemaLineId: string;
  aopCode: string;
  aopLabel: string;
  accountPattern: string;
  status: 'Suggested' | 'Approved';
  aiConfidence?: number | null;
  aiRationale?: string | null;
  approvedAt?: string | null;
}

export interface UnmappedAccountItem {
  accountCode: string;
  accountName: string;
  closeDebit: number;
  closeCredit: number;
  netBalance: number;
}

export interface AccountContributionItem {
  accountCode: string;
  accountName: string;
  currentAmount: number;
  compareAmount: number;
}

export interface ComputedStatementLine {
  aopCode: string;
  label: string;
  section: string;
  indentLevel: number;
  lineType: 'Header' | 'Detail' | 'Subtotal' | 'Total';
  formulaExpression?: string | null;
  currentAmount: number;
  compareAmount?: number | null;
  changeAmount?: number | null;
  changePercent?: number | null;
  accounts: AccountContributionItem[];
}

export interface FinancialStatementResult {
  tenantId: string;
  tenantName: string;
  tenantJib: string;
  jurisdiction: Jurisdiction;
  currency: string;
  fiscalPeriodId: string;
  periodLabel: string;
  compareFiscalPeriodId?: string | null;
  comparePeriodLabel?: string | null;
  schemaId: string;
  schemaCode: string;
  schemaName: string;
  statementType: StatementType;
  isTrialBalanceBalanced: boolean;
  isStatementBalanced: boolean;
  totalAssets?: number | null;
  totalLiabilitiesAndEquity?: number | null;
  balanceDifference?: number | null;
  computedNetProfitCarryOver?: number | null;
  unmappedAccountsCount: number;
  unmappedAccounts: UnmappedAccountItem[];
  lines: ComputedStatementLine[];
  computedAt: string;
}

export interface ReportSnapshotItem {
  id: string;
  tenantId: string;
  fiscalPeriodId: string;
  periodLabel: string;
  compareFiscalPeriodId?: string | null;
  schemaId: string;
  statementType: StatementType;
  version: number;
  status: 'Draft' | 'Finalized';
  isBalanced: boolean;
  unmappedAccountsCount: number;
  createdAt: string;
  finalizedAt?: string | null;
}

// ─── Faza 2 tipovi ────────────────────────────────────────────────────────────────────────

export interface DepreciationRule {
  assetGroup: string;
  method: string;
  annualRatePct: number;
}

export interface PolicyRulesProfile {
  depreciationRules: DepreciationRule[];
  inventoryValuationMethod: string;
  revenueRecognitionPolicy: string;
  materialityThresholdBam?: number | null;
  specificAccountRules: string[];
}

export interface AccountingPolicyItem {
  id: string;
  tenantId: string;
  fiscalYear: number;
  version: number;
  fileName?: string | null;
  rawText: string;
  extractedRules: PolicyRulesProfile;
  status: 'Draft' | 'Approved';
  createdAt: string;
  approvedAt?: string | null;
}

export interface LedgerEntryItem {
  id: string;
  accountCode: string;
  postingDate: string;
  documentDate?: string | null;
  dueDate?: string | null;
  documentNumber: string;
  partnerId?: string | null;
  partnerName?: string | null;
  description: string;
  debit: number;
  credit: number;
  runningBalance: number;
}

export interface LedgerImportSummary {
  tenantId: string;
  fiscalPeriodId: string;
  fileName: string;
  importedCount: number;
  totalDebit: number;
  totalCredit: number;
  distinctAccounts: number;
  distinctPartners: number;
  generatedTrialBalancesCount?: number;
  generatedTrialBalancePeriods?: string[] | null;
}

export interface BulkCreatePeriodsResult {
  createdCount: number;
  skippedExistingCount: number;
  createdPeriods: FiscalPeriodItem[];
}

export interface AgingPartnerRow {
  partnerName: string;
  bucket0To30: number;
  bucket31To60: number;
  bucket61To90: number;
  bucketOver90: number;
  totalOpen: number;
}

export interface AgingSummary {
  side: 'Receivables' | 'Payables';
  asOfDate: string;
  total0To30: number;
  total31To60: number;
  total61To90: number;
  totalOver90: number;
  grandTotal: number;
  partners: AgingPartnerRow[];
}

export interface TopPartner {
  partnerName: string;
  partnerId?: string | null;
  totalDebit: number;
  totalCredit: number;
  netBalance: number;
  transactionCount: number;
}

export interface CashFlowLine {
  code: string;
  label: string;
  section: string;
  isSubtotal: boolean;
  amount: number;
}

export interface CashFlowResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  comparePeriodLabel?: string | null;
  method: 'Indirect' | 'Direct';
  operatingCashFlow: number;
  investingCashFlow: number;
  financingCashFlow: number;
  netCashChange: number;
  openingCashBalance: number;
  closingCashBalance: number;
  expectedClosingCash: number;
  isCashReconciled: boolean;
  reconciliationDifference: number;
  lines: CashFlowLine[];
}

export interface EquityChangeRow {
  description: string;
  shareCapital: number;
  reserves: number;
  retainedEarnings: number;
  accumulatedLoss: number;
  currentResult: number;
  totalEquity: number;
}

export interface EquityChangesResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  comparePeriodLabel?: string | null;
  openingTotalEquity: number;
  closingTotalEquity: number;
  rows: EquityChangeRow[];
}

export interface KpiMetric {
  key: string;
  label: string;
  currentValue?: number | null;
  previousValue?: number | null;
  changePct?: number | null;
  unit: 'currency' | 'percent' | 'ratio' | 'days';
}

export interface KpiSummary {
  revenue: number;
  expenses: number;
  grossProfit: number;
  grossMarginPct?: number | null;
  ebitda: number;
  ebitdaMarginPct?: number | null;
  netResult: number;
  netMarginPct?: number | null;
  cashBalance: number;
  receivablesBalance: number;
  payablesBalance: number;
  currentLiquidityRatio?: number | null;
  debtToAssetsPct?: number | null;
  dsoDays?: number | null;
  dpoDays?: number | null;
  cards: KpiMetric[];
}

export interface AccountingAnomaly {
  severity: 'high' | 'medium' | 'low';
  category: string;
  accountCode?: string | null;
  title: string;
  explanation: string;
  currentAmount?: number | null;
  previousAmount?: number | null;
  deviationPct?: number | null;
}

export interface ExpenseCategoryVariance {
  aopCode: string;
  label: string;
  currentAmount: number;
  previousAmount?: number | null;
  varianceAmount?: number | null;
  variancePct?: number | null;
}

export interface MonthlyOverview {
  tenantId: string;
  tenantName: string;
  tenantJib: string;
  currency: string;
  isVip: boolean;
  fiscalPeriodId: string;
  periodLabel: string;
  comparePeriodLabel?: string | null;
  kpis: KpiSummary;
  topExpenseCategories: ExpenseCategoryVariance[];
  receivablesAging?: AgingSummary | null;
  topCustomers: TopPartner[];
  topSuppliers: TopPartner[];
  anomalies: AccountingAnomaly[];
  executiveSummaryBullets: string[];
  generatedAt: string;
}

export interface FinancialNotesItem {
  id: string;
  tenantId: string;
  fiscalPeriodId: string;
  periodLabel: string;
  version: number;
  markdownContent: string;
  status: 'Draft' | 'Approved';
  createdAt: string;
  updatedAt: string;
}

// ─── Faza 3 tipovi ────────────────────────────────────────────────────────────────────────

export interface AnalyticalQueryDsl {
  dataset: 'trial_balance' | 'ledger';
  fiscalPeriodId?: string | null;
  year?: number | null;
  accountPrefixes?: string[] | null;
  partnerContains?: string | null;
  descriptionContains?: string | null;
  dateFrom?: string | null;
  dateTo?: string | null;
  minAmount?: number | null;
  maxAmount?: number | null;
  groupBy: 'none' | 'account' | 'account_class' | 'month' | 'partner' | 'period';
  metric: 'net_balance' | 'debit' | 'credit' | 'abs_balance' | 'count';
  sortDirection: 'desc' | 'asc';
  limit: number;
}

export interface AnalyticalQueryRow {
  groupKey: string;
  label: string;
  accountCode?: string | null;
  partnerName?: string | null;
  postingDate?: string | null;
  documentNumber?: string | null;
  description?: string | null;
  debit: number;
  credit: number;
  netAmount: number;
  entryCount: number;
}

export interface AnalyticalQueryResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  naturalLanguagePrompt?: string | null;
  executedDsl: AnalyticalQueryDsl;
  suggestedChartType: 'table' | 'bar';
  formulaExplanation: string;
  usedAccounts: string[];
  rows: AnalyticalQueryRow[];
  totalDebit: number;
  totalCredit: number;
  totalNetAmount: number;
  totalRows: number;
  narrativeSummary: string;
  executedAt: string;
}

export interface SavedAnalysisItem {
  id: string;
  tenantId: string;
  name: string;
  description?: string | null;
  naturalLanguagePrompt: string;
  queryDsl: AnalyticalQueryDsl;
  chartType: 'table' | 'bar';
  isSharedWithTenant: boolean;
  createdAt: string;
}

export interface UserTenantAccessItem {
  tenantId: string;
  tenantName: string;
  tenantCode: string;
  accessLevel: 'ReadOnly' | 'Full';
  allowedFiscalYear?: number | null;
}

export interface UserPermissionOverrideItem {
  permission: string;
  isGrant: boolean;
}

export interface AdminUserItem {
  id: string;
  email: string;
  fullName: string;
  isActive: boolean;
  mustChangePassword: boolean;
  createdAt: string;
  roles: string[];
  permissionOverrides: UserPermissionOverrideItem[];
  tenantAccesses: UserTenantAccessItem[];
  maxTenantsAllowed?: number;
}

export interface AdminRoleItem {
  id: string;
  name: string;
  description: string;
  isSystem: boolean;
  userCount: number;
  permissions: string[];
}


// ─── Faza 5: BI / Kontroling, Budžeti, Forecast, Šta-ako i Dimenzije ──────────────────

export interface PnlRuleDefinition {
  categoryCode: string;
  categoryLabel: string;
  accountPrefix: string;
  sortOrder: number;
}

export interface ManagementPnlLine {
  code: string;
  label: string;
  amount: number;
  compareAmount?: number | null;
  varianceAmount?: number | null;
  variancePct?: number | null;
  isFavorable?: boolean | null;
  percentOfRevenue?: number | null;
  isSubtotal: boolean;
  isExpense: boolean;
  accountPrefixes: string[];
}

export interface ManagementPnlResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  mode: 'Period' | 'MoM' | 'YoY' | 'YTD' | 'LTM';
  dataSource: string;
  compareLabel?: string | null;
  revenue: number;
  cogs: number;
  grossProfit: number;
  grossMarginPct?: number | null;
  totalOpex: number;
  ebitda: number;
  ebitdaMarginPct?: number | null;
  depreciation: number;
  ebit: number;
  ebitMarginPct?: number | null;
  ebt: number;
  netProfit: number;
  netMarginPct?: number | null;
  lines: ManagementPnlLine[];
}

export interface CostWaterfallStep {
  code: string;
  label: string;
  stepType: 'revenue' | 'cost' | 'subtotal' | 'other';
  amount: number;
  percentOfRevenue: number;
  runningAmount: number;
  runningPercentOfRevenue: number;
  accountPrefixes: string[];
}

export interface CostWaterfallResult {
  tenantId: string;
  currency: string;
  periodLabel: string;
  revenue: number;
  netProfit: number;
  steps: CostWaterfallStep[];
}

export interface MonthlyPnlPoint {
  year: number;
  month: number;
  label: string;
  dataSource: string;
  revenue: number;
  cogs: number;
  grossProfit: number;
  totalOpex: number;
  ebitda: number;
  ebit: number;
  netProfit: number;
  ebitdaMarginPct?: number | null;
  netMarginPct?: number | null;
}

export interface DrillDownEntry {
  id: string;
  accountCode: string;
  postingDate: string;
  documentNumber: string;
  partnerName?: string | null;
  description: string;
  debit: number;
  credit: number;
  impactAmount: number;
  profitCenter?: string | null;
  costCenter?: string | null;
  projectCode?: string | null;
}

export interface DrillDownResult {
  tenantId: string;
  periodLabel: string;
  filterDescription: string;
  accountPrefixes: string[];
  totalCount: number;
  totalDebit: number;
  totalCredit: number;
  netAmount: number;
  hasLedgerData: boolean;
  entries: DrillDownEntry[];
}

export interface KpiThresholdItem {
  metricKey: string;
  label: string;
  category: string;
  unit: 'ratio' | 'currency' | 'percent' | 'days';
  higherIsBetter: boolean;
  greenThreshold: number;
  yellowThreshold: number;
}

export interface ExecutiveKpiCard {
  key: string;
  label: string;
  category: string;
  currentValue?: number | null;
  previousValue?: number | null;
  changePct?: number | null;
  unit: 'ratio' | 'currency' | 'percent' | 'days';
  trafficLight: 'good' | 'warn' | 'bad' | 'neutral';
  formula: string;
  greenThreshold?: number | null;
  yellowThreshold?: number | null;
}

export interface ExecutiveKpiDashboard {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  comparePeriodLabel?: string | null;
  usedLtmForDebtRatio: boolean;
  currentAssets: number;
  inventory: number;
  cash: number;
  receivables: number;
  shortTermLiabilities: number;
  longTermLiabilities: number;
  totalEquity: number;
  totalAssets: number;
  netDebt: number;
  netWorkingCapital: number;
  annualizedOrLtmEbitda: number;
  cards: ExecutiveKpiCard[];
}

export interface WorkingCapitalTrendPoint {
  year: number;
  month: number;
  label: string;
  dsoDays?: number | null;
  dioDays?: number | null;
  dpoDays?: number | null;
  cccDays?: number | null;
  operatingWorkingCapital: number;
}

export interface WorkingCapitalResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  periodDays: number;
  receivables: number;
  inventory: number;
  payables: number;
  cash: number;
  currentAssets: number;
  shortTermLiabilities: number;
  netWorkingCapital: number;
  operatingWorkingCapital: number;
  owcPercentOfRevenue?: number | null;
  dsoDays?: number | null;
  dioDays?: number | null;
  dpoDays?: number | null;
  cccDays?: number | null;
  cccStatus: 'good' | 'warn' | 'bad' | 'neutral';
  receivablesAging?: AgingSummary | null;
  payablesAging?: AgingSummary | null;
  monthlyTrend: WorkingCapitalTrendPoint[];
}

export interface EnhancedAnomaly {
  anomalyKey: string;
  severity: 'high' | 'medium' | 'low';
  category: string;
  accountCode?: string | null;
  title: string;
  explanation: string;
  currentAmount?: number | null;
  baselineAmount?: number | null;
  deviationPct?: number | null;
  reviewStatus: 'Open' | 'Reviewed' | 'Dismissed';
  reviewComment?: string | null;
  reviewedAt?: string | null;
}

export interface BudgetLineItem {
  id: string;
  targetType: 'PnlCategory' | 'AccountPrefix';
  targetCode: string;
  targetLabel: string;
  dimensionCode?: string | null;
  m01: number; m02: number; m03: number; m04: number;
  m05: number; m06: number; m07: number; m08: number;
  m09: number; m10: number; m11: number; m12: number;
  annualTotal: number;
}

export interface BudgetVersionSummary {
  id: string;
  tenantId: string;
  fiscalYear: number;
  name: string;
  versionType: 'Budget' | 'Reforecast';
  status: 'Draft' | 'Approved';
  isActive: boolean;
  lineCount: number;
  totalPlannedRevenue: number;
  createdAt: string;
  approvedAt?: string | null;
}

export interface BudgetVersionDetail {
  id: string;
  tenantId: string;
  fiscalYear: number;
  name: string;
  versionType: 'Budget' | 'Reforecast';
  status: 'Draft' | 'Approved';
  isActive: boolean;
  createdAt: string;
  approvedAt?: string | null;
  lines: BudgetLineItem[];
}

export interface VarianceLine {
  code: string;
  label: string;
  targetType: string;
  actual: number;
  budget: number;
  varianceAmount: number;
  variancePct?: number | null;
  isFavorable?: boolean | null;
  isSubtotal: boolean;
  isExpense: boolean;
}

export interface VarianceAnalysisResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  fiscalYear: number;
  budgetVersionId: string;
  budgetName: string;
  scope: string;
  month?: number | null;
  actualRevenue: number;
  budgetRevenue: number;
  actualEbitda: number;
  budgetEbitda: number;
  actualNetProfit: number;
  budgetNetProfit: number;
  lines: VarianceLine[];
}

export interface ReforecastMonth {
  month: number;
  label: string;
  source: 'Actual' | 'Forecast';
  revenue: number;
  cogs: number;
  totalOpex: number;
  ebitda: number;
  netProfit: number;
  budgetRevenue: number;
  budgetEbitda: number;
  budgetNetProfit: number;
}

export interface RollingForecastResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  fiscalYear: number;
  actualThroughMonth: number;
  budgetVersionId?: string | null;
  budgetName?: string | null;
  ytdActualRevenue: number;
  remainingForecastRevenue: number;
  fullYearReforecastRevenue: number;
  fullYearBudgetRevenue: number;
  priorYearRevenue?: number | null;
  fullYearReforecastEbitda: number;
  fullYearBudgetEbitda: number;
  priorYearEbitda?: number | null;
  fullYearReforecastNetProfit: number;
  fullYearBudgetNetProfit: number;
  priorYearNetProfit?: number | null;
  months: ReforecastMonth[];
}

export interface WhatIfParameters {
  revenueDeltaPct: number;
  cogsDeltaPct: number;
  payrollDeltaPct: number;
  otherOpexDeltaPct: number;
  dsoDeltaDays: number;
  dpoDeltaDays: number;
  dioDeltaDays: number;
  taxRatePct: number;
}

export interface WhatIfMetricComparison {
  key: string;
  label: string;
  baseline: number;
  simulated: number;
  delta: number;
  deltaPct?: number | null;
  unit: string;
}

export interface WhatIfSimulationResult {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  parameters: WhatIfParameters;
  baselineRevenue: number;
  simulatedRevenue: number;
  baselineGrossProfit: number;
  simulatedGrossProfit: number;
  baselineEbitda: number;
  simulatedEbitda: number;
  baselineEbit: number;
  simulatedEbit: number;
  baselineNetProfit: number;
  simulatedNetProfit: number;
  workingCapitalCashImpact: number;
  operatingCashImpact: number;
  baselineCash: number;
  simulatedEndingCash: number;
  comparisons: WhatIfMetricComparison[];
}

export interface WhatIfScenarioItem {
  id: string;
  tenantId: string;
  fiscalPeriodId: string;
  name: string;
  description?: string | null;
  parameters: WhatIfParameters;
  result: WhatIfSimulationResult;
  createdAt: string;
}

export interface ControllingDimensionItem {
  id: string;
  tenantId: string;
  dimensionType: 'ProfitCenter' | 'CostCenter' | 'Project';
  code: string;
  name: string;
  headcount?: number | null;
  isOverheadCenter: boolean;
  isActive: boolean;
}

export interface OverheadAllocationRuleItem {
  id: string;
  tenantId: string;
  name: string;
  sourceCostCenter?: string | null;
  sourceAccountPrefixes?: string | null;
  method: 'RevenueShare' | 'Headcount' | 'FixedPercentage';
  fixedWeights: Record<string, number>;
  isActive: boolean;
}

export interface DimensionColumnPnl {
  code: string;
  name: string;
  isOverheadCenter: boolean;
  revenue: number;
  cogs: number;
  grossProfit: number;
  directOpex: number;
  directEbitda: number;
  allocatedOverhead: number;
  netEbitdaAfterOverhead: number;
  depreciation: number;
  netContributionAfterOverhead: number;
  directEbitdaMarginPct?: number | null;
  netMarginAfterOverheadPct?: number | null;
}

export interface OverheadAllocationDetail {
  ruleName: string;
  method: string;
  totalOverheadPool: number;
  allocatedByProfitCenter: Record<string, number>;
}

export interface DimensionPnlMatrix {
  tenantId: string;
  tenantName: string;
  currency: string;
  periodLabel: string;
  dimensionType: 'ProfitCenter' | 'CostCenter' | 'Project';
  overheadApplied: boolean;
  totalRevenue: number;
  totalDirectEbitda: number;
  totalAllocatedOverhead: number;
  totalNetContribution: number;
  columns: DimensionColumnPnl[];
  allocations: OverheadAllocationDetail[];
}
