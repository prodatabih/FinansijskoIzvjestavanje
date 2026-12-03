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
}

export interface AdminRoleItem {
  id: string;
  name: string;
  description: string;
  isSystem: boolean;
  userCount: number;
  permissions: string[];
}

