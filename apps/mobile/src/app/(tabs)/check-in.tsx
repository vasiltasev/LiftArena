import { WifiOff } from 'lucide-react-native';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Text, View } from 'react-native';
import QRCode from 'react-native-qrcode-svg';
import { useGetMe } from '@liftarena/shared/api';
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
 * (scanners need the contrast, in dark mode too).
 */
export default function CheckIn() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const me = useGetMe();
  const { credential, isPending, error, refetch } = useCredential(gymId);
  const reset = useResetCredential(gymId);
  const now = useNow() + (credential?.offsetMs ?? 0);
  const code = credential ? entryCode(credential.secret, credential.version, credential.gymUserId, windowAt(now)) : null;

  const confirmReset = () =>
    Alert.alert(t('mobile.checkIn.resetTitle'), t('mobile.checkIn.resetBody'), [
      { text: t('common.cancel'), style: 'cancel' },
      { text: t('mobile.checkIn.resetConfirm'), style: 'destructive', onPress: () => reset.mutate() },
    ]);

  return (
    <Screen title={t('mobile.tabs.checkIn')} subtitle={gym?.name}>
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
          <Text className="text-center font-inter text-sm text-muted-foreground">{t('mobile.checkIn.hint')}</Text>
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
