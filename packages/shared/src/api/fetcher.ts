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
  /** Extra facts some errors carry, e.g. `at` (when) for scheduling.space_taken. */
  [extension: string]: unknown;
}

/** A failed request. `code` is what the apps translate (see i18n `errors.*`). */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly fieldErrors: Record<string, string[]>;
  readonly traceId: string | undefined;
  /** The whole ProblemDetails, for errors with extra facts (e.g. `at` of scheduling.space_taken). */
  readonly problem: ProblemDetails | undefined;

  constructor(status: number, problem: ProblemDetails | undefined) {
    const code = problem?.code ?? (status === 0 ? 'common.network_error' : 'common.unexpected_error');
    super(problem?.detail ?? problem?.title ?? code);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.fieldErrors = problem?.errors ?? {};
    this.traceId = problem?.traceId;
    this.problem = problem;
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
  /**
   * Called once when a request that carried a token gets 401 (the access token expired). Concurrent 401s share one
   * refresh (see below). "refreshed": the request is retried once with the new token. "signedOut": the server refused
   * the refresh token, the session is over. "unavailable": offline, server error or rate limit; nothing is known about
   * the session, so the tokens are kept and the request fails like any network error.
   */
  refreshAccessToken?: () => Promise<RefreshOutcome>;
  /**
   * Called when a signed-in request gets a 401 that a refresh couldn't fix (the session is over), e.g. to clear the
   * session and go to the sign-in screen. Never for requests without a token (a wrong password at login is a 401 too).
   */
  onUnauthorized?: (error: ApiError) => void;
}

export type RefreshOutcome = 'refreshed' | 'signedOut' | 'unavailable';

export interface RefreshedTokens {
  accessToken: string;
  refreshToken: string;
}

export type RefreshResult = { outcome: 'refreshed'; tokens: RefreshedTokens } | { outcome: 'signedOut' | 'unavailable' };

/**
 * POST /auth/refresh with plain fetch (not apiFetch: a 401 here must not trigger another refresh). Only an answer
 * from the server that refuses the token (401, or 400 for a malformed one) means the session is over. No answer,
 * 5xx or 429 says nothing about the session: signing the person out then would log out a member with weak signal at
 * the gym, so the caller keeps the tokens and tries again with the next request.
 */
export async function exchangeRefreshToken(baseUrl: string, refreshToken: string): Promise<RefreshResult> {
  let response: Response;
  try {
    response = await fetch(`${baseUrl.replace(/\/+$/, '')}/api/v1/auth/refresh`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify({ refreshToken }),
    });
  } catch {
    return { outcome: 'unavailable' };
  }

  if (response.status === 401 || response.status === 400) {
    return { outcome: 'signedOut' };
  }

  if (!response.ok) {
    return { outcome: 'unavailable' };
  }

  try {
    return { outcome: 'refreshed', tokens: (await response.json()) as RefreshedTokens };
  } catch {
    return { outcome: 'unavailable' }; // cut-off answer: the server will accept this token again (grace period)
  }
}

let config: ApiConfig = { baseUrl: '' };

export function configureApi(next: ApiConfig): void {
  config = { ...next, baseUrl: next.baseUrl.replace(/\/+$/, '') };
}

export async function apiFetch<T>(url: string, init: RequestInit = {}): Promise<T> {
  let response = await send(url, init);

  if (response.status === 401 && response.sentToken && config.refreshAccessToken) {
    const outcome = await refreshOnce();
    if (outcome === 'refreshed') {
      response = await send(url, init); // retried once with the new token; a second 401 is final
    } else if (outcome === 'unavailable') {
      throw new ApiError(0, undefined); // couldn't refresh right now: a network error, the session is untouched
    }
  }

  if (!response.ok) {
    const error = new ApiError(response.status, await readProblem(response));
    if (response.status === 401 && response.sentToken) {
      config.onUnauthorized?.(error);
    }
    throw error;
  }

  // 204 = "nothing there" (no open cash drawer, no open workout). null, not undefined: TanStack Query treats a query
  // that returns undefined as failed, which hid "Open the cash drawer first" and the drawer's open form.
  if (response.status === 204) {
    return null as T;
  }

  // Files (a timesheet as CSV, #131) come back as a Blob the page can save; everything else is JSON.
  if (response.headers.get('Content-Type')?.startsWith('text/csv')) {
    return (await response.blob()) as T;
  }

  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/**
 * Five requests failing with 401 at the same moment must cause one refresh, not five: with rotation every refresh
 * invalidates the previous refresh token, so parallel refreshes would trip the server's reuse detection and sign the
 * device out. All callers wait for the same promise.
 */
let refreshing: Promise<RefreshOutcome> | null = null;

function refreshOnce(): Promise<RefreshOutcome> {
  refreshing ??= config.refreshAccessToken!()
    .catch((): RefreshOutcome => 'unavailable')
    .finally(() => {
      refreshing = null;
    });
  return refreshing;
}

async function send(url: string, init: RequestInit): Promise<Response & { sentToken: boolean }> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');

  const language = config.getLanguage?.();
  if (language) {
    headers.set('Accept-Language', language);
  }

  // A caller with its own credentials (a kiosk's "Authorization: Kiosk ...") keeps them: no user token is added, and a
  // 401 then means "this kiosk was revoked", not "refresh the user's session".
  const token = headers.has('Authorization') ? null : await config.getAccessToken?.();
  if (token) {
    headers.set('Authorization', `Bearer ${token}`);
  }

  let response: Response;
  try {
    response = await fetch(`${config.baseUrl}${url}`, { ...init, headers });
  } catch {
    throw new ApiError(0, undefined); // offline, DNS, CORS: no response at all
  }

  return Object.assign(response, { sentToken: Boolean(token) });
}

async function readProblem(response: Response): Promise<ProblemDetails | undefined> {
  try {
    return (await response.json()) as ProblemDetails;
  } catch {
    return undefined;
  }
}
