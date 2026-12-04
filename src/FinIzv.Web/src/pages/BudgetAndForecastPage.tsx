import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  BudgetVersionDetail,
  BudgetVersionSummary,
  CurrentUser,
  fileToBase64,
  FiscalPeriodItem,
  RollingForecastResult,
  TenantItem,
  VarianceAnalysisResult,
  WhatIfParameters,
  WhatIfScenarioItem,
  WhatIfSimulationResult,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime, formatDecimal, formatPercent, UNMEASURABLE_MARK } from '../lib/format';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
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

type Tab = 'budgets' | 'variance' | 'reforecast' | 'whatif';

const BUDGET_CAT_OPTIONS = [
  { code: 'REVENUE', label: 'Prihodi od prodaje i poslovni prihodi' },
  { code: 'COGS', label: 'Direktni troškovi (COGS)' },
  { code: 'OPEX_PAYROLL', label: 'Plate i lična primanja' },
  { code: 'OPEX_ENERGY', label: 'Energija i gorivo' },
  { code: 'OPEX_TRANSPORT', label: 'Transport i logistika' },
  { code: 'OPEX_MARKETING', label: 'Marketing i reklama' },
  { code: 'OPEX_RENT_MAINT', label: 'Zakup i održavanje' },
  { code: 'OPEX_SERVICES', label: 'Usluge' },
  { code: 'OPEX_OTHER', label: 'Ostali OPEX' },
  { code: 'DEPRECIATION', label: 'Amortizacija' },
  { code: 'FIN_EXPENSE', label: 'Kamate i finansijski rashodi' },
  { code: 'TAX', label: 'Porez na dobit' },
];

