import React, { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ActiveTrialBalance,
  ApiError,
  apiFetch,
  CurrentUser,
  fileToBase64,
  FiscalPeriodItem,
  ImportTemplateItem,
  TenantItem,
  TrialBalanceImportSummary,
} from '../lib/api';
import { hasAnyPermission, P } from '../lib/permissions';
import { formatDateTime, formatDecimal } from '../lib/format';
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
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

export function TrialBalancePage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasAnyPermission(user.permissions, [P.ImportsAssignedWrite, P.ImportsAllWrite]);
  const fileInputRef = useRef<HTMLInputElement>(null);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [templateId, setTemplateId] = useState('');
  const [importMode, setImportMode] = useState<'Cumulative' | 'Periodic'>('Cumulative');
  const [accountPrefix, setAccountPrefix] = useState('');
  const [includeZero, setIncludeZero] = useState(false);
  const [notice, setNotice] = useState<{ tone: 'good' | 'warn' | 'bad'; text: string } | null>(null);

  // ERP šabloni kolona
  const [tplModalOpen, setTplModalOpen] = useState(false);
  const [tplName, setTplName] = useState('');
  const [tplErp, setTplErp] = useState('');
  const [tplDelimiter, setTplDelimiter] = useState(';');
  const [tplDecimalSep, setTplDecimalSep] = useState(',');
  const [tplColCode, setTplColCode] = useState('Konto');
  const [tplColName, setTplColName] = useState('Naziv konta');
  const [tplColOpenD, setTplColOpenD] = useState('Početno stanje D');
  const [tplColOpenP, setTplColOpenP] = useState('Početno stanje P');
  const [tplColPerD, setTplColPerD] = useState('Promet perioda D');
  const [tplColPerP, setTplColPerP] = useState('Promet perioda P');
  const [tplColCloseD, setTplColCloseD] = useState('Zaključni saldo D');
  const [tplColCloseP, setTplColCloseP] = useState('Zaključni saldo P');
  const [tplError, setTplError] = useState<string | null>(null);
  const [deleteTplTarget, setDeleteTplTarget] = useState<ImportTemplateItem | null>(null);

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

  const templatesQuery = useQuery({
    queryKey: ['import-templates', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<ImportTemplateItem[]>(`/api/v1/import-templates?tenantId=${tenantId}`),
  });

  const createTplMutation = useMutation({
    mutationFn: () =>
      apiFetch<ImportTemplateItem>('/api/v1/import-templates', {
        method: 'POST',
        body: JSON.stringify({
          tenantId: tenantId || null,
          name: tplName.trim(),
          erpName: tplErp.trim(),
          sourceType: 'TrialBalance',
          columnMap: {
            accountCode: tplColCode.trim() || 'Konto',
            accountName: tplColName.trim() || 'Naziv konta',
            openDebit: tplColOpenD.trim() || 'Početno stanje D',
            openCredit: tplColOpenP.trim() || 'Početno stanje P',
            periodDebit: tplColPerD.trim() || 'Promet perioda D',
            periodCredit: tplColPerP.trim() || 'Promet perioda P',
            closeDebit: tplColCloseD.trim() || 'Zaključni saldo D',
            closeCredit: tplColCloseP.trim() || 'Zaključni saldo P',
          },
          delimiter: tplDelimiter,
          hasHeaderRow: true,
          decimalSeparator: tplDecimalSep,
        }),
      }),
    onSuccess: (created) => {
      qc.invalidateQueries({ queryKey: ['import-templates', tenantId] });
      setTemplateId(created.id);
      setTplName('');
      setTplErp('');
      setTplError(null);
      setNotice({ tone: 'good', text: `✓ ERP šablon „${created.name}“ je sačuvan.` });
    },
    onError: (err) => setTplError(err instanceof ApiError ? err.message : 'Snimanje šablona nije uspjelo.'),
  });

  const deleteTplMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/import-templates/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      if (deleteTplTarget && templateId === deleteTplTarget.id) setTemplateId('');
      setDeleteTplTarget(null);
      qc.invalidateQueries({ queryKey: ['import-templates', tenantId] });
    },
  });

  const tbQuery = useQuery({
    queryKey: ['trial-balance', tenantId, periodId, accountPrefix, includeZero],
    enabled: Boolean(tenantId && periodId),
    queryFn: () => {
      const qs = new URLSearchParams({
        tenantId,
        fiscalPeriodId: periodId,
        includeZeroBalances: String(includeZero),
      });
      if (accountPrefix.trim()) qs.set('accountPrefix', accountPrefix.trim());
      return apiFetch<ActiveTrialBalance>(`/api/v1/trial-balance?${qs.toString()}`);
    },
  });

  const uploadMutation = useMutation({
    mutationFn: async (file: File) => {
      const fileContentBase64 = await fileToBase64(file);
      return apiFetch<TrialBalanceImportSummary>('/api/v1/trial-balance/upload-base64', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: periodId,
          fileName: file.name,
          fileContentBase64,
          templateId: templateId || null,
          importMode,
        }),
      });
    },
    onSuccess: (summary) => {
      qc.invalidateQueries({ queryKey: ['trial-balance', tenantId, periodId] });
      qc.invalidateQueries({ queryKey: ['unmapped', tenantId, periodId] });

      if (summary.validationStatus === 'Invalid') {
        setNotice({
          tone: 'bad',
          text: `Fajl „${summary.fileName}“ je uvezen (${summary.lineCount} konta), ali sadrži greške ravnoteže ili duplikate.`,
        });
      } else if (summary.validationStatus === 'Warnings') {
        setNotice({
          tone: 'warn',
          text: `Bruto bilans „${summary.fileName}“ je uravnotežen (${summary.lineCount} konta), uz ${summary.issues.length} upozorenja za provjeru.`,
        });
      } else {
        setNotice({
          tone: 'good',
          text: `✓ Bruto bilans „${summary.fileName}“ (${summary.lineCount} konta) je uspješno uvezen i potpuno uravnotežen.`,
        });
      }
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Uvoz fajla nije uspio.' });
    },
    onSettled: () => {
      if (fileInputRef.current) fileInputRef.current.value = '';
    },
  });

  const handleFileSelected = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file || !tenantId || !periodId) return;
    setNotice(null);
    uploadMutation.mutate(file);
  };

  const imp = tbQuery.data?.import;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Bruto bilans (Zaključni list)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Uvoz bruto bilansa iz XLSX, CSV ili XML fajlova sa automatskom provjerom ravnoteže, duplikata i nelogičnih salda.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Izbor perioda i uvoz fajla"
          description="Podržava kumulativni i mjesečni (periodični) bruto bilans sa ERP šablonom kolona."
          actions={
            canWrite ? (
              <Button variant="secondary" onClick={() => { setTplError(null); setTplModalOpen(true); }}>
                ERP šabloni kolona
              </Button>
            ) : undefined
          }
        />
        <div className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label="Firma" htmlFor="tb-tenant">
            <Select id="tb-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
              {tenantsQuery.data?.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.code} — {t.name}
                </option>
              ))}
            </Select>
          </Field>

          <Field label="Fiskalni period" htmlFor="tb-period">
            <Select id="tb-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
              {periodsQuery.data?.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.label} {p.status === 'Locked' ? '(Zaključan)' : ''}
                </option>
              ))}
            </Select>
          </Field>

          <Field label="ERP šablon uvoza" htmlFor="tb-template">
            <Select id="tb-template" value={templateId} onChange={(e) => setTemplateId(e.target.value)}>
              <option value="">Automatsko prepoznavanje zaglavlja</option>
              {templatesQuery.data?.map((tpl) => (
                <option key={tpl.id} value={tpl.id}>
                  {tpl.name} ({tpl.erpName})
                </option>
              ))}
            </Select>
          </Field>

          <Field label="Tip bruto bilansa" htmlFor="tb-mode">
            <Select
              id="tb-mode"
              value={importMode}
              onChange={(e) => setImportMode(e.target.value as 'Cumulative' | 'Periodic')}
            >
              <option value="Cumulative">Kumulativni</option>
              <option value="Periodic">Mjesečni (periodični)</option>
            </Select>
          </Field>

          {canWrite && (
            <div className="flex flex-wrap items-center gap-3 sm:col-span-2 lg:col-span-4">
              <input
                ref={fileInputRef}
                type="file"
                accept=".xlsx,.csv,.xml,.txt"
                onChange={handleFileSelected}
                disabled={!tenantId || !periodId || uploadMutation.isPending}
                className="hidden"
              />
              <Button
                variant="primary"
                disabled={!tenantId || !periodId || uploadMutation.isPending}
                onClick={() => fileInputRef.current?.click()}
              >
                {uploadMutation.isPending ? 'Uvozim i provjeravam…' : 'Uvezi XLSX / CSV / XML'}
              </Button>
              <span className="text-xs text-ink-faint">
                Kolone: Konto, Naziv konta, Početno stanje D/P, Promet perioda D/P, Zaključni saldo D/P.
              </span>
            </div>
          )}
        </div>
      </Card>

      {imp && (
        <Card>
          <CardHeader
            title={`Aktivni uvoz · ${imp.fileName}`}
            description={`Uvezeno: ${formatDateTime(imp.importedAt)} · Ukupno konta: ${imp.lineCount}`}
            actions={
              <Badge tone={imp.isBalanced ? (imp.validationStatus === 'Warnings' ? 'warn' : 'good') : 'bad'}>
                {imp.isBalanced
                  ? imp.validationStatus === 'Warnings'
                    ? '⚠ Uravnoteženo uz upozorenja'
                    : '✓ Uravnoteženo'
                  : '✕ Nije u ravnoteži'}
              </Badge>
            }
          />
          <div className="grid grid-cols-1 gap-3 border-b border-rule p-4 sm:grid-cols-3 text-sm">
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Početno stanje (D / P)</div>
              <div className="mt-1 font-semibold tabular">
                {formatDecimal(imp.totalOpenDebit)} / {formatDecimal(imp.totalOpenCredit)}
              </div>
            </div>
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Promet perioda (D / P)</div>
              <div className="mt-1 font-semibold tabular">
                {formatDecimal(imp.totalPeriodDebit)} / {formatDecimal(imp.totalPeriodCredit)}
              </div>
            </div>
            <div className="rounded border border-rule bg-ground p-3">
              <div className="text-xs text-ink-soft">Zaključni saldo (D / P)</div>
              <div className="mt-1 font-semibold tabular">
                {formatDecimal(imp.totalCloseDebit)} / {formatDecimal(imp.totalCloseCredit)}
              </div>
            </div>
          </div>

          {imp.issues.length > 0 && (
            <div className="space-y-2 border-b border-rule p-4">
              {imp.issues.map((issue, idx) => (
                <Notice key={`${issue.code}-${idx}`} tone={issue.severity === 'error' ? 'bad' : 'warn'}>
                  {issue.severity === 'error' ? '✕ ' : '⚠ '}
                  {issue.message}
                </Notice>
              ))}
            </div>
          )}
        </Card>
      )}

      <Card>
        <CardHeader title="Stavke bruto bilansa" />
        <Toolbar>
          <div className="flex flex-wrap items-end gap-3">
            <div className="w-56">
              <Field label="Prefiks konta" htmlFor="tb-prefix">
                <Input
                  id="tb-prefix"
                  value={accountPrefix}
                  onChange={(e) => setAccountPrefix(e.target.value)}
                  placeholder="npr. 20, 432, 60…"
                />
              </Field>
            </div>
            <div className="pb-2">
              <Checkbox
                label="Uključi konta sa saldom 0"
                checked={includeZero}
                onChange={(e) => setIncludeZero(e.target.checked)}
              />
            </div>
          </div>
        </Toolbar>

        {!periodId ? (
          <EmptyState
            title="Izaberite fiskalni period"
            description="Da biste vidjeli ili uvezli bruto bilans, prvo otvorite fiskalni period u meniju Upravljanje · Periodi."
          />
        ) : tbQuery.isLoading ? (
          <Spinner />
        ) : tbQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={tbQuery.error} onRetry={() => tbQuery.refetch()} />
          </div>
        ) : !tbQuery.data || !imp || tbQuery.data.lines.length === 0 ? (
          <EmptyState
            title="Bruto bilans još nije uvezen"
            description="Uvezite XLSX, CSV ili XML fajl iznad da biste započeli determinističku obradu izvještaja."
            action={
              canWrite ? (
                <Button variant="primary" onClick={() => fileInputRef.current?.click()}>
                  Uvezi bruto bilans
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Konto</Th>
                <Th>Naziv konta</Th>
                <Th numeric>Početno D</Th>
                <Th numeric>Početno P</Th>
                <Th numeric>Promet D</Th>
                <Th numeric>Promet P</Th>
                <Th numeric>Saldo D</Th>
                <Th numeric>Saldo P</Th>
              </tr>
            </thead>
            <tbody>
              {tbQuery.data.lines.map((l) => (
                <Tr key={l.id}>
                  <Td className="font-mono text-xs">{l.accountCode}</Td>
                  <Td>{l.accountName}</Td>
                  <Td numeric>{formatDecimal(l.openDebit)}</Td>
                  <Td numeric>{formatDecimal(l.openCredit)}</Td>
                  <Td numeric>{formatDecimal(l.periodDebit)}</Td>
                  <Td numeric>{formatDecimal(l.periodCredit)}</Td>
                  <Td numeric className="font-medium">{formatDecimal(l.closeDebit)}</Td>
                  <Td numeric className="font-medium">{formatDecimal(l.closeCredit)}</Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {/* Modal: Upravljanje ERP šablonima kolona */}
      <Modal
        open={tplModalOpen}
        wide
        title="ERP šabloni kolona za uvoz"
        description="Definišite nazive kolona jednom po ERP sistemu klijenta i koristite ih pri svakom narednom uvozu."
        onClose={() => setTplModalOpen(false)}
        footer={
          <Button variant="secondary" onClick={() => setTplModalOpen(false)}>
            Zatvori
          </Button>
        }
      >
        <div className="flex flex-col gap-4">
          {tplError && <Notice tone="bad">{tplError}</Notice>}

          {(templatesQuery.data?.length ?? 0) > 0 && (
            <Table>
              <thead>
                <Tr>
                  <Th>Naziv šablona</Th>
                  <Th>ERP</Th>
                  <Th>Opseg</Th>
                  <Th numeric>Akcija</Th>
                </Tr>
              </thead>
              <tbody>
                {(templatesQuery.data ?? []).map((tpl) => (
                  <Tr key={tpl.id}>
                    <Td className="font-medium">{tpl.name}</Td>
                    <Td>{tpl.erpName}</Td>
                    <Td>
                      <Badge tone={tpl.tenantId ? 'accent' : 'neutral'}>
                        {tpl.tenantId ? 'Klijent' : 'Sistemski'}
                      </Badge>
                    </Td>
                    <Td numeric>
                      {tpl.tenantId ? (
                        <Button variant="ghost" onClick={() => setDeleteTplTarget(tpl)}>
                          Obriši
                        </Button>
                      ) : (
                        <span className="text-xs text-ink-faint">—</span>
                      )}
                    </Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          )}

          <div className="border-t border-rule pt-3">
            <div className="mb-3 text-sm font-semibold text-ink">Novi ERP šablon za odabranu firmu</div>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Field label="Naziv šablona" required>
                <Input value={tplName} onChange={(e) => setTplName(e.target.value)} placeholder="npr. Pantheon bruto bilans" />
              </Field>
              <Field label="Naziv ERP sistema" required>
                <Input value={tplErp} onChange={(e) => setTplErp(e.target.value)} placeholder="npr. Pantheon / SAP / 5D" />
              </Field>
              <Field label="Kolona: Šifra konta">
                <Input value={tplColCode} onChange={(e) => setTplColCode(e.target.value)} />
              </Field>
              <Field label="Kolona: Naziv konta">
                <Input value={tplColName} onChange={(e) => setTplColName(e.target.value)} />
              </Field>
              <Field label="Kolona: Početno stanje D">
                <Input value={tplColOpenD} onChange={(e) => setTplColOpenD(e.target.value)} />
              </Field>
              <Field label="Kolona: Početno stanje P">
                <Input value={tplColOpenP} onChange={(e) => setTplColOpenP(e.target.value)} />
              </Field>
              <Field label="Kolona: Promet perioda D">
                <Input value={tplColPerD} onChange={(e) => setTplColPerD(e.target.value)} />
              </Field>
              <Field label="Kolona: Promet perioda P">
                <Input value={tplColPerP} onChange={(e) => setTplColPerP(e.target.value)} />
              </Field>
              <Field label="Kolona: Zaključni saldo D">
                <Input value={tplColCloseD} onChange={(e) => setTplColCloseD(e.target.value)} />
              </Field>
              <Field label="Kolona: Zaključni saldo P">
                <Input value={tplColCloseP} onChange={(e) => setTplColCloseP(e.target.value)} />
              </Field>
              <Field label="CSV separator">
                <Select value={tplDelimiter} onChange={(e) => setTplDelimiter(e.target.value)}>
                  <option value=";">Tačka-zarez (;)</option>
                  <option value=",">Zarez (,)</option>
                  <option value="\t">Tab</option>
                </Select>
              </Field>
              <Field label="Decimalni separator">
                <Select value={tplDecimalSep} onChange={(e) => setTplDecimalSep(e.target.value)}>
                  <option value=",">Zarez (1.234,56)</option>
                  <option value=".">Tačka (1234.56)</option>
                </Select>
              </Field>
            </div>
            <div className="mt-3 flex justify-end">
              <Button
                variant="primary"
                disabled={createTplMutation.isPending || tplName.trim().length < 2 || tplErp.trim().length < 2}
                onClick={() => createTplMutation.mutate()}
              >
                {createTplMutation.isPending ? 'Snimam…' : 'Sačuvaj šablon'}
              </Button>
            </div>
          </div>
        </div>
      </Modal>

      <ConfirmDialog
        open={Boolean(deleteTplTarget)}
        title="Obriši ERP šablon"
        message={deleteTplTarget ? `Da li ste sigurni da želite obrisati šablon „${deleteTplTarget.name}“?` : ''}
        confirmLabel="Obriši šablon"
        busy={deleteTplMutation.isPending}
        onCancel={() => setDeleteTplTarget(null)}
        onConfirm={() => { if (deleteTplTarget) deleteTplMutation.mutate(deleteTplTarget.id); }}
      />
    </>
  );
}
