import React, { useState } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { CurrentUser } from '../lib/api';
import { hasAnyPermission, P, Permission } from '../lib/permissions';
import { ThemeChoice, useTheme } from '../lib/theme';
import { Button } from './ui';

export interface NavItemDef {
  group: string;
  label: string;
  path: string;
  anyOf?: readonly Permission[];
  alwaysVisible?: boolean;
  hiddenWith?: readonly Permission[];
  devOnly?: boolean;
}

export const NAV_ITEMS: NavItemDef[] = [
  {
    group: 'Izvještaji',
    label: 'Mjesečni pregled',
    path: '/mjesecni-pregled',
    anyOf: [P.ReportsAssignedRead],
  },
  {
    group: 'Izvještaji',
    label: 'Godišnji izvještaji',
    path: '/izvjestaji',
    anyOf: [P.ReportsAssignedRead],
  },
  {
    group: 'Izvještaji',
    label: 'Pitaj podatke',
    path: '/pitaj-podatke',
    anyOf: [P.AnalyticsAssignedQuery],
  },
  {
    group: 'Kontroling',
    label: 'Upravljački P&L i CCC',
    path: '/kontroling',
    anyOf: [P.ControllingAssignedRead],
  },
  {
    group: 'Kontroling',
    label: 'Budžet, Forecast i Šta-ako',
    path: '/budzet-forecast',
    anyOf: [P.ControllingAssignedRead],
  },
  {
    group: 'Kontroling',
    label: 'Profitni centri',
    path: '/profitni-centri',
    anyOf: [P.ControllingAssignedRead],
  },
  {
    group: 'Podaci',
    label: 'Bruto bilans',
    path: '/bruto-bilans',
    anyOf: [P.ImportsAssignedRead, P.ImportsAllRead],
  },
  {
    group: 'Podaci',
    label: 'Kartice konta',
    path: '/kartice',
    anyOf: [P.ImportsAssignedRead, P.ImportsAllRead],
  },
  {
    group: 'Podaci',
    label: 'Mapiranje konta',
    path: '/mapiranje',
    anyOf: [P.MappingsAssignedRead],
  },
  {
    group: 'Podaci',
    label: 'Poslovna politika',
    path: '/politika',
    anyOf: [P.PoliciesAssignedRead],
  },
  {
    group: 'Upravljanje',
    label: 'Firme',
    path: '/firme',
    anyOf: [P.TenantsAssignedRead, P.TenantsAllRead],
  },
  {
    group: 'Upravljanje',
    label: 'Periodi',
    path: '/periodi',
    anyOf: [P.PeriodsAssignedRead],
  },
  {
    group: 'Administracija',
    label: 'Korisnici i uloge',
    path: '/korisnici',
    anyOf: [P.UsersAllManage, P.RolesAllManage],
  },
  {
    group: 'Administracija',
    label: 'Revizijski log',
    path: '/revizija',
    anyOf: [P.AuditAllRead],
  },
  {
    group: 'Administracija',
    label: 'Log poziva iz chata',
    path: '/mcp-log',
    anyOf: [P.AuditAllRead],
  },
  {
    group: 'Nalog',
    label: 'Pristup iz chata',
    path: '/pristup-iz-chata',
    anyOf: [P.McpUse],
  },
  {
    group: 'Nalog',
    label: 'Uputstvo za rad',
    path: '/uputstvo',
    alwaysVisible: true,
  },
  {
    group: 'Nalog',
    label: 'Promjena lozinke',
    path: '/promjena-lozinke',
    alwaysVisible: true,
  },
  {
    group: 'Razvoj',
    label: 'Pregled dizajna',
    path: '/dizajn',
    alwaysVisible: true,
    devOnly: true,
  },
];

export function getVisibleNavItems(user: CurrentUser): NavItemDef[] {
  const isDev = import.meta.env.DEV;
  return NAV_ITEMS.filter((item) => {
    if (item.devOnly && !isDev) return false;
    if (item.hiddenWith && hasAnyPermission(user.permissions, item.hiddenWith)) return false;
    if (item.alwaysVisible) return true;
    return item.anyOf ? hasAnyPermission(user.permissions, item.anyOf) : true;
  });
}

