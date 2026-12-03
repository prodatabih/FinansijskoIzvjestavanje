import React, { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AccountingPolicyItem,
  ApiError,
  apiFetch,
  CurrentUser,
  fileToBase64,
  TenantItem,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDateTime, formatDecimal } from '../lib/format';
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

export function PolicyPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasPermission(user.permissions, P.PoliciesAssignedWrite);
  const canApprove = hasPermission(user.permissions, P.PoliciesAssignedApprove);
  const fileRef = useRef<HTMLInputElement>(null);

  const [tenantId, setTenantId] = useState('');
  const [fiscalYear, setFiscalYear] = useState(new Date().getFullYear());
  const [rawText, setRawText] = useState('');
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [approveTarget, setApproveTarget] = useState<AccountingPolicyItem | null>(null);

  const tenantsQuery = useQuery({
    queryKey: ['tenants-selector'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
  });

  useEffect(() => {
    if (!tenantId && tenantsQuery.data && tenantsQuery.data.length > 0) {
      setTenantId(tenantsQuery.data[0].id);
    }
  }, [tenantId, tenantsQuery.data]);

  const policyQuery = useQuery({
    queryKey: ['policy-active', tenantId, fiscalYear],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<AccountingPolicyItem | null>(`/api/v1/policies/active?tenantId=${tenantId}&fiscalYear=${fiscalYear}`),
  });

  useEffect(() => {
    if (policyQuery.data) {
      setRawText(policyQuery.data.rawText);
    } else {
      setRawText('');
    }
  }, [policyQuery.data]);

  const saveMutation = useMutation({
    mutationFn: () =>
      apiFetch<AccountingPolicyItem>('/api/v1/policies', {
        method: 'POST',
        body: JSON.stringify({ tenantId, fiscalYear, rawText }),
      }),
    onSuccess: (saved) => {
      qc.invalidateQueries({ queryKey: ['policy-active', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: `✓ Sačuvana verzija v${saved.version} i ekstrahovana pravila za ${saved.fiscalYear}. godinu.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Snimanje politike nije uspjelo.' }),
  });

  const uploadMutation = useMutation({
    mutationFn: async (file: File) => {
      const fileContentBase64 = await fileToBase64(file);
      return apiFetch<AccountingPolicyItem>('/api/v1/policies/upload-base64', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalYear,
          fileName: file.name,
          fileContentBase64,
        }),
      });
    },
    onSuccess: (saved) => {
      qc.invalidateQueries({ queryKey: ['policy-active', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: `✓ Dokument „${saved.fileName}“ je učitan i pravila su ekstrahovana (v${saved.version}).` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Učitavanje dokumenta nije uspjelo.' }),
    onSettled: () => {
      if (fileRef.current) fileRef.current.value = '';
    },
  });

  const approveMutation = useMutation({
    mutationFn: (id: string) => apiFetch<AccountingPolicyItem>(`/api/v1/policies/${id}/approve`, { method: 'POST' }),
    onSuccess: (approved) => {
      qc.invalidateQueries({ queryKey: ['policy-active', tenantId, fiscalYear] });
      setNotice({ tone: 'good', text: `✓ Poslovna politika v${approved.version} za ${approved.fiscalYear}. je zvanično odobrena.` });
      setApproveTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Odobrenje nije uspjelo.' });
      setApproveTarget(null);
    },
  });

  const handleUpload = (e: React.ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0];
    if (!f || !tenantId) return;
    setNotice(null);
    uploadMutation.mutate(f);
  };

  const policy = policyQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Poslovna i računovodstvena politika</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Učitajte PDF, DOCX, MD ili TXT dokument (ili unesite tekst) — sistem izvlači strukturirana pravila za Bilješke uz FI.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Izbor firme i godine"
          actions={
            canWrite && tenantId ? (
              <>
                <input ref={fileRef} type="file" accept=".pdf,.docx,.md,.txt" onChange={handleUpload} className="hidden" />
                <Button variant="secondary" disabled={uploadMutation.isPending} onClick={() => fileRef.current?.click()}>
                  {uploadMutation.isPending ? 'Učitavam dokument…' : 'Učitaj PDF / DOCX / MD'}
                </Button>
              </>
            ) : undefined
          }
        />
        <Toolbar>
          <div className="flex flex-wrap items-end gap-3">
            <div className="w-72">
              <Field label="Firma" htmlFor="pol-tenant">
                <Select id="pol-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                  {tenantsQuery.data?.map((t) => (
                    <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                  ))}
                </Select>
              </Field>
            </div>
            <div className="w-36">
              <Field label="Fiskalna godina" htmlFor="pol-year">
                <Input
                  id="pol-year"
                  type="number"
                  min={2000}
                  max={2100}
                  value={fiscalYear}
                  onChange={(e) => setFiscalYear(Number(e.target.value))}
                />
              </Field>
            </div>
          </div>
        </Toolbar>

        {policyQuery.isLoading ? (
          <Spinner />
        ) : policyQuery.isError ? (
          <div className="p-4"><ErrorNotice error={policyQuery.error} onRetry={() => policyQuery.refetch()} /></div>
        ) : (
          <div className="space-y-4 p-4">
            <Field
              label="Tekst poslovne politike"
              htmlFor="pol-text"
              hint="Navedite metode i stope amortizacije, metod zaliha (FIFO / prosječna cijena), priznavanje prihoda i prag materijalnosti."
            >
              <Textarea
                id="pol-text"
                rows={7}
                value={rawText}
                disabled={!canWrite}
                onChange={(e) => setRawText(e.target.value)}
                placeholder="Unesite tekst ili učitajte PDF/DOCX dokument…"
              />
            </Field>
            {canWrite && (
              <div className="flex justify-end">
                <Button
                  variant="primary"
                  disabled={saveMutation.isPending || rawText.trim().length < 10}
                  onClick={() => saveMutation.mutate()}
                >
                  {saveMutation.isPending ? 'Ekstrahujem pravila…' : 'Sačuvaj i ekstrahuj pravila'}
                </Button>
              </div>
            )}
          </div>
        )}
      </Card>

      {policy ? (
        <Card>
          <CardHeader
            title={`Ekstrahovani profil pravila · v${policy.version}`}
            description={`Kreirano: ${formatDateTime(policy.createdAt)}${policy.fileName ? ` · Izvor: ${policy.fileName}` : ''}`}
            actions={
              <div className="flex items-center gap-2">
                <Badge tone={policy.status === 'Approved' ? 'good' : 'warn'}>
                  {policy.status === 'Approved' ? '✓ Odobreno' : '⚠ Nacrt čeka potvrdu'}
                </Badge>
                {policy.status !== 'Approved' && canApprove && (
                  <Button variant="primary" onClick={() => setApproveTarget(policy)}>
                    Odobri politiku
                  </Button>
                )}
              </div>
            }
          />
          <div className="grid grid-cols-1 gap-3 border-b border-rule p-4 sm:grid-cols-3 text-sm">
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Vrednovanje zaliha</div>
              <div className="mt-1 font-medium text-ink">{policy.extractedRules.inventoryValuationMethod}</div>
            </div>
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Prag materijalnosti</div>
              <div className="mt-1 font-semibold tabular text-ink">
                {policy.extractedRules.materialityThresholdBam
                  ? `${formatDecimal(policy.extractedRules.materialityThresholdBam)} KM`
                  : 'Nije definisan'}
              </div>
            </div>
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Priznavanje prihoda</div>
              <div className="mt-1 text-ink">{policy.extractedRules.revenueRecognitionPolicy}</div>
            </div>
          </div>

          <Table>
            <thead>
              <tr>
                <Th>Grupa stalnih sredstava</Th>
                <Th>Metoda amortizacije</Th>
                <Th numeric>Godišnja stopa (%)</Th>
              </tr>
            </thead>
            <tbody>
              {policy.extractedRules.depreciationRules.map((d, idx) => (
                <Tr key={idx}>
                  <Td className="font-medium">{d.assetGroup}</Td>
                  <Td>{d.method}</Td>
                  <Td numeric>{formatDecimal(d.annualRatePct, 1)} %</Td>
                </Tr>
              ))}
            </tbody>
          </Table>

          {policy.extractedRules.specificAccountRules.length > 0 && (
            <div className="border-t border-rule p-4">
              <div className="mb-1.5 text-xs font-semibold uppercase tracking-wider text-ink-faint">
                Specifična pravila za pojedina konta
              </div>
              <ul className="list-disc space-y-1 pl-5 text-sm text-ink-soft">
                {policy.extractedRules.specificAccountRules.map((r, i) => (
                  <li key={i}>{r}</li>
                ))}
              </ul>
            </div>
          )}
        </Card>
      ) : (
        <Card>
          <EmptyState
            title="Poslovna politika još nije unesena"
            description={`Učitajte PDF/DOCX dokument ili unesite tekst iznad za ${fiscalYear}. godinu.`}
          />
        </Card>
      )}

      <ConfirmDialog
        open={Boolean(approveTarget)}
        title="Odobrenje poslovne politike"
        message={`Poslovna politika v${approveTarget?.version} za ${approveTarget?.fiscalYear}. godinu postaje zvanična referenca za AI Bilješke uz finansijske izvještaje.`}
        confirmLabel="Odobri politiku"
        busy={approveMutation.isPending}
        onCancel={() => setApproveTarget(null)}
        onConfirm={() => approveTarget && approveMutation.mutate(approveTarget.id)}
      />
    </>
  );
}
