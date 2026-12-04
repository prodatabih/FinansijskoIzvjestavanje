import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  ControllingDimensionItem,
  CurrentUser,
  DimensionPnlMatrix,
  FiscalPeriodItem,
  OverheadAllocationRuleItem,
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
  Checkbox,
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

type Tab = 'matrix' | 'dimensions' | 'allocations';
type DimType = 'ProfitCenter' | 'CostCenter' | 'Project';

export function DimensionsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasPermission(user.permissions, P.ControllingAssignedWrite);

  const [tab, setTab] = useState<Tab>('matrix');
  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [dimType, setDimType] = useState<DimType>('ProfitCenter');
  const [applyOverhead, setApplyOverhead] = useState(true);
  const [drillTarget, setDrillTarget] = useState<DrillDownTarget | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Nova dimenzija
  const [newCode, setNewCode] = useState('');
  const [newName, setNewName] = useState('');
  const [newHeadcount, setNewHeadcount] = useState('');
  const [newIsOverhead, setNewIsOverhead] = useState(false);

  // Novo pravilo alokacije
  const [ruleName, setRuleName] = useState('');
  const [ruleSourceCenter, setRuleSourceCenter] = useState('');
  const [ruleSourcePrefixes, setRuleSourcePrefixes] = useState('');
  const [ruleMethod, setRuleMethod] = useState<'RevenueShare' | 'Headcount' | 'FixedPercentage'>('RevenueShare');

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
  const currency = selectedTenant?.currency ?? 'BAM';

  const matrixQuery = useQuery({
    queryKey: ['dim-matrix', tenantId, periodId, dimType, applyOverhead],
    enabled: Boolean(tenantId && periodId && tab === 'matrix'),
    queryFn: () =>
      apiFetch<DimensionPnlMatrix>(
        `/api/v1/controlling/pnl-by-dimension?tenantId=${tenantId}&fiscalPeriodId=${periodId}&dimensionType=${dimType}&applyOverheadAllocation=${applyOverhead}`,
      ),
  });

  const dimsQuery = useQuery({
    queryKey: ['ctrl-dims', tenantId],
    enabled: Boolean(tenantId && tab === 'dimensions'),
    queryFn: () => apiFetch<ControllingDimensionItem[]>(`/api/v1/controlling/dimensions?tenantId=${tenantId}`),
  });

  const rulesQuery = useQuery({
    queryKey: ['ctrl-alloc-rules', tenantId],
    enabled: Boolean(tenantId && tab === 'allocations'),
    queryFn: () => apiFetch<OverheadAllocationRuleItem[]>(`/api/v1/controlling/allocation-rules?tenantId=${tenantId}`),
  });

  const saveDimMutation = useMutation({
    mutationFn: () =>
      apiFetch<ControllingDimensionItem>('/api/v1/controlling/dimensions', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          dimensionType: dimType,
          code: newCode.trim(),
          name: newName.trim(),
          headcount: newHeadcount.trim() ? Number(newHeadcount.replace(',', '.')) : null,
          isOverheadCenter: newIsOverhead,
          isActive: true,
        }),
      }),
    onSuccess: (d) => {
      setNewCode('');
      setNewName('');
      setNewHeadcount('');
      setNewIsOverhead(false);
      qc.invalidateQueries({ queryKey: ['ctrl-dims', tenantId] });
      qc.invalidateQueries({ queryKey: ['dim-matrix'] });
      setNotice({ tone: 'good', text: `✓ Sačuvana dimenzija ${d.code} — ${d.name}.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje dimenzije nije uspjelo.' }),
  });

  const deleteDimMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/controlling/dimensions/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['ctrl-dims', tenantId] });
      qc.invalidateQueries({ queryKey: ['dim-matrix'] });
    },
  });

  const saveRuleMutation = useMutation({
    mutationFn: () =>
      apiFetch<OverheadAllocationRuleItem>('/api/v1/controlling/allocation-rules', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          name: ruleName.trim(),
          sourceCostCenter: ruleSourceCenter.trim() || null,
          sourceAccountPrefixes: ruleSourcePrefixes.trim() || null,
          method: ruleMethod,
          isActive: true,
        }),
      }),
    onSuccess: (r) => {
      setRuleName('');
      setRuleSourceCenter('');
      setRuleSourcePrefixes('');
      qc.invalidateQueries({ queryKey: ['ctrl-alloc-rules', tenantId] });
      qc.invalidateQueries({ queryKey: ['dim-matrix'] });
      setNotice({ tone: 'good', text: `✓ Sačuvano pravilo alokacije „${r.name}“.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje pravila nije uspjelo.' }),
  });

  const deleteRuleMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/controlling/allocation-rules/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['ctrl-alloc-rules', tenantId] });
      qc.invalidateQueries({ queryKey: ['dim-matrix'] });
    },
  });

  const matrix = matrixQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Profitni i troškovni centri (Dimenzije &amp; Overhead)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Profitabilnost po poslovnicama, sektorima i projektima iz glavne knjige, sa opcionom alokacijom zajedničkih troškova uprave.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader title="Parametri dimenzija" />
        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Firma" htmlFor="dim-tenant">
              <Select id="dim-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                ))}
              </Select>
            </Field>
            <Field label="Fiskalni period" htmlFor="dim-period">
              <Select id="dim-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>
            <Field label="Tip dimenzije" htmlFor="dim-type">
              <Select id="dim-type" value={dimType} onChange={(e) => setDimType(e.target.value as DimType)}>
                <option value="ProfitCenter">Profitni centri (poslovnice)</option>
                <option value="CostCenter">Troškovni centri (mjesta troška)</option>
                <option value="Project">Projekti</option>
              </Select>
            </Field>
            <div className="flex items-end pb-1.5">
              <Checkbox
                label="Primijeni alokaciju zajedničkih troškova"
                checked={applyOverhead}
                onChange={(e) => setApplyOverhead(e.target.checked)}
              />
            </div>
          </div>
        </Toolbar>
      </Card>

      <div className="flex flex-wrap gap-2">
        <Button variant={tab === 'matrix' ? 'primary' : 'secondary'} onClick={() => setTab('matrix')}>P&amp;L matrica po centrima</Button>
        <Button variant={tab === 'dimensions' ? 'primary' : 'secondary'} onClick={() => setTab('dimensions')}>Šifarnik dimenzija</Button>
        <Button variant={tab === 'allocations' ? 'primary' : 'secondary'} onClick={() => setTab('allocations')}>Pravila alokacije (Overhead)</Button>
      </div>

      {tab === 'matrix' ? (
        matrixQuery.isLoading ? (
          <Card><Spinner /></Card>
        ) : matrixQuery.isError ? (
          <ErrorNotice error={matrixQuery.error} onRetry={() => matrixQuery.refetch()} />
        ) : !matrix || matrix.columns.length === 0 ? (
          <Card>
            <EmptyState
              title="Nema knjiženja sa dimenzijama za ovaj period"
              description="Kada uvezete glavnu knjigu sa kolonama Mjesto troška / Profitni centar / Projekat, matrica profitabilnosti će se automatski prikazati ovdje."
            />
          </Card>
        ) : (
          <Card>
            <CardHeader
              title={`Profitabilnost po dimenzijama — ${matrix.periodLabel}`}
              description={`Ukupni prihodi: ${formatDecimal(matrix.totalRevenue)} ${currency} · Alocirani overhead: ${formatDecimal(matrix.totalAllocatedOverhead)} ${currency}`}
              actions={<Badge tone={matrix.overheadApplied ? 'accent' : 'neutral'}>{matrix.overheadApplied ? 'Poslije alokacije' : 'Prije alokacije'}</Badge>}
            />
            <Table>
              <thead>
                <tr>
                  <Th>Centar / Projekat</Th>
                  <Th numeric>Prihodi</Th>
                  <Th numeric>Bruto dobit</Th>
                  <Th numeric>Direktni EBITDA</Th>
                  <Th numeric>Alocirani overhead</Th>
                  <Th numeric>Neto EBITDA</Th>
                  <Th numeric>Neto doprinos</Th>
                  <Th numeric>Neto marža</Th>
                  <Th className="text-right">Stavke</Th>
                </tr>
              </thead>
              <tbody>
                {matrix.columns.map((c) => (
                  <Tr key={c.code}>
                    <Td>
                      <div className="font-medium text-ink">
                        {c.name}{' '}
                        {c.isOverheadCenter && <Badge tone="warn">Overhead</Badge>}
                      </div>
                      <div className="font-mono text-xs text-ink-faint">{c.code}</div>
                    </Td>
                    <Td numeric className="tabular">{formatDecimal(c.revenue)}</Td>
                    <Td numeric className="tabular">{formatDecimal(c.grossProfit)}</Td>
                    <Td numeric className="tabular font-semibold">{formatDecimal(c.directEbitda)}</Td>
                    <Td numeric className="tabular text-ink-soft">{formatDecimal(c.allocatedOverhead)}</Td>
                    <Td numeric className="tabular font-semibold">{formatDecimal(c.netEbitdaAfterOverhead)}</Td>
                    <Td numeric className="tabular font-semibold">{formatDecimal(c.netContributionAfterOverhead)}</Td>
                    <Td numeric className="tabular text-ink-soft">
                      {c.netMarginAfterOverheadPct != null ? formatPercent(c.netMarginAfterOverheadPct) : UNMEASURABLE_MARK}
                    </Td>
                    <Td className="text-right">
                      {c.code !== 'NEDODIJELJENO' && (
                        <Button
                          variant="ghost"
                          onClick={() =>
                            setDrillTarget({
                              title: `${c.code} — ${c.name}`,
                              profitCenter: dimType === 'ProfitCenter' ? c.code : undefined,
                              costCenter: dimType === 'CostCenter' ? c.code : undefined,
                              projectCode: dimType === 'Project' ? c.code : undefined,
                            })
                          }
                        >
                          Drill-down
                        </Button>
                      )}
                    </Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          </Card>
        )
      ) : tab === 'dimensions' ? (
        <Card>
          <CardHeader title="Šifarnik profitnih/troškovnih centara i projekata" />
          {canWrite && (
            <Toolbar>
              <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
                <Field label="Šifra" htmlFor="nd-code">
                  <Input id="nd-code" value={newCode} onChange={(e) => setNewCode(e.target.value)} placeholder="npr. PC-SA" />
                </Field>
                <Field label="Naziv" htmlFor="nd-name">
                  <Input id="nd-name" value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="Poslovnica Sarajevo" />
                </Field>
                <Field label="Broj zaposlenih (opciono)" htmlFor="nd-hc">
                  <Input id="nd-hc" value={newHeadcount} onChange={(e) => setNewHeadcount(e.target.value)} placeholder="npr. 12" />
                </Field>
                <div className="flex items-end pb-1.5">
                  <Checkbox label="Zajednički (Overhead)" checked={newIsOverhead} onChange={(e) => setNewIsOverhead(e.target.checked)} />
                </div>
                <div className="flex items-end">
                  <Button
                    variant="primary"
                    disabled={!newCode.trim() || !newName.trim() || saveDimMutation.isPending}
                    onClick={() => saveDimMutation.mutate()}
                  >
                    Sačuvaj dimenziju
                  </Button>
                </div>
              </div>
            </Toolbar>
          )}
          <Table>
            <thead>
              <tr>
                <Th>Tip</Th>
                <Th>Šifra</Th>
                <Th>Naziv</Th>
                <Th numeric>Zaposleni</Th>
                <Th>Overhead</Th>
                {canWrite && <Th className="text-right">Radnja</Th>}
              </tr>
            </thead>
            <tbody>
              {(dimsQuery.data ?? []).map((d) => (
                <Tr key={d.id}>
                  <Td className="text-xs text-ink-soft">{d.dimensionType}</Td>
                  <Td className="font-mono font-medium">{d.code}</Td>
                  <Td>{d.name}</Td>
                  <Td numeric className="tabular">{d.headcount != null ? formatDecimal(d.headcount, 1) : '—'}</Td>
                  <Td>{d.isOverheadCenter ? <Badge tone="warn">Da</Badge> : 'Ne'}</Td>
                  {canWrite && (
                    <Td className="text-right">
                      <Button variant="ghost" onClick={() => deleteDimMutation.mutate(d.id)}>Obriši</Button>
                    </Td>
                  )}
                </Tr>
              ))}
            </tbody>
          </Table>
        </Card>
      ) : (
        <Card>
          <CardHeader
            title="Pravila alokacije zajedničkih troškova (Overhead)"
            description="Raspoređuje troškove uprave/administracije na profitne centre bez greške zaokruživanja."
          />
          {canWrite && (
            <Toolbar>
              <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
                <Field label="Naziv pravila" htmlFor="ar-name">
                  <Input id="ar-name" value={ruleName} onChange={(e) => setRuleName(e.target.value)} placeholder="Alokacija uprave" />
                </Field>
                <Field label="Izvorni centar (opciono)" htmlFor="ar-src">
                  <Input id="ar-src" value={ruleSourceCenter} onChange={(e) => setRuleSourceCenter(e.target.value)} placeholder="npr. MT-UPR" />
                </Field>
                <Field label="Prefiksi konta (opciono)" htmlFor="ar-pref">
                  <Input id="ar-pref" value={ruleSourcePrefixes} onChange={(e) => setRuleSourcePrefixes(e.target.value)} placeholder="npr. 52,53,55" />
                </Field>
                <Field label="Ključ raspodjele" htmlFor="ar-meth">
                  <Select id="ar-meth" value={ruleMethod} onChange={(e) => setRuleMethod(e.target.value as 'RevenueShare' | 'Headcount' | 'FixedPercentage')}>
                    <option value="RevenueShare">Udio u prihodima (%)</option>
                    <option value="Headcount">Broj zaposlenih</option>
                    <option value="FixedPercentage">Fiksni procenti</option>
                  </Select>
                </Field>
                <div className="flex items-end">
                  <Button variant="primary" disabled={!ruleName.trim() || saveRuleMutation.isPending} onClick={() => saveRuleMutation.mutate()}>
                    Dodaj pravilo
                  </Button>
                </div>
              </div>
            </Toolbar>
          )}
          <Table>
            <thead>
              <tr>
                <Th>Naziv</Th>
                <Th>Izvor (centar / konta)</Th>
                <Th>Ključ raspodjele</Th>
                {canWrite && <Th className="text-right">Radnja</Th>}
              </tr>
            </thead>
            <tbody>
              {(rulesQuery.data ?? []).map((r) => (
                <Tr key={r.id}>
                  <Td className="font-medium">{r.name}</Td>
                  <Td className="font-mono text-xs text-ink-soft">
                    {[r.sourceCostCenter, r.sourceAccountPrefixes].filter(Boolean).join(' · ') || 'Klasa 5'}
                  </Td>
                  <Td><Badge tone="accent">{r.method}</Badge></Td>
                  {canWrite && (
                    <Td className="text-right">
                      <Button variant="ghost" onClick={() => deleteRuleMutation.mutate(r.id)}>Obriši</Button>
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
