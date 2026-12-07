import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { useGetPublicGym } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';

/**
 * Public gym page /g/{slug}. The first page that calls the real API: `useGetPublicGym` is generated from the backend's
 * OpenAPI document (operationId GetPublicGym), so a renamed field in C# breaks this file at compile time.
 * Shows the three states every screen designs: loading (skeleton), error (translated by code), data.
 */
export default function PublicGymPage() {
  const { t } = useTranslation();
  const { slug = '' } = useParams();
  const gym = useGetPublicGym(slug);

  return (
    <section className="mx-auto max-w-3xl px-4 py-12 sm:px-6">
      {gym.isPending && (
        <div className="space-y-4" aria-busy>
          <Skeleton className="h-10 w-2/3" />
          <Skeleton className="h-5 w-1/2" />
        </div>
      )}

      {gym.isError && <ErrorMessage error={gym.error} onRetry={() => void gym.refetch()} />}

      {gym.isSuccess && (
        <div className="space-y-6">
          <div className="space-y-2">
            <h1 className="text-4xl font-bold tracking-tight">{gym.data.name}</h1>
            {gym.data.tagline && <p className="text-lg text-muted-foreground">{gym.data.tagline}</p>}
          </div>
          <Button size="lg">{t('gymPage.join')}</Button>
          <p className="text-sm text-subtle">{t('gymPage.poweredBy')}</p>
        </div>
      )}
    </section>
  );
}
