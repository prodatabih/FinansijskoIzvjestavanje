import React, { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AgingSummary,
  ApiError,
  apiFetch,
  CurrentUser,
  fileToBase64,
  FiscalPeriodItem,
  LedgerEntryItem,
  LedgerImportSummary,
  TenantItem,
  TopPartner,
} from '../lib/api';
import { hasAnyPermission, P } from '../lib/permissions';
import { formatDate, formatDecimal, formatEmpty } from '../lib/format';
import { DateInput } from '../components/DateInput';
import {
  Button,
  Card,
  CardHeader,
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

export function LedgerPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const canWrite = hasAnyPermission(user.permissions, [P.ImportsAssignedWrite, P.ImportsAllWrite]);
  const fileRef = useRef<HTMLInputElement>(null);

  const [tenantId, setTenantId] = useState('');
  const [periodId, setPeriodId] = useState('');
  const [tab, setTab] = useState<'entries' | 'aging' | 'partners'>('entries');
  const [accountCode, setAccountCode] = useState('');
  const [partner, setPartner] = useState('');
  const [dateFrom, setDateFrom] = useState<string | null>(null);
  const [dateTo, setDateTo] = useState<string | null>(null);
  const [agingSide, setAgingSide] = useState<'Receivables' | 'Payables'>('Receivables');
  const [partnerSide, setPartnerSide] = useState<'Customers' | 'Suppliers'>('Customers');
  const [pendingFile, setPendingFile] = useState<File | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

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
      if (!periodsQuery.data.some((p) => p.id === periodId)) setPeriodId(periodsQuery.data[0].id);
    } else {
      setPeriodId('');
    }
  }, [periodsQuery.data, periodId]);

  const entriesQuery = useQuery({
    queryKey: ['ledger-entries', tenantId, periodId, accountCode, partner, dateFrom, dateTo],
    enabled: Boolean(tenantId && periodId && tab === 'entries'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (accountCode.trim()) qs.set('accountCode', accountCode.trim());
      if (partner.trim()) qs.set('partner', partner.trim());
      if (dateFrom) qs.set('dateFrom', dateFrom);
      if (dateTo) qs.set('dateTo', dateTo);
      return apiFetch<LedgerEntryItem[]>(`/api/v1/ledger?${qs.toString()}`);
    },
  });

  const agingQuery = useQuery({
    queryKey: ['ledger-aging', tenantId, periodId, agingSide],
    enabled: Boolean(tenantId && periodId && tab === 'aging'),
    queryFn: () =>
      apiFetch<AgingSummary>(`/api/v1/ledger/aging?tenantId=${tenantId}&fiscalPeriodId=${periodId}&side=${agingSide}`),
  });

  const partnersQuery = useQuery({
    queryKey: ['ledger-partners', tenantId, periodId, partnerSide],
    enabled: Boolean(tenantId && periodId && tab === 'partners'),
    queryFn: () =>
      apiFetch<TopPartner[]>(`/api/v1/ledger/top-partners?tenantId=${tenantId}&fiscalPeriodId=${periodId}&side=${partnerSide}`),
  });

  const uploadMutation = useMutation({
    mutationFn: async ({ file, includesOpeningBalance }: { file: File; includesOpeningBalance: boolean }) => {
      const fileContentBase64 = await fileToBase64(file);
      return apiFetch<LedgerImportSummary>('/api/v1/ledger/upload-base64', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: periodId,
          fileName: file.name,
          fileContentBase64,
          replaceExisting: true,
          includesOpeningBalance,
        }),
      });
    },
    onSuccess: (sum) => {
      setPendingFile(null);
      qc.invalidateQueries({ queryKey: ['ledger-entries'] });
      qc.invalidateQueries({ queryKey: ['ledger-aging'] });
      qc.invalidateQueries({ queryKey: ['ledger-partners'] });
      qc.invalidateQueries({ queryKey: ['periods'] });
      qc.invalidateQueries({ queryKey: ['trial-balance'] });
      qc.invalidateQueries({ queryKey: ['monthly-overview'] });
      qc.invalidateQueries({ queryKey: ['exec-kpis'] });
      qc.invalidateQueries({ queryKey: ['ctrl-pnl'] });
      qc.invalidateQueries({ queryKey: ['ctrl-wc'] });

      const tbNote =
        sum.generatedTrialBalancesCount && sum.generatedTrialBalancesCount > 0
          ? ` Automatski generisani bruto bilansi za ${sum.generatedTrialBalancesCount} perioda (${(sum.generatedTrialBalancePeriods ?? []).join(', ')}).`
          : '';
      setNotice({
        tone: 'good',
        text: `✓ Uvezeno ${sum.importedCount} knjiženja (${sum.distinctAccounts} konta, ${sum.distinctPartners} partnera) iz fajla „${sum.fileName}“.${tbNote}`,
      });
    },
    onError: (err) => {
      setPendingFile(null);
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Uvoz kartice nije uspio.' });
    },
    onSettled: () => {
      if (fileRef.current) fileRef.current.value = '';
    },
  });

  const handleFile = (e: React.ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0];
    if (!f || !tenantId || !periodId) return;
    setNotice(null);
    setPendingFile(f);
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Glavna knjiga i analitičke kartice konta</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Uvoz prometa glavne knjige ili pojedinačnih kartica konta za starosnu strukturu (aging), Top 10 partnera, direktni Cash Flow, Kontroling i opciono automatsko generisanje bruto bilansa.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Izbor perioda i uvoz glavne knjige / kartice"
          actions={
            canWrite && tenantId && periodId ? (
              <>
                <input ref={fileRef} type="file" accept=".xlsx,.csv,.txt" onChange={handleFile} className="hidden" />
                <Button variant="primary" disabled={uploadMutation.isPending} onClick={() => fileRef.current?.click()}>
                  {uploadMutation.isPending ? 'Uvozim…' : 'Uvezi XLSX / CSV'}
                </Button>
              </>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-3">
            <Field label="Firma" htmlFor="lg-tenant">
              <Select id="lg-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)}>
                {tenantsQuery.data?.map((t) => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name}</option>
                ))}
              </Select>
            </Field>
            <Field label="Period" htmlFor="lg-period">
              <Select id="lg-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>
            <Field label="Prikaz" htmlFor="lg-tab">
              <Select id="lg-tab" value={tab} onChange={(e) => setTab(e.target.value as 'entries' | 'aging' | 'partners')}>
                <option value="entries">Knjiženja (kartica)</option>
                <option value="aging">Starosna struktura (Aging)</option>
                <option value="partners">Top 10 partnera</option>
              </Select>
            </Field>
          </div>
        </Toolbar>

        {tab === 'entries' && (
          <>
            <Toolbar>
              <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
                <Field label="Konto / prefiks" htmlFor="lg-acc">
                  <Input id="lg-acc" value={accountCode} onChange={(e) => setAccountCode(e.target.value)} placeholder="npr. 2110, 432" />
                </Field>
                <Field label="Partner" htmlFor="lg-partner">
                  <Input id="lg-partner" value={partner} onChange={(e) => setPartner(e.target.value)} placeholder="Naziv partnera…" />
                </Field>
                <Field label="Datum od" htmlFor="lg-from">
                  <DateInput id="lg-from" value={dateFrom} onChange={setDateFrom} />
                </Field>
                <Field label="Datum do" htmlFor="lg-to">
                  <DateInput id="lg-to" value={dateTo} onChange={setDateTo} />
                </Field>
              </div>
            </Toolbar>

            {entriesQuery.isLoading ? (
              <Spinner />
            ) : entriesQuery.isError ? (
              <div className="p-4"><ErrorNotice error={entriesQuery.error} onRetry={() => entriesQuery.refetch()} /></div>
            ) : !entriesQuery.data || entriesQuery.data.length === 0 ? (
              <EmptyState
                title="Nema knjiženja za odabrani filter"
                description="Uvezite XLSX ili CSV karticu konta ili proširite filter pretrage."
              />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Konto</Th>
                    <Th>Datum</Th>
                    <Th>Valuta</Th>
                    <Th>Nalog</Th>
                    <Th>Partner</Th>
                    <Th>Opis</Th>
                    <Th numeric>Duguje</Th>
                    <Th numeric>Potražuje</Th>
                  </tr>
                </thead>
                <tbody>
                  {entriesQuery.data.map((e) => (
                    <Tr key={e.id}>
                      <Td className="font-mono text-xs">{e.accountCode}</Td>
                      <Td className="tabular text-xs whitespace-nowrap">{formatDate(e.postingDate)}</Td>
                      <Td className="tabular text-xs whitespace-nowrap text-ink-soft">{formatDate(e.dueDate)}</Td>
                      <Td className="font-mono text-xs">{formatEmpty(e.documentNumber)}</Td>
                      <Td className="font-medium">{formatEmpty(e.partnerName)}</Td>
                      <Td className="text-ink-soft">{formatEmpty(e.description)}</Td>
                      <Td numeric>{formatDecimal(e.debit)}</Td>
                      <Td numeric>{formatDecimal(e.credit)}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === 'aging' && (
          <>
            <Toolbar>
              <div className="w-60">
                <Field label="Vrsta" htmlFor="lg-aging-side">
                  <Select id="lg-aging-side" value={agingSide} onChange={(e) => setAgingSide(e.target.value as 'Receivables' | 'Payables')}>
                    <option value="Receivables">Potraživanja od kupaca</option>
                    <option value="Payables">Obaveze prema dobavljačima</option>
                  </Select>
                </Field>
              </div>
            </Toolbar>
            {agingQuery.isLoading ? (
              <Spinner />
            ) : agingQuery.isError ? (
              <div className="p-4"><ErrorNotice error={agingQuery.error} onRetry={() => agingQuery.refetch()} /></div>
            ) : !agingQuery.data || agingQuery.data.partners.length === 0 ? (
              <EmptyState title="Nema otvorenih stavki" description="Uvezite analitičke kartice kupaca ili dobavljača za obračun starosne strukture." />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Partner</Th>
                    <Th numeric>0–30 dana</Th>
                    <Th numeric>31–60 dana</Th>
                    <Th numeric>61–90 dana</Th>
                    <Th numeric>90+ dana</Th>
                    <Th numeric>Ukupno otvoreno</Th>
                  </tr>
                </thead>
                <tbody>
                  {agingQuery.data.partners.map((p) => (
                    <Tr key={p.partnerName}>
                      <Td className="font-medium">{p.partnerName}</Td>
                      <Td numeric>{formatDecimal(p.bucket0To30)}</Td>
                      <Td numeric>{formatDecimal(p.bucket31To60)}</Td>
                      <Td numeric>{formatDecimal(p.bucket61To90)}</Td>
                      <Td numeric className={p.bucketOver90 > 0 ? 'font-semibold text-bad' : ''}>{formatDecimal(p.bucketOver90)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(p.totalOpen)}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === 'partners' && (
          <>
            <Toolbar>
              <div className="w-60">
                <Field label="Strana" htmlFor="lg-partner-side">
                  <Select id="lg-partner-side" value={partnerSide} onChange={(e) => setPartnerSide(e.target.value as 'Customers' | 'Suppliers')}>
                    <option value="Customers">Top 10 kupaca</option>
                    <option value="Suppliers">Top 10 dobavljača</option>
                  </Select>
                </Field>
              </div>
            </Toolbar>
            {partnersQuery.isLoading ? (
              <Spinner />
            ) : !partnersQuery.data || partnersQuery.data.length === 0 ? (
              <EmptyState title="Nema podataka o partnerima" description="Uvezite kartice konta sa kolonom Partner." />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Partner</Th>
                    <Th numeric>Duguje</Th>
                    <Th numeric>Potražuje</Th>
                    <Th numeric>Saldo</Th>
                    <Th numeric>Transakcija</Th>
                  </tr>
                </thead>
                <tbody>
                  {partnersQuery.data.map((p) => (
                    <Tr key={p.partnerName}>
                      <Td className="font-medium">{p.partnerName}</Td>
                      <Td numeric>{formatDecimal(p.totalDebit)}</Td>
                      <Td numeric>{formatDecimal(p.totalCredit)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(p.netBalance)}</Td>
                      <Td numeric>{p.transactionCount}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}
      </Card>

      <Modal
        open={Boolean(pendingFile)}
        title="Da li glavna knjiga uključuje početno stanje?"
        onClose={() => {
          if (!uploadMutation.isPending) {
            setPendingFile(null);
            if (fileRef.current) fileRef.current.value = '';
          }
        }}
        footer={
          <div className="flex flex-wrap justify-end gap-2">
            <Button
              variant="secondary"
              disabled={uploadMutation.isPending}
              onClick={() => {
                if (pendingFile) uploadMutation.mutate({ file: pendingFile, includesOpeningBalance: false });
              }}
            >
              {uploadMutation.isPending ? 'Uvozim…' : 'Ne — samo promet glavne knjige'}
            </Button>
            <Button
              variant="primary"
              disabled={uploadMutation.isPending}
              onClick={() => {
                if (pendingFile) uploadMutation.mutate({ file: pendingFile, includesOpeningBalance: true });
              }}
            >
              {uploadMutation.isPending ? 'Uvozim i generišem bilanse…' : 'Da — generiši i bruto bilanse'}
            </Button>
          </div>
        }
      >
        <div className="space-y-2 text-sm text-ink">
          <p>
            Odabrani fajl: <span className="font-mono text-xs font-semibold">{pendingFile?.name}</span>
          </p>
          <p className="text-ink-soft">
            Ako fajl sadrži kompletnu glavnu knjigu <strong>sa početnim stanjem</strong>, aplikacija će automatski otvoriti mjesečne i godišnji period i generisati bruto bilanse — tako da odmah rade Bilans stanja, Bilans uspjeha, Cash Flow, Executive KPI i Board Pack bez zasebnog uvoza bilansa.
          </p>
          <p className="text-xs text-ink-faint">
            Ako fajl sadrži samo tekući promet ili pojedinačnu karticu bez početnog stanja, izaberite „Ne“ pa bruto bilanse uvozite posebno po periodima.
          </p>
        </div>
      </Modal>
    </>
  );
}
