import { http, HttpResponse } from 'msw';
import type { MeResponse, MyGymResponse, SessionResponse } from '@liftarena/shared/api';
import { startSession } from '@/auth/session';
import { api } from './server';

/** Signed in as far as the app can tell: tokens present. The fake API decides what they're worth. */
export function signedIn(): void {
  startSession({ accessToken: 'test-access', refreshToken: 'test-refresh' });
}

export const me: MeResponse = {
  id: '0190a000-0000-7000-8000-0000000000a1',
  email: 'ana@example.com',
  emailConfirmed: true,
  firstName: 'Ana',
  lastName: 'Petrova',
  phoneNumber: '+38970123456',
  dateOfBirth: '1998-04-21',
  gender: 'Female',
  emergencyContactName: null,
  emergencyContactPhone: null,
  preferredLanguage: 'en',
  photoUrl: null,
  isPlatformAdmin: false,
  isDemo: false,
};

export const ironPeak: MyGymResponse = {
  gymId: '0190a000-0000-7000-8000-000000000001',
  slug: 'iron-peak',
  name: 'Iron Peak',
  gymStatus: 'Active',
  myStatus: 'Active',
  roles: ['Owner'],
  homeLocationId: null,
};

export const zenFlow: MyGymResponse = {
  gymId: '0190a000-0000-7000-8000-000000000002',
  slug: 'zen-flow',
  name: 'Zen Flow',
  gymStatus: 'Trial',
  myStatus: 'Active',
  roles: ['Member'],
  homeLocationId: null,
};

export const sessions: SessionResponse[] = [
  { id: 's-1', deviceName: 'Chrome on Windows', createdAt: '2026-12-01T10:00:00Z', lastUsedAt: '2026-12-08T09:00:00Z', current: true },
  { id: 's-2', deviceName: 'iPhone', createdAt: '2026-11-20T10:00:00Z', lastUsedAt: '2026-12-07T18:30:00Z', current: false },
];

export function brandingOf(overrides: Partial<{ primaryColor: string; secondaryColor: string; accentColor: string; fontFamily: string; version: number }> = {}) {
  return { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat', version: 7, ...overrides };
}

/** The read endpoints every signed-in page may call. */
export function accountApi({ gyms = [ironPeak], profile = me }: { gyms?: MyGymResponse[]; profile?: MeResponse } = {}) {
  return [
    http.get(api('/api/v1/me'), () => HttpResponse.json(profile)),
    http.get(api('/api/v1/me/gyms'), () => HttpResponse.json(gyms)),
    http.get(api('/api/v1/me/sessions'), () => HttpResponse.json(sessions)),
    // The dashboard asks for the current gym's access and branding on every page.
    http.get(api('/api/v1/gyms/:gymId/me'), ({ params }) =>
      HttpResponse.json({ gymId: params.gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: [] }),
    ),
    http.get(api('/api/v1/gyms/:gymId/branding'), () => HttpResponse.json(brandingOf())),
    // The top bar's bell (#171) and the account page's notification settings.
    http.get(api('/api/v1/me/notifications/unread-count'), () => HttpResponse.json({ count: 0 })),
    http.get(api('/api/v1/me/notifications'), () => HttpResponse.json({ items: [], nextCursor: null })),
    http.get(api('/api/v1/me/notification-preferences'), () => HttpResponse.json([])),
  ];
}
