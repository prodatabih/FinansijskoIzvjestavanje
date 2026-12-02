import React, { useState } from 'react';
import { ApiError, apiFetch, CurrentUser } from '../lib/api';
import { Button, Card, Checkbox, Field, Input, Notice } from '../components/ui';

export function LoginPage({
  sessionExpired,
  onLoggedIn,
}: {
  sessionExpired: boolean;
  onLoggedIn: (user: CurrentUser) => void;
}) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false); // isključeno po defaultu (SKILL.md 2.10)
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [forgotOpen, setForgotOpen] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const user = await apiFetch<CurrentUser>('/api/v1/auth/login', {
        method: 'POST',
        body: JSON.stringify({ email, password, rememberMe }),
      });
      onLoggedIn(user);
    } catch (err) {
      if (err instanceof ApiError) {
        setError(err.message);
      } else {
        setError('Prijava nije uspjela. Pokušajte ponovo.');
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-sm p-6">
        <div className="mb-5">
          <h1 className="text-xl font-semibold text-ink">Finansijsko izvještavanje</h1>
          <p className="mt-1 text-sm text-ink-soft">Prijavite se na svoj korisnički nalog.</p>
        </div>

        {sessionExpired && (
          <Notice tone="warn" className="mb-4">
            Sesija je istekla — prijavite se ponovo da nastavite rad.
          </Notice>
        )}

        {error && (
          <Notice tone="bad" className="mb-4">
            {error}
          </Notice>
        )}

        <form onSubmit={handleSubmit} className="space-y-3" noValidate>
          <Field label="E-mail" htmlFor="login-email" required>
            <Input
              id="login-email"
              type="email"
              autoComplete="username"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              placeholder="ime@servis.ba"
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
              onClick={() => setForgotOpen((v) => !v)}
              className="text-xs font-medium text-accent hover:text-accent-ink cursor-pointer"
            >
              Zaboravljena lozinka?
            </button>
          </div>

          {forgotOpen && (
            <Notice tone="neutral">
              Za poništavanje lozinke obratite se glavnom računovođi ili administratoru servisa.
            </Notice>
          )}

          <div className="pt-2">
            <Button type="submit" variant="primary" disabled={busy} className="w-full">
              {busy ? 'Prijavljujem…' : 'Prijavi se'}
            </Button>
          </div>
        </form>
      </Card>
    </div>
  );
}
