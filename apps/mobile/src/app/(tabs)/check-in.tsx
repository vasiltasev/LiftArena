import { WifiOff } from 'lucide-react-native';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Pressable, Text, View } from 'react-native';
import QRCode from 'react-native-qrcode-svg';
import { router, useLocalSearchParams } from 'expo-router';
import { useGetLocations, useGetMe, useGetMyGymAccess, useGetMyTimeClock } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { entryCode, secondsLeft, windowAt } from '@/checkin/code';
import { useCredential, useResetCredential } from '@/checkin/credential';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/** Ticks once a second (the countdown and the code's 30-second window). */
function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);
  return now;
}

/**
 * The member's rotating QR code (#40, ADR 0006): a new code every 30 seconds, made on the phone from the stored
 * secret, so it works without a connection. A screenshot stops working within a minute. Always black on a white card
 * (scanners need the contrast, in dark mode too). Staff get a second segment, Time clock (#131): the same code with
 * purpose T, scanned at the desk or a kiosk to clock in or out.
 */
export default function CheckIn() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const me = useGetMe();
  const { mode } = useLocalSearchParams<{ mode?: string }>();
  const isStaff = (useGetMyGymAccess(gymId, { query: { enabled: Boolean(gym) } }).data?.roles ?? []).some((r) => r !== 'Member');
  const segment = mode === 'clock' ? 'clock' : 'entry'; // in the route, so Today's "Clock in" opens the right one
  const setSegment = (value: 'entry' | 'clock') => router.setParams({ mode: value === 'clock' ? 'clock' : undefined });
  const clocking = isStaff && segment === 'clock';
  const zone = useGetLocations(gymId, { query: { enabled: clocking } }).data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const status = useGetMyTimeClock(gymId, { query: { enabled: clocking, refetchInterval: 15_000 } });
  const { credential, isPending, error, refetch } = useCredential(gymId);
  const reset = useResetCredential(gymId);
  const now = useNow() + (credential?.offsetMs ?? 0);
  const code = credential ? entryCode(credential.secret, credential.version, credential.gymUserId, windowAt(now), clocking ? 'T' : 'E') : null;

  const confirmReset = () =>
    Alert.alert(t('mobile.checkIn.resetTitle'), t('mobile.checkIn.resetBody'), [
      { text: t('common.cancel'), style: 'cancel' },
      { text: t('mobile.checkIn.resetConfirm'), style: 'destructive', onPress: () => reset.mutate() },
    ]);

  return (
    <Screen title={t('mobile.tabs.checkIn')} subtitle={gym?.name}>
      {isStaff && (
        <View accessibilityRole="tablist" className="flex-row rounded-lg bg-muted p-1">
          {(['entry', 'clock'] as const).map((value) => (
            <Pressable
              key={value}
              accessibilityRole="tab"
              accessibilityState={{ selected: segment === value }}
              onPress={() => setSegment(value)}
              className={`flex-1 items-center rounded-md py-2 ${segment === value ? 'bg-surface' : ''}`}
            >
              <Text className={`text-sm ${segment === value ? 'font-inter-semibold text-foreground' : 'font-inter text-muted-foreground'}`}>{t(`mobile.timeClock.segments.${value}`)}</Text>
            </Pressable>
          ))}
        </View>
      )}
      {error && <ErrorMessage error={error} onRetry={refetch} />}
      {isPending && <View className="h-80 rounded-2xl bg-muted" accessibilityLabel={t('common.loading')} />}
      {code && (
        <>
          <View className="items-center gap-4 rounded-2xl bg-white p-6" accessible accessibilityLabel={t('mobile.checkIn.qrLabel')}>
            <QRCode value={code} size={240} color="#000000" backgroundColor="#FFFFFF" ecl="M" />
            {me.data && <Text className="font-inter-semibold text-lg text-black">{`${me.data.firstName} ${me.data.lastName}`}</Text>}
          </View>
          <Text className="text-center font-inter text-base text-foreground" accessibilityLiveRegion="none">
            {t('mobile.checkIn.newCodeIn', { seconds: secondsLeft(now) })}
          </Text>
          {clocking ? (
            <Text className="text-center font-inter-medium text-base text-foreground">
              {status.data?.clockedIn && status.data.clockedInSince
                ? t('mobile.timeClock.inSince', { time: formatTime(status.data.clockedInSince, language, zone) })
                : t('mobile.timeClock.scanToStart')}
            </Text>
          ) : (
            <Text className="text-center font-inter text-sm text-muted-foreground">{t('mobile.checkIn.hint')}</Text>
          )}
          <View className="flex-row items-center justify-center gap-2">
            <WifiOff size={14} color={palette['--color-text-secondary']} />
            <Text className="font-inter text-sm text-muted-foreground">{t('mobile.checkIn.offline')}</Text>
          </View>
          {reset.isError && <ErrorMessage error={reset.error} />}
          <Button variant="outline" onPress={confirmReset} loading={reset.isPending}>
            {t('mobile.checkIn.reset')}
          </Button>
        </>
      )}
    </Screen>
  );
}
