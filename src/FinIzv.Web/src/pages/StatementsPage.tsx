import { Fragment, useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CashFlowResult,
  CurrentUser,
  EquityChangesResult,
  FinancialNotesItem,
  FinancialStatementResult,
  FiscalPeriodItem,
  ReportSnapshotItem,
  StatementType,
  TenantItem,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime, formatDecimal, formatPercent } from '../lib/format';
import { DrillDownModal, DrillDownTarget } from '../components/DrillDownModal';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  ConfirmDialog,
  EmptyState,
  ErrorNotice,
  Field,
  Notice,
  Select,
  Spinner,
  Table,
  Td,
  Textarea,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

type ReportView =
  | 'BalanceSheet'
  | 'IncomeStatement'
  | 'CashFlowIndirect'
  | 'CashFlowDirect'
  | 'EquityChanges'
  | 'Notes';

export function StatementsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canGenerate = hasPermission(user.permissions, P.ReportsAssignedGenerate);
  const canApprove = hasPermission(user.permissions, P.ReportsAssignedApprove);
  const canExport = hasPermission(user.permissions, P.ReportsAssignedExport);
  const canDrillDown = hasPermission(user.permissions, P.ControllingAssignedRead);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [comparePeriodId, setComparePeriodId] = useState('');
  const [view, setView] = useState<ReportView>('BalanceSheet');
  const [expandedAop, setExpandedAop] = useState<string | null>(null);
  const [drillTarget, setDrillTarget] = useState<DrillDownTarget | null>(null);
  const [notesDraftText, setNotesDraftText] = useState('');
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [finalizeTarget, setFinalizeTarget] = useState<ReportSnapshotItem | null>(null);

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
        setComparePeriodId(periodsQuery.data[1]?.id ?? '');
      }
    } else {
      setPeriodId('');
      setComparePeriodId('');
    }
  }, [periodsQuery.data, periodId]);

  const isBsOrBu = view === 'BalanceSheet' || view === 'IncomeStatement';
  const compareParam = comparePeriodId && comparePeriodId !== periodId ? comparePeriodId : '';

  const statementQuery = useQuery({
    queryKey: ['statement', tenantId, periodId, compareParam, view],
    enabled: Boolean(tenantId && periodId && isBsOrBu),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, statementType: view });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<FinancialStatementResult>(`/api/v1/reports/statement?${qs.toString()}`);
    },
  });

  const cashFlowQuery = useQuery({
    queryKey: ['cash-flow', tenantId, periodId, compareParam, view],
    enabled: Boolean(tenantId && periodId && (view === 'CashFlowIndirect' || view === 'CashFlowDirect')),
    queryFn: () => {
      const method = view === 'CashFlowDirect' ? 'direct' : 'indirect';
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, method });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<CashFlowResult>(`/api/v1/management/cash-flow?${qs.toString()}`);
    },
  });

  const equityQuery = useQuery({
    queryKey: ['equity-changes', tenantId, periodId, compareParam],
    enabled: Boolean(tenantId && periodId && view === 'EquityChanges'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<EquityChangesResult>(`/api/v1/management/equity-changes?${qs.toString()}`);
    },
  });

  const notesQuery = useQuery({
    queryKey: ['financial-notes', tenantId, periodId],
    enabled: Boolean(tenantId && periodId && view === 'Notes'),
    queryFn: () => apiFetch<FinancialNotesItem | null>(`/api/v1/management/notes?tenantId=${tenantId}&fiscalPeriodId=${periodId}`),
  });

  useEffect(() => {
    if (notesQuery.data) {
      setNotesDraftText(notesQuery.data.markdownContent);
    } else {
      setNotesDraftText('');
    }
  }, [notesQuery.data]);

  const snapshotsQuery = useQuery({
    queryKey: ['snapshots', tenantId, periodId],
    enabled: Boolean(tenantId && periodId),
    queryFn: () => apiFetch<ReportSnapshotItem[]>(`/api/v1/reports/snapshots?tenantId=${tenantId}&fiscalPeriodId=${periodId}`),
  });

  const draftMutation = useMutation({
    mutationFn: () =>
      apiFetch<ReportSnapshotItem>('/api/v1/reports/snapshots', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: periodId,
          statementType: view as StatementType,
          compareFiscalPeriodId: compareParam || null,
        }),
      }),
    onSuccess: (snap) => {
      qc.invalidateQueries({ queryKey: ['snapshots', tenantId, periodId] });
      setNotice({ tone: 'good', text: `✓ Sačuvan nacrt izvještaja (verzija v${snap.version}).` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje nacrta nije uspjelo.' }),
  });

  const finalizeMutation = useMutation({
    mutationFn: (id: string) => apiFetch<ReportSnapshotItem>(`/api/v1/reports/snapshots/${id}/finalize`, { method: 'POST' }),
    onSuccess: (snap) => {
      qc.invalidateQueries({ queryKey: ['snapshots', tenantId, periodId] });
      setNotice({ tone: 'good', text: `✓ Izvještaj v${snap.version} je zvanično finalizovan.` });
      setFinalizeTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Finalizacija nije uspjela.' });
      setFinalizeTarget(null);
    },
  });

  const generateNotesMutation = useMutation({
    mutationFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<FinancialNotesItem>(`/api/v1/management/notes/generate?${qs.toString()}`, { method: 'POST' });
    },
    onSuccess: (draft) => {
      qc.invalidateQueries({ queryKey: ['financial-notes', tenantId, periodId] });
      setNotesDraftText(draft.markdownContent);
      setNotice({ tone: 'good', text: `✓ Generisan AI nacrt Bilješki uz FI (v${draft.version}) na osnovu poslovne politike i bilansa.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Generisanje Bilješki nije uspjelo.' }),
  });

  const saveNotesMutation = useMutation({
    mutationFn: (approve: boolean) =>
      apiFetch<FinancialNotesItem>(`/api/v1/management/notes/${notesQuery.data!.id}`, {
        method: 'PUT',
        body: JSON.stringify({ markdownContent: notesDraftText, approve }),
      }),
    onSuccess: (saved) => {
      qc.invalidateQueries({ queryKey: ['financial-notes', tenantId, periodId] });
      setNotice({
        tone: 'good',
        text: saved.status === 'Approved' ? `✓ Bilješke v${saved.version} su odobrene.` : `✓ Izmjene Bilješki v${saved.version} su sačuvane.`,
      });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje Bilješki nije uspjelo.' }),
  });

  const st = statementQuery.data;
  const cf = cashFlowQuery.data;
  const eq = equityQuery.data;
  const notes = notesQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Zakonski finansijski izvještaji</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Bilans stanja, Bilans uspjeha, Novčani tokovi (indirektni/direktni), Promjene na kapitalu i AI-asistirane Bilješke (FBiH – FIA / RS – APIF).
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Parametri obračuna"
          actions={
            canGenerate && isBsOrBu && st ? (
              <Button variant="primary" disabled={draftMutation.isPending} onClick={() => draftMutation.mutate()}>
                {draftMutation.isPending ? 'Čuvam nacrt…' : 'Sačuvaj nacrt'}
              </Button>
            ) : canGenerate && view === 'Notes' && periodId ? (
              <Button variant="primary" disabled={generateNotesMutation.isPending} onClick={() => generateNotesMutation.mutate()}>
                {generateNotesMutation.isPending ? 'Generišem…' : 'Generiši AI nacrt Bilješki'}
              </Button>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Firma" htmlFor="st-tenant">
              <Select id="st-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                ))}
              </Select>
            </Field>

            <Field label="Tekući period" htmlFor="st-period">
              <Select id="st-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>

            <Field label="Uporedni / prethodni period" htmlFor="st-compare">
              <Select id="st-compare" value={comparePeriodId} onChange={(e) => setComparePeriodId(e.target.value)}>
                <option value="">Bez poređenja</option>
                {periodsQuery.data
                  ?.filter((p) => p.id !== periodId)
                  .map((p) => (
                    <option key={p.id} value={p.id}>{p.label}</option>
                  ))}
              </Select>
            </Field>

            <Field label="Izvještaj" htmlFor="st-type">
              <Select
                id="st-type"
                value={view}
                onChange={(e) => {
                  setView(e.target.value as ReportView);
                  setExpandedAop(null);
                }}
              >
                <option value="BalanceSheet">Bilans stanja</option>
                <option value="IncomeStatement">Bilans uspjeha</option>
                <option value="CashFlowIndirect">Novčani tokovi (Indirektni)</option>
                <option value="CashFlowDirect">Novčani tokovi (Direktni)</option>
                <option value="EquityChanges">Promjene na kapitalu</option>
                <option value="Notes">Bilješke uz FI (AI nacrt)</option>
              </Select>
            </Field>
          </div>
        </Toolbar>

        {!periodId ? (
          <EmptyState
            title="Izaberite firmu i fiskalni period"
            description="Otvorite fiskalni period i uvezite bruto bilans kako bi se izvještaj izračunao."
          />
        ) : isBsOrBu ? (
          statementQuery.isLoading ? (
            <Spinner />
          ) : statementQuery.isError ? (
            <div className="p-4"><ErrorNotice error={statementQuery.error} onRetry={() => statementQuery.refetch()} /></div>
          ) : st ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-ground px-4 py-2.5 text-sm">
                <div className="font-medium text-ink">
                  {st.schemaName} <span className="font-mono text-xs text-ink-faint">({st.schemaCode})</span>
                </div>
                <div className="flex flex-wrap gap-2">
                  {st.statementType === 'BalanceSheet' && (
                    <Badge tone={st.isStatementBalanced ? 'good' : 'bad'}>
                      {st.isStatementBalanced
                        ? `✓ Aktiva = Pasiva (${formatDecimal(st.totalAssets)} ${st.currency})`
                        : `✕ Razlika Aktiva − Pasiva: ${formatDecimal(st.balanceDifference)} ${st.currency}`}
                    </Badge>
                  )}
                  <Badge tone={st.unmappedAccountsCount === 0 ? 'good' : 'warn'}>
                    {st.unmappedAccountsCount === 0 ? '✓ Sva konta mapirana' : `⚠ ${st.unmappedAccountsCount} nemapiranih konta`}
                  </Badge>
                </div>
              </div>

              <Table>
                <thead>
                  <tr>
                    <Th>AOP</Th>
                    <Th>Pozicija</Th>
                    <Th numeric>Tekući ({st.periodLabel})</Th>
                    {st.comparePeriodLabel && <Th numeric>Uporedni ({st.comparePeriodLabel})</Th>}
                    {st.comparePeriodLabel && <Th numeric>Promjena</Th>}
                    {st.comparePeriodLabel && <Th numeric>%</Th>}
                  </tr>
                </thead>
                <tbody>
                  {st.lines.map((line) => {
                    const isBold = line.lineType === 'Subtotal' || line.lineType === 'Total';
                    const hasBreakdown = line.accounts.length > 0;
                    const isOpen = expandedAop === line.aopCode;

                    return (
                      <Fragment key={line.aopCode}>
                        <Tr
                          clickable={hasBreakdown}
                          onClick={hasBreakdown ? () => setExpandedAop(isOpen ? null : line.aopCode) : undefined}
                          className={
                            line.lineType === 'Total'
                              ? 'bg-accent-wash font-semibold'
                              : line.lineType === 'Subtotal'
                                ? 'bg-surface-2 font-semibold'
                                : ''
                          }
                        >
                          <Td className="font-mono text-xs">{line.aopCode}</Td>
                          <Td className={isBold ? 'font-semibold' : ''}>
                            <span style={{ paddingLeft: `${line.indentLevel * 16}px` }}>
                              {hasBreakdown && <span className="mr-1.5 text-xs text-ink-faint">{isOpen ? '▾' : '▸'}</span>}
                              {line.label}
                            </span>
                          </Td>
                          <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.currentAmount)}</Td>
                          {st.comparePeriodLabel && <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.compareAmount)}</Td>}
                          {st.comparePeriodLabel && <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.changeAmount)}</Td>}
                          {st.comparePeriodLabel && <Td numeric className="text-xs text-ink-soft">{formatPercent(line.changePercent)}</Td>}
                        </Tr>
                        {isOpen &&
                          line.accounts.map((acc) => (
                            <Tr key={`${line.aopCode}-${acc.accountCode}`} className="bg-ground text-xs">
                              <Td className="font-mono text-xs text-ink-faint">{acc.accountCode}</Td>
                              <Td className="text-ink-soft">
                                <span style={{ paddingLeft: `${(line.indentLevel + 2) * 16}px` }}>
                                  {acc.accountName}
                                  {canDrillDown && (
                                    <button
                                      type="button"
                                      className="ml-2 font-medium text-accent hover:underline"
                                      onClick={(ev) => {
                                        ev.stopPropagation();
                                        setDrillTarget({
                                          title: `${acc.accountCode} — ${acc.accountName}`,
                                          accountPrefixes: acc.accountCode,
                                        });
                                      }}
                                    >
                                      Stavke (GL)
                                    </button>
                                  )}
                                </span>
                              </Td>
                              <Td numeric className="text-ink-soft">{formatDecimal(acc.currentAmount)}</Td>
                              {st.comparePeriodLabel && <Td numeric className="text-ink-soft">{formatDecimal(acc.compareAmount)}</Td>}
                              {st.comparePeriodLabel && <Td numeric>—</Td>}
                              {st.comparePeriodLabel && <Td numeric>—</Td>}
                            </Tr>
                          ))}
                      </Fragment>
                    );
                  })}
                </tbody>
              </Table>
            </>
          ) : null
        ) : view === 'CashFlowIndirect' || view === 'CashFlowDirect' ? (
          cashFlowQuery.isLoading ? (
            <Spinner />
          ) : cashFlowQuery.isError ? (
            <div className="p-4"><ErrorNotice error={cashFlowQuery.error} onRetry={() => cashFlowQuery.refetch()} /></div>
          ) : cf ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-ground px-4 py-2.5 text-sm">
                <div className="font-medium text-ink">
                  Izvještaj o novčanim tokovima ({cf.method === 'Direct' ? 'Direktna metoda' : 'Indirektna metoda'})
                </div>
                <Badge tone={cf.isCashReconciled ? 'good' : 'warn'}>
                  {cf.isCashReconciled
                    ? `✓ Gotovina usklađena sa Bilansom stanja (${formatDecimal(cf.closingCashBalance)} ${cf.currency})`
                    : `⚠ Odstupanje usklađenja: ${formatDecimal(cf.reconciliationDifference)} ${cf.currency}`}
                </Badge>
              </div>
              <Table>
                <thead>
                  <tr>
                    <Th>Oznaka</Th>
                    <Th>Pozicija novčanog toka</Th>
                    <Th numeric>Iznos ({cf.currency})</Th>
                  </tr>
                </thead>
                <tbody>
                  {cf.lines.map((l) => (
                    <Tr key={l.code} className={l.isSubtotal ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className="font-mono text-xs">{l.code}</Td>
                      <Td className={l.isSubtotal ? 'font-semibold' : ''}>{l.label}</Td>
                      <Td numeric className={l.isSubtotal ? 'font-semibold' : ''}>{formatDecimal(l.amount)}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            </>
          ) : null
        ) : view === 'EquityChanges' ? (
          equityQuery.isLoading ? (
            <Spinner />
          ) : equityQuery.isError ? (
            <div className="p-4"><ErrorNotice error={equityQuery.error} onRetry={() => equityQuery.refetch()} /></div>
          ) : eq ? (
            <Table>
              <thead>
                <tr>
                  <Th>Opis promjene</Th>
                  <Th numeric>Osnovni kapital</Th>
                  <Th numeric>Rezerve</Th>
                  <Th numeric>Neraspoređena dobit</Th>
                  <Th numeric>Gubitak</Th>
                  <Th numeric>Tekući rezultat</Th>
                  <Th numeric>Ukupno kapital</Th>
                </tr>
              </thead>
              <tbody>
                {eq.rows.map((r, idx) => {
                  const isEdge = idx === 0 || idx === eq.rows.length - 1;
                  return (
                    <Tr key={r.description} className={isEdge ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className={isEdge ? 'font-semibold' : ''}>{r.description}</Td>
                      <Td numeric>{formatDecimal(r.shareCapital)}</Td>
                      <Td numeric>{formatDecimal(r.reserves)}</Td>
                      <Td numeric>{formatDecimal(r.retainedEarnings)}</Td>
                      <Td numeric>{formatDecimal(r.accumulatedLoss)}</Td>
                      <Td numeric>{formatDecimal(r.currentResult)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(r.totalEquity)}</Td>
                    </Tr>
                  );
                })}
              </tbody>
            </Table>
          ) : null
        ) : notesQuery.isLoading ? (
          <Spinner />
        ) : notesQuery.isError ? (
          <div className="p-4"><ErrorNotice error={notesQuery.error} onRetry={() => notesQuery.refetch()} /></div>
        ) : !notes ? (
          <EmptyState
            title="Nacrt Bilješki uz FI još nije generisan"
            description="Sistem kombinuje odobrenu poslovnu politiku i determinističke bilanse da sastavi nacrt spreman za reviziju."
            action={
              canGenerate ? (
                <Button variant="primary" disabled={generateNotesMutation.isPending} onClick={() => generateNotesMutation.mutate()}>
                  {generateNotesMutation.isPending ? 'Generišem…' : 'Generiši AI nacrt Bilješki'}
                </Button>
              ) : undefined
            }
          />
        ) : (
          <div className="space-y-3 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="text-xs text-ink-soft">
                Verzija v{notes.version} · Zadnja izmjena: {formatDateTime(notes.updatedAt)}
              </div>
              <Badge tone={notes.status === 'Approved' ? 'good' : 'warn'}>
                {notes.status === 'Approved' ? '✓ Odobrene Bilješke' : '⚠ Nacrt za reviziju'}
              </Badge>
            </div>
            <Field label="Sadržaj Bilješki uz finansijske izvještaje (Markdown)">
              <Textarea
                rows={16}
                value={notesDraftText}
                disabled={!canGenerate}
                onChange={(e) => setNotesDraftText(e.target.value)}
                className="font-mono text-xs"
              />
            </Field>
            {canGenerate && (
              <div className="flex justify-end gap-2">
                <Button variant="secondary" disabled={saveNotesMutation.isPending} onClick={() => saveNotesMutation.mutate(false)}>
                  Sačuvaj izmjene
                </Button>
                <Button variant="primary" disabled={saveNotesMutation.isPending} onClick={() => saveNotesMutation.mutate(true)}>
                  Odobri Bilješke
                </Button>
              </div>
            )}
          </div>
        )}
      </Card>

      {/* Sačuvane verzije (snapshots) i izvoz XLSX/PDF/FIA-APIF XML/JSON */}
      <Card>
        <CardHeader
          title="Sačuvane verzije i zakonski izvoz (XLSX / PDF / FIA-APIF XML & JSON)"
          description="Nepromjenjive verzionisane kopije Bilansa stanja i Bilansa uspjeha spremne za predaju nadležnim agencijama."
        />
        {snapshotsQuery.isLoading ? (
          <Spinner />
        ) : !snapshotsQuery.data || snapshotsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema sačuvanih verzija"
            description="Odaberite Bilans stanja ili Bilans uspjeha i kliknite „Sačuvaj nacrt“ iznad."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Verzija</Th>
                <Th>Izvještaj</Th>
                <Th>Status</Th>
                <Th>Kontrola</Th>
                <Th>Kreirano</Th>
                <Th numeric>Izvoz i radnje</Th>
              </tr>
            </thead>
            <tbody>
              {snapshotsQuery.data.map((snap) => (
                <Tr key={snap.id}>
                  <Td className="font-mono text-xs">v{snap.version}</Td>
                  <Td className="font-medium">
                    {snap.statementType === 'BalanceSheet' ? 'Bilans stanja' : 'Bilans uspjeha'}
                  </Td>
                  <Td>
                    <Badge tone={snap.status === 'Finalized' ? 'good' : 'accent'}>
                      {snap.status === 'Finalized' ? '✓ Finalizovan' : 'Nacrt'}
                    </Badge>
                  </Td>
                  <Td>
                    <Badge tone={snap.isBalanced && snap.unmappedAccountsCount === 0 ? 'good' : 'warn'}>
                      {snap.isBalanced && snap.unmappedAccountsCount === 0 ? '✓ Spreman' : '⚠ Provjeri mapiranje'}
                    </Badge>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(snap.createdAt)}</Td>
                  <Td numeric>
                    <div className="inline-flex flex-wrap justify-end gap-1">
                      {canExport && (
                        <>
                          <a href={`/api/v1/reports/snapshots/${snap.id}/export/xlsx`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">XLSX</a>
                          <a href={`/api/v1/reports/snapshots/${snap.id}/export/pdf`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">PDF</a>
                          <a href={`/api/v1/reports/snapshots/${snap.id}/export/xml`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">FIA/APIF XML</a>
                          <a href={`/api/v1/reports/snapshots/${snap.id}/export/json`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">JSON</a>
                        </>
                      )}
                      {snap.status === 'Draft' && canApprove && (
                        <Button variant="secondary" onClick={() => setFinalizeTarget(snap)}>Finalizuj</Button>
                      )}
                    </div>
                  </Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <ConfirmDialog
        open={Boolean(finalizeTarget)}
        title="Finalizacija izvještaja"
        message={`Nacrt v${finalizeTarget?.version} postaje konačan odobreni izvještaj. Server će ponovo provjeriti ravnotežu i da li su sva konta mapirana.`}
        confirmLabel="Finalizuj izvještaj"
        busy={finalizeMutation.isPending}
        onCancel={() => setFinalizeTarget(null)}
        onConfirm={() => finalizeTarget && finalizeMutation.mutate(finalizeTarget.id)}
      />

      <DrillDownModal
        tenantId={tenantId}
        periodId={periodId}
        currency={st?.currency ?? 'BAM'}
        target={drillTarget}
        onClose={() => setDrillTarget(null)}
      />
    </>
  );
}
