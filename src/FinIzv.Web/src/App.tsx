import { useEffect, useState } from 'react';
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, apiFetch, CurrentUser, registerSessionExpiredHandler } from './lib/api';
import { hasAnyPermission, hasPermission, P } from './lib/permissions';
import { getVisibleNavItems, Layout } from './components/Layout';
import { Spinner } from './components/ui';
import { LoginPage } from './pages/LoginPage';
import { ChangePasswordPage } from './pages/ChangePasswordPage';
import { NoAccessPage, NotFoundPage, UnlinkedAccountPage } from './pages/StatusPages';
import { TenantsPage } from './pages/TenantsPage';
import { PeriodsPage } from './pages/PeriodsPage';
import { TrialBalancePage } from './pages/TrialBalancePage';
import { MappingsPage } from './pages/MappingsPage';
import { StatementsPage } from './pages/StatementsPage';
import { MonthlyOverviewPage } from './pages/MonthlyOverviewPage';
import { LedgerPage } from './pages/LedgerPage';
import { PolicyPage } from './pages/PolicyPage';
import { AskDataPage } from './pages/AskDataPage';
import { UsersAndRolesPage } from './pages/UsersAndRolesPage';
import { McpAccessPage } from './pages/McpAccessPage';
import { McpCallsPage } from './pages/McpCallsPage';
import { AuditLogPage } from './pages/AuditLogPage';
import { DesignPreviewPage } from './pages/DesignPreviewPage';
import { ControllingPage } from './pages/ControllingPage';
import { BudgetAndForecastPage } from './pages/BudgetAndForecastPage';
import { DimensionsPage } from './pages/DimensionsPage';
import { HelpPage } from './pages/HelpPage';

export function App() {
  const queryClient = useQueryClient();
  const location = useLocation();
  const navigate = useNavigate();
  const [sessionExpired, setSessionExpired] = useState(false);

  const meQuery = useQuery<CurrentUser | null>({
    queryKey: ['auth-me'],
    queryFn: async () => {
      try {
        return await apiFetch<CurrentUser>('/api/v1/auth/me');
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) {
          return null;
        }
        throw err;
      }
    },
    staleTime: 60_000,
    retry: false,
  });

  useEffect(() => {
    registerSessionExpiredHandler(() => {
      setSessionExpired(true);
      queryClient.clear();
      queryClient.setQueryData(['auth-me'], null);
    });
  }, [queryClient]);

  const handleLogout = async () => {
    try {
      await apiFetch('/api/v1/auth/logout', { method: 'POST' });
    } catch {
      // ignoriši ako je sesija već istekla
    }
    setSessionExpired(false);
    queryClient.clear();
    queryClient.setQueryData(['auth-me'], null);
    navigate('/');
  };

  if (meQuery.isLoading) {
    return (
      <div className="flex min-h-screen items-center justify-center bg-ground">
        <Spinner />
      </div>
    );
  }

  const user = meQuery.data;

  // Neprijavljen korisnik — ostaje na istoj adresi pa se poslije prijave vraća na isti ekran (SKILL.md 2.10)
  if (!user) {
    return (
      <LoginPage
        sessionExpired={sessionExpired}
        onLoggedIn={(loggedIn) => {
          setSessionExpired(false);
          queryClient.setQueryData(['auth-me'], loggedIn);
          if (location.pathname === '/prijava') {
            navigate('/');
          }
        }}
      />
    );
  }

  // Nalog postoji, ali nije povezan sa korisničkim profilom
  if (!user.isLinkedToProfile) {
    return <UnlinkedAccountPage onLogout={handleLogout} />;
  }

  // Obavezna promjena lozinke — jedini ekran koji korisnik vidi dok ne promijeni
  if (user.mustChangePassword) {
    return (
      <ChangePasswordPage
        mandatory
        onLogout={handleLogout}
        onChanged={() => {
          queryClient.invalidateQueries({ queryKey: ['auth-me'] });
        }}
      />
    );
  }

  const visibleItems = getVisibleNavItems(user);
  const firstPath = visibleItems[0]?.path ?? '/promjena-lozinke';

  return (
    <Layout user={user} onLogout={handleLogout}>
      <Routes>
        <Route path="/" element={<Navigate to={firstPath} replace />} />
        <Route path="/prijava" element={<Navigate to={firstPath} replace />} />

        <Route
          path="/mjesecni-pregled"
          element={
            hasPermission(user.permissions, P.ReportsAssignedRead) ? (
              <MonthlyOverviewPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/izvjestaji"
          element={
            hasPermission(user.permissions, P.ReportsAssignedRead) ? (
              <StatementsPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/pitaj-podatke"
          element={
            hasPermission(user.permissions, P.AnalyticsAssignedQuery) ? (
              <AskDataPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/kontroling"
          element={
            hasPermission(user.permissions, P.ControllingAssignedRead) ? (
              <ControllingPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/budzet-forecast"
          element={
            hasPermission(user.permissions, P.ControllingAssignedRead) ? (
              <BudgetAndForecastPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/profitni-centri"
          element={
            hasPermission(user.permissions, P.ControllingAssignedRead) ? (
              <DimensionsPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/bruto-bilans"
          element={
            hasAnyPermission(user.permissions, [P.ImportsAssignedRead, P.ImportsAllRead]) ? (
              <TrialBalancePage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/kartice"
          element={
            hasAnyPermission(user.permissions, [P.ImportsAssignedRead, P.ImportsAllRead]) ? (
              <LedgerPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/mapiranje"
          element={
            hasPermission(user.permissions, P.MappingsAssignedRead) ? (
              <MappingsPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/politika"
          element={
            hasPermission(user.permissions, P.PoliciesAssignedRead) ? (
              <PolicyPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/firme"
          element={
            hasAnyPermission(user.permissions, [P.TenantsAssignedRead, P.TenantsAllRead]) ? (
              <TenantsPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/periodi"
          element={
            hasPermission(user.permissions, P.PeriodsAssignedRead) ? (
              <PeriodsPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/korisnici"
          element={
            hasAnyPermission(user.permissions, [P.UsersAllManage, P.RolesAllManage]) ? (
              <UsersAndRolesPage user={user} />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/revizija"
          element={
            hasPermission(user.permissions, P.AuditAllRead) ? (
              <AuditLogPage />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/mcp-log"
          element={
            hasPermission(user.permissions, P.AuditAllRead) ? (
              <McpCallsPage />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route
          path="/pristup-iz-chata"
          element={
            hasPermission(user.permissions, P.McpUse) ? (
              <McpAccessPage />
            ) : (
              <NoAccessPage fallbackPath={firstPath} />
            )
          }
        />

        <Route path="/uputstvo" element={<HelpPage />} />

        <Route
          path="/promjena-lozinke"
          element={
            <ChangePasswordPage
              onChanged={() => {
                queryClient.invalidateQueries({ queryKey: ['auth-me'] });
              }}
            />
          }
        />

        {import.meta.env.DEV && <Route path="/dizajn" element={<DesignPreviewPage />} />}

        <Route path="*" element={<NotFoundPage fallbackPath={firstPath} />} />
      </Routes>
    </Layout>
  );
}
