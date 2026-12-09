import { Clock, MapPin, Smartphone } from 'lucide-react';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { useGetPublicGym, useGetPublicOffers, type PublicOfferResponse } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { QrCode } from '@/components/QrCode';
import { Skeleton } from '@/components/Skeleton';
import { WeekHours } from '@/components/WeekHours';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useAllowanceText } from '@/pages/dashboard/catalog/OffersPanel';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * The public gym page /g/{slug} (#28): what a visitor needs to decide (photo, where, when open, what it costs) and one
 * call to action, the app. The address is also what the reception's QR poster holds, so a phone without the app lands
 * here and a phone with it opens the gym in the app ("Open in the app" uses the app's own link scheme). The page wears
 * the gym's brand, like its dashboard.
 */
export default function PublicGymPage() {
  const { t } = useTranslation();
  const { slug = '' } = useParams();
  const gym = useGetPublicGym(slug);
  const offers = useGetPublicOffers(slug, { query: { enabled: gym.isSuccess } });
  const { setBranding } = useTheme();
  const branding = gym.data?.branding;

  useEffect(() => {
    if (branding) {
      setBranding({ primaryColor: branding.primaryColor, secondaryColor: branding.secondaryColor, accentColor: branding.accentColor, fontFamily: branding.fontFamily });
    }
  }, [branding, setBranding]);
  useEffect(() => () => setBranding(null), [setBranding]);

  if (gym.isPending) {
    return (
      <section className="mx-auto max-w-5xl space-y-4 px-4 py-12 sm:px-6" aria-busy>
        <Skeleton className="h-56 w-full" />
        <Skeleton className="h-10 w-2/3" />
      </section>
    );
  }
  if (gym.isError) {
    return (
      <section className="mx-auto max-w-3xl px-4 py-12 sm:px-6">
        <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />
      </section>
    );
  }

  const page = gym.data;
  const pageUrl = `${window.location.origin}/g/${page.slug}`;
  return (
    <div className="pb-16">
      <div className="relative h-48 bg-brand-secondary sm:h-72">
        {page.branding.heroImageUrl && <img src={page.branding.heroImageUrl} alt="" className="size-full object-cover" />}
      </div>
      <div className="mx-auto max-w-5xl space-y-10 px-4 sm:px-6">
        <header className="-mt-12 flex flex-wrap items-end gap-4">
          <div className="flex size-24 items-center justify-center overflow-hidden rounded-xl border-4 border-canvas bg-surface shadow-md">
            {page.branding.logoUrl ? (
              <img src={page.branding.logoUrl} alt={page.name} className="max-h-full max-w-full object-contain p-2" />
            ) : (
              <span aria-hidden className="font-heading text-3xl font-bold text-primary">
                {page.name.slice(0, 1)}
              </span>
            )}
          </div>
          <div className="min-w-0 flex-1 space-y-1 pb-1">
            <h1 className="font-heading text-3xl font-bold tracking-tight sm:text-4xl">{page.name}</h1>
            {page.tagline && <p className="text-lg text-muted-foreground">{page.tagline}</p>}
          </div>
        </header>

        <section aria-labelledby="join-title" className="grid gap-6 rounded-xl border bg-surface p-6 md:grid-cols-[1fr_auto]">
          <div className="space-y-3">
            <h2 id="join-title" className="font-heading text-xl font-semibold">
              {t('gymPage.joinTitle', { gym: page.name })}
            </h2>
            <p className="text-muted-foreground">{t('gymPage.joinBody')}</p>
            <Button asChild size="lg">
              <a href={`liftarena://g/${page.slug}`}>
                <Smartphone aria-hidden />
                {t('gymPage.openInApp')}
              </a>
            </Button>
          </div>
          <div className="hidden flex-col items-center gap-2 md:flex">
            <QrCode value={pageUrl} label={t('gymPage.qrLabel', { gym: page.name })} className="size-36" />
            <p className="max-w-40 text-center text-xs text-muted-foreground">{t('gymPage.scanWithPhone')}</p>
          </div>
        </section>

        {offers.data && offers.data.length > 0 && (
          <section aria-labelledby="offers-title" className="space-y-4">
            <h2 id="offers-title" className="font-heading text-2xl font-semibold">
              {t('gymPage.offers')}
            </h2>
            <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {offers.data.map((offer) => (
                <OfferCard key={offer.id} offer={offer} />
              ))}
            </ul>
          </section>
        )}

        {page.locations.length > 0 && (
          <section aria-labelledby="locations-title" className="space-y-4">
            <h2 id="locations-title" className="font-heading text-2xl font-semibold">
              {t(page.locations.length === 1 ? 'gymPage.location' : 'gymPage.locations')}
            </h2>
            <div className="grid gap-4 md:grid-cols-2">
              {page.locations.map((location) => (
                <Card key={location.id}>
                  <CardHeader>
                    <CardTitle>
                      <h3 className="text-lg font-semibold">{location.name}</h3>
                    </CardTitle>
                    {(location.address || location.city) && (
                      <p className="flex items-center gap-2 text-sm text-muted-foreground">
                        <MapPin aria-hidden className="size-4" />
                        {[location.address, location.city].filter(Boolean).join(', ')}
                      </p>
                    )}
                  </CardHeader>
                  <CardContent className="space-y-2">
                    <p className="flex items-center gap-2 text-sm font-medium">
                      <Clock aria-hidden className="size-4" />
                      {t('settings.hours')}
                    </p>
                    <WeekHours hours={location.hours} />
                  </CardContent>
                </Card>
              ))}
            </div>
          </section>
        )}

        <p className="text-sm text-subtle">{t('gymPage.poweredBy')}</p>
      </div>
    </div>
  );
}

function OfferCard({ offer }: { offer: PublicOfferResponse }) {
  const { t, i18n } = useTranslation();
  const allowance = useAllowanceText();
  const language = i18n.language as Language;
  return (
    <li className="flex flex-col gap-3 rounded-xl border bg-surface p-5">
      <div>
        <h3 className="font-heading text-lg font-semibold">{offer.name}</h3>
        <p className="text-2xl font-bold">{formatMoney(offer.price, language)}</p>
        <p className="text-sm text-muted-foreground">
          {offer.billingType === 'Recurring'
            ? t(offer.interval === 'Year' ? 'gymPage.everyYear' : 'gymPage.everyMonth')
            : t('gymPage.validDays', { count: offer.validityDays ?? 0 })}
        </p>
      </div>
      {offer.description && <p className="text-sm">{offer.description}</p>}
      <ul className="space-y-1 text-sm">
        {offer.entitlements.map((e) => (
          <li key={e.serviceId} className="flex justify-between gap-3">
            <span>{e.serviceName}</span>
            <span className="text-muted-foreground">{allowance(e)}</span>
          </li>
        ))}
      </ul>
      {(offer.minimumCommitmentMonths > 0 || offer.joiningFee.amount > 0) && (
        <p className="mt-auto text-xs text-muted-foreground">
          {[
            offer.minimumCommitmentMonths > 0 ? t('catalog.commitmentBadge', { count: offer.minimumCommitmentMonths }) : null,
            offer.joiningFee.amount > 0 ? t('catalog.joiningFeeBadge', { price: formatMoney(offer.joiningFee, language) }) : null,
          ]
            .filter(Boolean)
            .join(' · ')}
        </p>
      )}
    </li>
  );
}
