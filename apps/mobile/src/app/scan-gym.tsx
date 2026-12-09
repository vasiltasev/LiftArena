import { CameraView, useCameraPermissions, type BarcodeScanningResult } from 'expo-camera';
import { router } from 'expo-router';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { Button } from '@/components/Button';
import { Screen } from '@/components/Screen';
import { slugFromGymLink } from '@/gym/gymLink';

/**
 * Scan the reception's QR poster (#27). The camera reads QR codes only; a gym link opens that gym's preview, anything
 * else says it isn't a LiftArena poster. Camera permission is asked here, with the reason from app.json.
 */
export default function ScanGym() {
  const { t } = useTranslation();
  const [permission, requestPermission] = useCameraPermissions();
  const [notAGym, setNotAGym] = useState(false);
  const handled = useRef(false); // the camera reports the same code many times per second

  const onScanned = ({ data }: BarcodeScanningResult) => {
    if (handled.current) return;
    const slug = slugFromGymLink(data);
    if (slug) {
      handled.current = true;
      router.replace(`/g/${slug}`);
    } else {
      setNotAGym(true);
    }
  };

  if (!permission) {
    return <Screen back title={t('mobile.scanGym.title')} />;
  }

  if (!permission.granted) {
    return (
      <Screen back title={t('mobile.scanGym.title')}>
        <Text className="font-inter text-base text-foreground">{t('mobile.scanGym.permission')}</Text>
        {permission.canAskAgain ? (
          <Button onPress={() => void requestPermission()}>{t('mobile.scanGym.allow')}</Button>
        ) : (
          <Text className="font-inter text-sm text-muted-foreground">{t('mobile.scanGym.permissionSettings')}</Text>
        )}
        <Button variant="outline" onPress={() => router.replace('/find-gym')}>
          {t('mobile.chooseGym.find')}
        </Button>
      </Screen>
    );
  }

  return (
    <Screen back title={t('mobile.scanGym.title')} subtitle={t('mobile.scanGym.hint')}>
      <View className="aspect-square overflow-hidden rounded-xl border border-border">
        <CameraView style={{ flex: 1 }} facing="back" barcodeScannerSettings={{ barcodeTypes: ['qr'] }} onBarcodeScanned={onScanned} />
      </View>
      {notAGym && (
        <Text accessibilityRole="alert" className="font-inter text-sm text-danger-text">
          {t('mobile.scanGym.notAGym')}
        </Text>
      )}
    </Screen>
  );
}
