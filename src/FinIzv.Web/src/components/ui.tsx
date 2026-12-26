import React, { useEffect, useId, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { ApiError } from '../lib/api';

/* ─── Button ────────────────────────────────────────────────────────────────────────────── */

export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger';

export interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
}

const BUTTON_STYLES: Record<ButtonVariant, string> = {
  primary: 'bg-accent text-on-accent hover:bg-accent-ink border border-transparent',
  secondary: 'bg-surface text-ink border border-rule-strong hover:bg-surface-2',
  ghost: 'bg-transparent text-ink-soft border border-transparent hover:bg-surface-2 hover:text-ink',
  danger: 'bg-bad text-on-bad border border-transparent hover:opacity-90',
};

export function Button({ variant = 'secondary', className = '', disabled, type = 'button', ...rest }: ButtonProps) {
  return (
    <button
      type={type}
      disabled={disabled}
      className={`inline-flex items-center justify-center gap-1.5 rounded px-3 py-1.5 text-sm font-medium transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed ${BUTTON_STYLES[variant]} ${className}`}
      {...rest}
    />
  );
}

/* ─── Field + Input / Select / Textarea / Checkbox ──────────────────────────────────────── */

export interface FieldProps {
  label: string;
  htmlFor?: string;
  hint?: string;
  error?: string | null;
  required?: boolean;
  className?: string;
  children: React.ReactNode;
}

export function Field({ label, htmlFor, hint, error, required, className = '', children }: FieldProps) {
  return (
    <div className={`flex flex-col gap-1 ${className}`}>
      <label htmlFor={htmlFor} className="text-sm font-medium text-ink">
        {label}
        {required && <span className="ml-0.5 text-bad" aria-hidden="true">*</span>}
      </label>
      {children}
      <div className="min-h-4 text-xs">
        {error ? (
          <span className="text-bad" role="alert">{error}</span>
        ) : hint ? (
          <span className="text-ink-faint">{hint}</span>
        ) : null}
      </div>
    </div>
  );
}

const CONTROL_BASE =
  'w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink placeholder:text-ink-faint disabled:bg-surface-2 disabled:text-ink-soft';

export const Input = React.forwardRef<HTMLInputElement, React.InputHTMLAttributes<HTMLInputElement>>(
  function Input({ className = '', ...rest }, ref) {
    return <input ref={ref} className={`${CONTROL_BASE} ${className}`} {...rest} />;
  }
);

export const Select = React.forwardRef<HTMLSelectElement, React.SelectHTMLAttributes<HTMLSelectElement>>(
  function Select({ className = '', ...rest }, ref) {
    return <select ref={ref} className={`${CONTROL_BASE} ${className}`} {...rest} />;
  }
);

export const Textarea = React.forwardRef<HTMLTextAreaElement, React.TextareaHTMLAttributes<HTMLTextAreaElement>>(
  function Textarea({ className = '', ...rest }, ref) {
    return <textarea ref={ref} className={`${CONTROL_BASE} ${className}`} {...rest} />;
  }
);

export interface CheckboxProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'type'> {
  label: string;
}

export function Checkbox({ label, id, className = '', ...rest }: CheckboxProps) {
  const autoId = useId();
  const inputId = id ?? autoId;
  return (
    <label htmlFor={inputId} className={`inline-flex items-center gap-2 text-sm text-ink-soft cursor-pointer select-none ${className}`}>
      <input
        id={inputId}
        type="checkbox"
        className="h-4 w-4 rounded border-rule-strong accent-accent cursor-pointer"
        {...rest}
      />
      <span>{label}</span>
    </label>
  );
}

/* ─── Badge ─────────────────────────────────────────────────────────────────────────────── */

export type Tone = 'neutral' | 'accent' | 'good' | 'warn' | 'bad';

const BADGE_STYLES: Record<Tone, string> = {
  neutral: 'bg-surface-2 text-ink-soft border-rule',
  accent: 'bg-accent-wash text-accent-ink border-accent',
  good: 'bg-good-wash text-good border-good',
  warn: 'bg-warn-wash text-warn border-warn',
  bad: 'bg-bad-wash text-bad border-bad',
};

