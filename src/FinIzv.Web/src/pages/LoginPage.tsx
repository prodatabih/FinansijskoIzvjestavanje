import React, { useEffect, useState } from 'react';
import { ApiError, apiFetch, CurrentUser, ForgotPasswordResponse, Jurisdiction } from '../lib/api';
import { Button, Card, Checkbox, Field, Input, Notice, Select } from '../components/ui';

type AuthMode = 'login' | 'register' | 'forgot' | 'reset';

export function LoginPage({
  sessionExpired,
  onLoggedIn,
}: {
  sessionExpired: boolean;
  onLoggedIn: (user: CurrentUser) => void;
}) {
  const [mode, setMode] = useState<AuthMode>('login');

  // Login state
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false); // isključeno po defaultu (SKILL.md 2.10)

  // Register state
  const [regFullName, setRegFullName] = useState('');
  const [regEmail, setRegEmail] = useState('');
  const [regPassword, setRegPassword] = useState('');
  const [regPasswordConfirm, setRegPasswordConfirm] = useState('');
  const [regTenantName, setRegTenantName] = useState('');
  const [regJib, setRegJib] = useState('');
  const [regJurisdiction, setRegJurisdiction] = useState<Jurisdiction>('FBiH');
  const [regCurrency, setRegCurrency] = useState('BAM');

  // Forgot / Reset state
  const [forgotEmail, setForgotEmail] = useState('');
  const [resetEmail, setResetEmail] = useState('');
  const [resetToken, setResetToken] = useState('');
  const [resetNewPassword, setResetNewPassword] = useState('');
  const [resetNewPasswordConfirm, setResetNewPasswordConfirm] = useState('');

  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  // Automatski prepoznaj ?resetToken=...&email=... iz linka u e-mailu (HashRouter ili query string)
  useEffect(() => {
    const hashQuery = window.location.hash.includes('?')
      ? window.location.hash.slice(window.location.hash.indexOf('?'))
      : window.location.search;
    if (!hashQuery) return;
    const params = new URLSearchParams(hashQuery);
    const tok = params.get('resetToken');
    const em = params.get('email');
    if (tok && em) {
      setResetToken(tok);
      setResetEmail(em);
      setMode('reset');
    }
  }, []);

  const switchMode = (next: AuthMode) => {
    setMode(next);
    setError(null);
    setInfo(null);
  };

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setInfo(null);
    setBusy(true);
    try {
      const user = await apiFetch<CurrentUser>('/api/v1/auth/login', {
        method: 'POST',
        body: JSON.stringify({ email, password, rememberMe }),
      });
      onLoggedIn(user);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Prijava nije uspjela. Pokušajte ponovo.');
    } finally {
      setBusy(false);
    }
  };

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setInfo(null);
    if (regPassword !== regPasswordConfirm) {
      setError('Lozinka i potvrda lozinke se ne podudaraju.');
      return;
    }
    setBusy(true);
    try {
      const user = await apiFetch<CurrentUser>('/api/v1/auth/register', {
        method: 'POST',
        body: JSON.stringify({
          fullName: regFullName,
          email: regEmail,
          password: regPassword,
          tenantName: regTenantName,
          taxIdJib: regJib,
          jurisdiction: regJurisdiction,
          currency: regCurrency,
        }),
      });
      onLoggedIn(user);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Registracija nije uspjela. Provjerite unesene podatke.');
    } finally {
      setBusy(false);
    }
  };

  const handleForgot = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setInfo(null);
    setBusy(true);
    try {
      const res = await apiFetch<ForgotPasswordResponse>('/api/v1/auth/forgot-password', {
        method: 'POST',
        body: JSON.stringify({ email: forgotEmail }),
      });
      setInfo(res.message);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Slanje zahtjeva za poništavanje lozinke nije uspjelo.');
    } finally {
      setBusy(false);
    }
  };

  const handleReset = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setInfo(null);
    if (resetNewPassword !== resetNewPasswordConfirm) {
      setError('Nova lozinka i potvrda lozinke se ne podudaraju.');
      return;
    }
    setBusy(true);
    try {
      await apiFetch('/api/v1/auth/reset-password', {
        method: 'POST',
        body: JSON.stringify({
          email: resetEmail,
          token: resetToken,
          newPassword: resetNewPassword,
        }),
      });
      setEmail(resetEmail);
      setPassword('');
      window.history.replaceState(null, '', '#/prijava');
      setMode('login');
      setInfo('✓ Lozinka je uspješno promijenjena. Sada se možete prijaviti novom lozinkom.');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Poništavanje lozinke nije uspjelo.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className={`w-full p-6 ${mode === 'register' ? 'max-w-lg' : 'max-w-sm'}`}>
        <div className="mb-4">
          <h1 className="text-xl font-semibold text-ink">Finansijsko izvještavanje</h1>
          <p className="mt-1 text-sm text-ink-soft">
            {mode === 'login'
              ? 'Prijavite se na svoj korisnički nalog.'
              : mode === 'register'
                ? 'Kreirajte besplatan nalog i otvorite svoju firmu.'
                : mode === 'forgot'
                  ? 'Unesite e-mail adresu za slanje linka za novu lozinku.'
                  : 'Postavite novu lozinku za svoj korisnički nalog.'}
          </p>
        </div>

        {/* Prekidač Prijava / Kreiraj račun */}
        {(mode === 'login' || mode === 'register') && (
          <div className="mb-4 grid grid-cols-2 gap-1.5 rounded border border-rule bg-ground p-1">
            <button
              type="button"
              onClick={() => switchMode('login')}
              className={`rounded px-3 py-1.5 text-sm font-medium cursor-pointer transition-colors ${
                mode === 'login' ? 'bg-accent text-on-accent' : 'text-ink-soft hover:text-ink'
              }`}
            >
              Prijava
            </button>
            <button
              type="button"
              onClick={() => switchMode('register')}
              className={`rounded px-3 py-1.5 text-sm font-medium cursor-pointer transition-colors ${
                mode === 'register' ? 'bg-accent text-on-accent' : 'text-ink-soft hover:text-ink'
              }`}
            >
              Kreiraj račun
            </button>
          </div>
        )}

        {sessionExpired && mode === 'login' && (
          <Notice tone="warn" className="mb-4">
            Sesija je istekla — prijavite se ponovo da nastavite rad.
          </Notice>
        )}

        {error && (
          <Notice tone="bad" className="mb-4">
            {error}
          </Notice>
        )}

        {info && (
          <Notice tone="good" className="mb-4">
            {info}
          </Notice>
        )}

        {mode === 'login' && (
          <form onSubmit={handleLogin} className="space-y-3" noValidate>
            <Field label="E-mail" htmlFor="login-email" required>
              <Input
                id="login-email"
                type="email"
                autoComplete="username"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                placeholder="ime@firma.ba"
                required
              />
            </Field>

            <Field label="Lozinka" htmlFor="login-password" required>
              <div className="flex gap-1.5">
                <Input
                  id="login-password"
                  type={showPassword ? 'text' : 'password'}
                  autoComplete="current-password"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
                <Button
                  variant="secondary"
                  onClick={() => setShowPassword((v) => !v)}
                  aria-label={showPassword ? 'Sakrij lozinku' : 'Prikaži lozinku'}
                >
                  {showPassword ? 'Sakrij' : 'Prikaži'}
                </Button>
              </div>
            </Field>

            <div className="flex items-center justify-between pt-1">
              <Checkbox
                label="Zapamti me"
                checked={rememberMe}
                onChange={(e) => setRememberMe(e.target.checked)}
              />
              <button
                type="button"
                onClick={() => {
                  setForgotEmail(email);
                  switchMode('forgot');
                }}
                className="text-xs font-medium text-accent hover:text-accent-ink cursor-pointer"
              >
                Zaboravljena lozinka?
              </button>
            </div>

            <div className="pt-2">
              <Button type="submit" variant="primary" disabled={busy} className="w-full">
                {busy ? 'Prijavljujem…' : 'Prijavi se'}
              </Button>
            </div>
          </form>
        )}

        {mode === 'register' && (
          <form onSubmit={handleRegister} className="space-y-3" noValidate>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Field label="Ime i prezime" htmlFor="reg-name" required>
                <Input
                  id="reg-name"
                  value={regFullName}
                  onChange={(e) => setRegFullName(e.target.value)}
                  placeholder="npr. Amina Kovač"
                  required
                />
              </Field>
              <Field label="E-mail" htmlFor="reg-email" required>
                <Input
                  id="reg-email"
                  type="email"
                  autoComplete="email"
                  value={regEmail}
                  onChange={(e) => setRegEmail(e.target.value)}
                  placeholder="ime@firma.ba"
                  required
                />
              </Field>
            </div>

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Field label="Lozinka" htmlFor="reg-pass" hint="Min. 8 znakova, veliko, malo slovo i broj" required>
                <Input
                  id="reg-pass"
                  type="password"
                  autoComplete="new-password"
                  value={regPassword}
                  onChange={(e) => setRegPassword(e.target.value)}
                  required
                />
              </Field>
              <Field label="Potvrda lozinke" htmlFor="reg-pass2" required>
                <Input
                  id="reg-pass2"
                  type="password"
                  autoComplete="new-password"
                  value={regPasswordConfirm}
                  onChange={(e) => setRegPasswordConfirm(e.target.value)}
                  required
                />
              </Field>
            </div>

            <div className="border-t border-rule pt-3">
              <div className="mb-2 text-xs font-semibold uppercase tracking-wider text-ink-soft">
                Podaci o vašoj firmi
              </div>
              <div className="space-y-3">
                <Field label="Naziv firme" htmlFor="reg-tenant" required>
                  <Input
                    id="reg-tenant"
                    value={regTenantName}
                    onChange={(e) => setRegTenantName(e.target.value)}
                    placeholder="npr. Moj Biznis d.o.o."
                    required
                  />
                </Field>
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                  <Field label="JIB (13 cifara)" htmlFor="reg-jib" required>
                    <Input
                      id="reg-jib"
                      value={regJib}
                      onChange={(e) => setRegJib(e.target.value)}
                      placeholder="4200000000000"
                      maxLength={16}
                      required
                    />
                  </Field>
                  <Field label="Entitet / Kontni okvir" htmlFor="reg-jur" required>
                    <Select
                      id="reg-jur"
                      value={regJurisdiction}
                      onChange={(e) => setRegJurisdiction(e.target.value as Jurisdiction)}
                    >
                      <option value="FBiH">Federacija BiH (FIA)</option>
                      <option value="RS">Republika Srpska (APIF)</option>
                      <option value="BrckoDistrikt">Brčko distrikt</option>
                    </Select>
                  </Field>
                  <Field label="Valuta" htmlFor="reg-curr" required>
                    <Input
                      id="reg-curr"
                      value={regCurrency}
                      onChange={(e) => setRegCurrency(e.target.value.toUpperCase())}
                      maxLength={3}
                      required
                    />
                  </Field>
                </div>
              </div>
            </div>

            <div className="pt-2">
              <Button type="submit" variant="primary" disabled={busy} className="w-full">
                {busy ? 'Kreiram nalog i firmu…' : 'Registruj se i otvori firmu'}
              </Button>
            </div>
          </form>
        )}

        {mode === 'forgot' && (
          <form onSubmit={handleForgot} className="space-y-3" noValidate>
            <Field label="Vaša e-mail adresa" htmlFor="forgot-email" required>
              <Input
                id="forgot-email"
                type="email"
                value={forgotEmail}
                onChange={(e) => setForgotEmail(e.target.value)}
                placeholder="ime@firma.ba"
                required
              />
            </Field>
            <div className="flex flex-col gap-2 pt-2">
              <Button type="submit" variant="primary" disabled={busy} className="w-full">
                {busy ? 'Šaljem uputstvo…' : 'Pošalji link za poništavanje lozinke'}
              </Button>
              <Button variant="ghost" onClick={() => switchMode('login')} className="w-full">
                Nazad na prijavu
              </Button>
            </div>
          </form>
        )}

        {mode === 'reset' && (
          <form onSubmit={handleReset} className="space-y-3" noValidate>
            <Field label="E-mail" htmlFor="reset-email" required>
              <Input id="reset-email" type="email" value={resetEmail} onChange={(e) => setResetEmail(e.target.value)} required />
            </Field>
            <Field label="Nova lozinka" htmlFor="reset-pass" hint="Min. 8 znakova, veliko, malo slovo i broj" required>
              <Input
                id="reset-pass"
                type="password"
                autoComplete="new-password"
                value={resetNewPassword}
                onChange={(e) => setResetNewPassword(e.target.value)}
                required
              />
            </Field>
            <Field label="Potvrda nove lozinke" htmlFor="reset-pass2" required>
              <Input
                id="reset-pass2"
                type="password"
                autoComplete="new-password"
                value={resetNewPasswordConfirm}
                onChange={(e) => setResetNewPasswordConfirm(e.target.value)}
                required
              />
            </Field>
            <div className="flex flex-col gap-2 pt-2">
              <Button type="submit" variant="primary" disabled={busy} className="w-full">
                {busy ? 'Postavljam novu lozinku…' : 'Sačuvaj novu lozinku'}
              </Button>
              <Button variant="ghost" onClick={() => switchMode('login')} className="w-full">
                Nazad na prijavu
              </Button>
            </div>
          </form>
        )}
      </Card>
    </div>
  );
}
