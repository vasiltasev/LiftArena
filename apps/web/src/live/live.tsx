import { useQueryClient } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useState, useSyncExternalStore, type ReactNode } from 'react';
import { createLiveConnection, liveEvents, staleAfter, startLive, HubConnectionState, type HubConnection, type LiveEvent } from '@liftarena/shared/live';
import { ensureAccessToken, isSignedIn, subscribe } from '@/auth/session';
import { apiBaseUrl } from '@/lib/env';

type LiveState = 'connected' | 'reconnecting' | 'disconnected';

const LiveContext = createContext<{ connection: HubConnection | null; state: LiveState }>({ connection: null, state: 'disconnected' });

/**
 * The live connection while someone is signed in (#169). After a dropped connection comes back, every query refetches
 * (hints may have been missed); screens use `useLiveEvent` / `useWatch` (#170).
 */
export function LiveProvider({ children, kioskToken, enabled = true }: { children: ReactNode; kioskToken?: string; enabled?: boolean }) {
  const queryClient = useQueryClient();
  const signedIn = useSyncExternalStore(subscribe, isSignedIn);
  const active = enabled && (signedIn || Boolean(kioskToken));
  const [live, setLive] = useState<{ connection: HubConnection | null; state: LiveState }>({ connection: null, state: 'disconnected' });

  useEffect(() => {
    if (!active) return;
    const abort = new AbortController();
    const connection = createLiveConnection({
      baseUrl: apiBaseUrl,
      getAccessToken: kioskToken ? undefined : ensureAccessToken,
      kioskToken,
      onReconnected: () => void queryClient.invalidateQueries(),
      onStateChange: (state) => setLive({ connection, state }),
    });
    // Every hint refreshes the cached data it makes stale (#170), whatever screen shows it.
    for (const event of liveEvents) {
      connection.on(event, () => void queryClient.invalidateQueries({ predicate: (query) => staleAfter(event, query.queryKey) }));
    }
    void startLive(connection, abort.signal).then(() => {
      if (connection.state === HubConnectionState.Connected) setLive({ connection, state: 'connected' });
    });
    return () => {
      abort.abort();
      setLive({ connection: null, state: 'disconnected' });
      void connection.stop();
    };
  }, [active, kioskToken, queryClient]);

  return <LiveContext.Provider value={live}>{children}</LiveContext.Provider>;
}

export function useLiveState(): LiveState {
  return useContext(LiveContext).state;
}

/** Runs `handler` for each hint of this kind while mounted. */
export function useLiveEvent(event: LiveEvent, handler: (payload: Record<string, string>) => void): void {
  const { connection } = useContext(LiveContext);
  useEffect(() => {
    if (!connection) return;
    connection.on(event, handler);
    return () => connection.off(event, handler);
  }, [connection, event, handler]);
}

/** Joins a group (WatchSession / WatchOccupancy / WatchFrontDesk) while mounted, again after every reconnect. */
export function useWatch(method: 'Session' | 'Occupancy' | 'FrontDesk', gymId: string | undefined, id: string | undefined): void {
  const { connection, state } = useContext(LiveContext);
  useEffect(() => {
    if (!connection || state !== 'connected' || !gymId || !id) return;
    void connection.invoke(`Watch${method}`, gymId, id).catch(() => undefined);
    return () => void connection.invoke(`Unwatch${method}`, id).catch(() => undefined);
  }, [connection, state, method, gymId, id]);
}

/** The gym's shared message inbox (#186): desk screens get every new message there live. The server checks the role. */
export function useWatchInbox(gymId: string | undefined): void {
  const { connection, state } = useContext(LiveContext);
  useEffect(() => {
    if (!connection || state !== 'connected' || !gymId) return;
    void connection.invoke('WatchInbox', gymId).catch(() => undefined);
    return () => void connection.invoke('UnwatchInbox', gymId).catch(() => undefined);
  }, [connection, state, gymId]);
}
