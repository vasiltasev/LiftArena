import { useTranslation } from 'react-i18next';
import { Placeholder, Screen } from '@/components/Screen';

/** The rotating QR code comes with #40. */
export default function CheckIn() {
  const { t } = useTranslation();
  return (
    <Screen title={t('mobile.tabs.checkIn')}>
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
