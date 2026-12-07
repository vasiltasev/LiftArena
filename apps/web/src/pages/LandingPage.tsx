import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button } from '@/components/ui/button';

/** Placeholder for the public LiftArena landing page (real content and pricing come with onboarding). */
export default function LandingPage() {
  const { t } = useTranslation();

  return (
    <section className="mx-auto flex max-w-3xl flex-col items-start gap-6 px-4 py-16 sm:px-6 sm:py-24">
      <h1 className="text-4xl font-bold tracking-tight sm:text-5xl">{t('landing.title')}</h1>
      <p className="text-lg text-muted-foreground">{t('landing.subtitle')}</p>
      <div className="flex flex-wrap gap-3">
        <Button size="lg" asChild>
          <Link to="/sign-in">{t('landing.startTrial')}</Link>
        </Button>
        <Button size="lg" variant="outline" asChild>
          <Link to="/dashboard">{t('landing.openDashboard')}</Link>
        </Button>
      </div>
    </section>
  );
}