export function Badge({ tone = 'neutral', children, className = '' }: { tone?: Tone; children: React.ReactNode; className?: string }) {
  return (
    <span className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 text-xs font-medium ${BADGE_STYLES[tone]} ${className}`}>
      {children}
    </span>
  );
}

/* ─── Notice ────────────────────────────────────────────────────────────────────────────── */

const NOTICE_STYLES: Record<Tone, string> = {
  neutral: 'bg-surface-2 text-ink border-rule',
  accent: 'bg-accent-wash text-accent-ink border-accent',
  good: 'bg-good-wash text-good border-good',
  warn: 'bg-warn-wash text-warn border-warn',
  bad: 'bg-bad-wash text-bad border-bad',
};

export function Notice({
  tone = 'neutral',
  title,
  children,
  className = '',
}: {
  tone?: Tone;
  title?: string;
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div
      role={tone === 'bad' ? 'alert' : 'status'}
      className={`rounded border px-3 py-2 text-sm ${NOTICE_STYLES[tone]} ${className}`}
    >
      {title && <div className="font-semibold mb-0.5">{title}</div>}
      <div>{children}</div>
    </div>
  );
}

/* ─── Card / CardHeader / Toolbar ───────────────────────────────────────────────────────── */

export function Card({ children, className = '' }: { children: React.ReactNode; className?: string }) {
  return <section className={`rounded border border-rule bg-surface ${className}`}>{children}</section>;
}

export function CardHeader({
  title,
  description,
  actions,
}: {
  title: string;
  description?: string;
  actions?: React.ReactNode;
}) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-3 border-b border-rule px-4 py-3">
      <div>
        <h2 className="text-base font-semibold text-ink">{title}</h2>
        {description && <p className="mt-0.5 text-sm text-ink-soft">{description}</p>}
      </div>
      {actions && <div className="flex items-center gap-2">{actions}</div>}
    </div>
  );
}

export function Toolbar({ children, className = '' }: { children: React.ReactNode; className?: string }) {
  return (
    <div className={`flex flex-wrap items-end justify-between gap-3 border-b border-rule px-4 py-3 ${className}`}>
      {children}
    </div>
  );
}

/* ─── Table ─────────────────────────────────────────────────────────────────────────────── */

export function Table({ children, className = '' }: { children: React.ReactNode; className?: string }) {
  return (
    <div className="w-full overflow-x-auto">
      <table className={`w-full border-collapse text-left text-sm ${className}`}>{children}</table>
    </div>
  );
}

export function Th({ children, numeric, className = '' }: { children: React.ReactNode; numeric?: boolean; className?: string }) {
  return (
    <th
      className={`border-b border-rule-strong px-3 py-2 text-xs font-semibold text-ink-soft whitespace-nowrap ${
        numeric ? 'text-right' : 'text-left'
      } ${className}`}
    >
      {children}
    </th>
  );
}

export function Td({ children, numeric, className = '' }: { children: React.ReactNode; numeric?: boolean; className?: string }) {
  return (
    <td
      className={`border-b border-rule px-3 py-2 text-sm text-ink ${
        numeric ? 'text-right tabular whitespace-nowrap' : ''
      } ${className}`}
    >
      {children}
    </td>
  );
}

export function Tr({
  children,
  clickable,
  onClick,
  className = '',
}: {
  children: React.ReactNode;
  clickable?: boolean;
  onClick?: () => void;
  className?: string;
}) {
  return (
    <tr
      onClick={onClick}
      className={`${clickable || onClick ? 'cursor-pointer hover:bg-surface-2' : ''} ${className}`}
    >
      {children}
    </tr>
  );
}

/* ─── Spinner / EmptyState / ErrorNotice ────────────────────────────────────────────────── */

export function Spinner({ label = 'Učitavanje…' }: { label?: string }) {
  return (
    <div className="flex items-center justify-center gap-2.5 py-10 text-sm text-ink-soft" role="status">
      <span className="h-5 w-5 animate-spin rounded-full border-2 border-rule-strong border-t-accent" aria-hidden="true" />
      <span>{label}</span>
    </div>
  );
}

export function EmptyState({
  title,
  description,
  action,
}: {
  title: string;
  description: string;
  action?: React.ReactNode;
}) {
  return (
    <div className="flex flex-col items-center justify-center px-6 py-12 text-center">
      <h3 className="text-base font-semibold text-ink">{title}</h3>
      <p className="mt-1 max-w-md text-sm text-ink-soft">{description}</p>
      {action && <div className="mt-4">{action}</div>}
    </div>
  );
}

export function ErrorNotice({
  title = 'Učitavanje nije uspjelo',
  error,
  onRetry,
}: {
  title?: string;
  error: unknown;
  onRetry?: () => void;
}) {
  if (error instanceof ApiError) {
    if (error.code === 'NO_TRIAL_BALANCE') {
      return (
        <EmptyState
          title="Za odabrani period još nema uvezenih podataka"
          description="Uvezite bruto bilans (Podaci → Bruto bilans) ili kompletnu glavnu knjigu sa početnim stanjem (Podaci → Kartice konta) kako bi se prikazali finansijski izvještaji."
        />
      );
    }
    if (error.code === 'BUDGET_NOT_FOUND') {
      return (
        <EmptyState
          title="Budžet za odabranu godinu još nije kreiran"
          description={error.message}
        />
      );
    }
    if (error.code === 'LEDGER_EMPTY') {
      return (
        <EmptyState
          title="Nema uvezenih knjiženja glavne knjige"
          description="Uvezite glavnu knjigu ili kartice konta (Podaci → Kartice konta) za ovaj period."
        />
      );
    }
  }

  const message =
    error instanceof ApiError
      ? error.message
      : error instanceof Error
        ? error.message
        : 'Došlo je do greške pri učitavanju podataka.';
  const correlationId = error instanceof ApiError ? error.correlationId : undefined;

  return (
    <div role="alert" className="rounded border border-bad bg-bad-wash p-4 text-sm text-bad">
      <div className="font-semibold">{title}</div>
      <p className="mt-1">{message}</p>
      {correlationId && (
        <p className="mt-1.5 font-mono text-xs text-ink-soft">
          Oznaka zahtjeva: {correlationId}
        </p>
      )}
      {onRetry && (
        <div className="mt-3">
          <Button variant="secondary" onClick={onRetry}>
            Pokušaj ponovo
          </Button>
        </div>
      )}
    </div>
  );
}

/* ─── Modal / ConfirmDialog / ReasonDialog ──────────────────────────────────────────────── */

export function Modal({
  open,
  title,
  description,
  wide = false,
  onClose,
  footer,
  children,
}: {
  open: boolean;
  title: string;
  description?: string;
  wide?: boolean;
  onClose: () => void;
  footer?: React.ReactNode;
  children: React.ReactNode;
}) {
  const bodyRef = useRef<HTMLDivElement>(null);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onCloseRef.current();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open]);

  // Fokus ide na prvo polje isključivo prilikom otvaranja dijaloga (SKILL.md 2.6)
  useEffect(() => {
    if (!open) return;
    const timer = window.setTimeout(() => {
      const focusable = bodyRef.current?.querySelector<HTMLElement>(
        'input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled])'
      );
      focusable?.focus();
    }, 0);
    return () => window.clearTimeout(timer);
  }, [open]);

  if (!open) return null;

  // Klik izvan dijaloga NE zatvara dijalog kako nehotičan klik ne bi bacio unos (SKILL.md 2.6)
  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-scrim p-4">
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={`flex max-h-[90vh] w-full flex-col rounded border border-rule bg-surface ${
          wide ? 'max-w-3xl' : 'max-w-lg'
        }`}
      >
        <div className="flex items-start justify-between gap-3 border-b border-rule px-4 py-3">
          <div>
            <h2 className="text-base font-semibold text-ink">{title}</h2>
            {description && <p className="mt-0.5 text-sm text-ink-soft">{description}</p>}
          </div>
          <Button variant="ghost" onClick={onClose} aria-label="Zatvori dijalog" title="Zatvori">
            ✕
          </Button>
        </div>
        <div ref={bodyRef} className="overflow-y-auto px-4 py-4">
          {children}
        </div>
        {footer && (
          <div className="flex items-center justify-end gap-2 border-t border-rule px-4 py-3">
            {footer}
          </div>
        )}
      </div>
    </div>,
    document.body
  );
}

export function ConfirmDialog({
  open,
  title,
  message,
  confirmLabel,
  busy = false,
  onCancel,
  onConfirm,
}: {
  open: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  busy?: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <Modal
      open={open}
      title={title}
      onClose={onCancel}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Odustani
          </Button>
          <Button variant="danger" onClick={onConfirm} disabled={busy}>
            {busy ? 'Izvršavam…' : confirmLabel}
          </Button>
        </>
      }
    >
      <p className="text-sm text-ink">{message}</p>
    </Modal>
  );
}

export function ReasonDialog({
  open,
  title,
  message,
  confirmLabel,
  busy = false,
  onCancel,
  onConfirm,
}: {
  open: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  busy?: boolean;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
}) {
  const [reason, setReason] = useState('');
  const [touched, setTouched] = useState(false);

  useEffect(() => {
    if (open) {
      setReason('');
      setTouched(false);
    }
  }, [open]);

  const trimmed = reason.trim();
  const invalid = trimmed.length < 5;

  return (
    <Modal
      open={open}
      title={title}
      onClose={onCancel}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Odustani
          </Button>
          <Button
            variant="danger"
            disabled={busy || invalid}
            onClick={() => {
              setTouched(true);
              if (!invalid) onConfirm(trimmed);
            }}
          >
            {busy ? 'Snimam…' : confirmLabel}
          </Button>
        </>
      }
    >
      <p className="mb-3 text-sm text-ink">{message}</p>
      <Field
        label="Obrazloženje"
        required
        hint="Obrazloženje (najmanje 5 znakova) upisuje se u revizijski log."
        error={touched && invalid ? 'Unesite obrazloženje od najmanje 5 znakova.' : null}
      >
        <Textarea
          rows={3}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          onBlur={() => setTouched(true)}
          placeholder="Navedite razlog izmjene…"
        />
      </Field>
    </Modal>
  );
}
