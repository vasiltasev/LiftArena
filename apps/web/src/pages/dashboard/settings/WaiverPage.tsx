import { useTranslation } from 'react-i18next';
import { WaiverEditor } from './WaiverEditor';

/** Settings → Waiver (#39). */
export default function WaiverPage() {
  const { t } = useTranslation();
  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('waiver.settingsTitle')}</h1>
        <p className="text-muted-foreground">{t('waiver.settingsHint')}</p>
      </div>
      <WaiverEditor />
    </div>
  );
}
