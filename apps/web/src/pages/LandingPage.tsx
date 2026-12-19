import { CalendarCheck, CreditCard, QrCode, Users } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetPlatformPlans } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { DemoRoles } from '@/demo/demo';

const features = [
  { key: 'offers', icon: CreditCard },
  { key: 'schedule', icon: CalendarCheck },
  { key: 'checkin', icon: QrCode },
  { key: 'members', icon: Users },
] as const;

/**
 * The public LiftArena page (design/screens.md, mockups P1 + P5): what it is, "Try the demo" as each role (#207), what
 * it does, and the prices from the platform plans. LiftArena's own brand: no gym is chosen here.
 */
export default function LandingPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const plans = useGetPlatformPlans();

  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-16 px-4 py-12 sm:px-6 sm:py-16">
      <section className="flex max-w-3xl flex-col items-start gap-6">
        <p className="text-sm font-semibold uppercase tracking-wide text-primary">{t('landing.overline')}</p>
        <h1 className="font-heading text-4xl font-bold tracking-tight sm:text-5xl">{t('landing.title')}</h1>
        <p className="text-lg text-muted-foreground">{t('landing.subtitle')}</p>
        <div className="flex flex-wrap gap-3">
          <Button size="lg" asChild>
            <Link to="/register">{t('landing.startTrial')}</Link>
          </Button>
          <Button size="lg" variant="outline" asChild>
            <Link to="/sign-in">{t('common.signIn')}</Link>
          </Button>
        </div>
      </section>

      <DemoRoles />

      <section aria-labelledby="features-title" className="space-y-4">
        <h2 id="features-title" className="font-heading text-2xl font-bold">
          {t('landing.featuresTitle')}
        </h2>
        <div className="grid gap-4 sm:grid-cols-2">
          {features.map(({ key, icon: Icon }) => (
            <Card key={key}>
              <CardContent className="flex gap-4 pt-6">
                <Icon aria-hidden className="mt-1 size-6 shrink-0 text-primary" />
                <div className="space-y-1">
                  <p className="font-semibold">{t(`landing.features.${key}.title`)}</p>
                  <p className="text-sm text-muted-foreground">{t(`landing.features.${key}.body`)}</p>
                </div>
              </CardContent>
            </Card>
          ))}
        </div>
      </section>

      {(plans.data?.length ?? 0) > 0 && (
        <section aria-labelledby="pricing-title" className="space-y-4">
          <h2 id="pricing-title" className="font-heading text-2xl font-bold">
            {t('landing.pricingTitle')}
          </h2>
          <div className="grid gap-4 md:grid-cols-3">
            {plans.data!.map((plan) => (
              <Card key={plan.code}>
                <CardContent className="space-y-3 pt-6">
                  <p className="text-lg font-semibold">{plan.name}</p>
                  <p>
                    <span className="text-3xl font-bold">{formatMoney(plan.monthlyPrice, language)}</span>
                    <span className="text-muted-foreground"> {t('landing.perMonth')}</span>
                  </p>
                  <ul className="space-y-1 text-sm text-muted-foreground">
                    <li>{plan.maxLocations == null ? t('landing.unlimitedLocations') : t('landing.locations', { count: plan.maxLocations })}</li>
                    <li>{plan.maxActiveMembers == null ? t('landing.unlimitedMembers') : t('landing.members', { count: plan.maxActiveMembers })}</li>
                    <li>{t(plan.analyticsLevel === 'Full' ? 'landing.fullAnalytics' : 'landing.basicAnalytics')}</li>
                  </ul>
                </CardContent>
              </Card>
            ))}
          </div>
          <p className="text-sm text-muted-foreground">{t('landing.pricingNote')}</p>
        </section>
      )}
    </div>
  );
}
