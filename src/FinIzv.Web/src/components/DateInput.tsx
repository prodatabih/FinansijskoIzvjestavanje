import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  addDays,
  addMonths,
  endOfMonth,
  endOfWeek,
  format,
  isSameDay,
  isSameMonth,
  isValid,
  isWeekend,
  parseISO,
  startOfMonth,
  startOfWeek,
} from 'date-fns';

const WEEKDAYS = ['Po', 'Ut', 'Sr', 'Če', 'Pe', 'Su', 'Ne'];
const MONTHS = [
  'Januar', 'Februar', 'Mart', 'April', 'Maj', 'Juni',
  'Juli', 'August', 'Septembar', 'Oktobar', 'Novembar', 'Decembar',
];

/** Praznici u BiH (fiksni MM-dd) za osjenčenje i tačku na kalendaru */
const FIXED_HOLIDAYS = new Set(['01-01', '01-02', '03-01', '05-01', '05-02', '11-25']);

function isHoliday(d: Date): boolean {
  return FIXED_HOLIDAYS.has(format(d, 'MM-dd'));
}

/**
 * Parsira unos datuma: 6.9.26, 06.09.2026, 06092026 i ISO (yyyy-MM-dd).
 * Neispravan unos vraća null (vrijednost se briše umjesto da ostane stara koja se ne vidi).
 */
export function parseFlexibleDate(raw: string): string | null {
  const s = raw.trim();
  if (!s) return null;

  // ISO yyyy-MM-dd
  const isoMatch = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s);
  if (isoMatch) {
    return buildIso(Number(isoMatch[1]), Number(isoMatch[2]), Number(isoMatch[3]));
  }

  // Kompaktni ddMMgggg (8 cifara)
  const compactMatch = /^(\d{2})(\d{2})(\d{4})$/.exec(s);
  if (compactMatch) {
    return buildIso(Number(compactMatch[3]), Number(compactMatch[2]), Number(compactMatch[1]));
  }

  // dd.mm.gggg ili d.m.gg (sa opcionom tačkom na kraju)
  const dotMatch = /^(\d{1,2})\.(\d{1,2})\.(\d{2}|\d{4})\.?$/.exec(s);
  if (dotMatch) {
    const day = Number(dotMatch[1]);
    const month = Number(dotMatch[2]);
    let year = Number(dotMatch[3]);
    if (dotMatch[3].length === 2) year += 2000;
    return buildIso(year, month, day);
  }

  return null;
}

function buildIso(year: number, month: number, day: number): string | null {
  if (year < 1900 || year > 2100 || month < 1 || month > 12 || day < 1 || day > 31) return null;
  const candidate = new Date(year, month - 1, day);
  if (
    !isValid(candidate) ||
    candidate.getFullYear() !== year ||
    candidate.getMonth() !== month - 1 ||
    candidate.getDate() !== day
  ) {
    return null;
  }
  return format(candidate, 'yyyy-MM-dd');
}

function isoToDisplay(iso: string | null): string {
  if (!iso) return '';
  const d = parseISO(iso);
  return isValid(d) ? format(d, 'dd.MM.yyyy') : '';
}

export interface DateInputProps {
  id?: string;
  value: string | null; // ISO yyyy-MM-dd ili null
  onChange: (nextIso: string | null) => void;
  disabled?: boolean;
  placeholder?: string;
}

/**
 * Tekstualno polje datuma dd.mm.gggg sa vlastitim portal kalendarom (SKILL.md 2.6).
 * Nikada ne koristi nativni <input type="date">.
 */
