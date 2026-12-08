import { useSyncExternalStore } from 'react';
import type { MyGymResponse } from '@liftarena/shared/api';

/**
 * Which of the user's gyms the dashboard shows. One account can work at several gyms (or own one and train at
 * another); the choice is remembered per browser. Switching needs no new login: the JWT carries only the user, and
 * the gym comes from the URL of each request (/gyms/{gymId}/...), checked by the API every time.
 */
const storageKey = 'liftarena.currentGym';
const listeners = new Set<() => void>();

function read(): string | null {
  try {
    return localStorage.getItem(storageKey);
  } catch {
    return null;
  }
}

export function setCurrentGym(gymId: string): void {
  try {
    localStorage.setItem(storageKey, gymId);
  } catch {
    // storage blocked: the choice lasts until reload
  }
  listeners.forEach((listener) => listener());
}

export function clearCurrentGym(): void {
  try {
    localStorage.removeItem(storageKey);
  } catch {
    // ignore
  }
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** The remembered gym if the user still belongs to it, otherwise their first gym (or none). */
export function useCurrentGym(gyms: MyGymResponse[] | undefined): MyGymResponse | undefined {
  const storedId = useSyncExternalStore(subscribe, read, read);
  if (!gyms || gyms.length === 0) {
    return undefined;
  }
  return gyms.find((gym) => gym.gymId === storedId) ?? gyms[0];
}

/** Roles that use the web dashboard (members use the mobile app; their web portal is Phase 5). */
export const dashboardRoles = ['Owner', 'Manager', 'FrontDesk'] as const;

export function worksAtDesk(gym: MyGymResponse): boolean {
  return gym.roles.some((role) => (dashboardRoles as readonly string[]).includes(role));
}
