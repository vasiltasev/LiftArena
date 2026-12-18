import { reachableStorageUrl, resolveApiBaseUrl } from './env';

describe('API address', () => {
  it('uses the explicit address when set', () => {
    expect(resolveApiBaseUrl('https://api.example.com/', '192.168.1.20:8081', 'ios')).toBe('https://api.example.com');
  });

  it("uses the dev PC's address that Expo Go loaded the app from", () => {
    expect(resolveApiBaseUrl(undefined, '192.168.1.20:8081', 'android')).toBe('http://192.168.1.20:5080');
  });

  it('refuses to guess in a release build', () => {
    expect(() => resolveApiBaseUrl(undefined, undefined, 'android', false)).toThrow(/EXPO_PUBLIC_API_URL/);
    expect(resolveApiBaseUrl('https://api.example.com', undefined, 'android', false)).toBe('https://api.example.com');
  });

  it('falls back to the emulator / simulator host', () => {
    expect(resolveApiBaseUrl(undefined, undefined, 'android')).toBe('http://10.0.2.2:5080');
    expect(resolveApiBaseUrl(undefined, undefined, 'ios')).toBe('http://localhost:5080');
  });
});

describe('storage links in development', () => {
  it("points local Azurite links at the dev PC's address, keeping the signature", () => {
    expect(reachableStorageUrl('http://127.0.0.1:10000/devstoreaccount1/profile-photos/u/p?sig=a%2Bb', 'http://192.168.1.20:5080')).toBe(
      'http://192.168.1.20:10000/devstoreaccount1/profile-photos/u/p?sig=a%2Bb',
    );
  });

  it('leaves real storage links alone', () => {
    const url = 'https://liftarena.blob.core.windows.net/profile-photos/u/p?sig=x';
    expect(reachableStorageUrl(url, 'http://192.168.1.20:5080')).toBe(url);
  });
});
