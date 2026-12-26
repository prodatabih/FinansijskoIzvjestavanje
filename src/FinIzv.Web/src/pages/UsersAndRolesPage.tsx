import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AdminRoleItem,
  AdminUserItem,
  ApiError,
  apiFetch,
  CurrentUser,
  TenantItem,
  UserPermissionOverrideItem,
} from '../lib/api';
import { formatDateTime } from '../lib/format';
import { hasPermission, P } from '../lib/permissions';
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
  Tr,
} from '../components/ui';

const GROUP_LABELS: Record<string, string> = {
  tenants: 'Firme (klijenti)',
  periods: 'Fiskalni periodi',
  imports: 'Bruto bilans i kartice',
  policies: 'Poslovne politike',
  schemas: 'AOP šeme',
  mappings: 'Mapiranje konta',
  reports: 'Izvještaji i izvoz',
  analytics: 'Ad-hoc analitika',
  mcp: 'Pristup iz chata (MCP)',
  users: 'Korisnici',
  roles: 'Uloge i permisije',
  audit: 'Revizijski log',
};

interface EditableTenantAccess {
  tenantId: string;
  accessLevel: 'Full' | 'ReadOnly';
  allowedFiscalYear: string;
}

export function UsersAndRolesPage({ user }: { user: CurrentUser }) {
  const queryClient = useQueryClient();
  const canManageUsers = hasPermission(user.permissions, P.UsersAllManage);
  const canManageRoles = hasPermission(user.permissions, P.RolesAllManage);

  const [activeTab, setActiveTab] = useState<'users' | 'roles'>(canManageUsers ? 'users' : 'roles');

  // ─── Modali za korisnike ────────────────────────────────────────────────────────────────
  const [createUserOpen, setCreateUserOpen] = useState(false);
  const [newEmail, setNewEmail] = useState('');
  const [newFullName, setNewFullName] = useState('');
  const [newTempPassword, setNewTempPassword] = useState('');
  const [newMaxTenants, setNewMaxTenants] = useState(1);
  const [newUserRoles, setNewUserRoles] = useState<string[]>([]);
  const [newUserAccesses, setNewUserAccesses] = useState<EditableTenantAccess[]>([]);
  const [userFormError, setUserFormError] = useState<string | null>(null);

  const [editUser, setEditUser] = useState<AdminUserItem | null>(null);
  const [editFullName, setEditFullName] = useState('');
  const [editIsActive, setEditIsActive] = useState(true);
  const [editMaxTenants, setEditMaxTenants] = useState(1);
  const [editRoles, setEditRoles] = useState<string[]>([]);
  const [editAccesses, setEditAccesses] = useState<EditableTenantAccess[]>([]);
  const [editOverrides, setEditOverrides] = useState<UserPermissionOverrideItem[]>([]);
  const [overridePermToAdd, setOverridePermToAdd] = useState('');
  const [overrideGrantToAdd, setOverrideGrantToAdd] = useState<'grant' | 'revoke'>('grant');

  // ─── Modali za uloge ────────────────────────────────────────────────────────────────────
  const [createRoleOpen, setCreateRoleOpen] = useState(false);
  const [roleName, setRoleName] = useState('');
  const [roleDesc, setRoleDesc] = useState('');
  const [rolePerms, setRolePerms] = useState<string[]>([]);
  const [roleFormError, setRoleFormError] = useState<string | null>(null);

  const [editRole, setEditRole] = useState<AdminRoleItem | null>(null);
  const [editRoleDesc, setEditRoleDesc] = useState('');
  const [editRolePerms, setEditRolePerms] = useState<string[]>([]);
  const [deleteRoleTarget, setDeleteRoleTarget] = useState<AdminRoleItem | null>(null);

  // ─── Upiti ──────────────────────────────────────────────────────────────────────────────
  const usersQuery = useQuery<AdminUserItem[]>({
    queryKey: ['admin-users'],
    queryFn: () => apiFetch<AdminUserItem[]>('/api/v1/admin/users'),
    enabled: canManageUsers,
  });

  const rolesQuery = useQuery<AdminRoleItem[]>({
    queryKey: ['admin-roles'],
    queryFn: () => apiFetch<AdminRoleItem[]>('/api/v1/admin/roles'),
    enabled: canManageRoles || canManageUsers,
  });

  const permsQuery = useQuery<string[]>({
    queryKey: ['admin-permissions'],
    queryFn: () => apiFetch<string[]>('/api/v1/admin/permissions'),
    enabled: canManageRoles || canManageUsers,
  });

  const tenantsQuery = useQuery<TenantItem[]>({
    queryKey: ['tenants'],
    queryFn: () => apiFetch<TenantItem[]>('/api/v1/tenants'),
    enabled: canManageUsers,
  });

  const allPermissions = permsQuery.data ?? [];
  const roles = rolesQuery.data ?? [];
  const tenants = tenantsQuery.data ?? [];

  const groupedPermissions = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const perm of allPermissions) {
      const prefix = perm.split('.')[0] ?? 'ostalo';
      const arr = map.get(prefix) ?? [];
      arr.push(perm);
      map.set(prefix, arr);
    }
    return Array.from(map.entries());
  }, [allPermissions]);

  // ─── Mutacije za korisnike ──────────────────────────────────────────────────────────────
  const createUserMutation = useMutation({
    mutationFn: () =>
      apiFetch<AdminUserItem>('/api/v1/admin/users', {
        method: 'POST',
        body: JSON.stringify({
          email: newEmail.trim(),
          fullName: newFullName.trim(),
          temporaryPassword: newTempPassword,
          maxTenantsAllowed: newMaxTenants,
          roles: newUserRoles,
          tenantAccesses: newUserAccesses
            .filter((a) => a.tenantId)
            .map((a) => ({
              tenantId: a.tenantId,
              accessLevel: a.accessLevel,
              allowedFiscalYear: a.allowedFiscalYear.trim() ? Number(a.allowedFiscalYear.trim()) : null,
            })),
        }),
      }),
    onSuccess: () => {
      setCreateUserOpen(false);
      setUserFormError(null);
      queryClient.invalidateQueries({ queryKey: ['admin-users'] });
      queryClient.invalidateQueries({ queryKey: ['admin-roles'] });
    },
    onError: (err) => setUserFormError(err instanceof ApiError ? err.message : 'Kreiranje korisnika nije uspjelo.'),
  });

  const updateUserMutation = useMutation({
    mutationFn: () => {
      if (!editUser) throw new Error('Korisnik nije odabran.');
      return apiFetch<AdminUserItem>(`/api/v1/admin/users/${editUser.id}/access`, {
        method: 'PUT',
        body: JSON.stringify({
          fullName: editFullName.trim(),
          isActive: editIsActive,
          maxTenantsAllowed: editMaxTenants,
          roles: editRoles,
          tenantAccesses: editAccesses
            .filter((a) => a.tenantId)
            .map((a) => ({
              tenantId: a.tenantId,
              accessLevel: a.accessLevel,
              allowedFiscalYear: a.allowedFiscalYear.trim() ? Number(a.allowedFiscalYear.trim()) : null,
            })),
          permissionOverrides: editOverrides,
        }),
      });
    },
    onSuccess: () => {
      setEditUser(null);
      setUserFormError(null);
      queryClient.invalidateQueries({ queryKey: ['admin-users'] });
      queryClient.invalidateQueries({ queryKey: ['admin-roles'] });
    },
    onError: (err) => setUserFormError(err instanceof ApiError ? err.message : 'Ažuriranje pristupa nije uspjelo.'),
  });

  // ─── Mutacije za uloge ──────────────────────────────────────────────────────────────────
  const createRoleMutation = useMutation({
    mutationFn: () =>
      apiFetch<AdminRoleItem>('/api/v1/admin/roles', {
        method: 'POST',
        body: JSON.stringify({
          name: roleName.trim(),
          description: roleDesc.trim(),
          permissions: rolePerms,
        }),
      }),
    onSuccess: () => {
      setCreateRoleOpen(false);
      setRoleFormError(null);
      queryClient.invalidateQueries({ queryKey: ['admin-roles'] });
    },
    onError: (err) => setRoleFormError(err instanceof ApiError ? err.message : 'Kreiranje uloge nije uspjelo.'),
  });

  const updateRoleMutation = useMutation({
    mutationFn: () => {
      if (!editRole) throw new Error('Uloga nije odabrana.');
      return apiFetch<AdminRoleItem>(`/api/v1/admin/roles/${editRole.id}/permissions`, {
        method: 'PUT',
        body: JSON.stringify({
          description: editRoleDesc.trim(),
          permissions: editRolePerms,
        }),
      });
    },
    onSuccess: () => {
      setEditRole(null);
      setRoleFormError(null);
      queryClient.invalidateQueries({ queryKey: ['admin-roles'] });
    },
    onError: (err) => setRoleFormError(err instanceof ApiError ? err.message : 'Izmjena permisija nije uspjela.'),
  });

  const deleteRoleMutation = useMutation({
    mutationFn: (id: string) => apiFetch(`/api/v1/admin/roles/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      setDeleteRoleTarget(null);
      queryClient.invalidateQueries({ queryKey: ['admin-roles'] });
    },
  });

  function openEditUserModal(target: AdminUserItem) {
    setEditUser(target);
    setEditFullName(target.fullName);
    setEditIsActive(target.isActive);
    setEditMaxTenants(target.maxTenantsAllowed ?? 1);
    setEditRoles([...target.roles]);
    setEditAccesses(
      target.tenantAccesses.map((a) => ({
        tenantId: a.tenantId,
        accessLevel: a.accessLevel,
        allowedFiscalYear: a.allowedFiscalYear ? String(a.allowedFiscalYear) : '',
      }))
    );
    setEditOverrides([...target.permissionOverrides]);
    setOverridePermToAdd(allPermissions[0] ?? '');
    setUserFormError(null);
  }

  function openEditRoleModal(target: AdminRoleItem) {
    setEditRole(target);
    setEditRoleDesc(target.description);
    setEditRolePerms([...target.permissions]);
    setRoleFormError(null);
  }

  function toggleString(list: string[], value: string): string[] {
    return list.includes(value) ? list.filter((x) => x !== value) : [...list, value];
  }

  return (
    <div className="flex flex-col gap-4">
      {/* Navigacija karticama */}
      <div className="flex items-center gap-2">
        {canManageUsers && (
          <Button
            variant={activeTab === 'users' ? 'primary' : 'secondary'}
            onClick={() => setActiveTab('users')}
          >
            Korisnici ({usersQuery.data?.length ?? 0})
          </Button>
        )}
        {canManageRoles && (
          <Button
            variant={activeTab === 'roles' ? 'primary' : 'secondary'}
            onClick={() => setActiveTab('roles')}
          >
            Uloge i permisije ({roles.length})
          </Button>
        )}
      </div>

      {/* TAB 1: KORISNICI */}
      {activeTab === 'users' && canManageUsers && (
        <Card>
          <CardHeader
            title="Korisnici i dodjela pristupa firmama"
            description="Upravljajte korisničkim nalozima, dodijeljenim ulogama, izuzecima permisija i pristupom po firmama (uključujući ograničenje fiskalne godine za eksterne revizore)."
            actions={
              <Button
                variant="primary"
                onClick={() => {
                  setNewEmail('');
                  setNewFullName('');
                  setNewTempPassword('');
                  setNewUserRoles([]);
                  setNewUserAccesses([]);
                  setUserFormError(null);
                  setCreateUserOpen(true);
                }}
              >
                Dodaj korisnika
              </Button>
            }
          />

          {usersQuery.isLoading ? (
            <Spinner label="Učitavanje korisnika…" />
          ) : usersQuery.isError ? (
            <div className="p-4">
              <ErrorNotice error={usersQuery.error} onRetry={() => usersQuery.refetch()} />
            </div>
          ) : (usersQuery.data?.length ?? 0) === 0 ? (
            <EmptyState
              title="Nema korisnika"
              description="Dodajte prvog korisnika računovodstvenog servisa ili klijenta."
            />
          ) : (
            <Table>
              <thead>
                <Tr>
                  <Th>Korisnik</Th>
                  <Th>Status</Th>
                  <Th>Uloge</Th>
                  <Th>Dodijeljene firme</Th>
                  <Th>Kreirano</Th>
                  <Th numeric>Akcije</Th>
                </Tr>
              </thead>
              <tbody>
                {(usersQuery.data ?? []).map((u) => (
                  <Tr key={u.id}>
                    <Td>
                      <div className="font-medium text-ink">{u.fullName}</div>
                      <div className="text-xs text-ink-soft">{u.email}</div>
                    </Td>
                    <Td>
                      <div className="flex flex-wrap gap-1">
                        <Badge tone={u.isActive ? 'good' : 'bad'}>
                          {u.isActive ? 'Aktivan' : 'Deaktiviran'}
                        </Badge>
                        {u.mustChangePassword && <Badge tone="warn">Čeka promjenu lozinke</Badge>}
                      </div>
                    </Td>
                    <Td>
                      <div className="flex flex-wrap gap-1">
                        {u.roles.length > 0 ? (
                          u.roles.map((r) => (
                            <Badge key={r} tone="accent">
                              {r}
                            </Badge>
                          ))
                        ) : (
                          <span className="text-xs text-ink-faint">Bez uloge</span>
                        )}
                        {u.permissionOverrides.length > 0 && (
                          <Badge tone="warn">+{u.permissionOverrides.length} izuzetaka</Badge>
                        )}
                      </div>
                    </Td>
                    <Td>
                      <div className="flex flex-wrap gap-1">
                        <Badge tone="neutral">Limit: {u.maxTenantsAllowed ?? 1}</Badge>
                        {u.tenantAccesses.length > 0 ? (
                          u.tenantAccesses.map((a) => (
                            <Badge key={a.tenantId} tone="neutral">
                              {a.tenantCode} ({a.accessLevel === 'ReadOnly' ? 'Čitanje' : 'Puni'}
                              {a.allowedFiscalYear ? ` · ${a.allowedFiscalYear}` : ''})
                            </Badge>
                          ))
                        ) : (
                          <span className="text-xs text-ink-faint">—</span>
                        )}
                      </div>
                    </Td>
                    <Td className="whitespace-nowrap text-xs text-ink-soft">
                      {formatDateTime(u.createdAt)}
                    </Td>
                    <Td numeric>
                      <Button variant="secondary" onClick={() => openEditUserModal(u)}>
                        Uredi pristup
                      </Button>
                    </Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          )}
        </Card>
      )}

      {/* TAB 2: ULOGE I PERMISIJE */}
      {activeTab === 'roles' && canManageRoles && (
        <Card>
          <CardHeader
            title="Dinamičke uloge i matrica permisija"
            description="Svaka uloga je konfigurabilan skup permisija. Možete mijenjati permisije postojećih uloga ili kreirati vlastite uloge."
            actions={
              <Button
                variant="primary"
                onClick={() => {
                  setRoleName('');
                  setRoleDesc('');
                  setRolePerms([]);
                  setRoleFormError(null);
                  setCreateRoleOpen(true);
                }}
              >
                Nova uloga
              </Button>
            }
          />

          {rolesQuery.isLoading ? (
            <Spinner label="Učitavanje uloga…" />
          ) : rolesQuery.isError ? (
            <div className="p-4">
              <ErrorNotice error={rolesQuery.error} onRetry={() => rolesQuery.refetch()} />
            </div>
          ) : roles.length === 0 ? (
            <EmptyState
              title="Nema definisanih uloga"
              description="Kreirajte prvu ulogu i dodijelite joj permisije."
            />
          ) : (
            <Table>
              <thead>
                <Tr>
                  <Th>Naziv uloge</Th>
                  <Th>Tip</Th>
                  <Th numeric>Korisnika</Th>
                  <Th numeric>Permisija</Th>
                  <Th numeric>Akcije</Th>
                </Tr>
              </thead>
              <tbody>
                {roles.map((r) => (
                  <Tr key={r.id}>
                    <Td>
                      <div className="font-medium text-ink">{r.name}</div>
                      {r.description && <div className="text-xs text-ink-soft">{r.description}</div>}
                    </Td>
                    <Td>
                      <Badge tone={r.isSystem ? 'accent' : 'neutral'}>
                        {r.isSystem ? 'Sistemska' : 'Prilagođena'}
                      </Badge>
                    </Td>
                    <Td numeric>{r.userCount}</Td>
                    <Td numeric>{r.permissions.length}</Td>
                    <Td numeric>
                      <div className="inline-flex items-center gap-2">
                        <Button variant="secondary" onClick={() => openEditRoleModal(r)}>
                          Matrica permisija
                        </Button>
                        {!r.isSystem && (
                          <Button
                            variant="ghost"
                            disabled={r.userCount > 0}
                            onClick={() => setDeleteRoleTarget(r)}
                          >
                            Obriši
                          </Button>
                        )}
                      </div>
                    </Td>
                  </Tr>
                ))}
              </tbody>
            </Table>
          )}
        </Card>
      )}

      {/* MODAL: DODAJ KORISNIKA */}
      <Modal
        open={createUserOpen}
        wide
        title="Dodaj novog korisnika"
        description="Korisnik će prilikom prve prijave biti obavezan da promijeni inicijalnu lozinku."
        onClose={() => setCreateUserOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setCreateUserOpen(false)} disabled={createUserMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              disabled={
                createUserMutation.isPending ||
                !newEmail.includes('@') ||
                newFullName.trim().length < 2 ||
                newTempPassword.length < 8
              }
              onClick={() => createUserMutation.mutate()}
            >
              {createUserMutation.isPending ? 'Kreiram…' : 'Kreiraj korisnika'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          {userFormError && <Notice tone="bad">{userFormError}</Notice>}
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Ime i prezime" required>
              <Input value={newFullName} onChange={(e) => setNewFullName(e.target.value)} />
            </Field>
            <Field label="Email adresa" required>
              <Input type="email" value={newEmail} onChange={(e) => setNewEmail(e.target.value)} />
            </Field>
          </div>
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field
              label="Inicijalna lozinka"
              required
              hint="Najmanje 8 znakova (veliko slovo, malo slovo i broj)."
            >
              <Input
                type="password"
                value={newTempPassword}
                onChange={(e) => setNewTempPassword(e.target.value)}
              />
            </Field>
            <Field
              label="Maks. broj firmi koje može otvoriti"
              hint="Podrazumijevano 1 za samostalne korisnike."
            >
              <Input
                type="number"
                min={0}
                max={1000}
                value={newMaxTenants}
                onChange={(e) => setNewMaxTenants(Number(e.target.value))}
              />
            </Field>
          </div>

          <div>
            <div className="mb-2 text-sm font-semibold text-ink">Uloge</div>
            <div className="flex flex-wrap gap-3">
              {roles.map((r) => (
                <Checkbox
                  key={r.id}
                  label={r.name}
                  checked={newUserRoles.includes(r.name)}
                  onChange={() => setNewUserRoles((prev) => toggleString(prev, r.name))}
                />
              ))}
            </div>
          </div>

          <TenantAccessEditor
            tenants={tenants}
            accesses={newUserAccesses}
            onChange={setNewUserAccesses}
          />
        </div>
      </Modal>

      {/* MODAL: UREDI PRISTUP KORISNIKA */}
      <Modal
        open={Boolean(editUser)}
        wide
        title={editUser ? `Uredi pristup — ${editUser.fullName}` : 'Uredi pristup'}
        description={editUser?.email}
        onClose={() => setEditUser(null)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setEditUser(null)} disabled={updateUserMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              disabled={updateUserMutation.isPending || editFullName.trim().length < 2}
              onClick={() => updateUserMutation.mutate()}
            >
              {updateUserMutation.isPending ? 'Snimam…' : 'Sačuvaj izmjene'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          {userFormError && <Notice tone="bad">{userFormError}</Notice>}
          <div className="grid grid-cols-1 items-end gap-3 sm:grid-cols-3">
            <Field label="Ime i prezime" required>
              <Input value={editFullName} onChange={(e) => setEditFullName(e.target.value)} />
            </Field>
            <Field label="Maks. broj firmi">
              <Input
                type="number"
                min={0}
                max={1000}
                value={editMaxTenants}
                onChange={(e) => setEditMaxTenants(Number(e.target.value))}
              />
            </Field>
            <div className="pb-2">
              <Checkbox
                label="Korisnički nalog je aktivan"
                checked={editIsActive}
                onChange={(e) => setEditIsActive(e.target.checked)}
              />
            </div>
          </div>

          <div>
            <div className="mb-2 text-sm font-semibold text-ink">Uloge</div>
            <div className="flex flex-wrap gap-3">
              {roles.map((r) => (
                <Checkbox
                  key={r.id}
                  label={r.name}
                  checked={editRoles.includes(r.name)}
                  onChange={() => setEditRoles((prev) => toggleString(prev, r.name))}
                />
              ))}
            </div>
          </div>

          <TenantAccessEditor
            tenants={tenants}
            accesses={editAccesses}
            onChange={setEditAccesses}
          />

          {/* Pojedinačni Grant / Revoke izuzeci permisija */}
          <div className="border-t border-rule pt-3">
            <div className="mb-2 text-sm font-semibold text-ink">
              Pojedinačni izuzeci permisija (Grant / Revoke)
            </div>
            <div className="mb-2 flex flex-wrap items-end gap-2">
              <div className="min-w-52 flex-1">
                <Select
                  value={overridePermToAdd}
                  onChange={(e) => setOverridePermToAdd(e.target.value)}
                >
                  {allPermissions.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </Select>
              </div>
              <Select
                className="w-36"
                value={overrideGrantToAdd}
                onChange={(e) => setOverrideGrantToAdd(e.target.value as 'grant' | 'revoke')}
              >
                <option value="grant">Dodijeli (Grant)</option>
                <option value="revoke">Oduzmi (Revoke)</option>
              </Select>
              <Button
                variant="secondary"
                disabled={!overridePermToAdd}
                onClick={() => {
                  if (!overridePermToAdd) return;
                  setEditOverrides((prev) => [
                    ...prev.filter((x) => x.permission !== overridePermToAdd),
                    { permission: overridePermToAdd, isGrant: overrideGrantToAdd === 'grant' },
                  ]);
                }}
              >
                Dodaj izuzetak
              </Button>
            </div>
            {editOverrides.length > 0 && (
              <div className="flex flex-wrap gap-1.5">
                {editOverrides.map((ov) => (
                  <span
                    key={ov.permission}
                    className="inline-flex items-center gap-1 rounded border border-rule bg-surface-2 px-2 py-0.5 text-xs"
                  >
                    <Badge tone={ov.isGrant ? 'good' : 'bad'}>
                      {ov.isGrant ? 'Grant' : 'Revoke'}
                    </Badge>
                    <span className="font-mono text-ink">{ov.permission}</span>
                    <button
                      type="button"
                      onClick={() =>
                        setEditOverrides((prev) => prev.filter((x) => x.permission !== ov.permission))
                      }
                      className="ml-1 text-ink-faint hover:text-bad cursor-pointer"
                      aria-label={`Ukloni ${ov.permission}`}
                    >
                      ✕
                    </button>
                  </span>
                ))}
              </div>
            )}
          </div>
        </div>
      </Modal>

      {/* MODAL: NOVA ULOGA */}
      <Modal
        open={createRoleOpen}
        wide
        title="Kreiraj novu dinamičku ulogu"
        onClose={() => setCreateRoleOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setCreateRoleOpen(false)} disabled={createRoleMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              disabled={createRoleMutation.isPending || roleName.trim().length < 2}
              onClick={() => createRoleMutation.mutate()}
            >
              {createRoleMutation.isPending ? 'Kreiram…' : 'Kreiraj ulogu'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-3">
          {roleFormError && <Notice tone="bad">{roleFormError}</Notice>}
          <Field label="Naziv uloge" required>
            <Input value={roleName} onChange={(e) => setRoleName(e.target.value)} placeholder="npr. Finansijski kontrolor" />
          </Field>
          <Field label="Opis uloge">
            <Textarea rows={2} value={roleDesc} onChange={(e) => setRoleDesc(e.target.value)} />
          </Field>
          <PermissionMatrix
            groupedPermissions={groupedPermissions}
            selected={rolePerms}
            onToggle={(p) => setRolePerms((prev) => toggleString(prev, p))}
          />
        </div>
      </Modal>

      {/* MODAL: UREDI PERMISIJE ULOGE */}
      <Modal
        open={Boolean(editRole)}
        wide
        title={editRole ? `Permisije uloge — ${editRole.name}` : 'Permisije uloge'}
        onClose={() => setEditRole(null)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setEditRole(null)} disabled={updateRoleMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              disabled={updateRoleMutation.isPending}
              onClick={() => updateRoleMutation.mutate()}
            >
              {updateRoleMutation.isPending ? 'Snimam…' : 'Sačuvaj permisije'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-3">
          {roleFormError && <Notice tone="bad">{roleFormError}</Notice>}
          <Field label="Opis uloge">
            <Textarea rows={2} value={editRoleDesc} onChange={(e) => setEditRoleDesc(e.target.value)} />
          </Field>
          <PermissionMatrix
            groupedPermissions={groupedPermissions}
            selected={editRolePerms}
            onToggle={(p) => setEditRolePerms((prev) => toggleString(prev, p))}
          />
        </div>
      </Modal>

      {/* CONFIRM: BRISANJE ULOGE */}
      <ConfirmDialog
        open={Boolean(deleteRoleTarget)}
        title="Obriši prilagođenu ulogu"
        message={
          deleteRoleTarget
            ? `Da li ste sigurni da želite obrisati ulogu „${deleteRoleTarget.name}“?`
            : ''
        }
        confirmLabel="Obriši ulogu"
        busy={deleteRoleMutation.isPending}
        onCancel={() => setDeleteRoleTarget(null)}
        onConfirm={() => {
          if (deleteRoleTarget) deleteRoleMutation.mutate(deleteRoleTarget.id);
        }}
      />
    </div>
  );
}

function PermissionMatrix({
  groupedPermissions,
  selected,
  onToggle,
}: {
  groupedPermissions: [string, string[]][];
  selected: string[];
  onToggle: (permission: string) => void;
}) {
  return (
    <div className="flex flex-col gap-3">
      <div className="text-sm font-semibold text-ink">
        Matrica permisija ({selected.length} odabrano)
      </div>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        {groupedPermissions.map(([group, perms]) => (
          <div key={group} className="rounded border border-rule bg-surface-2 p-3">
            <div className="mb-2 text-xs font-semibold uppercase tracking-wider text-ink-faint">
              {GROUP_LABELS[group] ?? group}
            </div>
            <div className="flex flex-col gap-1.5">
              {perms.map((p) => (
                <Checkbox
                  key={p}
                  label={p}
                  checked={selected.includes(p)}
                  onChange={() => onToggle(p)}
                />
              ))}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

function TenantAccessEditor({
  tenants,
  accesses,
  onChange,
}: {
  tenants: TenantItem[];
  accesses: EditableTenantAccess[];
  onChange: (next: EditableTenantAccess[]) => void;
}) {
  const assignedIds = new Set(accesses.map((a) => a.tenantId));
  const availableTenants = tenants.filter((t) => !assignedIds.has(t.id));

  return (
    <div className="border-t border-rule pt-3">
      <div className="mb-2 flex items-center justify-between gap-2">
        <div className="text-sm font-semibold text-ink">Pristup firmama (klijentima)</div>
        {availableTenants.length > 0 && (
          <Button
            variant="secondary"
            onClick={() =>
              onChange([
                ...accesses,
                { tenantId: availableTenants[0].id, accessLevel: 'Full', allowedFiscalYear: '' },
              ])
            }
          >
            Dodaj firmu
          </Button>
        )}
      </div>

      {accesses.length === 0 ? (
        <p className="text-xs text-ink-faint">
          Korisnik nema eksplicitno dodijeljenih firmi (korisnici sa globalnim pravima vide sve firme).
        </p>
      ) : (
        <div className="flex flex-col gap-2">
          {accesses.map((row, idx) => (
            <div
              key={`${row.tenantId}-${idx}`}
              className="grid grid-cols-1 items-center gap-2 rounded border border-rule bg-surface-2 p-2 sm:grid-cols-12"
            >
              <div className="sm:col-span-5">
                <Select
                  value={row.tenantId}
                  onChange={(e) => {
                    const next = [...accesses];
                    next[idx] = { ...row, tenantId: e.target.value };
                    onChange(next);
                  }}
                >
                  {tenants.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.code} — {t.name}
                    </option>
                  ))}
                </Select>
              </div>
              <div className="sm:col-span-3">
                <Select
                  value={row.accessLevel}
                  onChange={(e) => {
                    const next = [...accesses];
                    next[idx] = { ...row, accessLevel: e.target.value as 'Full' | 'ReadOnly' };
                    onChange(next);
                  }}
                >
                  <option value="Full">Puni pristup</option>
                  <option value="ReadOnly">Samo čitanje</option>
                </Select>
              </div>
              <div className="sm:col-span-3">
                <Input
                  value={row.allowedFiscalYear}
                  placeholder="Godina (npr. 2025)"
                  inputMode="numeric"
                  onChange={(e) => {
                    const next = [...accesses];
                    next[idx] = { ...row, allowedFiscalYear: e.target.value };
                    onChange(next);
                  }}
                />
              </div>
              <div className="flex justify-end sm:col-span-1">
                <Button
                  variant="ghost"
                  aria-label="Ukloni firmu"
                  onClick={() => onChange(accesses.filter((_, i) => i !== idx))}
                >
                  ✕
                </Button>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
