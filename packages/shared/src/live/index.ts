import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';

/** Hints the server sends (#169, api-design "SignalR hub"): names only; the apps refetch from the REST API. */
export type LiveEvent =
  | 'NotificationCreated'
  | 'BookingUpdated'
  | 'AppointmentUpdated'
  | 'SpotsChanged'
  | 'OccupancyChanged'
  | 'CheckInRecorded'
  | 'MessageReceived'
  | 'MessageRead';

/** Every hint, for providers that subscribe to all of them. */
export const liveEvents: readonly LiveEvent[] = [
  'NotificationCreated',
  'BookingUpdated',
  'AppointmentUpdated',
  'SpotsChanged',
  'CheckInRecorded',
  'OccupancyChanged',
  'MessageReceived',
  'MessageRead',
];

export interface LiveOptions {
  /** The API's base address ('' = same origin, as the web app behind its proxy). */
  baseUrl: string;
  /** The current access token (refreshed by the caller); a kiosk passes `kioskToken` instead. */
  getAccessToken?: () => Promise<string | null | undefined> | string | null | undefined;
  kioskToken?: string;
  /** Called after a dropped connection comes back: refetch everything shown (hints may have been missed). */
  onReconnected?: () => void;
  onStateChange?: (state: 'connected' | 'reconnecting' | 'disconnected') => void;
}

/**
 * One live connection to `/hubs/live`, reconnecting by itself (0, 2, 5, 10, 30 s, then every 30 s). The access token
 * goes in the query string, which the API accepts only on the hub (WebSockets can't send headers from browsers).
 */
export function createLiveConnection(options: LiveOptions): HubConnection {
  const query = options.kioskToken ? `?kiosk_token=${encodeURIComponent(options.kioskToken)}` : '';
  const connection = new HubConnectionBuilder()
    .withUrl(`${options.baseUrl}/hubs/live${query}`, {
      accessTokenFactory: options.getAccessToken ? async () => (await options.getAccessToken!()) ?? '' : undefined,
    })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => [0, 2000, 5000, 10000][ctx.previousRetryCount] ?? 30000 })
    .configureLogging(LogLevel.Warning)
    .build();
  connection.onreconnecting(() => options.onStateChange?.('reconnecting'));
  connection.onreconnected(() => {
    options.onStateChange?.('connected');
    options.onReconnected?.();
  });
  connection.onclose(() => options.onStateChange?.('disconnected'));
  return connection;
}

/** Starts the connection, retrying the first connect too (the API may be waking up), until `signal` aborts. */
export async function startLive(connection: HubConnection, signal: AbortSignal): Promise<void> {
  for (let attempt = 0; !signal.aborted && connection.state === HubConnectionState.Disconnected; attempt++) {
    try {
      await connection.start();
      return;
    } catch {
      await new Promise((resolve) => setTimeout(resolve, Math.min(30000, 1000 * 2 ** attempt)));
    }
  }
}

export { HubConnectionState, type HubConnection };

/**
 * Which cached API data a hint makes stale (#170): personal hints refresh the matching lists wherever they're shown,
 * group hints the screen watching them. Query keys are the generated client's URLs (`/api/v1/...`).
 */
export function staleAfter(event: LiveEvent, queryKey: readonly unknown[]): boolean {
  const url = typeof queryKey[0] === 'string' ? queryKey[0] : '';
  switch (event) {
    case 'BookingUpdated':
    case 'SpotsChanged':
      return /\/(class-sessions|me\/bookings|me\/waitlist)/.test(url);
    case 'AppointmentUpdated':
      return /\/(appointments|me\/appointments|providers\/[^/]+\/slots)/.test(url);
    case 'NotificationCreated':
      return /\/me\/notifications/.test(url);
    case 'CheckInRecorded':
      return /\/checkins(\?|$)|\/occupancy/.test(url);
    case 'OccupancyChanged':
      return /\/occupancy/.test(url);
    case 'MessageReceived':
    case 'MessageRead':
      return /\/(conversations|inbox)/.test(url);
  }
}