function ThemeSwitcher() {
  const { choice, setChoice } = useTheme();
  const options: { value: ThemeChoice; label: string }[] = [
    { value: 'system', label: 'Sistem' },
    { value: 'light', label: 'Svijetla' },
    { value: 'dark', label: 'Tamna' },
  ];

  return (
    <div
      role="group"
      aria-label="Izbor teme"
      className="inline-flex rounded border border-rule bg-ground p-0.5 text-xs"
    >
      {options.map((opt) => {
        const active = choice === opt.value;
        return (
          <button
            key={opt.value}
            type="button"
            onClick={() => setChoice(opt.value)}
            aria-pressed={active}
            className={`rounded px-2 py-1 font-medium cursor-pointer transition-colors ${
              active
                ? 'bg-accent text-on-accent'
                : 'text-ink-soft hover:bg-surface-2 hover:text-ink'
            }`}
          >
            {opt.label}
          </button>
        );
      })}
    </div>
  );
}

export function Layout({
  user,
  onLogout,
  children,
}: {
  user: CurrentUser;
  onLogout: () => void;
  children: React.ReactNode;
}) {
  const [drawerOpen, setDrawerOpen] = useState(false);
  const location = useLocation();
  const visibleItems = getVisibleNavItems(user);

  const activeItem = visibleItems.find((i) => location.pathname.startsWith(i.path));
  const headerTitle = activeItem ? `${activeItem.group} · ${activeItem.label}` : 'Finansijsko izvještavanje';

  // Grupisanje stavki menija očuvanjem redoslijeda
  const groups: { name: string; items: NavItemDef[] }[] = [];
  for (const item of visibleItems) {
    let grp = groups.find((g) => g.name === item.group);
    if (!grp) {
      grp = { name: item.group, items: [] };
      groups.push(grp);
    }
    grp.items.push(item);
  }

  const sidebarContent = (
    <div className="flex h-full flex-col bg-surface">
      <div className="border-b border-rule px-4 py-3.5">
        <div className="text-lg font-bold tracking-tight text-ink">FinIzv</div>
        <div className="text-xs text-ink-faint">Finansijsko izvještavanje</div>
      </div>

      <nav className="flex-1 overflow-y-auto px-3 py-3" aria-label="Glavna navigacija">
        {groups.map((grp) => (
          <div key={grp.name} className="mb-4">
            <div className="mb-1 px-2 text-[11px] font-semibold uppercase tracking-wider text-ink-faint">
              {grp.name}
            </div>
            <ul className="space-y-0.5">
              {grp.items.map((item) => (
                <li key={item.path}>
                  <NavLink
                    to={item.path}
                    onClick={() => setDrawerOpen(false)}
                    className={({ isActive }) =>
                      `block rounded px-2.5 py-1.5 text-sm transition-colors ${
                        isActive
                          ? 'bg-accent-wash font-semibold text-accent-ink'
                          : 'text-ink-soft hover:bg-surface-2 hover:text-ink'
                      }`
                    }
                  >
                    {item.label}
                  </NavLink>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </nav>

      <div className="border-t border-rule px-4 py-3">
        <div className="truncate text-sm font-medium text-ink">{user.fullName}</div>
        <div className="truncate text-xs text-ink-faint">{user.email}</div>
        <div className="mt-2">
          <Button variant="ghost" onClick={onLogout} className="w-full justify-start px-2">
            Odjava
          </Button>
        </div>
      </div>
    </div>
  );

  return (
    <div className="flex min-h-screen w-full bg-ground text-ink">
      {/* Desktop bočni meni */}
      <aside className="hidden w-72 shrink-0 border-r border-rule bg-surface lg:block print:hidden">
        <div className="sticky top-0 h-screen">{sidebarContent}</div>
      </aside>

      {/* Mobilni meni preko sadržaja */}
      {drawerOpen && (
        <div className="fixed inset-0 z-40 flex lg:hidden print:hidden">
          <div
            className="fixed inset-0 bg-scrim"
            onClick={() => setDrawerOpen(false)}
            aria-hidden="true"
          />
          <aside className="relative z-10 h-full w-72 max-w-[85vw] border-r border-rule bg-surface">
            {sidebarContent}
          </aside>
        </div>
      )}

      {/* Glavni dio */}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex items-center justify-between gap-3 border-b border-rule bg-surface px-4 py-2.5 print:hidden">
          <div className="flex min-w-0 items-center gap-2.5">
            <Button
              variant="secondary"
              onClick={() => setDrawerOpen(true)}
              className="lg:hidden"
              aria-label="Otvori meni"
            >
              Meni
            </Button>
            <span className="truncate text-sm font-semibold text-ink">{headerTitle}</span>
          </div>
          <div className="flex items-center gap-2">
            <ThemeSwitcher />
          </div>
        </header>

        <main className="flex-1 p-4 print:p-0">
          <div className="mx-auto flex w-full max-w-5xl flex-col gap-4">{children}</div>
        </main>
      </div>
    </div>
  );
}
