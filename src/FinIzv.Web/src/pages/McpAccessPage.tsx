import React, { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  AvailableMcpTool,
  CreatedMcpToken,
  McpTokenItem,
} from '../lib/api';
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
  Notice,
  Spinner,
  Table,
  Td,
  Th,
  Tr,
} from '../components/ui';

function CopyBlock({ label, value }: { label: string; value: string }) {
  const [copied, setCopied] = useState(false);

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(value);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      // fallback ako clipboard API nije dostupan
    }
  };

  return (
    <div className="space-y-1">
      <div className="flex items-center justify-between gap-2">
        <span className="text-xs font-semibold text-ink-soft">{label}</span>
        <Button variant="secondary" onClick={handleCopy} className="px-2 py-1 text-xs">
          {copied ? '✓ Kopirano' : 'Kopiraj'}
        </Button>
      </div>
      <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink whitespace-pre-wrap break-all">
        {value}
      </pre>
    </div>
  );
}

export function McpAccessPage() {
  const queryClient = useQueryClient();
  const [name, setName] = useState('');
  const [createdToken, setCreatedToken] = useState<CreatedMcpToken | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [revokeTarget, setRevokeTarget] = useState<McpTokenItem | null>(null);

  const tokensQuery = useQuery({
    queryKey: ['mcp-tokens'],
    queryFn: () => apiFetch<McpTokenItem[]>('/api/v1/mcp/tokens'),
  });

  const toolsQuery = useQuery({
    queryKey: ['mcp-tools'],
    queryFn: () => apiFetch<AvailableMcpTool[]>('/api/v1/mcp/tools'),
  });

  const createMutation = useMutation({
    mutationFn: (tokenName: string) =>
      apiFetch<CreatedMcpToken>('/api/v1/mcp/tokens', {
        method: 'POST',
        body: JSON.stringify({ name: tokenName }),
      }),
    onSuccess: (created) => {
      setCreatedToken(created);
      setName('');
      setFormError(null);
      queryClient.invalidateQueries({ queryKey: ['mcp-tokens'] });
    },
    onError: (err) => {
      setFormError(err instanceof ApiError ? err.message : 'Kreiranje tokena nije uspjelo.');
    },
  });

  const revokeMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/mcp/tokens/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['mcp-tokens'] });
      setNotice({ tone: 'good', text: `Token „${revokeTarget?.name}“ je odmah opozvan.` });
      setRevokeTarget(null);
    },
    onError: (err) => {
      setNotice({
        tone: 'bad',
        text: err instanceof ApiError ? err.message : 'Opoziv tokena nije uspio.',
      });
      setRevokeTarget(null);
    },
  });

  const handleCreate = (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
    createMutation.mutate(name);
  };

  const origin = window.location.origin;
  const claudeCodeCmd = createdToken
    ? `claude mcp add --scope user --transport http finizv ${origin}/mcp --header "Authorization: Bearer ${createdToken.plaintextToken}"`
    : '';
  const claudeDesktopJson = createdToken
    ? JSON.stringify(
        {
          mcpServers: {
            finizv: {
              command: 'npx',
              args: ['-y', 'mcp-remote', `${origin}/mcp`, '--header', 'Authorization:${FINIZV_AUTH}'],
              env: {
                FINIZV_AUTH: `Bearer ${createdToken.plaintextToken}`,
              },
            },
          },
        },
        null,
        2
      )
    : '';

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Pristup iz chata (MCP)</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Povežite Claude ili drugi MCP klijent na podatke ove aplikacije koristeći lični token.
        </p>
      </div>

      <Notice tone="accent" title="Kako funkcioniše pristup iz chata">
        Chat ima <strong>tačno vaša prava</strong> iz aplikacije (ni manje ni više). Prije svake radnje koja
        upisuje, mijenja ili briše podatke, chat mora prikazati izmjenu i tražiti vašu izričitu potvrdu. Imajte
        u vidu da sadržaj razgovora odlazi u eksterni AI servis (npr. Claude), pa polja označena kao interna
        nikada ne napuštaju server.
      </Notice>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      {/* Novi token */}
      <Card>
        <CardHeader
          title="Novi lični token"
          description="Za svaki računar ili program napravite poseban token. Token važi 90 dana (najviše 10 aktivnih)."
        />
        <div className="space-y-4 p-4">
          {formError && <Notice tone="bad">{formError}</Notice>}

          <form onSubmit={handleCreate} className="flex flex-wrap items-end gap-3">
            <div className="min-w-64 flex-1">
              <Field
                label="Gdje se koristi"
                htmlFor="mcp-token-name"
                required
                hint="Npr. „Laptop, Claude Desktop“ ili „Kancelarija, Claude Code“."
              >
                <Input
                  id="mcp-token-name"
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder="Laptop, Claude Desktop"
                  required
                />
              </Field>
            </div>
            <div className="pb-5">
              <Button type="submit" variant="primary" disabled={createMutation.isPending}>
                {createMutation.isPending ? 'Pravim…' : 'Napravi token'}
              </Button>
            </div>
          </form>

          {createdToken && (
            <div className="space-y-3 rounded border border-good bg-good-wash p-4">
              <div className="text-sm font-semibold text-good">
                ✓ Token „{createdToken.name}“ je napravljen — sačuvajte ga odmah, jer se prikazuje samo jednom.
              </div>
              <CopyBlock label="Lični token" value={createdToken.plaintextToken} />
              <CopyBlock label="Claude Code (terminal)" value={claudeCodeCmd} />
              <CopyBlock label="Claude Desktop (claude_desktop_config.json)" value={claudeDesktopJson} />
            </div>
          )}
        </div>
      </Card>

      {/* Moji tokeni */}
      <Card>
        <CardHeader title="Moji tokeni" description="Opoziv tokena važi odmah od sljedećeg poziva." />
        {tokensQuery.isLoading ? (
          <Spinner />
        ) : tokensQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={tokensQuery.error} onRetry={() => tokensQuery.refetch()} />
          </div>
        ) : !tokensQuery.data || tokensQuery.data.length === 0 ? (
          <EmptyState
            title="Nemate aktivnih tokena"
            description="Napravite prvi lični token iznad kako biste povezali svoj AI klijent na MCP server."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Naziv</Th>
                <Th>Oznaka</Th>
                <Th>Napravljen</Th>
                <Th>Važi do</Th>
                <Th>Zadnja upotreba</Th>
                <Th>Stanje</Th>
                <Th numeric>Radnja</Th>
              </tr>
            </thead>
            <tbody>
              {tokensQuery.data.map((tok) => (
                <Tr key={tok.id}>
                  <Td className="font-medium">{tok.name}</Td>
                  <Td className="font-mono text-xs">{tok.tokenPrefix}…</Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(tok.createdAt)}</Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(tok.expiresAt)}</Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(tok.lastUsedAt)}</Td>
                  <Td>
                    <Badge
                      tone={
                        tok.status === 'aktivan'
                          ? 'good'
                          : tok.status === 'istekao'
                            ? 'warn'
                            : 'bad'
                      }
                    >
                      {tok.status === 'aktivan'
                        ? '✓ aktivan'
                        : tok.status === 'istekao'
                          ? '⚠ istekao'
                          : '✕ opozvan'}
                    </Badge>
                  </Td>
                  <Td numeric>
                    {tok.status === 'aktivan' && (
                      <Button variant="ghost" onClick={() => setRevokeTarget(tok)}>
                        Opozovi
                      </Button>
                    )}
                  </Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {/* Šta chat može za vas */}
      <Card>
        <CardHeader
          title="Šta chat može za vas"
          description="Popis alata server računa istom provjerom prava kao MCP tools/list."
        />
        {toolsQuery.isLoading ? (
          <Spinner />
        ) : toolsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={toolsQuery.error} onRetry={() => toolsQuery.refetch()} />
          </div>
        ) : !toolsQuery.data || toolsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema dostupnih alata"
            description="Trenutno nemate dodijeljenih permisija za MCP alate."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Alat</Th>
                <Th>Vrsta</Th>
                <Th>Opis</Th>
              </tr>
            </thead>
            <tbody>
              {toolsQuery.data.map((tool) => (
                <Tr key={tool.name}>
                  <Td className="whitespace-nowrap">
                    <div className="font-medium text-ink">{tool.title}</div>
                    <div className="font-mono text-xs text-ink-faint">{tool.name}</div>
                  </Td>
                  <Td className="whitespace-nowrap">
                    {tool.readOnly ? (
                      <Badge tone="neutral">čita</Badge>
                    ) : tool.destructive ? (
                      <Badge tone="bad">upisuje · briše</Badge>
                    ) : (
                      <Badge tone="warn">upisuje</Badge>
                    )}
                  </Td>
                  <Td className="text-ink-soft">{tool.description}</Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <ConfirmDialog
        open={Boolean(revokeTarget)}
        title="Opoziv tokena"
        message={`Token „${revokeTarget?.name}“ odmah prestaje važiti. Klijent koji ga koristi izgubit će pristup i morat će dobiti novi token.`}
        confirmLabel="Opozovi token"
        busy={revokeMutation.isPending}
        onCancel={() => setRevokeTarget(null)}
        onConfirm={() => revokeTarget && revokeMutation.mutate(revokeTarget.id)}
      />
    </>
  );
}
