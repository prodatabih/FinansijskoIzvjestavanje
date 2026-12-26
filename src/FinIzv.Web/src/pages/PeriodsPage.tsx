import React, { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, apiFetch, BulkCreatePeriodsResult, CurrentUser, FiscalPeriodItem, TenantItem } from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime } from '../lib/format';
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
  ReasonDialog,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

type PeriodFrequency = 'Annual' | 'Monthly' | 'Quarterly';

function buildPreviewLabels(
  frequency: PeriodFrequency,
  startYear: number,
  startPeriod: number,
  count: number,
  includeAnnual: boolean,
): string[] {
  const labels: string[] = [];
  const safeCount = Math.max(1, Math.min(frequency === 'Annual' ? 10 : frequency === 'Quarterly' ? 12 : 24, count || 1));
  const years = new Set<number>();

  if (frequency === 'Annual') {
    for (let i = 0; i < safeCount; i++) {
      const y = startYear + i;
      labels.push(`${y} (Godišnji)`);
    }
  } else if (frequency === 'Quarterly') {
    let y = startYear;
    let q = Math.max(1, Math.min(4, startPeriod || 1));
    for (let i = 0; i < safeCount; i++) {
      const m = q * 3;
      labels.push(`${String(m).padStart(2, '0')}/${y} (Q${q})`);
      years.add(y);
      q++;
      if (q > 4) {
        q = 1;
        y++;
      }
    }
  } else {
    let y = startYear;
    let m = Math.max(1, Math.min(12, startPeriod || 1));
    for (let i = 0; i < safeCount; i++) {
      labels.push(`${String(m).padStart(2, '0')}/${y}`);
      years.add(y);
      m++;
      if (m > 12) {
        m = 1;
        y++;
      }
    }
  }

  if (includeAnnual && frequency !== 'Annual') {
    years.forEach((y) => labels.push(`${y} (Godišnji)`));
  }

  return labels;
}

export function PeriodsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canLock = hasPermission(user.permissions, P.PeriodsAssignedLock);
  const canUnlock = hasPermission(user.permissions, P.PeriodsAllUnlock);

  const [tenantId, setTenantId] = useState('');
  const [modalOpen, setModalOpen] = useState(false);
  const [frequency, setFrequency] = useState<PeriodFrequency>('Monthly');
  const [startYear, setStartYear] = useState(new Date().getFullYear());
  const [startPeriod, setStartPeriod] = useState(1);
  const [count, setCount] = useState(12);
  const [includeAnnual, setIncludeAnnual] = useState(true);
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

  const handleFrequencyChange = (next: PeriodFrequency) => {
    setFrequency(next);
    setStartPeriod(1);
    if (next === 'Annual') {
      setCount(1);
      setIncludeAnnual(false);
    } else if (next === 'Quarterly') {
      setCount(4);
      setIncludeAnnual(true);
    } else {
      setCount(12);
      setIncludeAnnual(true);
    }
  };

  const previewLabels = useMemo(
    () => buildPreviewLabels(frequency, startYear, startPeriod, count, includeAnnual),
    [frequency, startYear, startPeriod, count, includeAnnual],
  );

  const bulkCreateMutation = useMutation({
    mutationFn: () =>
      apiFetch<BulkCreatePeriodsResult>('/api/v1/periods/bulk', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          startYear,
          frequency,
          count,
          startPeriod,
          includeAnnual: frequency !== 'Annual' && includeAnnual,
        }),
      }),
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setModalOpen(false);
      if (res.createdCount === 0) {
        setNotice({ tone: 'good', text: `Svi odabrani periodi (${res.skippedExistingCount}) su već bili otvoreni.` });
      } else {
        const skippedNote = res.skippedExistingCount > 0 ? ` (${res.skippedExistingCount} već postojećih preskočeno)` : '';
        setNotice({ tone: 'good', text: `✓ Otvoreno ${res.createdCount} fiskalnih perioda${skippedNote}.` });
      }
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
    bulkCreateMutation.mutate();
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Fiskalni periodi</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Otvaranje (godišnjih, kvartalnih ili svih 12 mjesečnih perioda odjednom), zaključavanje i kontrolisano otključavanje po firmi.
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
                Otvori periode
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
            description="Otvorite godišnji, kvartalne ili svih 12 mjesečnih fiskalnih perioda za odabranu firmu jednim klikom."
            action={
              canLock && tenantId ? (
                <Button variant="primary" onClick={() => setModalOpen(true)}>
                  Otvori periode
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
        title="Otvaranje fiskalnih perioda"
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button type="submit" form="period-form" variant="primary" disabled={bulkCreateMutation.isPending}>
              {bulkCreateMutation.isPending ? 'Otvaram…' : `Otvori (${previewLabels.length})`}
            </Button>
          </>
        }
      >
        {formError && <Notice tone="bad" className="mb-3">{formError}</Notice>}
        <form id="period-form" onSubmit={handleCreate} className="space-y-3">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Tip perioda" htmlFor="pf-freq" required>
              <Select
                id="pf-freq"
                value={frequency}
                onChange={(e) => handleFrequencyChange(e.target.value as PeriodFrequency)}
              >
                <option value="Monthly">Mjesečni (npr. svih 12 mjeseci)</option>
                <option value="Quarterly">Kvartalni (Q1, Q2, Q3, Q4)</option>
                <option value="Annual">Godišnji</option>
              </Select>
            </Field>
            <Field label="Početna fiskalna godina" htmlFor="pf-year" required>
              <Input
                id="pf-year"
                type="number"
                min={2000}
                max={2100}
                value={startYear}
                onChange={(e) => setStartYear(Number(e.target.value))}
                required
              />
            </Field>
          </div>

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            {frequency !== 'Annual' && (
              <Field
                label={frequency === 'Quarterly' ? 'Početni kvartal (1–4)' : 'Početni mjesec (1–12)'}
                htmlFor="pf-start"
              >
                <Select id="pf-start" value={startPeriod} onChange={(e) => setStartPeriod(Number(e.target.value))}>
                  {frequency === 'Quarterly'
                    ? [1, 2, 3, 4].map((q) => (
                        <option key={q} value={q}>Q{q} (mjesec {String(q * 3).padStart(2, '0')})</option>
                      ))
                    : [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map((m) => (
                        <option key={m} value={m}>Mjesec {String(m).padStart(2, '0')}</option>
                      ))}
                </Select>
              </Field>
            )}
            <Field label="Broj perioda" htmlFor="pf-count" required>
              <Input
                id="pf-count"
                type="number"
                min={1}
                max={frequency === 'Annual' ? 10 : frequency === 'Quarterly' ? 12 : 24}
                value={count}
                onChange={(e) => setCount(Number(e.target.value))}
                required
              />
            </Field>
          </div>

          {frequency !== 'Annual' && (
            <Checkbox
              label="Otvori i godišnji period za obuhvaćene godine"
              checked={includeAnnual}
              onChange={(e) => setIncludeAnnual(e.target.checked)}
            />
          )}

          <div className="rounded border border-rule bg-ground p-3 text-xs text-ink-soft">
            <div className="font-medium text-ink">Periodi koji će biti otvoreni ({previewLabels.length}):</div>
            <div className="mt-1 leading-relaxed">
              {previewLabels.slice(0, 14).join(', ')}
              {previewLabels.length > 14 ? ` … (+${previewLabels.length - 14})` : ''}
            </div>
            <div className="mt-1 text-ink-faint">Već postojeći periodi će automatski biti preskočeni bez greške.</div>
          </div>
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
