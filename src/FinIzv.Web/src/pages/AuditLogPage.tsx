import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { apiFetch, AuditLogItem } from '../lib/api';
import { formatDateTime, formatEmpty } from '../lib/format';
import {
  Badge,
  Card,
  CardHeader,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

export function AuditLogPage() {
  const [entityType, setEntityType] = useState('');

  const query = useQuery({
    queryKey: ['audit-logs', entityType],
    queryFn: () => {
      const qs = new URLSearchParams();
      if (entityType.trim()) qs.set('entityType', entityType.trim());
      return apiFetch<AuditLogItem[]>(`/api/v1/audit?${qs.toString()}`);
    },
  });

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Revizijski log</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Nepromjenjivi trag svih značajnih izmjena u aplikaciji, uključujući obrazloženja i oznake zahtjeva.
        </p>
      </div>

      <Card>
        <CardHeader title="Zabilježene radnje" />
        <Toolbar>
          <div className="w-64">
            <Field label="Tip entiteta" htmlFor="audit-entity">
              <Input
                id="audit-entity"
                value={entityType}
                onChange={(e) => setEntityType(e.target.value)}
                placeholder="npr. Tenant, McpToken…"
              />
            </Field>
          </div>
        </Toolbar>

        {query.isLoading ? (
          <Spinner />
        ) : query.isError ? (
          <div className="p-4">
            <ErrorNotice error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : !query.data || query.data.length === 0 ? (
          <EmptyState
            title="Nema revizijskih zapisa"
            description="Još nije zabilježena nijedna radnja za zadati filter."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Vrijeme</Th>
                <Th>Korisnik</Th>
                <Th>Entitet</Th>
                <Th>Radnja</Th>
                <Th>Obrazloženje</Th>
                <Th>Oznaka zahtjeva</Th>
              </tr>
            </thead>
            <tbody>
              {query.data.map((a) => (
                <Tr key={a.id}>
                  <Td className="tabular text-xs text-ink-soft whitespace-nowrap">{formatDateTime(a.occurredAt)}</Td>
                  <Td>{formatEmpty(a.userEmail)}</Td>
                  <Td className="font-mono text-xs">{a.entityType}</Td>
                  <Td>
                    <Badge tone="neutral">{a.action}</Badge>
                  </Td>
                  <Td className="text-ink-soft">{formatEmpty(a.reason)}</Td>
                  <Td className="font-mono text-xs text-ink-faint">{formatEmpty(a.correlationId)}</Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>
    </>
  );
}
