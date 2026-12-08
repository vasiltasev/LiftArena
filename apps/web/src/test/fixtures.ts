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

/** The read endpoints every signed-in page may call. */
export function accountApi({ gyms = [ironPeak], profile = me }: { gyms?: MyGymResponse[]; profile?: MeResponse } = {}) {
  return [
    http.get(api('/api/v1/me'), () => HttpResponse.json(profile)),
    http.get(api('/api/v1/me/gyms'), () => HttpResponse.json(gyms)),
    http.get(api('/api/v1/me/sessions'), () => HttpResponse.json(sessions)),
  ];
}