export function DateInput({ id, value, onChange, disabled, placeholder = 'dd.mm.gggg' }: DateInputProps) {
  const [text, setText] = useState(() => isoToDisplay(value));
  const [open, setOpen] = useState(false);
  const [cursor, setCursor] = useState<Date>(() => (value ? parseISO(value) : new Date()));
  const [popoverPos, setPopoverPos] = useState<{ top: number; left: number }>({ top: 0, left: 0 });
  const containerRef = useRef<HTMLDivElement>(null);
  const popoverRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    setText(isoToDisplay(value));
    if (value) {
      const parsed = parseISO(value);
      if (isValid(parsed)) setCursor(parsed);
    }
  }, [value]);

  const openCalendar = () => {
    if (disabled) return;
    if (containerRef.current) {
      const rect = containerRef.current.getBoundingClientRect();
      const left = Math.min(rect.left, Math.max(8, window.innerWidth - 280));
      const top = Math.min(rect.bottom + 4, Math.max(8, window.innerHeight - 340));
      setPopoverPos({ top, left });
    }
    setCursor(value ? parseISO(value) : new Date());
    setOpen(true);
  };

  useEffect(() => {
    if (!open) return;
    const onPointerDown = (e: MouseEvent) => {
      if (
        !popoverRef.current?.contains(e.target as Node) &&
        !containerRef.current?.contains(e.target as Node)
      ) {
        setOpen(false);
      }
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
      } else if (e.key === 'ArrowRight') {
        e.preventDefault();
        setCursor((c) => addDays(c, 1));
      } else if (e.key === 'ArrowLeft') {
        e.preventDefault();
        setCursor((c) => addDays(c, -1));
      } else if (e.key === 'ArrowDown') {
        e.preventDefault();
        setCursor((c) => addDays(c, 7));
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        setCursor((c) => addDays(c, -7));
      } else if (e.key === 'PageUp') {
        e.preventDefault();
        setCursor((c) => addMonths(c, -1));
      } else if (e.key === 'PageDown') {
        e.preventDefault();
        setCursor((c) => addMonths(c, 1));
      } else if (e.key === 'Enter') {
        e.preventDefault();
        selectDate(cursor);
      }
    };

    window.addEventListener('mousedown', onPointerDown);
    window.addEventListener('keydown', onKeyDown);
    return () => {
      window.removeEventListener('mousedown', onPointerDown);
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [open, cursor]);

  const selectDate = (d: Date) => {
    const iso = format(d, 'yyyy-MM-dd');
    onChange(iso);
    setText(format(d, 'dd.MM.yyyy'));
    setOpen(false);
  };

  const handleBlur = () => {
    if (!text.trim()) {
      onChange(null);
      setText('');
      return;
    }
    const parsedIso = parseFlexibleDate(text);
    if (parsedIso) {
      onChange(parsedIso);
      setText(isoToDisplay(parsedIso));
    } else {
      // Neispravan unos briše vrijednost umjesto da zadrži staru koja se ne vidi
      onChange(null);
      setText('');
    }
  };

  // Mreža dana: sedmica počinje ponedjeljkom
  const monthStart = startOfMonth(cursor);
  const monthEnd = endOfMonth(cursor);
  const gridStart = startOfWeek(monthStart, { weekStartsOn: 1 });
  const gridEnd = endOfWeek(monthEnd, { weekStartsOn: 1 });
  const days: Date[] = [];
  for (let d = gridStart; d <= gridEnd; d = addDays(d, 1)) {
    days.push(d);
  }

  const selectedDate = value ? parseISO(value) : null;
  const today = new Date();

  return (
    <div ref={containerRef} className="flex items-center gap-1">
      <input
        id={id}
        type="text"
        inputMode="numeric"
        value={text}
        disabled={disabled}
        placeholder={placeholder}
        onChange={(e) => setText(e.target.value)}
        onBlur={handleBlur}
        className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink tabular placeholder:text-ink-faint disabled:bg-surface-2"
      />
      <button
        type="button"
        disabled={disabled}
        onClick={() => (open ? setOpen(false) : openCalendar())}
        aria-label="Otvori kalendar"
        title="Otvori kalendar"
        className="rounded border border-rule-strong bg-surface px-2 py-1.5 text-sm text-ink-soft hover:bg-surface-2 hover:text-ink disabled:opacity-50 cursor-pointer"
      >
        📅
      </button>

      {open &&
        createPortal(
          <div
            ref={popoverRef}
            style={{ top: popoverPos.top, left: popoverPos.left }}
            className="fixed z-50 w-68 rounded border border-rule-strong bg-surface p-3 shadow-md"
          >
            <div className="mb-2 flex items-center justify-between">
              <button
                type="button"
                onClick={() => setCursor((c) => addMonths(c, -1))}
                aria-label="Prethodni mjesec"
                title="Prethodni mjesec"
                className="rounded px-2 py-1 text-xs text-ink-soft hover:bg-surface-2 cursor-pointer"
              >
                ◀
              </button>
              <span className="text-sm font-semibold text-ink">
                {MONTHS[cursor.getMonth()]} {cursor.getFullYear()}
              </span>
              <button
                type="button"
                onClick={() => setCursor((c) => addMonths(c, 1))}
                aria-label="Sljedeći mjesec"
                title="Sljedeći mjesec"
                className="rounded px-2 py-1 text-xs text-ink-soft hover:bg-surface-2 cursor-pointer"
              >
                ▶
              </button>
            </div>

            <div className="mb-1 grid grid-cols-7 text-center text-xs font-semibold text-ink-faint">
              {WEEKDAYS.map((w) => (
                <div key={w} className="py-1">{w}</div>
              ))}
            </div>

            <div className="grid grid-cols-7 gap-0.5 text-center text-xs tabular">
              {days.map((day) => {
                const inMonth = isSameMonth(day, cursor);
                const isSelected = selectedDate ? isSameDay(day, selectedDate) : false;
                const isFocused = isSameDay(day, cursor);
                const isToday = isSameDay(day, today);
                const weekendOrHoliday = isWeekend(day) || isHoliday(day);
                const holiday = isHoliday(day);

                return (
                  <button
                    key={day.toISOString()}
                    type="button"
                    onClick={() => selectDate(day)}
                    className={`relative flex h-8 flex-col items-center justify-center rounded cursor-pointer ${
                      isSelected
                        ? 'bg-accent text-on-accent font-semibold'
                        : isFocused
                          ? 'bg-accent-wash text-accent-ink font-semibold'
                          : weekendOrHoliday
                            ? 'bg-surface-2 text-ink-soft hover:bg-accent-wash'
                            : 'text-ink hover:bg-surface-2'
                    } ${!inMonth ? 'opacity-40' : ''} ${isToday && !isSelected ? 'ring-1 ring-accent' : ''}`}
                  >
                    <span>{day.getDate()}</span>
                    {holiday && (
                      <span className="h-1 w-1 rounded-full bg-warn" aria-label="Praznik" />
                    )}
                  </button>
                );
              })}
            </div>

            <div className="mt-2.5 flex items-center justify-between gap-1 border-t border-rule pt-2">
              <button
                type="button"
                onClick={() => selectDate(today)}
                className="rounded border border-rule px-2 py-1 text-xs text-ink-soft hover:bg-surface-2 cursor-pointer"
              >
                danas
              </button>
              <button
                type="button"
                onClick={() => selectDate(addDays(selectedDate ?? today, 1))}
                className="rounded border border-rule px-2 py-1 text-xs text-ink-soft hover:bg-surface-2 cursor-pointer"
              >
                +1 d
              </button>
              <button
                type="button"
                onClick={() => selectDate(addDays(selectedDate ?? today, 7))}
                className="rounded border border-rule px-2 py-1 text-xs text-ink-soft hover:bg-surface-2 cursor-pointer"
              >
                +7 d
              </button>
            </div>
          </div>,
          document.body
        )}
    </div>
  );
}