export function BudgetAndForecastPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWriteBudget = hasPermission(user.permissions, P.BudgetsAssignedWrite);
  const canApproveBudget = hasPermission(user.permissions, P.BudgetsAssignedApprove);
  const canWriteCtrl = hasPermission(user.permissions, P.ControllingAssignedWrite);

  const [tab, setTab] = useState<Tab>('budgets');
  const [tenantId, setTenantId] = useState('');
  const [fiscalYear, setFiscalYear] = useState<number>(new Date().getFullYear());
  const [selectedBudgetId, setSelectedBudgetId] = useState('');
  const [selectedPeriodId, setSelectedPeriodId] = useState('');
  const [varianceScope, setVarianceScope] = useState<'Month' | 'YTD' | 'FullYear'>('YTD');
  const [varianceMonth, setVarianceMonth] = useState<string>('6');
  const [cutoffMonth, setCutoffMonth] = useState<string>('');
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Kreiranje verzije budžeta
  const [createOpen, setCreateOpen] = useState(false);
  const [newBudgetName, setNewBudgetName] = useState('');
  const [newBudgetType, setNewBudgetType] = useState<'Budget' | 'Reforecast'>('Budget');

  // Dodavanje stavke budžeta (godišnji iznos sa raspodjelom)
  const [lineTargetType, setLineTargetType] = useState<'PnlCategory' | 'AccountPrefix'>('PnlCategory');
  const [lineTargetCode, setLineTargetCode] = useState('REVENUE');
  const [lineTargetLabel, setLineTargetLabel] = useState('');
  const [lineAnnualAmount, setLineAnnualAmount] = useState('');
  const [lineUseSeasonality, setLineUseSeasonality] = useState(false);
  const fileRef = useRef<HTMLInputElement>(null);

  // What-If klizači
  const [whatIfParams, setWhatIfParams] = useState<WhatIfParameters>({
    revenueDeltaPct: 0,
    cogsDeltaPct: 0,
    payrollDeltaPct: 0,
    otherOpexDeltaPct: 0,
    dsoDeltaDays: 0,
    dpoDeltaDays: 0,
    dioDeltaDays: 0,
    taxRatePct: 10,
  });
  const [scenarioName, setScenarioName] = useState('');
  const [scenarioDesc, setScenarioDesc] = useState('');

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
      if (!periodsQuery.data.some((p) => p.id === selectedPeriodId)) {
        setSelectedPeriodId(periodsQuery.data[0].id);
        setFiscalYear(periodsQuery.data[0].year);
      }
    }
  }, [periodsQuery.data, selectedPeriodId]);

  const selectedTenant = tenantsQuery.data?.find((t) => t.id === tenantId);
  const currency = selectedTenant?.currency ?? 'BAM';

  const budgetsQuery = useQuery({
    queryKey: ['budgets', tenantId, fiscalYear],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<BudgetVersionSummary[]>(`/api/v1/budgets?tenantId=${tenantId}&fiscalYear=${fiscalYear}`),
  });

  useEffect(() => {
    if (budgetsQuery.data && budgetsQuery.data.length > 0) {
      if (!budgetsQuery.data.some((b) => b.id === selectedBudgetId)) {
        setSelectedBudgetId(budgetsQuery.data[0].id);
      }
    } else {
      setSelectedBudgetId('');
    }
  }, [budgetsQuery.data, selectedBudgetId]);

  const budgetDetailQuery = useQuery({
    queryKey: ['budget-detail', selectedBudgetId],
    enabled: Boolean(selectedBudgetId && tab === 'budgets'),
    queryFn: () => apiFetch<BudgetVersionDetail>(`/api/v1/budgets/${selectedBudgetId}`),
  });

  const varianceQuery = useQuery({
    queryKey: ['budget-variance', tenantId, fiscalYear, selectedBudgetId, varianceScope, varianceMonth],
    enabled: Boolean(tenantId && selectedBudgetId && tab === 'variance'),
    queryFn: () => {
      const qs = new URLSearchParams({
        tenantId,
        fiscalYear: String(fiscalYear),
        budgetVersionId: selectedBudgetId,
        scope: varianceScope,
      });
      if (varianceScope !== 'FullYear' && varianceMonth) qs.set('month', varianceMonth);
      return apiFetch<VarianceAnalysisResult>(`/api/v1/budgets/variance?${qs.toString()}`);
    },
  });

  const reforecastQuery = useQuery({
    queryKey: ['budget-reforecast', tenantId, fiscalYear, selectedBudgetId, cutoffMonth],
    enabled: Boolean(tenantId && tab === 'reforecast'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalYear: String(fiscalYear) });
      if (selectedBudgetId) qs.set('budgetVersionId', selectedBudgetId);
      if (cutoffMonth) qs.set('actualThroughMonth', cutoffMonth);
      return apiFetch<RollingForecastResult>(`/api/v1/budgets/reforecast?${qs.toString()}`);
    },
  });

  const whatIfQuery = useQuery({
    queryKey: ['what-if-sim', tenantId, selectedPeriodId, whatIfParams],
    enabled: Boolean(tenantId && selectedPeriodId && tab === 'whatif'),
    queryFn: () => {
      const qs = new URLSearchParams({
        tenantId,
        fiscalPeriodId: selectedPeriodId,
        revenueDeltaPct: String(whatIfParams.revenueDeltaPct),
        cogsDeltaPct: String(whatIfParams.cogsDeltaPct),
        payrollDeltaPct: String(whatIfParams.payrollDeltaPct),
        otherOpexDeltaPct: String(whatIfParams.otherOpexDeltaPct),
        dsoDeltaDays: String(whatIfParams.dsoDeltaDays),
        dpoDeltaDays: String(whatIfParams.dpoDeltaDays),
        dioDeltaDays: String(whatIfParams.dioDeltaDays),
        taxRatePct: String(whatIfParams.taxRatePct),
      });
      return apiFetch<WhatIfSimulationResult>(`/api/v1/budgets/what-if/simulate?${qs.toString()}`);
    },
  });

  const scenariosQuery = useQuery({
    queryKey: ['what-if-scenarios', tenantId, selectedPeriodId],
    enabled: Boolean(tenantId && tab === 'whatif'),
    queryFn: () =>
      apiFetch<WhatIfScenarioItem[]>(
        `/api/v1/budgets/what-if/scenarios?tenantId=${tenantId}${selectedPeriodId ? `&fiscalPeriodId=${selectedPeriodId}` : ''}`,
      ),
  });

  const createBudgetMutation = useMutation({
    mutationFn: () =>
      apiFetch<BudgetVersionDetail>('/api/v1/budgets', {
        method: 'POST',
        body: JSON.stringify({ tenantId, fiscalYear, name: newBudgetName.trim(), versionType: newBudgetType }),
      }),
    onSuccess: (created) => {
      setCreateOpen(false);
      setNewBudgetName('');
      setSelectedBudgetId(created.id);
      qc.invalidateQueries({ queryKey: ['budgets', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: `✓ Kreirana verzija budžeta „${created.name}“.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Kreiranje budžeta nije uspjelo.' }),
  });

  const addLineMutation = useMutation({
    mutationFn: () => {
      const ann = Number(lineAnnualAmount.replace(',', '.'));
      if (!Number.isFinite(ann)) throw new Error('Unesite ispravan godišnji iznos.');
      const defaultLbl =
        lineTargetType === 'PnlCategory'
          ? BUDGET_CAT_OPTIONS.find((c) => c.code === lineTargetCode)?.label ?? lineTargetCode
          : `Konto ${lineTargetCode}*`;
      return apiFetch<BudgetVersionDetail>(`/api/v1/budgets/${selectedBudgetId}/lines`, {
        method: 'PUT',
        body: JSON.stringify({
          budgetVersionId: selectedBudgetId,
          replaceAll: false,
          lines: [
            {
              targetType: lineTargetType,
              targetCode: lineTargetCode.trim(),
              targetLabel: lineTargetLabel.trim() || defaultLbl,
              annualAmount: ann,
              usePriorYearSeasonality: lineUseSeasonality,
            },
          ],
        }),
      });
    },
    onSuccess: () => {
      setLineAnnualAmount('');
      setLineTargetLabel('');
      qc.invalidateQueries({ queryKey: ['budget-detail', selectedBudgetId] });
      qc.invalidateQueries({ queryKey: ['budgets', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: '✓ Stavka budžeta raspoređena na 12 mjeseci i sačuvana.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Greška pri upisu stavke.' }),
  });

  const uploadBudgetMutation = useMutation({
    mutationFn: async (file: File) => {
      const b64 = await fileToBase64(file);
      return apiFetch<BudgetVersionDetail>(`/api/v1/budgets/${selectedBudgetId}/upload-base64`, {
        method: 'POST',
        body: JSON.stringify({ fileName: file.name, fileContentBase64: b64, replaceAll: true }),
      });
    },
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['budget-detail', selectedBudgetId] });
      qc.invalidateQueries({ queryKey: ['budgets', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: `✓ Uvezeno ${res.lines.length} stavki budžeta iz fajla.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Uvoz fajla budžeta nije uspio.' }),
    onSettled: () => {
      if (fileRef.current) fileRef.current.value = '';
    },
  });

  const approveBudgetMutation = useMutation({
    mutationFn: () => apiFetch<BudgetVersionDetail>(`/api/v1/budgets/${selectedBudgetId}/approve`, { method: 'POST' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['budget-detail', selectedBudgetId] });
      qc.invalidateQueries({ queryKey: ['budgets', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: '✓ Verzija budžeta je odobrena i aktivirana.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Odobrenje budžeta nije uspjelo.' }),
  });

  const saveScenarioMutation = useMutation({
    mutationFn: () =>
      apiFetch<WhatIfScenarioItem>('/api/v1/budgets/what-if/scenarios', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: selectedPeriodId,
          name: scenarioName.trim(),
          description: scenarioDesc.trim() || null,
          parameters: whatIfParams,
        }),
      }),
    onSuccess: (s) => {
      setScenarioName('');
      setScenarioDesc('');
      qc.invalidateQueries({ queryKey: ['what-if-scenarios', tenantId, selectedPeriodId] });
      setNotice({ tone: 'good', text: `✓ Sačuvan Šta-ako scenario „${s.name}“.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje scenarija nije uspjelo.' }),
  });

  const deleteScenarioMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/budgets/what-if/scenarios/${id}`, { method: 'DELETE' }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['what-if-scenarios', tenantId, selectedPeriodId] }),
  });

  const detail = budgetDetailQuery.data;
  const variance = varianceQuery.data;
  const reforecast = reforecastQuery.data;
  const sim = whatIfQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Budžeti, Plan vs. Ostvarenje, Rolling Forecast i Šta-ako</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Unos 12-mjesečnog budžeta (po P&amp;L grupama ili sintetičkim kontima), analiza odstupanja, reforecast do kraja godine i simulacija scenarija.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Parametri plana"
          actions={
            canWriteBudget && tenantId ? (
              <Button variant="primary" onClick={() => setCreateOpen(true)}>
                + Nova verzija budžeta
              </Button>
            ) : undefined
          }
        />
        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-3">
            <Field label="Firma" htmlFor="bud-tenant">
              <Select id="bud-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                ))}
              </Select>
            </Field>
            <Field label="Fiskalna godina" htmlFor="bud-year">
              <Input
                id="bud-year"
                type="number"
                min={2000}
                max={2100}
                value={fiscalYear}
                onChange={(e) => setFiscalYear(Number(e.target.value))}
              />
            </Field>
            <Field label="Verzija budžeta" htmlFor="bud-version">
              <Select id="bud-version" value={selectedBudgetId} onChange={(e) => setSelectedBudgetId(e.target.value)}>
                {budgetsQuery.data?.length ? (
                  budgetsQuery.data.map((b) => (
                    <option key={b.id} value={b.id}>
                      {b.name} ({b.status === 'Approved' ? 'Odobren' : 'Nacrt'})
                    </option>
                  ))
                ) : (
                  <option value="">Nema kreiranih budžeta</option>
                )}
              </Select>
            </Field>
          </div>
        </Toolbar>
      </Card>

      <div className="flex flex-wrap gap-2">
        {(
          [
            ['budgets', 'Budžeti (12 mjeseci)'],
            ['variance', 'Plan vs. Ostvarenje'],
            ['reforecast', 'Rolling Forecast (YTD + Plan)'],
            ['whatif', 'Šta-ako (What-If) simulator'],
          ] as [Tab, string][]
        ).map(([k, lbl]) => (
          <Button key={k} variant={tab === k ? 'primary' : 'secondary'} onClick={() => setTab(k)}>
            {lbl}
          </Button>
        ))}
      </div>

      {tab === 'budgets' ? (
        !selectedBudgetId ? (
          <Card>
            <EmptyState
              title={`Nema budžeta za ${fiscalYear}. godinu`}
              description="Kreirajte novu verziju budžeta da biste unosili mjesečne planove ili uvezli XLSX/CSV fajl."
              action={canWriteBudget ? <Button variant="primary" onClick={() => setCreateOpen(true)}>Kreiraj budžet</Button> : undefined}
            />
          </Card>
        ) : budgetDetailQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : detail ? (
          <Card>
            <CardHeader
              title={`${detail.name} (${detail.fiscalYear}.)`}
              description={`Tip: ${detail.versionType} · Status: ${detail.status === 'Approved' ? 'Odobren' : 'Nacrt'}`}
              actions={
                <div className="flex flex-wrap items-center gap-2">
                  {canWriteBudget && detail.status !== 'Approved' && (
                    <>
                      <input
                        ref={fileRef}
                        type="file"
                        accept=".xlsx,.csv,.txt"
                        className="hidden"
                        onChange={(e) => {
                          const f = e.target.files?.[0];
                          if (f) uploadBudgetMutation.mutate(f);
                        }}
                      />
                      <Button variant="secondary" disabled={uploadBudgetMutation.isPending} onClick={() => fileRef.current?.click()}>
                        {uploadBudgetMutation.isPending ? 'Uvozim…' : 'Uvezi XLSX / CSV'}
                      </Button>
                    </>
                  )}
                  {canApproveBudget && detail.status !== 'Approved' && detail.lines.length > 0 && (
                    <Button variant="primary" disabled={approveBudgetMutation.isPending} onClick={() => approveBudgetMutation.mutate()}>
                      Odobri budžet
                    </Button>
                  )}
                </div>
              }
            />
            {canWriteBudget && detail.status !== 'Approved' && (
              <Toolbar>
                <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
                  <Field label="Nivo plana" htmlFor="bl-type">
                    <Select
                      id="bl-type"
                      value={lineTargetType}
                      onChange={(e) => {
                        const v = e.target.value as 'PnlCategory' | 'AccountPrefix';
                        setLineTargetType(v);
                        setLineTargetCode(v === 'PnlCategory' ? 'REVENUE' : '520');
                      }}
                    >
                      <option value="PnlCategory">Upravljačka P&amp;L grupa</option>
                      <option value="AccountPrefix">Sintetički konto (prefiks)</option>
                    </Select>
                  </Field>
                  {lineTargetType === 'PnlCategory' ? (
                    <Field label="P&L grupa" htmlFor="bl-cat">
                      <Select id="bl-cat" value={lineTargetCode} onChange={(e) => setLineTargetCode(e.target.value)}>
                        {BUDGET_CAT_OPTIONS.map((c) => (
                          <option key={c.code} value={c.code}>{c.label}</option>
                        ))}
                      </Select>
                    </Field>
                  ) : (
                    <Field label="Prefiks konta" htmlFor="bl-acc">
                      <Input id="bl-acc" value={lineTargetCode} onChange={(e) => setLineTargetCode(e.target.value)} placeholder="npr. 520 ili 535" />
                    </Field>
                  )}
                  <Field label={`Godišnji plan (${currency})`} htmlFor="bl-annual">
                    <Input id="bl-annual" value={lineAnnualAmount} onChange={(e) => setLineAnnualAmount(e.target.value)} placeholder="npr. 360000" />
                  </Field>
                  <div className="flex items-end pb-1.5">
                    <Checkbox
                      label="Sezonalnost prošle god."
                      checked={lineUseSeasonality}
                      onChange={(e) => setLineUseSeasonality(e.target.checked)}
                    />
                  </div>
                  <div className="flex items-end">
                    <Button variant="primary" disabled={addLineMutation.isPending || !lineAnnualAmount.trim()} onClick={() => addLineMutation.mutate()}>
                      Rasporedi i dodaj
                    </Button>
                  </div>
                </div>
              </Toolbar>
            )}
            {detail.lines.length === 0 ? (
              <EmptyState
                title="Budžet još nema stavki"
                description="Dodajte stavke gore (uz automatsku raspodjelu godišnjeg iznosa na 12 mjeseci) ili uvezite XLSX/CSV fajl."
              />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Pozicija / Konto</Th>
                    <Th numeric>Jan</Th>
                    <Th numeric>Feb</Th>
                    <Th numeric>Mar</Th>
                    <Th numeric>Apr</Th>
                    <Th numeric>Maj</Th>
                    <Th numeric>Jun</Th>
                    <Th numeric>Jul–Dec</Th>
                    <Th numeric>Godišnje ({currency})</Th>
                  </tr>
                </thead>
                <tbody>
                  {detail.lines.map((l) => {
                    const h2 = l.m07 + l.m08 + l.m09 + l.m10 + l.m11 + l.m12;
                    return (
                      <Tr key={l.id}>
                        <Td>
                          <div className="font-medium text-ink">{l.targetLabel}</div>
                          <div className="font-mono text-xs text-ink-faint">
                            {l.targetType === 'AccountPrefix' ? `Konto ${l.targetCode}*` : l.targetCode}
                          </div>
                        </Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m01)}</Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m02)}</Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m03)}</Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m04)}</Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m05)}</Td>
                        <Td numeric className="tabular text-xs">{formatDecimal(l.m06)}</Td>
                        <Td numeric className="tabular text-xs text-ink-soft">{formatDecimal(h2)}</Td>
                        <Td numeric className="tabular font-semibold">{formatDecimal(l.annualTotal)}</Td>
                      </Tr>
                    );
                  })}
                </tbody>
              </Table>
            )}
          </Card>
        ) : null
      ) : tab === 'variance' ? (
        <div className="space-y-4">
          <Card>
            <Toolbar>
              <div className="flex flex-wrap items-end gap-3">
                <div className="w-48">
                  <Field label="Opseg poređenja" htmlFor="var-scope">
                    <Select id="var-scope" value={varianceScope} onChange={(e) => setVarianceScope(e.target.value as 'Month' | 'YTD' | 'FullYear')}>
                      <option value="Month">Pojedinačni mjesec</option>
                      <option value="YTD">YTD (Jan–M)</option>
                      <option value="FullYear">Cijela godina</option>
                    </Select>
                  </Field>
                </div>
                {varianceScope !== 'FullYear' && (
                  <div className="w-40">
                    <Field label="Mjesec" htmlFor="var-month">
                      <Select id="var-month" value={varianceMonth} onChange={(e) => setVarianceMonth(e.target.value)}>
                        {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map((m) => (
                          <option key={m} value={String(m)}>Mjesec {m}</option>
                        ))}
                      </Select>
                    </Field>
                  </div>
                )}
              </div>
            </Toolbar>
          </Card>

          {!selectedBudgetId ? (
            <Card><EmptyState title="Izaberite verziju budžeta" description="Prvo kreirajte budžet na tabu Budžeti." /></Card>
          ) : varianceQuery.isLoading ? (
            <Card><Spinner /></Card>
          ) : varianceQuery.isError ? (
            <ErrorNotice error={varianceQuery.error} onRetry={() => varianceQuery.refetch()} />
          ) : variance ? (
            <Card>
              <CardHeader
                title={`Plan vs. Ostvarenje — ${variance.budgetName} (${variance.scope}${variance.month ? ` · M${variance.month}` : ''})`}
                description={`Ostvareni prihodi: ${formatDecimal(variance.actualRevenue)} vs. Plan: ${formatDecimal(variance.budgetRevenue)} ${currency}`}
              />
              <Table>
                <thead>
                  <tr>
                    <Th>Pozicija</Th>
                    <Th numeric>Ostvareno ({currency})</Th>
                    <Th numeric>Planirano ({currency})</Th>
                    <Th numeric>Odstupanje ({currency})</Th>
                    <Th numeric>Odstupanje %</Th>
                  </tr>
                </thead>
                <tbody>
                  {variance.lines.map((l, i) => (
                    <Tr key={`${l.code}-${i}`} className={l.isSubtotal ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className={l.isSubtotal ? 'font-semibold' : ''}>{l.label}</Td>
                      <Td numeric className="tabular">{formatDecimal(l.actual)}</Td>
                      <Td numeric className="tabular text-ink-soft">{formatDecimal(l.budget)}</Td>
                      <Td numeric className="tabular">
                        <Badge tone={l.isFavorable === true ? 'good' : l.isFavorable === false ? 'bad' : 'neutral'}>
                          {l.varianceAmount >= 0 ? '+' : ''}{formatDecimal(l.varianceAmount)}
                        </Badge>
                      </Td>
                      <Td numeric className="tabular text-ink-soft">
                        {l.variancePct != null ? `${l.variancePct >= 0 ? '+' : ''}${formatPercent(l.variancePct)}` : UNMEASURABLE_MARK}
                      </Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            </Card>
          ) : null}
        </div>
      ) : tab === 'reforecast' ? (
        <div className="space-y-4">
          <Card>
            <Toolbar>
              <div className="w-60">
                <Field label="Ostvareno zaključno sa mjesecom" htmlFor="rf-cutoff">
                  <Select id="rf-cutoff" value={cutoffMonth} onChange={(e) => setCutoffMonth(e.target.value)}>
                    <option value="">Automatski (zadnji mjesec sa podacima)</option>
                    {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map((m) => (
                      <option key={m} value={String(m)}>Zaključno sa mjesecom {m}</option>
                    ))}
                  </Select>
                </Field>
              </div>
            </Toolbar>
          </Card>

          {reforecastQuery.isLoading ? (
            <Card><Spinner /></Card>
          ) : reforecastQuery.isError ? (
            <ErrorNotice error={reforecastQuery.error} onRetry={() => reforecastQuery.refetch()} />
          ) : reforecast ? (
            <>
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                <Card className="p-4">
                  <div className="text-xs text-ink-soft">Projekcija prihoda (Full Year Reforecast)</div>
                  <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(reforecast.fullYearReforecastRevenue)} {currency}</div>
                  <div className="mt-1 text-xs text-ink-faint">
                    YTD ostvareno: {formatDecimal(reforecast.ytdActualRevenue)} · Plan ostatka: {formatDecimal(reforecast.remainingForecastRevenue)}
                  </div>
                </Card>
                <Card className="p-4">
                  <div className="text-xs text-ink-soft">Projekcija EBITDA do kraja godine</div>
                  <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(reforecast.fullYearReforecastEbitda)} {currency}</div>
                  <div className="mt-1 text-xs text-ink-faint">
                    Originalni budžet: {formatDecimal(reforecast.fullYearBudgetEbitda)} {currency}
                  </div>
                </Card>
                <Card className="p-4">
                  <div className="text-xs text-ink-soft">Projekcija neto dobiti</div>
                  <div className="mt-1 tabular text-lg font-semibold text-ink">{formatDecimal(reforecast.fullYearReforecastNetProfit)} {currency}</div>
                  <div className="mt-1 text-xs text-ink-faint">
                    Budžet: {formatDecimal(reforecast.fullYearBudgetNetProfit)}
                    {reforecast.priorYearNetProfit != null ? ` · Prošla god.: ${formatDecimal(reforecast.priorYearNetProfit)}` : ''}
                  </div>
                </Card>
              </div>

              <Card>
                <CardHeader
                  title={`Rolling Forecast (YTD do M${reforecast.actualThroughMonth} + Plan ostatka ${reforecast.fiscalYear}.)`}
                  description="Zeleni badge označava stvarne mjesece (Actual), neutralni označava plan za ostatak godine (Forecast)."
                />
                <Table>
                  <thead>
                    <tr>
                      <Th>Mjesec</Th>
                      <Th>Izvor</Th>
                      <Th numeric>Prihodi</Th>
                      <Th numeric>EBITDA</Th>
                      <Th numeric>Neto dobit</Th>
                      <Th numeric>Budžet prihodi</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {reforecast.months.map((m) => (
                      <Tr key={m.month}>
                        <Td className="font-medium">{m.label}</Td>
                        <Td>
                          <Badge tone={m.source === 'Actual' ? 'good' : 'neutral'}>
                            {m.source === 'Actual' ? 'Actual' : 'Forecast'}
                          </Badge>
                        </Td>
                        <Td numeric className="tabular">{formatDecimal(m.revenue)}</Td>
                        <Td numeric className="tabular font-semibold">{formatDecimal(m.ebitda)}</Td>
                        <Td numeric className="tabular">{formatDecimal(m.netProfit)}</Td>
                        <Td numeric className="tabular text-ink-soft">{formatDecimal(m.budgetRevenue)}</Td>
                      </Tr>
                    ))}
                  </tbody>
                </Table>
              </Card>
            </>
          ) : null}
        </div>
      ) : (
        <div className="space-y-4">
          <Card>
            <CardHeader
              title="Šta-ako (What-If) interaktivni simulator"
              description="Pomjerajte klizače da trenutno vidite deterministički uticaj na EBITDA, neto dobit i projekciju gotovine."
              actions={
                <Button
                  variant="ghost"
                  onClick={() =>
                    setWhatIfParams({
                      revenueDeltaPct: 0,
                      cogsDeltaPct: 0,
                      payrollDeltaPct: 0,
                      otherOpexDeltaPct: 0,
                      dsoDeltaDays: 0,
                      dpoDeltaDays: 0,
                      dioDeltaDays: 0,
                      taxRatePct: 10,
                    })
                  }
                >
                  Resetuj klizače
                </Button>
              }
            />
            <div className="grid grid-cols-1 gap-4 p-4 sm:grid-cols-2 lg:grid-cols-4">
              <Field label="Bazni period" htmlFor="wi-period">
                <Select id="wi-period" value={selectedPeriodId} onChange={(e) => setSelectedPeriodId(e.target.value)}>
                  {periodsQuery.data?.map((p) => (
                    <option key={p.id} value={p.id}>{p.label}</option>
                  ))}
                </Select>
              </Field>
              {(
                [
                  ['revenueDeltaPct', 'Promjena prihoda (%)', -50, 50, 1],
                  ['cogsDeltaPct', 'Promjena nabavnih cijena / COGS (%)', -30, 30, 1],
                  ['payrollDeltaPct', 'Promjena troškova plata (%)', -30, 30, 1],
                  ['otherOpexDeltaPct', 'Promjena ostalog OPEX-a (%)', -30, 30, 1],
                  ['dsoDeltaDays', 'Promjena naplate DSO (dana)', -30, 60, 1],
                  ['dpoDeltaDays', 'Promjena plaćanja DPO (dana)', -30, 60, 1],
                  ['dioDeltaDays', 'Promjena zaliha DIO (dana)', -30, 60, 1],
                ] as [keyof WhatIfParameters, string, number, number, number][]
              ).map(([key, lbl, min, max, step]) => (
                <div key={key} className="space-y-1">
                  <div className="flex items-center justify-between text-xs">
                    <span className="font-medium text-ink">{lbl}</span>
                    <span className="tabular font-semibold text-accent">
                      {whatIfParams[key] > 0 ? '+' : ''}{whatIfParams[key]}
                    </span>
                  </div>
                  <input
                    type="range"
                    min={min}
                    max={max}
                    step={step}
                    value={whatIfParams[key]}
                    onChange={(e) => setWhatIfParams((prev) => ({ ...prev, [key]: Number(e.target.value) }))}
                    className="w-full accent-accent"
                  />
                </div>
              ))}
            </div>
          </Card>

          {whatIfQuery.isLoading ? (
            <Card><Spinner /></Card>
          ) : sim ? (
            <Card>
              <CardHeader
                title={`Rezultat simulacije — ${sim.periodLabel}`}
                description={`Uticaj obrtnog kapitala na keš: ${sim.workingCapitalCashImpact >= 0 ? '+' : ''}${formatDecimal(sim.workingCapitalCashImpact)} ${currency} · Ukupni operativni keš efekat: ${sim.operatingCashImpact >= 0 ? '+' : ''}${formatDecimal(sim.operatingCashImpact)} ${currency}`}
              />
              <Table>
                <thead>
                  <tr>
                    <Th>Pokazatelj</Th>
                    <Th numeric>Bazno ({currency})</Th>
                    <Th numeric>Simulirano ({currency})</Th>
                    <Th numeric>Razlika ({currency})</Th>
                    <Th numeric>Promjena %</Th>
                  </tr>
                </thead>
                <tbody>
                  {sim.comparisons.map((c) => (
                    <Tr key={c.key} className={c.key === 'ebitda' || c.key === 'ending_cash' ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className="font-medium">{c.label}</Td>
                      <Td numeric className="tabular">{formatDecimal(c.baseline)}</Td>
                      <Td numeric className="tabular font-semibold">{formatDecimal(c.simulated)}</Td>
                      <Td numeric className="tabular">
                        <Badge tone={c.delta > 0 ? 'good' : c.delta < 0 ? 'bad' : 'neutral'}>
                          {c.delta >= 0 ? '+' : ''}{formatDecimal(c.delta)}
                        </Badge>
                      </Td>
                      <Td numeric className="tabular text-ink-soft">
                        {c.deltaPct != null ? `${c.deltaPct >= 0 ? '+' : ''}${formatPercent(c.deltaPct)}` : UNMEASURABLE_MARK}
                      </Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>

              {canWriteCtrl && (
                <Toolbar>
                  <div className="flex flex-wrap items-end gap-3">
                    <div className="w-60">
                      <Field label="Naziv scenarija" htmlFor="wi-name">
                        <Input id="wi-name" value={scenarioName} onChange={(e) => setScenarioName(e.target.value)} placeholder="npr. Stresni scenario -10%" />
                      </Field>
                    </div>
                    <div className="w-72">
                      <Field label="Opis (opciono)" htmlFor="wi-desc">
                        <Input id="wi-desc" value={scenarioDesc} onChange={(e) => setScenarioDesc(e.target.value)} placeholder="Pad prihoda i rast plata" />
                      </Field>
                    </div>
                    <Button variant="primary" disabled={!scenarioName.trim() || saveScenarioMutation.isPending} onClick={() => saveScenarioMutation.mutate()}>
                      Sačuvaj scenario
                    </Button>
                  </div>
                </Toolbar>
              )}
            </Card>
          ) : null}

          {scenariosQuery.data && scenariosQuery.data.length > 0 && (
            <Card>
              <CardHeader title="Sačuvani Šta-ako scenariji" />
              <Table>
                <thead>
                  <tr>
                    <Th>Naziv</Th>
                    <Th numeric>Simulirana EBITDA</Th>
                    <Th numeric>Projekcija gotovine</Th>
                    <Th>Kreirano</Th>
                    <Th className="text-right">Radnja</Th>
                  </tr>
                </thead>
                <tbody>
                  {scenariosQuery.data.map((s) => (
                    <Tr key={s.id}>
                      <Td>
                        <div className="font-medium text-ink">{s.name}</div>
                        {s.description && <div className="text-xs text-ink-faint">{s.description}</div>}
                      </Td>
                      <Td numeric className="tabular font-semibold">{formatDecimal(s.result.simulatedEbitda)} {currency}</Td>
                      <Td numeric className="tabular">{formatDecimal(s.result.simulatedEndingCash)} {currency}</Td>
                      <Td className="text-xs text-ink-soft">{formatDateTime(s.createdAt)}</Td>
                      <Td className="text-right">
                        <div className="flex justify-end gap-2">
                          <Button variant="ghost" onClick={() => setWhatIfParams(s.parameters)}>Učitaj</Button>
                          {canWriteCtrl && (
                            <Button variant="ghost" onClick={() => deleteScenarioMutation.mutate(s.id)}>Obriši</Button>
                          )}
                        </div>
                      </Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            </Card>
          )}
        </div>
      )}

      <Modal
        open={createOpen}
        onClose={() => setCreateOpen(false)}
        title="Nova verzija budžeta"
        footer={
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setCreateOpen(false)}>Odustani</Button>
            <Button
              variant="primary"
              disabled={!newBudgetName.trim() || createBudgetMutation.isPending}
              onClick={() => createBudgetMutation.mutate()}
            >
              Kreiraj
            </Button>
          </div>
        }
      >
        <div className="space-y-3">
          <Field label="Naziv verzije" htmlFor="nb-name">
            <Input id="nb-name" value={newBudgetName} onChange={(e) => setNewBudgetName(e.target.value)} placeholder={`Originalni budžet ${fiscalYear}`} />
          </Field>
          <Field label="Tip verzije" htmlFor="nb-type">
            <Select id="nb-type" value={newBudgetType} onChange={(e) => setNewBudgetType(e.target.value as 'Budget' | 'Reforecast')}>
              <option value="Budget">Budžet (Originalni plan)</option>
              <option value="Reforecast">Reforecast (Rebalans / Korigovani plan)</option>
            </Select>
          </Field>
        </div>
      </Modal>
    </>
  );
}
