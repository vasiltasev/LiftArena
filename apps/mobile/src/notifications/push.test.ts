import { routeFor } from './push';

describe('push notification links', () => {
  it('open the screen each notification is about', () => {
    expect(routeFor('class/cs-1')).toEqual({ pathname: '/class/[id]', params: { id: 'cs-1' } });
    expect(routeFor('membership/mp-1')).toEqual({ pathname: '/membership/[id]', params: { id: 'mp-1' } });
    expect(routeFor('staff/roster/cs-2')).toEqual({ pathname: '/staff/roster/[id]', params: { id: 'cs-2' } });
    expect(routeFor('appointments')).toBe('/appointments');
    expect(routeFor('requests')).toBe('/requests');
  });

  it('ignore links the app has no screen for', () => {
    expect(routeFor('settings/subscription')).toBeNull();
    expect(routeFor(undefined)).toBeNull();
    expect(routeFor('class')).toBeNull();
  });
});
