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
 * EXPO_PUBLIC_API_URL overrides this (e.g. a deployed API, or a different port).
 */
export function resolveApiBaseUrl(
  explicit: string | undefined = process.env.EXPO_PUBLIC_API_URL,
  hostUri: string | undefined = Constants.expoConfig?.hostUri,
  os: string = Platform.OS,
): string {
  if (explicit) {
    return explicit.replace(/\/+$/, '');
  }

  const devHost = hostUri?.split(':')[0];
  if (devHost) {
    return `http://${devHost}:5080`;
  }

  // Android emulator reaches the host PC at 10.0.2.2; the iOS simulator shares the Mac's localhost.
  return os === 'android' ? 'http://10.0.2.2:5080' : 'http://localhost:5080';
}

export const apiBaseUrl = resolveApiBaseUrl();
