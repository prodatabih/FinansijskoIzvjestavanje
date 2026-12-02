import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { apiFetch, McpCallItem } from '../lib/api';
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

export function McpCallsPage() {
  const [toolFilter, setToolFilter] = useState('');

  const query = useQuery({
    queryKey: ['mcp-calls', toolFilter],
    queryFn: () => {
      const qs = new URLSearchParams();
      if (toolFilter.trim()) qs.set('toolName', toolFilter.trim());
      return apiFetch<McpCallItem[]>(`/api/v1/mcp/calls?${qs.toString()}`);
    },
  });

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Log poziva iz chata</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Svaki poziv MCP alata bilježi se sa vremenom, korisnikom, tokenom, trajanjem i ishodom (čuva se 90 dana).
        </p>
      </div>

      <Card>
        <CardHeader title="Pozivi MCP alata" />
        <Toolbar>
          <div className="w-64">
            <Field label="Filter po alatu" htmlFor="mcp-calls-tool">
              <Input
                id="mcp-calls-tool"
                value={toolFilter}
                onChange={(e) => setToolFilter(e.target.value)}
                placeholder="npr. firme, ko_sam_ja…"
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
            title="Nema zabilježenih poziva"
            description="Još nije bilo poziva MCP alata koji odgovaraju ovom filteru."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Vrijeme</Th>
                <Th>Korisnik</Th>
                <Th>Token</Th>
                <Th>Alat</Th>
                <Th numeric>Trajanje (ms)</Th>
                <Th numeric>Redova</Th>
                <Th>Ishod</Th>
              </tr>
            </thead>
            <tbody>
              {query.data.map((c) => (
                <Tr key={c.id}>
                  <Td className="tabular text-xs text-ink-soft whitespace-nowrap">{formatDateTime(c.calledAt)}</Td>
                  <Td>{c.userEmail}</Td>
                  <Td className="text-xs text-ink-soft">{formatEmpty(c.tokenName)}</Td>
                  <Td className="font-mono text-xs">{c.toolName}</Td>
                  <Td numeric>{c.durationMs}</Td>
                  <Td numeric>{c.rowCount}</Td>
                  <Td>
                    <Badge tone={c.outcome === 'ok' ? 'good' : 'bad'}>
                      {c.outcome === 'ok' ? '✓ ok' : `✕ ${c.outcome}`}
                    </Badge>
                  </Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>
    </>
  );
}
