import Constants from 'expo-constants';
import { Platform } from 'react-native';

/**
 * Where the API lives.
 *
 * On a real phone, "localhost" is the phone itself, not the developer's PC. Expo Go already knows the PC's address,
 * because it downloads the app's JavaScript from the dev server there (hostUri, e.g. "192.168.1.20:8081"). The API runs
 * on the same PC, so the app uses that host with port 5080. The API must listen on the network for this
 * (`dotnet run --launch-profile lan`, see apps/mobile/README.md).
 *
 * EXPO_PUBLIC_API_URL overrides this (e.g. a deployed API, or a different port). A release build (an APK) must set it:
 * without it the app would quietly talk to "localhost" on the phone, so it stops with a clear error instead (code
 * review item 18).
 */
export function resolveApiBaseUrl(
  explicit: string | undefined = process.env.EXPO_PUBLIC_API_URL,
  hostUri: string | undefined = Constants.expoConfig?.hostUri,
  os: string = Platform.OS,
  development: boolean = __DEV__,
): string {
  if (explicit) {
    return explicit.replace(/\/+$/, '');
  }

  if (!development) {
    throw new Error('EXPO_PUBLIC_API_URL is not set: release builds must say which API they use (see eas.json).');
  }

  const devHost = hostUri?.split(':')[0];
  if (devHost) {
    return `http://${devHost}:5080`;
  }

  // Android emulator reaches the host PC at 10.0.2.2; the iOS simulator shares the Mac's localhost.
  return os === 'android' ? 'http://10.0.2.2:5080' : 'http://localhost:5080';
}

export const apiBaseUrl = resolveApiBaseUrl();

/**
 * Local storage links point at "localhost:10000" (Azurite on the PC), which on a phone is the phone itself. In
 * development such links are rewritten to the PC's address, the host the API is reached at. The SAS signature
 * doesn't cover the host, so the link stays valid. Deployed links (Azure, HTTPS) are left alone.
 */
export function reachableStorageUrl(url: string, api: string = apiBaseUrl): string {
  const parsed = new URL(url);
  if (parsed.hostname !== 'localhost' && parsed.hostname !== '127.0.0.1') {
    return url;
  }
  parsed.hostname = new URL(api).hostname;
  return parsed.toString();
}
