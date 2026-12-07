import AsyncStorage from '@react-native-async-storage/async-storage';
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';

/**
 * Which gym the member is using right now. One app serves every gym: the member picks one (gym discovery and
 * joining come in #27), the app remembers it, sends it with gym requests and re-themes itself.
 */
export interface SelectedGym {
  id: string;
  slug: string;
  name: string;
}

interface SelectedGymContextValue {
  gym: SelectedGym | null;
  /** False until the remembered gym has been read from storage (the splash screen stays up until then). */
  ready: boolean;
  selectGym: (gym: SelectedGym) => Promise<void>;
  clearGym: () => Promise<void>;
}

const storageKey = 'liftarena.selectedGym';
const SelectedGymContext = createContext<SelectedGymContextValue | null>(null);

export function SelectedGymProvider({ children }: { children: ReactNode }) {
  const [gym, setGym] = useState<SelectedGym | null>(null);
  const [ready, setReady] = useState(false);

  useEffect(() => {
    AsyncStorage.getItem(storageKey)
      .then((raw) => setGym(raw ? (JSON.parse(raw) as SelectedGym) : null))
      .catch(() => setGym(null))
      .finally(() => setReady(true));
  }, []);

  const selectGym = useCallback(async (next: SelectedGym) => {
    setGym(next);
    await AsyncStorage.setItem(storageKey, JSON.stringify(next)).catch(() => undefined);
  }, []);

  const clearGym = useCallback(async () => {
    setGym(null);
    await AsyncStorage.removeItem(storageKey).catch(() => undefined);
  }, []);

  const value = useMemo(() => ({ gym, ready, selectGym, clearGym }), [gym, ready, selectGym, clearGym]);
  return <SelectedGymContext value={value}>{children}</SelectedGymContext>;
}

export function useSelectedGym(): SelectedGymContextValue {
  const context = useContext(SelectedGymContext);
  if (!context) {
    throw new Error('useSelectedGym must be used inside SelectedGymProvider');
  }
  return context;
}
