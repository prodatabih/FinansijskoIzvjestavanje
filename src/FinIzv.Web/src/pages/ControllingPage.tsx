import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CostWaterfallResult,
  CurrentUser,
  FiscalPeriodItem,
  ManagementPnlResult,
  MonthlyPnlPoint,
  PnlRuleDefinition,
  TenantItem,
  WorkingCapitalResult,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDecimal, formatPercent, UNMEASURABLE_MARK } from '../lib/format';
import { DrillDownModal, DrillDownTarget } from '../components/DrillDownModal';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Notice,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

type Tab = 'pnl' | 'waterfall' | 'working-capital' | 'trend' | 'rules';
type PnlMode = 'Period' | 'MoM' | 'YoY' | 'YTD' | 'LTM';

const PNL_CATEGORIES = [
  { code: 'REVENUE', label: 'Prihodi od prodaje i poslovni prihodi' },
  { code: 'COGS', label: 'Direktni troškovi (COGS / roba i materijal)' },
  { code: 'OPEX_PAYROLL', label: 'Plate i lična primanja' },
  { code: 'OPEX_ENERGY', label: 'Energija i gorivo' },
  { code: 'OPEX_TRANSPORT', label: 'Transport i logistika' },
  { code: 'OPEX_MARKETING', label: 'Marketing, reklama i sajmovi' },
  { code: 'OPEX_RENT_MAINT', label: 'Zakup i održavanje' },
  { code: 'OPEX_SERVICES', label: 'Proizvodne i neproizvodne usluge' },
  { code: 'OPEX_OTHER', label: 'Ostali operativni troškovi' },
  { code: 'DEPRECIATION', label: 'Amortizacija i rezervisanja' },
  { code: 'FIN_INCOME', label: 'Finansijski prihodi' },
  { code: 'FIN_EXPENSE', label: 'Finansijski rashodi (kamate)' },
  { code: 'OTHER_INCOME', label: 'Ostali prihodi' },
  { code: 'OTHER_EXPENSE', label: 'Ostali rashodi' },
  { code: 'TAX', label: 'Porez na dobit' },
];

