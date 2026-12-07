/**
 * The one place every API request goes through. Each app configures it once at startup (base URL, how to get the
 * login token, the current language); the generated client calls `apiFetch` for every endpoint.
 */

/** RFC 7807 ProblemDetails as the API returns it, with LiftArena's machine-readable `code`. */
export interface ProblemDetails {
  type?: string | null;
  title?: string | null;
  status?: number | null;
  detail?: string | null;
  code?: string;
  traceId?: string;
  /** Validation errors: field → error codes (e.g. { slug: ["tenancy.slug_invalid"] }). */
  errors?: Record<string, string[]>;
}

/** A failed request. `code` is what the apps translate (see i18n `errors.*`). */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly fieldErrors: Record<string, string[]>;
  readonly traceId: string | undefined;

  constructor(status: number, problem: ProblemDetails | undefined) {
    const code = problem?.code ?? (status === 0 ? 'common.network_error' : 'common.unexpected_error');
    super(problem?.detail ?? problem?.title ?? code);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.fieldErrors = problem?.errors ?? {};
    this.traceId = problem?.traceId;
  }
}

/** Orval uses this as the error type of every generated hook: failures are always ApiError. */
// eslint-disable-next-line @typescript-eslint/no-unused-vars -- Orval requires the generic parameter
export type ErrorType<_Error> = ApiError;

export interface ApiConfig {
  /** e.g. http://localhost:5080 (web dev) or the deployed API. No trailing slash. */
  baseUrl: string;
  /** Current access token, or null when signed out. Web keeps it in memory, mobile in SecureStore (ADR 0007). */
  getAccessToken?: () => string | null | Promise<string | null>;
  /** Current UI language, sent as Accept-Language so server messages match. */
  getLanguage?: () => string;
  /** Called on 401, e.g. to refresh the token (#19) or go to the login screen. */
  onUnauthorized?: (error: ApiError) => void;
}

let config: ApiConfig = { baseUrl: '' };

export function configureApi(next: ApiConfig): void {
  config = { ...next, baseUrl: next.baseUrl.replace(/\/+$/, '') };
}

export async function apiFetch<T>(url: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');

  const language = config.getLanguage?.();
  if (language) {
    headers.set('Accept-Language', language);
  }

  const token = await config.getAccessToken?.();
  if (token) {
    headers.set('Authorization', `Bearer ${token}`);
  }

  let response: Response;
  try {
    response = await fetch(`${config.baseUrl}${url}`, { ...init, headers });
  } catch {
    throw new ApiError(0, undefined); // offline, DNS, CORS: no response at all
  }

  if (!response.ok) {
    const error = new ApiError(response.status, await readProblem(response));
    if (response.status === 401) {
      config.onUnauthorized?.(error);
    }
    throw error;
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function readProblem(response: Response): Promise<ProblemDetails | undefined> {
  try {
    return (await response.json()) as ProblemDetails;
  } catch {
    return undefined;
  }
}
