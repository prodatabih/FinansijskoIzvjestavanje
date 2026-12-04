import { useQuery } from '@tanstack/react-query';
import { apiFetch, DrillDownResult } from '../lib/api';
import { formatDate, formatDecimal, formatEmpty } from '../lib/format';
import { Badge, Button, EmptyState, ErrorNotice, Modal, Spinner, Table, Td, Th, Tr } from './ui';

export interface DrillDownTarget {
  title: string;
  pnlCategory?: string;
  aopCode?: string;
  accountPrefixes?: string;
  month?: number | null;
  profitCenter?: string;
  costCenter?: string;
  projectCode?: string;
}

export function DrillDownModal({
  tenantId,
  periodId,
  currency,
  target,
  onClose,
}: {
  tenantId: string;
  periodId: string;
  currency: string;
  target: DrillDownTarget | null;
  onClose: () => void;
}) {
  const query = useQuery({
    queryKey: ['drilldown', tenantId, periodId, target],
    enabled: Boolean(tenantId && periodId && target),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId, limit: '200' });
      if (target?.pnlCategory) qs.set('pnlCategory', target.pnlCategory);
      if (target?.aopCode) qs.set('aopCode', target.aopCode);
      if (target?.accountPrefixes) qs.set('accountPrefixes', target.accountPrefixes);
      if (target?.month) qs.set('month', String(target.month));
      if (target?.profitCenter) qs.set('profitCenter', target.profitCenter);
      if (target?.costCenter) qs.set('costCenter', target.costCenter);
      if (target?.projectCode) qs.set('projectCode', target.projectCode);
      return apiFetch<DrillDownResult>(`/api/v1/controlling/drilldown?${qs.toString()}`);
    },
  });

  const data = query.data;

  return (
    <Modal
      open={Boolean(target)}
      onClose={onClose}
      title={target ? `Drill-down stavki — ${target.title}` : 'Drill-down stavki'}
      wide
      footer={<Button variant="secondary" onClick={onClose}>Zatvori</Button>}
    >
      {query.isLoading ? (
        <Spinner label="Učitavanje stavki glavne knjige…" />
      ) : query.isError ? (
        <ErrorNotice error={query.error} onRetry={() => query.refetch()} />
      ) : !data || data.entries.length === 0 ? (
        <EmptyState
          title={data?.hasLedgerData ? 'Nema knjiženja za ovu poziciju' : 'Glavna knjiga (kartice konta) još nije uvezena'}
          description={
            data?.hasLedgerData
              ? `Za konta (${data.accountPrefixes.join(', ') || 'sva'}) u periodu ${data.periodLabel} nema pojedinačnih stavki.`
              : 'Da biste otvarali pojedinačna knjiženja klikom na poziciju bilansa, uvezite glavnu knjigu na ekranu Kartice konta.'
          }
        />
      ) : (
        <div className="space-y-3">
          <div className="flex flex-wrap items-center justify-between gap-2 rounded border border-rule bg-ground px-3 py-2 text-xs">
            <div className="flex flex-wrap items-center gap-2">
              <Badge tone="neutral">{data.periodLabel}</Badge>
              <span className="text-ink-soft">{data.filterDescription}</span>
              <span className="font-mono text-ink-faint">({data.totalCount} stavki)</span>
            </div>
            <div className="flex flex-wrap items-center gap-3 tabular font-medium text-ink">
              <span>Duguje: {formatDecimal(data.totalDebit)} {currency}</span>
              <span>Potražuje: {formatDecimal(data.totalCredit)} {currency}</span>
            </div>
          </div>

          <div className="max-h-96 overflow-y-auto rounded border border-rule">
            <Table>
              <thead>
                <tr>
                  <Th>Datum</Th>
                  <Th>Konto</Th>
                  <Th>Nalog</Th>
                  <Th>Partner</Th>
                  <Th>Opis</Th>
                  <Th numeric>Duguje</Th>
                  <Th numeric>Potražuje</Th>
                </tr>
              </thead>
              <tbody>
                {data.entries.map((e) => (
                  <Tr key={e.id}>
                    <Td className="whitespace-nowrap tabular text-xs text-ink-soft">{formatDate(e.postingDate)}</Td>
                    <Td className="font-mono text-xs">{e.accountCode}</Td>
                    <Td className="font-mono text-xs text-ink-soft">{formatEmpty(e.documentNumber)}</Td>
                    <Td className="text-xs">{formatEmpty(e.partnerName)}</Td>
                    <Td className="max-w-xs truncate text-xs text-ink-soft">
                      <span title={e.description}>{formatEmpty(e.description)}</span>
                    </Td>
                    <Td numeric className="tabular text-xs">{formatDecimal(e.debit)}</Td>
                    <Td numeric className="tabular text-xs">{formatDecimal(e.credit)}</Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          </div>
        </div>
      )}
    </Modal>
  );
}
