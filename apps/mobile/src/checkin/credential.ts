import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import * as SecureStore from 'expo-secure-store';
import { getMyCheckInCredential, resetMyCheckInCredential, type CredentialResponse } from '@liftarena/shared/api';
import { fromBase64Url } from './code';

/**
 * The QR secret per gym (#40), kept in SecureStore (Keychain / Keystore) so codes can be made offline in the gym's
 * basement. Stored with the difference between the server's clock and the phone's, so a phone with a wrong clock still
 * makes codes for the right 30-second window. Removed on sign-out.
 */
export interface Credential {
  gymUserId: string;
  version: number;
  secret: Uint8Array;
  /** Server time minus phone time, in milliseconds. */
  offsetMs: number;
}

interface Stored {
  gymUserId: string;
  version: number;
  secret: string;
  offsetMs: number;
}

const indexKey = 'liftarena.checkin.gyms';
const keyFor = (gymId: string) => `liftarena.checkin.${gymId}`;

function toCredential(stored: Stored): Credential {
  return { gymUserId: stored.gymUserId, version: stored.version, secret: fromBase64Url(stored.secret), offsetMs: stored.offsetMs };
}

async function readStored(gymId: string): Promise<Credential | null> {
  const text = await SecureStore.getItemAsync(keyFor(gymId));
  return text ? toCredential(JSON.parse(text) as Stored) : null;
}

async function save(gymId: string, response: CredentialResponse): Promise<Credential> {
  const stored: Stored = {
    gymUserId: response.gymUserId,
    version: response.version,
    secret: response.secret,
    offsetMs: new Date(response.serverTime).getTime() - Date.now(),
  };
  await SecureStore.setItemAsync(keyFor(gymId), JSON.stringify(stored));
  const gyms = new Set<string>(JSON.parse((await SecureStore.getItemAsync(indexKey)) ?? '[]') as string[]);
  if (!gyms.has(gymId)) {
    gyms.add(gymId);
    await SecureStore.setItemAsync(indexKey, JSON.stringify([...gyms]));
  }
  return toCredential(stored);
}

/** Forgets every gym's secret (sign-out, account deletion). */
export async function forgetCredentials(): Promise<void> {
  const gyms = JSON.parse((await SecureStore.getItemAsync(indexKey)) ?? '[]') as string[];
  await Promise.all([...gyms.map((gymId) => SecureStore.deleteItemAsync(keyFor(gymId))), SecureStore.deleteItemAsync(indexKey)]);
}

const queryKey = (gymId: string) => ['checkin-credential', gymId] as const;

/**
 * The stored secret right away (works offline), then a fresh one from the API when there's a connection: the desk may
 * have reset the code since. If the API can't be reached, the stored secret keeps working.
 */
export function useCredential(gymId: string) {
  const stored = useQuery({
    queryKey: [...queryKey(gymId), 'stored'],
    queryFn: () => readStored(gymId),
    enabled: Boolean(gymId),
    staleTime: Infinity,
  });
  const fresh = useQuery({
    queryKey: queryKey(gymId),
    queryFn: async () => save(gymId, await getMyCheckInCredential(gymId)),
    enabled: Boolean(gymId),
    staleTime: 5 * 60_000,
    retry: false,
  });
  return {
    credential: fresh.data ?? stored.data ?? null,
    isPending: stored.isPending || (fresh.isPending && !stored.data),
    error: !fresh.data && !stored.data ? fresh.error : null,
    refetch: () => void fresh.refetch(),
  };
}

/** "Reset my QR code" (lost or replaced phone): codes from the old secret stop working everywhere. */
export function useResetCredential(gymId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async () => save(gymId, await resetMyCheckInCredential(gymId)),
    onSuccess: (credential) => queryClient.setQueryData(queryKey(gymId), credential),
  });
}
