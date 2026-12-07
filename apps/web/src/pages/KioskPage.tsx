import { QrCode } from 'lucide-react';
import { useTranslation } from 'react-i18next';

/** Kiosk idle screen placeholder (pairing, scanning and the green / red result come with check-in, #40–#43). */
export default function KioskPage() {
  const { t } = useTranslation();

  return (
    <main className="flex min-h-dvh flex-col items-center justify-center gap-6 bg-canvas p-8 text-center">
      <QrCode aria-hidden className="size-32 text-primary" strokeWidth={1.25} />
      <h1 className="text-4xl font-bold">{t('kiosk.scan')}</h1>
      <p className="max-w-md text-xl text-muted-foreground">{t('kiosk.hint')}</p>
    </main>
  );
}
