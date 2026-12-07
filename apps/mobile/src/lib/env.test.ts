import { resolveApiBaseUrl } from './env';

describe('API address', () => {
  it('uses the explicit address when set', () => {
    expect(resolveApiBaseUrl('https://api.example.com/', '192.168.1.20:8081', 'ios')).toBe('https://api.example.com');
  });

  it("uses the dev PC's address that Expo Go loaded the app from", () => {
    expect(resolveApiBaseUrl(undefined, '192.168.1.20:8081', 'android')).toBe('http://192.168.1.20:5080');
  });

  it('falls back to the emulator / simulator host', () => {
    expect(resolveApiBaseUrl(undefined, undefined, 'android')).toBe('http://10.0.2.2:5080');
    expect(resolveApiBaseUrl(undefined, undefined, 'ios')).toBe('http://localhost:5080');
  });
});