export function ControllingPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasPermission(user.permissions, P.ControllingAssignedWrite);

  const [tab, setTab] = useState<Tab>('pnl');
  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [mode, setMode] = useState<PnlMode>('Period');
  const [month, setMonth] = useState<string>('');
  const [drillTarget, setDrillTarget] = useState<DrillDownTarget | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Uređivanje pravila mapiranja P&L
  const [draftRules, setDraftRules] = useState<PnlRuleDefinition[]>([]);
  const [newPrefix, setNewPrefix] = useState('');
  const [newCat, setNewCat] = useState('OPEX_MARKETING');

  const tenantsQuery = useQuery({
    queryKey: ['tenants-selector'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
  });

  useEffect(() => {
    if (!tenantId && tenantsQuery.data && tenantsQuery.data.length > 0) {
      setTenantId(tenantsQuery.data[0].id);
    }
  }, [tenantId, tenantsQuery.data]);

  const periodsQuery = useQuery({
    queryKey: ['periods', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/periods?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (periodsQuery.data && periodsQuery.data.length > 0) {
      if (!periodsQuery.data.some((p) => p.id === periodId)) {
        setPeriodId(periodsQuery.data[0].id);
      }
    } else {
      setPeriodId('');
    }
  }, [periodsQuery.data, periodId]);

  const selectedTenant = tenantsQuery.data?.find((t) => t.id === tenantId);
  const selectedPeriod = periodsQuery.data?.find((p) => p.id === periodId);
  const currency = selectedTenant?.currency ?? 'BAM';
  const fiscalYear = selectedPeriod?.year ?? new Date().getFullYear();

  const pnlQuery = useQuery({
    queryKey: ['ctrl-pnl', tenantId, periodId, mode, month],
    enabled: Boolean(tenantId && periodId && (tab === 'pnl' || tab === 'waterfall')),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, mode });
      if (month) qs.set('month', month);
      return apiFetch<ManagementPnlResult>(`/api/v1/controlling/management-pnl?${qs.toString()}`);
    },
  });

  const waterfallQuery = useQuery({
    queryKey: ['ctrl-waterfall', tenantId, periodId, mode, month],
    enabled: Boolean(tenantId && periodId && tab === 'waterfall'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, mode });
      if (month) qs.set('month', month);
      return apiFetch<CostWaterfallResult>(`/api/v1/controlling/cost-waterfall?${qs.toString()}`);
    },
  });

  const wcQuery = useQuery({
    queryKey: ['ctrl-wc', tenantId, periodId],
    enabled: Boolean(tenantId && periodId && tab === 'working-capital'),
    queryFn: () => apiFetch<WorkingCapitalResult>(`/api/v1/controlling/working-capital?tenantId=${tenantId}&fiscalPeriodId=${periodId}`),
  });

  const trendQuery = useQuery({
    queryKey: ['ctrl-trend', tenantId, fiscalYear],
    enabled: Boolean(tenantId && tab === 'trend'),
    queryFn: () => apiFetch<MonthlyPnlPoint[]>(`/api/v1/controlling/monthly-trend?tenantId=${tenantId}&fiscalYear=${fiscalYear}`),
  });

  const rulesQuery = useQuery({
    queryKey: ['ctrl-pnl-rules', tenantId],
    enabled: Boolean(tenantId && tab === 'rules'),
    queryFn: () => apiFetch<PnlRuleDefinition[]>(`/api/v1/controlling/pnl-rules?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (rulesQuery.data) setDraftRules(rulesQuery.data);
  }, [rulesQuery.data]);

  const saveRulesMutation = useMutation({
    mutationFn: () =>
      apiFetch<PnlRuleDefinition[]>('/api/v1/controlling/pnl-rules', {
        method: 'PUT',
        body: JSON.stringify({ tenantId, rules: draftRules }),
      }),
    onSuccess: (saved) => {
      setDraftRules(saved);
      qc.invalidateQueries({ queryKey: ['ctrl-pnl'] });
      qc.invalidateQueries({ queryKey: ['ctrl-waterfall'] });
      setNotice({ tone: 'good', text: `✓ Sačuvano ${saved.length} pravila mapiranja Upravljačkog P&L-a.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje pravila nije uspjelo.' }),
  });

  const pnl = pnlQuery.data;
  const wf = waterfallQuery.data;
  const wc = wcQuery.data;

  const addRule = () => {
    const p = newPrefix.trim();
    if (!p) return;
    const meta = PNL_CATEGORIES.find((c) => c.code === newCat);
    setDraftRules((prev) => [
      ...prev.filter((r) => r.accountPrefix !== p),
      { categoryCode: newCat, categoryLabel: meta?.label ?? newCat, accountPrefix: p, sortOrder: 50 },
    ]);
    setNewPrefix('');
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Upravljački P&amp;L, Cost Waterfall i Obrtni kapital (CCC)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Menadžerski bilans uspjeha (Bruto marža, EBITDA, EBIT, Neto dobit), periodične usporedbe (MoM / YoY / YTD / LTM), struktura troškova i Cash Conversion Cycle.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader title="Parametri kontrolinga" />
        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Firma" htmlFor="ctrl-tenant">
              <Select id="ctrl-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                ))}
              </Select>
            </Field>
            <Field label="Fiskalni period" htmlFor="ctrl-period">
              <Select id="ctrl-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>
            <Field label="Mod usporedbe" htmlFor="ctrl-mode">
              <Select id="ctrl-mode" value={mode} onChange={(e) => setMode(e.target.value as PnlMode)}>
                <option value="Period">Period (aktivni bilans)</option>
                <option value="MoM">MoM (mjesec vs. prethodni)</option>
                <option value="YoY">YoY (isti mjesec prošle god.)</option>
                <option value="YTD">YTD (kumulativ Jan–M)</option>
                <option value="LTM">LTM (zadnjih 12 mjeseci)</option>
              </Select>
            </Field>
            <Field label="Mjesec (opciono za GL)" htmlFor="ctrl-month">
              <Select id="ctrl-month" value={month} onChange={(e) => setMonth(e.target.value)}>
                <option value="">Automatski / cijeli period</option>
                {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map((m) => (
                  <option key={m} value={String(m)}>Mjesec {m}</option>
                ))}
              </Select>
            </Field>
          </div>
        </Toolbar>
      </Card>

      {/* Navigacija tabova */}
      <div className="flex flex-wrap gap-2">
        {(
          [
            ['pnl', 'Upravljački P&L'],
            ['waterfall', 'Cost Waterfall (% prihoda)'],
            ['working-capital', 'Obrtni kapital (CCC & Aging)'],
            ['trend', 'Mjesečni trend (12 mj.)'],
            ['rules', 'Pravila mapiranja P&L'],
          ] as [Tab, string][]
        ).map(([key, label]) => (
          <Button key={key} variant={tab === key ? 'primary' : 'secondary'} onClick={() => setTab(key)}>
            {label}
          </Button>
        ))}
      </div>

      {!tenantId || !periodId ? (
        <Card>
          <EmptyState
            title="Odaberite firmu i fiskalni period"
            description="Uvezite bruto bilans ili glavnu knjigu da biste vidjeli Upravljački P&L i kontroling pokazatelje."
          />
        </Card>
      ) : tab === 'pnl' ? (
        pnlQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : pnlQuery.isError ? (
          <ErrorNotice error={pnlQuery.error} onRetry={() => pnlQuery.refetch()} />
        ) : pnl ? (
          <>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <Card className="p-4">
                <div className="text-xs text-ink-soft">Poslovni prihodi</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(pnl.revenue)} {currency}</div>
                <div className="mt-1 text-xs text-ink-faint">Izvor: {pnl.dataSource === 'Ledger' ? 'Glavna knjiga' : 'Bruto bilans'}</div>
              </Card>
              <Card className="p-4">
                <div className="text-xs text-ink-soft">Bruto dobit (Gross Profit)</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(pnl.grossProfit)} {currency}</div>
                <div className="mt-1 text-xs text-ink-soft">
                  Bruto marža: {pnl.grossMarginPct != null ? formatPercent(pnl.grossMarginPct) : UNMEASURABLE_MARK}
                </div>
              </Card>
              <Card className="p-4">
                <div className="text-xs text-ink-soft">EBITDA</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(pnl.ebitda)} {currency}</div>
                <div className="mt-1 text-xs text-ink-soft">
                  EBITDA marža: {pnl.ebitdaMarginPct != null ? formatPercent(pnl.ebitdaMarginPct) : UNMEASURABLE_MARK}
                </div>
              </Card>
              <Card className="p-4">
                <div className="text-xs text-ink-soft">Neto rezultat</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(pnl.netProfit)} {currency}</div>
                <div className="mt-1 text-xs text-ink-soft">
                  EBIT: {formatDecimal(pnl.ebit)} · Neto marža: {pnl.netMarginPct != null ? formatPercent(pnl.netMarginPct) : UNMEASURABLE_MARK}
                </div>
              </Card>
            </div>

            <Card>
              <CardHeader
                title={`Upravljački Bilans uspjeha — ${pnl.periodLabel}`}
                description={
                  pnl.compareLabel
                    ? `Uporedno: ${pnl.compareLabel}. Kliknite na bilo koju poziciju za Drill-down do knjiženja glavne knjige.`
                    : 'Kliknite na bilo koju poziciju za Drill-down do pojedinačnih knjiženja glavne knjige.'
                }
                actions={<Badge tone="accent">{pnl.mode}</Badge>}
              />
              <Table>
                <thead>
                  <tr>
                    <Th>Pozicija</Th>
                    <Th numeric>Iznos ({currency})</Th>
                    {pnl.compareLabel && <Th numeric>Uporedno</Th>}
                    {pnl.compareLabel && <Th numeric>Odstupanje</Th>}
                    <Th numeric>% prihoda</Th>
                    <Th className="text-right">Stavke</Th>
                  </tr>
                </thead>
                <tbody>
                  {pnl.lines.map((l) => (
                    <Tr key={l.code} className={l.isSubtotal ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className={l.isSubtotal ? 'font-semibold' : ''}>
                        <div>{l.label}</div>
                        {l.accountPrefixes.length > 0 && !l.isSubtotal && (
                          <div className="font-mono text-xs text-ink-faint">Konta: {l.accountPrefixes.join(', ')}</div>
                        )}
                      </Td>
                      <Td numeric className="tabular">{formatDecimal(l.amount)}</Td>
                      {pnl.compareLabel && (
                        <Td numeric className="tabular text-ink-soft">
                          {l.compareAmount != null ? formatDecimal(l.compareAmount) : '—'}
                        </Td>
                      )}
                      {pnl.compareLabel && (
                        <Td numeric className="tabular">
                          {l.varianceAmount != null ? (
                            <Badge tone={l.isFavorable === true ? 'good' : l.isFavorable === false ? 'bad' : 'neutral'}>
                              {l.varianceAmount >= 0 ? '+' : ''}{formatDecimal(l.varianceAmount)}
                              {l.variancePct != null ? ` (${l.variancePct >= 0 ? '+' : ''}${formatDecimal(l.variancePct, 1)}%)` : ''}
                            </Badge>
                          ) : '—'}
                        </Td>
                      )}
                      <Td numeric className="tabular text-ink-soft">
                        {l.percentOfRevenue != null ? formatPercent(l.percentOfRevenue) : UNMEASURABLE_MARK}
                      </Td>
                      <Td className="text-right">
                        <Button
                          variant="ghost"
                          onClick={() =>
                            setDrillTarget({
                              title: l.label,
                              pnlCategory: l.code,
                              month: month ? Number(month) : null,
                            })
                          }
                        >
                          Drill-down
                        </Button>
                      </Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            </Card>
          </>
        ) : null
      ) : tab === 'waterfall' ? (
        waterfallQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : waterfallQuery.isError ? (
          <ErrorNotice error={waterfallQuery.error} onRetry={() => waterfallQuery.refetch()} />
        ) : wf ? (
          <Card>
            <CardHeader
              title={`Analiza strukture troškova (Cost Waterfall) — ${wf.periodLabel}`}
              description="Koliko procenata prihoda odlazi na svaku kategoriju troškova od prihoda (100%) do neto dobiti."
            />
            <div className="space-y-3 p-4">
              {wf.steps.map((s) => {
                const absPct = Math.min(100, Math.abs(s.percentOfRevenue));
                const fill =
                  s.stepType === 'revenue'
                    ? 'var(--color-chart-1)'
                    : s.stepType === 'subtotal'
                      ? 'var(--color-chart-3)'
                      : 'var(--color-chart-2)';
                return (
                  <div
                    key={s.code}
                    className={`rounded border border-rule p-3 ${s.stepType === 'subtotal' ? 'bg-surface-2' : 'bg-surface'}`}
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
                      <button
                        type="button"
                        className="text-left font-medium text-ink hover:underline"
                        onClick={() =>
                          setDrillTarget({
                            title: s.label,
                            pnlCategory: s.code,
                            month: month ? Number(month) : null,
                          })
                        }
                      >
                        {s.label}
                      </button>
                      <div className="flex items-center gap-3 tabular">
                        <span className="font-semibold text-ink">{formatDecimal(s.amount)} {currency}</span>
                        <Badge tone={s.stepType === 'cost' ? 'warn' : s.stepType === 'revenue' ? 'accent' : 'good'}>
                          {s.percentOfRevenue >= 0 ? '+' : ''}{formatDecimal(s.percentOfRevenue, 1)}% prihoda
                        </Badge>
                        <span className="text-ink-faint">Preostalo: {formatDecimal(s.runningPercentOfRevenue, 1)}%</span>
                      </div>
                    </div>
                    <div className="mt-2 h-3.5 w-full overflow-hidden rounded bg-ground">
                      <svg width="100%" height="14" role="img" aria-label={`${s.label}: ${formatDecimal(s.percentOfRevenue, 1)}%`}>
                        <rect x="0" y="0" width={`${Math.max(1.5, absPct)}%`} height="14" rx="2" fill={fill} />
                      </svg>
                    </div>
                  </div>
                );
              })}
            </div>
          </Card>
        ) : null
      ) : tab === 'working-capital' ? (
        wcQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : wcQuery.isError ? (
          <ErrorNotice error={wcQuery.error} onRetry={() => wcQuery.refetch()} />
        ) : wc ? (
          <div className="space-y-4">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <Card className="p-4">
                <div className="text-xs text-ink-soft">DSO (dani naplate kupaca)</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">
                  {wc.dsoDays != null ? `${formatDecimal(wc.dsoDays, 1)} dana` : UNMEASURABLE_MARK}
                </div>
                <div className="mt-1 text-xs text-ink-faint">Kupci: {formatDecimal(wc.receivables)} {currency}</div>
              </Card>
              <Card className="p-4">
                <div className="text-xs text-ink-soft">DIO (dani vezivanja zaliha)</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">
                  {wc.dioDays != null ? `${formatDecimal(wc.dioDays, 1)} dana` : UNMEASURABLE_MARK}
                </div>
                <div className="mt-1 text-xs text-ink-faint">Zalihe: {formatDecimal(wc.inventory)} {currency}</div>
              </Card>
              <Card className="p-4">
                <div className="text-xs text-ink-soft">DPO (dani plaćanja dobavljača)</div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">
                  {wc.dpoDays != null ? `${formatDecimal(wc.dpoDays, 1)} dana` : UNMEASURABLE_MARK}
                </div>
                <div className="mt-1 text-xs text-ink-faint">Dobavljači: {formatDecimal(wc.payables)} {currency}</div>
              </Card>
              <Card className="p-4">
                <div className="flex items-center justify-between">
                  <span className="text-xs text-ink-soft">CCC = DSO + DIO − DPO</span>
                  <Badge tone={wc.cccStatus === 'good' ? 'good' : wc.cccStatus === 'warn' ? 'warn' : wc.cccStatus === 'bad' ? 'bad' : 'neutral'}>
                    {wc.cccStatus === 'good' ? 'Zdravo' : wc.cccStatus === 'warn' ? 'Pažnja' : wc.cccStatus === 'bad' ? 'Rizik' : '—'}
                  </Badge>
                </div>
                <div className="mt-1 tabular text-lg font-semibold text-ink">
                  {wc.cccDays != null ? `${formatDecimal(wc.cccDays, 1)} dana` : UNMEASURABLE_MARK}
                </div>
                <div className="mt-1 text-xs text-ink-faint">
                  NWC: {formatDecimal(wc.netWorkingCapital)} · OWC: {formatDecimal(wc.operatingWorkingCapital)} {currency}
                </div>
              </Card>
            </div>

            {wc.receivablesAging && (
              <Card>
                <CardHeader
                  title="Starosna struktura potraživanja (Aging 0–30 / 31–60 / 61–90 / 90+)"
                  description={`Ukupno otvorena potraživanja: ${formatDecimal(wc.receivablesAging.grandTotal)} ${currency}`}
                />
                {wc.receivablesAging.partners.length === 0 ? (
                  <EmptyState
                    title="Nema otvorenih stavki potraživanja u karticama"
                    description="Uvezite glavnu knjigu / kartice kupaca sa datumima dospijeća za detaljan aging po partneru."
                  />
                ) : (
                  <Table>
                    <thead>
                      <tr>
                        <Th>Partner</Th>
                        <Th numeric>0–30 dana</Th>
                        <Th numeric>31–60 dana</Th>
                        <Th numeric>61–90 dana</Th>
                        <Th numeric>90+ dana</Th>
                        <Th numeric>Ukupno</Th>
                      </tr>
                    </thead>
                    <tbody>
                      {wc.receivablesAging.partners.slice(0, 15).map((p) => (
                        <Tr key={p.partnerName}>
                          <Td className="font-medium">{p.partnerName}</Td>
                          <Td numeric className="tabular">{formatDecimal(p.bucket0To30)}</Td>
                          <Td numeric className="tabular">{formatDecimal(p.bucket31To60)}</Td>
                          <Td numeric className="tabular">{formatDecimal(p.bucket61To90)}</Td>
                          <Td numeric className="tabular font-semibold">{formatDecimal(p.bucketOver90)}</Td>
                          <Td numeric className="tabular font-semibold">{formatDecimal(p.totalOpen)}</Td>
                        </Tr>
                      ))}
                    </tbody>
                  </Table>
                )}
              </Card>
            )}
          </div>
        ) : null
      ) : tab === 'trend' ? (
        trendQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : trendQuery.isError ? (
          <ErrorNotice error={trendQuery.error} onRetry={() => trendQuery.refetch()} />
        ) : (
          <Card>
            <CardHeader
              title={`Mjesečni trend prihoda, EBITDA i neto dobiti — ${fiscalYear}.`}
              description="Podaci se agregiraju po datumu knjiženja iz glavne knjige (uz fallback na mjesečne bruto bilanse)."
            />
            <Table>
              <thead>
                <tr>
                  <Th>Mjesec</Th>
                  <Th>Izvor</Th>
                  <Th numeric>Prihodi</Th>
                  <Th numeric>COGS</Th>
                  <Th numeric>OPEX</Th>
                  <Th numeric>EBITDA</Th>
                  <Th numeric>EBITDA %</Th>
                  <Th numeric>Neto dobit</Th>
                </tr>
              </thead>
              <tbody>
                {(trendQuery.data ?? []).map((pt) => (
                  <Tr key={pt.month}>
                    <Td className="font-medium">{pt.label}</Td>
                    <Td className="text-xs text-ink-faint">{pt.dataSource}</Td>
                    <Td numeric className="tabular">{formatDecimal(pt.revenue)}</Td>
                    <Td numeric className="tabular">{formatDecimal(pt.cogs)}</Td>
                    <Td numeric className="tabular">{formatDecimal(pt.totalOpex)}</Td>
                    <Td numeric className="tabular font-semibold">{formatDecimal(pt.ebitda)}</Td>
                    <Td numeric className="tabular text-ink-soft">
                      {pt.ebitdaMarginPct != null ? formatPercent(pt.ebitdaMarginPct) : UNMEASURABLE_MARK}
                    </Td>
                    <Td numeric className="tabular font-semibold">{formatDecimal(pt.netProfit)}</Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          </Card>
        )
      ) : (
        <Card>
          <CardHeader
            title="Pravila mapiranja konta na Upravljački P&L"
            description="Najduži prefiks ima prioritet (npr. 535 za Marketing ima prednost nad 53 za opšte usluge)."
            actions={
              canWrite ? (
                <Button variant="primary" disabled={saveRulesMutation.isPending} onClick={() => saveRulesMutation.mutate()}>
                  {saveRulesMutation.isPending ? 'Čuvam…' : 'Sačuvaj pravila'}
                </Button>
              ) : undefined
            }
          />
          {canWrite && (
            <Toolbar>
              <div className="flex flex-wrap items-end gap-3">
                <div className="w-36">
                  <Field label="Prefiks konta" htmlFor="new-rule-prefix">
                    <Input id="new-rule-prefix" value={newPrefix} onChange={(e) => setNewPrefix(e.target.value)} placeholder="npr. 5350" />
                  </Field>
                </div>
                <div className="w-72">
                  <Field label="Upravljačka kategorija" htmlFor="new-rule-cat">
                    <Select id="new-rule-cat" value={newCat} onChange={(e) => setNewCat(e.target.value)}>
                      {PNL_CATEGORIES.map((c) => (
                        <option key={c.code} value={c.code}>{c.label}</option>
                      ))}
                    </Select>
                  </Field>
                </div>
                <Button variant="secondary" onClick={addRule}>Dodaj pravilo</Button>
              </div>
            </Toolbar>
          )}
          <Table>
            <thead>
              <tr>
                <Th>Prefiks konta</Th>
                <Th>Kategorija</Th>
                <Th>Oznaka</Th>
                {canWrite && <Th className="text-right">Radnja</Th>}
              </tr>
            </thead>
            <tbody>
              {draftRules.map((r) => (
                <Tr key={r.accountPrefix}>
                  <Td className="font-mono font-medium">{r.accountPrefix}*</Td>
                  <Td>{r.categoryLabel}</Td>
                  <Td className="font-mono text-xs text-ink-faint">{r.categoryCode}</Td>
                  {canWrite && (
                    <Td className="text-right">
                      <Button
                        variant="ghost"
                        onClick={() => setDraftRules((prev) => prev.filter((x) => x.accountPrefix !== r.accountPrefix))}
                      >
                        Ukloni
                      </Button>
                    </Td>
                  )}
                </Tr>
              ))}
            </tbody>
          </Table>
        </Card>
      )}

      <DrillDownModal
        tenantId={tenantId}
        periodId={periodId}
        currency={currency}
        target={drillTarget}
        onClose={() => setDrillTarget(null)}
      />
    </>
  );
}
