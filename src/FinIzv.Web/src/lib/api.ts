/**
 * API klijent sa RFC 7807 ProblemDetails obradom, mapiranjem poruka po kodu i X-Correlation-Id praćenjem.
 */
export class ApiError extends Error {
  status: number;
  code: string;
  correlationId?: string;

  constructor(status: number, code: string, message: string, correlationId?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.correlationId = correlationId;
  }
}

const MESSAGES_BY_CODE: Record<string, string> = {
  SESSION_EXPIRED: 'Sesija je istekla — prijavite se ponovo.',
  INVALID_CREDENTIALS: 'Neispravan e-mail ili lozinka.',
  FORBIDDEN: 'Nemate pravo za ovu radnju.',
  TENANT_CODE_EXISTS: 'Šifra firme već postoji — izaberite drugu.',
  TENANT_JIB_EXISTS: 'JIB već postoji u registru firmi.',
  TENANT_NOT_FOUND: 'Firma nije pronađena.',
  TOKEN_LIMIT_REACHED: 'Dosegnut je limit od 10 aktivnih tokena. Opozovite neki stari token.',
  PASSWORD_CHANGE_REQUIRED: 'Prije nastavka rada morate promijeniti lozinku.',
  INTERNAL_SERVER_ERROR: 'Došlo je do neočekivane greške na serveru. Pokušajte ponovo.',
};

type SessionExpiredListener = () => void;
let onSessionExpired: SessionExpiredListener | null = null;

export function registerSessionExpiredHandler(handler: SessionExpiredListener) {
  onSessionExpired = handler;
}

export async function apiFetch<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(path, {
      credentials: 'same-origin',
      ...init,
      headers: {
        ...(init?.body && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
        ...init?.headers,
      },
    });
  } catch {
    throw new ApiError(0, 'NETWORK_ERROR', 'Nije moguće uspostaviti vezu sa serverom. Provjerite mrežu i pokušajte ponovo.');
  }

  const headerCorrId = response.headers.get('X-Correlation-Id') ?? undefined;

  if (!response.ok) {
    let code = `HTTP_${response.status}`;
    let detail = 'Zahtjev nije uspio. Pokušajte ponovo.';
    let correlationId = headerCorrId;

    try {
      const problem = await response.json();
      if (problem && typeof problem === 'object') {
        if (typeof problem.code === 'string') code = problem.code;
        if (typeof problem.detail === 'string' && problem.detail.trim()) detail = problem.detail;
        if (typeof problem.correlationId === 'string') correlationId = problem.correlationId;
      }
    } catch {
      // odgovor nije JSON ProblemDetails
    }

    if (response.status === 401 && path !== '/api/v1/auth/login' && path !== '/api/v1/auth/me') {
      onSessionExpired?.();
    }

    const mapped = MESSAGES_BY_CODE[code] ?? detail;
    throw new ApiError(response.status, code, mapped, correlationId);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

/** Pravilo ponavljanja (SKILL.md 5): 4xx se ne ponavljaju, mreža i 5xx dobijaju 2 pokušaja */
export function shouldRetryQuery(failureCount: number, error: unknown): boolean {
  if (failureCount >= 2) return false;
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
    return false;
  }
  return true;
}

// Tipovi API odgovora
export interface CurrentUser {
  id: string;
  email: string;
  fullName: string;
  mustChangePassword: boolean;
  isLinkedToProfile: boolean;
  permissions: string[];
}

export type Jurisdiction = 'FBiH' | 'RS' | 'BrckoDistrikt';
export type EntitySizeCategory = 'Micro' | 'Small' | 'Medium' | 'Large';

export interface TenantItem {
  id: string;
  code: string;
  name: string;
  taxIdJib: string;
  jurisdiction: Jurisdiction;
  sizeCategory: EntitySizeCategory;
  isVatPayer: boolean;
  currency: string;
  isVip: boolean;
  isActive: boolean;
  internalNotes?: string | null;
  createdAt: string;
}

export interface McpTokenItem {
  id: string;
  name: string;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
  lastUsedAt?: string | null;
  revokedAt?: string | null;
  status: 'aktivan' | 'opozvan' | 'istekao';
}

export interface CreatedMcpToken {
  id: string;
  name: string;
  plaintextToken: string;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
}

export interface AvailableMcpTool {
  name: string;
  title: string;
  description: string;
  readOnly: boolean;
  destructive: boolean;
}

export interface McpCallItem {
  id: string;
  calledAt: string;
  userEmail: string;
  tokenName?: string | null;
  toolName: string;
  argumentsJson: string;
  durationMs: number;
  rowCount: number;
  outcome: string;
  correlationId?: string | null;
}

export interface AuditLogItem {
  id: string;
  occurredAt: string;
  userEmail?: string | null;
  tenantId?: string | null;
  entityType: string;
  entityId: string;
  action: string;
  reason?: string | null;
  changesJson?: string | null;
  correlationId?: string | null;
}
