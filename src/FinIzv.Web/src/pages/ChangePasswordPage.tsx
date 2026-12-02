import React, { useState } from 'react';
import { ApiError, apiFetch } from '../lib/api';
import { Button, Card, CardHeader, Field, Input, Notice } from '../components/ui';

export function ChangePasswordPage({
  mandatory,
  onChanged,
  onLogout,
}: {
  mandatory?: boolean;
  onChanged: () => void;
  onLogout?: () => void;
}) {
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccess(null);

    if (newPassword.length < 8) {
      setError('Nova lozinka mora imati najmanje 8 znakova.');
      return;
    }
    if (newPassword !== confirmPassword) {
      setError('Potvrda lozinke se ne poklapa sa novom lozinkom.');
      return;
    }

    setBusy(true);
    try {
      await apiFetch('/api/v1/auth/change-password', {
        method: 'POST',
        body: JSON.stringify({ currentPassword, newPassword }),
      });
      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
      setSuccess('Lozinka je uspješno promijenjena.');
      onChanged();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Promjena lozinke nije uspjela.');
    } finally {
      setBusy(false);
    }
  };

  const formCard = (
    <Card className="w-full max-w-lg">
      <CardHeader
        title="Promjena lozinke"
        description={
          mandatory
            ? 'Prije prvog ulaska u aplikaciju morate postaviti novu lozinku.'
            : 'Redovna promjena lozinke štiti pristup finansijskim podacima.'
        }
      />
      <form onSubmit={handleSubmit} className="space-y-3 p-4">
        {error && <Notice tone="bad">{error}</Notice>}
        {success && <Notice tone="good">{success}</Notice>}

        <Field label="Trenutna lozinka" htmlFor="cp-current" required>
          <Input
            id="cp-current"
            type="password"
            value={currentPassword}
            onChange={(e) => setCurrentPassword(e.target.value)}
            required
          />
        </Field>

        <Field
          label="Nova lozinka"
          htmlFor="cp-new"
          required
          hint="Najmanje 8 znakova, uključujući veliko slovo, malo slovo i broj."
        >
          <Input
            id="cp-new"
            type="password"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            required
          />
        </Field>

        <Field label="Potvrdi novu lozinku" htmlFor="cp-confirm" required>
          <Input
            id="cp-confirm"
            type="password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            required
          />
        </Field>

        <div className="flex items-center justify-end gap-2 pt-2">
          {mandatory && onLogout && (
            <Button variant="ghost" onClick={onLogout}>
              Odjava
            </Button>
          )}
          <Button type="submit" variant="primary" disabled={busy}>
            {busy ? 'Snimam…' : 'Sačuvaj lozinku'}
          </Button>
        </div>
      </form>
    </Card>
  );

  if (mandatory) {
    return <div className="flex min-h-screen items-center justify-center bg-ground p-4">{formCard}</div>;
  }

  return formCard;
}
