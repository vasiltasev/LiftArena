import { Inter_400Regular, Inter_500Medium, Inter_600SemiBold, Inter_700Bold, useFonts } from '@expo-google-fonts/inter';
import { QueryClientProvider } from '@tanstack/react-query';
import { Stack } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useState } from 'react';
import { I18nextProvider } from 'react-i18next';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { SelectedGymProvider, useSelectedGym } from '@/gym/SelectedGymProvider';
import { setupApi } from '@/lib/api';
import { i18n, restoreLanguage } from '@/lib/i18n';
import { connectAppStateToQueries, createQueryClient } from '@/lib/queryClient';
import { ThemeProvider, useTheme } from '@/theme/ThemeProvider';
import '../global.css';

/**
 * Root of the app (Expo Router: every file in src/app is a screen, folders are groups). Sets up the API client and
 * providers, keeps the splash screen up until fonts, the language and the remembered gym are loaded, then shows the
 * navigation stack.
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
              <Navigation />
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
  const [languageReady, setLanguageReady] = useState(false);
  const [fontsLoaded, fontError] = useFonts({ Inter_400Regular, Inter_500Medium, Inter_600SemiBold, Inter_700Bold });
  const ready = gymReady && languageReady && (fontsLoaded || fontError !== null);

  useEffect(() => {
    void restoreLanguage().finally(() => setLanguageReady(true));
  }, []);

  useEffect(() => {
    if (ready) void SplashScreen.hideAsync();
  }, [ready]);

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
