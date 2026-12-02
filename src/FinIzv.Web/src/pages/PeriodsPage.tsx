import React, { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, apiFetch, CurrentUser, FiscalPeriodItem, TenantItem } from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime } from '../lib/format';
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
  ReasonDialog,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

const MONTH_OPTIONS = [
  { value: 0, label: '0 — Godišnji period' },
  { value: 1, label: '01 — Januar' },
  { value: 2, label: '02 — Februar' },
  { value: 3, label: '03 — Mart' },
  { value: 4, label: '04 — April' },
  { value: 5, label: '05 — Maj' },
  { value: 6, label: '06 — Juni' },
  { value: 7, label: '07 — Juli' },
  { value: 8, label: '08 — August' },
  { value: 9, label: '09 — Septembar' },
  { value: 10, label: '10 — Oktobar' },
  { value: 11, label: '11 — Novembar' },
  { value: 12, label: '12 — Decembar' },
];

export function PeriodsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canLock = hasPermission(user.permissions, P.PeriodsAssignedLock);
  const canUnlock = hasPermission(user.permissions, P.PeriodsAllUnlock);

  const [tenantId, setTenantId] = useState('');
  const [modalOpen, setModalOpen] = useState(false);
  const [year, setYear] = useState(new Date().getFullYear());
  const [month, setMonth] = useState(0);
  const [formError, setFormError] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [lockTarget, setLockTarget] = useState<FiscalPeriodItem | null>(null);
  const [unlockTarget, setUnlockTarget] = useState<FiscalPeriodItem | null>(null);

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

  const createMutation = useMutation({
    mutationFn: () =>
      apiFetch<FiscalPeriodItem>('/api/v1/periods', {
        method: 'POST',
        body: JSON.stringify({ tenantId, year, month }),
      }),
    onSuccess: (created) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setModalOpen(false);
      setNotice({ tone: 'good', text: `Fiskalni period „${created.label}“ je otvoren.` });
    },
    onError: (err) => setFormError(err instanceof ApiError ? err.message : 'Kreiranje perioda nije uspjelo.'),
  });

  const lockMutation = useMutation({
    mutationFn: (id: string) => apiFetch<FiscalPeriodItem>(`/api/v1/periods/${id}/lock`, { method: 'POST' }),
    onSuccess: (locked) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setNotice({ tone: 'good', text: `Period „${locked.label}“ je zaključan.` });
      setLockTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Zaključavanje nije uspjelo.' });
      setLockTarget(null);
    },
  });

  const unlockMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiFetch<FiscalPeriodItem>(`/api/v1/periods/${id}/unlock`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      }),
    onSuccess: (unlocked) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setNotice({ tone: 'good', text: `Period „${unlocked.label}“ je otključan, a obrazloženje je upisano u revizijski log.` });
      setUnlockTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Otključavanje nije uspjelo.' });
      setUnlockTarget(null);
    },
  });

  const handleCreate = (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
    createMutation.mutate();
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Fiskalni periodi</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Otvaranje, zaključavanje i kontrolisano otključavanje obračunskih perioda po firmi.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Periodi klijenta"
          description="Zaključan period blokira nove uvoze bruto bilansa; otključavanje zahtijeva obrazloženje za revizijski log."
          actions={
            canLock && tenantId ? (
              <Button
                variant="primary"
                onClick={() => {
                  setFormError(null);
                  setModalOpen(true);
                }}
              >
                Otvori period
              </Button>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="w-80">
            <Field label="Firma" htmlFor="periods-tenant">
              <Select id="periods-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.code} — {t.name} ({t.jurisdiction})
                  </option>
                ))}
              </Select>
            </Field>
          </div>
        </Toolbar>

        {tenantsQuery.isLoading || periodsQuery.isLoading ? (
          <Spinner />
        ) : tenantsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={tenantsQuery.error} onRetry={() => tenantsQuery.refetch()} />
          </div>
        ) : periodsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={periodsQuery.error} onRetry={() => periodsQuery.refetch()} />
          </div>
        ) : !periodsQuery.data || periodsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema otvorenih perioda"
            description="Otvorite prvi godišnji ili mjesečni fiskalni period za odabranu firmu."
            action={
              canLock && tenantId ? (
                <Button variant="primary" onClick={() => setModalOpen(true)}>
                  Otvori prvi period
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Period</Th>
                <Th numeric>Godina</Th>
                <Th>Tip</Th>
                <Th>Status</Th>
                <Th>Zaključano</Th>
                {(canLock || canUnlock) && <Th numeric>Radnje</Th>}
              </tr>
            </thead>
            <tbody>
              {periodsQuery.data.map((p) => (
                <Tr key={p.id}>
                  <Td className="font-medium">{p.label}</Td>
                  <Td numeric>{p.year}</Td>
                  <Td>{p.month === 0 ? 'Godišnji' : 'Mjesečni'}</Td>
                  <Td>
                    <Badge tone={p.status === 'Locked' ? 'good' : 'accent'}>
                      {p.status === 'Locked' ? '✓ Zaključan' : 'Otvoren'}
                    </Badge>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(p.lockedAt)}</Td>
                  {(canLock || canUnlock) && (
                    <Td numeric>
                      {p.status === 'Open' && canLock && (
                        <Button variant="secondary" onClick={() => setLockTarget(p)}>
                          Zaključaj
                        </Button>
                      )}
                      {p.status === 'Locked' && canUnlock && (
                        <Button variant="ghost" onClick={() => setUnlockTarget(p)}>
                          Otključaj
                        </Button>
                      )}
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
        title="Novi fiskalni period"
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button type="submit" form="period-form" variant="primary" disabled={createMutation.isPending}>
              {createMutation.isPending ? 'Otvaram…' : 'Otvori period'}
            </Button>
          </>
        }
      >
        {formError && <Notice tone="bad" className="mb-3">{formError}</Notice>}
        <form id="period-form" onSubmit={handleCreate} className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Fiskalna godina" htmlFor="pf-year" required>
            <Input
              id="pf-year"
              type="number"
              min={2000}
              max={2100}
              value={year}
              onChange={(e) => setYear(Number(e.target.value))}
              required
            />
          </Field>
          <Field label="Mjesec / tip perioda" htmlFor="pf-month" required>
            <Select id="pf-month" value={month} onChange={(e) => setMonth(Number(e.target.value))}>
              {MONTH_OPTIONS.map((m) => (
                <option key={m.value} value={m.value}>{m.label}</option>
              ))}
            </Select>
          </Field>
        </form>
      </Modal>

      <ConfirmDialog
        open={Boolean(lockTarget)}
        title="Zaključavanje perioda"
        message={`Period „${lockTarget?.label}“ se zaključava. Novi uvozi bruto bilansa neće biti mogući dok ovlaštena osoba ne otključa period uz obrazloženje.`}
        confirmLabel="Zaključaj period"
        busy={lockMutation.isPending}
        onCancel={() => setLockTarget(null)}
        onConfirm={() => lockTarget && lockMutation.mutate(lockTarget.id)}
      />

      <ReasonDialog
        open={Boolean(unlockTarget)}
        title="Otključavanje zaključanog perioda"
        message={`Otključavanjem perioda „${unlockTarget?.label}“ omogućavate izmjene podataka koje su drugi već vidjeli.`}
        confirmLabel="Otključaj period"
        busy={unlockMutation.isPending}
        onCancel={() => setUnlockTarget(null)}
        onConfirm={(reason) => unlockTarget && unlockMutation.mutate({ id: unlockTarget.id, reason })}
      />
    </>
  );
}
