import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AnalyticalQueryDsl,
  AnalyticalQueryResult,
  ApiError,
  apiFetch,
  CurrentUser,
  FiscalPeriodItem,
  SavedAnalysisItem,
  TenantItem,
} from '../lib/api';
import { formatDate, formatDateTime, formatEmpty, formatMoney } from '../lib/format';
import { hasPermission, P } from '../lib/permissions';
import { DateInput } from '../components/DateInput';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  ConfirmDialog,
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
  Textarea,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

export function AskDataPage({ user }: { user: CurrentUser }) {
  const queryClient = useQueryClient();
  const canSave = hasPermission(user.permissions, P.AnalyticsAssignedSave);

  const [selectedTenantId, setSelectedTenantId] = useState<string>('');
  const [selectedPeriodId, setSelectedPeriodId] = useState<string>('');
  const [question, setQuestion] = useState('');
  const [showDslFilters, setShowDslFilters] = useState(false);

  // Strukturisani DSL filteri
  const [dataset, setDataset] = useState<'trial_balance' | 'ledger'>('trial_balance');
  const [accountPrefixes, setAccountPrefixes] = useState('');
  const [partnerContains, setPartnerContains] = useState('');
  const [descriptionContains, setDescriptionContains] = useState('');
  const [dateFrom, setDateFrom] = useState<string | null>(null);
  const [dateTo, setDateTo] = useState<string | null>(null);
  const [minAmount, setMinAmount] = useState('');
  const [maxAmount, setMaxAmount] = useState('');
  const [groupBy, setGroupBy] = useState<AnalyticalQueryDsl['groupBy']>('account');
  const [metric, setMetric] = useState<AnalyticalQueryDsl['metric']>('abs_balance');
  const [sortDirection, setSortDirection] = useState<'desc' | 'asc'>('desc');
  const [limit, setLimit] = useState('100');

  const [result, setResult] = useState<AnalyticalQueryResult | null>(null);
  const [viewMode, setViewMode] = useState<'table' | 'bar'>('table');
  const [queryError, setQueryError] = useState<unknown>(null);

  // Modal za čuvanje šablona
  const [saveOpen, setSaveOpen] = useState(false);
  const [saveName, setSaveName] = useState('');
  const [saveDesc, setSaveDesc] = useState('');
  const [saveShared, setSaveShared] = useState(true);
  const [saveError, setSaveError] = useState<string | null>(null);

  // Brisanje šablona
  const [deleteTarget, setDeleteTarget] = useState<SavedAnalysisItem | null>(null);

  const tenantsQuery = useQuery<TenantItem[]>({
    queryKey: ['tenants'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
  });

  const tenants = tenantsQuery.data ?? [];

  useEffect(() => {
    if (!selectedTenantId && tenants.length > 0) {
      setSelectedTenantId(tenants[0].id);
    }
  }, [tenants, selectedTenantId]);

  const periodsQuery = useQuery<FiscalPeriodItem[]>({
    queryKey: ['periods', selectedTenantId],
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/periods?tenantId=${selectedTenantId}`),
    enabled: Boolean(selectedTenantId),
  });

  const savedQuery = useQuery<SavedAnalysisItem[]>({
    queryKey: ['saved-analyses', selectedTenantId],
    queryFn: () => apiFetch<SavedAnalysisItem[]>(`/api/v1/analytics/saved?tenantId=${selectedTenantId}`),
    enabled: Boolean(selectedTenantId),
  });

  const askMutation = useMutation({
    mutationFn: () => {
      const qs = new URLSearchParams({
        tenantId: selectedTenantId,
        question: question.trim(),
      });
      if (selectedPeriodId) qs.set('fiscalPeriodId', selectedPeriodId);
      return apiFetch<AnalyticalQueryResult>(`/api/v1/analytics/ask?${qs.toString()}`);
    },
    onSuccess: (data) => {
      setQueryError(null);
      setResult(data);
      setViewMode(data.suggestedChartType);
      syncDslToControls(data.executedDsl);
    },
    onError: (err) => setQueryError(err),
  });

  const structuredMutation = useMutation({
    mutationFn: () => {
      const qs = new URLSearchParams({
        tenantId: selectedTenantId,
        dataset,
        groupBy,
        metric,
        sortDirection,
        limit: String(Math.max(1, Math.min(500, Number(limit) || 100))),
      });
      if (selectedPeriodId) qs.set('fiscalPeriodId', selectedPeriodId);
      if (accountPrefixes.trim()) qs.set('accountPrefixes', accountPrefixes.trim());
      if (partnerContains.trim()) qs.set('partnerContains', partnerContains.trim());
      if (descriptionContains.trim()) qs.set('descriptionContains', descriptionContains.trim());
      if (dateFrom) qs.set('dateFrom', dateFrom);
      if (dateTo) qs.set('dateTo', dateTo);
      if (minAmount.trim()) qs.set('minAmount', minAmount.trim().replace(',', '.'));
      if (maxAmount.trim()) qs.set('maxAmount', maxAmount.trim().replace(',', '.'));
      return apiFetch<AnalyticalQueryResult>(`/api/v1/analytics/query?${qs.toString()}`);
    },
    onSuccess: (data) => {
      setQueryError(null);
      setResult(data);
      setViewMode(data.suggestedChartType);
    },
    onError: (err) => setQueryError(err),
  });

  const runSavedMutation = useMutation({
    mutationFn: (item: SavedAnalysisItem) => {
      const qs = selectedPeriodId ? `?fiscalPeriodId=${selectedPeriodId}` : '';
      return apiFetch<AnalyticalQueryResult>(`/api/v1/analytics/saved/${item.id}/run${qs}`);
    },
    onSuccess: (data) => {
      setQueryError(null);
      setResult(data);
      setQuestion(data.naturalLanguagePrompt ?? '');
      setViewMode(data.suggestedChartType);
      syncDslToControls(data.executedDsl);
    },
    onError: (err) => setQueryError(err),
  });

  const saveMutation = useMutation({
    mutationFn: () => {
      if (!result) throw new Error('Nema rezultata za čuvanje.');
      return apiFetch<SavedAnalysisItem>('/api/v1/analytics/saved', {
        method: 'POST',
        body: JSON.stringify({
          tenantId: selectedTenantId,
          name: saveName.trim(),
          description: saveDesc.trim() || null,
          naturalLanguagePrompt: question.trim() || result.formulaExplanation,
          queryDsl: result.executedDsl,
          chartType: viewMode,
          isSharedWithTenant: saveShared,
        }),
      });
    },
    onSuccess: () => {
      setSaveOpen(false);
      setSaveName('');
      setSaveDesc('');
      setSaveError(null);
      queryClient.invalidateQueries({ queryKey: ['saved-analyses', selectedTenantId] });
    },
    onError: (err) => {
      setSaveError(err instanceof ApiError ? err.message : 'Čuvanje šablona nije uspjelo.');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/analytics/saved/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      setDeleteTarget(null);
      queryClient.invalidateQueries({ queryKey: ['saved-analyses', selectedTenantId] });
    },
  });

  function syncDslToControls(dsl: AnalyticalQueryDsl) {
    setDataset(dsl.dataset);
    setAccountPrefixes((dsl.accountPrefixes ?? []).join(', '));
    setPartnerContains(dsl.partnerContains ?? '');
    setDescriptionContains(dsl.descriptionContains ?? '');
    setDateFrom(dsl.dateFrom ?? null);
    setDateTo(dsl.dateTo ?? null);
    setMinAmount(dsl.minAmount !== null && dsl.minAmount !== undefined ? String(dsl.minAmount) : '');
    setMaxAmount(dsl.maxAmount !== null && dsl.maxAmount !== undefined ? String(dsl.maxAmount) : '');
    setGroupBy(dsl.groupBy);
    setMetric(dsl.metric);
    setSortDirection(dsl.sortDirection);
    setLimit(String(dsl.limit));
  }

  const isRunning = askMutation.isPending || structuredMutation.isPending || runSavedMutation.isPending;

  if (tenantsQuery.isLoading) {
    return (
      <Card>
        <Spinner label="Učitavanje firmi…" />
      </Card>
    );
  }

  if (tenantsQuery.isError) {
    return <ErrorNotice error={tenantsQuery.error} onRetry={() => tenantsQuery.refetch()} />;
  }

  if (tenants.length === 0) {
    return (
      <Card>
        <EmptyState
          title="Nema registrovanih firmi"
          description="Prvo dodajte firmu, fiskalni period i uvezite bruto bilans ili analitičke kartice konta kako biste mogli postavljati ad-hoc upite."
        />
      </Card>
    );
  }

  const periods = periodsQuery.data ?? [];
  const savedList = savedQuery.data ?? [];

  // Maksimalna vrijednost za SVG stubičasti grafikon
  const maxBarValue =
    result && result.rows.length > 0
      ? Math.max(
          ...result.rows.map((r) =>
            Math.max(Math.abs(r.netAmount), Math.abs(r.debit), Math.abs(r.credit), 1)
          )
        )
      : 1;

  return (
    <div className="flex flex-col gap-4">
      {/* Kontrole firme, perioda i upita na prirodnom jeziku */}
      <Card>
        <CardHeader
          title="Pitaj podatke"
          description="Postavite pitanje na bosanskom jeziku ili podesite strukturisani filter. Svi obračuni su 100 % deterministički nad podacima odabrane firme."
          actions={
            <Button
              variant="secondary"
              onClick={() => setShowDslFilters((v) => !v)}
            >
              {showDslFilters ? 'Sakrij strukturisani filter' : 'Strukturisani filter'}
            </Button>
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 md:grid-cols-2">
            <Field label="Firma">
              <Select
                value={selectedTenantId}
                onChange={(e) => {
                  setSelectedTenantId(e.target.value);
                  setSelectedPeriodId('');
                  setResult(null);
                }}
              >
                {tenants.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.code} — {t.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label="Fiskalni period (opciono)">
              <Select
                value={selectedPeriodId}
                onChange={(e) => setSelectedPeriodId(e.target.value)}
              >
                <option value="">Svi dostupni periodi</option>
                {periods.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.label}
                  </option>
                ))}
              </Select>
            </Field>
          </div>
        </Toolbar>

        <form
          className="flex flex-col gap-3 p-4"
          onSubmit={(e) => {
            e.preventDefault();
            if (question.trim().length >= 3) askMutation.mutate();
          }}
        >
          <Field
            label="Pitanje na prirodnom jeziku"
            hint="Primjer: „Prikaži troškove marketinga preko 1.000 KM po mjesecima“ ili „Najveći dobavljači po partneru“."
          >
            <div className="flex flex-col gap-2 sm:flex-row">
              <Input
                value={question}
                onChange={(e) => setQuestion(e.target.value)}
                placeholder="Upišite finansijsko pitanje za odabranu firmu…"
              />
              <Button
                type="submit"
                variant="primary"
                disabled={isRunning || question.trim().length < 3}
                className="shrink-0"
              >
                {askMutation.isPending ? 'Obrađujem…' : 'Postavi pitanje'}
              </Button>
            </div>
          </Field>
        </form>

        {/* Opcioni strukturisani DSL builder */}
        {showDslFilters && (
          <div className="border-t border-rule bg-surface-2 p-4">
            <div className="mb-3 text-xs font-semibold uppercase tracking-wider text-ink-faint">
              Strukturisani read-only upit (DSL)
            </div>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
              <Field label="Izvor podataka">
                <Select
                  value={dataset}
                  onChange={(e) => setDataset(e.target.value as 'trial_balance' | 'ledger')}
                >
                  <option value="trial_balance">Aktivni bruto bilans</option>
                  <option value="ledger">Analitičke kartice konta</option>
                </Select>
              </Field>
              <Field label="Grupisanje">
                <Select
                  value={groupBy}
                  onChange={(e) => setGroupBy(e.target.value as AnalyticalQueryDsl['groupBy'])}
                >
                  <option value="account">Po kontu</option>
                  <option value="account_class">Po klasi konta</option>
                  <option value="period">Po periodu</option>
                  <option value="month" disabled={dataset !== 'ledger'}>Po mjesecu (kartice)</option>
                  <option value="partner" disabled={dataset !== 'ledger'}>Po partneru (kartice)</option>
                  <option value="none">Pojedinačne stavke</option>
                </Select>
              </Field>
              <Field label="Metrika sortiranja">
                <Select
                  value={metric}
                  onChange={(e) => setMetric(e.target.value as AnalyticalQueryDsl['metric'])}
                >
                  <option value="abs_balance">Apsolutni saldo</option>
                  <option value="net_balance">Neto saldo (D−P)</option>
                  <option value="debit">Duguje</option>
                  <option value="credit">Potražuje</option>
                  <option value="count">Broj stavki</option>
                </Select>
              </Field>

              <Field label="Prefiksi konta" hint="Odvojeni zarezom, npr. 53, 52">
                <Input
                  value={accountPrefixes}
                  onChange={(e) => setAccountPrefixes(e.target.value)}
                  placeholder="npr. 53, 52"
                />
              </Field>
              <Field label="Partner sadrži">
                <Input
                  value={partnerContains}
                  disabled={dataset !== 'ledger'}
                  onChange={(e) => setPartnerContains(e.target.value)}
                  placeholder="Naziv kupca ili dobavljača"
                />
              </Field>
              <Field label="Opis / naziv konta sadrži">
                <Input
                  value={descriptionContains}
                  onChange={(e) => setDescriptionContains(e.target.value)}
                  placeholder="Ključna riječ"
                />
              </Field>

              <Field label="Datum knjiženja od">
                <DateInput
                  value={dateFrom}
                  disabled={dataset !== 'ledger'}
                  onChange={setDateFrom}
                />
              </Field>
              <Field label="Datum knjiženja do">
                <DateInput
                  value={dateTo}
                  disabled={dataset !== 'ledger'}
                  onChange={setDateTo}
                />
              </Field>
              <div className="grid grid-cols-2 gap-2">
                <Field label="Min. iznos">
                  <Input
                    value={minAmount}
                    onChange={(e) => setMinAmount(e.target.value)}
                    placeholder="0"
                    inputMode="decimal"
                  />
                </Field>
                <Field label="Max. iznos">
                  <Input
                    value={maxAmount}
                    onChange={(e) => setMaxAmount(e.target.value)}
                    placeholder="—"
                    inputMode="decimal"
                  />
                </Field>
              </div>
            </div>

            <div className="mt-3 flex flex-wrap items-end justify-between gap-3">
              <div className="flex items-end gap-3">
                <Field label="Smjer">
                  <Select
                    value={sortDirection}
                    onChange={(e) => setSortDirection(e.target.value as 'desc' | 'asc')}
                  >
                    <option value="desc">Opadajuće</option>
                    <option value="asc">Rastuće</option>
                  </Select>
                </Field>
                <Field label="Limit redova">
                  <Input
                    className="w-24"
                    value={limit}
                    onChange={(e) => setLimit(e.target.value)}
                    inputMode="numeric"
                  />
                </Field>
              </div>

              <Button
                variant="primary"
                disabled={isRunning}
                onClick={() => structuredMutation.mutate()}
              >
                {structuredMutation.isPending ? 'Izvršavam…' : 'Izvrši strukturisani upit'}
              </Button>
            </div>
          </div>
        )}
      </Card>

      {/* Greška */}
      {Boolean(queryError) && <ErrorNotice title="Izvršavanje upita nije uspjelo" error={queryError} />}

      {/* Učitavanje */}
      {isRunning && (
        <Card>
          <Spinner label="Deterministička obrada podataka…" />
        </Card>
      )}

      {/* Rezultat upita */}
      {!isRunning && result && (
        <Card>
          <CardHeader
            title={`Rezultat analize (${result.totalRows})`}
            description={result.narrativeSummary}
            actions={
              <>
                <div className="inline-flex rounded border border-rule bg-ground p-0.5 text-xs">
                  <button
                    type="button"
                    onClick={() => setViewMode('table')}
                    className={`rounded px-2.5 py-1 font-medium cursor-pointer ${
                      viewMode === 'table'
                        ? 'bg-accent text-on-accent'
                        : 'text-ink-soft hover:bg-surface-2 hover:text-ink'
                    }`}
                  >
                    Tabela
                  </button>
                  <button
                    type="button"
                    onClick={() => setViewMode('bar')}
                    className={`rounded px-2.5 py-1 font-medium cursor-pointer ${
                      viewMode === 'bar'
                        ? 'bg-accent text-on-accent'
                        : 'text-ink-soft hover:bg-surface-2 hover:text-ink'
                    }`}
                  >
                    Grafikon
                  </button>
                </div>
                {canSave && (
                  <Button
                    variant="secondary"
                    onClick={() => {
                      setSaveName(question.trim().slice(0, 80) || 'Nova analiza');
                      setSaveDesc('');
                      setSaveError(null);
                      setSaveOpen(true);
                    }}
                  >
                    Sačuvaj kao šablon
                  </Button>
                )}
              </>
            }
          />

          {/* Transparentna verifikacija: objašnjenje formule i korištena konta */}
          <div className="flex flex-col gap-2 border-b border-rule bg-surface-2 px-4 py-3 text-xs">
            <div className="text-ink-soft">
              <span className="font-semibold text-ink">Transparentna provjera: </span>
              {result.formulaExplanation}
            </div>
            {result.usedAccounts.length > 0 && (
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="font-semibold text-ink">Korištena konta:</span>
                {result.usedAccounts.slice(0, 20).map((acc) => (
                  <Badge key={acc} tone="accent">
                    {acc}
                  </Badge>
                ))}
                {result.usedAccounts.length > 20 && (
                  <Badge tone="neutral">+{result.usedAccounts.length - 20}</Badge>
                )}
              </div>
            )}
          </div>

          {result.rows.length === 0 ? (
            <EmptyState
              title="Nema pronađenih stavki"
              description="Za zadane kriterije i odabrani period nema knjiženja niti stavki bruto bilansa."
            />
          ) : viewMode === 'bar' ? (
            <div className="p-4">
              <div className="flex flex-col gap-2.5">
                {result.rows.slice(0, 20).map((row) => {
                  const val = Math.abs(row.netAmount) > 0 ? Math.abs(row.netAmount) : Math.max(row.debit, row.credit);
                  const widthPct = Math.max(2, Math.round((val / maxBarValue) * 100));
                  return (
                    <div key={row.groupKey} className="grid grid-cols-1 items-center gap-2 sm:grid-cols-12">
                      <div className="truncate text-xs font-medium text-ink sm:col-span-4" title={row.label}>
                        {row.label}
                      </div>
                      <div className="sm:col-span-5">
                        <svg
                          viewBox="0 0 100 10"
                          preserveAspectRatio="none"
                          className="h-3.5 w-full rounded bg-surface-2"
                          role="img"
                          aria-label={`${row.label}: ${formatMoney(row.netAmount, result.currency)}`}
                        >
                          <rect
                            x="0"
                            y="0"
                            width={widthPct}
                            height="10"
                            rx="1.5"
                            fill="var(--color-chart-1)"
                          />
                        </svg>
                      </div>
                      <div className="text-right text-xs font-semibold tabular text-ink sm:col-span-3">
                        {formatMoney(row.netAmount, result.currency)}
                      </div>
                    </div>
                  );
                })}
              </div>
              {result.rows.length > 20 && (
                <p className="mt-3 text-xs text-ink-faint">
                  Grafikon prikazuje prvih 20 stavki; prebacite na tabelarni prikaz za svih {result.rows.length} redova.
                </p>
              )}
            </div>
          ) : (
            <Table>
              <thead>
                <Tr>
                  <Th>Stavka / grupa</Th>
                  {result.executedDsl.groupBy === 'none' && <Th>Datum</Th>}
                  {result.executedDsl.groupBy === 'none' && <Th>Partner / opis</Th>}
                  <Th numeric>Duguje</Th>
                  <Th numeric>Potražuje</Th>
                  <Th numeric>Neto saldo</Th>
                  <Th numeric>Stavki</Th>
                </Tr>
              </thead>
              <tbody>
                {result.rows.map((row) => (
                  <Tr key={row.groupKey}>
                    <Td className="font-medium">{row.label}</Td>
                    {result.executedDsl.groupBy === 'none' && (
                      <Td className="whitespace-nowrap tabular">{formatDate(row.postingDate)}</Td>
                    )}
                    {result.executedDsl.groupBy === 'none' && (
                      <Td>
                        <div className="text-sm text-ink">{formatEmpty(row.partnerName)}</div>
                        {row.description && <div className="text-xs text-ink-soft">{row.description}</div>}
                      </Td>
                    )}
                    <Td numeric>{formatMoney(row.debit, result.currency)}</Td>
                    <Td numeric>{formatMoney(row.credit, result.currency)}</Td>
                    <Td numeric className="font-semibold">{formatMoney(row.netAmount, result.currency)}</Td>
                    <Td numeric>{row.entryCount}</Td>
                  </Tr>
                ))}
                <Tr className="bg-surface-2 font-semibold">
                  <Td>Ukupno</Td>
                  {result.executedDsl.groupBy === 'none' && <Td>{''}</Td>}
                  {result.executedDsl.groupBy === 'none' && <Td>{''}</Td>}
                  <Td numeric>{formatMoney(result.totalDebit, result.currency)}</Td>
                  <Td numeric>{formatMoney(result.totalCredit, result.currency)}</Td>
                  <Td numeric>{formatMoney(result.totalNetAmount, result.currency)}</Td>
                  <Td numeric>{result.rows.reduce((s, r) => s + r.entryCount, 0)}</Td>
                </Tr>
              </tbody>
            </Table>
          )}
        </Card>
      )}

      {/* Sačuvani šabloni analiza */}
      <Card>
        <CardHeader
          title="Sačuvani šabloni analiza"
          description="Ponovno pokretanje ranije sačuvanih upita (automatski primjenjuje trenutno odabrani period ako je izabran)."
        />
        {savedQuery.isLoading ? (
          <Spinner label="Učitavanje sačuvanih analiza…" />
        ) : savedQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={savedQuery.error} onRetry={() => savedQuery.refetch()} />
          </div>
        ) : savedList.length === 0 ? (
          <EmptyState
            title="Nema sačuvanih šablona"
            description="Izvršite analitički upit i kliknite „Sačuvaj kao šablon“ da biste ga koristili svakog mjeseca."
          />
        ) : (
          <Table>
            <thead>
              <Tr>
                <Th>Naziv šablona</Th>
                <Th>Izvor / grupisanje</Th>
                <Th>Kreirano</Th>
                <Th numeric>Akcije</Th>
              </Tr>
            </thead>
            <tbody>
              {savedList.map((item) => (
                <Tr key={item.id}>
                  <Td>
                    <div className="font-medium text-ink">{item.name}</div>
                    {item.description && <div className="text-xs text-ink-soft">{item.description}</div>}
                    {item.naturalLanguagePrompt && (
                      <div className="mt-0.5 text-xs text-ink-faint">„{item.naturalLanguagePrompt}“</div>
                    )}
                  </Td>
                  <Td>
                    <div className="flex flex-wrap gap-1">
                      <Badge tone="neutral">
                        {item.queryDsl.dataset === 'ledger' ? 'Kartice' : 'Bruto bilans'}
                      </Badge>
                      <Badge tone="accent">{item.queryDsl.groupBy}</Badge>
                      {item.isSharedWithTenant && <Badge tone="good">Dijeljeno</Badge>}
                    </div>
                  </Td>
                  <Td className="whitespace-nowrap text-xs text-ink-soft">
                    {formatDateTime(item.createdAt)}
                  </Td>
                  <Td numeric>
                    <div className="inline-flex items-center gap-2">
                      <Button
                        variant="secondary"
                        disabled={isRunning}
                        onClick={() => runSavedMutation.mutate(item)}
                      >
                        Pokreni
                      </Button>
                      {canSave && (
                        <Button
                          variant="ghost"
                          onClick={() => setDeleteTarget(item)}
                        >
                          Obriši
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

      {/* Modal: Sačuvaj kao šablon */}
      <Modal
        open={saveOpen}
        title="Sačuvaj analitički šablon"
        description="Šablon čuva tipizirani upit i može se ponovo pokrenuti na bilo kojem fiskalnom periodu."
        onClose={() => setSaveOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setSaveOpen(false)} disabled={saveMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              disabled={saveMutation.isPending || saveName.trim().length < 2}
              onClick={() => saveMutation.mutate()}
            >
              {saveMutation.isPending ? 'Čuvam…' : 'Sačuvaj šablon'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-3">
          {saveError && <Notice tone="bad">{saveError}</Notice>}
          <Field label="Naziv šablona" required>
            <Input
              value={saveName}
              onChange={(e) => setSaveName(e.target.value)}
              placeholder="npr. Mjesečni troškovi marketinga preko 1.000 KM"
            />
          </Field>
          <Field label="Opis (opciono)">
            <Textarea
              rows={2}
              value={saveDesc}
              onChange={(e) => setSaveDesc(e.target.value)}
              placeholder="Kratko pojašnjenje namjene šablona…"
            />
          </Field>
          <Checkbox
            label="Podijeli šablon sa svim korisnicima ove firme"
            checked={saveShared}
            onChange={(e) => setSaveShared(e.target.checked)}
          />
        </div>
      </Modal>

      {/* ConfirmDialog: Brisanje šablona */}
      <ConfirmDialog
        open={Boolean(deleteTarget)}
        title="Obriši sačuvani šablon"
        message={
          deleteTarget
            ? `Da li ste sigurni da želite trajno obrisati šablon „${deleteTarget.name}“?`
            : ''
        }
        confirmLabel="Obriši šablon"
        busy={deleteMutation.isPending}
        onCancel={() => setDeleteTarget(null)}
        onConfirm={() => {
          if (deleteTarget) deleteMutation.mutate(deleteTarget.id);
        }}
      />
    </div>
  );
}
