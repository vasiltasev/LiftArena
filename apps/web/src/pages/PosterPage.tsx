import { Printer } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useGetBranding, useGetGym } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { QrCode } from '@/components/QrCode';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * The QR poster for the reception (#28), one A4 page printed by the browser. The QR holds the public page's address:
 * phones without the app open the page, the app's own scanner opens the gym in the app. Text in both languages at
 * once (a poster can't switch language), Macedonian first. Plain black on white: it's printed, often in greyscale.
 */
export default function PosterPage() {
  const { t, i18n } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const gym = useGetGym(gymId, { query: { enabled: Boolean(gymId) } });
  const branding = useGetBranding(gymId, { query: { enabled: Boolean(gymId) } });

  if (access.error || gym.error) {
    return <ErrorMessage error={access.error ?? gym.error} />;
  }
  if (!gym.data) {
    return <Skeleton className="m-8 h-[80vh]" />;
  }

  const url = `${window.location.origin}/g/${gym.data.slug}`;
  // A poster can't switch language: both, whatever the dashboard's language is.
  const mk = i18n.getFixedT('mk');
  const en = i18n.getFixedT('en');
  const steps = (fixed: typeof mk) => fixed('poster.steps', { returnObjects: true }) as string[];
  return (
    <div className="min-h-dvh bg-neutral-200 py-8 print:bg-white print:py-0">
      <div className="mx-auto mb-4 flex max-w-[210mm] justify-end gap-2 print:hidden">
        <Button onClick={() => window.print()}>
          <Printer aria-hidden />
          {t('poster.print')}
        </Button>
      </div>
      <article className="mx-auto flex aspect-[210/297] w-full max-w-[210mm] flex-col items-center justify-between bg-white p-[14mm] text-center text-black shadow-lg print:shadow-none">
        <header className="flex flex-col items-center gap-4">
          {branding.data?.logoUrl && <img src={branding.data.logoUrl} alt="" className="max-h-28 max-w-[60%] object-contain" />}
          <h1 className="font-heading text-5xl font-bold">{gym.data.name}</h1>
        </header>
        <div className="flex flex-col items-center gap-6">
          <p className="text-4xl font-bold">{mk('poster.headline')}</p>
          <QrCode value={url} label={t('poster.qrLabel')} className="size-[95mm]" />
          <p className="text-2xl font-semibold">{en('poster.headline')}</p>
        </div>
        <footer className="grid w-full grid-cols-2 gap-8 text-left text-base">
          <ol className="list-decimal space-y-1 pl-5">
            {steps(mk).map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
          <ol className="list-decimal space-y-1 pl-5">
            {steps(en).map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
          <p className="col-span-2 text-center font-mono text-sm">{url.replace(/^https?:\/\//, '')}</p>
        </footer>
      </article>
    </div>
  );
}
