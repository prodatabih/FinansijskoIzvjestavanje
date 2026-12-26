import React, { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CurrentUser,
  EntitySizeCategory,
  Jurisdiction,
  TenantItem,
} from '../lib/api';
import { hasPermission, P } from '../lib/permissions';
import { formatDate } from '../lib/format';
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
  Textarea,
  Th,
  Toolbar,
  Tr,
} from '../components/ui';

const JURISDICTION_LABELS: Record<Jurisdiction, string> = {
  FBiH: 'FBiH (FIA)',
  RS: 'RS (APIF)',
  BrckoDistrikt: 'Brčko distrikt',
};

const SIZE_LABELS: Record<EntitySizeCategory, string> = {
  Micro: 'Mikro',
  Small: 'Malo',
  Medium: 'Srednje',
  Large: 'Veliko',
};

interface TenantFormState {
  code: string;
  name: string;
  taxIdJib: string;
  jurisdiction: Jurisdiction;
  sizeCategory: EntitySizeCategory;
  isVatPayer: boolean;
  currency: string;
  isVip: boolean;
  isActive: boolean;
  internalNotes: string;
}

const EMPTY_FORM: TenantFormState = {
  code: '',
  name: '',
  taxIdJib: '',
  jurisdiction: 'FBiH',
  sizeCategory: 'Small',
  isVatPayer: true,
  currency: 'BAM',
  isVip: false,
  isActive: true,
  internalNotes: '',
};

