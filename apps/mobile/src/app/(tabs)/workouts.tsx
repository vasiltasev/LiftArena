import { useTranslation } from 'react-i18next';
import { Placeholder, Screen } from '@/components/Screen';

export default function Workouts() {
  const { t } = useTranslation();
  return (
    <Screen title={t('mobile.tabs.workouts')}>
      <Placeholder text={t('mobile.placeholder')} />
    </Screen>
  );
}
