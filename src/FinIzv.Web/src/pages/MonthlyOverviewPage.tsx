import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CurrentUser,
  EnhancedAnomaly,
  ExecutiveKpiCard,
  ExecutiveKpiDashboard,
  FiscalPeriodItem,
  KpiMetric,
  KpiThresholdItem,
  MonthlyOverview,
  TenantItem,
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
  Modal,
  Notice,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

function formatKpi(metric: KpiMetric, currency: string): string {
  if (metric.currentValue === null || metric.currentValue === undefined) return UNMEASURABLE_MARK;
  switch (metric.unit) {
    case 'currency':
      return `${formatDecimal(metric.currentValue)} ${currency}`;
    case 'percent':
      return formatPercent(metric.currentValue);
    case 'days':
      return `${formatDecimal(metric.currentValue, 1)} dana`;
    default:
      return formatDecimal(metric.currentValue, 2);
  }
}

function formatExecKpi(card: ExecutiveKpiCard, currency: string): string {
  if (card.currentValue === null || card.currentValue === undefined) return UNMEASURABLE_MARK;
  switch (card.unit) {
    case 'currency':
      return `${formatDecimal(card.currentValue)} ${currency}`;
    case 'percent':
      return formatPercent(card.currentValue);
    case 'days':
      return `${formatDecimal(card.currentValue, 1)} dana`;
    default:
      return formatDecimal(card.currentValue, 2);
  }
}

function trafficTone(light: ExecutiveKpiCard['trafficLight']): 'good' | 'warn' | 'bad' | 'neutral' {
  return light;
}

function trafficLabel(light: ExecutiveKpiCard['trafficLight']): string {
  switch (light) {
    case 'good':
      return '● Zeleno';
    case 'warn':
      return '● Žuto';
    case 'bad':
      return '● Crveno';
    default:
      return '—';
  }
}

/** Čisti SVG stupčasti grafikon isključivo sa semantičkim chart-1..3 tokenima (SKILL.md 2.2) */
function FinancialBarChart({
  revenue,
  expenses,
  ebitda,
  currency,
}: {
  revenue: number;
  expenses: number;
  ebitda: number;
  currency: string;
}) {
  const maxVal = Math.max(Math.abs(revenue), Math.abs(expenses), Math.abs(ebitda), 1);
  const bars = [
    { label: 'Prihodi', value: revenue, fill: 'var(--color-chart-1)' },
    { label: 'Rashodi', value: expenses, fill: 'var(--color-chart-2)' },
    { label: 'EBITDA', value: ebitda, fill: 'var(--color-chart-3)' },
  ];

  return (
    <div className="space-y-3 p-4">
      {bars.map((b) => {
        const widthPct = Math.min(100, Math.max(2, (Math.abs(b.value) / maxVal) * 100));
        return (
          <div key={b.label} className="space-y-1">
            <div className="flex items-center justify-between text-xs">
              <span className="font-medium text-ink">{b.label}</span>
              <span className="tabular font-semibold text-ink">
                {formatDecimal(b.value)} {currency}
              </span>
            </div>
            <div className="h-4 w-full overflow-hidden rounded bg-surface-2">
              <svg width="100%" height="16" role="img" aria-label={`${b.label}: ${formatDecimal(b.value)} ${currency}`}>
                <rect x="0" y="0" width={`${widthPct}%`} height="16" rx="2" fill={b.fill} />
              </svg>
            </div>
          </div>
        );
      })}
    </div>
  );
}

