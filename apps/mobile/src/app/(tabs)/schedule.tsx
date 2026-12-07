import { useTranslation } from 'react-i18next';
import { Placeholder, Screen } from '@/components/Screen';

export default function Schedule() {
  const { t } = useTranslation();
  return (
    <Screen title={t('mobile.tabs.schedule')}>
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
