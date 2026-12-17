import { describe, expect, it } from 'vitest';
import { createLiveConnection } from './index';

describe('live connection', () => {
  it('points at the hub, with the kiosk token in the query when there is one', () => {
    const user = createLiveConnection({ baseUrl: 'https://api.test', getAccessToken: () => 'token' });
    const kiosk = createLiveConnection({ baseUrl: 'https://api.test', kioskToken: 'g.d.secret' });
    expect((user as unknown as { baseUrl: string }).baseUrl).toBe('https://api.test/hubs/live');
    expect((kiosk as unknown as { baseUrl: string }).baseUrl).toBe('https://api.test/hubs/live?kiosk_token=g.d.secret');
  });
});

describe('what a hint makes stale', () => {
  it('refreshes only the matching data', async () => {
    const { staleAfter } = await import('./index');
    expect(staleAfter('BookingUpdated', ['/api/v1/gyms/g/me/bookings'])).toBe(true);
    expect(staleAfter('SpotsChanged', ['/api/v1/gyms/g/class-sessions/cs-1'])).toBe(true);
    expect(staleAfter('AppointmentUpdated', ['/api/v1/gyms/g/appointments', { providerGymUserId: 'p' }])).toBe(true);
    expect(staleAfter('NotificationCreated', ['/api/v1/me/notifications/unread-count'])).toBe(true);
    expect(staleAfter('MessageReceived', ['/api/v1/gyms/g/conversations/c-1/messages'])).toBe(true);
    expect(staleAfter('MessageRead', ['/api/v1/gyms/g/inbox'])).toBe(true);
    expect(staleAfter('MessageReceived', ['/api/v1/gyms/g/class-sessions'])).toBe(false);
    expect(staleAfter('CheckInRecorded', ['/api/v1/gyms/g/checkins', { locationId: 'l' }])).toBe(true);
    expect(staleAfter('OccupancyChanged', ['/api/v1/gyms/g/locations/l/occupancy'])).toBe(true);
    expect(staleAfter('BookingUpdated', ['/api/v1/gyms/g/me/plans'])).toBe(false);
    expect(staleAfter('NotificationCreated', ['/api/v1/gyms/g/me/bookings'])).toBe(false);
    expect(staleAfter('CheckInRecorded', ['/api/v1/gyms/g/checkins/services'])).toBe(false);
  });
});
