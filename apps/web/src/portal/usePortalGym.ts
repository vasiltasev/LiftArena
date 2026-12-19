import { useEffect, useSyncExternalStore } from 'react';
import { useGetMyGyms, useGetPublicGym, type MyGymResponse } from '@liftarena/shared/api';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Which gym the member portal shows (#208): the remembered one if the person is a member there, else their first gym
 * as a member. Kept apart from the dashboard's choice, so someone who owns gym A and trains at gym B sees A in the
 * dashboard and B here. The gym's colours come from its public page (members can't read the staff's branding settings).
 */
const storageKey = 'liftarena.portalGym';
const listeners = new Set<() => void>();
const read = () => {
  try {
    return localStorage.getItem(storageKey);
  } catch {
    return null;
  }
};

export function setPortalGym(gymId: string): void {
  try {
    localStorage.setItem(storageKey, gymId);
  } catch {
    // storage blocked: the choice lasts until reload
  }
  listeners.forEach((l) => l());
}

export const isMemberGym = (gym: MyGymResponse) => gym.myStatus === 'Active' && gym.roles.includes('Member');

export function usePortalGym() {
  const gyms = useGetMyGyms();
  const stored = useSyncExternalStore(
    (listener) => (listeners.add(listener), () => listeners.delete(listener)),
    read,
    read,
  );
  const memberGyms = (gyms.data ?? []).filter(isMemberGym);
  const gym = memberGyms.find((g) => g.gymId === stored) ?? memberGyms[0];
  return { gym, memberGyms, isPending: gyms.isPending, gymId: gym?.gymId ?? '' };
}

/** Wears the gym's brand while the portal is open. */
export function usePortalBranding(slug: string | undefined): void {
  const { setBranding } = useTheme();
  const page = useGetPublicGym(slug ?? '', { query: { enabled: Boolean(slug) } });
  const branding = page.data?.branding;
  useEffect(() => {
    if (branding) {
      setBranding({ primaryColor: branding.primaryColor, secondaryColor: branding.secondaryColor, accentColor: branding.accentColor, fontFamily: branding.fontFamily });
    }
  }, [branding, setBranding]);
}
