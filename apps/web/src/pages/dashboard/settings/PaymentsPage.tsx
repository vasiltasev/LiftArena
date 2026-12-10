import { useTranslation } from 'react-i18next';
import { PaymentsSettings } from './PaymentsSettings';

/** Settings → Payments (#34). */
export default function PaymentsPage() {
  const { t } = useTranslation();
  return (
    <div className="mx-auto max-w-3xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('payments.title')}</h1>
        <p className="text-muted-foreground">{t('payments.hint')}</p>
      </div>
      <PaymentsSettings />
    </div>
  );
}