export function MonthlyOverviewPage({ user }: { user: CurrentUser }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const canExport = hasPermission(user.permissions, P.ReportsAssignedExport);
  const canCreateTenant = hasPermission(user.permissions, P.TenantsAllWrite);
  const canReadCtrl = hasPermission(user.permissions, P.ControllingAssignedRead);
  const canWriteCtrl = hasPermission(user.permissions, P.ControllingAssignedWrite);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [comparePeriodId, setComparePeriodId] = useState('');
  const [drillTarget, setDrillTarget] = useState<DrillDownTarget | null>(null);
  const [thresholdsOpen, setThresholdsOpen] = useState(false);
  const [draftThresholds, setDraftThresholds] = useState<KpiThresholdItem[]>([]);
  const [reviewTarget, setReviewTarget] = useState<EnhancedAnomaly | null>(null);
  const [reviewStatus, setReviewStatus] = useState<'Reviewed' | 'Dismissed' | 'Open'>('Reviewed');
  const [reviewComment, setReviewComment] = useState('');
  const [actionNotice, setActionNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  const tenantsQuery = useQuery({
    queryKey: ['tenants-selector'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
  });

  useEffect(() => {
    if (!tenantId && tenantsQuery.data && tenantsQuery.data.length > 0) {
      const vip = tenantsQuery.data.find((t) => t.isVip) ?? tenantsQuery.data[0];
      setTenantId(vip.id);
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
        setComparePeriodId(periodsQuery.data[1]?.id ?? '');
      }
    } else {
      setPeriodId('');
      setComparePeriodId('');
    }
  }, [periodsQuery.data, periodId]);

  const overviewQuery = useQuery({
    queryKey: ['monthly-overview', tenantId, periodId, comparePeriodId],
    enabled: Boolean(tenantId && periodId),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (comparePeriodId && comparePeriodId !== periodId) qs.set('compareFiscalPeriodId', comparePeriodId);
      return apiFetch<MonthlyOverview>(`/api/v1/management/monthly-overview?${qs.toString()}`);
    },
  });

  const execKpiQuery = useQuery({
    queryKey: ['exec-kpis', tenantId, periodId, comparePeriodId],
    enabled: Boolean(tenantId && periodId && canReadCtrl),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (comparePeriodId && comparePeriodId !== periodId) qs.set('compareFiscalPeriodId', comparePeriodId);
      return apiFetch<ExecutiveKpiDashboard>(`/api/v1/controlling/executive-kpis?${qs.toString()}`);
    },
  });

  const anomaliesQuery = useQuery({
    queryKey: ['rolling-anomalies', tenantId, periodId],
    enabled: Boolean(tenantId && periodId && canReadCtrl),
    queryFn: () => apiFetch<EnhancedAnomaly[]>(`/api/v1/controlling/anomalies?tenantId=${tenantId}&fiscalPeriodId=${periodId}&thresholdPct=20`),
  });

  const thresholdsQuery = useQuery({
    queryKey: ['kpi-thresholds', tenantId],
    enabled: Boolean(tenantId && thresholdsOpen),
    queryFn: () => apiFetch<KpiThresholdItem[]>(`/api/v1/controlling/kpi-thresholds?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (thresholdsQuery.data) setDraftThresholds(thresholdsQuery.data);
  }, [thresholdsQuery.data]);

  const saveThresholdsMutation = useMutation({
    mutationFn: () =>
      apiFetch<KpiThresholdItem[]>('/api/v1/controlling/kpi-thresholds', {
        method: 'PUT',
        body: JSON.stringify({
          tenantId,
          items: draftThresholds.map((t) => ({
            metricKey: t.metricKey,
            higherIsBetter: t.higherIsBetter,
            greenThreshold: t.greenThreshold,
            yellowThreshold: t.yellowThreshold,
          })),
        }),
      }),
    onSuccess: () => {
      setThresholdsOpen(false);
      qc.invalidateQueries({ queryKey: ['exec-kpis', tenantId, periodId] });
      setActionNotice({ tone: 'good', text: '✓ Pragovi KPI semafora su ažurirani.' });
    },
    onError: (err) => setActionNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje pragova nije uspjelo.' }),
  });

  const reviewAnomalyMutation = useMutation({
    mutationFn: () =>
      apiFetch('/api/v1/controlling/anomalies/review', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: periodId,
          anomalyKey: reviewTarget!.anomalyKey,
          status: reviewStatus,
          comment: reviewComment.trim() || null,
        }),
      }),
    onSuccess: () => {
      setReviewTarget(null);
      setReviewComment('');
      qc.invalidateQueries({ queryKey: ['rolling-anomalies', tenantId, periodId] });
      setActionNotice({ tone: 'good', text: '✓ Status pregleda anomalije je sačuvan u revizijskom tragu.' });
    },
    onError: (err) => setActionNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje pregleda nije uspjelo.' }),
  });

  const data = overviewQuery.data;
  const execKpi = execKpiQuery.data;
  const rollingAnomalies = anomaliesQuery.data ?? [];
  const exportQs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
  if (comparePeriodId && comparePeriodId !== periodId) exportQs.set('compareFiscalPeriodId', comparePeriodId);

  const hasTenants = (tenantsQuery.data?.length ?? 0) > 0;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Executive Summary &amp; Mjesečni pregled (Board Pack)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Naslovna tabla za upravni odbor: KPI semafori (likvidnost, zaduženost, profitabilnost), rolling anomalije sa revizijskim tragom i Board Pack izvoz.
        </p>
      </div>

      {actionNotice && <Notice tone={actionNotice.tone}>{actionNotice.text}</Notice>}

      {tenantsQuery.isLoading ? (
        <Card><Spinner label="Učitavanje firmi…" /></Card>
      ) : tenantsQuery.isError ? (
        <ErrorNotice error={tenantsQuery.error} onRetry={() => tenantsQuery.refetch()} />
      ) : !hasTenants ? (
        <Card>
          <EmptyState
            title="Još nema unesenih firmi"
            description="Da biste koristili mjesečni pregled i finansijske izvještaje, prvo dodajte firmu (klijenta) u registru firmi."
            action={
              canCreateTenant ? (
                <Button variant="primary" onClick={() => navigate('/firme')}>
                  Otvori Registar firmi
                </Button>
              ) : undefined
            }
          />
        </Card>
      ) : (
        <>
          <Card>
            <CardHeader
              title="Parametri pregleda"
              actions={
                canExport && data ? (
                  <div className="flex flex-wrap items-center gap-2">
                    <a
                      href={`/api/v1/controlling/board-pack/xlsx?${exportQs.toString()}`}
                      className="inline-flex items-center rounded border border-rule-strong bg-surface px-3 py-1.5 text-sm font-medium text-ink hover:bg-surface-2"
                    >
                      Board Pack XLSX
                    </a>
                    <a
                      href={`/api/v1/controlling/board-pack/pdf?${exportQs.toString()}`}
                      className="inline-flex items-center rounded bg-accent px-3 py-1.5 text-sm font-medium text-on-accent hover:bg-accent-ink"
                    >
                      Board Pack PDF
                    </a>
                    <a
                      href={`/api/v1/management/monthly-overview/export/pdf?${exportQs.toString()}`}
                      className="inline-flex items-center rounded border border-rule-strong bg-surface px-3 py-1.5 text-sm font-medium text-ink hover:bg-surface-2"
                    >
                      VIP PDF
                    </a>
                  </div>
                ) : undefined
              }
            />
            <Toolbar>
              <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-3">
                <Field label="Firma" htmlFor="vip-tenant">
                  <Select id="vip-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                    {tenantsQuery.data?.map((t) => (
                      <option key={t.id} value={t.id}>
                        {t.code} — {t.name} {t.isVip ? '(VIP)' : ''}
                      </option>
                    ))}
                  </Select>
                </Field>
                <Field label="Tekući period" htmlFor="vip-period">
                  <Select id="vip-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                    {periodsQuery.data?.map((p) => (
                      <option key={p.id} value={p.id}>{p.label}</option>
                    ))}
                  </Select>
                </Field>
                <Field label="Uporedni period" htmlFor="vip-compare">
                  <Select id="vip-compare" value={comparePeriodId} onChange={(e) => setComparePeriodId(e.target.value)}>
                    <option value="">Bez poređenja</option>
                    {periodsQuery.data
                      ?.filter((p) => p.id !== periodId)
                      .map((p) => (
                        <option key={p.id} value={p.id}>{p.label}</option>
                      ))}
                  </Select>
                </Field>
              </div>
            </Toolbar>
          </Card>

          {!periodId ? (
            <Card>
              <EmptyState
                title="Izaberite ili otvorite fiskalni period"
                description="Otvorite fiskalni period i uvezite bruto bilans da biste dobili menadžerski pregled."
                action={
                  <Button variant="secondary" onClick={() => navigate('/periodi')}>
                    Otvori Periode
                  </Button>
                }
              />
            </Card>
          ) : overviewQuery.isLoading ? (
            <Card><Spinner /></Card>
          ) : overviewQuery.isError ? (
            <ErrorNotice error={overviewQuery.error} onRetry={() => overviewQuery.refetch()} />
          ) : data ? (
            <>
              {/* Executive KPI Dashboard sa semaforima */}
              {execKpi && (
                <Card>
                  <CardHeader
                    title="Executive KPI Dashboard (semafori za upravni odbor)"
                    description={`Likvidnost, zaduženost i profitabilnost za ${execKpi.periodLabel} · Neto dug: ${formatDecimal(execKpi.netDebt)} ${execKpi.currency}`}
                    actions={
                      canWriteCtrl ? (
                        <Button variant="secondary" onClick={() => setThresholdsOpen(true)}>
                          Podesi pragove
                        </Button>
                      ) : undefined
                    }
                  />
                  <div className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-2 lg:grid-cols-3">
                    {execKpi.cards.map((card) => (
                      <div key={card.key} className="rounded border border-rule bg-ground p-3.5">
                        <div className="flex items-center justify-between gap-2">
                          <span className="text-xs font-medium text-ink-soft">{card.category}</span>
                          <Badge tone={trafficTone(card.trafficLight)}>{trafficLabel(card.trafficLight)}</Badge>
                        </div>
                        <div className="mt-1 text-sm font-medium text-ink">{card.label}</div>
                        <div className="mt-1 tabular text-lg font-semibold text-ink">
                          {formatExecKpi(card, execKpi.currency)}
                        </div>
                        <div className="mt-1 text-xs text-ink-faint">{card.formula}</div>
                      </div>
                    ))}
                  </div>
                </Card>
              )}

              {/* AI Izvršni sažetak */}
              <Card>
                <CardHeader
                  title="Izvršni sažetak za menadžment"
                  description={`Svi brojevi potiču iz determinističkog obračuna za period ${data.periodLabel}.`}
                  actions={data.isVip ? <Badge tone="accent">VIP paket</Badge> : undefined}
                />
                <ul className="list-disc space-y-1.5 py-3 pl-8 pr-4 text-sm text-ink">
                  {data.executiveSummaryBullets.map((b, i) => (
                    <li key={i}>{b}</li>
                  ))}
                </ul>
              </Card>

              {/* Operativne KPI kartice */}
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
                {data.kpis.cards.map((card) => (
                  <Card key={card.key} className="p-3.5">
                    <div className="text-xs font-medium text-ink-soft">{card.label}</div>
                    <div className="mt-1 text-lg font-semibold tabular text-ink">
                      {formatKpi(card, data.currency)}
                    </div>
                    <div className="mt-1.5 flex items-center justify-between text-xs text-ink-faint">
                      <span>{data.comparePeriodLabel ? `vs ${data.comparePeriodLabel}` : 'Tekući period'}</span>
                      {card.changePct !== null && card.changePct !== undefined && (
                        <Badge tone={card.changePct >= 0 ? 'good' : 'warn'}>
                          {card.changePct >= 0 ? '▲' : '▼'} {Math.abs(Math.round(card.changePct))} %
                        </Badge>
                      )}
                    </div>
                  </Card>
                ))}
              </div>

              {/* Grafikon + Struktura troškova */}
              <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                <Card>
                  <CardHeader title="Prihodi, rashodi i EBITDA" description={`Pregled u ${data.currency}`} />
                  <FinancialBarChart
                    revenue={data.kpis.revenue}
                    expenses={data.kpis.expenses}
                    ebitda={data.kpis.ebitda}
                    currency={data.currency}
                  />
                </Card>

                <Card>
                  <CardHeader title="Struktura poslovnih troškova" />
                  {data.topExpenseCategories.length === 0 ? (
                    <EmptyState title="Nema evidentiranih troškova" description="U periodu nema pozicija poslovnih rashoda." />
                  ) : (
                    <Table>
                      <thead>
                        <tr>
                          <Th>Kategorija</Th>
                          <Th numeric>Tekući</Th>
                          <Th numeric>Promjena</Th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.topExpenseCategories.map((e) => (
                          <Tr key={e.aopCode}>
                            <Td>{e.label}</Td>
                            <Td numeric>{formatDecimal(e.currentAmount)}</Td>
                            <Td numeric className="text-xs text-ink-soft">{formatPercent(e.variancePct)}</Td>
                          </Tr>
                        ))}
                      </tbody>
                    </Table>
                  )}
                </Card>
              </div>

              {/* Rolling anomalije sa revizijskim pregledom i drill-downom */}
              {rollingAnomalies.length > 0 && (
                <Card>
                  <CardHeader
                    title={`Kontroling anomalije i neprirodna salda (${rollingAnomalies.length})`}
                    description="Automatsko označavanje konta sa odstupanjem > 20% od prosjeka prethodnih mjeseci i neprirodnih salda."
                  />
                  <Table>
                    <thead>
                      <tr>
                        <Th>Status</Th>
                        <Th>Konto</Th>
                        <Th>Anomalija</Th>
                        <Th className="text-right">Radnje</Th>
                      </tr>
                    </thead>
                    <tbody>
                      {rollingAnomalies.map((a) => (
                        <Tr key={a.anomalyKey}>
                          <Td className="whitespace-nowrap">
                            <div className="flex flex-wrap gap-1">
                              <Badge tone={a.severity === 'high' ? 'bad' : 'warn'}>{a.severity}</Badge>
                              <Badge tone={a.reviewStatus === 'Reviewed' ? 'good' : a.reviewStatus === 'Dismissed' ? 'neutral' : 'warn'}>
                                {a.reviewStatus === 'Reviewed' ? 'Provjereno' : a.reviewStatus === 'Dismissed' ? 'Odbačeno' : 'Otvoreno'}
                              </Badge>
                            </div>
                          </Td>
                          <Td className="font-mono text-xs">{a.accountCode ?? '—'}</Td>
                          <Td>
                            <div className="font-medium text-ink">{a.title}</div>
                            <div className="text-xs text-ink-soft">{a.explanation}</div>
                            {a.reviewComment && (
                              <div className="mt-0.5 text-xs text-accent">Komentar: {a.reviewComment}</div>
                            )}
                          </Td>
                          <Td className="text-right whitespace-nowrap">
                            <div className="flex justify-end gap-1">
                              {a.accountCode && (
                                <Button
                                  variant="ghost"
                                  onClick={() => setDrillTarget({ title: a.title, accountPrefixes: a.accountCode! })}
                                >
                                  Drill-down
                                </Button>
                              )}
                              {canWriteCtrl && (
                                <Button
                                  variant="secondary"
                                  onClick={() => {
                                    setReviewTarget(a);
                                    setReviewStatus(a.reviewStatus);
                                    setReviewComment(a.reviewComment ?? '');
                                  }}
                                >
                                  Pregledaj
                                </Button>
                              )}
                            </div>
                          </Td>
                        </Tr>
                      ))}
                    </tbody>
                  </Table>
                </Card>
              )}

              {/* Aging i Top 10 kupaca */}
              {data.receivablesAging && data.receivablesAging.grandTotal > 0 && (
                <Card>
                  <CardHeader
                    title="Starosna struktura potraživanja (Aging)"
                    description={`Presjek na dan ${data.receivablesAging.asOfDate}`}
                  />
                  <div className="grid grid-cols-2 gap-3 border-b border-rule p-4 sm:grid-cols-4 text-sm">
                    <div className="rounded border border-rule bg-ground p-2.5">
                      <div className="text-xs text-ink-soft">0–30 dana</div>
                      <div className="mt-0.5 font-semibold tabular">{formatDecimal(data.receivablesAging.total0To30)}</div>
                    </div>
                    <div className="rounded border border-rule bg-ground p-2.5">
                      <div className="text-xs text-ink-soft">31–60 dana</div>
                      <div className="mt-0.5 font-semibold tabular">{formatDecimal(data.receivablesAging.total31To60)}</div>
                    </div>
                    <div className="rounded border border-rule bg-ground p-2.5">
                      <div className="text-xs text-ink-soft">61–90 dana</div>
                      <div className="mt-0.5 font-semibold tabular">{formatDecimal(data.receivablesAging.total61To90)}</div>
                    </div>
                    <div className="rounded border border-bad bg-bad-wash p-2.5">
                      <div className="text-xs text-bad">90+ dana (rizično)</div>
                      <div className="mt-0.5 font-semibold tabular text-bad">{formatDecimal(data.receivablesAging.totalOver90)}</div>
                    </div>
                  </div>
                </Card>
              )}

              {data.topCustomers.length > 0 && (
                <Card>
                  <CardHeader title="Top 10 kupaca" />
                  <Table>
                    <thead>
                      <tr>
                        <Th>Partner</Th>
                        <Th numeric>Duguje</Th>
                        <Th numeric>Potražuje</Th>
                        <Th numeric>Otvoreni saldo</Th>
                        <Th numeric>Knjiženja</Th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.topCustomers.map((c) => (
                        <Tr key={c.partnerName}>
                          <Td className="font-medium">{c.partnerName}</Td>
                          <Td numeric>{formatDecimal(c.totalDebit)}</Td>
                          <Td numeric>{formatDecimal(c.totalCredit)}</Td>
                          <Td numeric className="font-semibold">{formatDecimal(c.netBalance)}</Td>
                          <Td numeric>{c.transactionCount}</Td>
                        </Tr>
                      ))}
                    </tbody>
                  </Table>
                </Card>
              )}
            </>
          ) : null}
        </>
      )}

      {/* Modal: Pragovi semafora */}
      <Modal
        open={thresholdsOpen}
        onClose={() => setThresholdsOpen(false)}
        title="Podešavanje pragova KPI semafora"
        wide
        footer={
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setThresholdsOpen(false)}>Odustani</Button>
            <Button variant="primary" disabled={saveThresholdsMutation.isPending} onClick={() => saveThresholdsMutation.mutate()}>
              Sačuvaj pragove
            </Button>
          </div>
        }
      >
        <Table>
          <thead>
            <tr>
              <Th>Pokazatelj</Th>
              <Th numeric>Zeleno prag</Th>
              <Th numeric>Žuto prag</Th>
            </tr>
          </thead>
          <tbody>
            {draftThresholds.map((t, idx) => (
              <Tr key={t.metricKey}>
                <Td>
                  <div className="font-medium text-ink">{t.label}</div>
                  <div className="text-xs text-ink-faint">{t.higherIsBetter ? 'Više je bolje' : 'Niže je bolje'}</div>
                </Td>
                <Td numeric>
                  <Input
                    type="number"
                    step="0.1"
                    value={t.greenThreshold}
                    onChange={(e) => {
                      const val = Number(e.target.value);
                      setDraftThresholds((prev) => prev.map((x, i) => (i === idx ? { ...x, greenThreshold: val } : x)));
                    }}
                  />
                </Td>
                <Td numeric>
                  <Input
                    type="number"
                    step="0.1"
                    value={t.yellowThreshold}
                    onChange={(e) => {
                      const val = Number(e.target.value);
                      setDraftThresholds((prev) => prev.map((x, i) => (i === idx ? { ...x, yellowThreshold: val } : x)));
                    }}
                  />
                </Td>
              </Tr>
            ))}
          </tbody>
        </Table>
      </Modal>

      {/* Modal: Pregled anomalije */}
      <Modal
        open={Boolean(reviewTarget)}
        onClose={() => setReviewTarget(null)}
        title={reviewTarget ? `Pregled anomalije — ${reviewTarget.title}` : 'Pregled anomalije'}
        footer={
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setReviewTarget(null)}>Odustani</Button>
            <Button variant="primary" disabled={reviewAnomalyMutation.isPending} onClick={() => reviewAnomalyMutation.mutate()}>
              Sačuvaj pregled
            </Button>
          </div>
        }
      >
        <div className="space-y-3">
          <Field label="Status obrade" htmlFor="an-rev-status">
            <Select
              id="an-rev-status"
              value={reviewStatus}
              onChange={(e) => setReviewStatus(e.target.value as 'Reviewed' | 'Dismissed' | 'Open')}
            >
              <option value="Reviewed">Provjereno (opravdano)</option>
              <option value="Dismissed">Odbačeno (nije greška)</option>
              <option value="Open">Otvoreno</option>
            </Select>
          </Field>
          <Field label="Komentar za revizijski trag" htmlFor="an-rev-comment">
            <Input
              id="an-rev-comment"
              value={reviewComment}
              onChange={(e) => setReviewComment(e.target.value)}
              placeholder="npr. Sezonska marketinška kampanja odobrena od uprave."
            />
          </Field>
        </div>
      </Modal>

      <DrillDownModal
        tenantId={tenantId}
        periodId={periodId}
        currency={data?.currency ?? 'BAM'}
        target={drillTarget}
        onClose={() => setDrillTarget(null)}
      />
    </>
  );
}
