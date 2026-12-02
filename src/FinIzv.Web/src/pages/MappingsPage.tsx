import React, { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AccountMappingItem,
  ApiError,
  apiFetch,
  CurrentUser,
  FiscalPeriodItem,
  ReportSchemaDetail,
  ReportSchemaSummary,
  TenantItem,
  UnmappedAccountItem,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDecimal } from '../lib/format';
import {
  Badge,
  Button,
  Card,
  CardHeader,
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
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

export function MappingsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasPermission(user.permissions, P.MappingsAssignedWrite);
  const canApprove = hasPermission(user.permissions, P.MappingsAssignedApprove);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [schemaId, setSchemaId] = useState('');
  const [modalOpen, setModalOpen] = useState(false);
  const [pattern, setPattern] = useState('');
  const [selectedLineId, setSelectedLineId] = useState('');
  const [formError, setFormError] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<AccountMappingItem | null>(null);

  const tenantsQuery = useQuery({
    queryKey: ['tenants-selector'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
  });

  useEffect(() => {
    if (!tenantId && tenantsQuery.data && tenantsQuery.data.length > 0) {
      setTenantId(tenantsQuery.data[0].id);
    }
  }, [tenantId, tenantsQuery.data]);

  const selectedTenant = tenantsQuery.data?.find((t) => t.id === tenantId);

  const periodsQuery = useQuery({
    queryKey: ['periods', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/periods?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (periodsQuery.data && periodsQuery.data.length > 0) {
      if (!periodsQuery.data.some((p) => p.id === periodId)) setPeriodId(periodsQuery.data[0].id);
    } else {
      setPeriodId('');
    }
  }, [periodsQuery.data, periodId]);

  const schemasQuery = useQuery({
    queryKey: ['aop-schemas', selectedTenant?.jurisdiction],
    enabled: Boolean(selectedTenant),
    queryFn: () => {
      const jur = selectedTenant?.jurisdiction === 'RS' ? 'RS' : 'FBiH';
      return apiFetch<ReportSchemaSummary[]>(`/api/v1/mappings/schemas?jurisdiction=${jur}`);
    },
  });

  useEffect(() => {
    if (schemasQuery.data && schemasQuery.data.length > 0) {
      if (!schemasQuery.data.some((s) => s.id === schemaId)) setSchemaId(schemasQuery.data[0].id);
    }
  }, [schemasQuery.data, schemaId]);

  const schemaDetailQuery = useQuery({
    queryKey: ['aop-schema-detail', schemaId],
    enabled: Boolean(schemaId),
    queryFn: () => apiFetch<ReportSchemaDetail>(`/api/v1/mappings/schemas/${schemaId}`),
  });

  const mappingsQuery = useQuery({
    queryKey: ['mappings', tenantId, schemaId],
    enabled: Boolean(tenantId && schemaId),
    queryFn: () => apiFetch<AccountMappingItem[]>(`/api/v1/mappings?tenantId=${tenantId}&schemaId=${schemaId}`),
  });

  const unmappedQuery = useQuery({
    queryKey: ['unmapped', tenantId, periodId],
    enabled: Boolean(tenantId && periodId),
    queryFn: () => apiFetch<UnmappedAccountItem[]>(`/api/v1/mappings/unmapped?tenantId=${tenantId}&fiscalPeriodId=${periodId}`),
  });

  const saveMutation = useMutation({
    mutationFn: () =>
      apiFetch<AccountMappingItem>('/api/v1/mappings', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          schemaId,
          schemaLineId: selectedLineId,
          accountPattern: pattern,
          approveImmediately: true,
        }),
      }),
    onSuccess: (saved) => {
      qc.invalidateQueries({ queryKey: ['mappings', tenantId, schemaId] });
      qc.invalidateQueries({ queryKey: ['unmapped', tenantId, periodId] });
      setModalOpen(false);
      setNotice({ tone: 'good', text: `Pravilo „${saved.accountPattern} → AOP ${saved.aopCode}“ je sačuvano.` });
    },
    onError: (err) => setFormError(err instanceof ApiError ? err.message : 'Snimanje mapiranja nije uspjelo.'),
  });

  const approveMutation = useMutation({
    mutationFn: (id: string) => apiFetch<AccountMappingItem>(`/api/v1/mappings/${id}/approve`, { method: 'POST' }),
    onSuccess: (m) => {
      qc.invalidateQueries({ queryKey: ['mappings', tenantId, schemaId] });
      qc.invalidateQueries({ queryKey: ['unmapped', tenantId, periodId] });
      setNotice({ tone: 'good', text: `Mapiranje „${m.accountPattern}“ je odobreno.` });
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/mappings/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['mappings', tenantId, schemaId] });
      qc.invalidateQueries({ queryKey: ['unmapped', tenantId, periodId] });
      setNotice({ tone: 'good', text: `Klijentsko pravilo „${deleteTarget?.accountPattern}“ je obrisano.` });
      setDeleteTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Brisanje nije uspjelo.' });
      setDeleteTarget(null);
    },
  });

  const suggestMutation = useMutation({
    mutationFn: () =>
      apiFetch<AccountMappingItem[]>(`/api/v1/mappings/suggest?tenantId=${tenantId}&fiscalPeriodId=${periodId}`, {
        method: 'POST',
      }),
    onSuccess: (created) => {
      qc.invalidateQueries({ queryKey: ['mappings', tenantId, schemaId] });
      setNotice({
        tone: 'good',
        text:
          created.length > 0
            ? `✓ Generisano ${created.length} AI prijedloga mapiranja — pregledajte ih u tabeli ispod i potvrdite jednim klikom.`
            : 'Nema novih nemapiranih konta za prijedlog.',
      });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'AI prijedlog nije uspio.' }),
  });

  const detailLines = schemaDetailQuery.data?.lines.filter((l) => l.lineType === 'Detail') ?? [];

  const openModal = (initialPattern = '') => {
    setPattern(initialPattern);
    setSelectedLineId(detailLines[0]?.id ?? '');
    setFormError(null);
    setModalOpen(true);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
    saveMutation.mutate();
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Mapiranje konta na AOP šeme</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Deterministička pravila za FBiH (FIA) i RS (APIF). Klijentsko pravilo ima prednost nad sistemskim pravilom entiteta.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      {/* Kontrola nemapiranih konta */}
      {unmappedQuery.data && unmappedQuery.data.length > 0 && (
        <Card>
          <CardHeader
            title={`Nemapirana konta sa saldom ≠ 0 (${unmappedQuery.data.length})`}
            description="Finalizacija godišnjeg izvještaja je blokirana dok sva konta sa saldom ne dobiju odobrenu AOP poziciju."
            actions={
              canWrite ? (
                <Button variant="secondary" disabled={suggestMutation.isPending} onClick={() => suggestMutation.mutate()}>
                  {suggestMutation.isPending ? 'Analiziram…' : 'Predloži mapiranja (AI)'}
                </Button>
              ) : undefined
            }
          />
          <Table>
            <thead>
              <tr>
                <Th>Konto</Th>
                <Th>Naziv konta</Th>
                <Th numeric>Saldo D</Th>
                <Th numeric>Saldo P</Th>
                {canWrite && <Th numeric>Radnja</Th>}
              </tr>
            </thead>
            <tbody>
              {unmappedQuery.data.map((u) => (
                <Tr key={u.accountCode}>
                  <Td className="font-mono text-xs">{u.accountCode}</Td>
                  <Td className="font-medium">{u.accountName}</Td>
                  <Td numeric>{formatDecimal(u.closeDebit)}</Td>
                  <Td numeric>{formatDecimal(u.closeCredit)}</Td>
                  {canWrite && (
                    <Td numeric>
                      <Button variant="secondary" onClick={() => openModal(u.accountCode)}>
                        Mapiraj
                      </Button>
                    </Td>
                  )}
                </Tr>
              ))}
            </tbody>
          </Table>
        </Card>
      )}

      <Card>
        <CardHeader
          title="Pravila mapiranja"
          actions={
            canWrite && tenantId && schemaId ? (
              <Button variant="primary" onClick={() => openModal('')}>
                Dodaj klijentsko pravilo
              </Button>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="flex flex-wrap items-end gap-3">
            <div className="w-64">
              <Field label="Firma" htmlFor="map-tenant">
                <Select id="map-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                  {tenantsQuery.data?.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.code} — {t.name}
                    </option>
                  ))}
                </Select>
              </Field>
            </div>
            <div className="w-52">
              <Field label="Period (provjera nemapiranih)" htmlFor="map-period">
                <Select id="map-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                  {periodsQuery.data?.map((p) => (
                    <option key={p.id} value={p.id}>{p.label}</option>
                  ))}
                </Select>
              </Field>
            </div>
            <div className="w-72">
              <Field label="AOP šema" htmlFor="map-schema">
                <Select id="map-schema" value={schemaId} onChange={(e) => setSchemaId(e.target.value)}>
                  {schemasQuery.data?.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name} ({s.code})
                    </option>
                  ))}
                </Select>
              </Field>
            </div>
          </div>
        </Toolbar>

        {mappingsQuery.isLoading ? (
          <Spinner />
        ) : mappingsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={mappingsQuery.error} onRetry={() => mappingsQuery.refetch()} />
          </div>
        ) : !mappingsQuery.data || mappingsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema definisanih pravila"
            description="Izaberite firmu i zakonsku AOP šemu."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Konto / prefiks</Th>
                <Th>AOP</Th>
                <Th>Pozicija u izvještaju</Th>
                <Th>Opseg</Th>
                <Th>Status</Th>
                {(canWrite || canApprove) && <Th numeric>Radnje</Th>}
              </tr>
            </thead>
            <tbody>
              {mappingsQuery.data.map((m) => (
                <Tr key={m.id}>
                  <Td className="font-mono text-xs font-semibold">{m.accountPattern}</Td>
                  <Td className="font-mono text-xs">{m.aopCode}</Td>
                  <Td>{m.aopLabel}</Td>
                  <Td>
                    <Badge tone={m.isClientOverride ? 'accent' : 'neutral'}>
                      {m.isClientOverride ? 'Klijent' : 'Sistemsko'}
                    </Badge>
                  </Td>
                  <Td>
                    <Badge tone={m.status === 'Approved' ? 'good' : 'warn'}>
                      {m.status === 'Approved' ? '✓ Odobreno' : '⚠ Prijedlog'}
                    </Badge>
                  </Td>
                  {(canWrite || canApprove) && (
                    <Td numeric>
                      <div className="inline-flex gap-1">
                        {m.status !== 'Approved' && canApprove && (
                          <Button variant="secondary" onClick={() => approveMutation.mutate(m.id)}>
                            Odobri
                          </Button>
                        )}
                        {m.isClientOverride && canWrite && (
                          <Button variant="ghost" onClick={() => setDeleteTarget(m)}>
                            Obriši
                          </Button>
                        )}
                      </div>
                    </Td>
                  )}
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <Modal
        open={modalOpen}
        title="Novo klijentsko pravilo mapiranja"
        description="Klijentsko pravilo trajno važi za ovu firmu i ima prioritet nad sistemskim pravilom entiteta."
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button type="submit" form="mapping-form" variant="primary" disabled={saveMutation.isPending}>
              {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj pravilo'}
            </Button>
          </>
        }
      >
        {formError && <Notice tone="bad" className="mb-3">{formError}</Notice>}
        <form id="mapping-form" onSubmit={handleSubmit} className="space-y-3">
          <Field
            label="Konto ili prefiks"
            htmlFor="mf-pattern"
            required
            hint="Unesite tačan konto (npr. 9999) ili prefiks sa zvjezdicom (npr. 205*)."
          >
            <Input
              id="mf-pattern"
              value={pattern}
              onChange={(e) => setPattern(e.target.value)}
              placeholder="npr. 2050 ili 205*"
              required
            />
          </Field>

          <Field label="Ciljna AOP pozicija" htmlFor="mf-line" required>
            <Select id="mf-line" value={selectedLineId} onChange={(e) => setSelectedLineId(e.target.value)}>
              {detailLines.map((l) => (
                <option key={l.id} value={l.id}>
                  AOP {l.aopCode} — {l.label} ({l.section})
                </option>
              ))}
            </Select>
          </Field>
        </form>
      </Modal>

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        title="Brisanje klijentskog pravila"
        message={`Klijentsko mapiranje „${deleteTarget?.accountPattern} → AOP ${deleteTarget?.aopCode}“ se briše. Ovo se ne može vratiti.`}
        confirmLabel="Obriši pravilo"
        busy={deleteMutation.isPending}
        onCancel={() => setDeleteTarget(null)}
        onConfirm={() => deleteTarget && deleteMutation.mutate(deleteTarget.id)}
      />
    </>
  );
}
