import { Fragment, useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CurrentUser,
  FinancialStatementResult,
  FiscalPeriodItem,
  ReportSnapshotItem,
  StatementType,
  TenantItem,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime, formatDecimal, formatPercent } from '../lib/format';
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
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

export function StatementsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canGenerate = hasPermission(user.permissions, P.ReportsAssignedGenerate);
  const canApprove = hasPermission(user.permissions, P.ReportsAssignedApprove);
  const canExport = hasPermission(user.permissions, P.ReportsAssignedExport);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [comparePeriodId, setComparePeriodId] = useState('');
  const [statementType, setStatementType] = useState<StatementType>('BalanceSheet');
  const [expandedAop, setExpandedAop] = useState<string | null>(null);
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

  const statementQuery = useQuery({
    queryKey: ['statement', tenantId, periodId, comparePeriodId, statementType],
    enabled: Boolean(tenantId && periodId),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, statementType });
      if (comparePeriodId && comparePeriodId !== periodId) qs.set('compareFiscalPeriodId', comparePeriodId);
      return apiFetch<FinancialStatementResult>(`/api/v1/reports/statement?${qs.toString()}`);
    },
  });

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
          statementType,
          compareFiscalPeriodId: comparePeriodId && comparePeriodId !== periodId ? comparePeriodId : null,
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

  const st = statementQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Zakonski finansijski izvještaji</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Deterministički obračun Bilansa stanja i Bilansa uspjeha (FBiH – FIA / RS – APIF) sa sljedivošću do svakog konta.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Parametri obračuna"
          actions={
            canGenerate && st ? (
              <Button variant="primary" disabled={draftMutation.isPending} onClick={() => draftMutation.mutate()}>
                {draftMutation.isPending ? 'Čuvam nacrt…' : 'Sačuvaj nacrt'}
              </Button>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Firma" htmlFor="st-tenant">
              <Select id="st-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.code} — {t.name}
                  </option>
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

            <Field label="Uporedni period" htmlFor="st-compare">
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
                value={statementType}
                onChange={(e) => {
                  setStatementType(e.target.value as StatementType);
                  setExpandedAop(null);
                }}
              >
                <option value="BalanceSheet">Bilans stanja</option>
                <option value="IncomeStatement">Bilans uspjeha</option>
              </Select>
            </Field>
          </div>
        </Toolbar>

        {!periodId ? (
          <EmptyState
            title="Izaberite firmu i fiskalni period"
            description="Otvorite fiskalni period i uvezite bruto bilans kako bi se izvještaj izračunao."
          />
        ) : statementQuery.isLoading ? (
          <Spinner />
        ) : statementQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={statementQuery.error} onRetry={() => statementQuery.refetch()} />
          </div>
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
                  {st.unmappedAccountsCount === 0
                    ? '✓ Sva konta mapirana'
                    : `⚠ ${st.unmappedAccountsCount} nemapiranih konta`}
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
                            {hasBreakdown && (
                              <span className="mr-1.5 text-xs text-ink-faint">{isOpen ? '▾' : '▸'}</span>
                            )}
                            {line.label}
                          </span>
                        </Td>
                        <Td numeric className={isBold ? 'font-semibold' : ''}>
                          {formatDecimal(line.currentAmount)}
                        </Td>
                        {st.comparePeriodLabel && (
                          <Td numeric className={isBold ? 'font-semibold' : ''}>
                            {formatDecimal(line.compareAmount)}
                          </Td>
                        )}
                        {st.comparePeriodLabel && (
                          <Td numeric className={isBold ? 'font-semibold' : ''}>
                            {formatDecimal(line.changeAmount)}
                          </Td>
                        )}
                        {st.comparePeriodLabel && (
                          <Td numeric className="text-xs text-ink-soft">
                            {formatPercent(line.changePercent)}
                          </Td>
                        )}
                      </Tr>
                      {isOpen &&
                        line.accounts.map((acc) => (
                          <Tr key={`${line.aopCode}-${acc.accountCode}`} className="bg-ground text-xs">
                            <Td className="font-mono text-xs text-ink-faint">{acc.accountCode}</Td>
                            <Td className="text-ink-soft">
                              <span style={{ paddingLeft: `${(line.indentLevel + 2) * 16}px` }}>
                                {acc.accountName}
                              </span>
                            </Td>
                            <Td numeric className="text-ink-soft">{formatDecimal(acc.currentAmount)}</Td>
                            {st.comparePeriodLabel && (
                              <Td numeric className="text-ink-soft">{formatDecimal(acc.compareAmount)}</Td>
                            )}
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
        ) : null}
      </Card>

      {/* Sačuvane verzije (snapshots) i izvoz XLSX/PDF */}
      <Card>
        <CardHeader
          title="Sačuvane verzije i izvoz"
          description="Nepromjenjive verzionisane kopije izvještaja spremne za finalizaciju i izvoz u XLSX (sa formulama) ili PDF."
        />
        {snapshotsQuery.isLoading ? (
          <Spinner />
        ) : !snapshotsQuery.data || snapshotsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema sačuvanih verzija"
            description="Kliknite „Sačuvaj nacrt“ iznad da napravite verzionisanu kopiju za izvoz ili finalizaciju."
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
                <Th numeric>Radnje</Th>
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
                      {snap.isBalanced && snap.unmappedAccountsCount === 0
                        ? '✓ Spreman'
                        : '⚠ Provjeri mapiranje / ravnotežu'}
                    </Badge>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(snap.createdAt)}</Td>
                  <Td numeric>
                    <div className="inline-flex flex-wrap justify-end gap-1">
                      {canExport && (
                        <>
                          <a
                            href={`/api/v1/reports/snapshots/${snap.id}/export/xlsx`}
                            className="inline-flex items-center rounded border border-rule-strong bg-surface px-2.5 py-1 text-xs font-medium text-ink hover:bg-surface-2"
                          >
                            Izvoz XLSX
                          </a>
                          <a
                            href={`/api/v1/reports/snapshots/${snap.id}/export/pdf`}
                            className="inline-flex items-center rounded border border-rule-strong bg-surface px-2.5 py-1 text-xs font-medium text-ink hover:bg-surface-2"
                          >
                            Izvoz PDF
                          </a>
                        </>
                      )}
                      {snap.status === 'Draft' && canApprove && (
                        <Button variant="secondary" onClick={() => setFinalizeTarget(snap)}>
                          Finalizuj
                        </Button>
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
    </>
  );
}