export function TenantsPage({ user }: { user: CurrentUser }) {
  const queryClient = useQueryClient();
  const isAllAdmin = hasPermission(user.permissions, P.TenantsAllWrite);
  const canWrite = isAllAdmin || hasPermission(user.permissions, P.TenantsAssignedWrite);
  const maxTenantsAllowed = user.maxTenantsAllowed ?? 1;

  const [search, setSearch] = useState('');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<TenantItem | null>(null);
  const [form, setForm] = useState<TenantFormState>(EMPTY_FORM);
  const [formError, setFormError] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<TenantItem | null>(null);

  const tenantsQuery = useQuery({
    queryKey: ['tenants', search, includeInactive],
    queryFn: () => {
      const qs = new URLSearchParams();
      if (search.trim()) qs.set('search', search.trim());
      if (includeInactive) qs.set('includeInactive', 'true');
      return apiFetch<TenantItem[]>(`/api/v1/tenants?${qs.toString()}`);
    },
  });

  const saveMutation = useMutation({
    mutationFn: async (state: TenantFormState) => {
      if (editing) {
        return apiFetch<TenantItem>(`/api/v1/tenants/${editing.id}`, {
          method: 'PUT',
          body: JSON.stringify({
            name: state.name,
            taxIdJib: state.taxIdJib,
            jurisdiction: state.jurisdiction,
            sizeCategory: state.sizeCategory,
            isVatPayer: state.isVatPayer,
            currency: state.currency,
            isVip: state.isVip,
            isActive: state.isActive,
            internalNotes: state.internalNotes || null,
          }),
        });
      }
      return apiFetch<TenantItem>('/api/v1/tenants', {
        method: 'POST',
        body: JSON.stringify({
          code: state.code,
          name: state.name,
          taxIdJib: state.taxIdJib,
          jurisdiction: state.jurisdiction,
          sizeCategory: state.sizeCategory,
          isVatPayer: state.isVatPayer,
          currency: state.currency,
          isVip: state.isVip,
          internalNotes: state.internalNotes || null,
        }),
      });
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['tenants'] });
      setModalOpen(false);
      setNotice({
        tone: 'good',
        text: editing
          ? `Firma „${saved.name}“ je uspješno izmijenjena.`
          : `Firma „${saved.name}“ (${saved.code}) je uspješno dodana.`,
      });
    },
    onError: (err) => {
      setFormError(err instanceof ApiError ? err.message : 'Snimanje firme nije uspjelo.');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/tenants/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['tenants'] });
      setNotice({ tone: 'good', text: `Firma „${deleteTarget?.name}“ je obrisana.` });
      setDeleteTarget(null);
    },
    onError: (err) => {
      setNotice({
        tone: 'bad',
        text: err instanceof ApiError ? err.message : 'Brisanje firme nije uspjelo.',
      });
      setDeleteTarget(null);
    },
  });

  const openCreate = () => {
    setEditing(null);
    setForm(EMPTY_FORM);
    setFormError(null);
    setModalOpen(true);
  };

  const openEdit = (t: TenantItem) => {
    setEditing(t);
    setForm({
      code: t.code,
      name: t.name,
      taxIdJib: t.taxIdJib,
      jurisdiction: t.jurisdiction,
      sizeCategory: t.sizeCategory,
      isVatPayer: t.isVatPayer,
      currency: t.currency,
      isVip: t.isVip,
      isActive: t.isActive,
      internalNotes: t.internalNotes ?? '',
    });
    setFormError(null);
    setModalOpen(true);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
    saveMutation.mutate(form);
  };

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Registar firmi</h1>
        <p className="mt-0.5 text-sm text-ink-soft">
          Klijenti računovodstvenog servisa sa definisanim kontnim okvirom (FBiH / RS / Brčko), veličinom i VIP paketom.
        </p>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Klijenti"
          description={
            isAllAdmin
              ? 'Svaki klijent je izolovan na nivou baze podataka (RLS) i dozvoljenog opsega korisnika.'
              : `Možete uređivati podatke svojih firmi (limit za otvaranje novih firmi: ${tenantsQuery.data?.length ?? 0} / ${maxTenantsAllowed}).`
          }
          actions={
            canWrite && (isAllAdmin || (tenantsQuery.data?.length ?? 0) < maxTenantsAllowed) ? (
              <Button variant="primary" onClick={openCreate}>
                Dodaj firmu
              </Button>
            ) : !isAllAdmin && canWrite ? (
              <Badge tone="neutral">Limit firmi: {tenantsQuery.data?.length ?? 0} / {maxTenantsAllowed}</Badge>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="flex flex-wrap items-end gap-3">
            <div className="w-64">
              <Field label="Pretraga" htmlFor="tenants-search">
                <Input
                  id="tenants-search"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  placeholder="Naziv, šifra ili JIB…"
                />
              </Field>
            </div>
            <div className="pb-2">
              <Checkbox
                label="Prikaži neaktivne"
                checked={includeInactive}
                onChange={(e) => setIncludeInactive(e.target.checked)}
              />
            </div>
          </div>
        </Toolbar>

        {tenantsQuery.isLoading ? (
          <Spinner />
        ) : tenantsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={tenantsQuery.error} onRetry={() => tenantsQuery.refetch()} />
          </div>
        ) : !tenantsQuery.data || tenantsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema pronađenih firmi"
            description={
              search
                ? 'Nijedna firma ne odgovara unesenom filteru pretrage.'
                : 'Još nema unesenih klijenata u vašem opsegu pristupa.'
            }
            action={
              search ? (
                <Button variant="secondary" onClick={() => setSearch('')}>
                  Očisti pretragu
                </Button>
              ) : canWrite && (isAllAdmin || maxTenantsAllowed > 0) ? (
                <Button variant="primary" onClick={openCreate}>
                  Dodaj prvu firmu
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Šifra</Th>
                <Th>Naziv firme</Th>
                <Th>JIB</Th>
                <Th>Entitet</Th>
                <Th>Veličina</Th>
                <Th>Paket / Status</Th>
                <Th>Dodano</Th>
                {canWrite && <Th numeric>Radnje</Th>}
              </tr>
            </thead>
            <tbody>
              {tenantsQuery.data.map((t) => (
                <Tr key={t.id}>
                  <Td className="font-mono text-xs">{t.code}</Td>
                  <Td className="font-medium">{t.name}</Td>
                  <Td className="font-mono text-xs tabular">{t.taxIdJib}</Td>
                  <Td>{JURISDICTION_LABELS[t.jurisdiction]}</Td>
                  <Td>{SIZE_LABELS[t.sizeCategory]}</Td>
                  <Td>
                    <div className="flex flex-wrap gap-1">
                      {t.isVip && <Badge tone="accent">VIP</Badge>}
                      {t.isVatPayer && <Badge tone="neutral">PDV</Badge>}
                      <Badge tone={t.isActive ? 'good' : 'bad'}>
                        {t.isActive ? '✓ Aktivna' : '✕ Neaktivna'}
                      </Badge>
                    </div>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDate(t.createdAt)}</Td>
                  {canWrite && (
                    <Td numeric>
                      <div className="inline-flex gap-1">
                        <Button variant="ghost" onClick={() => openEdit(t)}>
                          Uredi
                        </Button>
                        {isAllAdmin && (
                          <Button variant="ghost" onClick={() => setDeleteTarget(t)}>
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
        wide
        title={editing ? `Uredi firmu · ${editing.code}` : 'Nova firma'}
        description="Unesite matične podatke klijenta i izaberite važeći zakonski okvir."
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={saveMutation.isPending}>
              Odustani
            </Button>
            <Button type="submit" form="tenant-form" variant="primary" disabled={saveMutation.isPending}>
              {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        {formError && (
          <Notice tone="bad" className="mb-3">
            {formError}
          </Notice>
        )}

        <form id="tenant-form" onSubmit={handleSubmit} className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Šifra firme" htmlFor="tf-code" required hint="Jedinstvena oznaka (npr. TRG-01).">
            <Input
              id="tf-code"
              value={form.code}
              disabled={Boolean(editing)}
              onChange={(e) => setForm((f) => ({ ...f, code: e.target.value }))}
              required
            />
          </Field>

          <Field label="JIB" htmlFor="tf-jib" required hint="8 do 16 cifara bez razmaka.">
            <Input
              id="tf-jib"
              value={form.taxIdJib}
              onChange={(e) => setForm((f) => ({ ...f, taxIdJib: e.target.value }))}
              required
            />
          </Field>

          <Field label="Naziv firme" htmlFor="tf-name" required className="sm:col-span-2">
            <Input
              id="tf-name"
              value={form.name}
              onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
              required
            />
          </Field>

          <Field label="Jurisdikcija / kontni okvir" htmlFor="tf-jur" required>
            <Select
              id="tf-jur"
              value={form.jurisdiction}
              onChange={(e) => setForm((f) => ({ ...f, jurisdiction: e.target.value as Jurisdiction }))}
            >
              <option value="FBiH">FBiH (FIA)</option>
              <option value="RS">Republika Srpska (APIF)</option>
              <option value="BrckoDistrikt">Brčko distrikt</option>
            </Select>
          </Field>

          <Field label="Veličina pravnog lica" htmlFor="tf-size" required>
            <Select
              id="tf-size"
              value={form.sizeCategory}
              onChange={(e) => setForm((f) => ({ ...f, sizeCategory: e.target.value as EntitySizeCategory }))}
            >
              <option value="Micro">Mikro</option>
              <option value="Small">Malo</option>
              <option value="Medium">Srednje</option>
              <option value="Large">Veliko</option>
            </Select>
          </Field>

          <Field label="Referentna valuta" htmlFor="tf-curr" required hint="Troslovna ISO oznaka (npr. BAM).">
            <Input
              id="tf-curr"
              maxLength={3}
              value={form.currency}
              onChange={(e) => setForm((f) => ({ ...f, currency: e.target.value.toUpperCase() }))}
              required
            />
          </Field>

          <div className="flex flex-col justify-center gap-2 pt-2">
            <Checkbox
              label="PDV obveznik"
              checked={form.isVatPayer}
              onChange={(e) => setForm((f) => ({ ...f, isVatPayer: e.target.checked }))}
            />
            <Checkbox
              label="VIP klijent (mjesečni menadžerski izvještaji)"
              checked={form.isVip}
              onChange={(e) => setForm((f) => ({ ...f, isVip: e.target.checked }))}
            />
            {editing && (
              <Checkbox
                label="Firma je aktivna"
                checked={form.isActive}
                onChange={(e) => setForm((f) => ({ ...f, isActive: e.target.checked }))}
              />
            )}
          </div>

          <Field
            label="Interne napomene servisa"
            htmlFor="tf-notes"
            hint="Ove napomene su označene sa [NotForChat] i nikada se ne šalju eksternim AI klijentima."
            className="sm:col-span-2"
          >
            <Textarea
              id="tf-notes"
              rows={2}
              value={form.internalNotes}
              onChange={(e) => setForm((f) => ({ ...f, internalNotes: e.target.value }))}
            />
          </Field>
        </form>
      </Modal>

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        title="Brisanje firme"
        message={`Firma „${deleteTarget?.name}“ (${deleteTarget?.code}) trajno se briše iz registra sa svim povezanim pristupima. Ovo se ne može vratiti.`}
        confirmLabel="Obriši firmu"
        busy={deleteMutation.isPending}
        onCancel={() => setDeleteTarget(null)}
        onConfirm={() => deleteTarget && deleteMutation.mutate(deleteTarget.id)}
      />
    </>
  );
}
