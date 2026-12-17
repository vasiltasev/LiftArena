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
