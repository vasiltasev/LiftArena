// Each weight from its own folder: importing the package's main entry would bundle all 18 Inter files.
import { Inter_400Regular } from '@expo-google-fonts/inter/400Regular';
import { Inter_500Medium } from '@expo-google-fonts/inter/500Medium';
import { Inter_600SemiBold } from '@expo-google-fonts/inter/600SemiBold';
import { Inter_700Bold } from '@expo-google-fonts/inter/700Bold';
import { useFonts } from 'expo-font';
import { QueryClientProvider } from '@tanstack/react-query';
import { router, Stack, useRootNavigationState, useSegments } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useState } from 'react';
import { I18nextProvider } from 'react-i18next';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { loadSession, useSessionStatus } from '@/auth/session';
import { SelectedGymProvider, useSelectedGym } from '@/gym/SelectedGymProvider';
import { setupApi } from '@/lib/api';
import { i18n, restoreLanguage } from '@/lib/i18n';
import { connectAppStateToQueries, createQueryClient } from '@/lib/queryClient';
import { ThemeProvider, useTheme } from '@/theme/ThemeProvider';
import { usePushTaps } from '@/notifications/push';
import { LiveProvider } from '@/live/live';
import '../global.css';

/**
 * Root of the app (Expo Router: every file in src/app is a screen, folders are groups). Sets up the API client and
 * providers, keeps the splash screen up until fonts, the language, the session and the remembered gym are loaded,
 * then shows the navigation stack.
 */
setupApi();
void SplashScreen.preventAutoHideAsync();

export default function RootLayout() {
  const [queryClient] = useState(createQueryClient);
  useEffect(connectAppStateToQueries, []);

  return (
    <SafeAreaProvider>
      <I18nextProvider i18n={i18n}>
        <QueryClientProvider client={queryClient}>
          <SelectedGymProvider>
            <ThemeProvider>
              <LiveProvider>
                <Navigation />
              </LiveProvider>
            </ThemeProvider>
          </SelectedGymProvider>
        </QueryClientProvider>
      </I18nextProvider>
    </SafeAreaProvider>
  );
}

function Navigation() {
  const { mode, palette } = useTheme();
  const { ready: gymReady } = useSelectedGym();
  const session = useSessionStatus();
  const segments = useSegments();
  const [languageReady, setLanguageReady] = useState(false);
  const [fontsLoaded, fontError] = useFonts({ Inter_400Regular, Inter_500Medium, Inter_600SemiBold, Inter_700Bold });
  const ready = gymReady && languageReady && session !== 'loading' && (fontsLoaded || fontError !== null);

  useEffect(() => {
    void restoreLanguage().finally(() => setLanguageReady(true));
    void loadSession();
  }, []);

  // The session guard: signed-out people only see the (auth) screens. This also catches a session the server ended
  // (refresh refused → signedOut) on whatever screen the member was. Signed-in people skip the (auth) screens.
  const inAuthGroup = segments[0] === '(auth)';
  const navigatorReady = Boolean(useRootNavigationState()?.key); // navigating before the Stack is mounted would fail
  useEffect(() => {
    if (!ready || !navigatorReady) return;
    if (session === 'signedOut' && !inAuthGroup) router.replace('/welcome');
    if (session === 'signedIn' && inAuthGroup) router.replace('/');
  }, [ready, navigatorReady, session, inAuthGroup]);

  useEffect(() => {
    if (ready) void SplashScreen.hideAsync();
  }, [ready]);

  usePushTaps(session === 'signedIn'); // #168: register when allowed, open what a tapped push is about

  if (!ready) {
    return null;
  }

  return (
    <>
      <StatusBar style={mode === 'dark' ? 'light' : 'dark'} />
      <Stack screenOptions={{ headerShown: false, contentStyle: { backgroundColor: palette['--color-bg-canvas'] } }} />
    </>
  );
}
